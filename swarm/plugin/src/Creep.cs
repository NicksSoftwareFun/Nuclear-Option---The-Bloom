using System.Collections.Generic;
using UnityEngine;

namespace TheBloom.Swarm
{
    internal struct CreepCell
    {
        public float Strength;   // 0..1
        public float LastFed;    // Time.time when a creature or corpse last fed it
        public float Y;          // ground height last seen there (global), for the flood check
        public bool HasY;
        public float Since;      // Time.time the cell was first creeped (for the scatter that grows on old creep)
        public float WitherAt;   // >0: the hive feeding it died; the cell goes at this time
    }

    /// <summary>
    /// Coarse creep grid, one cell per 20 m. Corpses add strength where they fall.
    /// Freshness (1 when fed in the last few seconds, 0 after about 150 s unfed)
    /// drives the grey receding look in the creep shader. Drawing the creep is
    /// separate work that reads this grid.
    /// </summary>
    internal static class Creep
    {
        public const float CellSize = 20f;
        public const float FreshSeconds = 150f;
        public static readonly Dictionary<long, CreepCell> Cells = new Dictionary<long, CreepCell>();
        public static int CellCount => Cells.Count;

        public static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        private static long Key(Vector3 g) =>
            Key(Mathf.FloorToInt(g.x / CellSize), Mathf.FloorToInt(g.z / CellSize));

        public static void OnCorpse(Vector3 g)
        {
            long k = Key(g);
            Cells.TryGetValue(k, out CreepCell c);
            c.Strength = Mathf.Min(1f, c.Strength + 0.08f);
            c.LastFed = Time.time;
            Cells[k] = c;
        }

        public static float Freshness(in CreepCell c) => Freshness(c, Time.time);
        public static float Freshness(in CreepCell c, float now) => Mathf.Clamp01(1f - (now - c.LastFed) / FreshSeconds);

        public static void Feed(Vector3 g, float amount) => Feed(g, amount, Time.time);
        public static void Feed(Vector3 g, float amount, float now)
        {
            long k = Key(g);
            if (!Cells.TryGetValue(k, out CreepCell c)) c.Since = now;
            c.Strength = Mathf.Min(1f, c.Strength + amount);
            c.LastFed = now;
            c.Y = g.y; c.HasY = true;
            Cells[k] = c;
        }

        /// <summary>Flood water tears up the creep where it carries creatures off.</summary>
        public static void Wash(Vector3 g)
        {
            int cx = Mathf.FloorToInt(g.x / CellSize), cz = Mathf.FloorToInt(g.z / CellSize);
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    long k = Key(cx + dx, cz + dz);
                    if (!Cells.TryGetValue(k, out CreepCell c)) continue;
                    c.Strength -= dx == 0 && dz == 0 ? 0.5f : 0.2f;
                    if (c.Strength <= 0f) Cells.Remove(k); else Cells[k] = c;
                }
        }

        private static readonly List<long> drowned = new List<long>();

        // Flood check for one cell (set up once a frame by the sliced pass below).
        private static bool floodReady;
        private static WaterManager.BurstWaterBlocks floodBlocks;
        private static BurstDatum floodDatum;
        private static Vector3 floodOrigin;

        private static void PrepareFlood()
        {
            floodReady = false;
            if (WaterManager.i == null) return;
            floodBlocks = WaterManager.GetWaterBlocks();
            if (floodBlocks.waterBlocks.Length == 0) return;
            floodOrigin = Datum.originPosition;
            floodDatum = Datum.GetBurstDatum();
            floodReady = true;
        }

        private static bool Flooded(long key, in CreepCell c)
        {
            if (!floodReady || !c.HasY || c.Y + 0.5f >= floodBlocks.highestGlobalY) return false;
            int cx = (int)(key >> 32), cz = (int)(uint)key;
            Vector3 w = new Vector3((cx + 0.5f) * CellSize, c.Y + 0.3f, (cz + 0.5f) * CellSize) + floodOrigin;
            WaterManager.UnderwaterSource src = WaterManager.Burst_GetUnderwaterSource(floodDatum, floodBlocks, w, 0.5f);
            return src.IsUnderwater && !src.IsSea;
        }

