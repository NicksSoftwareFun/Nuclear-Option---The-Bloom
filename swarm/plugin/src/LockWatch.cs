using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Test log for Bloom aircraft units (Great Skate, Quillback): every 3 s, how many are flying
    /// and which missiles are guiding on them, so a run shows whether radar and IR weapons lock them.
    /// </summary>
    internal static class LockWatch
    {
        private static float next;
        private static readonly HashSet<int> seenMissiles = new HashSet<int>();
        private static readonly HashSet<int> deadLogged = new HashSet<int>();
        private static Dictionary<int, string> lastAlive = new Dictionary<int, string>();
        private static readonly Dictionary<string, int> launchedByType = new Dictionary<string, int>();

        public static void Tick()
        {
            float now = Time.time;
            if (now < next) return;
            next = now + 3f;
            var bloom = new Dictionary<PersistentID, Aircraft>();
            int alive = 0;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (!(u is Aircraft a) || a.definition == null || Carriers.Is(a)) continue;
                string k = a.definition.jsonKey;
                if (k == null || !k.StartsWith("Bloom_") || k.EndsWith("Carrier")) continue;
                if (a.disabled)
                {
                    if (deadLogged.Add(a.GetInstanceID())) SwarmPlugin.Log.LogInfo($"LOCKS {k} {a.unitName} destroyed");
                    continue;
                }
                alive++;
                bloom[a.persistentID] = a;
            }
            // Units that dropped out of the registry since the last scan count as destroyed too.
            var nowAlive = new Dictionary<int, string>();
            foreach (Aircraft a in bloom.Values) nowAlive[a.GetInstanceID()] = a.definition.jsonKey + " " + a.unitName;
            foreach (var kv in lastAlive)
                if (!nowAlive.ContainsKey(kv.Key) && deadLogged.Add(kv.Key)) SwarmPlugin.Log.LogInfo($"LOCKS {kv.Value} destroyed");
            lastAlive = nowAlive;
            if (bloom.Count == 0 && seenMissiles.Count == 0) return;
            int guiding = 0;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (!(u is Missile m) || m.disabled) continue;
                if (!bloom.TryGetValue(m.targetID, out Aircraft tgt)) continue;
                guiding++;
                if (seenMissiles.Add(m.GetInstanceID()))
                {
                    string type = m.definition != null ? m.definition.jsonKey : m.name;
                    launchedByType.TryGetValue(type, out int n);
                    launchedByType[type] = n + 1;
                    SwarmPlugin.Log.LogInfo($"LOCKS {type} launched at {tgt.definition.jsonKey} {tgt.unitName}");
                }
            }
            var sb = new StringBuilder();
            foreach (var kv in launchedByType) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
            SwarmPlugin.Log.LogInfo($"LOCKS diag bloomAircraft={alive} missilesGuiding={guiding} launchedTotal={seenMissiles.Count} byType: {sb}");
        }
    }
}
