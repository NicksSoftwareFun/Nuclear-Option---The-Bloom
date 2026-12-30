using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Coral and Bloom-rock decoration that takes over creeped ground. Each creep cell has a fixed set of spots;
    /// the longer the cell has been creeped the more of them fill in and the bigger the pieces grow. When the creep
    /// recedes they shrink away. Drawn GPU-instanced, no colliders (like trees).
    /// </summary>
    internal static class Scatter
    {
        private const int Kinds = 9, Types = Kinds * 3; // kind * 3 + growth stage (sprout, young, grown)
        private static Mesh[] lod0, lod1;
        private static readonly bool[] keepFull = new bool[Types];
        private static Material mat;
        private static bool tried;

        private struct Spot { public Vector3 G; public Quaternion Rot; public byte Kind, MaxStage; public float Size, Appear, ToB, ToC, Shown; public bool Ok; }
        // Read by the worker rebuild while the main thread adds cells, hence the concurrent dictionary.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, Spot[]> spots = new System.Collections.Concurrent.ConcurrentDictionary<long, Spot[]>();
        private static List<Matrix4x4>[] list0 = new List<Matrix4x4>[Types], list1 = new List<Matrix4x4>[Types];
        private static List<Matrix4x4>[] next0 = new List<Matrix4x4>[Types], next1 = new List<Matrix4x4>[Types];
        private static readonly Matrix4x4[] batch = new Matrix4x4[1023];
        private static float nextRebuild;
        private static Vector3 builtOrigin;
        public static int Pieces;

        // Rocks first, then corals, the strangest growths only on old creep.
        // Rocks, Crust, Fangs, Tubes, Fans, Whips, Antler, Pods, Table: rocks and crust most common, pods and tables rarest.
        private static readonly byte[] pool = { 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 8 };
        // Rough height of each stage relative to the one before, so a swap keeps the same size on screen.
        private const float StageRatio = 2.5f, SwapSecs = 8f, SettleSecs = 20f, SproutSecs = 40f;

        private static void Load()
        {
            tried = true;
            try
            {
                byte[] gz = FlockRenderer.Resource("scatter.bin.gz");
                if (gz == null) return;
                using (var r = new BinaryReader(new GZipStream(new MemoryStream(gz), CompressionMode.Decompress)))
                {
                    if (new string(r.ReadChars(4)) != "BSCT") return;
                    int n = r.ReadInt32();
                    lod0 = new Mesh[Types]; lod1 = new Mesh[Types];
                    for (int m = 0; m < n; m++)
                    {
                        string name = new string(r.ReadChars(r.ReadByte()));
                        int v = r.ReadInt32(), t = r.ReadInt32();
                        var pos = new Vector3[v]; var nor = new Vector3[v]; var uv = new Vector2[v]; var tri = new int[t * 3];
                        for (int i = 0; i < v; i++) pos[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        for (int i = 0; i < v; i++) nor[i] = new Vector3(r.ReadSByte(), r.ReadSByte(), r.ReadSByte()) / 127f;
                        for (int i = 0; i < v; i++) uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                        for (int i = 0; i < t * 3; i++) tri[i] = r.ReadUInt16();
                        var mesh = new Mesh { name = "BloomScatter " + name, vertices = pos, normals = nor, uv = uv, triangles = tri };
                        mesh.RecalculateBounds();
                        if (name.EndsWith("_LOD1")) lod1[m / 2] = mesh; else lod0[m / 2] = mesh;
                        // The coarse whips, tubes and pods lose most of their glowing tips (50-90% less glow), the table coral turns 10% darker, so the creep
                        // went dull at the distance where they switch. These three keep the full model; the far cells draw
                        // only the smallest size, so the cost stays low.
                        if (name.EndsWith("_LOD1") && (name.StartsWith("CreepWhips") || name.StartsWith("CreepTubes") || name.StartsWith("CreepPods") || name.StartsWith("CreepTable"))) keepFull[m / 2] = true;
                    }
                    for (int k = 0; k < Types; k++) if (keepFull[k]) lod1[k] = null;
                }
                Shader sh = SwarmRenderer.FindLit();
                if (sh == null) { lod0 = null; return; }
                mat = new Material(sh) { enableInstancing = true, name = "BloomScatter" };
                Texture2D albedo = FlockRenderer.LoadTex("Scatter_albedo.png", false);
                Texture2D glow = FlockRenderer.LoadTex("Scatter_glow.png", false);
                if (albedo != null) { mat.SetTexture("_BaseMap", albedo); mat.SetTexture("_MainTex", albedo); }
                mat.SetFloat("_Smoothness", 0.3f);
                mat.SetFloat("_Metallic", 0f);
                if (glow != null)
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetTexture("_EmissionMap", glow);
                    mat.SetColor("_EmissionColor", new Color(1f, 0.69f, 0.25f) * 0.4f);
                }
                for (int k = 0; k < Types; k++) { list0[k] = new List<Matrix4x4>(); list1[k] = new List<Matrix4x4>(); next0[k] = new List<Matrix4x4>(); next1[k] = new List<Matrix4x4>(); }
                SwarmPlugin.Log.LogInfo("Creep scatter ready: 9 kinds in 3 growth sizes");
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogError("Creep scatter load failed: " + ex.Message); lod0 = null; }
        }

        private static Spot[] MakeSpots(long key, int cx, int cz)
        {
            int per = Mathf.Clamp(Settings.ScatterPerCell.Value, 0, 24);
            var s = new Spot[per];
            uint h = (uint)(cx * 73856093) ^ (uint)(cz * 19349663) ^ 0x9E3779B9u;
            Vector3 o = Datum.originPosition;
            for (int k = 0; k < per; k++)
            {
                h = h * 1664525u + 1013904223u; float r1 = (h >> 8) / 16777216f;
                h = h * 1664525u + 1013904223u; float r2 = (h >> 8) / 16777216f;
                h = h * 1664525u + 1013904223u; float r3 = (h >> 8) / 16777216f;
                h = h * 1664525u + 1013904223u; float r4 = (h >> 8) / 16777216f;
                float gx = (cx + r1) * Creep.CellSize, gz = (cz + r2) * Creep.CellSize;
                // Later spots appear on older creep and grow bigger.
                float appear = 15f + 300f * (k / (float)Mathf.Max(1, per - 1)) * (0.6f + 0.4f * r3);
                h = h * 1664525u + 1013904223u; float r5 = (h >> 8) / 16777216f;
                h = h * 1664525u + 1013904223u; float r6 = (h >> 8) / 16777216f;
                // About a third of spots grow all the way, the rest stop as sprouts or young growths.
                byte maxStage = (byte)(r5 < 0.33f ? 2 : r5 < 0.7f ? 1 : 0);
                float toB = Mathf.Max(appear + SproutSecs + 20f, 102f + r6 * 60f);
                float toC = Mathf.Max(toB + SettleSecs + 20f, 186f + r6 * 90f);
                Spot sp = new Spot { Kind = pool[(int)(r4 * pool.Length) % pool.Length], MaxStage = maxStage, Appear = appear, ToB = toB, ToC = toC, Size = 0.75f + 0.5f * r3 };
                if (Physics.Raycast(new Vector3(gx + o.x, 4000f + o.y, gz + o.z), Vector3.down, out RaycastHit hit, 8000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)
                    && IsGround(hit.collider) && hit.point.y - o.y > 0.5f && hit.normal.y > 0.75f)
                {
                    sp.G = hit.point - o;
                    sp.Rot = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, hit.normal), 0.6f) * Quaternion.Euler(0f, r1 * 360f + r2 * 97f, 0f);
                    sp.Ok = true;
                }
                s[k] = sp;
            }
            return s;
        }

        private static int namesLogged;

        /// <summary>Open ground only: the terrain, not roads, runways, buildings or bridge decks.</summary>
        internal static bool IsGround(Collider c)
        {
            if (c == null) return false;
            if (namesLogged < 4) { namesLogged++; SwarmPlugin.Log.LogInfo($"Creep scatter ground sample: {c.GetType().Name} '{c.gameObject.name}'"); }
            if (c.GetType().Name == "TerrainCollider") return true;
            if (c.GetComponentInParent<Unit>() != null) return false;
            string n = c.gameObject.name.ToLowerInvariant();
            return n.Contains("terrain") || n.Contains("chunk") || n == "mine"; // the open pit on Inverno is a mesh of its own
        }

        /// <summary>Matrix4x4.TRS without the Unity call (uniform scale).</summary>
        private static Matrix4x4 Trs(Vector3 p, Quaternion q, float sc)
        {
            float x = q.x, y = q.y, z = q.z, w = q.w;
            float xx = x * x, yy = y * y, zz = z * z, xy = x * y, xz = x * z, yz = y * z, wx = w * x, wy = w * y, wz = w * z;
            Matrix4x4 m;
            m.m00 = (1f - 2f * (yy + zz)) * sc; m.m01 = 2f * (xy - wz) * sc; m.m02 = 2f * (xz + wy) * sc; m.m03 = p.x;
            m.m10 = 2f * (xy + wz) * sc; m.m11 = (1f - 2f * (xx + zz)) * sc; m.m12 = 2f * (yz - wx) * sc; m.m13 = p.y;
            m.m20 = 2f * (xz - wy) * sc; m.m21 = 2f * (yz + wx) * sc; m.m22 = (1f - 2f * (xx + yy)) * sc; m.m23 = p.z;
            m.m30 = 0f; m.m31 = 0f; m.m32 = 0f; m.m33 = 1f;
            return m;
        }

        private const int MaxPieces = 24000;

        public static void Tick()
        {
            if (!Settings.ScatterEnabled.Value || (Settings.CreepEnabled != null && !Settings.CreepEnabled.Value)) { Pieces = 0; return; }
            if (!tried) Load();
            if (lod0 == null || Datum.origin == null) return;
            float now = Time.time;
            Vector3 origin = Datum.originPosition;
            if (Settings.AsyncScatter != null && Settings.AsyncScatter.Value) { TickAsync(now, origin); return; }
            if (task != null) { try { task.Wait(); } catch { } task = null; }
            if (now < nextRebuild && (origin - builtOrigin).sqrMagnitude < 1f) return;
            nextRebuild = now + 1f;
            builtOrigin = origin;
            for (int k = 0; k < Types; k++) { list0[k].Clear(); list1[k].Clear(); }

            Camera cam = FilmCam.Focus();
            Vector3 camG = cam != null ? cam.transform.position - origin : Vector3.zero;
            float range = Settings.ScatterRange.Value, near = Mathf.Min(350f, range * 0.25f);
            float range2 = range * range, near2 = near * near;
            int made = 0, built = 0;
            var gone = new List<long>();
            foreach (var key in spots.Keys) if (!Creep.Cells.ContainsKey(key)) gone.Add(key);
            foreach (long k in gone) { PuffAll(spots[k], now); spots.TryRemove(k, out _); }
            foreach (var kv in Creep.Cells)
            {
                CreepCell c = kv.Value;
                float age = now - c.Since;
                if (age < 15f || c.Strength < 0.15f)
                {
                    if (spots.TryGetValue(kv.Key, out Spot[] old)) PuffAll(old, now);
                    continue;
                }
                int cx = (int)(kv.Key >> 32), cz = (int)(uint)kv.Key;
                float dx = (cx + 0.5f) * Creep.CellSize - camG.x, dz = (cz + 0.5f) * Creep.CellSize - camG.z;
                float d2 = dx * dx + dz * dz;
                if (d2 > range2) continue;
                if (!spots.TryGetValue(kv.Key, out Spot[] s))
                {
                    if (built >= 40) continue; // spread the raycasts over frames
                    s = MakeSpots(kv.Key, cx, cz); spots[kv.Key] = s; built++;
                }
                float strength = Mathf.Clamp01((c.Strength - 0.15f) * 1.6f);
                // Past the near ring only every third piece shows, and there is a hard cap: at 80k creatures
                // the creep reached 81,000 cells and 81,400 pieces (stress80k2).
                bool farCell = d2 >= near2;
                for (int k = 0; k < s.Length; k++)
                {
                    if (!s[k].Ok || age < s[k].Appear) continue;
                    if (farCell && (k % 3) != 0) continue;
                    if (made >= MaxPieces) break;
                    int stage = StageAt(s[k], age, out float grow);
                    grow *= strength;
                    if (grow < 0.06f)
                    {
                        // Shrinking away as the creep recedes: it goes in a puff instead of fading out.
                        if (s[k].Shown > 0f) { Puff(s[k], now); s[k].Shown = 0f; }
                        continue;
                    }
                    float sc = s[k].Size * grow;
                    s[k].Shown = sc * StageSize[stage];
                    Vector3 p = s[k].G + origin;
                    Matrix4x4 m = Trs(p, s[k].Rot, sc);
                    int type = s[k].Kind * 3 + stage;
                    if (d2 < near2) list0[type].Add(m); else list1[type].Add(m);
                    made++;
                }
            }
            Pieces = made;
        }

        /// <summary>
        /// Which growth stage a spot shows at this creep age, and its scale. A sprout grows from nothing; before moving
        /// up a stage the old piece swells to 1.6x, then the bigger piece takes over at the same size and settles.
        /// </summary>
        private static int StageAt(in Spot sp, float age, out float scale)
        {
            float t = age - sp.Appear;
            int stage = 0;
            if (sp.MaxStage >= 1 && age >= sp.ToB) stage = 1;
            if (sp.MaxStage >= 2 && age >= sp.ToC) stage = 2;
            float start = stage == 0 ? sp.Appear : stage == 1 ? sp.ToB : sp.ToC;
            float since = age - start;
            if (stage == 0) scale = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / SproutSecs));
            else scale = Mathf.Lerp(1.6f / StageRatio, 1f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(since / SettleSecs)));
            float next = stage == 0 && sp.MaxStage >= 1 ? sp.ToB : stage == 1 && sp.MaxStage >= 2 ? sp.ToC : -1f;
            if (next > 0f && age > next - SwapSecs) scale *= Mathf.Lerp(1f, 1.6f, (age - (next - SwapSecs)) / SwapSecs);
            return stage;
        }

        public static void Draw()
        {
            if (lod0 == null || Pieces == 0) return;
            var rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true, worldBounds = new Bounds(Vector3.zero, Vector3.one * 100000f) };
            for (int k = 0; k < Types; k++)
            {
                DrawList(rp, lod0[k], list0[k]);
                DrawList(rp, lod1[k] ?? lod0[k], list1[k]);
            }
        }

        private static void DrawList(RenderParams rp, Mesh mesh, List<Matrix4x4> l)
        {
            if (mesh == null) return;
            for (int s = 0; s < l.Count; s += batch.Length)
                Graphics.RenderMeshInstanced(rp, mesh, 0, l, Mathf.Min(batch.Length, l.Count - s), s);
        }

        public static void Clear()
        {
            if (task != null) { try { task.Wait(); } catch { } task = null; }
            spots.Clear(); Pieces = 0; puffs.Clear(); want.Clear(); wantAt = 0;
            for (int k = 0; k < Types; k++) { list0[k]?.Clear(); list1[k]?.Clear(); }
        }

        // ---- Rebuild on a worker thread (cfg Performance/AsyncScatter) ----
        // Once a second the main thread copies the creep cells; a worker makes the instance lists from the copy and the
        // main thread swaps them in when they are done. Ground spots for new cells (physics rays) and the puffs of pieces
        // that went (particles) stay on the main thread, a few per frame.
        private static System.Threading.Tasks.Task task;
        private static long[] snapKeys = new long[4096];
        private static CreepCell[] snapCells = new CreepCell[4096];
        private static int snapCount;
        private static Vector3 taskOrigin, taskCam;
        private static float taskNow, taskRange;
        private static int taskMade;
        private static System.Exception taskError;
        private static readonly List<long> want = new List<long>(), wantNext = new List<long>(), goneNext = new List<long>();
        private static int wantAt;
        private static readonly List<Vector4> puffNext = new List<Vector4>();
        private static readonly HashSet<long> snapSet = new HashSet<long>();
        public static long RebuildBgTicks;

        private static void TickAsync(float now, Vector3 origin)
        {
            // The origin moved: slide what is on screen instead of waiting for the next rebuild.
            if (origin != builtOrigin)
            {
                Vector3 d = origin - builtOrigin;
                builtOrigin = origin;
                for (int k = 0; k < Types; k++) { Shift(list0[k], d); Shift(list1[k], d); }
            }
            if (task != null)
            {
                if (!task.IsCompleted) return;
                task = null;
                if (taskError != null) { SwarmPlugin.Log.LogWarning("Scatter rebuild: " + taskError.Message); taskError = null; }
                else ApplyRebuild(now, origin);
            }
            // One new cell a frame gets its spots (8 rays).
            if (wantAt < want.Count)
            {
                long key = want[wantAt++];
                if (!spots.ContainsKey(key) && Creep.Cells.ContainsKey(key)) spots[key] = MakeSpots(key, (int)(key >> 32), (int)(uint)key);
            }
            if (now < nextRebuild) return;
            nextRebuild = now + 1f;
            int n = Creep.Cells.Count;
            if (snapKeys.Length < n) { int cap = Mathf.NextPowerOfTwo(n + 1024); snapKeys = new long[cap]; snapCells = new CreepCell[cap]; }
            int q = 0;
            foreach (var kv in Creep.Cells) { snapKeys[q] = kv.Key; snapCells[q] = kv.Value; q++; }
            snapCount = q;
            Camera cam = FilmCam.Focus();
            taskCam = cam != null ? cam.transform.position - origin : Vector3.zero;
            taskOrigin = origin; taskNow = now; taskRange = Settings.ScatterRange.Value;
            task = System.Threading.Tasks.Task.Run(() =>
            {
                long t0 = Prof.Now;
                try { Rebuild(); } catch (System.Exception ex) { taskError = ex; }
                RebuildBgTicks += Prof.Now - t0;
            });
        }

        private static void Shift(List<Matrix4x4> l, Vector3 d)
        {
            if (l == null) return;
            for (int i = 0; i < l.Count; i++) { Matrix4x4 m = l[i]; m.m03 += d.x; m.m13 += d.y; m.m23 += d.z; l[i] = m; }
        }

        private static void Rebuild()
        {
            for (int k = 0; k < Types; k++) { next0[k].Clear(); next1[k].Clear(); }
            wantNext.Clear(); goneNext.Clear(); puffNext.Clear();
            float now = taskNow;
            Vector3 origin = taskOrigin, camG = taskCam;
            float range = taskRange, near = Mathf.Min(350f, range * 0.25f);
            float range2 = range * range, near2 = near * near;
            int made = 0;
            snapSet.Clear();
            for (int q = 0; q < snapCount; q++) snapSet.Add(snapKeys[q]);
            foreach (var kv in spots)
                if (!snapSet.Contains(kv.Key)) { PuffAllBg(kv.Value); goneNext.Add(kv.Key); }
            for (int q = 0; q < snapCount; q++)
            {
                long key = snapKeys[q];
                CreepCell c = snapCells[q];
                float age = now - c.Since;
                if (age < 15f || c.Strength < 0.15f)
                {
                    if (spots.TryGetValue(key, out Spot[] old)) PuffAllBg(old);
                    continue;
                }
                int cx = (int)(key >> 32), cz = (int)(uint)key;
                float dx = (cx + 0.5f) * Creep.CellSize - camG.x, dz = (cz + 0.5f) * Creep.CellSize - camG.z;
                float d2 = dx * dx + dz * dz;
                if (d2 > range2) continue;
                if (!spots.TryGetValue(key, out Spot[] s))
                {
                    if (wantNext.Count < 240) wantNext.Add(key);
                    continue;
                }
                float strength = Mathf.Clamp01((c.Strength - 0.15f) * 1.6f);
                bool farCell = d2 >= near2;
                for (int k = 0; k < s.Length; k++)
                {
                    if (!s[k].Ok || age < s[k].Appear) continue;
                    if (farCell && (k % 3) != 0) continue;
                    if (made >= MaxPieces) break;
                    int stage = StageAt(s[k], age, out float grow);
                    grow *= strength;
                    if (grow < 0.06f)
                    {
                        if (s[k].Shown > 0f) { puffNext.Add(new Vector4(s[k].G.x, s[k].G.y + s[k].Shown * 0.3f, s[k].G.z, s[k].Shown)); s[k].Shown = 0f; }
                        continue;
                    }
                    float sc = s[k].Size * grow;
                    s[k].Shown = sc * StageSize[stage];
                    Matrix4x4 m = Trs(s[k].G + origin, s[k].Rot, sc);
                    int type = s[k].Kind * 3 + stage;
                    if (d2 < near2) next0[type].Add(m); else next1[type].Add(m);
                    made++;
                }
            }
            taskMade = made;
        }

        private static void PuffAllBg(Spot[] s)
        {
            for (int k = 0; k < s.Length; k++)
                if (s[k].Ok && s[k].Shown > 0f) { puffNext.Add(new Vector4(s[k].G.x, s[k].G.y + s[k].Shown * 0.3f, s[k].G.z, s[k].Shown)); s[k].Shown = 0f; }
        }

        private static void ApplyRebuild(float now, Vector3 origin)
        {
            var a = list0; list0 = next0; next0 = a;
            var b = list1; list1 = next1; next1 = b;
            if (origin != taskOrigin)
            {
                Vector3 d = origin - taskOrigin;
                for (int k = 0; k < Types; k++) { Shift(list0[k], d); Shift(list1[k], d); }
            }
            builtOrigin = origin;
            Pieces = taskMade;
            foreach (long k in goneNext) spots.TryRemove(k, out _);
            for (int i = 0; i < puffNext.Count && puffs.Count < 3000; i++)
            {
                Vector4 p = puffNext[i];
                puffs.Add(new PuffAt { G = new Vector3(p.x, p.y, p.z), Size = p.w, When = now + Random.Range(0f, 1.2f) });
            }
            want.Clear(); want.AddRange(wantNext); wantAt = 0;
        }

        // ---- Coloured smoke when pieces go ----
        private static readonly float[] StageSize = { 2f, 5.5f, 13f };
        private struct PuffAt { public Vector3 G; public float Size, When; }
        private static readonly List<PuffAt> puffs = new List<PuffAt>();
        private static System.Action<Vector3, float> gorePuff;
        private static bool goreLooked;

        private static void PuffAll(Spot[] s, float now)
        {
            for (int k = 0; k < s.Length; k++) if (s[k].Ok && s[k].Shown > 0f) { Puff(s[k], now); s[k].Shown = 0f; }
        }

        private static void Puff(in Spot sp, float now)
        {
            if (puffs.Count >= 3000) return;
            // A small random wait so a whole cell does not go in one frame.
            puffs.Add(new PuffAt { G = sp.G + Vector3.up * (sp.Shown * 0.3f), Size = sp.Shown, When = now + Random.Range(0f, 1.2f) });
        }

        /// <summary>Lets queued puffs go, at most 40 a frame.</summary>
        public static void TickPuffs()
        {
            if (puffs.Count == 0) return;
            if (!goreLooked)
            {
                goreLooked = true;
                try
                {
                    foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                    {
                        System.Type t = asm.GetType("TheBloom.Gore", false);
                        var mi = t?.GetMethod("Puff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(Vector3), typeof(float) }, null);
                        if (mi != null) { gorePuff = (System.Action<Vector3, float>)System.Delegate.CreateDelegate(typeof(System.Action<Vector3, float>), mi); break; }
                    }
                }
                catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Scatter puff: TheBloom.Gore.Puff not usable: " + ex.Message); }
                SwarmPlugin.Log.LogInfo(gorePuff != null ? "Scatter puffs use TheBloom.Gore.Puff" : "Scatter puffs use the swarm's own smoke");
            }
            float now = Time.time;
            Vector3 o = Datum.originPosition;
            int done = 0;
            for (int i = puffs.Count - 1; i >= 0 && done < 40; i--)
            {
                if (puffs[i].When > now) continue;
                PuffAt p = puffs[i];
                puffs[i] = puffs[puffs.Count - 1]; puffs.RemoveAt(puffs.Count - 1);
                done++;
                try
                {
                    if (gorePuff != null) gorePuff(p.G + o, p.Size);
                    else BloomFx.Smoke(p.G + o, p.Size);
                }
                catch (System.Exception ex) { gorePuff = null; SwarmPlugin.Log.LogWarning("Scatter puff failed: " + ex.Message); }
            }
        }
    }
}
