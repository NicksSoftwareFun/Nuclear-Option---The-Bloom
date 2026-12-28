using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Nick 12-28 22:11: AI ground vehicles must not drive into a swarm. A vehicle on a side fighting the Bloom stops
    /// (the game's own hold-position flag) once a pack is within 120% of its longest weapon range, fires from where it
    /// stands, and drives on when no pack has been that close for a few seconds. Player hold orders are left alone,
    /// and only vehicles this class held are ever released.
    /// </summary>
    internal static class VehicleHold
    {
        private const float RangeFactor = 1.2f;
        private const float UnarmedRange = 1500f;   // trucks and the like keep this far back
        private const float ReleaseAfter = 6f;
        private const float MaxRange = 4000f;       // hold distance never beyond this
        private static readonly Dictionary<GroundVehicle, float> held = new Dictionary<GroundVehicle, float>();
        private static readonly Dictionary<UnitDefinition, float> ranges = new Dictionary<UnitDefinition, float>();
        private static readonly List<GroundVehicle> drop = new List<GroundVehicle>();
        private static readonly List<Vector3> packs = new List<Vector3>();
        private static readonly List<Vector3> packDir = new List<Vector3>();
        private static readonly Dictionary<GroundVehicle, float> since = new Dictionary<GroundVehicle, float>();   // hold start
        private static readonly Dictionary<GroundVehicle, float> resting = new Dictionary<GroundVehicle, float>(); // no new hold until
        private static float nextAt;
        private static object mission;

        public static void Tick()
        {
            float now = Time.time;
            if (now < nextAt) return;
            nextAt = now + 1f;
            if (!ReferenceEquals(mission, MissionManager.CurrentMission)) { mission = MissionManager.CurrentMission; held.Clear(); since.Clear(); resting.Clear(); }
            if (!Settings.VehicleHold.Value) { ReleaseAll(); return; }
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;

            packs.Clear(); packDir.Clear();
            foreach (Pack p in Director.Packs)
                if (!p.Dead && p.Members.Count > 0) { packs.Add(p.Centroid); packDir.Add(p.Heading); }

            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (!(u is GroundVehicle v) || u.disabled || Carriers.Is(u) || u.NetworkHQ == null) continue;
                if (u.definition != null && u.definition.jsonKey != null && u.definition.jsonKey.StartsWith("Bloom_")) continue;
                bool ours = held.ContainsKey(v);
                if (!ours && (v.GetHoldPosition() || v.GetHoldOrderedByPlayer())) continue; // a player or the mission holds it
                if (!Targets.IsEnemyHQ(u.NetworkHQ)) continue;
                float r = Range(u) * RangeFactor;
                Vector3 g = u.transform.position - Datum.originPosition;
                bool near = false;
                for (int k = 0; k < packs.Count && !near; k++)
                {
                    float dx = packs[k].x - g.x, dz = packs[k].z - g.z;
                    if (dx * dx + dz * dz >= r * r) continue;
                    // Only packs coming this way (or close, or fighting with no heading): a swarm marching past
                    // kept convoys stopped for 8 minutes (playtest 12-28 22:48).
                    Vector3 h = packDir[k];
                    float toward = -(dx * h.x + dz * h.z);
                    bool close = dx * dx + dz * dz < 600f * 600f;
                    if (!(h.sqrMagnitude < 0.01f || toward > 0f || close)) continue;
                    // The vehicle has to be able to see the pack (terrain only), or it would sit behind a hill unable to shoot.
                    if (close || Sees(g, packs[k])) near = true;
                }
                if (near)
                {
                    if (!ours) { v.SetHoldPosition(true); since[v] = now; BloomLog.Add($"Hold: {u.unitName} stops, swarm inside {r:0} m"); }
                    held[v] = now;
                }
                else if (ours && now - held[v] > ReleaseAfter) drop.Add(v);
            }
            foreach (var kv in held) if (kv.Key == null || ((Unit)kv.Key).disabled) drop.Add(kv.Key);
            foreach (GroundVehicle v in drop)
            {
                held.Remove(v); since.Remove(v);
                if (v != null) BloomLog.Add($"Hold: {((Unit)v).unitName} moves on");
                if (v != null && !((Unit)v).disabled && !v.GetHoldOrderedByPlayer()) v.SetHoldPosition(false);
            }
            drop.Clear();
        }

        private static void ReleaseAll()
        {
            foreach (var kv in held) if (kv.Key != null && !((Unit)kv.Key).disabled && !kv.Key.GetHoldOrderedByPlayer()) kv.Key.SetHoldPosition(false);
            held.Clear();
        }

        private static bool Sees(Vector3 from, Vector3 to)
        {
            Vector3 o = Datum.originPosition;
            Vector3 a = from + o + Vector3.up * 3f, b = to + o + Vector3.up * 2f;
            return !Physics.Linecast(a, b, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore);
        }

        private static float Range(Unit u)
        {
            UnitDefinition d = u.definition;
            if (d != null && ranges.TryGetValue(d, out float r)) return r;
            r = 0f;
            if (u.weaponStations != null)
                foreach (WeaponStation s in u.weaponStations)
                    // Only weapons that can hit ground targets: a radar SAM's air range would stop it tens of km out.
                    if (s != null && s.WeaponInfo != null && s.WeaponInfo.effectiveness.antiSurface > 0.1f)
                        r = Mathf.Max(r, s.WeaponInfo.targetRequirements.maxRange);
            if (r < 1f) r = UnarmedRange;
            r = Mathf.Min(r, MaxRange / RangeFactor); // artillery would otherwise park many km back
            if (d != null) ranges[d] = r;
            return r;
        }
    }
}
