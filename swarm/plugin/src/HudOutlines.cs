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
            public float AirW, AirH; // eased half sizes of a flock's upright frame
        }

        public const int CellSize = 2000, MaxCells = 6, MaxCorners = 6;
        private const float FitEvery = 0.9f, Margin = 10f, Lift = 1.5f;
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

        public static void Clear() { colourMats.Clear(); poolCol.Clear(); groups.Clear(); foreach (var r in pool) if (r != null) Object.Destroy(r.gameObject); pool.Clear(); template = null; parent = null; }

        private static bool FindTemplate()
        {
            if (template != null && parent != null) return true;
            pool.Clear(); poolCol.Clear();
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

        private static readonly Dictionary<Color, Material> colourMats = new Dictionary<Color, Material>();
        private static Material MatFor(Color col)
        {
            if (colourMats.TryGetValue(col, out Material m) && m != null) return m;
            m = new Material(template.sharedMaterial) { name = "BloomOutline " + col };
            foreach (int p in colorProps) m.SetColor(p, col);
            if (colourMats.Count > 16) colourMats.Clear();
            colourMats[col] = m;
            return m;
        }

        private static float nextDiag;
        private static void Diag(Color hostile, Color sel, bool merging)
        {
            if (Time.time < nextDiag) return;
            nextDiag = Time.time + 30f;
            int n = 0, s = 0;
            foreach (Group g in groups.Values) if (g.Seen >= Time.frameCount - 3) { n++; if (g.Selected) s++; }
            string piece = "none";
            if (pool.Count > 0 && pool[0] != null && colorProps.Count > 0)
            {
                pool[0].GetPropertyBlock(mpb);
                piece = $"block {mpb.GetColor(colorProps[0])}, material {(pool[0].sharedMaterial != null ? pool[0].sharedMaterial.GetColor(colorProps[0]).ToString() : "none")}";
            }
            SwarmPlugin.Log.LogInfo($"HUD outlines: {n} groups, {s} selected, joined {merging}, enemy colour {hostile}, selected colour {sel}, first piece {piece}, pieces {used}");
        }

        private static MeshRenderer Quad()
        {
            if (used < pool.Count && pool[used] != null) return pool[used++];
            GameObject go = Object.Instantiate(template.gameObject, parent);
            go.name = "BloomOutlineLine";
            foreach (Transform ch in go.transform) Object.Destroy(ch.gameObject);
            MeshRenderer r = go.GetComponent<MeshRenderer>();
            if (used < pool.Count) pool[used] = r; else pool.Add(r);
            if (used < poolCol.Count) poolCol[used] = new Color(-1f, -1f, -1f, -1f); // a new piece has no colour yet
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
            if (now >= nextMerge) { nextMerge = now + MergeEvery; BuildMerged(); }
        }

        // ---- one outer perimeter for all unselected packs (Nick 12-29 03:04) ----
        // When many packs show, only the outermost edge of their combined area is drawn, as one clean shape per
        // separate mass. The selected pack draws its own full shape. Built a few times a second from the shown
        // (eased) cell outlines: they are rasterised on a grid, holes filled, and the outer boundary traced and
        // simplified to straight edges.
        private const float MergeEvery = 0.3f;
        private static float nextMerge;
        private static readonly List<List<Vector3>> merged = new List<List<Vector3>>();
        private static Color mergedCol = Color.red;
        private static bool mergedOn;
        private sealed class Src { public List<Vector2> Poly = new List<Vector2>(); public Vector2 Min, Max, Mid; public float Y; public int Cluster; }
        private static readonly List<Src> srcs = new List<Src>();
        private static readonly List<Src> srcPool = new List<Src>();

        private static bool MergeWanted()
        {
            if (Settings.SwarmOutlineMerge != null && !Settings.SwarmOutlineMerge.Value) return false;
            int n = 0;
            foreach (Group g in groups.Values) if (!g.Air && !g.Selected && g.Seen >= Time.frameCount - 3) n++;
            return n >= 2;
        }

        private static void BuildMerged()
        {
            foreach (var l in merged) l.Clear();
            int used = 0;
            mergedOn = MergeWanted();
            if (!mergedOn) { merged.Clear(); return; }
            srcs.Clear();
            int pi = 0;
            int frame = Time.frameCount;
            foreach (Group g in groups.Values)
            {
                if (g.Air || g.Selected || g.Seen < frame - 3) continue;
                mergedCol = g.Col;
                Vector3 drift = Centre(g) - g.FitCentre;
                for (int c = 0; c < g.Shown.Count; c++)
                {
                    List<Vector3> sh = g.Shown[c];
                    if (sh.Count < 3) continue;
                    if (pi >= srcPool.Count) srcPool.Add(new Src());
                    Src s = srcPool[pi++];
                    s.Poly.Clear();
                    float y = 0f;
                    foreach (Vector3 v in sh) { s.Poly.Add(new Vector2(v.x + drift.x, v.z + drift.z)); y += v.y; }
                    s.Y = y / sh.Count;
                    s.Min = s.Poly[0]; s.Max = s.Poly[0];
                    Vector2 mid = Vector2.zero;
                    foreach (Vector2 v in s.Poly) { s.Min = Vector2.Min(s.Min, v); s.Max = Vector2.Max(s.Max, v); mid += v; }
                    s.Mid = mid / s.Poly.Count;
                    s.Cluster = srcs.Count;
                    srcs.Add(s);
                }
            }
            // Group outlines whose boxes touch (with a small gap allowed) into clusters.
            const float Gap = 40f;
            int n = srcs.Count;
            for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n; b++)
                {
                    Src A = srcs[a], B = srcs[b];
                    if (A.Max.x + Gap < B.Min.x || B.Max.x + Gap < A.Min.x || A.Max.y + Gap < B.Min.y || B.Max.y + Gap < A.Min.y) continue;
                    int ra = Root(a), rb = Root(b);
                    if (ra != rb) srcs[rb].Cluster = ra;
                }
            for (int a = 0; a < n; a++) srcs[a].Cluster = Root(a);
            for (int root = 0; root < n; root++)
            {
                if (srcs[root].Cluster != root) continue;
                Vector2 mn = new Vector2(float.MaxValue, float.MaxValue), mx = new Vector2(float.MinValue, float.MinValue);
                float ySum = 0f; int yc = 0;
                for (int a = 0; a < n; a++) if (srcs[a].Cluster == root) { mn = Vector2.Min(mn, srcs[a].Min); mx = Vector2.Max(mx, srcs[a].Max); ySum += srcs[a].Y; yc++; }
                TraceCluster(root, mn, mx, ySum / yc, ref used);
            }
            while (merged.Count > used) merged.RemoveAt(merged.Count - 1);
        }

        private static int Root(int a) { while (srcs[a].Cluster != a) a = srcs[a].Cluster; return a; }

        private const int GridMax = 96;
        private static readonly bool[] occ = new bool[(GridMax + 4) * (GridMax + 4)];
        private static readonly int[] label = new int[(GridMax + 4) * (GridMax + 4)];
        private static readonly Stack<int> flood = new Stack<int>();
        private static readonly List<Vector2> trace = new List<Vector2>();
        private static readonly List<Vector2> simp = new List<Vector2>();

        private static void TraceCluster(int root, Vector2 mn, Vector2 mx, float y, ref int used)
        {
            float size = Mathf.Max(mx.x - mn.x, mx.y - mn.y);
            float cell = Mathf.Max(12f, size / GridMax);
            int w = Mathf.Min(GridMax, Mathf.CeilToInt((mx.x - mn.x) / cell)) + 3, h = Mathf.Min(GridMax, Mathf.CeilToInt((mx.y - mn.y) / cell)) + 3;
            Vector2 o = mn - new Vector2(cell, cell) * 1.5f;
            // Fill: a grid point is inside when it lies in any outline of the cluster.
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    Vector2 p = o + new Vector2((x + 0.5f) * cell, (z + 0.5f) * cell);
                    bool inside = false;
                    for (int a = 0; a < srcs.Count && !inside; a++)
                    {
                        Src s = srcs[a];
                        if (s.Cluster != root || p.x < s.Min.x || p.x > s.Max.x || p.y < s.Min.y || p.y > s.Max.y) continue;
                        inside = InPoly(s.Poly, p);
                    }
                    occ[z * w + x] = inside;
                }
            // Holes are filled: everything not reachable from the border counts as inside.
            for (int i = 0; i < w * h; i++) label[i] = 0;
            flood.Clear();
            for (int x = 0; x < w; x++) { flood.Push(x); flood.Push((h - 1) * w + x); }
            for (int z = 0; z < h; z++) { flood.Push(z * w); flood.Push(z * w + w - 1); }
            while (flood.Count > 0)
            {
                int i = flood.Pop();
                if (label[i] != 0 || occ[i]) continue;
                label[i] = -1;
                int x = i % w, z = i / w;
                if (x > 0) flood.Push(i - 1); if (x < w - 1) flood.Push(i + 1);
                if (z > 0) flood.Push(i - w); if (z < h - 1) flood.Push(i + w);
            }
            for (int i = 0; i < w * h; i++) occ[i] = label[i] != -1;
            // Each separate mass (4-connected) gets its own outline.
            for (int i = 0; i < w * h; i++) label[i] = 0;
            int comp = 0;
            for (int start = 0; start < w * h; start++)
            {
                if (!occ[start] || label[start] != 0) continue;
                comp++;
                flood.Push(start);
                int cnt = 0;
                while (flood.Count > 0)
                {
                    int i = flood.Pop();
                    if (!occ[i] || label[i] != 0) continue;
                    label[i] = comp; cnt++;
                    int x = i % w, z = i / w;
                    if (x > 0) flood.Push(i - 1); if (x < w - 1) flood.Push(i + 1);
                    if (z > 0) flood.Push(i - w); if (z < h - 1) flood.Push(i + w);
                }
                if (cnt < 2) continue;
                TraceComponent(comp, w, h, start);
                if (trace.Count < 3) continue;
                Douglas(trace, 1.5f, simp); // within one and a half grid cells of the traced edge
                if (simp.Count < 3) continue;
                while (merged.Count <= used) merged.Add(new List<Vector3>());
                List<Vector3> loop = merged[used++];
                loop.Clear();
                // Each corner takes the height of the pack cells around it, and long edges are cut into pieces that
                // do the same, so the outline follows a slope instead of running under the hill or floating off it.
                float piece = Mathf.Max(60f, cell * 3f);
                for (int v = 0; v < simp.Count; v++)
                {
                    Vector2 a = o + simp[v] * cell, b = o + simp[(v + 1) % simp.Count] * cell;
                    int cuts = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(a, b) / piece), 1, 40);
                    for (int c = 0; c < cuts; c++)
                    {
                        Vector2 p = Vector2.Lerp(a, b, c / (float)cuts);
                        loop.Add(new Vector3(p.x, GroundAt(p, HeightAt(root, p, y)), p.y));
                    }
                }
            }
        }

        /// <summary>Ground (or sea) height under a point plus the outline lift; the pack-cell height where nothing is hit.</summary>
        private static float GroundAt(Vector2 p, float packY)
        {
            Vector3 o = Datum.originPosition;
            float top = packY + o.y + 400f;
            if (Physics.Raycast(new Vector3(p.x + o.x, top, p.y + o.z), Vector3.down, out RaycastHit h, 1200f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore))
                return Mathf.Max(h.point.y - o.y, 0f) + Lift;
            return Mathf.Max(packY, Lift);
        }

        /// <summary>Height of the pack cells near a point (inverse square distance to their centres).</summary>
        private static float HeightAt(int root, Vector2 p, float fallback)
        {
            float ws = 0f, ys = 0f;
            for (int a = 0; a < srcs.Count; a++)
            {
                Src s = srcs[a];
                if (s.Cluster != root) continue;
                float d2 = (s.Mid - p).sqrMagnitude + 100f;
                float w = 1f / (d2 * d2); // sharp falloff: the nearest cells decide
                ws += w; ys += w * s.Y;
            }
            return ws > 0f ? ys / ws : fallback;
        }

        private static bool Occ(int comp, int w, int h, int x, int z) => x >= 0 && z >= 0 && x < w && z < h && label[z * w + x] == comp;

        /// <summary>
        /// Walks the outer edge of one mass along grid cell sides, inside on the left, starting at the bottom side of
        /// its first cell (the lowest row's first cell always has open ground below it). Corners in grid units.
        /// </summary>
        private static void TraceComponent(int comp, int w, int h, int start)
        {
            trace.Clear();
            int sx = start % w, sz = start / w;
            // Directions: 0 +x, 1 +z, 2 -x, 3 -z. Position is a grid corner.
            int x = sx, z = sz, dir = 0;
            int limit = 4 * w * h + 8;
            do
            {
                trace.Add(new Vector2(x, z));
                // Move one side along dir, then pick the next direction: prefer turning left, then straight, then right.
                switch (dir) { case 0: x++; break; case 1: z++; break; case 2: x--; break; default: z--; break; }
                for (int turn = 1; turn >= -2; turn--)
                {
                    int nd = (dir + turn + 4) & 3;
                    if (EdgeOk(comp, w, h, x, z, nd)) { dir = nd; break; }
                }
            } while ((x != sx || z != sz || dir != 0) && --limit > 0);
            // Drop corners on straight runs.
            for (int i = trace.Count - 1; i >= 0 && trace.Count > 3; i--)
            {
                Vector2 a = trace[(i + trace.Count - 1) % trace.Count], b = trace[i], c = trace[(i + 1) % trace.Count];
                if (Mathf.Abs(Cross(a, b, c)) < 0.01f) trace.RemoveAt(i);
            }
        }

        /// <summary>The side leaving corner (x, z) in direction d has the mass on its left and open ground on its right.</summary>
        private static bool EdgeOk(int comp, int w, int h, int x, int z, int d)
        {
            switch (d)
            {
                case 0: return Occ(comp, w, h, x, z) && !Occ(comp, w, h, x, z - 1);
                case 1: return Occ(comp, w, h, x - 1, z) && !Occ(comp, w, h, x, z);
                case 2: return Occ(comp, w, h, x - 1, z - 1) && !Occ(comp, w, h, x - 1, z);
                default: return Occ(comp, w, h, x, z - 1) && !Occ(comp, w, h, x - 1, z - 1);
            }
        }

        private static bool InPoly(List<Vector2> poly, Vector2 p)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                Vector2 a = poly[i], b = poly[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) c = !c;
            }
            return c;
        }

        private static readonly bool[] keep = new bool[4 * (GridMax + 4) * (GridMax + 4)];

        /// <summary>Douglas-Peucker on a closed loop: few straight edges, staying within tol of the traced edge.</summary>
        private static void Douglas(List<Vector2> loop, float tol, List<Vector2> outp)
        {
            outp.Clear();
            int n = loop.Count;
            if (n < 4) { outp.AddRange(loop); return; }
            int far = 0; float fd = -1f;
            for (int i = 1; i < n; i++) { float d = (loop[i] - loop[0]).sqrMagnitude; if (d > fd) { fd = d; far = i; } }
            for (int i = 0; i < n; i++) keep[i] = false;
            keep[0] = keep[far] = true;
            DpSpan(loop, 0, far, tol);
            DpSpan(loop, far, n, tol);
            for (int i = 0; i < n; i++) if (keep[i]) outp.Add(loop[i]);
        }

        private static void DpSpan(List<Vector2> loop, int a, int b, float tol)
        {
            int n = loop.Count;
            if (b - a < 2) return;
            Vector2 p0 = loop[a % n], p1 = loop[b % n];
            Vector2 d = p1 - p0; float len = d.magnitude;
            int best = -1; float bd = tol;
            for (int i = a + 1; i < b; i++)
            {
                Vector2 q = loop[i % n] - p0;
                float dist = len > 1e-4f ? Mathf.Abs(q.x * d.y - q.y * d.x) / len : q.magnitude;
                if (dist > bd) { bd = dist; best = i; }
            }
            if (best < 0) return;
            keep[best % n] = true;
            DpSpan(loop, a, best, tol);
            DpSpan(loop, best, b, tol);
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
            // One flat outline per cell at the pack's mean height: straight edges, no draping over bridges or hills.
            while (g.Target.Count < k) g.Target.Add(new List<Vector3>());
            while (g.Target.Count > k) g.Target.RemoveAt(g.Target.Count - 1);
            for (int c = 0; c < k; c++)
            {
                List<Vector3> loop = g.Target[c];
                loop.Clear();
                foreach (Vector2 p in cellPolys[c]) loop.Add(new Vector3(p.x, yMean + Lift, p.y));
            }
            g.FitCentre = Centre(g);
            // Shown shapes ease into the new fit when the corner count matches. The new corners are first turned to
            // line up with the shown ones, so easing never swaps corners and twists the shape over itself.
            while (g.Shown.Count < k) g.Shown.Add(new List<Vector3>());
            while (g.Shown.Count > k) g.Shown.RemoveAt(g.Shown.Count - 1);
            for (int c = 0; c < k; c++)
            {
                List<Vector3> sh = g.Shown[c], tg = g.Target[c];
                if (sh.Count != tg.Count || tg.Count < 3) { sh.Clear(); sh.AddRange(tg); continue; }
                Align(sh, tg);
            }
        }

        private static readonly List<Vector3> alignTmp = new List<Vector3>();

        private static void Align(List<Vector3> shown, List<Vector3> target)
        {
            int n = target.Count, best = 0; float bd = float.MaxValue;
            for (int r = 0; r < n; r++)
            {
                float d = 0f;
                for (int v = 0; v < n; v++) d += (shown[v] - target[(v + r) % n]).sqrMagnitude;
                if (d < bd) { bd = d; best = r; }
            }
            if (best == 0) return;
            alignTmp.Clear();
            for (int v = 0; v < n; v++) alignTmp.Add(target[(v + best) % n]);
            target.Clear(); target.AddRange(alignTmp);
        }

        private static void OnBegin(ScriptableRenderContext ctx, Camera cam)
        {
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm == null || cam != csm.mainCamera) return;
            int frame = Time.frameCount;
            if (frame == drawnFrame) return;
            drawnFrame = frame;
            long t0 = Prof.Now;
            try { Draw(cam); }
            catch (System.Exception ex) { if (errors++ < 3) SwarmPlugin.Log.LogWarning("HUD outlines: " + ex.Message); }
            DrawTicks += Prof.Now - t0; LinesDrawn += used;
        }
        /// <summary>For the PROFILE line: time spent placing outline pieces and how many were placed.</summary>
        public static long DrawTicks, LinesDrawn;
        private static readonly List<Color> poolCol = new List<Color>();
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
                bool merging = mergedOn && merged.Count > 0;
                // The joined perimeter always draws in the HUD's enemy colour. Taking the colour of the last pack fed in
                // could pick up a green marker colour (Nick 12-29 23:36: whole outline green with nothing targeted).
                Color hostile = theme != null ? theme.HudUnitHostile.linear : new Color(1f, 0.25f, 0.2f);
                Diag(hostile, sel, merging);
                if (merging)
                    foreach (List<Vector3> loop in merged)
                    {
                        int pc = loop.Count;
                        Vector3 prev = Vector3.zero; bool prevIn = false;
                        for (int v = 0; v <= pc; v++)
                        {
                            Vector3 l = cam.WorldToCollimatedLocal(parent, loop[v % pc] + origin, out bool inFront, collim);
                            if (v > 0 && inFront && prevIn) Line(prev, l, hostile);
                            prev = l; prevIn = inFront;
                        }
                    }
                foreach (Group g in groups.Values)
                {
                    if (g.Seen < frame - 3) continue;
                    if (g.Air) { DrawAir(g, cam, g.Selected ? sel : hostile, origin, collim, dt); continue; }
                    if (merging && !g.Selected)
                    {
                        // Still ease the shapes so they are current when this pack is selected.
                        float e = Mathf.Clamp01(dt * 4f);
                        for (int c = 0; c < g.Shown.Count && c < g.Target.Count; c++)
                            if (g.Shown[c].Count == g.Target[c].Count) for (int v = 0; v < g.Shown[c].Count; v++) g.Shown[c][v] = Vector3.Lerp(g.Shown[c][v], g.Target[c][v], e);
                        continue;
                    }
                    Vector3 drift = Centre(g) - g.FitCentre;
                    if (!g.Air) drift.y = 0f;
                    // Every pack and flock that is not targeted draws in the enemy colour. The marker colour fed in is the
                    // neutral one for a carrier the game does not count as an enemy, and that is green (Nick 12-30 00:51).
                    Color col = g.Selected ? sel : hostile;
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

        /// <summary>
        /// A flock is boxed by an upright rectangle that turns to face the viewer, drawn in dashes
        /// (Nick 12-28 22:35: flat outlines on flocks read as smears; flocks get dashed, vertical frames).
        /// </summary>
        private static void DrawAir(Group g, Camera cam, Color col, Vector3 origin, float collim, float dt)
        {
            List<int> m = g.Members;
            if (m.Count == 0) return;
            Vector3 c = Centre(g);
            Vector3 view = c + origin - cam.transform.position; view.y = 0f;
            if (view.sqrMagnitude < 1f) return;
            Vector3 right = new Vector3(view.z, 0f, -view.x).normalized;
            int step = Mathf.Max(1, m.Count / 64);
            float w = 0f, top = 0f, bottom = 0f;
            for (int q = 0; q < m.Count; q += step)
            {
                if (Flocks.Diving[m[q]]) continue; // Skates diving on a target leave the frame, or it grew to fill the view
                Vector3 d = Flocks.Pos[m[q]] - c;
                w = Mathf.Max(w, Mathf.Abs(Vector3.Dot(d, right)));
                top = Mathf.Max(top, d.y); bottom = Mathf.Min(bottom, d.y);
            }
            float h = Mathf.Max(top, -bottom);
            w += Margin; h += Margin;
            float ease = g.AirW <= 0f ? 1f : Mathf.Clamp01(dt * 3f);
            g.AirW = Mathf.Lerp(g.AirW, w, ease); g.AirH = Mathf.Lerp(g.AirH, h, ease);
            Vector3 ctr = c + origin, up = Vector3.up * g.AirH, side = right * g.AirW;
            Vector3 a = ctr - side - up, b = ctr + side - up, cc = ctr + side + up, d4 = ctr - side + up;
            Dashed(a, b, cam, col, collim); Dashed(b, cc, cam, col, collim); Dashed(cc, d4, cam, col, collim); Dashed(d4, a, cam, col, collim);
        }

        private static void Dashed(Vector3 a, Vector3 b, Camera cam, Color col, float collim)
        {
            // Dashes are cut in HUD space at a fixed length, so they read as dashes at any range. The plain line
            // piece is lengthened by its width to close corners, which filled the gaps of world-space dashes.
            Vector3 l0 = cam.WorldToCollimatedLocal(parent, a, out bool in0, collim);
            Vector3 l1 = cam.WorldToCollimatedLocal(parent, b, out bool in1, collim);
            if (!in0 || !in1) return;
            float w = LineWidth();
            float dash = w * 3f, gap = w * 2.5f;
            Vector3 d = l1 - l0;
            float len = d.magnitude;
            if (len < 0.02f) return;
            Vector3 u = d / len;
            for (float t = 0f; t < len; t += dash + gap)
                Line(l0 + u * t, l0 + u * Mathf.Min(len, t + dash), col, false);
        }

        private static float LineWidth() => thickness * (Settings.SwarmOutlineWidth != null ? Mathf.Max(0.2f, Settings.SwarmOutlineWidth.Value) : 3f);

        private static void Line(Vector3 a, Vector3 b, Color col, bool closeCorners = true)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 0.02f) return;
            MeshRenderer r = Quad();
            int slot = used - 1;
            if (!r.enabled) r.enabled = true;
            Transform t = r.transform;
            t.SetLocalPositionAndRotation((a + b) * 0.5f, Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg));
            // A touch longer than the gap so corners close.
            float w = LineWidth();
            t.localScale = new Vector3(closeCorners ? len + w : len, w, 1f);
            // The colour is written only when this piece last showed another one.
            while (poolCol.Count <= slot) poolCol.Add(new Color(-1f, -1f, -1f, -1f));
            if (colorProps.Count > 0)
            {
                // The game writes its own HUD green into the property block of these pieces between our draws (the status line
                // showed block green, material red, Nick 12-30 01:13), so the colour is written every time, just before drawing.
                if (poolCol[slot] != col) { poolCol[slot] = col; r.sharedMaterial = MatFor(col); }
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

        /// <summary>
        /// Cuts a convex outline down to at most max corners while still enclosing it: the shortest-cost edge is removed
        /// by extending its two neighbouring edges until they meet. Gives a plain, angular shape.
        /// </summary>
        private static void Simplify(List<Vector2> h, int max)
        {
            while (h.Count > max)
            {
                int n = h.Count, pick = -1; float least = float.MaxValue; Vector2 bestX = Vector2.zero;
                for (int i = 0; i < n; i++)
                {
                    Vector2 a0 = h[(i + n - 1) % n], a1 = h[i], b0 = h[(i + 1) % n], b1 = h[(i + 2) % n];
                    if (!Meet(a0, a1, b1, b0, out Vector2 x)) continue;
                    float added = Mathf.Abs(Cross(a1, x, b0)) * 0.5f;
                    if (added < least) { least = added; pick = i; bestX = x; }
                }
                if (pick < 0)
                {
                    // No edge can be folded outward (nearly a triangle): drop the corner adding least area.
                    int worst = 0; float small = float.MaxValue;
                    for (int i = 0; i < n; i++)
                    {
                        float area = Mathf.Abs(Cross(h[(i + n - 1) % n], h[i], h[(i + 1) % n]));
                        if (area < small) { small = area; worst = i; }
                    }
                    h.RemoveAt(worst);
                    continue;
                }
                int j = (pick + 1) % n;
                h[pick] = bestX;
                h.RemoveAt(j);
            }
        }

        /// <summary>Where the ray from a0 through a1 meets the ray from b0 through b1, ahead of both.</summary>
        private static bool Meet(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1, out Vector2 x)
        {
            x = Vector2.zero;
            Vector2 da = a1 - a0, db = b1 - b0;
            float den = da.x * db.y - da.y * db.x;
            if (Mathf.Abs(den) < 1e-4f) return false;
            Vector2 w = b0 - a0;
            float t = (w.x * db.y - w.y * db.x) / den, u = (w.x * da.y - w.y * da.x) / den;
            if (t < 1f || u < 1f) return false;
            // Very sharp spikes are refused.
            x = a0 + da * t;
            return Vector2.Distance(x, a1) < 4f * da.magnitude + 60f && Vector2.Distance(x, b1) < 4f * db.magnitude + 60f;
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