        /// <summary>Adds creep in a disc, falling off towards the rim, with a ragged edge.</summary>
        /// <summary>Bloom buildings that grow creep around themselves: hives, nests, warrens, rookeries and the colony structures.</summary>
        public static bool IsHive(string key)
        {
            if (!key.StartsWith("Bloom_", System.StringComparison.Ordinal) || key.StartsWith("Bloom_HiveBoulder", System.StringComparison.Ordinal)) return false;
            return key.StartsWith("Bloom_Hive", System.StringComparison.Ordinal) || key.StartsWith("Bloom_Nest", System.StringComparison.Ordinal)
                || key == "Bloom_Warren" || key == "Bloom_Rookery" || key == "Bloom_CoralSpire" || key == "Bloom_SmokerVents" || key == "Bloom_AcidWell";
        }

        public static void FeedDisc(Vector3 g, float radius, float amount)
        {
            int r = Mathf.CeilToInt(radius / CellSize);
            int cx = Mathf.FloorToInt(g.x / CellSize), cz = Mathf.FloorToInt(g.z / CellSize);
            for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                {
                    float d = Mathf.Sqrt(dx * dx + dz * dz) * CellSize;
                    float edge = radius * (0.75f + 0.5f * Noise.At((cx + dx) * 0.37f + 3.1f, (cz + dz) * 0.37f));
                    if (d > edge) continue;
                    long k = Key(cx + dx, cz + dz);
                    if (!Cells.TryGetValue(k, out CreepCell c)) c.Since = Time.time;
                    c.Strength = Mathf.Min(1f, c.Strength + amount * (1f - 0.6f * d / edge));
                    c.LastFed = Time.time;
                    if (!c.HasY) { c.Y = g.y; c.HasY = true; }
                    Cells[k] = c;
                }
        }

        private static float nextTick;
        private static readonly List<long> scratch = new List<long>();
        private static readonly Dictionary<int, float> hiveBorn = new Dictionary<int, float>();
        private struct HiveSeen { public Vector3 G; public float Radius; public float Seen; }
        private static readonly Dictionary<int, HiveSeen> hiveSeen = new Dictionary<int, HiveSeen>();
        private static readonly List<int> deadHives = new List<int>();
        /// <summary>Seconds for the creep of a destroyed hive to die back from its centre to its edge.</summary>
        public const float WitherSeconds = 14f;
        public static int Hives;

        /// <summary>
        /// Once a second: living creatures feed the cell they stand on, hives spread a disc that
        /// grows over time, and cells unfed for longer than FreshSeconds shrink and vanish.
        /// </summary>
        public static void Tick()
        {
            float now = Time.time;
            long tq = Prof.Now;
            if (Settings.CreepEnabled == null || Settings.CreepEnabled.Value)
            {
                TickSlice(now);
                // Hive discs, one hive a frame: all at once they made a 6-14 ms hitch every second (stress80k5).
                if (discs.Count > 0)
                {
                    Vector4 d = discs[discs.Count - 1];
                    discs.RemoveAt(discs.Count - 1);
                    FeedDisc(new Vector3(d.x, d.y, d.z), d.w, 0.2f);
                }
            }
            Parts[0] += Prof.Now - tq;
            if (now < nextTick) return;
            tq = Prof.Now;
            try { Second(now); } finally { long el = Prof.Now - tq; Parts[1] += el; if (el > SecondMax) SecondMax = el; }
        }

        /// <summary>Timer ticks: sliced pass, once-a-second work; plus parts of the latter.</summary>
        public static readonly long[] Parts = new long[7];
        public static long SecondMax;

        private static void Second(float now)
        {
            long tq = Prof.Now;
            nextTick = now + 1f;
            if (Settings.CreepEnabled != null && !Settings.CreepEnabled.Value) return;
            tq = Prof.Now;

            // Creatures: a sample of the living feeds the ground under them (at most a few thousand
            // samples a second, each worth more when there are many creatures).
            int hw = Swarm.HighWater;
            int stride = Mathf.Max(4, hw / 3000);
            float feed = 0.012f * stride / 4f;
            for (int i = (int)(now * 7f) % stride; i < hw; i += stride)
                if (Swarm.IsAlive(i)) Feed(Swarm.Pos[i], feed, now);

            Parts[2] += Prof.Now - tq; tq = Prof.Now;
            // Defenders' ground vehicles burn back the creep they sit on and drive over.
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (!(u is GroundVehicle) || u.disabled || Carriers.Is(u) || u.definition == null) continue;
                string vk = u.definition.jsonKey;
                if (vk != null && vk.StartsWith("Bloom_", System.StringComparison.Ordinal)) continue;
                Vector3 vg = u.transform.position - Datum.originPosition;
                long k = Key(vg);
                if (!Cells.TryGetValue(k, out CreepCell vc)) continue;
                vc.Strength -= 0.03f;
                if (vc.Strength <= 0f) Cells.Remove(k); else Cells[k] = vc;
            }

