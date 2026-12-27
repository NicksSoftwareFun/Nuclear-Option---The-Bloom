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
        private const int Types = 12;
        private static Mesh[] lod0, lod1;
        private static Material mat;
        private static bool tried;

        private struct Spot { public Vector3 G; public Quaternion Rot; public byte Type; public float Size, Appear; public bool Ok; }
        private static readonly Dictionary<long, Spot[]> spots = new Dictionary<long, Spot[]>();
        private static readonly List<Matrix4x4>[] list0 = new List<Matrix4x4>[Types], list1 = new List<Matrix4x4>[Types];
        private static readonly Matrix4x4[] batch = new Matrix4x4[1023];
        private static float nextRebuild;
        private static Vector3 builtOrigin;
        public static int Pieces;

        // Rocks first, then corals, the strangest growths only on old creep.
        private static readonly byte[] early = { 0, 1, 2, 2, 3, 10 };
        private static readonly byte[] mid = { 3, 4, 5, 6, 7, 9, 10, 0 };
        private static readonly byte[] late = { 4, 6, 8, 9, 11, 5, 8 };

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
                    }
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
                    mat.SetColor("_EmissionColor", new Color(1f, 0.69f, 0.25f) * 1.6f);
                }
                for (int k = 0; k < Types; k++) { list0[k] = new List<Matrix4x4>(); list1[k] = new List<Matrix4x4>(); }
                SwarmPlugin.Log.LogInfo("Creep scatter ready: 12 coral and rock pieces");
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
                byte[] pool = appear < 80f ? early : appear < 200f ? mid : late;
                Spot sp = new Spot { Type = pool[(int)(r4 * pool.Length) % pool.Length], Appear = appear, Size = (0.55f + 0.9f * r3) * (1f + appear / 300f) };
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
        private static bool IsGround(Collider c)
        {
            if (c == null) return false;
            if (namesLogged < 4) { namesLogged++; SwarmPlugin.Log.LogInfo($"Creep scatter ground sample: {c.GetType().Name} '{c.gameObject.name}'"); }
            if (c.GetType().Name == "TerrainCollider") return true;
            if (c.GetComponentInParent<Unit>() != null) return false;
            string n = c.gameObject.name.ToLowerInvariant();
            return n.Contains("terrain") || n.Contains("chunk");
        }

        public static void Tick()
        {
            if (!Settings.ScatterEnabled.Value || (Settings.CreepEnabled != null && !Settings.CreepEnabled.Value)) { Pieces = 0; return; }
            if (!tried) Load();
            if (lod0 == null || Datum.origin == null) return;
            float now = Time.time;
            Vector3 origin = Datum.originPosition;
            if (now < nextRebuild && (origin - builtOrigin).sqrMagnitude < 1f) return;
            nextRebuild = now + 0.5f;
            builtOrigin = origin;
            for (int k = 0; k < Types; k++) { list0[k].Clear(); list1[k].Clear(); }

            Camera cam = Camera.main;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm != null && csm.mainCamera != null) cam = csm.mainCamera;
            Vector3 camG = cam != null ? cam.transform.position - origin : Vector3.zero;
            float range = Settings.ScatterRange.Value, near = Mathf.Min(350f, range * 0.25f);
            float range2 = range * range, near2 = near * near;
            int made = 0, built = 0;
            var gone = new List<long>();
            foreach (var key in spots.Keys) if (!Creep.Cells.ContainsKey(key)) gone.Add(key);
            foreach (long k in gone) spots.Remove(k);
            foreach (var kv in Creep.Cells)
            {
                CreepCell c = kv.Value;
                float age = now - c.Since;
                if (age < 15f || c.Strength < 0.15f) continue;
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
                for (int k = 0; k < s.Length; k++)
                {
                    if (!s[k].Ok || age < s[k].Appear) continue;
                    float grow = Mathf.Clamp01((age - s[k].Appear) / 60f) * strength;
                    if (grow < 0.06f) continue;
                    float sc = s[k].Size * grow;
                    Vector3 p = s[k].G + origin;
                    Matrix4x4 m = Matrix4x4.TRS(p, s[k].Rot, new Vector3(sc, sc, sc));
                    if (d2 < near2) list0[s[k].Type].Add(m); else list1[s[k].Type].Add(m);
                    made++;
                }
            }
            Pieces = made;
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
            {
                int n = Mathf.Min(batch.Length, l.Count - s);
                l.CopyTo(s, batch, 0, n);
                Graphics.RenderMeshInstanced(rp, mesh, 0, batch, n, 0);
            }
        }

        public static void Clear() { spots.Clear(); Pieces = 0; }
    }
}
