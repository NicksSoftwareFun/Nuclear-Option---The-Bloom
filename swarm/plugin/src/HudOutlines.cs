using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using NuclearOption.UIStyleSystem;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Swarm outlines inside the cockpit HUD (Nick 12-28 17:12). Each marked pack is outlined on the ground, and
    /// each flock in the air, with the same line pieces the HUD uses for the runway outline when landing: same weight,
    /// same glow, collimated like every other HUD symbol, so they stay put with head tracking. The shapes are fitted in
    /// the world (not on screen), with few corners, follow the pack as it moves and ease into each new fit. A big pack
    /// is split into cells of about CellSize creatures that share walls. A targeted swarm turns the selected colour.
    /// </summary>
    internal static class HudOutlines
    {
        private sealed class Group
        {
            public List<int> Members;
            public bool Air;
            public Color Col;
            public bool Selected;
            public int Seen;
            public float NextFit;
            public Vector3 FitCentre;
            public readonly List<Vector3> Centres = new List<Vector3>();
            public readonly List<List<Vector3>> Target = new List<List<Vector3>>(); // per cell, closed loop, global
            public readonly List<List<Vector3>> Shown = new List<List<Vector3>>();
        }

        public const int CellSize = 300, MaxCells = 12, MaxCorners = 9;
        private const float FitEvery = 0.9f, Margin = 7f, Lift = 1.5f;
        private static readonly Dictionary<List<int>, Group> groups = new Dictionary<List<int>, Group>();
        private static readonly List<List<int>> dead = new List<List<int>>();

        // The HUD's own runway line piece, cloned as a pool of quads under the same collimated parent.
        private static MeshRenderer template;
        private static Transform parent;
        private static float thickness = 0.25f;
        private static readonly List<MeshRenderer> pool = new List<MeshRenderer>();
        private static int used;
        private static MaterialPropertyBlock mpb;
        private static readonly List<int> colorProps = new List<int>();
        private static bool hooked, loggedSetup;
        private static int drawnFrame = -1;

        public static void Mark(Unit carrier, List<int> members, bool air, Color col, bool selected)
        {
            if (members == null || members.Count == 0) return;
            if (!groups.TryGetValue(members, out Group g)) { g = new Group { Members = members, Air = air }; groups[members] = g; }
            g.Col = col; g.Selected = selected; g.Seen = Time.frameCount;
            if (!hooked) { hooked = true; RenderPipelineManager.beginCameraRendering += OnBegin; }
        }

        public static void Clear() { groups.Clear(); foreach (var r in pool) if (r != null) Object.Destroy(r.gameObject); pool.Clear(); template = null; parent = null; }

        private static bool FindTemplate()
        {
            if (template != null && parent != null) return true;
            pool.Clear();
            PhysicalAirbaseOverlay ov = Object.FindFirstObjectByType<PhysicalAirbaseOverlay>(FindObjectsInactive.Include);
            if (ov == null) return false;
            var lines = Traverse.Create(ov).Field("runwayBorderRenderers").GetValue<MeshRenderer[]>();
            if (lines == null || lines.Length == 0 || lines[0] == null) return false;
            template = lines[0];
            thickness = Traverse.Create(ov).Field("runwayLineThickness").GetValue<float>();
            if (thickness <= 0f) thickness = 0.25f;
            parent = ov.transform.parent != null ? ov.transform.parent : ov.transform;
            mpb = new MaterialPropertyBlock();
            colorProps.Clear();
            Material m = template.sharedMaterial;
            if (m != null)
                foreach (string p in new[] { "_Color", "_BaseColor", "_TintColor", "_FaceColor", "_GlowColor" })
                    if (m.HasProperty(p)) colorProps.Add(Shader.PropertyToID(p));
            if (!loggedSetup)
            {
                loggedSetup = true;
                SwarmPlugin.Log.LogInfo($"HUD outlines use the runway line piece: shader {(m != null && m.shader != null ? m.shader.name : "none")}, colour properties {colorProps.Count}, thickness {thickness}");
            }
            return true;
        }

        private static MeshRenderer Quad()
        {
            if (used < pool.Count && pool[used] != null) return pool[used++];
            GameObject go = Object.Instantiate(template.gameObject, parent);
            go.name = "BloomOutlineLine";
            foreach (Transform ch in go.transform) Object.Destroy(ch.gameObject);
            MeshRenderer r = go.GetComponent<MeshRenderer>();
            if (used < pool.Count) pool[used] = r; else pool.Add(r);
            used++;
            return r;
        }

        /// <summary>Refits shapes on their own schedule (Update, so raycasts are fine).</summary>
        public static void Tick()
        {
            if (groups.Count == 0) return;
            int frame = Time.frameCount;
            float now = Time.time;
            dead.Clear();
            foreach (var kv in groups)
            {
                Group g = kv.Value;
                if (g.Seen < frame - 3 || kv.Key.Count == 0) { dead.Add(kv.Key); continue; }
                if (now >= g.NextFit) { Fit(g); g.NextFit = now + FitEvery * Random.Range(0.85f, 1.15f); }
            }
            foreach (var k in dead) groups.Remove(k);
        }

        private static Vector3 Centre(Group g)
        {
            List<int> m = g.Members;
            int step = Mathf.Max(1, m.Count / 64);
            Vector3 s = Vector3.zero; int n = 0;
            for (int q = 0; q < m.Count; q += step) { int i = m[q]; s += g.Air ? Flocks.Pos[i] : Swarm.Pos[i]; n++; }
            return n > 0 ? s / n : Vector3.zero;
        }

        private static readonly List<Vector3> wpos = new List<Vector3>();
        private static readonly List<int> cellOf = new List<int>();
        private static readonly List<Vector2> pts = new List<Vector2>();
        private static readonly List<Vector2> hull = new List<Vector2>();
        private static readonly List<List<Vector2>> cellPolys = new List<List<Vector2>>();
        private static readonly List<Vector2> cellMid = new List<Vector2>();

        private static void Fit(Group g)
        {
            List<int> m = g.Members;
            int k = Mathf.Clamp(Mathf.RoundToInt(m.Count / (float)CellSize), 1, MaxCells);
            int step = Mathf.Max(1, m.Count / Mathf.Max(1, 60 * k));
            wpos.Clear();
            float ySum = 0f;
            for (int q = 0; q < m.Count; q += step)
            {
                int i = m[q];
                Vector3 w = g.Air ? Flocks.Pos[i] : Swarm.Pos[i];
                wpos.Add(w); ySum += w.y;
            }
            int n = wpos.Count;
            if (n < 3) return;
            float yMean = ySum / n;
            k = Mathf.Min(k, Mathf.Max(1, n / 10));
            if (g.Centres.Count != k)
            {
                g.Centres.Clear();
                Vector3 mn = wpos[0], mx = wpos[0];
                foreach (Vector3 w in wpos) { mn = Vector3.Min(mn, w); mx = Vector3.Max(mx, w); }
                bool alongX = mx.x - mn.x >= mx.z - mn.z;
                var sorted = new List<Vector3>(wpos);
                sorted.Sort((a, b) => alongX ? a.x.CompareTo(b.x) : a.z.CompareTo(b.z));
                for (int c = 0; c < k; c++)
                {
                    int lo = c * n / k, hi = Mathf.Max(lo + 1, (c + 1) * n / k);
                    Vector3 s = Vector3.zero;
                    for (int q = lo; q < hi; q++) s += sorted[q];
                    g.Centres.Add(s / (hi - lo));
                }
            }
            cellOf.Clear(); for (int q = 0; q < n; q++) cellOf.Add(0);
            for (int it = 0; it < (k > 1 ? 4 : 1); it++)
            {
                for (int q = 0; q < n; q++)
                {
                    int best = 0; float bd = float.MaxValue;
                    for (int c = 0; c < k; c++)
                    {
                        float dx = wpos[q].x - g.Centres[c].x, dz = wpos[q].z - g.Centres[c].z;
                        float d = dx * dx + dz * dz;
                        if (d < bd) { bd = d; best = c; }
                    }
                    cellOf[q] = best;
                }
                if (k == 1) break;
                for (int c = 0; c < k; c++)
                {
                    Vector3 s = Vector3.zero; int cnt = 0;
                    for (int q = 0; q < n; q++) if (cellOf[q] == c) { s += wpos[q]; cnt++; }
                    if (cnt > 0) g.Centres[c] = s / cnt;
                }
            }
            // Hull per cell on the ground plane, grown a little so it encloses the bodies, then few corners.
            while (cellPolys.Count < k) cellPolys.Add(new List<Vector2>());
            cellMid.Clear();
            for (int c = 0; c < k; c++)
            {
                pts.Clear();
                for (int q = 0; q < n; q++) if (cellOf[q] == c) pts.Add(new Vector2(wpos[q].x, wpos[q].z));
                List<Vector2> poly = cellPolys[c];
                poly.Clear();
                cellMid.Add(new Vector2(g.Centres[c].x, g.Centres[c].z));
                if (pts.Count < 3) continue;
                Hull(pts, hull);
                Grow(hull, Margin);
                Simplify(hull, MaxCorners);
                poly.AddRange(hull);
            }
            // Neighbouring cells meet on the line halfway between their centres: shared walls.
            for (int a = 0; a < k; a++)
                for (int b = a + 1; b < k; b++)
                {
                    Vector2 nrm = cellMid[b] - cellMid[a];
                    if (nrm.sqrMagnitude < 1f || cellPolys[a].Count < 3 || cellPolys[b].Count < 3) continue;
                    Vector2 mid = (cellMid[a] + cellMid[b]) * 0.5f;
                    Clip(cellPolys[a], mid, nrm);
                    Clip(cellPolys[b], mid, -nrm);
                }
            // Drape each edge on the ground (flocks stay level at their height).
            while (g.Target.Count < k) g.Target.Add(new List<Vector3>());
            while (g.Target.Count > k) g.Target.RemoveAt(g.Target.Count - 1);
            Vector3 origin = Datum.originPosition;
            for (int c = 0; c < k; c++)
            {
                List<Vector3> loop = g.Target[c];
                loop.Clear();
                List<Vector2> poly = cellPolys[c];
                int pc = poly.Count;
                if (pc < 3) continue;
                for (int e = 0; e < pc; e++)
                {
                    Vector2 a = poly[e], b = poly[(e + 1) % pc];
                    int pieces = g.Air ? 1 : Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(a, b) / 40f), 1, 6);
                    for (int s = 0; s < pieces; s++)
                    {
                        Vector2 p = Vector2.Lerp(a, b, s / (float)pieces);
                        float y = yMean;
                        if (!g.Air && Physics.Raycast(new Vector3(p.x + origin.x, yMean + 400f + origin.y, p.y + origin.z), Vector3.down, out RaycastHit h, 1200f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore))
                            y = h.point.y - origin.y;
                        loop.Add(new Vector3(p.x, y + Lift, p.y));
                    }
                }
            }
            g.FitCentre = Centre(g);
            // Shown shapes ease into the new fit when the corner count matches, otherwise take it at once.
            while (g.Shown.Count < k) g.Shown.Add(new List<Vector3>());
            while (g.Shown.Count > k) g.Shown.RemoveAt(g.Shown.Count - 1);
            for (int c = 0; c < k; c++)
                if (g.Shown[c].Count != g.Target[c].Count) { g.Shown[c].Clear(); g.Shown[c].AddRange(g.Target[c]); }
        }

        private static void OnBegin(ScriptableRenderContext ctx, Camera cam)
        {
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm == null || cam != csm.mainCamera) return;
            int frame = Time.frameCount;
            if (frame == drawnFrame) return;
            drawnFrame = frame;
            try { Draw(cam); }
            catch (System.Exception ex) { if (errors++ < 3) SwarmPlugin.Log.LogWarning("HUD outlines: " + ex.Message); }
        }
        private static int errors;

        private static void Draw(Camera cam)
        {
            used = 0;
            bool on = groups.Count > 0 && (Settings.SwarmOutlines == null || Settings.SwarmOutlines.Value)
                      && (SceneSingleton<HUDModeManager>.i == null || SceneSingleton<HUDModeManager>.i.IsPhysical3D)
                      && FindTemplate();
            if (on)
            {
                PhysicalHUDRoot root = SceneSingleton<PhysicalHUDRoot>.i;
                float collim = root != null ? root.CollimationDistance : 100f;
                Vector3 origin = Datum.originPosition;
                float dt = Time.deltaTime;
                int frame = Time.frameCount;
                Color sel = Color.green;
                var theme = ThemeManager.Active != null ? ThemeManager.Active.ColorTheme : null;
                if (theme != null) sel = theme.HudUnitSelected.linear;
                foreach (Group g in groups.Values)
                {
                    if (g.Seen < frame - 3) continue;
                    Vector3 drift = Centre(g) - g.FitCentre;
                    if (!g.Air) drift.y = 0f;
                    Color col = g.Selected ? sel : g.Col;
                    for (int c = 0; c < g.Shown.Count && c < g.Target.Count; c++)
                    {
                        List<Vector3> shown = g.Shown[c], target = g.Target[c];
                        int pc = shown.Count;
                        if (pc < 3) continue;
                        float ease = Mathf.Clamp01(dt * 4f);
                        for (int v = 0; v < pc; v++) shown[v] = Vector3.Lerp(shown[v], target[v], ease);
                        Vector3 prev = Vector3.zero; bool prevIn = false;
                        for (int v = 0; v <= pc; v++)
                        {
                            Vector3 w = shown[v % pc] + drift + origin;
                            Vector3 l = cam.WorldToCollimatedLocal(parent, w, out bool inFront, collim);
                            if (v > 0 && inFront && prevIn) Line(prev, l, col);
                            prev = l; prevIn = inFront;
                        }
                    }
                }
            }
            for (int i = used; i < pool.Count; i++) if (pool[i] != null && pool[i].enabled) pool[i].enabled = false;
        }

        private static void Line(Vector3 a, Vector3 b, Color col)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 0.02f) return;
            MeshRenderer r = Quad();
            r.enabled = true;
            Transform t = r.transform;
            t.localPosition = (a + b) * 0.5f;
            t.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            // A touch longer than the gap so corners close.
            t.localScale = new Vector3(len + thickness * 0.5f, thickness, 1f);
            if (colorProps.Count > 0)
            {
                r.GetPropertyBlock(mpb);
                foreach (int p in colorProps) mpb.SetColor(p, col);
                r.SetPropertyBlock(mpb);
            }
        }

        // ---- ground-plane geometry ----

        private static void Hull(List<Vector2> p, List<Vector2> h)
        {
            h.Clear();
            p.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            for (int pass = 0; pass < 2; pass++)
            {
                int start = h.Count;
                for (int k = 0; k < p.Count; k++)
                {
                    Vector2 q = pass == 0 ? p[k] : p[p.Count - 1 - k];
                    while (h.Count >= start + 2 && Cross(h[h.Count - 2], h[h.Count - 1], q) <= 0f) h.RemoveAt(h.Count - 1);
                    h.Add(q);
                }
                h.RemoveAt(h.Count - 1);
            }
        }

        private static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

        /// <summary>Moves each corner out along its bisector.</summary>
        private static void Grow(List<Vector2> h, float d)
        {
            int n = h.Count;
            if (n < 3) return;
            Vector2 c = Vector2.zero; foreach (Vector2 p in h) c += p; c /= n;
            for (int i = 0; i < n; i++) { Vector2 o = h[i] - c; h[i] += (o.sqrMagnitude > 0.01f ? o.normalized : Vector2.up) * d; }
        }

        /// <summary>Drops the corners that add the least area until at most max remain (a convex shape stays convex).</summary>
        private static void Simplify(List<Vector2> h, int max)
        {
            while (h.Count > max)
            {
                int n = h.Count, worst = 0; float least = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    float area = Mathf.Abs(Cross(h[(i + n - 1) % n], h[i], h[(i + 1) % n]));
                    if (area < least) { least = area; worst = i; }
                }
                h.RemoveAt(worst);
            }
        }

        private static readonly List<Vector2> clipTmp = new List<Vector2>();

        private static void Clip(List<Vector2> poly, Vector2 mid, Vector2 nrm)
        {
            clipTmp.Clear();
            int n = poly.Count;
            for (int k = 0; k < n; k++)
            {
                Vector2 a = poly[k], b = poly[(k + 1) % n];
                float da = Vector2.Dot(a - mid, nrm), db = Vector2.Dot(b - mid, nrm);
                if (da <= 0f) clipTmp.Add(a);
                if ((da <= 0f) != (db <= 0f)) clipTmp.Add(a + (b - a) * (da / (da - db)));
            }
            poly.Clear(); poly.AddRange(clipTmp);
        }
    }
}
