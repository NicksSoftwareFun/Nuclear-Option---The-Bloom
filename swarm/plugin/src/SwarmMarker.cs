using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// HUD markers for swarm packs and Skate flocks (Nick 12-28): instead of the game's diamond, an outline drawn in
    /// perspective around the ground (or air) the swarm covers, which wobbles and keeps refitting as if the
    /// aircraft's computer struggles to box in the biomass. A selected (locked) pack keeps the game's own target box.
    /// </summary>
    internal static class SwarmMarker
    {
        private sealed class Outline
        {
            public Vector2[] Pts = new Vector2[0];
            public Vector2[] Prev = new Vector2[0];
            public float FitAt, NextFit;
            public Color Col;
            public int Seen;
            public Vector2 Centre;
            public readonly List<Vector2> Poly = new List<Vector2>();
            public Vector2 Min, Max;
            public bool Air;
        }

        /// <summary>
        /// One marked pack or flock. A big one is drawn as several cells of about CellSize creatures, clustered by
        /// position, that share walls (Nick 16:03: a merged swarm must still look like separate groups to the HUD).
        /// </summary>
        private sealed class Group
        {
            public readonly List<Outline> Cells = new List<Outline>();
            public readonly List<Vector3> Centres = new List<Vector3>();
            public float NextFit;
            public Color Col;
            public int Seen;
            public float Alpha = 1f;
        }

        public const int CellSize = 300, MaxCells = 12;
        private static readonly List<Vector3> wpos = new List<Vector3>();
        private static readonly List<Vector2> spos = new List<Vector2>();
        private static readonly List<bool> onScreen = new List<bool>();
        private static readonly List<int> cellOf = new List<int>();
        private static readonly List<float> axisKey = new List<float>();
        private static readonly List<int> order = new List<int>();

        private static readonly Dictionary<List<int>, Group> outlines = new Dictionary<List<int>, Group>();
        private static readonly Dictionary<Unit, List<int>> packOf = new Dictionary<Unit, List<int>>();
        private static readonly Dictionary<Unit, bool> isFlock = new Dictionary<Unit, bool>();
        private static readonly List<Vector2> pts = new List<Vector2>();
        private static readonly List<Vector2> hull = new List<Vector2>();
        private static readonly List<List<int>> dead = new List<List<int>>();
        private static readonly Dictionary<List<int>, bool> airOf = new Dictionary<List<int>, bool>();
        private static readonly HashSet<List<int>> current = new HashSet<List<int>>();
        /// <summary>Launch flag -bloomoutlinesall: outline every pack and flock near the camera, marked or not (for pictures).</summary>
        private static readonly bool showAll = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-bloomoutlinesall") >= 0;
        private static Material lineMat;
        private static int frame;

        /// <summary>Carrier to member lists, rebuilt once a frame.</summary>
        public static void Refresh()
        {
            frame = Time.frameCount;
            packOf.Clear(); isFlock.Clear(); airOf.Clear(); current.Clear();
            foreach (Pack p in Director.Packs) { airOf[p.Members] = false; current.Add(p.Members); if (p.Carrier != null) { packOf[p.Carrier] = p.Members; isFlock[p.Carrier] = false; } }
            foreach (Flock f in Flocks.All) { airOf[f.Members] = true; current.Add(f.Members); if (f.Carrier != null) { packOf[f.Carrier] = f.Members; isFlock[f.Carrier] = true; } }
            if (showAll)
            {
                CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
                Camera cam = csm != null ? csm.mainCamera : Camera.main;
                if (cam == null) return;
                Vector3 cg = cam.transform.position - Datum.originPosition;
                foreach (Pack p in Director.Packs) if (p.Members.Count > 0 && (p.Centroid - cg).sqrMagnitude < 6000f * 6000f) Mark(p.Members, new Color(1f, 0.25f, 0.2f));
                foreach (Flock f in Flocks.All) if (f.Members.Count > 0 && (f.Center - cg).sqrMagnitude < 6000f * 6000f) Mark(f.Members, new Color(1f, 0.25f, 0.2f));
            }
        }

        private static void Mark(List<int> members, Color col)
        {
            if (!outlines.TryGetValue(members, out Group o)) { o = new Group(); outlines[members] = o; }
            o.Col = col;
            o.Seen = frame;
        }

        public static bool MembersOf(Unit u, out List<int> members, out bool air)
        {
            air = false; members = null;
            if (u == null || !packOf.TryGetValue(u, out members) || members.Count == 0) return false;
            isFlock.TryGetValue(u, out air);
            return true;
        }

        /// <summary>Called by the marker patch: true when this marker is drawn as an outline instead.</summary>
        public static bool Take(Unit u, Color col)
        {
            if (Settings.SwarmOutlines != null && !Settings.SwarmOutlines.Value) return false;
            if (u == null || !packOf.TryGetValue(u, out List<int> members) || members.Count == 0) return false;
            Mark(members, col);
            return true;
        }

        private static void Fit(List<int> m, Group g, Camera cam, float now)
        {
            bool air = airOf[m];
            Vector3 origin = Datum.originPosition;
            Vector3 camG = cam.transform.position - origin;
            int k = Mathf.Clamp(Mathf.RoundToInt(m.Count / (float)CellSize), 1, MaxCells);
            int want = Mathf.Min(m.Count, 80 * k);
            int step = Mathf.Max(1, m.Count / Mathf.Max(1, want));
            wpos.Clear(); spos.Clear(); onScreen.Clear();
            float minD = float.MaxValue;
            for (int q = (int)(now * 13f) % step; q < m.Count; q += step)
            {
                int i = m[q];
                Vector3 w = air ? Flocks.Pos[i] : Swarm.Pos[i];
                minD = Mathf.Min(minD, (w - camG).sqrMagnitude);
                Vector3 sp = cam.WorldToScreenPoint(w + origin);
                wpos.Add(w);
                spos.Add(new Vector2(sp.x, Screen.height - sp.y));
                onScreen.Add(sp.z > 1f);
            }
            // Fade out when the camera is in or right next to the swarm: up close the box would cut across bodies.
            g.Alpha = Mathf.Clamp01((Mathf.Sqrt(minD) - 40f) / 100f);
            int n = wpos.Count;
            if (n == 0) return;
            k = Mathf.Min(k, Mathf.Max(1, n / 8));
            // Cell centres carry over between fits so the cells move smoothly; a new count starts from slices along
            // the swarm's longest direction.
            if (g.Centres.Count != k)
            {
                g.Centres.Clear();
                Vector3 mn = wpos[0], mx = wpos[0];
                foreach (Vector3 w in wpos) { mn = Vector3.Min(mn, w); mx = Vector3.Max(mx, w); }
                bool alongX = mx.x - mn.x >= mx.z - mn.z;
                order.Clear(); axisKey.Clear();
                for (int q = 0; q < n; q++) { order.Add(q); axisKey.Add(alongX ? wpos[q].x : wpos[q].z); }
                order.Sort((x, y) => axisKey[x].CompareTo(axisKey[y]));
                for (int c = 0; c < k; c++)
                {
                    int lo = c * n / k, hi = Mathf.Max(lo + 1, (c + 1) * n / k);
                    Vector3 sum = Vector3.zero;
                    for (int q = lo; q < hi; q++) sum += wpos[order[q]];
                    g.Centres.Add(sum / (hi - lo));
                }
            }
            cellOf.Clear(); for (int q = 0; q < n; q++) cellOf.Add(0);
            for (int it = 0; it < (k > 1 ? 3 : 1); it++)
            {
                for (int q = 0; q < n; q++)
                {
                    int best = 0; float bd = float.MaxValue;
                    for (int c = 0; c < k; c++)
                    {
                        float dx = wpos[q].x - g.Centres[c].x, dz = wpos[q].z - g.Centres[c].z, dy = air ? wpos[q].y - g.Centres[c].y : 0f;
                        float d = dx * dx + dz * dz + dy * dy;
                        if (d < bd) { bd = d; best = c; }
                    }
                    cellOf[q] = best;
                }
                if (k == 1) break;
                for (int c = 0; c < k; c++)
                {
                    Vector3 sum = Vector3.zero; int cnt = 0;
                    for (int q = 0; q < n; q++) if (cellOf[q] == c) { sum += wpos[q]; cnt++; }
                    if (cnt > 0) g.Centres[c] = sum / cnt;
                }
            }
            while (g.Cells.Count < k) g.Cells.Add(new Outline());
            while (g.Cells.Count > k) g.Cells.RemoveAt(g.Cells.Count - 1);
            for (int c = 0; c < k; c++)
            {
                Outline o = g.Cells[c];
                o.Air = air;
                pts.Clear();
                for (int q = 0; q < n; q++) if (cellOf[q] == c && onScreen[q]) pts.Add(spos[q]);
                Vector2 sum = Vector2.zero;
                foreach (Vector2 p in pts) sum += p;
                if (pts.Count > 0) o.Centre = sum / pts.Count;
                Hull(pts, hull);
                o.Prev = o.Pts;
                o.Pts = hull.ToArray();
                o.FitAt = now;
            }
            // Refit at an uneven rate, like a tracker hunting for edges.
            g.NextFit = now + Random.Range(0.12f, 0.45f);
        }

        public static void Draw()
        {
            if (Event.current.type != EventType.Repaint || outlines.Count == 0) return;
            Camera cam;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            cam = csm != null ? csm.mainCamera : Camera.main;
            if (cam == null) return;
            if (lineMat == null)
            {
                Shader sh = Shader.Find("Hidden/Internal-Colored");
                if (sh == null) return;
                lineMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
                lineMat.SetInt("_Cull", 0);
                lineMat.SetInt("_ZWrite", 0);
            }
            float now = Time.unscaledTime;
            dead.Clear();
            lineMat.SetPass(0);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            GL.Begin(GL.QUADS);
            width = Mathf.Max(1.5f, 2.2f * Screen.height / 1080f);
            // Each pack's own polygon, then neighbours that overlap are cut apart along the line halfway between
            // their centres, so touching packs share a wall instead of drawing over each other (Nick 12-28).
            live.Clear();
            foreach (var kv in outlines)
            {
                List<int> u = kv.Key; Group g = kv.Value;
                if (g.Seen < frame - 2 || !current.Contains(u) || u.Count == 0) { dead.Add(u); continue; }
                if (now >= g.NextFit) Fit(u, g, cam, now);
                if (g.Alpha <= 0.02f) continue;
                foreach (Outline o in g.Cells)
                {
                    o.Col = g.Col; o.Col.a = 0.85f * g.Alpha;
                    o.Poly.Clear();
                    if (o.Pts.Length < 2) continue;
                    float blend = Mathf.Clamp01((now - o.FitAt) / 0.12f);
                    for (int k = 0; k < o.Pts.Length; k++) o.Poly.Add(Corner(o, k, blend));
                    Bounds2(o);
                    live.Add(o);
                }
            }
            for (int x = 0; x < live.Count; x++)
                for (int y = x + 1; y < live.Count; y++)
                {
                    Outline A = live[x], B = live[y];
                    if (A.Air != B.Air) continue; // a flock overhead and a pack on the ground do not share walls
                    if (A.Max.x < B.Min.x || B.Max.x < A.Min.x || A.Max.y < B.Min.y || B.Max.y < A.Min.y) continue;
                    Vector2 nrm = B.Centre - A.Centre;
                    if (nrm.sqrMagnitude < 1f) continue;
                    Vector2 mid = (A.Centre + B.Centre) * 0.5f;
                    Clip(A.Poly, mid, nrm);      // A keeps the side toward A
                    Clip(B.Poly, mid, -nrm);
                    Bounds2(A); Bounds2(B);
                }
            int seed = (int)(now * 12f);
            foreach (Outline o in live)
            {
                int n = o.Poly.Count;
                if (n < 2) continue;
                Color c = o.Col;
                for (int k = 0; k < n; k++)
                {
                    Vector2 a = Jit(o.Poly[k], seed), b = Jit(o.Poly[(k + 1) % n], seed);
                    // Segments drop out now and then, as if the track is lost for a moment.
                    if (Hash(seed, k + 17 + (int)(o.Centre.x)) % 11 == 0) continue;
                    GL.Color(c);
                    Seg(a, b, width);
                    // A second, offset pass on some edges reads as the box being redrawn.
                    if (Hash(seed, k) % 4 == 0)
                    {
                        Vector2 off = new Vector2(Hash(seed, k + 3) % 5 - 2, Hash(seed, k + 5) % 5 - 2);
                        GL.Color(new Color(c.r, c.g, c.b, 0.4f * c.a));
                        Seg(a + off, b + off, width * 0.6f);
                    }
                }
                GL.Color(c);
                for (int k = 0; k < n; k++)
                {
                    Vector2 a = Jit(o.Poly[k], seed);
                    Seg(new Vector2(a.x - 3f, a.y), new Vector2(a.x + 3f, a.y), width);
                }
            }
            GL.End();
            GL.PopMatrix();
            foreach (List<int> u in dead) outlines.Remove(u);
        }

        private static float width = 2f;

        private static void Seg(Vector2 a, Vector2 b, float w)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.01f) return;
            Vector2 n = new Vector2(-d.y, d.x) / len * (w * 0.5f);
            GL.Vertex3(a.x + n.x, a.y + n.y, 0f); GL.Vertex3(b.x + n.x, b.y + n.y, 0f);
            GL.Vertex3(b.x - n.x, b.y - n.y, 0f); GL.Vertex3(a.x - n.x, a.y - n.y, 0f);
        }

        private static readonly List<Outline> live = new List<Outline>();
        private static readonly List<Vector2> clipTmp = new List<Vector2>();

        // Keeps the part of a convex polygon on the side of the line through 'mid' facing away from 'nrm'.
        private static void Clip(List<Vector2> poly, Vector2 mid, Vector2 nrm)
        {
            if (poly.Count < 2) return;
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

        private static void Bounds2(Outline o)
        {
            Vector2 mn = new Vector2(float.MaxValue, float.MaxValue), mx = -mn;
            foreach (Vector2 p in o.Poly) { mn = Vector2.Min(mn, p); mx = Vector2.Max(mx, p); }
            o.Min = mn; o.Max = mx;
        }

        // Jitter tied to the point's place on screen, so two packs' corners on a shared wall shake together.
        private static Vector2 Jit(Vector2 p, int seed)
        {
            int qx = Mathf.RoundToInt(p.x / 6f), qy = Mathf.RoundToInt(p.y / 6f);
            return p + new Vector2(Hash(seed, qx * 92821 + qy) % 7 - 3, Hash(seed + 1, qx * 68917 + qy) % 7 - 3);
        }

        private static Vector2 Corner(Outline o, int k, float blend)
        {
            Vector2 p = o.Pts[k];
            if (o.Prev.Length > 0 && blend < 1f)
            {
                // Ease from the nearest corner of the previous fit.
                Vector2 q = o.Prev[0]; float bd = float.MaxValue;
                foreach (Vector2 r in o.Prev) { float d = (r - p).sqrMagnitude; if (d < bd) { bd = d; q = r; } }
                p = Vector2.Lerp(q, p, blend);
            }
            return p;
        }

        private static int Hash(int a, int b) { unchecked { uint h = (uint)(a * 73856093) ^ (uint)(b * 19349663); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return (int)(h & 0x7fffffff); } }

        // Monotone chain convex hull in screen space.
        private static void Hull(List<Vector2> p, List<Vector2> h)
        {
            h.Clear();
            if (p.Count < 3) { h.AddRange(p); return; }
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
    }

    /// <summary>Hides the game's diamond on swarm carriers that are not selected; SwarmMarker draws them.</summary>
    [HarmonyPatch(typeof(HUDUnitMarker), nameof(HUDUnitMarker.UpdatePosition))]
    internal static class SwarmMarkerPatch
    {
        private static void Postfix(HUDUnitMarker __instance)
        {
            if (__instance == null || __instance.selected || __instance.image == null || !((Behaviour)__instance.image).enabled) return;
            if (!Carriers.Is(__instance.unit)) return;
            // enemy colour, not the marker's own, which is the green neutral one when the game does not count the carrier as an enemy
            var theme = NuclearOption.UIStyleSystem.ThemeManager.Active != null ? NuclearOption.UIStyleSystem.ThemeManager.Active.ColorTheme : null;
            Color hostile = theme != null ? theme.HudUnitHostile : new Color(1f, 0.25f, 0.2f);
            if (SwarmMarker.Take(__instance.unit, hostile))
                ((Behaviour)__instance.image).enabled = false;
        }
    }

    /// <summary>
    /// The cockpit HUD (PhysicalHUDMarkerManager) draws its own instanced diamonds. Swarm carriers that are not
    /// selected get an invisible diamond (kept, so the marker can still be picked) and SwarmMarker draws the outline.
    /// </summary>
    [HarmonyPatch(typeof(global::NuclearOption.PhysicalHUD.PhysicalHUDMarkerManager), "SetupMarkerForUnit")]
    internal static class PhysicalMarkerPatch
    {
        private static void Postfix(Unit unit, ref global::NuclearOption.PhysicalHUD.PhysicalHUDMarkerManager.MarkerInput __result)
        {
            if (__result.drawState == 0 || !Carriers.Is(unit)) return;
            if (Settings.SwarmOutlines != null && !Settings.SwarmOutlines.Value) return;
            if (!SwarmMarker.MembersOf(unit, out List<int> members, out bool air)) return;
            Vector4 c = __result.color;
            // The outline replaces the diamond, selected or not; a selected swarm's outline turns the selected colour.
            HudOutlines.Mark(unit, members, air, new Color(c.x, c.y, c.z, 1f), __result.isSelected != 0);
            __result.color = new Vector4(c.x, c.y, c.z, 0f);
        }
    }
}
