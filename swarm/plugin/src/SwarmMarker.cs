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

        private static readonly Dictionary<List<int>, Outline> outlines = new Dictionary<List<int>, Outline>();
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
            if (!outlines.TryGetValue(members, out Outline o)) { o = new Outline(); outlines[members] = o; }
            o.Col = col;
            o.Seen = frame;
        }

        /// <summary>Called by the marker patch: true when this marker is drawn as an outline instead.</summary>
        public static bool Take(Unit u, Color col)
        {
            if (Settings.SwarmOutlines != null && !Settings.SwarmOutlines.Value) return false;
            if (u == null || !packOf.TryGetValue(u, out List<int> members) || members.Count == 0) return false;
            Mark(members, col);
            return true;
        }

        private static void Fit(List<int> m, Outline o, Camera cam, float now)
        {
            bool air = airOf[m];
            o.Air = air;
            pts.Clear();
            Vector3 origin = Datum.originPosition;
            int step = Mathf.Max(1, m.Count / 80);
            for (int k = (int)(now * 13f) % step; k < m.Count; k += step)
            {
                int i = m[k];
                Vector3 w = air ? Flocks.Pos[i] : Swarm.Pos[i];
                Vector3 sp = cam.WorldToScreenPoint(w + origin);
                if (sp.z <= 1f) continue;
                pts.Add(new Vector2(sp.x, Screen.height - sp.y));
            }
            Vector2 sum = Vector2.zero;
            foreach (Vector2 q in pts) sum += q;
            if (pts.Count > 0) o.Centre = sum / pts.Count;
            Hull(pts, hull);
            o.Prev = o.Pts;
            o.Pts = hull.ToArray();
            o.FitAt = now;
            // Refit at an uneven rate, faster when close, like a tracker hunting for edges.
            o.NextFit = now + Random.Range(0.12f, 0.45f);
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
            GL.Begin(GL.LINES);
            // Each pack's own polygon, then neighbours that overlap are cut apart along the line halfway between
            // their centres, so touching packs share a wall instead of drawing over each other (Nick 12-28).
            live.Clear();
            foreach (var kv in outlines)
            {
                List<int> u = kv.Key; Outline o = kv.Value;
                if (o.Seen < frame - 2 || !current.Contains(u) || u.Count == 0) { dead.Add(u); continue; }
                if (now >= o.NextFit) Fit(u, o, cam, now);
                o.Poly.Clear();
                if (o.Pts.Length < 2) continue;
                float blend = Mathf.Clamp01((now - o.FitAt) / 0.12f);
                for (int k = 0; k < o.Pts.Length; k++) o.Poly.Add(Corner(o, k, blend));
                Bounds2(o);
                live.Add(o);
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
                Color c = o.Col; c.a = 0.85f;
                for (int k = 0; k < n; k++)
                {
                    Vector2 a = Jit(o.Poly[k], seed), b = Jit(o.Poly[(k + 1) % n], seed);
                    // Segments drop out now and then, as if the track is lost for a moment.
                    if (Hash(seed, k + 17 + (int)(o.Centre.x)) % 11 == 0) continue;
                    GL.Color(c);
                    GL.Vertex3(a.x, a.y, 0f); GL.Vertex3(b.x, b.y, 0f);
                    // A second, offset pass on some edges reads as the box being redrawn.
                    if (Hash(seed, k) % 4 == 0)
                    {
                        Vector2 off = new Vector2(Hash(seed, k + 3) % 5 - 2, Hash(seed, k + 5) % 5 - 2);
                        GL.Color(new Color(c.r, c.g, c.b, 0.35f));
                        GL.Vertex3(a.x + off.x, a.y + off.y, 0f); GL.Vertex3(b.x + off.x, b.y + off.y, 0f);
                    }
                }
                GL.Color(c);
                for (int k = 0; k < n; k++)
                {
                    Vector2 a = Jit(o.Poly[k], seed);
                    GL.Vertex3(a.x - 3f, a.y, 0f); GL.Vertex3(a.x + 3f, a.y, 0f);
                }
            }
            GL.End();
            GL.PopMatrix();
            foreach (List<int> u in dead) outlines.Remove(u);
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
            if (SwarmMarker.Take(__instance.unit, ((UnityEngine.UI.Graphic)__instance.image).color))
                ((Behaviour)__instance.image).enabled = false;
        }
    }
}
