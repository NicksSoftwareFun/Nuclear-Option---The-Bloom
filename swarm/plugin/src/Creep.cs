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

        public static float Freshness(in CreepCell c) => Mathf.Clamp01(1f - (Time.time - c.LastFed) / FreshSeconds);

        public static void Feed(Vector3 g, float amount)
        {
            long k = Key(g);
            if (!Cells.TryGetValue(k, out CreepCell c)) c.Since = Time.time;
            c.Strength = Mathf.Min(1f, c.Strength + amount);
            c.LastFed = Time.time;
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

        /// <summary>Cells under flood water fade out over a few seconds (once a second).</summary>
        private static void Drown()
        {
            if (WaterManager.i == null) return;
            WaterManager.BurstWaterBlocks blocks = WaterManager.GetWaterBlocks();
            if (blocks.waterBlocks.Length == 0) return;
            Vector3 origin = Datum.originPosition;
            BurstDatum datum = Datum.GetBurstDatum();
            drowned.Clear();
            foreach (var kv in Cells)
            {
                if (!kv.Value.HasY || kv.Value.Y + 0.5f >= blocks.highestGlobalY) continue;
                int cx = (int)(kv.Key >> 32), cz = (int)(uint)kv.Key;
                Vector3 w = new Vector3((cx + 0.5f) * CellSize, kv.Value.Y + 0.3f, (cz + 0.5f) * CellSize) + origin;
                WaterManager.UnderwaterSource src = WaterManager.Burst_GetUnderwaterSource(datum, blocks, w, 0.5f);
                if (src.IsUnderwater && !src.IsSea) drowned.Add(kv.Key);
            }
            foreach (long k in drowned)
            {
                CreepCell c = Cells[k];
                c.Strength -= 0.3f;
                if (c.Strength <= 0f) Cells.Remove(k); else Cells[k] = c;
            }
        }

        /// <summary>Adds creep in a disc, falling off towards the rim, with a ragged edge.</summary>
        public static void FeedDisc(Vector3 g, float radius, float amount)
        {
            int r = Mathf.CeilToInt(radius / CellSize);
            int cx = Mathf.FloorToInt(g.x / CellSize), cz = Mathf.FloorToInt(g.z / CellSize);
            for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                {
                    float d = Mathf.Sqrt(dx * dx + dz * dz) * CellSize;
                    float edge = radius * (0.75f + 0.5f * Mathf.PerlinNoise((cx + dx) * 0.37f + 3.1f, (cz + dz) * 0.37f));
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
            if (now < nextTick) return;
            nextTick = now + 1f;
            if (Settings.CreepEnabled != null && !Settings.CreepEnabled.Value) return;

            Drown();

            // Creatures: a sample of the living feeds the ground under them.
            for (int i = 0; i < Swarm.HighWater; i += 4)
                if (Swarm.IsAlive(i)) Feed(Swarm.Pos[i], 0.012f);

            // Defenders' ground vehicles burn back the creep they sit on and drive over.
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (!(u is GroundVehicle) || u.disabled || Carriers.Is(u) || u.definition == null) continue;
                string vk = u.definition.jsonKey;
                if (vk != null && vk.StartsWith("Bloom_")) continue;
                Vector3 vg = u.transform.position - Datum.originPosition;
                long k = Key(vg);
                if (!Cells.TryGetValue(k, out CreepCell vc)) continue;
                vc.Strength -= 0.03f;
                if (vc.Strength <= 0f) Cells.Remove(k); else Cells[k] = vc;
            }

            // Hives: any unit whose key starts with Bloom_Hive or Bloom_Nest.
            Hives = 0;
            Vector3 origin = Datum.originPosition;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.definition == null) continue;
                string key = u.definition.jsonKey;
                if (key == null || !(key.StartsWith("Bloom_Hive") || key.StartsWith("Bloom_Nest"))) continue;
                if (key.StartsWith("Bloom_HiveBoulder")) continue;
                Hives++;
                int id = u.GetInstanceID();
                if (!hiveBorn.TryGetValue(id, out float born)) { born = now; hiveBorn[id] = born; }
                float radius = Mathf.Min(Settings.CreepHiveMaxRadius.Value, 40f + (now - born) * Settings.CreepHiveGrowth.Value);
                FeedDisc(u.transform.position - origin, radius, 0.08f);
                hiveSeen[id] = new HiveSeen { G = u.transform.position - origin, Radius = radius, Seen = now };
            }

            // A hive that is gone (destroyed or removed): its creep dies back outward from the centre over some seconds.
            deadHives.Clear();
            foreach (var kv in hiveSeen) if (kv.Value.Seen < now - 0.5f) deadHives.Add(kv.Key);
            foreach (int id in deadHives)
            {
                HiveSeen h = hiveSeen[id];
                hiveSeen.Remove(id); hiveBorn.Remove(id);
                Wither(h.G, h.Radius + 60f, now);
            }
            if (deadHives.Count > 0 || withering)
            {
                withering = false;
                scratch.Clear();
                foreach (var kv in Cells) if (kv.Value.WitherAt > 0f) { withering = true; if (now >= kv.Value.WitherAt) scratch.Add(kv.Key); }
                foreach (long k in scratch) Cells.Remove(k);
            }

            scratch.Clear();
            foreach (var kv in Cells) scratch.Add(kv.Key);

            // Spread: thick, fed creep creeps into its neighbours, a little faster downhill of noise.
            foreach (long k in scratch)
            {
                CreepCell c = Cells[k];
                if (c.Strength < 0.8f || now - c.LastFed > FreshSeconds) continue;
                int cx = (int)(k >> 32), cz = (int)(uint)k;
                for (int n = 0; n < 4; n++)
                {
                    int nx = cx + (n == 0 ? 1 : n == 1 ? -1 : 0), nz = cz + (n == 2 ? 1 : n == 3 ? -1 : 0);
                    float rate = 0.01f * (0.4f + Mathf.PerlinNoise(nx * 0.29f + 7.7f, nz * 0.29f + 1.3f));
                    long nk = Key(nx, nz);
                    Cells.TryGetValue(nk, out CreepCell m);
                    if (m.Strength >= c.Strength - 0.1f) continue;
                    m.Strength = Mathf.Min(1f, m.Strength + rate);
                    if (m.LastFed < c.LastFed - 30f) m.LastFed = c.LastFed - 30f;
                    Cells[nk] = m;
                }
            }

            // Decay: unfed cells recede, then vanish.
            scratch.Clear();
            foreach (var kv in Cells) scratch.Add(kv.Key);
            foreach (long k in scratch)
            {
                CreepCell c = Cells[k];
                if (now - c.LastFed < FreshSeconds) continue;
                c.Strength -= 0.01f;
                if (c.Strength <= 0f) Cells.Remove(k);
                else Cells[k] = c;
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
                n++;
            }
            withering = n > 0;
            SwarmPlugin.Log.LogInfo($"Creep: a hive at ({g.x:0},{g.z:0}) is gone, {n} cells die back over {WitherSeconds:0} s");
        }

        public static void Clear() { Cells.Clear(); hiveBorn.Clear(); hiveSeen.Clear(); withering = false; Scatter.Clear(); }
    }
}
