using System.Collections.Generic;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Draws the creep grid as terrain-draped patches. The ground is split into 160 m chunks;
    /// a chunk with creep gets a 4 m mesh laid onto the Statics surface (terrain, roads,
    /// runways, aprons), with triangles kept only where the creep strength plus some noise is
    /// high enough, so the edge breaks up into an organic fringe. Chunks are rebuilt one at a
    /// time when their cells change. The glow follows freshness: fed creep glows amber,
    /// receding creep goes dull.
    /// </summary>
    internal static class CreepRenderer
    {
        public const float ChunkSize = 160f;
        private const float Step = 2f;
        private const int N = (int)(ChunkSize / Step) + 1;
        private const float Lift = 0.22f;
        private const float TexTile = 26f;
        // Low-frequency warp of the texture coordinates so the tile grid doesn't read as a repeating pattern from the air.
        private const float WarpScale = 90f, WarpMetres = 16f;

        private sealed class Chunk
        {
            public int Cx, Cz;
            public GameObject Go;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public float BuiltSum = -1f;
            public float Fresh;
            public bool Dirty = true;
        }

        private static readonly Dictionary<long, Chunk> chunks = new Dictionary<long, Chunk>();
        private static Material mat;
        private static bool tried;
        private static float nextScan;
        private static MaterialPropertyBlock mpb;
        private static readonly Vector3[] verts = new Vector3[N * N];
        private static readonly Vector3[] norms = new Vector3[N * N];
        private static readonly Vector2[] uvs = new Vector2[N * N];
        private static readonly float[] str = new float[N * N];
        private static readonly bool[] hit = new bool[N * N];
        private static readonly List<int> tris = new List<int>(N * N * 6);
        public static int ChunkCount => chunks.Count;
        public static int Rebuilds;

        private static bool Ready()
        {
            if (mat != null) return true;
            if (tried) return false;
            tried = true;
            Shader sh = SwarmRenderer.FindLit();
            if (sh == null) { SwarmPlugin.Log.LogWarning("Creep: no lit shader"); return false; }
            mat = new Material(sh) { name = "BloomCreep" };
            Texture2D albedo = FlockRenderer.LoadTex("Creep_albedo.png", false);
            Texture2D glow = FlockRenderer.LoadTex("Creep_glow.png", false);
            if (albedo != null) { mat.SetTexture("_BaseMap", albedo); mat.SetTexture("_MainTex", albedo); }
            // Dull and slightly darker: at 0.35 smoothness the sheet caught the sky and read as wet grey plastic (Nick 12-27).
            mat.SetColor("_BaseColor", new Color(0.78f, 0.76f, 0.8f, 1f));
            mat.SetFloat("_Smoothness", 0.04f);
            mat.SetFloat("_Glossiness", 0.04f);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.SetFloat("_EnvironmentReflections", 0f);
            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            if (glow != null)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetTexture("_EmissionMap", glow);
                mat.SetColor("_EmissionColor", Amber(1f));
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            mpb = new MaterialPropertyBlock();
            return true;
        }

        // Creep glow amber #FFB040, brighter with freshness.
        private static Color Amber(float fresh) => new Color(1f, 176f / 255f, 64f / 255f) * Mathf.Lerp(0.03f, 0.45f, fresh); // dull amber: at 2.2 the creep lit up whole fields at night (Nick 12-27)

        public static void Tick()
        {
            if (Creep.CellCount == 0 && chunks.Count == 0) return;
            if (!Ready()) return;
            float now = Time.time;
            if (now >= nextScan)
            {
                nextScan = now + 1f;
                Scan();
            }
            // One rebuild per frame at most.
            foreach (Chunk c in chunks.Values)
                if (c.Dirty) { Build(c); break; }
            Vector3 origin = Datum.originPosition;
            foreach (Chunk c in chunks.Values)
            {
                if (c.Go == null) continue;
                c.Go.transform.position = new Vector3(c.Cx * ChunkSize, 0f, c.Cz * ChunkSize) + origin;
            }
        }

        /// <summary>Marks chunks whose cells changed enough, and works out their freshness.</summary>
        private static void Scan()
        {
            var sums = new Dictionary<long, Vector2>();
            foreach (var kv in Creep.Cells)
            {
                int cx = (int)(kv.Key >> 32), cz = (int)(uint)kv.Key;
                Vector3 g = new Vector3((cx + 0.5f) * Creep.CellSize, 0f, (cz + 0.5f) * Creep.CellSize);
                long ck = Key(Mathf.FloorToInt(g.x / ChunkSize), Mathf.FloorToInt(g.z / ChunkSize));
                sums.TryGetValue(ck, out Vector2 s);
                s.x += kv.Value.Strength;
                s.y += Creep.Freshness(kv.Value) * kv.Value.Strength;
                sums[ck] = s;
            }
            foreach (var kv in sums)
            {
                if (!chunks.TryGetValue(kv.Key, out Chunk c))
                {
                    if (kv.Value.x < 0.2f) continue;
                    c = new Chunk { Cx = (int)(kv.Key >> 32), Cz = (int)(uint)kv.Key };
                    chunks[kv.Key] = c;
                }
                if (Mathf.Abs(kv.Value.x - c.BuiltSum) > 0.6f) c.Dirty = true;
                c.Fresh = kv.Value.x > 0f ? kv.Value.y / kv.Value.x : 0f;
                if (c.Renderer != null)
                {
                    Tint(c);
                }
            }
            // Chunks whose creep is gone.
            var gone = new List<long>();
            foreach (var kv in chunks) if (!sums.ContainsKey(kv.Key)) gone.Add(kv.Key);
            foreach (long k in gone) { Object.Destroy(chunks[k].Go); chunks.Remove(k); }
        }

        private static float CellStrength(float gx, float gz)
        {
            // Bilinear over cell centres.
            float fx = gx / Creep.CellSize - 0.5f, fz = gz / Creep.CellSize - 0.5f;
            int x0 = Mathf.FloorToInt(fx), z0 = Mathf.FloorToInt(fz);
            float tx = fx - x0, tz = fz - z0;
            float a = S(x0, z0), b = S(x0 + 1, z0), c = S(x0, z0 + 1), d = S(x0 + 1, z0 + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), tz);
        }

        private static float S(int cx, int cz) => Creep.Cells.TryGetValue(Creep.Key(cx, cz), out CreepCell c) ? c.Strength : 0f;

        private static void Build(Chunk c)
        {
            c.Dirty = false;
            Rebuilds++;
            Vector3 origin = Datum.originPosition;
            float bx = c.Cx * ChunkSize, bz = c.Cz * ChunkSize;
            int mask = 1 << PhysicsLayers.Statics;
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    int i = z * N + x;
                    float gx = bx + x * Step, gz = bz + z * Step;
                    float s = CellStrength(gx, gz);
                    // Two octaves of noise break the edge into fingers and islands.
                    float n = Mathf.PerlinNoise(gx * 0.031f + 17.3f, gz * 0.031f + 4.1f) * 0.6f + Mathf.PerlinNoise(gx * 0.11f, gz * 0.11f) * 0.4f;
                    str[i] = s * 1.4f + (n - 0.5f) * 0.7f;
                    hit[i] = false;
                    if (str[i] < 0.2f) continue;
                    Vector3 from = new Vector3(gx + origin.x, 4000f + origin.y, gz + origin.z);
                    if (Physics.Raycast(from, Vector3.down, out RaycastHit h, 8000f, mask, QueryTriggerInteraction.Ignore) && h.point.y - origin.y > 0.5f)
                    {
                        hit[i] = true;
                        // Thin at the edges so the sheet tucks into the ground instead of ending in a lifted lip.
                        float edge = Mathf.Clamp01((str[i] - 0.3f) / 0.35f);
                        verts[i] = new Vector3(x * Step, h.point.y - origin.y + Mathf.Lerp(-0.15f, Lift + 0.6f * (1f - h.normal.y), edge), z * Step);
                        norms[i] = h.normal;
                    }
                    float wx = (Mathf.PerlinNoise(gx / WarpScale + 13.1f, gz / WarpScale + 7.7f) - 0.5f) * 2f * WarpMetres;
                    float wz = (Mathf.PerlinNoise(gx / WarpScale + 41.3f, gz / WarpScale + 29.9f) - 0.5f) * 2f * WarpMetres;
                    // A second, slower warp breaks up the grid over whole fields.
                    wx += (Mathf.PerlinNoise(gx / 350f + 3.3f, gz / 350f + 9.1f) - 0.5f) * 2f * 45f;
                    wz += (Mathf.PerlinNoise(gx / 350f + 61.7f, gz / 350f + 17.5f) - 0.5f) * 2f * 45f;
                    uvs[i] = new Vector2((gx + wx) / TexTile, (gz + wz) / TexTile);
                }
            c.BuiltSum = 0f;
            // Track the chunk total in cell units for the change test.
            foreach (var kv in Creep.Cells)
            {
                int cx = (int)(kv.Key >> 32), cz = (int)(uint)kv.Key;
                if (Mathf.FloorToInt((cx + 0.5f) * Creep.CellSize / ChunkSize) == c.Cx && Mathf.FloorToInt((cz + 0.5f) * Creep.CellSize / ChunkSize) == c.Cz)
                    c.BuiltSum += kv.Value.Strength;
            }
            tris.Clear();
            for (int z = 0; z < N - 1; z++)
                for (int x = 0; x < N - 1; x++)
                {
                    int a = z * N + x, b = a + 1, d = a + N, e = d + 1;
                    if (hit[a] && hit[d] && hit[b] && Mathf.Min(str[a], Mathf.Min(str[d], str[b])) > 0.3f && Steady(a, d, b)) { tris.Add(a); tris.Add(d); tris.Add(b); }
                    if (hit[b] && hit[d] && hit[e] && Mathf.Min(str[b], Mathf.Min(str[d], str[e])) > 0.3f && Steady(b, d, e)) { tris.Add(b); tris.Add(d); tris.Add(e); }
                }
            if (tris.Count == 0)
            {
                if (c.Go != null) c.Go.SetActive(false);
                return;
            }
            if (c.Go == null)
            {
                c.Go = new GameObject("BloomCreep " + c.Cx + "," + c.Cz);
                Object.DontDestroyOnLoad(c.Go);
                c.Mesh = new Mesh { name = "BloomCreep", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                c.Go.AddComponent<MeshFilter>().sharedMesh = c.Mesh;
                c.Renderer = c.Go.AddComponent<MeshRenderer>();
                c.Renderer.sharedMaterial = mat;
                c.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            c.Go.SetActive(true);
            c.Mesh.Clear();
            c.Mesh.vertices = verts;
            c.Mesh.normals = norms;
            c.Mesh.uv = uvs;
            c.Mesh.SetTriangles(tris, 0);
            c.Mesh.RecalculateBounds();
            c.Go.transform.position = new Vector3(bx, 0f, bz) + origin;
            Tint(c);
        }

        /// <summary>Fed creep glows amber; unfed creep loses its glow and goes dull and dark.</summary>
        private static void Tint(Chunk c)
        {
            mpb.SetColor("_EmissionColor", Amber(c.Fresh));
            mpb.SetColor("_BaseColor", Color.Lerp(new Color(0.55f, 0.55f, 0.58f), Color.white, c.Fresh));
            c.Renderer.SetPropertyBlock(mpb);
        }

        /// <summary>Skips triangles that bridge a big height step (a wall, a bridge edge, a cliff).</summary>
        private static bool Steady(int a, int b, int d)
        {
            float lo = Mathf.Min(verts[a].y, Mathf.Min(verts[b].y, verts[d].y));
            float hi = Mathf.Max(verts[a].y, Mathf.Max(verts[b].y, verts[d].y));
            return hi - lo < 1.8f; // 2 m grid: anything steeper is a wall or a ledge
        }

        private static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        public static void Clear()
        {
            foreach (Chunk c in chunks.Values) if (c.Go != null) Object.Destroy(c.Go);
            chunks.Clear();
        }
    }
}
