using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Ground height for every creature from one batched raycast job per frame.
    /// The job is scheduled at the end of a tick and read at the start of the next.
    /// </summary>
    internal static class Terrain
    {
        private const float RayStart = 60f;
        private const float RayLength = 200f;
        internal const int WaterLayer = 4;

        private static NativeArray<RaycastCommand> commands;
        private static NativeArray<RaycastHit> hits;
        private static readonly int[] rayOwner = new int[Swarm.Capacity];
        private static readonly bool[] fresh = new bool[Swarm.Capacity];
        private static int rayCount;
        private static JobHandle handle;
        private static bool pending;
        private static Vector3 originAtSchedule;
        private static int frame;

        private static readonly System.Collections.Generic.Dictionary<int, bool> waterById = new System.Collections.Generic.Dictionary<int, bool>();
        private static readonly System.Collections.Generic.Dictionary<int, bool> landById = new System.Collections.Generic.Dictionary<int, bool>(); // terrain mesh, not an object on it

        public static void MarkFresh(int i) => fresh[i] = true;

        private static void Ensure()
        {
            if (commands.IsCreated) return;
            commands = new NativeArray<RaycastCommand>(Swarm.Capacity, Allocator.Persistent);
            hits = new NativeArray<RaycastHit>(Swarm.Capacity, Allocator.Persistent);
        }

        private static readonly byte[] later = new byte[Swarm.Capacity];

        public static void Complete()
        {
            if (!pending) return;
            handle.Complete();
            pending = false;
            float oy = originAtSchedule.y;
            Roads.Prepare();
            // Worker threads take the plain cases; falls and first sightings of a collider go to the main thread.
            int n = rayCount;
            Par.For(n, 2048, (a, b) => { for (int k = a; k < b; k++) later[k] = (byte)Apply(k, oy, true); });
            for (int k = 0; k < n; k++) if (later[k] != 0) Apply(k, oy, false);
        }

        private static int Apply(int k, float oy, bool worker)
        {
            int i = rayOwner[k];
            if (Swarm.State[i] == CreatureState.Free) return 0;
            RaycastHit h = hits[k];
            // Reading h.collider is a Unity call per creature; the collider id is plain data.
#pragma warning disable 618
            int cid = h.colliderInstanceID;
#pragma warning restore 618
            if (cid == 0)
            {
                // Nothing below within reach: open deep water (the sea has no collider) or past a broken edge.
                // Fall instead of walking on at the old height (Nick 12-27: a pack ran in mid-air over the bay).
                CreatureState st = Swarm.State[i];
                if ((st == CreatureState.Moving || st == CreatureState.Clinging) && Swarm.Pos[i].y > 1f && !Roads.DeckHeight(Swarm.Pos[i], out _))
                {
                    if (worker) return 1;
                    fresh[i] = false;
                    Swarm.Launch(i, Swarm.Vel[i] * 0.5f);
                }
                else if (st == CreatureState.Corpse) Swarm.GroundY[i] = 0f;
                return 0;
            }
            bool wet;
            bool known;
            bool land;
            known = waterById.TryGetValue(cid, out wet) && landById.TryGetValue(cid, out land); // written only in the main-thread pass
            if (!known)
            {
                if (worker) return 2;
                Collider c = h.collider;
                wet = c != null && c.gameObject.layer == WaterLayer;
                if (waterById.Count > 20000) { waterById.Clear(); landById.Clear(); }
                waterById[cid] = wet;
                landById[cid] = !wet && Scatter.IsGround(c);
            }
            landById.TryGetValue(cid, out land);
            Swarm.InWater[i] = wet;
            float y = h.point.y - oy;
            // Global sea level is y = 0.
            if (y < 0f) { y = 0f; Swarm.InWater[i] = true; }
            // A sudden drop while on a bridge means a gap in the deck collider: stay on the road surface.
            // On a bridge (and not already down in the water under it) never sink below the road surface.
            float was = fresh[i] ? Swarm.Pos[i].y : Swarm.GroundY[i];
            bool onDeck = Roads.DeckHeight(Swarm.Pos[i], out float deck);
            if (y < was + 1f && onDeck && y < deck - 0.5f && was > deck - 10f)
            {
                y = deck;
                Swarm.InWater[i] = false;
            }
            // Cables, towers and railings are colliders too: on a deck nothing above the road surface is ground.
            // In Nick's game (12-27) creatures walked up the bridge cables to 200 m and the packs jammed behind them.
            if (onDeck && was > deck - 10f && y > deck + 2.5f) y = deck;
            // Anywhere else, a sudden step up of more than a few metres is an obstacle top, not ground to stand on.
            // The terrain itself is always ground: on steep hillsides with far creatures sampled every few frames the
            // rise between samples passed 6 m and packs crawled up a slope at 1-4 m/s (playtest 12-28, west of Feldspar).
            if (!fresh[i] && !land && y > was + 6f && Swarm.State[i] == CreatureState.Moving) y = was;
            Swarm.GroundY[i] = y;
            if (fresh[i])
            {
                fresh[i] = false;
                Swarm.Pos[i].y = Swarm.InWater[i] ? y - Swarm.WaterSink : y;
            }
            return 0;
        }

        public static void Schedule()
        {
            Ensure();
            Vector3 origin = Datum.originPosition;
            originAtSchedule = origin;
            int mask = (1 << PhysicsLayers.Statics) | (1 << WaterLayer);
            var query = new QueryParameters(mask, false, QueryTriggerInteraction.Ignore, false);
            frame++;
            int n = 0;
            int hw = Swarm.HighWater;
            for (int i = 0; i < hw; i++)
            {
                CreatureState s = Swarm.State[i];
                if (s == CreatureState.Free) continue;
                // Corpses and clinging creatures only need an occasional sample.
                if (!fresh[i] && s != CreatureState.Moving && ((i + frame) & 7) != 0) continue;
                // Far creatures move every few frames, so they need ground only as often.
                if (!fresh[i] && s == CreatureState.Moving && Swarm.Far[i] && ((i + frame) & (Swarm.FarStride - 1)) != 0) continue;
                // Near creatures: every other frame is plenty (they move under a metre a frame; heights are smoothed).
                if (!fresh[i] && s == CreatureState.Moving && !Swarm.Far[i] && ((i + frame) & 1) != 0) continue;
                rayOwner[n++] = i;
            }
            // One command built the normal way (its constructor asks Unity for the physics scene), then copied:
            // the constructor per creature was a Unity call each.
            RaycastCommand template = new RaycastCommand(Vector3.zero, Vector3.down, query, RayLength);
            Roads.Prepare();
            var cmds = commands;
            Par.For(n, 4096, (a, b) =>
            {
                for (int k = a; k < b; k++)
                {
                    int i = rayOwner[k];
                    Vector3 p = Swarm.Pos[i] + origin;
                    p.y = Mathf.Max(p.y, Swarm.GroundY[i] + origin.y) + RayStart;
                    // Under a bridge the ray starts below the deck and its girders, or it lands on them and the
                    // creature is held up there or floats at its old height (Nick 12-28 20:13).
                    Vector3 g = Swarm.Pos[i];
                    if (Roads.DeckHeight(g, out float deck) && g.y < deck - 12f)
                        p.y = Mathf.Max(g.y + origin.y + 3f, Mathf.Min(p.y, deck - 15f + origin.y));
                    RaycastCommand c = template;
                    c.from = p;
                    cmds[k] = c;
                }
            });
            rayCount = n;
            if (n == 0) return;
            var cmdSlice = commands.GetSubArray(0, n);
            var hitSlice = hits.GetSubArray(0, n);
            handle = RaycastCommand.ScheduleBatch(cmdSlice, hitSlice, 32, 1, default(JobHandle));
            JobHandle.ScheduleBatchedJobs(); // start the workers now rather than at the next sync point
            pending = true;
        }

        public static void Dispose()
        {
            if (pending) { handle.Complete(); pending = false; }
            if (commands.IsCreated) commands.Dispose();
            if (hits.IsCreated) hits.Dispose();
        }
    }
}