            Parts[3] += Prof.Now - tq; tq = Prof.Now;
            // Hives: any unit whose key starts with Bloom_Hive or Bloom_Nest.
            Hives = 0;
            discs.Clear();
            Vector3 origin = Datum.originPosition;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.definition == null) continue;
                string key = u.definition.jsonKey;
                if (key == null || !IsHive(key)) continue;
                Hives++;
                int id = u.GetInstanceID();
                if (!hiveBorn.TryGetValue(id, out float born)) { born = now; hiveBorn[id] = born; }
                // A hive building first floods its own footprint and 250 m around it at 8 m/s, then keeps spreading at the normal rate.
                float start = 40f + (u.definition.length > 0f ? u.definition.length * 0.5f : 0f);
                float age = now - born, fastFor = 250f / 8f;
                float radius = age < fastFor ? start + age * 8f : start + 250f + (age - fastFor) * Settings.CreepHiveGrowth.Value;
                radius = Mathf.Min(Mathf.Max(Settings.CreepHiveMaxRadius.Value, start + 250f), radius);
                discs.Add(new Vector4(u.transform.position.x - origin.x, u.transform.position.y - origin.y, u.transform.position.z - origin.z, radius)); // fed one per frame
                hiveSeen[id] = new HiveSeen { G = u.transform.position - origin, Radius = radius, Seen = now };
            }

            Parts[4] += Prof.Now - tq; tq = Prof.Now;
            // A hive that is gone (destroyed or removed): its creep dies back outward from the centre over some seconds.
            deadHives.Clear();
            foreach (var kv in hiveSeen) if (kv.Value.Seen < now - 0.5f) deadHives.Add(kv.Key);
            foreach (int id in deadHives)
            {
                HiveSeen h = hiveSeen[id];
                hiveSeen.Remove(id); hiveBorn.Remove(id);
                Wither(h.G, h.Radius + 60f, now);
            }
            if (witherList.Count > 0)
            {
                int w = 0;
                for (int j = 0; j < witherList.Count; j++)
                {
                    long k = witherList[j];
                    if (!Cells.TryGetValue(k, out CreepCell wc) || wc.WitherAt <= 0f) continue;
                    if (now >= wc.WitherAt) { Cells.Remove(k); continue; }
                    witherList[w++] = k;
                }
                witherList.RemoveRange(w, witherList.Count - w);
            }
            withering = witherList.Count > 0;

            Parts[5] += Prof.Now - tq; tq = Prof.Now;
            // Start the next pass of spread, decay and flood over all cells once the last one is done.
            if (sliceAt >= slice.Count)
            {
                // Publish this pass's chunk sums.
                FlushChunk();
                var done = chunkNext; chunkNext = ChunkSums; chunkNext.Clear(); ChunkSums = done; ChunkSumsVersion++;
                slice.Clear();
                foreach (var kv in Cells) slice.Add(kv.Key);
                sliceAt = 0;
                passNo++;
                sliceRate = Mathf.Clamp(now - sliceStart, 0.5f, 4f); // seconds this pass stands for
                sliceStart = now;
            }
            Parts[6] += Prof.Now - tq;
        }

        private static readonly List<Vector4> discs = new List<Vector4>();

        /// <summary>
        /// Creep strength and freshness summed per draw chunk, gathered by the sliced pass and published when a
        /// pass ends. The renderer used to sum all cells itself once a second (15-24 ms at 90k creatures).
        /// x = strength, y = freshness * strength.
        /// </summary>
        public static Dictionary<long, Vector2> ChunkSums = new Dictionary<long, Vector2>();
        public static int ChunkSumsVersion;
        private static Dictionary<long, Vector2> chunkNext = new Dictionary<long, Vector2>();
        private static readonly int perChunk = Mathf.RoundToInt(CreepRenderer.ChunkSize / CellSize);

        private static long lastChunk = long.MinValue;
        private static Vector2 lastSum;

        // Cells come in runs from the same chunk, so the sum is kept locally and written once per run.
        private static void AddToChunk(long k, CreepCell c, float now)
        {
            int cx = (int)(k >> 32), cz = (int)(uint)k;
            long ck = ((long)FloorDiv(cx, perChunk) << 32) | (uint)FloorDiv(cz, perChunk);
            if (ck != lastChunk) { FlushChunk(); lastChunk = ck; chunkNext.TryGetValue(ck, out lastSum); }
            lastSum.x += c.Strength;
            lastSum.y += Freshness(c, now) * c.Strength;
        }

        private static void FlushChunk()
        {
            if (lastChunk != long.MinValue) chunkNext[lastChunk] = lastSum;
            lastChunk = long.MinValue;
        }

        private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        /// <summary>Cells dying back after their hive was destroyed (so they need not be searched for each second).</summary>
        private static readonly List<long> witherList = new List<long>();
        private static readonly List<long> slice = new List<long>();
        private static int passNo;
        private static int sliceAt;
        private static float sliceStart, sliceRate = 1f;

        /// <summary>
        /// Spread, decay and flood for a share of the cells each frame. Done all at once every second it
        /// took 100 ms or more with tens of thousands of creatures (stress80k).
        /// </summary>
        private static void TickSlice(float now)
        {
            if (sliceAt >= slice.Count) return;
            int n = Mathf.Max(200, slice.Count / 80); // a pass over about 80 frames: creep grows in coarser steps for half the per-frame cost
            int end = Mathf.Min(slice.Count, sliceAt + n);
            // Flood water is checked on every 4th pass only (the check was most of this pass's time).
            bool floodPass = (passNo & 3) == 0;
            if (floodPass) PrepareFlood(); else floodReady = false;
            float r = sliceRate;
            for (; sliceAt < end; sliceAt++)
            {
                long k = slice[sliceAt];
                if (!Cells.TryGetValue(k, out CreepCell c)) continue;
                AddToChunk(k, c, now);
                if (Flooded(k, c))
                {
                    c.Strength -= 0.3f * r * 4f;
                    if (c.Strength <= 0f) { Cells.Remove(k); continue; }
                    Cells[k] = c;
                }
                if (now - c.LastFed >= FreshSeconds)
                {
                    // Unfed: recede, then vanish.
                    c.Strength -= 0.01f * r;
                    if (c.Strength <= 0f) Cells.Remove(k); else Cells[k] = c;
                    continue;
                }
                // Spread: thick, fed creep creeps into its neighbours, a little faster downhill of noise.
                if (c.Strength < 0.8f) continue;
                int cx = (int)(k >> 32), cz = (int)(uint)k;
                for (int q = 0; q < 4; q++)
                {
                    int nx = cx + (q == 0 ? 1 : q == 1 ? -1 : 0), nz = cz + (q == 2 ? 1 : q == 3 ? -1 : 0);
                    float rate = 0.01f * r * (0.4f + Noise.At(nx * 0.29f + 7.7f, nz * 0.29f + 1.3f));
                    long nk = Key(nx, nz);
                    Cells.TryGetValue(nk, out CreepCell m);
                    if (m.Strength >= c.Strength - 0.1f) continue;
                    m.Strength = Mathf.Min(1f, m.Strength + rate);
                    if (m.LastFed < c.LastFed - 30f) m.LastFed = c.LastFed - 30f;
                    Cells[nk] = m;
                }
            }
        }

        private static bool withering;

        private static void Wither(Vector3 g, float radius, float now)
        {
            scratch.Clear();
            foreach (var kv in Cells) scratch.Add(kv.Key);
            int n = 0;
            foreach (long k in scratch)
            {
                int cx = (int)(k >> 32), cz = (int)(uint)k;
                float dx = (cx + 0.5f) * CellSize - g.x, dz = (cz + 0.5f) * CellSize - g.z;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d > radius) continue;
                // Another living hive still feeds this ground: leave it.
                bool fed = false;
                foreach (var h in hiveSeen.Values)
                {
                    float hx = (cx + 0.5f) * CellSize - h.G.x, hz = (cz + 0.5f) * CellSize - h.G.z;
                    if (hx * hx + hz * hz < h.Radius * h.Radius) { fed = true; break; }
                }
                if (fed) continue;
                CreepCell c = Cells[k];
                c.WitherAt = now + 1f + d / Mathf.Max(1f, radius) * WitherSeconds + Random.Range(0f, 1.5f);
                Cells[k] = c;
                witherList.Add(k);
                n++;
            }
            withering = witherList.Count > 0;
            SwarmPlugin.Log.LogInfo($"Creep: a hive at ({g.x:0},{g.z:0}) is gone, {n} cells die back over {WitherSeconds:0} s");
        }

        public static void Clear() { lastChunk = long.MinValue; Cells.Clear(); witherList.Clear(); chunkNext.Clear(); ChunkSums.Clear(); ChunkSumsVersion++; slice.Clear(); sliceAt = 0; hiveBorn.Clear(); hiveSeen.Clear(); withering = false; Scatter.Clear(); }
    }
}
