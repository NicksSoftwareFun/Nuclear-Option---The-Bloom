using System.Collections.Generic;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Bloom spawning buildings placed by the main mod (keys Bloom_Warren*, Bloom_Rookery*). Each opening is a pair of
    /// empty children named X_spawn (inside) and X_exit (outside). New crowd creatures near a warren run out of its
    /// tunnels one after another; new Skate flocks near a rookery lift out of its holes.
    /// </summary>
    public static class Nests
    {
        public struct Opening { public Transform In, Out; public float NextFree; }

        public class Nest
        {
            public Unit Unit;
            public bool Rookery;
            public readonly List<Opening> Openings = new List<Opening>();
            public int Next;
        }

        public static readonly List<Nest> All = new List<Nest>();
        private static float nextScan;
        public static int Poured, Lifted;

        /// <summary>Seconds between creatures leaving the same opening.</summary>
        private const float Gap = 0.12f;
        private const float TunnelSpeed = 14f;
        private const float UseRange = 900f;

        public static void Tick(float now)
        {
            if (now < nextScan) return;
            nextScan = now + 3f;
            All.RemoveAll(n => n.Unit == null || n.Unit.disabled);
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.definition == null) continue;
                string k = u.definition.jsonKey;
                if (k == null) continue;
                bool warren = k.StartsWith("Bloom_Warren"), rookery = k.StartsWith("Bloom_Rookery");
                if (!warren && !rookery) continue;
                bool known = false;
                foreach (Nest n in All) if (n.Unit == u) { known = true; break; }
                if (known) continue;
                var nest = new Nest { Unit = u, Rookery = rookery };
                var byName = new Dictionary<string, Transform>();
                foreach (Transform t in u.GetComponentsInChildren<Transform>(true)) byName[t.name] = t;
                foreach (var kv in byName)
                {
                    if (!kv.Key.EndsWith("_spawn")) continue;
                    string stem = kv.Key.Substring(0, kv.Key.Length - 6);
                    if (byName.TryGetValue(stem + "_exit", out Transform ex))
                    {
                        // The rookery's big middle openings are for the full Great Skates and Quillbacks.
                        if (rookery && (stem.StartsWith("GreatSkate") || stem.StartsWith("Quillback"))) continue;
                        nest.Openings.Add(new Opening { In = kv.Value, Out = ex });
                    }
                }
                if (nest.Openings.Count == 0) continue;
                All.Add(nest);
                BloomLog.Add($"{(rookery ? "Rookery" : "Warren")} found: {k} with {nest.Openings.Count} openings", true);
            }
        }

        private static Vector3 G(Transform t) => t.position - Datum.originPosition;

        private static Nest Nearest(Vector3 g, bool rookery)
        {
            Nest best = null;
            float bd = UseRange * UseRange;
            foreach (Nest n in All)
            {
                if (n.Rookery != rookery || n.Unit == null || n.Unit.disabled) continue;
                float d = (G(n.Unit.transform) - g).sqrMagnitude;
                if (d < bd) { bd = d; best = n; }
            }
            return best;
        }

        /// <summary>Sends a freshly spawned crowd creature out through the nearest warren, if one is close.</summary>
        public static bool PourOut(int i)
        {
            if (All.Count == 0) return false;
            Nest n = Nearest(Swarm.Pos[i], false);
            if (n == null) return false;
            float now = Time.time;
            // Pick the opening that frees up first, starting from the round-robin position.
            int pick = n.Next, cnt = n.Openings.Count;
            for (int k = 1; k < cnt; k++)
            {
                int j = (n.Next + k) % cnt;
                if (n.Openings[j].NextFree < n.Openings[pick].NextFree) pick = j;
            }
            n.Next = (pick + 1) % cnt;
            Opening o = n.Openings[pick];
            if (o.In == null || o.Out == null) return false;
            float start = Mathf.Max(now, o.NextFree);
            o.NextFree = start + Gap;
            n.Openings[pick] = o;
            Vector3 a = G(o.In), b = G(o.Out);
            Swarm.TunnelA[i] = a;
            Swarm.TunnelB[i] = b;
            Swarm.TunnelStart[i] = start;
            Swarm.TunnelSecs[i] = Mathf.Max(0.6f, (b - a).magnitude / TunnelSpeed);
            Swarm.EmergeStart[i] = -1f;
            Swarm.Pos[i] = a;
            Swarm.Pred[i] = a;
            Poured++;
            return true;
        }

        /// <summary>Places a new Skate in a rookery hole with an upward kick, if a rookery is close.</summary>
        public static bool LiftOut(Vector3 near, out Vector3 pos, out Vector3 vel)
        {
            pos = vel = Vector3.zero;
            if (All.Count == 0) return false;
            Nest n = Nearest(near, true);
            if (n == null) return false;
            Opening o = n.Openings[n.Next];
            n.Next = (n.Next + 1) % n.Openings.Count;
            if (o.In == null || o.Out == null) return false;
            Vector3 a = G(o.In), b = G(o.Out);
            pos = Vector3.Lerp(a, b, Random.value * 0.5f);
            vel = (b - a).normalized * Random.Range(20f, 30f) + Vector3.up * Random.Range(14f, 24f);
            Lifted++;
            return true;
        }
    }
}
