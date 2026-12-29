using System.Collections.Concurrent;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Ground heights kept in 32 m tiles of 2 m samples (cfg Performance/GroundCache). A tile is filled once by a
    /// batch of rays from high above, each ray keeping the surfaces it passes on the way down, and creatures then read
    /// their height from the tile. Rays are cast for ground the swarm has not walked on yet and for a slow refresh,
    /// so their number follows how fast the swarm spreads and not how many creatures there are.
    /// </summary>
    internal static class GroundGrid
    {
        public const float Cell = 2f;
        public const int Cells = 16, Nodes = Cells + 1, NodeCount = Nodes * Nodes;
        public const float TileSize = Cell * Cells;
        private const int MaxHits = 8, Layers = 3;
        private const int NewTilesPerFrame = 16, RefreshPerFrame = 2, RefreshPerFrameUrgent = 8, JobTiles = 18;
        private const float RayTop = 6000f, RayLength = 6400f;
        private const float RefreshSeconds = 40f;
        private const byte Land = 1, Water = 2, Object = 3;

        private sealed class Tile
        {
            public long Key;
            public int Tx, Tz;
            public readonly float[] Y = new float[NodeCount * Layers]; // per sample: surfaces from the top down
            public readonly byte[] Count = new byte[NodeCount];
            public readonly byte[] Term = new byte[NodeCount];          // kind of the lowest surface kept: 0 object, 1 land, 2 water
            public volatile bool HasData;
            public bool InJob, Listed, Empty;
            public int LastUsed;
            public float SampledAt = -1e9f;
            public int ListIndex;
        }

        private static readonly ConcurrentDictionary<long, Tile> tiles = new ConcurrentDictionary<long, Tile>();
        private static readonly ConcurrentQueue<Tile> wanted = new ConcurrentQueue<Tile>();
        private static readonly List<Tile> all = new List<Tile>();
        private static readonly List<Tile> jobTiles = new List<Tile>(JobTiles);
        private static readonly List<Tile> flying = new List<Tile>(JobTiles);
        private static readonly Dictionary<int, byte> kinds = new Dictionary<int, byte>();
        private static readonly List<int> falls = new List<int>();

        private static NativeArray<RaycastCommand> commands;
        private static NativeArray<RaycastHit> hits;
        private static JobHandle handle;
        private static bool pending, resultsReady, built, fallsReady;
        private static RaycastCommand template;
        private static Vector3 originAtBuild, originAtSchedule;
        private static float bgNow;
        private static int frame, sweep, urgent;

        /// <summary>For the PROFILE line: tiles held, rays cast and worker time since the last line.</summary>
        public static int TileCount => all.Count;
        public static int RaysCast;
        public static long SampleTicks;

        private static long Key(int tx, int tz) => ((long)tx << 32) ^ (uint)tz;

        private static void Ensure()
        {
            if (commands.IsCreated) return;
            commands = new NativeArray<RaycastCommand>(JobTiles * NodeCount, Allocator.Persistent);
            hits = new NativeArray<RaycastHit>(JobTiles * NodeCount * MaxHits, Allocator.Persistent);
        }

        // ---- Main thread, before the background step starts ----

        /// <summary>Finishes the tile rays in flight and names the colliders they met.</summary>
        public static void CompleteJob(float now)
        {
            Ensure();
            bgNow = now;
            if (pending)
            {
                handle.Complete();
                pending = false;
                if (Datum.originPosition != originAtSchedule)
                {
                    // The world was moved (floating origin) while the rays were out, so they may have been cast
                    // against shifted colliders. The tiles are asked for again.
                    foreach (Tile t in flying) { t.InJob = false; if (!t.HasData) wanted.Enqueue(t); }
                    flying.Clear();
                }
                else
                {
                    resultsReady = true;
                    ResolveKinds(flying.Count * NodeCount);
                }
            }
            int mask = (1 << PhysicsLayers.Statics) | (1 << Terrain.WaterLayer);
            template = new RaycastCommand(Vector3.zero, Vector3.down, new QueryParameters(mask, false, QueryTriggerInteraction.Ignore, false), RayLength);
            originAtBuild = Datum.originPosition;
        }

        // What a collider is can only be asked on the main thread. Each collider is asked once.
        private static void ResolveKinds(int n)
        {
            int last = 0;
            if (kinds.Count > 50000) kinds.Clear();
            for (int k = 0; k < n; k++)
            {
                int o = k * MaxHits;
                for (int h = 0; h < MaxHits; h++)
                {
                    RaycastHit hit = hits[o + h];
#pragma warning disable 618
                    int cid = hit.colliderInstanceID;
#pragma warning restore 618
                    if (cid == 0) break;
                    if (cid == last) continue;
                    last = cid;
                    if (kinds.ContainsKey(cid)) continue;
                    Collider c = hit.collider;
                    byte kind = Object;
                    if (c != null && c.gameObject.layer == Terrain.WaterLayer) kind = Water;
                    else if (Scatter.IsGround(c)) kind = Land;
                    kinds[cid] = kind;
                }
            }
        }

        // ---- Any thread (the background step, or the main thread when the step runs there) ----

        /// <summary>Stores the finished rays in their tiles.</summary>
        public static void Integrate()
        {
            if (!resultsReady) return;
            resultsReady = false;
            float oy = originAtSchedule.y;
            float[] ys = new float[MaxHits];
            byte[] ks = new byte[MaxHits];
            for (int t = 0; t < flying.Count; t++)
            {
                Tile tile = flying[t];
                bool empty = true;
                for (int nd = 0; nd < NodeCount; nd++)
                {
                    int o = (t * NodeCount + nd) * MaxHits;
                    int n = 0;
                    for (int h = 0; h < MaxHits; h++)
                    {
                        RaycastHit hit = hits[o + h];
#pragma warning disable 618
                        int cid = hit.colliderInstanceID;
#pragma warning restore 618
                        if (cid == 0) break;
                        float y = hit.point.y - oy;
                        byte kind;
                        if (!kinds.TryGetValue(cid, out kind)) kind = Object;
                        // Insert so the list stays ordered from the top down.
                        int at = n;
                        while (at > 0 && ys[at - 1] < y) { ys[at] = ys[at - 1]; ks[at] = ks[at - 1]; at--; }
                        ys[at] = y; ks[at] = kind;
                        n++;
                    }
                    // Objects down to the first land or water surface; nothing below that is ground.
                    int end = n; byte term = 0;
                    for (int q = 0; q < n; q++) if (ks[q] != Object) { end = q + 1; term = ks[q]; break; }
                    int first = Mathf.Max(0, end - Layers); // too many: the lowest ones stay
                    int cnt = end - first;
                    int b = nd * Layers;
                    for (int q = 0; q < cnt; q++) tile.Y[b + q] = ys[first + q];
                    tile.Count[nd] = (byte)cnt;
                    if (cnt > 0) empty = false;
                    tile.Term[nd] = term;
                }
                tile.Empty = empty; // nothing found: read again soon in case the batch missed
                tile.SampledAt = bgNow;
                tile.InJob = false;
                tile.HasData = true;
            }
            flying.Clear();
        }

        /// <summary>Ground under every creature due a sample this frame, from the tiles.</summary>
        public static void Sample()
        {
            long t0 = Prof.Now;
            frame++;
            int fr = frame, pf = Par.Frame;
            int hw = Swarm.HighWater;
            bool[] fresh = Terrain.Fresh;
            falls.Clear();
            Par.For(hw, 2048, (a, b) =>
            {
                long lastKey = long.MinValue; Tile last = null;
                for (int i = a; i < b; i++)
                {
                    CreatureState s = Swarm.State[i];
                    if (s == CreatureState.Free || s == CreatureState.Corpse) continue;
                    bool isFresh = fresh[i];
                    if (!isFresh)
                    {
                        // Same rates as the per-creature rays had: clinging and thrown creatures now and then,
                        // far creatures when they move, near ones every other frame.
                        if (s != CreatureState.Moving) { if (((i + fr) & 7) != 0) continue; }
                        else if (Swarm.Far[i]) { if (((i + fr) & (Swarm.FarStride - 1)) != 0) continue; }
                        else if (((i + fr) & 1) != 0) continue;
                    }
                    Vector3 p = Swarm.Pos[i];
                    int tx = Mathf.FloorToInt(p.x / TileSize), tz = Mathf.FloorToInt(p.z / TileSize);
                    long key = Key(tx, tz);
                    Tile tile;
                    if (key == lastKey) tile = last;
                    else
                    {
                        if (!tiles.TryGetValue(key, out tile))
                        {
                            var made = new Tile { Key = key, Tx = tx, Tz = tz, LastUsed = pf };
                            tile = tiles.GetOrAdd(key, made);
                            if (ReferenceEquals(tile, made)) wanted.Enqueue(made);
                        }
                        lastKey = key; last = tile;
                    }
                    tile.LastUsed = pf;
                    if (!tile.HasData) continue; // its rays are on the way: keep the old height for a frame or two

                    float was = isFresh ? p.y : Swarm.GroundY[i];
                    // An object more than a few metres above where the creature stands is an obstacle top, not ground.
                    float limit = isFresh ? p.y + 60f : Mathf.Max(was, p.y) + 6f;
                    float fx = (p.x - tx * TileSize) / Cell, fz = (p.z - tz * TileSize) / Cell;
                    int ix = Mathf.Clamp((int)fx, 0, Cells - 1), iz = Mathf.Clamp((int)fz, 0, Cells - 1);
                    float ux = Mathf.Clamp01(fx - ix), uz = Mathf.Clamp01(fz - iz);
                    int n00 = iz * Nodes + ix;
                    float wsum = 0f, ysum = 0f, wbest = -1f, ybest = 0f; bool wet = false; int onObject = 0, onGround = 0; float ylo = float.MaxValue, yhi = float.MinValue;
                    bool any = tile.Count[n00] + tile.Count[n00 + 1] + tile.Count[n00 + Nodes] + tile.Count[n00 + Nodes + 1] > 0;
                    Node(tile, n00, limit, (1f - ux) * (1f - uz), ref wsum, ref ysum, ref wbest, ref ybest, ref wet, ref onObject, ref onGround, ref ylo, ref yhi);
                    Node(tile, n00 + 1, limit, ux * (1f - uz), ref wsum, ref ysum, ref wbest, ref ybest, ref wet, ref onObject, ref onGround, ref ylo, ref yhi);
                    Node(tile, n00 + Nodes, limit, (1f - ux) * uz, ref wsum, ref ysum, ref wbest, ref ybest, ref wet, ref onObject, ref onGround, ref ylo, ref yhi);
                    Node(tile, n00 + Nodes + 1, limit, ux * uz, ref wsum, ref ysum, ref wbest, ref ybest, ref wet, ref onObject, ref onGround, ref ylo, ref yhi);
                    if (wsum <= 1e-4f)
                    {
                        // A deck with nothing under it but open sea (a living bridge): walk on the deck.
                        if (Roads.DeckHeight(p, out float openDeck) && p.y > openDeck - 10f)
                        {
                            Swarm.InWater[i] = false;
                            Swarm.GroundY[i] = openDeck;
                            if (isFresh) { fresh[i] = false; Swarm.Pos[i].y = openDeck; }
                            continue;
                        }
                        if (any) continue; // only surfaces far above, and no ground found under them: keep the old height
                        // Nothing below: open deep water (the sea has no collider) or past a broken edge. Fall.
                        if ((s == CreatureState.Moving || s == CreatureState.Clinging) && p.y > 1f && !Roads.DeckHeight(p, out _))
                        {
                            fresh[i] = false;
                            lock (falls) falls.Add(i);
                        }
                        continue;
                    }
                    // Between samples the height is blended. At the edge of an object (a wall top, a container, a low roof)
                    // a blend would stand the creature part way up its side and inside it, so there the nearest sample decides.
                    // The same at a ledge or cliff edge (samples more than 3 m apart): blended, the drop became a ramp
                    // and creatures walked down it where they used to fall.
                    float y = (onObject > 0 && onGround > 0) || yhi - ylo > 3f ? ybest : ysum / wsum;
                    // Global sea level is y = 0.
                    if (y < 0f) { y = 0f; wet = true; }
                    // A sudden drop while on a bridge means a gap in the deck collider: stay on the road surface.
                    bool onDeck = Roads.DeckHeight(p, out float deck);
                    if (y < was + 1f && onDeck && y < deck - 0.5f && was > deck - 10f) { y = deck; wet = false; }
                    // Cables, towers and railings are colliders too: on a deck nothing above the road surface is ground.
                    if (onDeck && was > deck - 10f && y > deck + 2.5f) y = deck;
                    Swarm.InWater[i] = wet;
                    Swarm.GroundY[i] = y;
                    if (isFresh)
                    {
                        fresh[i] = false;
                        Swarm.Pos[i].y = wet ? y - Swarm.WaterSink : y;
                    }
                }
            });
            fallsReady = true;
            SampleTicks += Prof.Now - t0;
        }

        private static void Node(Tile t, int nd, float limit, float w, ref float wsum, ref float ysum, ref float wbest, ref float ybest, ref bool wet, ref int onObject, ref int onGround, ref float ylo, ref float yhi)
        {
            if (w <= 0f) return;
            int cnt = t.Count[nd];
            if (cnt == 0) return;
            int b = nd * Layers;
            byte term = t.Term[nd];
            for (int q = 0; q < cnt; q++)
            {
                float y = t.Y[b + q];
                bool terminal = q == cnt - 1 && term != 0;
                if (!terminal && y > limit) continue;
                wsum += w; ysum += y * w;
                if (terminal) onGround++; else onObject++;
                if (y < ylo) ylo = y;
                if (y > yhi) yhi = y;
                if (w > wbest) { wbest = w; ybest = y; wet = terminal && term == Water; }
                return;
            }
        }

        /// <summary>Picks the tiles to fill next and writes their rays.</summary>
        public static void Build()
        {
            jobTiles.Clear();
            int pf = Par.Frame;
            while (jobTiles.Count < NewTilesPerFrame && wanted.TryDequeue(out Tile w))
            {
                if (!w.Listed) { w.Listed = true; w.ListIndex = all.Count; all.Add(w); }
                w.InJob = true;
                jobTiles.Add(w);
            }
            // A slow walk over the tiles: refresh the ones in use (buildings fall, hives grow), drop the ones left behind.
            int refresh = urgent > 0 ? RefreshPerFrameUrgent : RefreshPerFrame;
            int look = Mathf.Min(all.Count, 64);
            for (int q = 0; q < look && all.Count > 0; q++)
            {
                if (sweep >= all.Count) sweep = 0;
                Tile t = all[sweep];
                if (t.InJob) { sweep++; continue; }
                int idle = pf - t.LastUsed;
                if (idle > 7200 || (all.Count > 12000 && idle > 600))
                {
                    tiles.TryRemove(t.Key, out _);
                    Tile moved = all[all.Count - 1];
                    all[sweep] = moved; moved.ListIndex = sweep;
                    all.RemoveAt(all.Count - 1);
                    continue;
                }
                if (refresh > 0 && jobTiles.Count < JobTiles && idle < 240 && bgNow - t.SampledAt > (t.Empty ? 5f : RefreshSeconds))
                {
                    t.InJob = true;
                    jobTiles.Add(t);
                    refresh--;
                }
                sweep++;
            }
            if (urgent > 0) urgent--;

            Vector3 origin = originAtBuild;
            var cmds = commands;
            for (int t = 0; t < jobTiles.Count; t++)
            {
                Tile tile = jobTiles[t];
                float x0 = tile.Tx * TileSize + origin.x, z0 = tile.Tz * TileSize + origin.z, y0 = RayTop + origin.y;
                int o = t * NodeCount;
                for (int iz = 0; iz < Nodes; iz++)
                    for (int ix = 0; ix < Nodes; ix++)
                    {
                        RaycastCommand c = template;
                        c.from = new Vector3(x0 + ix * Cell, y0, z0 + iz * Cell);
                        cmds[o + iz * Nodes + ix] = c;
                    }
            }
            built = true;
        }

        // ---- Main thread, after the step ----

        /// <summary>Creatures that walked off the ground start to fall.</summary>
        public static void ApplyDeferred()
        {
            if (!fallsReady) return;
            fallsReady = false;
            for (int q = 0; q < falls.Count; q++)
            {
                int i = falls[q];
                CreatureState s = Swarm.State[i];
                if (s == CreatureState.Moving || s == CreatureState.Clinging) Swarm.Launch(i, Swarm.Vel[i] * 0.5f);
            }
            falls.Clear();
        }

        /// <summary>Starts the rays written by Build.</summary>
        public static void ScheduleBuilt()
        {
            if (!built) return;
            built = false;
            if (jobTiles.Count == 0) return;
            flying.Clear();
            flying.AddRange(jobTiles);
            jobTiles.Clear();
            originAtSchedule = originAtBuild;
            int n = flying.Count * NodeCount;
            handle = RaycastCommand.ScheduleBatch(commands.GetSubArray(0, n), hits.GetSubArray(0, n * MaxHits), 64, MaxHits, default(JobHandle));
            JobHandle.ScheduleBatchedJobs();
            pending = true;
            RaysCast += n;
        }

        /// <summary>Something large changed (a bridge fell): every tile in use is read again over the next seconds.</summary>
        public static void MarkStale()
        {
            Swarm.Join();
            foreach (Tile t in all) t.SampledAt = -1e9f;
            urgent = 600;
        }

        /// <summary>Leaves ray jobs finished and unread (mode switch).</summary>
        public static void Drop()
        {
            if (pending) { handle.Complete(); pending = false; }
            foreach (Tile t in flying) t.InJob = false;
            foreach (Tile t in jobTiles) t.InJob = false;
            flying.Clear(); jobTiles.Clear();
            resultsReady = false; built = false; fallsReady = false;
            falls.Clear();
        }

        /// <summary>New mission: the map is another one.</summary>
        public static void Clear()
        {
            Drop();
            tiles.Clear();
            all.Clear();
            while (wanted.TryDequeue(out _)) { }
            kinds.Clear();
            sweep = 0; urgent = 0;
        }

        public static void Dispose()
        {
            if (pending) { handle.Complete(); pending = false; }
            if (commands.IsCreated) commands.Dispose();
            if (hits.IsCreated) hits.Dispose();
        }
    }
}
