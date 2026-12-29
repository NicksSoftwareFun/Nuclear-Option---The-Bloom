using System.Collections;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom
{
    // The Tusker digs. Now and then, when it is not fighting, it stops on open ground, roots with its tusks for ten seconds and leaves
    // something behind: a Spitter Polyp, a Spore Polyp or an Acid Sprayer that grows out of the soil, or an egg with an Ironback, a Plower
    // or a Matron in it. Aircraft its side knows about nearby make it dig air defence. Each Tusker builds at most four, all of them
    // together at most thirty that stand at one time.
    internal class Tusker : MonoBehaviour
    {
        internal const string Key = "Bloom_Tusker";
        private const float Digs = 10f, Apart = 90f, AirNear = 6000f;
        private const int OwnCap = 4, AllCap = 30;
        private static readonly List<Unit> made = new List<Unit>();
        private GroundVehicle unit;
        private Beast beast;
        private int built;

        internal static void On(Unit u, Beast b)
        {
            if (!Plugin.Is(u, Key) || !(u is GroundVehicle g)) return;
            var t = u.gameObject.AddComponent<Tusker>();
            t.unit = g;
            t.beast = b;
        }

        private IEnumerator Start()
        {
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) yield break;
            yield return new WaitForSeconds(Random.Range(25f, 45f));
            while (unit != null && !unit.disabled && built < OwnCap)
            {
                made.RemoveAll(m => m == null || m.disabled);
                if (made.Count < AllCap && (beast == null || !beast.Fighting) && Spot(out var at)) yield return Dig(at.ToGlobalPosition());
                yield return new WaitForSeconds(Random.Range(45f, 75f));
            }
        }

        // open ground a little ahead, above the sea and away from other Bloom buildings
        private bool Spot(out Vector3 at)
        {
            at = default;
            if (!Ground.Find(transform.position + transform.forward * (unit.definition.length * 0.5f + 4f), out var hit) || hit.point.y <= Datum.LocalSeaY + 0.5f || Vector3.Dot(hit.normal, Vector3.up) < 0.9f) return false;
            foreach (var u in UnitRegistry.allUnits)
                if (u is Building && !u.disabled && SwarmSide.Animal(u) && (u.transform.position - hit.point).sqrMagnitude < Apart * Apart) return false;
            at = hit.point;
            return true;
        }

        private IEnumerator Dig(GlobalPosition spot)
        {
            // kept as a map position: the floating origin can move during the dig
            Vector3 at = spot.ToLocalPosition();
            var body = unit.rb;
            bool was = body.isKinematic;
            body.isKinematic = true; // stands still while it digs
            float end = Time.time + Digs;
            while (Time.time < end && unit != null && !unit.disabled)
            {
                at = spot.ToLocalPosition();
                beast?.Act("Headbutt");
                Gore.Soil(at, transform.forward + Vector3.up, 2.5f, 1f);
                Gore.Dust(at, 4f);
                yield return new WaitForSeconds(1.15f);
            }
            if (unit == null) yield break;
            body.isKinematic = was;
            if (unit.disabled) yield break;
            string kind = Choose();
            if (!Encyclopedia.i.TryGetPrefab(kind, out var prefab)) { Plugin.Log.LogWarning("Tusker: no " + kind); yield break; }
            var def = prefab.GetComponent<Unit>().definition;
            Quaternion facing = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            Unit u;
            if (def is BuildingDefinition || prefab.GetComponent<Building>() != null)
                u = NetworkSceneSingleton<Spawner>.i.SpawnBuilding(prefab, spot, facing, unit.NetworkHQ, null, null, false, null);
            else
            {
                var g = NetworkSceneSingleton<Spawner>.i.SpawnVehicle(prefab, spot + Vector3.up * def.spawnOffset.y, facing, Vector3.zero, unit.NetworkHQ, null, 1f, false, null);
                g.MoveFromDepot();
                u = g;
            }
            if (u == null) yield break;
            made.Add(u);
            built++;
            Plugin.Log.LogInfo($"{unit.unitName} dug up a {kind} ({built} of {OwnCap}, {made.Count} standing)");
        }

        private string Choose()
        {
            bool air = false;
            var hq = unit.NetworkHQ;
            foreach (var a in UnitRegistry.allAircraft)
                if (a != null && !a.disabled && a.NetworkHQ != hq && (a.transform.position - transform.position).sqrMagnitude < AirNear * AirNear && (hq == null || hq.IsTargetBeingTracked(a))) { air = true; break; }
            float r = Random.value;
            if (air && r < 0.6f) return r < 0.25f ? "Bloom_AcidSprayer" : "Bloom_SporePolyp";
            if (r < 0.35f) return "Bloom_SpitterPolyp";
            if (r < 0.5f) return "Bloom_SporePolyp";
            if (r < 0.6f) return "Bloom_AcidSprayer";
            float e = Random.value;
            return e < 0.5f ? "Bloom_Ironback" : e < 0.85f ? "Bloom_Plower" : "Bloom_Matron"; // these hatch from an egg (Emerge)
        }
    }
}
