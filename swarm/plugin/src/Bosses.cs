using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Bosses and their escorts (Nick 12-29 19:26-19:28). A boss comes with large animals that guard it and a few crowd packs that follow it.
    /// The Dreadmaw gets two guard flocks instead of the packs; one that comes from the sea also brings Riptail packs that swim beside it.
    /// Once the Dreadmaw is ashore, crowd packs near it drop what they were walking to and follow it on its rampage.
    /// All places here are in the map's coordinates (scene position minus the origin).
    /// </summary>
    internal static class Bosses
    {
        private static float nextFollowLog;
        public const string Dreadmaw = "Bloom_Dreadmaw";
        private static readonly HashSet<string> keys = new HashSet<string> { Dreadmaw, "Bloom_BrineTyrant" };
        private const float FollowReach = 1500f, EscortReach = 900f, DeepWater = 6f;
        private static readonly HashSet<Unit> escorted = new HashSet<Unit>();
        private static readonly Dictionary<Unit, List<Pack>> escorts = new Dictionary<Unit, List<Pack>>();
        private static readonly List<Unit> bosses = new List<Unit>();
        private static float nextTick;

        public static void Reset() { escorted.Clear(); escorts.Clear(); bosses.Clear(); }

        /// <summary>True for a boss unit (the hivemind never pulls one back and sends at most one).</summary>
        public static bool IsBoss(Unit u) => u != null && u.definition != null && u.definition.jsonKey != null && keys.Contains(u.definition.jsonKey);

        /// <summary>True for a crowd pack escorting or following a living boss.</summary>
        public static bool IsEscort(Pack p)
        {
            foreach (var kv in escorts) if (kv.Key != null && !kv.Key.disabled && kv.Value.Contains(p)) return true;
            return false;
        }

        public static void Tick(float now)
        {
            if (now < nextTick || NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
            nextTick = now + 3f;
            bosses.Clear();
            foreach (Unit u in UnitRegistry.allUnits)
                if (u != null && !u.disabled && u.definition != null && u.definition.jsonKey != null && keys.Contains(u.definition.jsonKey)) bosses.Add(u);
            foreach (Unit b in bosses)
            {
                if (escorted.Add(b))
                {
                    try { Escort(b); }
                    catch (System.Exception e) { SwarmPlugin.Log.LogError("Boss escort: " + e); }
                }
                Lead(b);
            }
            // forget dead ones, their packs go back to their own business
            var gone = new List<Unit>();
            foreach (var kv in escorts) if (kv.Key == null || kv.Key.disabled) gone.Add(kv.Key);
            foreach (var g in gone) { foreach (Pack p in escorts[g]) if (!p.Dead) p.HasGoal = false; escorts.Remove(g); }
        }

        private static Vector3 G(Unit u) => u.transform.position - Datum.originPosition;

        // how deep the water is under a map position (0 on land)
        private static float Depth(Vector3 g)
        {
            Vector3 o = Datum.originPosition;
            float sea = Datum.LocalSeaY - o.y;
            if (!Physics.Raycast(new Vector3(g.x + o.x, 4000f + o.y, g.z + o.z), Vector3.down, out RaycastHit h, 9000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)) return 999f;
            return Mathf.Max(0f, sea - (h.point.y - o.y));
        }

        private static void Escort(Unit boss)
        {
            FactionHQ hq = boss.NetworkHQ;
            Spawner sp = NetworkSceneSingleton<Spawner>.i;
            if (hq == null || sp == null) return;
            Vector3 at = G(boss);
            bool sea = Depth(at) > DeepWater, dread = boss.definition.jsonKey == Dreadmaw;
            var mine = new List<Pack>();
            escorts[boss] = mine;
            // guards: big animals ashore, Snapjaws at sea
            string[] guards = sea ? new[] { "Bloom_Snapjaw", "Bloom_Snapjaw" } : new[] { "Bloom_Ironback", "Bloom_Matron", "Bloom_Ironback" };
            int made = 0;
            for (int k = 0; k < guards.Length; k++)
            {
                UnitDefinition def = Carriers.FindByKey(guards[k]);
                if (def == null || def.unitPrefab == null) continue;
                float ang = boss.transform.eulerAngles.y + (k % 2 == 0 ? 1f : -1f) * (70f + 30f * (k / 2));
                Vector3 p = at + Quaternion.Euler(0f, ang, 0f) * Vector3.forward * (boss.definition.length * 0.6f + 25f + 20f * k);
                Quaternion face = Quaternion.Euler(0f, boss.transform.eulerAngles.y, 0f);
                if (sea)
                {
                    if (Depth(p) < 10f) continue;
                    p.y = Datum.LocalSeaY - Datum.originPosition.y;
                    if (sp.SpawnShip(def.unitPrefab, new GlobalPosition(p), face, hq, null, 0.8f, false) != null) made++;
                }
                else
                {
                    if (Depth(p) > 1f) continue;
                    p.y = GroundY(p) + def.spawnOffset.y;
                    var v = sp.SpawnVehicle(def.unitPrefab, new GlobalPosition(p), face, Vector3.zero, hq, null, 0.8f, false, null);
                    if (v != null) { v.MoveFromDepot(); made++; }
                }
            }
            string extra = "";
            if (dread)
            {
                for (int k = 0; k < 2; k++)
                {
                    Flock f = Flocks.Spawn(at + new Vector3(Random.Range(-200f, 200f), 170f + 30f * k, Random.Range(-200f, 200f)), 50);
                    if (f != null) f.Guard = boss;
                }
                extra = " and 2 guard flocks";
                if (sea) extra += $", {SpawnRiders(boss, mine, 3)} Riptail packs";
            }
            else if (!sea)
            {
                Director.SpawnPacks(at - boss.transform.forward * 80f, 3, 60, true, at, Settings.RunSpeed.Value);
                mine.AddRange(Director.LastSpawned);
                extra = $", {mine.Count} packs";
            }
            BloomLog.Add($"BOSS {boss.unitName} {(sea ? "at sea" : "ashore")}: {made} guards{extra}");
        }

        // Crowd packs that swim beside a boss at sea. They are Riptails where the swarm knows that kind.
        private static int SpawnRiders(Unit boss, List<Pack> into, int packs)
        {
            Vector3 at = G(boss);
            int before = into.Count;
            for (int k = 0; k < packs; k++)
            {
                Vector3 p = at + Quaternion.Euler(0f, k * 120f + 40f, 0f) * Vector3.forward * (boss.definition.length * 0.7f + 30f);
                if (Depth(p) < 2f) continue;
                p.y = Datum.LocalSeaY - Datum.originPosition.y;
                Director.LastSpawned.Clear();
                Riptail.Next = true;
                Director.SpawnPacks(p, 1, Riptail.PackSize, true, at, Riptail.SwimSpeed);
                Riptail.Next = false;
                into.AddRange(Director.LastSpawned);
            }
            return into.Count - before;
        }

        // Escort packs keep to the boss. Once the Dreadmaw is ashore every pack near it follows it on its rampage.
        private static void Lead(Unit boss)
        {
            Vector3 at = G(boss), ahead = at + boss.transform.forward * Mathf.Max(60f, boss.definition.length);
            if (escorts.TryGetValue(boss, out var mine))
                foreach (Pack p in mine) if (!p.Dead && !p.Garrison) { p.HasGoal = true; p.Goal = ahead; }
            if (boss.definition.jsonKey != Dreadmaw || Depth(at) > 1f) return;
            int joined = 0;
            foreach (Pack p in Director.Packs)
            {
                if (p.Dead || p.Garrison || p.Members.Count == 0) continue;
                Vector3 d = p.Centroid - at; d.y = 0f;
                if (d.sqrMagnitude > FollowReach * FollowReach) continue;
                if (!p.HasGoal || (p.Goal - ahead).sqrMagnitude > 100f * 100f) joined++;
                p.HasGoal = true;
                p.Goal = ahead;
            }
            if (joined > 0 && Time.time > nextFollowLog) { nextFollowLog = Time.time + 30f; BloomLog.Add($"{joined} packs follow {boss.unitName}"); }
        }

        /// <summary>A boss for a wave: from the sea on a flank where there is open water, else beside the source. Map coordinates.</summary>
        public static bool Spawn(string key, Vector3 source, FactionHQ hq)
        {
            UnitDefinition def = Carriers.FindByKey(key);
            Spawner sp = NetworkSceneSingleton<Spawner>.i;
            if (def == null || def.unitPrefab == null || hq == null || sp == null) { BloomLog.Add("swarmboss: no unit " + key); return false; }
            int ti = Targets.Nearest(source, 1e7f, null);
            Vector3 home = ti >= 0 ? Targets.Entries[ti].Pos : source;
            Vector3 line = home - source; line.y = 0f; if (line.sqrMagnitude < 1f) line = Vector3.forward; line.Normalize();
            Vector3 side = new Vector3(line.z, 0f, -line.x) * (Random.value < 0.5f ? 1f : -1f);
            Unit u = null;
            if (Riptail.Sea(home, side, line, out Vector3 at) || Riptail.Sea(home, -side, line, out at))
            {
                Vector3 to = home - at; to.y = 0f;
                at.y += def.spawnOffset.y - 2f;
                var v = sp.SpawnVehicle(def.unitPrefab, new GlobalPosition(at), Quaternion.LookRotation(to.normalized), Vector3.zero, hq, null, 0.9f, false, null);
                u = v;
            }
            else
            {
                Vector3 p = source + line * 120f;
                p.y = GroundY(p) + def.spawnOffset.y;
                var v = sp.SpawnVehicle(def.unitPrefab, new GlobalPosition(p), Quaternion.LookRotation(line), Vector3.zero, hq, null, 0.9f, false, null);
                if (v != null) v.MoveFromDepot();
                u = v;
            }
            if (u != null) BloomLog.Add($"BOSS {key} joins the wave at ({G(u).x:0},{G(u).z:0})");
            return u != null;
        }

        private static float GroundY(Vector3 g)
        {
            Vector3 o = Datum.originPosition;
            if (Physics.Raycast(new Vector3(g.x + o.x, 4000f + o.y, g.z + o.z), Vector3.down, out RaycastHit h, 8000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)) return h.point.y - o.y;
            return g.y;
        }
    }
}
