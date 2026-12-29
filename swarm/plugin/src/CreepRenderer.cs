using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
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
            public float BuiltSum = -1f, Sum;
            public float Fresh;
            public bool Dirty = true;
            // Ground under the chunk, found once by a batched raycast job and kept: rebuilds only redo
            // which triangles show. Raycasting 6,561 points per rebuild cost 12-14 ms a frame at 30k+ creatures.
            public float[] H;      // ground height (global) or NaN
            public float[] Ny;     // ground normal y
            public Vector2[] UV;
            public float[] Noise;
            // Coarser copies for distant chunks (8 m and 32 m grids): at 80k creatures the creep covered
            // over a thousand chunks and 16+ million triangles at the full 2 m grid (stress80k3).
            public Mesh Mid, Far;
            public int Shown = -1;
            // Which detail levels hold the current creep (bit 0 full, 1 mid, 2 far). Only the level in view is built;
            // another is built when the camera asks for it.
            public int Built;
        }
        private static Vector3 placedOrigin = new Vector3(float.NaN, 0f, 0f);
        public static int ChunksFull, ChunksMid, ChunksFar;
        public static long ScanTicks, ScanMax;

        private static NativeArray<RaycastCommand> rayCmds;
        private static NativeArray<RaycastHit> rayHits;
        private static JobHandle rayJob;
        private static Chunk rayChunk;
        private static Vector3 rayOrigin;
        private static readonly float[] cellGrid = new float[12 * 12];

        private static readonly Dictionary<long, Chunk> chunks = new Dictionary<long, Chunk>();
        private static Material mat;
        private static bool tried;
        private static float nextScan;
        private static MaterialPropertyBlock mpb;
        private static readonly Vector3[] verts = new Vector3[N * N];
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
                long tq = Prof.Now;
                Scan();
                long el = Prof.Now - tq; ScanTicks += el; if (el > ScanMax) ScanMax = el;
            }
            // Ground for a chunk comes from a raycast job scheduled the frame before.
            if (rayChunk != null)
            {
                rayJob.Complete();
                Chunk rc = rayChunk;
                rayChunk = null;
                if (chunks.TryGetValue(Key(rc.Cx, rc.Cz), out Chunk still) && still == rc) { TakeGround(rc); Build(rc); }
            }
            else
            {
                // One rebuild per frame at most: the dirty chunk nearest the camera. Taking the first dirty one
                // in dictionary order starved the rest, which then stood as hard-edged squares (68k film).
                Camera bc = Camera.main;
                Vector3 bcg = bc != null ? bc.transform.position - Datum.originPosition : Vector3.zero;
                Chunk pick = null;
                float pd = float.MaxValue;
                foreach (Chunk c in chunks.Values)
                {
                    if (!c.Dirty) continue;
                    float dx = (c.Cx + 0.5f) * ChunkSize - bcg.x, dz = (c.Cz + 0.5f) * ChunkSize - bcg.z;
                    float d = dx * dx + dz * dz - (c.Go == null ? 4e6f : 0f); // never-built chunks first nearby
                    if (d < pd) { pd = d; pick = c; }
                }
                if (pick != null) { if (pick.H == null) ScheduleGround(pick); else Build(pick); }
            }
            Vector3 origin = Datum.originPosition;
            bool moved = origin != placedOrigin;
            placedOrigin = origin;
            Camera cam = Camera.main;
            Vector3 camG = cam != null ? cam.transform.position - origin : Vector3.zero;
            float zoom = cam != null ? SwarmRenderer.Zoom(cam) : 1f;
            int f0 = 0, f1 = 0, f2 = 0;
            foreach (Chunk c in chunks.Values)
            {
                if (c.Go == null || !c.Go.activeSelf) continue;
                if (moved) c.Go.transform.position = new Vector3(c.Cx * ChunkSize, 0f, c.Cz * ChunkSize) + origin;
                float dx = (c.Cx + 0.5f) * ChunkSize - camG.x, dz = (c.Cz + 0.5f) * ChunkSize - camG.z;
                float d2 = (dx * dx + dz * dz) * zoom;
                int want = d2 < 900f * 900f ? 0 : (d2 < 3500f * 3500f ? 1 : 2);
                if ((c.Built & (1 << want)) == 0) { c.Dirty = true; want = c.Shown; } // keep the old level until rebuilt
                if (want != c.Shown && want >= 0)
                {
                    c.Shown = want;
                    c.Go.GetComponent<MeshFilter>().sharedMesh = want == 0 ? c.Mesh : want == 1 ? c.Mid : c.Far;
                }
                if (want <= 0) f0++; else if (want == 1) f1++; else f2++;
            }
            ChunksFull = f0; ChunksMid = f1; ChunksFar = f2;
        }

        private static readonly List<Vector3> lv = new List<Vector3>();
        private static readonly List<Vector2> luv = new List<Vector2>();
        private static readonly List<int> lt = new List<int>();
        private static readonly int[] remap = new int[N * N];

        /// <summary>Coarse copy of the current build: every 'step'-th grid point.</summary>
        private static Mesh Coarse(Chunk c, Mesh into, int step)
        {
            lv.Clear(); luv.Clear(); lt.Clear();
            int n = (N - 1) / step + 1;
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    int i = (z * step) * N + x * step;
                    remap[z * n + x] = -1;
                    if (!hit[i]) continue;
                    remap[z * n + x] = lv.Count;
                    lv.Add(verts[i]); luv.Add(c.UV[i]);
                }
            float tall = 1.8f * step;
            for (int z = 0; z < n - 1; z++)
                for (int x = 0; x < n - 1; x++)
                {
                    int a = z * n + x, b = a + 1, d = a + n, e = d + 1;
                    int ia = (z * step) * N + x * step, ib = ia + step, id = ia + step * N, ie = id + step;
                    if (remap[a] >= 0 && remap[b] >= 0 && remap[d] >= 0 && Mathf.Min(str[ia], Mathf.Min(str[id], str[ib])) > 0.3f && Span(ia, id, ib) < tall) { lt.Add(remap[a]); lt.Add(remap[d]); lt.Add(remap[b]); }
                    if (remap[b] >= 0 && remap[d] >= 0 && remap[e] >= 0 && Mathf.Min(str[ib], Mathf.Min(str[id], str[ie])) > 0.3f && Span(ib, id, ie) < tall) { lt.Add(remap[b]); lt.Add(remap[d]); lt.Add(remap[e]); }
                }
            if (into == null) into = new Mesh { name = "BloomCreepLod" + step };
            into.Clear();
            if (lt.Count == 0) return into;
            into.SetVertices(lv);
            into.SetUVs(0, luv);
            into.SetTriangles(lt, 0);
            into.RecalculateNormals();
            into.RecalculateBounds();
            return into;
        }

        private static float Span(int a, int b, int d)
        {
            float lo = Mathf.Min(verts[a].y, Mathf.Min(verts[b].y, verts[d].y));
            float hi = Mathf.Max(verts[a].y, Mathf.Max(verts[b].y, verts[d].y));
            return hi - lo;
        }

        /// <summary>Marks chunks whose cells changed enough, and works out their freshness.</summary>
        private static int scanVersion = -1;
        private static readonly List<long> gone = new List<long>();

        private static void Scan()
        {
            // Sums come from the creep's own sliced pass; nothing to do until a new pass is published.
            if (Creep.ChunkSumsVersion == scanVersion) return;
            scanVersion = Creep.ChunkSumsVersion;
            Dictionary<long, Vector2> sums = Creep.ChunkSums;
            foreach (var kv in sums)
            {
                if (!chunks.TryGetValue(kv.Key, out Chunk c))
                {
                    if (kv.Value.x < 0.2f) continue;
                    c = new Chunk { Cx = (int)(kv.Key >> 32), Cz = (int)(uint)kv.Key };
                    chunks[kv.Key] = c;
                }
                c.Sum = kv.Value.x;
                if (Mathf.Abs(kv.Value.x - c.BuiltSum) > Mathf.Max(0.6f, 0.08f * c.BuiltSum)) c.Dirty = true;
                c.Fresh = kv.Value.x > 0f ? kv.Value.y / kv.Value.x : 0f;
                if (c.Renderer != null)
                {
                    Tint(c);
                }
            }
            // Chunks whose creep is gone.
            gone.Clear();
            foreach (var kv in chunks) if (!sums.ContainsKey(kv.Key)) gone.Add(kv.Key);
            foreach (long k in gone) { Kill(chunks[k]); chunks.Remove(k); }
        }

        private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        private static void ScheduleGround(Chunk c)
        {
            if (!rayCmds.IsCreated)
            {
                rayCmds = new NativeArray<RaycastCommand>(N * N, Allocator.Persistent);
                rayHits = new NativeArray<RaycastHit>(N * N, Allocator.Persistent);
            }
            Vector3 origin = Datum.originPosition;
            rayOrigin = origin;
            float bx = c.Cx * ChunkSize, bz = c.Cz * ChunkSize;
            var q = new QueryParameters(1 << PhysicsLayers.Statics, false, QueryTriggerInteraction.Ignore, false);
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                    rayCmds[z * N + x] = new RaycastCommand(new Vector3(bx + x * Step + origin.x, 4000f + origin.y, bz + z * Step + origin.z), Vector3.down, q, 8000f);
            rayJob = RaycastCommand.ScheduleBatch(rayCmds, rayHits, 64, 1, default(JobHandle));
            JobHandle.ScheduleBatchedJobs();
            rayChunk = c;
        }

        private static void TakeGround(Chunk c)
        {
            float bx = c.Cx * ChunkSize, bz = c.Cz * ChunkSize;
            c.H = new float[N * N]; c.Ny = new float[N * N]; c.UV = new Vector2[N * N]; c.Noise = new float[N * N];
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    int i = z * N + x;
                    float gx = bx + x * Step, gz = bz + z * Step;
                    RaycastHit h = rayHits[i];
#pragma warning disable 618
                    bool got = h.colliderInstanceID != 0 && h.point.y - rayOrigin.y > 0.5f;
#pragma warning restore 618
                    c.H[i] = got ? h.point.y - rayOrigin.y : float.NaN;
                    c.Ny[i] = got ? h.normal.y : 1f;
                    // Two octaves of noise break the edge into fingers and islands.
                    c.Noise[i] = ((Mathf.PerlinNoise(gx * 0.031f + 17.3f, gz * 0.031f + 4.1f) * 0.6f + Mathf.PerlinNoise(gx * 0.11f, gz * 0.11f) * 0.4f) - 0.5f) * 0.7f;
                    float wx = (Mathf.PerlinNoise(gx / WarpScale + 13.1f, gz / WarpScale + 7.7f) - 0.5f) * 2f * WarpMetres;
                    float wz = (Mathf.PerlinNoise(gx / WarpScale + 41.3f, gz / WarpScale + 29.9f) - 0.5f) * 2f * WarpMetres;
                    // A second, slower warp breaks up the grid over whole fields.
                    wx += (Mathf.PerlinNoise(gx / 350f + 3.3f, gz / 350f + 9.1f) - 0.5f) * 2f * 45f;
                    wz += (Mathf.PerlinNoise(gx / 350f + 61.7f, gz / 350f + 17.5f) - 0.5f) * 2f * 45f;
                    c.UV[i] = new Vector2((gx + wx) / TexTile, (gz + wz) / TexTile);
                }
        }

        private static int WantLod(Chunk c)
        {
            Camera cam = Camera.main;
            if (cam == null) return 0;
            Vector3 camG = cam.transform.position - Datum.originPosition;
            float dx = (c.Cx + 0.5f) * ChunkSize - camG.x, dz = (c.Cz + 0.5f) * ChunkSize - camG.z;
            float d2 = (dx * dx + dz * dz) * SwarmRenderer.Zoom(cam);
            return d2 < 900f * 900f ? 0 : (d2 < 3500f * 3500f ? 1 : 2);
        }

        private static void Build(Chunk c)
        {
            c.Dirty = false;
            Rebuilds++;
            Vector3 origin = Datum.originPosition;
            float bx = c.Cx * ChunkSize, bz = c.Cz * ChunkSize;
            // Cell strengths around the chunk, read once, then sampled bilinearly over cell centres.
            int per = Mathf.RoundToInt(ChunkSize / Creep.CellSize);
            int cx0 = c.Cx * per - 1, cz0 = c.Cz * per - 1, gw = per + 3;
            for (int z = 0; z < gw; z++)
                for (int x = 0; x < gw; x++)
                    cellGrid[z * 12 + x] = Creep.Cells.TryGetValue(Creep.Key(cx0 + x, cz0 + z), out CreepCell cc) ? cc.Strength : 0f;
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    int i = z * N + x;
                    float gx = bx + x * Step, gz = bz + z * Step;
                    float fx = gx / Creep.CellSize - 0.5f - cx0, fz = gz / Creep.CellSize - 0.5f - cz0;
                    int x0 = Mathf.Clamp((int)System.Math.Floor(fx), 0, gw - 2), z0 = Mathf.Clamp((int)System.Math.Floor(fz), 0, gw - 2);
                    float tx = Mathf.Clamp01(fx - x0), tz = Mathf.Clamp01(fz - z0);
                    float sa = cellGrid[z0 * 12 + x0], sb = cellGrid[z0 * 12 + x0 + 1], sc = cellGrid[(z0 + 1) * 12 + x0], sd = cellGrid[(z0 + 1) * 12 + x0 + 1];
                    float st = (sa + (sb - sa) * tx) + ((sc + (sd - sc) * tx) - (sa + (sb - sa) * tx)) * tz;
                    str[i] = st * 1.4f + c.Noise[i];
                    float hy = c.H[i];
                    hit[i] = str[i] >= 0.2f && !float.IsNaN(hy);
                    if (!hit[i]) continue;
                    // Thin at the edges so the sheet tucks into the ground instead of ending in a lifted lip.
                    float edge = Mathf.Clamp01((str[i] - 0.3f) / 0.35f);
                    verts[i] = new Vector3(x * Step, hy + Mathf.Lerp(-0.15f, Lift + 0.6f * (1f - c.Ny[i]), edge), z * Step);
                }
            c.BuiltSum = c.Sum;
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
                c.Mesh.MarkDynamic();
                c.Go.AddComponent<MeshFilter>().sharedMesh = c.Mesh;
                c.Renderer = c.Go.AddComponent<MeshRenderer>();
                c.Renderer.sharedMaterial = mat;
                c.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            c.Go.SetActive(true);
            // Only the detail level the camera wants now: building all three each time was most of creepDraw.
            int lod = WantLod(c);
            if (lod == 0)
            {
                c.Mesh.Clear();
                c.Mesh.vertices = verts;
                c.Mesh.uv = c.UV;
                c.Mesh.SetTriangles(tris, 0);
                c.Mesh.RecalculateNormals();
                c.Mesh.RecalculateBounds();
            }
            else if (lod == 1) c.Mid = Coarse(c, c.Mid, 4);
            else c.Far = Coarse(c, c.Far, 16);
            c.Built = 1 << lod;
            c.Shown = lod;
            c.Go.GetComponent<MeshFilter>().sharedMesh = lod == 1 ? c.Mid : lod == 2 ? c.Far : c.Mesh;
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

        private static void Kill(Chunk c)
        {
            if (c.Go != null) Object.Destroy(c.Go);
            if (c.Mesh != null) Object.Destroy(c.Mesh);
            if (c.Mid != null) Object.Destroy(c.Mid);
            if (c.Far != null) Object.Destroy(c.Far);
        }

        private static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        public static void Clear()
        {
            if (rayChunk != null) { rayJob.Complete(); rayChunk = null; }
            foreach (Chunk c in chunks.Values) Kill(c);
            chunks.Clear();
        }
    }
}
