using NuclearOption.Effects;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace TheBloom
{
    // The large reefs are one building made of many pieces of rock. Each piece follows the ground under it, can be broken on its own
    // and leaves its own ruin. When the heart dies the rest breaks up from the middle outward. A floating reef stays at sea level, and
    // what breaks off it sinks.
    internal class Sprawl : MonoBehaviour
    {
        private class Rock
        {
            public Transform t;
            public UnitPart part;
            public bool heart, dead;
            public float reach;
            public readonly List<Transform> marks = new List<Transform>(); // points on the rock
        }

        private const float MostTilt = 12f, Skirt = 9f, WaveSpeed = 60f;
        private readonly List<Rock> rocks = new List<Rock>();
        private readonly Dictionary<string, Transform> doors = new Dictionary<string, Transform>();
        private readonly List<Transform> vents = new List<Transform>();
        private float nextSmoke;
        private int vent;
        private Unit unit;
        private Vector3 fitted;
        private float turned;
        private bool sea;

        internal static void On(Unit u)
        {
            if (!(u is Building) || u.GetComponent<Sprawl>() != null) return;
            bool any = false;
            foreach (Transform t in u.transform) any |= t.name.StartsWith("rock_");
            if (!any) return;
            u.gameObject.AddComponent<Sprawl>().Begin(u);
        }

        private void Begin(Unit u)
        {
            unit = u;
            sea = u.definition != null && u.definition.jsonKey == HiveSettings.Reef;
            foreach (Transform t in transform)
            {
                if (t.name.EndsWith("_spawn") || t.name.EndsWith("_exit")) doors[t.name] = t;
                if (!t.name.StartsWith("rock_")) continue;
                var r = new Rock { t = t, part = t.GetComponent<UnitPart>(), heart = rocks.Count == 0 };
                var col = t.GetComponent<MeshCollider>();
                Vector3 size = col != null ? Vector3.Scale(col.sharedMesh.bounds.size, t.localScale) : Vector3.one * 60f;
                r.reach = Mathf.Max(size.x, size.z) * 0.5f;
                foreach (Transform m in t) if (m.name.StartsWith("mark ")) r.marks.Add(m); else if (m.name.StartsWith("smoke_")) vents.Add(m);
                rocks.Add(r);
                if (r.part != null) r.part.onApplyDamage += d => { if (d.hitPoints <= 0f) Break(r); };
            }
            Fit();
            unit.onDisableUnit += Fall;
        }

        // the author can drag it around in the mission editor
        private void Update()
        {
            if (vents.Count > 0 && Time.time > nextSmoke)
            {
                nextSmoke = Time.time + (sea ? 1.6f : 0.5f) / vents.Count;
                var v = vents[vent++ % vents.Count];
                if (v != null && v.parent.IsChildOf(transform)) { if (sea) Gore.Plume(v.position); else Gore.Smoke(v.position); }
            }
            if (GameManager.gameState != GameState.Editor) { if (vents.Count == 0) enabled = false; return; }
            Vector3 at = transform.position - Datum.originPosition;
            if ((at - fitted).sqrMagnitude > 0.04f || Mathf.Abs(Mathf.DeltaAngle(turned, transform.eulerAngles.y)) > 0.2f) Fit();
        }

        private void Fit()
        {
            fitted = transform.position - Datum.originPosition;
            turned = transform.eulerAngles.y;
            if (sea)
            {
                foreach (var r in rocks) r.t.position = new Vector3(r.t.position.x, Datum.LocalSeaY, r.t.position.z);
                foreach (Transform t in transform) if (t.name == "foam") t.position = new Vector3(t.position.x, Datum.LocalSeaY, t.position.z);
                if (Plugin.InGame) LogDepth();
                return;
            }
            float low = 0f, high = 0f;
            foreach (var r in rocks)
            {
                Vector3 mid = r.t.position;
                Quaternion flat = Quaternion.Euler(0f, r.t.localEulerAngles.y + turned, 0f);
                if (!Footing.Fit(mid, r.reach * 0.8f, r.reach * 0.8f, flat, MostTilt, Skirt, 14f, out float y, out Vector3 up)) continue;
                y = Mathf.Max(y, Datum.LocalSeaY - 9f);
                r.t.SetPositionAndRotation(new Vector3(mid.x, y, mid.z), Quaternion.FromToRotation(Vector3.up, up) * flat);
                low = Mathf.Min(low, y - transform.position.y);
                high = Mathf.Max(high, y - transform.position.y);
            }
            foreach (var r in rocks) if (!r.dead) foreach (var m in r.marks) Hang(m, m.name.Substring(5));
            if (Plugin.InGame) Plugin.Log.LogInfo(unit.unitName + ": " + rocks.Count + " pieces set on the ground, " + low.ToString("0") + " to " + high.ToString("0") + " m from the middle, " + doors.Count / 2 + " openings");
        }

        // for the author of a mission: whether the whole reef has water under it
        private void LogDepth()
        {
            float shallow = float.MaxValue;
            foreach (var r in rocks) if (Ground.Find(r.t.position, out var hit)) shallow = Mathf.Min(shallow, Datum.LocalSeaY - hit.point.y);
            Plugin.Log.LogInfo(unit.unitName + ": floats, " + rocks.Count + " pieces, " + (shallow == float.MaxValue ? "no sea floor below" : "least depth " + shallow.ToString("0") + " m"));
        }

        // moves the opening of this name to a point on a rock. The ones at the foot of the rock stay on the ground.
        private void Hang(Transform mark, string name)
        {
            if (!doors.TryGetValue(name, out var door) || door == null) return;
            Vector3 p = mark.position;
            if ((name.StartsWith("Main") || name.StartsWith("Side")) && Ground.Find(p, out var hit)) p.y = hit.point.y;
            door.SetPositionAndRotation(p, mark.rotation);
        }

        private void Break(Rock r)
        {
            if (r.dead || r.heart || unit == null || unit.disabled) return;
            r.dead = true;
            Plugin.Log.LogInfo(unit.unitName + " lost " + r.t.name);
            Shatter(r.t, r.reach, sea);
            // what came out of this piece now comes out of another one
            foreach (var m in r.marks)
            {
                string name = m.name.Substring(5), end = name.EndsWith("_exit") ? "_exit" : "_spawn";
                Transform other = null;
                foreach (var q in rocks) if (!q.dead && other == null) foreach (var o in q.marks) if (Kind(o.name.Substring(5)) == Kind(name) && o.name.EndsWith(end)) { other = o; break; }
                if (other != null) Hang(other, name);
            }
        }

        private static string Kind(string name)
        {
            int i = 0;
            while (i < name.Length && !char.IsDigit(name[i])) i++;
            return name.Substring(0, i);
        }

        // swaps the living rock for its ruin behind a burst of goo
        private static void Shatter(Transform rock, float reach, bool sea)
        {
            foreach (Transform t in rock) if (t.name.StartsWith("smoke_") || t.name == "glow") Destroy(t.gameObject);
            var col = rock.GetComponent<MeshCollider>();
            Vector3 mid = col != null ? col.bounds.center : rock.position, half = col != null ? col.bounds.extents : Vector3.one * 20f;
            var alive = rock.Find("living");
            var rest = rock.Find("ruin");
            bool cut = false;
            if (alive != null && Crumble.Worth(mid))
                try { cut = Crumble.Start(alive.GetComponentsInChildren<Renderer>(), new Vector3(mid.x, mid.y - half.y, mid.z), reach, rest != null ? rest.gameObject : null, 1.9f, sea); }
                catch (System.Exception e) { Plugin.Log.LogError("Crumble: " + e); }
            for (int i = 0; i < (cut ? 1 : 5); i++)
            {
                Vector3 at = i == 0 ? mid : mid + new Vector3(Random.Range(-0.6f, 0.6f) * half.x, Random.Range(-0.3f, 0.4f) * half.y, Random.Range(-0.6f, 0.6f) * half.z);
                Gore.Burst(at, Vector3.zero, 24f + i * 3f);
                Gore.Dust(at, 26f);
            }
            // loose boulders have no ruin and stay
            if (rest == null && !cut) { if (sea) rock.gameObject.AddComponent<Sinking>().Begin(reach); return; }
            foreach (var c in rock.GetComponents<Collider>()) c.enabled = false;
            var living = rock.Find("living");
            var ruin = rock.Find("ruin");
            var lod = rock.GetComponent<LODGroup>();
            if (lod != null) Destroy(lod);
            if (living != null)
            {
                // the game keeps a list of what stands on the ground for its grass, and stumbles over a piece that is gone
                var map = SceneSingleton<TerrainHeightMap>.i;
                var blocker = rock.GetComponentInParent<TerrainHeightMapBlocker>();
                foreach (var r in living.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (map != null) map.UnregisterObject(r);
                    if (blocker != null) blocker.Renderers.RemoveAll(f => f.Renderer == r);
                }
                Destroy(living.gameObject);
            }
            if (ruin != null && !cut) ruin.gameObject.SetActive(true);
            if (sea) rock.gameObject.AddComponent<Sinking>().Begin(reach);
        }

        // the building is removed at once, so its rocks are handed to a wreck that lives on
        private void Fall(Unit _)
        {
            if (unit == null || !Plugin.InGame) return;
            var wreck = new GameObject("Bloom reef wreck");
            wreck.transform.SetParent(Datum.origin, false);
            wreck.transform.SetPositionAndRotation(transform.position, transform.rotation);
            var w = wreck.AddComponent<SprawlWreck>();
            foreach (var r in rocks)
            {
                if (r.t == null) continue;
                r.t.SetParent(wreck.transform, true);
                if (r.part != null) Destroy(r.part);
                if (!r.dead) w.Add(r.t, r.reach, (r.t.position - transform.position).magnitude / WaveSpeed, sea);
            }
            Plugin.Log.LogInfo(unit.unitName + " breaks up, " + rocks.Count + " pieces");
            rocks.Clear();
        }

        private void OnDestroy() { if (unit != null) unit.onDisableUnit -= Fall; }

        private class SprawlWreck : MonoBehaviour
        {
            internal void Add(Transform rock, float reach, float wait, bool sea) => StartCoroutine(Later(rock, reach, wait, sea));

            private static IEnumerator Later(Transform rock, float reach, float wait, bool sea)
            {
                yield return new WaitForSeconds(wait);
                if (rock != null) Shatter(rock, reach, sea);
            }
        }
    }

    // What is left of a floating rock: it stays awash for a moment, then leans over and goes down in white water.
    internal class Sinking : MonoBehaviour
    {
        private float age, speed, reach, nextSpray;
        private Vector3 lean;

        internal void Begin(float wide)
        {
            reach = wide;
            lean = Vector3.Cross(Vector3.up, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward);
        }

        private void Update()
        {
            age += Time.deltaTime;
            if (age < 5f) return;
            speed = Mathf.Min(speed + 0.7f * Time.deltaTime, 6f);
            transform.position += Vector3.down * speed * Time.deltaTime;
            transform.rotation = Quaternion.AngleAxis(speed * 0.35f * Time.deltaTime, lean) * transform.rotation;
            float under = Datum.LocalSeaY - transform.position.y;
            if (Time.time > nextSpray && under < 60f)
            {
                nextSpray = Time.time + 0.15f;
                Vector3 at = transform.position + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * reach * Random.Range(0.3f, 0.95f);
                at.y = Datum.LocalSeaY + 0.5f;
                Gore.Spray(at, Mathf.Clamp(reach * 0.09f, 3f, 12f), 0.7f);
            }
            if (under > 160f) Destroy(gameObject);
        }
    }

    // The arm of the reef when it is shot off or its rock breaks up: it goes limp, falls over the edge and sinks.
    internal class ArmFall : MonoBehaviour
    {
        private float turned, speed, down, nextDrip;
        private bool wet;
        private Vector3 lean;

        internal static void On(Transform arm)
        {
            if (arm == null || arm.GetComponent<ArmFall>() != null) return;
            Vector3 way = arm.forward;
            arm.SetParent(Datum.origin, true);
            foreach (var a in arm.GetComponentsInChildren<Animator>()) a.enabled = false;
            foreach (var c in arm.GetComponentsInChildren<Collider>()) c.enabled = false;
            var part = arm.GetComponent<UnitPart>();
            if (part != null) Destroy(part);
            arm.gameObject.AddComponent<ArmFall>().lean = Vector3.Cross(Vector3.up, Quaternion.Euler(0f, Random.Range(-70f, 70f), 0f) * way);
            for (int i = 0; i < 4; i++) Gore.Burst(arm.position + Vector3.up * (8f + i * 14f), Vector3.zero, 26f);
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            // a tall thing falls slowly at first
            speed += (4f + 26f * Mathf.Sin(Mathf.Min(turned + 4f, 90f) * Mathf.Deg2Rad)) * dt;
            if (turned < 118f)
            {
                float step = Mathf.Min(speed, 60f) * dt;
                turned += step;
                transform.rotation = Quaternion.AngleAxis(step, lean) * transform.rotation;
            }
            if (turned > 35f) { down += 9.81f * dt; transform.position += (Vector3.Cross(lean, Vector3.up) * 14f + Vector3.down * Mathf.Min(down, 38f)) * dt; }
            if (Time.time > nextDrip)
            {
                nextDrip = Time.time + 0.2f;
                Gore.Spurt(transform.position + transform.up * Random.Range(0f, 20f), Random.onUnitSphere, Vector3.zero, 30f);
            }
            if (!wet && transform.position.y + transform.up.y * 60f < Datum.LocalSeaY)
            {
                wet = true;
                for (int i = 0; i < 12; i++)
                {
                    Vector3 at = transform.position + transform.up * (i * 13f);
                    at.y = Datum.LocalSeaY + 0.5f;
                    Gore.Spray(at, 11f, 1.6f);
                }
            }
            if (transform.position.y < Datum.LocalSeaY - 170f) Destroy(gameObject);
        }
    }

    // Sets Bloom buildings, rocks and corals on the terrain, whatever height the mission gives them: tilted with the slope and sunk so
    // that no edge hangs in the air.
    internal static class Footing
    {
        internal static void On(Unit u)
        {
            string key = u.definition != null ? u.definition.jsonKey : null;
            if (!Plugin.InGame || key == null || !key.StartsWith("Bloom_") || !(u is Building || u is Scenery)) return;
            if (key == HiveSettings.Reef || key == HiveSettings.Brood || key == "Bloom_ReefSporeColony" || key == "Bloom_ReefHarvester") return; // these float in the sea
            foreach (Transform t in u.transform) if (t.name.StartsWith("rock_")) return; // Sprawl sets every rock of these
            Vector3 at = u.transform.position;
            if (!Ground.Find(at, out var hit) || hit.point.y < Datum.LocalSeaY - 1f || OnSomething(u, at)) return;
            float wide = u.definition.width * 0.5f, deep = u.definition.length * 0.5f, tall = Mathf.Max(u.definition.height, 1f);
            float tilt = u.GetComponentInChildren<Turret>() != null ? 16f : u is Scenery ? 38f : key == HiveSettings.Hive || key == HiveSettings.Nest ? 18f : 24f;
            Quaternion flat = Quaternion.Euler(0f, u.transform.eulerAngles.y, 0f);
            if (!Fit(at, wide, deep, flat, tilt, 0f, Mathf.Min(tall * 0.3f, 7f), out float y, out Vector3 up)) return;
            y -= Mathf.Min(tall * 0.02f, 0.3f);
            u.transform.SetPositionAndRotation(new Vector3(at.x, y, at.z), Quaternion.FromToRotation(Vector3.up, up) * flat);
            Physics.SyncTransforms();
            if (Mathf.Abs(y - at.y) > 1.5f) Plugin.Log.LogInfo(u.unitName + " set on the ground, " + (y - at.y).ToString("0.0") + " m, slope " + Vector3.Angle(Vector3.up, up).ToString("0"));
        }

        // an author can put a coral on a roof or a bridge, and it stays there
        private static bool OnSomething(Unit u, Vector3 at)
        {
            foreach (var h in Physics.RaycastAll(at + Vector3.up * 2f, Vector3.down, 3.5f, PhysicsLayers.StaticsMask))
                if (h.collider.sharedMaterial != GameAssets.i.terrainMaterial && !h.collider.transform.IsChildOf(u.transform) && (h.collider.GetComponentInParent<Unit>() is Unit o ? o.definition == null || !o.definition.jsonKey.StartsWith("Bloom_") : true)) return true;
            return false;
        }

        // the plane that fits the ground under a footprint best. gapFree is how far the ground may fall away below the middle plane
        internal static bool Fit(Vector3 mid, float wide, float deep, Quaternion flat, float most, float gapFree, float mostSink, out float y, out Vector3 up)
        {
            var ground = new List<Vector3>();
            for (int ring = 0; ring < 3; ring++)
                for (int i = 0; i < (ring == 0 ? 1 : 8); i++)
                {
                    Vector3 way = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * (ring * 0.5f);
                    if (Ground.Find(mid + flat * new Vector3(way.x * wide, 0f, way.z * deep), out var hit)) ground.Add(hit.point);
                }
            y = mid.y;
            up = Vector3.up;
            if (ground.Count < 3) return false;
            Vector3 c = Vector3.zero;
            foreach (var p in ground) c += p;
            c /= ground.Count;
            float xx = 0f, xz = 0f, zz = 0f, xy = 0f, zy = 0f;
            foreach (var p in ground) { Vector3 q = p - c; xx += q.x * q.x; xz += q.x * q.z; zz += q.z * q.z; xy += q.x * q.y; zy += q.z * q.y; }
            float det = xx * zz - xz * xz;
            if (det > 0.001f) up = new Vector3(-(xy * zz - zy * xz) / det, 1f, -(zy * xx - xy * xz) / det).normalized;
            up = Vector3.RotateTowards(Vector3.up, up, most * Mathf.Deg2Rad, 0f);
            y = c.y - (up.x * (mid.x - c.x) + up.z * (mid.z - c.z)) / up.y;
            float gap = 0f;
            foreach (var p in ground) gap = Mathf.Max(gap, y - (up.x * (p.x - mid.x) + up.z * (p.z - mid.z)) / up.y - p.y);
            y -= Mathf.Clamp(gap - gapFree, 0f, mostSink);
            return true;
        }
    }
}
