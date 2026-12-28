using System.Collections.Generic;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Simpler copies of the baked crowd frames for distant creatures, made by vertex clustering:
    /// vertices of the first frame are grouped on a grid, every frame moves each group to the average
    /// of its members, and triangles that collapse are dropped. All frames share one grouping.
    /// </summary>
    internal static class MeshLod
    {
        /// <param name="divisions">Grid cells along the longest side of the model.</param>
        public static Mesh[] Simplify(List<Mesh> frames, float divisions)
        {
            var result = new Mesh[frames.Count];
            Mesh m0 = frames[0];
            Vector3[] v0 = m0.vertices;
            int[] tris = m0.triangles;
            Vector2[] uv0 = m0.uv;
            Bounds bb = m0.bounds;
            float cell = Mathf.Max(bb.size.x, Mathf.Max(bb.size.y, bb.size.z)) / divisions;
            var cellOf = new Dictionary<long, int>();
            int[] map = new int[v0.Length];
            var counts = new List<int>();
            var firstOf = new List<int>();
            for (int i = 0; i < v0.Length; i++)
            {
                Vector3 q = (v0[i] - bb.min) / cell;
                long key = ((long)Mathf.FloorToInt(q.x) << 40) ^ ((long)Mathf.FloorToInt(q.y) << 20) ^ (long)Mathf.FloorToInt(q.z);
                if (!cellOf.TryGetValue(key, out int c)) { c = counts.Count; cellOf[key] = c; counts.Add(0); firstOf.Add(i); }
                map[i] = c;
                counts[c]++;
            }
            int nc = counts.Count;
            var newTris = new List<int>(tris.Length);
            var seen = new HashSet<long>();
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int a = map[tris[t]], b = map[tris[t + 1]], c = map[tris[t + 2]];
                if (a == b || b == c || a == c) continue;
                // Drop duplicates of the same collapsed triangle (same winding).
                int lo = Mathf.Min(a, Mathf.Min(b, c));
                long key = lo == a ? ((long)a << 42) | ((long)b << 21) | (long)c : lo == b ? ((long)b << 42) | ((long)c << 21) | (long)a : ((long)c << 42) | ((long)a << 21) | (long)b;
                if (!seen.Add(key)) continue;
                newTris.Add(a); newTris.Add(b); newTris.Add(c);
            }
            var uv = new Vector2[nc];
            if (uv0 != null && uv0.Length == v0.Length) for (int c = 0; c < nc; c++) uv[c] = uv0[firstOf[c]];
            int[] triArr = newTris.ToArray();
            var pos = new Vector3[nc];
            for (int f = 0; f < frames.Count; f++)
            {
                Vector3[] vf = frames[f].vertices;
                if (vf.Length != v0.Length) { result[f] = frames[f]; continue; }
                System.Array.Clear(pos, 0, nc);
                for (int i = 0; i < vf.Length; i++) pos[map[i]] += vf[i];
                for (int c = 0; c < nc; c++) pos[c] /= counts[c];
                var m = new Mesh { name = frames[f].name + "_lod" + divisions };
                m.vertices = pos;
                m.uv = uv;
                m.triangles = triArr;
                m.RecalculateNormals();
                m.normals = SafeNormals(m.normals);
                m.RecalculateBounds();
                m.UploadMeshData(false); // kept readable only until the size line is logged; small anyway
                result[f] = m;
            }
            return result;
        }

        public static int Fixed;

        /// <summary>
        /// Every normal made unit length; zero or broken ones point up. A zero normal lights as NaN, and one NaN pixel
        /// blows up in the game's bloom into a white sun-sized glare (playtest 12-28: glare over big packs).
        /// </summary>
        public static Vector3[] SafeNormals(Vector3[] n)
        {
            for (int i = 0; i < n.Length; i++)
            {
                Vector3 v = n[i];
                float m = v.sqrMagnitude;
                if (!(m > 1e-6f) || float.IsNaN(m) || float.IsInfinity(m)) { n[i] = Vector3.up; Fixed++; }
                else n[i] = v / Mathf.Sqrt(m);
            }
            return n;
        }
    }
}
