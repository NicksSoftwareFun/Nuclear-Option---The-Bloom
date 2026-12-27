using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace TheBloom
{
    // The large reefs are one building made of many pieces of rock. Each piece follows the ground under it, can be broken on its own
    // and leaves its own ruin. When the heart dies the rest breaks up from the middle outward.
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

        private const float MostTilt = 12f, Skirt = 9f, WaveSpeed = 95f;
        private readonly List<Rock> rocks = new List<Rock>();
        private readonly Dictionary<string, Transform> doors = new Dictionary<string, Transform>();
        private Unit unit;
        private Vector3 fitted;
        private float turned;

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
            foreach (Transform t in transform)
            {
                if (t.name.EndsWith("_spawn") || t.name.EndsWith("_exit")) doors[t.name] = t;
                if (!t.name.StartsWith("rock_")) continue;
                var r = new Rock { t = t, part = t.GetComponent<UnitPart>(), heart = rocks.Count == 0 };
                var col = t.GetComponent<MeshCollider>();
                Vector3 size = col != null ? Vector3.Scale(col.sharedMesh.bounds.size, t.localScale) : Vector3.one * 60f;
                r.reach = Mathf.Max(size.x, size.z) * 0.5f;
                foreach (Transform m in t) if (m.name.StartsWith("mark ")) r.marks.Add(m);
                rocks.Add(r);
                if (r.part != null) r.part.onApplyDamage += d => { if (d.hitPoints <= 0f) Break(r); };
            }
            Fit();
            unit.onDisableUnit += Fall;
        }

        // the author can drag it around in the mission editor
        private void Update()
        {
            if (GameManager.gameState != GameState.Editor) { enabled = false; return; }
            Vector3 at = transform.position - Datum.originPosition;
            if ((at - fitted).sqrMagnitude > 0.04f || Mathf.Abs(Mathf.DeltaAngle(turned, transform.eulerAngles.y)) > 0.2f) Fit();
        }

        private void Fit()
        {
            fitted = transform.position - Datum.originPosition;
            turned = transform.eulerAngles.y;
            float low = 0f, high = 0f;
            foreach (var r in rocks)
            {
                Vector3 mid = r.t.position;
                Quaternion flat = Quaternion.Euler(0f, r.t.localEulerAngles.y + turned, 0f);
                var ground = new List<Vector3>();
                for (int ring = 0; ring < 3; ring++)
                    for (int i = 0; i < (ring == 0 ? 1 : 8); i++)
                    {
                        Vector3 p = mid + Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * (r.reach * ring * 0.4f);
                        if (Ground.Find(p, out var hit)) ground.Add(hit.point);
                    }
                if (ground.Count < 3) continue;
                // the plane that fits the ground best
                Vector3 c = Vector3.zero;
                foreach (var p in ground) c += p;
                c /= ground.Count;
                float xx = 0f, xz = 0f, zz = 0f, xy = 0f, zy = 0f;
                foreach (var p in ground) { Vector3 q = p - c; xx += q.x * q.x; xz += q.x * q.z; zz += q.z * q.z; xy += q.x * q.y; zy += q.z * q.y; }
                float det = xx * zz - xz * xz;
                Vector3 up = Vector3.up;
                if (det > 1f) up = new Vector3(-(xy * zz - zy * xz) / det, 1f, -(zy * xx - xy * xz) / det).normalized;
                up = Vector3.RotateTowards(Vector3.up, up, MostTilt * Mathf.Deg2Rad, 0f);
                // sink it until no point of the ground falls away below the skirt of rock
                float y = c.y - (up.x * (mid.x - c.x) + up.z * (mid.z - c.z)) / up.y, gap = 0f;
                foreach (var p in ground) gap = Mathf.Max(gap, y - (up.x * (p.x - mid.x) + up.z * (p.z - mid.z)) / up.y - p.y);
                y -= Mathf.Clamp(gap - Skirt, 0f, 14f);
                y = Mathf.Max(y, Datum.LocalSeaY - 9f);
                r.t.SetPositionAndRotation(new Vector3(mid.x, y, mid.z), Quaternion.FromToRotation(Vector3.up, up) * flat);
                low = Mathf.Min(low, y - transform.position.y);
                high = Mathf.Max(high, y - transform.position.y);
            }
            foreach (var r in rocks) if (!r.dead) foreach (var m in r.marks) Hang(m, m.name.Substring(5));
            if (Plugin.InGame) Plugin.Log.LogInfo(unit.unitName + ": " + rocks.Count + " pieces set on the ground, " + low.ToString("0") + " to " + high.ToString("0") + " m from the middle, " + doors.Count / 2 + " openings");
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
            Shatter(r.t, r.reach);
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
        private static void Shatter(Transform rock, float reach)
        {
            var col = rock.GetComponent<MeshCollider>();
            Vector3 mid = col != null ? col.bounds.center : rock.position, half = col != null ? col.bounds.extents : Vector3.one * 20f;
            for (int i = 0; i < 5; i++)
            {
                Vector3 at = i == 0 ? mid : mid + new Vector3(Random.Range(-0.6f, 0.6f) * half.x, Random.Range(-0.3f, 0.4f) * half.y, Random.Range(-0.6f, 0.6f) * half.z);
                Gore.Burst(at, Vector3.zero, 24f + i * 3f);
                Gore.Dust(at, 26f);
            }
            if (col != null) col.enabled = false;
            var living = rock.Find("living");
            var ruin = rock.Find("ruin");
            var lod = rock.GetComponent<LODGroup>();
            if (lod != null) Destroy(lod);
            if (living != null) Destroy(living.gameObject);
            if (ruin != null) ruin.gameObject.SetActive(true);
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
                if (!r.dead) w.Add(r.t, r.reach, (r.t.position - transform.position).magnitude / WaveSpeed);
            }
            Plugin.Log.LogInfo(unit.unitName + " breaks up, " + rocks.Count + " pieces");
            rocks.Clear();
        }

        private void OnDestroy() { if (unit != null) unit.onDisableUnit -= Fall; }

        private class SprawlWreck : MonoBehaviour
        {
            internal void Add(Transform rock, float reach, float wait) => StartCoroutine(Later(rock, reach, wait));

            private static IEnumerator Later(Transform rock, float reach, float wait)
            {
                yield return new WaitForSeconds(wait);
                if (rock != null) Shatter(rock, reach);
            }
        }
    }
}
