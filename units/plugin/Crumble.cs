using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace TheBloom
{
    // How a Bloom building comes down. The rock trembles, breaks into boulders that fall, tumble and stay as rubble, and everything
    // that grew on it goes up in a puff of coloured smoke. The boulders are cut from the model itself, so every building breaks in its own shape.
    internal static class Crumble
    {
        private const int MostChunks = 1400;
        private const float Farthest = 9000f;
        internal static int Falling;

        internal class Cut { public Mesh mesh; public Vector3 mid; public Vector3 size; }
        internal class Shape { public readonly List<Cut> stones = new List<Cut>(), plants = new List<Cut>(); }
        private static readonly Dictionary<Mesh, Shape> shapes = new Dictionary<Mesh, Shape>();

        internal static bool Worth(Vector3 at) => !GameManager.IsHeadless && Falling < MostChunks && Gore.Seen(at, Farthest);

        // Breaks up what these renderers show. False if a model cannot be cut, and then nothing has changed.
        internal static bool Start(IEnumerable<Renderer> shown, Vector3 centre, float reach, GameObject ruin, float ruinAfter, bool sea = false)
        {
            var use = new List<Renderer>();
            foreach (var r in shown)
            {
                if (r == null || r.name.EndsWith("_LOD1") || r.name.EndsWith("_LOD2") || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                var mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null;
                if (mesh == null) continue;
                if (!mesh.isReadable) { Plugin.Log.LogWarning("Crumble: " + mesh.name + " cannot be read"); return false; }
                use.Add(r);
            }
            if (use.Count == 0) return false;
            var g = new GameObject("Bloom rubble");
            g.transform.SetParent(Datum.origin, false);
            var pile = g.AddComponent<Rubble>();
            pile.centre = g.transform.InverseTransformPoint(centre);
            pile.reach = Mathf.Max(reach, 4f);
            pile.sea = sea;
            foreach (var r in use)
            {
                Vector3 scale = r.transform.lossyScale;
                var shape = ShapeOf(r);
                foreach (var c in shape.stones) pile.Stone(c, r, scale);
                foreach (var c in shape.plants) pile.Plant(c, r, scale);
            }
            pile.Go(ruin, ruinAfter);
            return true;
        }

        // every model is cut once. A skinned one is cut in the pose it has at that moment
        private static Shape ShapeOf(Renderer r)
        {
            var skin = r as SkinnedMeshRenderer;
            var mesh = skin != null ? skin.sharedMesh : r.GetComponent<MeshFilter>().sharedMesh;
            if (shapes.TryGetValue(mesh, out var shape)) return shape;
            if (skin == null) return shapes[mesh] = CutUp(mesh);
            var pose = new Mesh();
            skin.BakeMesh(pose, true);
            shape = CutUp(pose);
            Object.Destroy(pose);
            return shapes[mesh] = shape;
        }

        // Cuts the models of a new building ahead of time, one per frame, so that its fall does not cost a long frame
        internal static IEnumerator Prepare(Transform building)
        {
            if (GameManager.IsHeadless) yield break;
            yield return new WaitForSeconds(Random.Range(1f, 4f));
            if (building == null) yield break;
            foreach (var r in building.GetComponentsInChildren<Renderer>())
            {
                if (r == null || r.name.EndsWith("_LOD1") || r.name.EndsWith("_LOD2")) continue;
                var mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r is MeshRenderer && r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null;
                if (mesh == null || !mesh.isReadable || shapes.ContainsKey(mesh)) continue;
                var props = building.Find("props");
                if (props != null && r.transform.IsChildOf(props) || r.GetComponentInParent<Animator>() != null && building.Find("arm") != null) continue;
                try { ShapeOf(r); } catch (System.Exception e) { Plugin.Log.LogError("Crumble: " + e); yield break; }
                yield return null;
            }
        }

        // one mesh into stones and the plants on it: whatever hangs together with the largest piece is stone, loose pieces are growth
        private static Shape CutUp(Mesh mesh)
        {
            var shape = new Shape();
            Vector3[] v = mesh.vertices, n = mesh.normals;
            Vector2[] uv = mesh.uv;
            int[] t = mesh.triangles;
            if (n.Length != v.Length) { mesh.RecalculateNormals(); n = mesh.normals; }
            if (uv.Length != v.Length) uv = new Vector2[v.Length];
            // vertices at the same place are one point
            float grid = Mathf.Max(mesh.bounds.size.magnitude * 1e-5f, 1e-7f);
            var spots = new Dictionary<Vector3Int, int>();
            var weld = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var key = Vector3Int.RoundToInt((v[i] - mesh.bounds.min) / grid);
                if (!spots.TryGetValue(key, out weld[i])) spots[key] = weld[i] = spots.Count;
            }
            var up = new int[spots.Count];
            for (int i = 0; i < up.Length; i++) up[i] = i;
            int Top(int x) { while (up[x] != x) x = up[x] = up[up[x]]; return x; }
            for (int i = 0; i < t.Length; i += 3) { up[Top(weld[t[i + 1]])] = Top(weld[t[i]]); up[Top(weld[t[i + 2]])] = Top(weld[t[i]]); }
            var groups = new Dictionary<int, List<int>>();
            for (int i = 0; i < t.Length; i += 3)
            {
                int k = Top(weld[t[i]]);
                if (!groups.TryGetValue(k, out var l)) groups[k] = l = new List<int>();
                l.Add(i);
            }
            float Span(List<int> tris) { var b = new Bounds(v[t[tris[0]]], Vector3.zero); foreach (int i in tris) for (int k = 0; k < 3; k++) b.Encapsulate(v[t[i + k]]); return b.size.magnitude; }
            float whole = 0f;
            var spans = new Dictionary<int, float>();
            foreach (var p in groups) { spans[p.Key] = Span(p.Value); whole = Mathf.Max(whole, spans[p.Key]); }
            var stone = new List<int>();
            var plants = new List<List<int>>();
            // the outcrops are a field of loose boulders, and those are all stone
            bool boulders = mesh.name.Contains("Outcrop");
            foreach (var p in groups) if (boulders || spans[p.Key] > whole * 0.45f || (groups.Count < 8 && spans[p.Key] > whole * 0.2f)) stone.AddRange(p.Value); else plants.Add(p.Value);

            // stones: seeds spread evenly over the surface, every triangle goes to the nearest one
            var centres = new Vector3[stone.Count];
            for (int i = 0; i < stone.Count; i++) centres[i] = (v[t[stone[i]]] + v[t[stone[i] + 1]] + v[t[stone[i] + 2]]) / 3f;
            int want = Mathf.Clamp(stone.Count / 45, 8, 34);
            var near = new float[stone.Count];
            var owner = new int[stone.Count];
            for (int i = 0; i < near.Length; i++) near[i] = float.MaxValue;
            int seed = stone.Count / 3;
            for (int k = 0; k < want && stone.Count > 0; k++)
            {
                Vector3 s = centres[seed];
                float far = -1f;
                for (int i = 0; i < near.Length; i++)
                {
                    float d = (centres[i] - s).sqrMagnitude;
                    if (d < near[i]) { near[i] = d; owner[i] = k; }
                    // a little unevenness, so the stones differ in size
                    float f = near[i] * (0.6f + 0.4f * Mathf.PerlinNoise(centres[i].x / grid * 0.0003f + 7.3f, centres[i].z / grid * 0.0003f));
                    if (f > far) { far = f; seed = i; }
                }
            }
            var sets = new List<int>[want];
            for (int i = 0; i < stone.Count; i++) (sets[owner[i]] ?? (sets[owner[i]] = new List<int>())).Add(stone[i]);
            foreach (var s in sets) if (s != null) shape.stones.Add(Make(s, v, n, uv, t, weld, true));

            // plants that stand close together share one mesh and go up together
            float patch = whole * 0.11f;
            var beds = new List<KeyValuePair<Vector3, List<int>>>();
            foreach (var p in plants)
            {
                Vector3 at = v[t[p[0]]];
                int into = beds.FindIndex(b => (b.Key - at).sqrMagnitude < patch * patch);
                if (into < 0) beds.Add(new KeyValuePair<Vector3, List<int>>(at, new List<int>(p))); else beds[into].Value.AddRange(p);
            }
            foreach (var b in beds) shape.plants.Add(Make(b.Value, v, n, uv, t, weld, false));
            return shape;
        }

        private static Cut Make(List<int> tris, Vector3[] v, Vector3[] n, Vector2[] uv, int[] t, int[] weld, bool close)
        {
            var map = new Dictionary<int, int>();
            var vs = new List<Vector3>();
            var ns = new List<Vector3>();
            var us = new List<Vector2>();
            var ix = new List<int>();
            var rim = new Dictionary<long, Vector3Int>();
            Vector3 face = Vector3.zero;
            foreach (int i in tris)
            {
                for (int k = 0; k < 3; k++)
                {
                    int a = t[i + k], b = t[i + (k + 1) % 3];
                    if (!map.TryGetValue(a, out int j)) { map[a] = j = vs.Count; vs.Add(v[a]); ns.Add(n[a]); us.Add(uv[a]); }
                    ix.Add(j);
                    // an edge that only one triangle of this stone uses lies on the crack
                    long back = ((long)weld[b] << 32) | (uint)weld[a], ahead = ((long)weld[a] << 32) | (uint)weld[b];
                    if (!rim.Remove(back)) rim[ahead] = new Vector3Int(a, b, t[i + (k + 2) % 3]);
                }
                face += Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
            }
            var box = new Bounds(vs[0], Vector3.zero);
            foreach (var p in vs) box.Encapsulate(p);
            if (close)
            {
                // the broken side bulges in two steps, so a stone is a lump and has no long thin points. Its colour comes from the rock beside the crack
                Vector3 inward = -face.normalized, core = Vector3.zero;
                foreach (var e in rim.Values) core += v[e.x] / rim.Count;
                float deep = Mathf.Min(box.extents.magnitude * 0.5f, box.size.x + box.size.y + box.size.z);
                Vector3 inside = core + inward * deep;
                Vector3 Step(int i)
                {
                    float rough = Mathf.Abs(Mathf.Sin(weld[i] * 12.9898f) * 43758.547f) % 1f;
                    return Vector3.Lerp(v[i], core, 0.22f + 0.2f * rough) + inward * deep * (0.55f + 0.3f * rough);
                }
                void Side(Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc)
                {
                    Vector3 flat = Vector3.Cross(b - a, c - a).normalized;
                    if (flat.sqrMagnitude < 0.5f) return;
                    int j = vs.Count;
                    vs.Add(a); vs.Add(b); vs.Add(c);
                    ns.Add(flat); ns.Add(flat); ns.Add(flat);
                    us.Add(ua); us.Add(ub); us.Add(uc);
                    ix.Add(j); ix.Add(j + 1); ix.Add(j + 2);
                    box.Encapsulate(a); box.Encapsulate(b); box.Encapsulate(c);
                }
                foreach (var e in rim.Values)
                {
                    Vector3 a = v[e.x], b = v[e.y], a2 = Step(e.x), b2 = Step(e.y);
                    Vector2 ua = uv[e.x], ub = uv[e.y], uc = uv[e.z];
                    Side(b, a, b2, ub, ua, uc);
                    Side(a, a2, b2, ua, (ua + uc) * 0.5f, uc);
                    Side(b2, a2, inside, ub, ua, uc);
                }
            }
            Vector3 mid = box.center;
            for (int i = 0; i < vs.Count; i++) vs[i] -= mid;
            var m = new Mesh { name = "Bloom stone" };
            m.SetVertices(vs);
            m.SetNormals(ns);
            m.SetUVs(0, us);
            m.SetTriangles(ix, 0);
            m.RecalculateTangents();
            m.RecalculateBounds();
            return new Cut { mesh = m, mid = mid, size = box.size };
        }

        // Every building without rocks of its own: its models crumble, and what grows around it puffs away from the middle outward.
        internal static void Building(Unit u)
        {
            Vector3 at = u.transform.position;
            if (!Worth(at)) return;
            var body = new List<Renderer>();
            var props = u.transform.Find("props");
            foreach (var r in u.GetComponentsInChildren<Renderer>()) if (props == null || !r.transform.IsChildOf(props)) body.Add(r);
            float reach = Mathf.Max(u.definition.length, u.definition.width) * 0.5f;
            if (!Start(body, at, reach, null, 0f)) return;
            foreach (var r in body) if (r != null) r.enabled = false;
            if (props == null) return;
            // the building sinks away and is removed, so its garden moves out first
            props.SetParent(Datum.origin, true);
            props.gameObject.AddComponent<Garden>();
        }

        internal static void Coral(Unit u)
        {
            if (GameManager.IsHeadless) return;
            foreach (var r in u.GetComponentsInChildren<Renderer>()) r.enabled = false;
            float size = Mathf.Clamp(Mathf.Max(u.definition.width, u.definition.height) * 0.5f, 1.5f, 9f);
            Gore.Poof(u.transform.position + Vector3.up * size * 0.6f, size, Random.Range(0, 3));
        }
    }

    // the plants and creep patches around a hive
    internal class Garden : MonoBehaviour
    {
        private IEnumerator Start()
        {
            var all = new List<Transform>();
            foreach (Transform t in transform) { if (t.gameObject.activeSelf) all.Add(t); else Destroy(t.gameObject); }
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = true;
            Vector3 mid = Vector3.zero;
            foreach (var t in all) mid += t.position / Mathf.Max(all.Count, 1);
            Vector3 home = Datum.origin.InverseTransformPoint(mid);
            all.Sort((a, b) => (a.position - mid).sqrMagnitude.CompareTo((b.position - mid).sqrMagnitude));
            float begin = Time.time;
            for (int i = 0; i < all.Count; i++)
            {
                float due = 0.6f + (all[i].position - Datum.origin.TransformPoint(home)).magnitude / 16f + Random.Range(0f, 0.5f);
                while (Time.time - begin < due) yield return null;
                bool creep = all[i].name == "BloomGrowth";
                Vector3 at = all[i].position;
                for (int k = 0; k < (creep ? 4 : 1); k++)
                {
                    Vector3 off = creep ? Quaternion.Euler(0f, k * 90f + 20f, 0f) * Vector3.forward * 6f : Vector3.zero;
                    Gore.Poof(at + off + Vector3.up * (creep ? 0.8f : 2f), creep ? 5f : 2.6f, i + k);
                }
                Destroy(all[i].gameObject);
            }
            Destroy(gameObject, 1f);
        }
    }

    // the stones of one rock while they fall, and the rubble they leave
    internal class Rubble : MonoBehaviour
    {
        private class Stone_
        {
            public Transform t;
            public Mesh mesh;
            public Material mat;
            public Vector3 home, speed, axis;
            public Quaternion set;
            public float spin, due, rest, big;
            public bool loose, sinks, still, wet;
            public int bounces;
        }
        private class Plant_ { public GameObject g; public Vector3 at; public float due, size; public int hue; }

        internal Vector3 centre;
        internal float reach;
        internal bool sea; // everything goes under water and is gone
        private readonly List<Stone_> stones = new List<Stone_>();
        private readonly List<Plant_> plants = new List<Plant_>();
        private GameObject ruin;
        private float age, ruinAt, nextJet, nextDust, nextCloud;
        private int moving;

        private Transform Show(Crumble.Cut c, Renderer from, Vector3 scale)
        {
            var g = new GameObject("stone") { layer = from.gameObject.layer };
            g.transform.SetParent(transform, false);
            g.transform.SetPositionAndRotation(from.transform.TransformPoint(c.mid), from.transform.rotation);
            g.transform.localScale = scale;
            g.AddComponent<MeshFilter>().sharedMesh = c.mesh;
            g.AddComponent<MeshRenderer>().sharedMaterial = from.sharedMaterial;
            return g.transform;
        }

        internal void Stone(Crumble.Cut c, Renderer from, Vector3 scale)
        {
            var t = Show(c, from, scale);
            var b = t.GetComponent<MeshRenderer>().bounds;
            Vector3 p = t.localPosition, away = p - centre;
            away.y = 0f;
            float height = p.y - centre.y, size = b.extents.magnitude * 0.6f;
            var s = new Stone_ { t = t, mesh = c.mesh, mat = from.sharedMaterial, home = p, set = t.localRotation, big = size };
            float fall = Mathf.Clamp01(height / Mathf.Max(reach * 0.6f, 5f));
            s.speed = away.normalized * Random.Range(0.5f, 2.5f) * (1f + 3f * fall) + Random.insideUnitSphere * 1.2f;
            s.speed.y = Random.Range(-0.5f, 1.5f);
            s.axis = (Vector3.Cross(Vector3.up, away.normalized) + Random.insideUnitSphere * 0.7f).normalized;
            // large stones turn slowly
            s.spin = Random.Range(25f, 75f) * Mathf.Clamp(6f / Mathf.Max(size, 1f), 0.35f, 2f);
            s.due = 0.7f + Random.Range(0f, 1.5f) + 0.5f * (1f - fall);
            Vector3 land = t.position + new Vector3(s.speed.x, 0f, s.speed.z) * Mathf.Sqrt(Mathf.Max(height, 0f) / 4.9f);
            float ground = Ground.Find(land, out var hit) ? hit.point.y : Datum.LocalSeaY - 20f;
            s.rest = transform.InverseTransformPoint(new Vector3(0f, ground, 0f)).y + Mathf.Min(b.extents.y, size) * Random.Range(0.05f, 0.4f);
            // the foot of the rock has nowhere to fall: it cracks, leans outward and settles into the ground
            s.sinks = p.y < s.rest + 1.5f;
            if (s.sinks) { s.rest = p.y - b.extents.y * Random.Range(0.35f, 0.7f); s.spin = Random.Range(6f, 16f); }
            if (sea)
            {
                s.rest = transform.InverseTransformPoint(new Vector3(0f, Datum.LocalSeaY, 0f)).y - b.extents.magnitude - 12f;
                if (s.sinks) s.spin = Random.Range(3f, 9f);
            }
            stones.Add(s);
        }

        internal void Plant(Crumble.Cut c, Renderer from, Vector3 scale)
        {
            var t = Show(c, from, scale);
            plants.Add(new Plant_ { g = t.gameObject, at = t.localPosition, due = Random.Range(0.05f, 1.7f), size = Mathf.Clamp(t.GetComponent<MeshRenderer>().bounds.extents.magnitude * 0.9f, 1.5f, 22f), hue = plants.Count });
        }

        internal void Go(GameObject ruin, float after)
        {
            this.ruin = ruin;
            ruinAt = after;
            moving = stones.Count;
            Crumble.Falling += moving;
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            age += dt;
            for (int i = plants.Count - 1; i >= 0; i--)
            {
                var p = plants[i];
                if (age < p.due) continue;
                Gore.Poof(transform.TransformPoint(p.at), p.size, p.hue);
                Destroy(p.g);
                plants.RemoveAt(i);
            }
            if (ruin != null && age > ruinAt) { ruin.SetActive(true); ruin = null; }
            // dust squirts out of the cracks before anything falls
            if (age < 2.2f && age > nextJet && stones.Count > 0)
            {
                nextJet = age + 0.09f;
                var s = stones[Random.Range(0, stones.Count)];
                Gore.Rockdust(s.t.position, Mathf.Clamp(s.big, 2f, 16f), 1f);
            }
            // a skirt of dust rolls outward from the foot while the stones come down
            if (age > 0.8f && age < 3.8f && age > nextCloud && stones.Count > 0)
            {
                nextCloud = age + 0.05f;
                var s = stones[Random.Range(0, stones.Count)];
                Vector3 away = s.home - centre;
                away.y = 0f;
                // outside the rock and above its foot, or the stones hide it
                Vector3 out_ = s.home + away.normalized * s.big;
                Gore.Cloud(transform.TransformPoint(new Vector3(out_.x, Mathf.Lerp(centre.y, s.t.localPosition.y, 0.6f) + s.big * 0.5f, out_.z)), away.normalized, Mathf.Clamp(reach * 0.4f, 3f, 42f));
            }
            foreach (var s in stones)
            {
                if (s.still) continue;
                if (age < s.due)
                {
                    // the trembling grows until the stone lets go
                    float shake = Mathf.Clamp01(age / s.due) * Mathf.Min(0.03f * s.big, 0.35f);
                    s.t.localPosition = s.home + Random.insideUnitSphere * shake;
                    continue;
                }
                if (!s.loose) { s.loose = true; s.t.localPosition = s.home; }
                Vector3 p = s.t.localPosition;
                if (sea && !s.sinks && !s.wet && s.t.position.y < Datum.LocalSeaY + s.big * 0.3f)
                {
                    // the water takes most of its speed
                    s.wet = true;
                    Gore.Spray(new Vector3(s.t.position.x, Datum.LocalSeaY + 0.5f, s.t.position.z), Mathf.Clamp(s.big, 3f, 14f), Mathf.Clamp(-s.speed.y / 16f, 0.5f, 2f));
                    s.speed *= 0.35f;
                    s.spin *= 0.4f;
                }
                if (s.wet && p.y < s.rest) { Settle(s, 0f); continue; }
                if (s.sinks)
                {
                    p.y = Mathf.MoveTowards(p.y, s.rest, (0.4f + (age - s.due) * 5f) * dt);
                    s.t.localPosition = p;
                    s.t.localRotation = Quaternion.AngleAxis(s.spin * dt, s.axis) * s.t.localRotation;
                    if (p.y <= s.rest + 0.01f) Settle(s, 0.7f);
                    continue;
                }
                s.speed.y = s.wet ? Mathf.MoveTowards(s.speed.y, -7f, 5f * dt) : s.speed.y - 9.81f * dt;
                p += s.speed * dt;
                s.t.localRotation = Quaternion.AngleAxis(s.spin * dt, s.axis) * s.t.localRotation;
                if (p.y < s.rest && s.speed.y < 0f)
                {
                    p.y = s.rest;
                    float hit = -s.speed.y;
                    Dust(s, Mathf.Clamp(hit / 12f, 0.4f, 1.6f));
                    s.speed = new Vector3(s.speed.x * 0.45f, hit * 0.16f, s.speed.z * 0.45f);
                    s.spin *= 0.45f;
                    if (++s.bounces > 2 || hit < 3.5f) { s.t.localPosition = p; Settle(s, 0f); continue; }
                }
                s.t.localPosition = p;
            }
            if (moving <= 0 && plants.Count == 0 && ruin == null) Rest();
        }

        private void Settle(Stone_ s, float dust)
        {
            s.still = true;
            moving--;
            Crumble.Falling--;
            if (dust > 0f) Dust(s, dust);
        }

        private void Dust(Stone_ s, float power)
        {
            if (Time.time < nextDust || s.big < 1.2f) return;
            nextDust = Time.time + 0.03f;
            Gore.Rockdust(s.t.position, Mathf.Clamp(s.big * 1.3f, 2f, 20f), power);
        }

        // the stones that lie still become one mesh, so a field of ruins costs next to nothing
        private void Rest()
        {
            if (sea) { Destroy(gameObject); return; }
            var by = new Dictionary<Material, List<CombineInstance>>();
            foreach (var s in stones)
            {
                if (!by.TryGetValue(s.mat, out var l)) by[s.mat] = l = new List<CombineInstance>();
                l.Add(new CombineInstance { mesh = s.mesh, transform = transform.worldToLocalMatrix * s.t.localToWorldMatrix });
            }
            // far from the centre of the map single precision gets coarse, so the pile has its own middle
            foreach (var p in by)
            {
                var m = new Mesh { name = "Bloom rubble", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                for (int i = 0; i < p.Value.Count; i++) { var c = p.Value[i]; c.transform = Matrix4x4.Translate(-centre) * c.transform; p.Value[i] = c; }
                m.CombineMeshes(p.Value.ToArray(), true, true);
                m.UploadMeshData(true);
                var g = new GameObject("rubble");
                g.transform.SetParent(transform, false);
                g.transform.localPosition = centre;
                g.AddComponent<MeshFilter>().sharedMesh = m;
                g.AddComponent<MeshRenderer>().sharedMaterial = p.Key;
                own.Add(m);
            }
            foreach (var s in stones) Destroy(s.t.gameObject);
            stones.Clear();
            enabled = false;
        }

        private readonly List<Mesh> own = new List<Mesh>();

        private void OnDestroy()
        {
            Crumble.Falling -= Mathf.Max(moving, 0);
            foreach (var m in own) Destroy(m);
        }
    }
}
