using System.Collections;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom
{
    // The Spewer: a walking mortar. Every half minute or so it stops, swells its sac and coughs three big globs out of the pitcher mouth on
    // its back. They fly 4 to 14 km, land 250 to 500 m apart around the aim point and can be shot down like the reef's globs.
    internal class Spewer : MonoBehaviour
    {
        internal const string Key = "Bloom_Spewer";
        private const float MostRange = 14000f, LeastRange = 4000f, Feels = 5000f, Every = 30f, Swell = 2.2f;
        private const int Shots = 3;
        private GroundVehicle unit;
        private Beast beast;
        private Transform mouth;
        private readonly List<Vector3> aimed = new List<Vector3>();
        internal bool Firing { get; private set; }

        internal static void On(Unit u, Beast b)
        {
            if (!Plugin.Is(u, Key) || !(u is GroundVehicle g)) return;
            var s = u.gameObject.AddComponent<Spewer>();
            s.unit = g;
            s.beast = b;
            foreach (var t in u.GetComponentsInChildren<Transform>(true)) if (t.name == "Throat") s.mouth = t;
        }

        private IEnumerator Start()
        {
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) yield break;
            yield return new WaitForSeconds(Random.Range(8f, 20f));
            while (unit != null && !unit.disabled)
            {
                var prey = Pick();
                if (prey == null) { yield return new WaitForSeconds(6f); continue; }
                yield return Salvo(prey);
                yield return new WaitForSeconds(Every * Random.Range(0.85f, 1.2f));
            }
        }

        private Vector3 Mouth => mouth != null ? mouth.position : transform.position + transform.up * 15f;

        // like the mortar reef: the densest slow group its side knows of, and not the same place twice in a row
        private Unit Pick()
        {
            var hq = unit.NetworkHQ;
            if (hq == null) return null;
            var seen = new List<Unit>();
            foreach (var u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq || !(u is GroundVehicle || u is Building || u is Ship) || u.speed > 22f) continue;
                float d = Flat(u.transform.position - transform.position).magnitude;
                if (d < LeastRange || d > MostRange || (d > Feels && !hq.IsTargetBeingTracked(u))) continue;
                seen.Add(u);
            }
            Unit best = null;
            float top = 0f;
            foreach (var u in seen)
            {
                float score = u is Building ? 0.7f : 1f;
                foreach (var o in seen) if (o != u && (o.transform.position - u.transform.position).sqrMagnitude < 300f * 300f) score += 0.4f;
                foreach (var a in aimed) if ((a - u.GlobalPosition().AsVector3()).sqrMagnitude < 600f * 600f) score *= 0.5f;
                score *= Random.Range(0.8f, 1.2f);
                if (score > top) { top = score; best = u; }
            }
            return best;
        }

        private IEnumerator Salvo(Unit prey)
        {
            if (!Encyclopedia.i.TryGetPrefab(Mortar.Glob, out var prefab)) { Plugin.Log.LogError(Mortar.Glob + " is not registered"); yield break; }
            aimed.Add(prey.GlobalPosition().AsVector3());
            if (aimed.Count > 3) aimed.RemoveAt(0);
            Firing = true;
            var spot = prey.GlobalPosition();
            float far = Flat(spot.ToLocalPosition() - transform.position).magnitude, scatter = Mathf.Lerp(250f, 500f, Mathf.InverseLerp(LeastRange, MostRange, far));
            for (int i = 0; i < Shots && unit != null && !unit.disabled; i++)
            {
                beast?.Act("Attack");
                Gore.Spores(Mouth, 3f);
                yield return new WaitForSeconds(Swell);
                if (unit == null || unit.disabled) break;
                Vector2 off = Random.insideUnitCircle * scatter;
                Vector3 p = Mouth, goal = spot.ToLocalPosition() + new Vector3(off.x, 0f, off.y);
                if (!Mortar.Arc(p, goal, 47f, out var speed, out float time)) continue;
                var m = NetworkSceneSingleton<Spawner>.i.SpawnMissile(prefab, p, Quaternion.LookRotation(speed), speed, null, unit);
                Mortar.Soften(m);
                m.gameObject.AddComponent<BoulderFlight>().Begin(m, speed, null);
                Gore.Splat(p, 6f);
                if (i == 0) Plugin.Log.LogInfo($"{unit.unitName} spews {Shots} globs, {Flat(goal - p).magnitude:0} m, {speed.magnitude:0} m/s, {time:0} s of flight");
                yield return new WaitForSeconds(0.9f);
            }
            Firing = false;
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}
