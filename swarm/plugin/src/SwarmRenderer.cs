using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Draws every creature with GPU instancing: one placeholder body mesh and one
    /// glow mesh, no GameObjects, no Animator. Walk, claw and death poses are done
    /// in the instance matrix until the real creature mesh and its animation
    /// texture arrive.
    /// </summary>
    internal static class SwarmRenderer
    {
        private const int Batch = 1023;

        private static Mesh body, glow;
        private static Material bodyMat, glowMat;
        private static bool triedSetup, ready;
        private static readonly Matrix4x4[] matrices = new Matrix4x4[Swarm.Capacity];
        private static readonly Matrix4x4[] chunk = new Matrix4x4[Batch];
        private static readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
        /// <summary>Last Par.Frame each creature was drawn in a camera view (FrameGuard keeps these).</summary>
        public static readonly int[] SeenFrame = new int[Swarm.Capacity];
        public static float RenderMs;
        public static string ShaderName = "none";

        // Baked Skitter clips (LOD1 mesh): run while moving, attack while clawing.
        private static Mesh[] run, attack, flail, emerge, strafe, idle;
        public static bool HasEmergeClip => emerge != null;
        private static readonly Material[] shadeMat = new Material[2];
        private static readonly Color FarShade = new Color(0.6f, 0.36f, 0.42f, 1f);
        private static Material skin, skin2; // skin2: the Riptail crowd, drawn from buckets 3nb..6nb
        private static bool hasKind2;
        private static bool baked;
        public const float ModelScale = 0.42f * Swarm.SizeScale;
        // Instances are sorted by bucket (LOD x animation frame) into one array each frame.
        private static Mesh[] bucketMesh;          // nb * 3: full, simple, simplest
        private static int nb;                     // animation frames over all clips
        private static int[] bucketFill;
        private static readonly Matrix4x4[] work = new Matrix4x4[Swarm.Capacity];
        private static readonly int[] bucketOf = new int[Swarm.Capacity];
        private static readonly int[] order = new int[Swarm.Capacity];
        // Legs follow how far each creature really moved. Pushed along by the crowd its sim velocity can be
        // near zero, which left it gliding with still legs (Nick 12-27, seen in the targeting view).
        private static readonly Vector3[] lastPos = new Vector3[Swarm.Capacity];
        private static readonly float[] legSpeed = new float[Swarm.Capacity], legPhase = new float[Swarm.Capacity], legT = new float[Swarm.Capacity];
        private static readonly Vector3[] camPts = new Vector3[ViewCams.Max];
        private static readonly float[] planeData = new float[ViewCams.Max * 6 * 4];
        // Zoom of each camera against a normal 60 degree view: a targeting camera zoomed in on a pack
        // km away sees it as large as a close view, so it gets the full model (Nick 12-27).
        private static readonly float[] camZoom = new float[ViewCams.Max];
        public static int DrawnFull, DrawnMid, DrawnFar, Culled;

        // The Riptail crowd: the same six clips with the same frame counts as the Skitter, so one bucket layout serves both.
        private static List<Mesh> LoadKind2(Shader shader, int want)
        {
            try
            {
                var all = new List<Mesh>();
                foreach (string c in new[] { "run", "attack", "flail", "emerge", "strafe", "idle" })
                {
                    Mesh[] m = FlockRenderer.LoadFrames("riptail_" + c + ".bin.gz", true);
                    if (m == null) return null;
                    all.AddRange(m);
                }
                if (all.Count != want) { SwarmPlugin.Log.LogWarning($"Riptail crowd has {all.Count} frames, the Skitter {want}: drawn as Skitters"); return null; }
                skin2 = new Material(shader) { enableInstancing = true, name = "BloomRiptail" };
                skin2.SetColor("_BaseColor", Color.white);
                Texture2D albedo = FlockRenderer.LoadTex("Riptail_albedo.png", false), glowTex = FlockRenderer.LoadTex("Riptail_glow.png", false);
                if (albedo != null) { skin2.SetTexture("_BaseMap", albedo); skin2.SetTexture("_MainTex", albedo); }
                Matte(skin2);
                if (glowTex != null)
                {
                    skin2.EnableKeyword("_EMISSION");
                    skin2.SetTexture("_EmissionMap", glowTex);
                    skin2.SetColor("_EmissionColor", new Color(1f, 0.35f, 0.2f) * 1.1f);
                    skin2.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                }
                return all;
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogError("Riptail mesh load failed: " + ex.Message); return null; }
        }

        public static void Draw()
        {
            WaitFill();
            if (Swarm.HighWater == 0 || (Swarm.AliveCount == 0 && Swarm.CorpseCount == 0)) return;
            if (!triedSetup) Setup();
            if (!ready) return;
            if (!baked) { DrawPlaceholder(); return; }

            watch.Reset();
            watch.Start();
            // A list made by the background step for this frame is drawn as it is, unless the view has changed too
            // much since it was made (camera cut, origin shift, zoom): then the list is made again here.
            DrawList l = prepared;
            prepared = null;
            if (l == null || l.Frame != Par.Frame || !StillValid(l))
            {
                l = lastDrawn == listA ? listB : listA;
                Capture(Par.Frame, Time.time, Mathf.Max(Time.deltaTime, 0.0001f), 0f);
                Fill(l);
                PreparedInline++;
            }
            else PreparedBg++;
            Submit(l);
            watch.Stop();
            RenderMs = Mathf.Lerp(RenderMs, (float)watch.Elapsed.TotalMilliseconds, 0.05f);
        }

        /// <summary>One frame's instances, sorted by bucket and ready to hand to the renderer.</summary>
        private sealed class DrawList
        {
            public readonly Matrix4x4[] Sorted = new Matrix4x4[Swarm.Capacity];
            public int[] Count, Start;
            public int Total, Frame = -1, Full, Mid, Far, Alive;
            public Vector3 Origin;
            public int Cams;
            public readonly Vector3[] CamPos = new Vector3[ViewCams.Max], CamFwd = new Vector3[ViewCams.Max];
            public readonly float[] CamZoom = new float[ViewCams.Max];
        }

        // Two lists: the renderer may still read the one handed over this frame while the next is being filled.
        private static readonly DrawList listA = new DrawList(), listB = new DrawList();
        private static DrawList lastDrawn, prepared, filling;
        public static int PreparedBg, PreparedInline;

        // View and clock for the list being made, set on the main thread (Capture) and read by Fill on any thread.
        private static Vector3 capOrigin;
        private static int capCams, capFrame, capHw;
        private static float capNow, capDt, capSlack, capMaxDistSq, capFullSq, capMidSq;
        private static readonly Vector3[] capFwd = new Vector3[ViewCams.Max];

        private static void Capture(int frame, float now, float dt, float slack)
        {
            capOrigin = Datum.originPosition;
            capCams = 0;
            foreach (Camera c in ViewCams.Get()) AddCam(c, ref capCams);
            capMaxDistSq = Settings.CrowdDrawDistance.Value * Settings.CrowdDrawDistance.Value;
            capFullSq = Settings.FullDetailDistance.Value * Settings.FullDetailDistance.Value;
            capMidSq = Settings.MidDetailDistance.Value * Settings.MidDetailDistance.Value;
            capNow = now; capDt = dt; capFrame = frame; capHw = Swarm.HighWater; capSlack = slack;
        }

        /// <summary>
        /// End of LateUpdate, before the background step starts (cfg Performance/AsyncCrowdDraw): the step also makes
        /// the next frame's draw list, from this frame's cameras with a wider view test.
        /// </summary>
        public static bool CaptureForBackground(float dtNext)
        {
            filling = null;
            if (!ready || !baked || Settings.AsyncCrowdDraw == null || !Settings.AsyncCrowdDraw.Value) return false;
            if (Swarm.HighWater == 0) return false;
            Capture(Par.Frame + 1, Time.time + dtNext, Mathf.Max(dtNext, 0.0001f), 0.15f);
            filling = lastDrawn == listA ? listB : listA;
            return true;
        }

        /// <summary>Background step, after the creatures have moved.</summary>
        public static void FillBackground()
        {
            DrawList l = filling;
            if (l == null) return;
            long t0 = Prof.Now;
            capHw = Mathf.Min(capHw, Swarm.HighWater);
            Fill(l);
            FillBgTicks += Prof.Now - t0;
        }
        public static long FillBgTicks;

        private static System.Threading.Tasks.Task fillTask;
        private static int fillErrors;
        /// <summary>Smoothed ms the main thread waited for the draw list.</summary>
        public static float FillWaitMs;

        /// <summary>Main thread, before the step starts: the task that will make the list captured just now.</summary>
        public static System.Threading.Tasks.Task NewFillTask()
        {
            fillTask = new System.Threading.Tasks.Task(() =>
            {
                try { FillBackground(); }
                catch (System.Exception ex) { if (fillErrors++ < 3) SwarmPlugin.Log.LogError("Background draw list: " + ex); }
            });
            return fillTask;
        }

        /// <summary>Main thread: waits for the draw list in the making and takes it over. Safe to call any number of times.</summary>
        public static void WaitFill()
        {
            System.Threading.Tasks.Task t = fillTask;
            if (t == null) { FillWaitMs *= 0.95f; return; }
            Swarm.Join(); // the list is started by the step when it ends
            long w = Prof.Now;
            try { t.Wait(); } catch { }
            FillWaitMs = Mathf.Lerp(FillWaitMs, (Prof.Now - w) * 1000f / System.Diagnostics.Stopwatch.Frequency, 0.05f);
            fillTask = null;
            prepared = filling;
            filling = null;
        }

        // The cameras now against the cameras the list was made for.
        private static bool StillValid(DrawList l)
        {
            if (l.Origin != Datum.originPosition) return false;
            List<Camera> cams = ViewCams.Get();
            int n = Mathf.Min(cams.Count, ViewCams.Max);
            if (n != l.Cams) return false;
            for (int k = 0; k < n; k++)
            {
                Camera c = cams[k];
                if (c == null) return false;
                Transform t = c.transform;
                if ((t.position - l.CamPos[k]).sqrMagnitude > 40f * 40f) return false;
                if (Vector3.Dot(t.forward, l.CamFwd[k]) < 0.9945f) return false; // 6 degrees
                float z = Zoom(c);
                if (z > l.CamZoom[k] * 1.25f || z < l.CamZoom[k] * 0.8f) return false;
            }
            return true;
        }

        private static void Fill(DrawList l)
        {
            Vector3 origin = capOrigin;
            int ncam = capCams;
            float maxDistSq = capMaxDistSq, fullSq = capFullSq, midSq = capMidSq;
            float now = capNow, dt = capDt, slack = capSlack;
            int frame = capFrame;
            int nr = run.Length, na = attack.Length, nfl = flail != null ? flail.Length : 0, nem = emerge != null ? emerge.Length : 0, nst = strafe != null ? strafe.Length : 0, nid = idle != null ? idle.Length : 0;
            int hw = capHw;
            float ms = ModelScale;
            Matrix4x4[] sorted = l.Sorted;
            if (l.Count == null || l.Count.Length != bucketMesh.Length) { l.Count = new int[bucketMesh.Length]; l.Start = new int[bucketMesh.Length]; }
            int[] bucketCount = l.Count, bucketStart = l.Start;
            l.Origin = origin; l.Frame = -1; l.Cams = ncam; // the frame is stamped when the list is complete
            for (int k = 0; k < ncam; k++) { l.CamPos[k] = camPts[k]; l.CamFwd[k] = capFwd[k]; l.CamZoom[k] = camZoom[k]; }

            // Pass 1 (worker threads): pose, LOD and view test for every creature.
            Par.For(hw, 1024, (a0, a1) =>
            {
                for (int i = a0; i < a1; i++)
                {
                    bucketOf[i] = -1;
                    CreatureState s = Swarm.State[i];
                    if (s == CreatureState.Free) continue;
                    Vector3 gp = Swarm.Pos[i];
                    // Legs: real ground speed, sampled when the creature last took a step.
                    if (Swarm.StepFrame[i] == frame || !Swarm.Far[i])
                    {
                        float el = now - legT[i];
                        if (el > 0.0001f)
                        {
                            Vector3 mv = gp - lastPos[i];
                            float moved = (float)System.Math.Sqrt(mv.x * mv.x + mv.z * mv.z) / el;
                            if (moved > 40f || el > 1f) moved = legSpeed[i]; // respawned, teleported or long gap
                            legSpeed[i] += (moved - legSpeed[i]) * Mathf.Clamp01(8f * el);
                            lastPos[i] = gp;
                            legT[i] = now;
                        }
                    }
                    legPhase[i] += legSpeed[i] * 1.9f / Swarm.SizeScale * dt;
                    Vector3 p = gp + origin;
                    // Far creatures move every few frames: draw them where they would be by now.
                    if (s == CreatureState.Moving && Swarm.Far[i] && Swarm.StepFrame[i] != frame)
                    {
                        float ahead = Mathf.Min(now - legT[i], 0.25f);
                        Vector3 v = Swarm.Vel[i];
                        p.x += v.x * ahead; p.z += v.z * ahead;
                    }
                    float best = float.MaxValue;
                    bool seen = ncam == 0;
                    for (int k = 0; k < ncam; k++)
                    {
                        Vector3 cp = camPts[k];
                        float dx = p.x - cp.x, dy = p.y - cp.y, dz = p.z - cp.z;
                        float d2 = dx * dx + dy * dy + dz * dz;
                        d2 *= camZoom[k]; // distance as it looks on screen
                        if (d2 > maxDistSq) continue;
                        if (d2 < best) best = d2;
                        if (!seen && InView(k, p, (d2 < fullSq ? 25f : 8f) + (slack > 0f ? slack * (float)System.Math.Sqrt(dx * dx + dy * dy + dz * dz) : 0f))) seen = true;
                    }
                    if (best == float.MaxValue && ncam > 0) continue;
                    if (!seen) continue;
                    SeenFrame[i] = frame;
                    // Each creature switches model at its own distance (within about 25%), so there is no line
                    // across the crowd where they all change at once.
                    float jit = 0.78f + ((((uint)i * 2654435761u) >> 16) & 1023) / 1023f * 0.44f;
                    float bj = best * jit;
                    int lod = bj < fullSq ? 0 : bj < midSq ? 1 : 2;

                    float yaw = Swarm.Yaw[i] + ((((uint)i * 2246822519u) >> 22) / 1023f - 0.5f) * (Swarm.Vel[i].sqrMagnitude < 2.25f ? 140f : 8f);
                    uint hz = (uint)i * 2654435761u;
                    float sz = (0.9f + ((hz >> 9) & 255) / 255f * 0.22f) * ms;
                    float ph = Swarm.Phase[i];
                    int bk;
                    float rx = 0f, rz = 0f;
                    Vector3 tumble = Vector3.zero;
                    bool tumbling = false;
                    switch (s)
                    {
                        case CreatureState.Clinging:
                        {
                            int f = Mathf.FloorToInt(ph * 1.667f) % na; if (f < 0) f += na;
                            bk = nr + f;
                            break;
                        }
                        case CreatureState.Airborne:
                        {
                            if (Swarm.AirDead[i]) bk = nr + na / 2;
                            else if (nfl > 0) { int f = Mathf.FloorToInt(ph * 2.2f) % nfl; if (f < 0) f += nfl; bk = nr + na + f; }
                            else { int f = Mathf.FloorToInt(ph * 4f) % na; if (f < 0) f += na; bk = nr + f; }
                            tumble = Swarm.Tumble[i]; tumbling = true;
                            break;
                        }
                        case CreatureState.Corpse:
                        {
                            float age = now - Swarm.DeathTime[i];
                            p.y += -Mathf.Clamp01((age - 15f) / 10f) * 1.2f + 0.35f;
                            bk = nr + na / 2;
                            rz = 80f + (i % 3) * 5f;
                            break;
                        }
                        default:
                        {
                            Vector3 v = Swarm.Vel[i];
                            float vs = Mathf.Max((float)System.Math.Sqrt(v.x * v.x + v.z * v.z), legSpeed[i]);
                            float spd = vs * vs;
                            // The faster of sim speed and real ground speed picks the clip; the real one drives the legs.
                            float lp = legSpeed[i] > 1f ? legPhase[i] : ph;
                            int f = spd > 1.5f ? Mathf.FloorToInt(lp * 3.5f) % nr : (i % nr);
                            if (f < 0) f += nr;
                            bk = f;
                            // Standing still: the idle clip, each creature at its own point in it.
                            if (spd <= 1.5f && nid > 0) bk = nr + na + nfl + nem + nst + (Mathf.FloorToInt(now * 15f * (0.85f + ((hz >> 17) & 63) / 210f) + (hz >> 3) % 977) % nid);
                            if (Swarm.TunnelStart[i] >= 0f)
                            {
                                float t01 = Swarm.Tunnel01(i, now);
                                if (t01 < 0f) continue; // still waiting inside the warren
                                if (t01 < 1f) { int fr2 = Mathf.FloorToInt(ph * 3.5f) % nr; if (fr2 < 0) fr2 += nr; bk = fr2; }
                            }
                            float e01 = Swarm.Emerge01(i, now);
                            // Digging out: nose up, clawing, levelling off as it climbs out.
                            if (e01 < 1f && nem > 0) bk = nr + na + nfl + Mathf.Min(nem - 1, Mathf.FloorToInt(e01 * nem));
                            else if (e01 < 1f) { int fa = Mathf.FloorToInt(ph * 3f) % na; if (fa < 0) fa += na; bk = nr + fa; rx = -55f * (1f - e01); }
                            // Sidestepping in a fight: facing the target while moving sideways.
                            if (e01 >= 1f && nst >= 2 && Swarm.StrafeUntil[i] > now && spd > 1.5f)
                            {
                                float yr = yaw * Mathf.Deg2Rad;
                                float lat = v.x * (float)System.Math.Cos(yr) - v.z * (float)System.Math.Sin(yr); // + = to the creature's right
                                int half = nst / 2;
                                if (lat * lat > spd * 0.3f)
                                {
                                    float rate = half * Mathf.Abs(lat) / (1.5721f * Swarm.SizeScale);
                                    int fs = Mathf.FloorToInt(now * rate + i * 0.37f) % half;
                                    bk = nr + na + nfl + nem + (lat >= 0f ? half : 0) + fs;
                                }
                            }
                            break;
                        }
                    }
                    // Fewer distinct frames further out: every 2nd frame for the simpler model, every 4th for the
                    // simplest. Each frame in use is a draw call (8,000 draws at 88k in stress80k5).
                    if (lod == 1) bk -= bk & 1; else if (lod == 2) bk -= bk & 3;
                    bucketOf[i] = (hasKind2 && Swarm.Kind[i] == 1 ? 3 * nb : 0) + lod * nb + bk;
                    work[i] = Pose(p, yaw, rx, rz, tumbling, tumble, sz);
                }
            });

            // Pass 2: counting sort by bucket.
            int nbAll = bucketMesh.Length;
            for (int b = 0; b < nbAll; b++) bucketCount[b] = 0;
            for (int i = 0; i < hw; i++) { int bb = bucketOf[i]; if (bb >= 0) bucketCount[bb]++; }
            int total = 0;
            for (int b = 0; b < nbAll; b++) { bucketStart[b] = total; bucketFill[b] = total; total += bucketCount[b]; }
            for (int i = 0; i < hw; i++) { int bb = bucketOf[i]; if (bb >= 0) order[bucketFill[bb]++] = i; }
            Par.For(total, 4096, (a0, a1) => { for (int k = a0; k < a1; k++) sorted[k] = work[order[k]]; });
            int c0 = 0, c1 = 0, c2 = 0;
            for (int b = 0; b < nbAll; b++) { int lod = (b % (3 * nb)) / nb; if (lod == 0) c0 += bucketCount[b]; else if (lod == 1) c1 += bucketCount[b]; else c2 += bucketCount[b]; }
            l.Full = c0; l.Mid = c1; l.Far = c2; l.Total = total;
            l.Frame = frame;
        }

        private static void Submit(DrawList l)
        {
            lastDrawn = l;
            int total = l.Total;
            DrawnFull = l.Full; DrawnMid = l.Mid; DrawnFar = l.Far; Culled = Swarm.AliveCount + Swarm.CorpseCount - total;
            if (total <= 0) return;
            Vector3 origin = Datum.originPosition;
            int nbAll = bucketMesh.Length;
            int[] bucketCount = l.Count, bucketStart = l.Start;
            Matrix4x4[] sorted = l.Sorted;

            Vector3 bmin = Swarm.HasBounds ? Swarm.BoundsMin + origin : Vector3.zero, bmax = Swarm.HasBounds ? Swarm.BoundsMax + origin : Vector3.zero;
            var bounds = new Bounds((bmin + bmax) * 0.5f, (bmax - bmin) + new Vector3(200f, 200f, 200f));
            // Performance/CrowdShadowProxy: the full models cast no shadows themselves. Their shadows come from the simpler
            // model, one draw for every four animation frames, which cuts the shadow draw calls to a quarter.
            bool proxy = Settings.CrowdShadowProxy != null && Settings.CrowdShadowProxy.Value;
            int kinds = hasKind2 ? 2 : 1;
            for (int kind = 0; kind < kinds; kind++)
            {
                Material mat = kind == 0 ? skin : skin2;
                int k0 = kind * 3 * nb;
                var rpNear = new RenderParams(mat) { worldBounds = bounds, shadowCastingMode = proxy ? ShadowCastingMode.Off : ShadowCastingMode.On, receiveShadows = true };
                // The full models shade each other (they cast shadows), the simpler ones do not, so packed thousands deep the far
                // crowd came out beige against the dark red near one (Nick 12-30 01:04). The simpler models get a darker base
                // colour in place of that shade; the glow stays the same. Measured from his screenshot: near / far, linear.
                Material farMat = mat;
                if (!proxy)
                {
                    if (shadeMat[kind] == null && mat != null) { shadeMat[kind] = new Material(mat) { name = mat.name + " far" }; shadeMat[kind].SetColor("_BaseColor", FarShade); }
                    if (shadeMat[kind] != null) farMat = shadeMat[kind];
                }
                var rpFar = new RenderParams(farMat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
                for (int b = k0; b < k0 + 3 * nb; b++)
                {
                    int c = bucketCount[b];
                    if (c == 0) continue;
                    Mesh mesh = bucketMesh[b];
                    int st0 = bucketStart[b];
                    for (int st = 0; st < c; st += Batch)
                        Graphics.RenderMeshInstanced(b < k0 + nb ? rpNear : rpFar, mesh, 0, sorted, Mathf.Min(Batch, c - st), st0 + st);
                }
                if (!proxy) continue;
                var rpShadow = new RenderParams(mat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.ShadowsOnly, receiveShadows = false };
                for (int g = 0; g < nb; g += 4)
                {
                    // The list is sorted by bucket, so the four frames of a group lie next to each other.
                    int c = 0;
                    for (int b = g; b < g + 4 && b < nb; b++) c += bucketCount[k0 + b];
                    if (c == 0) continue;
                    Mesh mesh = bucketMesh[k0 + nb + g];
                    int st0 = bucketStart[k0 + g];
                    for (int st = 0; st < c; st += Batch)
                        Graphics.RenderMeshInstanced(rpShadow, mesh, 0, sorted, Mathf.Min(Batch, c - st), st0 + st);
                }
            }
        }

        private static void AddCam(Camera c, ref int n)
        {
            if (c == null) return;
            camPts[n] = c.transform.position;
            capFwd[n] = c.transform.forward;
            camZoom[n] = Zoom(c);
            // Frustum planes from the view-projection matrix (Gribb-Hartmann), inward-facing, normalised.
            Matrix4x4 m = c.projectionMatrix * c.worldToCameraMatrix;
            for (int k = 0; k < 6; k++)
            {
                int row = k >> 1; float sg = (k & 1) == 0 ? 1f : -1f;
                float nx = m.m30 + sg * (row == 0 ? m.m00 : row == 1 ? m.m10 : m.m20);
                float ny = m.m31 + sg * (row == 0 ? m.m01 : row == 1 ? m.m11 : m.m21);
                float nz = m.m32 + sg * (row == 0 ? m.m02 : row == 1 ? m.m12 : m.m22);
                float dd = m.m33 + sg * (row == 0 ? m.m03 : row == 1 ? m.m13 : m.m23);
                float len = Mathf.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len < 1e-6f) len = 1f;
                int o = (n * 6 + k) * 4;
                planeData[o] = nx / len; planeData[o + 1] = ny / len; planeData[o + 2] = nz / len; planeData[o + 3] = dd / len;
            }
            n++;
        }

        /// <summary>(tan of half the field of view / tan 30 degrees) squared, for scaling squared distances.</summary>
        internal static float Zoom(Camera c)
        {
            float t = Mathf.Tan(Mathf.Clamp(c.fieldOfView, 0.5f, 170f) * 0.5f * Mathf.Deg2Rad) / 0.57735f;
            return Mathf.Clamp(t * t, 1e-4f, 4f);
        }

        private static bool InView(int cam, Vector3 p, float radius)
        {
            int o = cam * 24;
            for (int k = 0; k < 6; k++, o += 4)
                if (planeData[o] * p.x + planeData[o + 1] * p.y + planeData[o + 2] * p.z + planeData[o + 3] < -radius) return false;
            return true;
        }

        /// <summary>Translate * rotate (Unity Euler order: z, then x, then y; optional extra tumble) * scale, without Unity calls.</summary>
        private static Matrix4x4 Pose(Vector3 p, float yawDeg, float xDeg, float zDeg, bool tumbling, Vector3 tumble, float scale)
        {
            Euler(xDeg, yawDeg, zDeg, out float a00, out float a01, out float a02, out float a10, out float a11, out float a12, out float a20, out float a21, out float a22);
            if (tumbling)
            {
                Euler(tumble.x, tumble.y, tumble.z, out float b00, out float b01, out float b02, out float b10, out float b11, out float b12, out float b20, out float b21, out float b22);
                float c00 = a00 * b00 + a01 * b10 + a02 * b20, c01 = a00 * b01 + a01 * b11 + a02 * b21, c02 = a00 * b02 + a01 * b12 + a02 * b22;
                float c10 = a10 * b00 + a11 * b10 + a12 * b20, c11 = a10 * b01 + a11 * b11 + a12 * b21, c12 = a10 * b02 + a11 * b12 + a12 * b22;
                float c20 = a20 * b00 + a21 * b10 + a22 * b20, c21 = a20 * b01 + a21 * b11 + a22 * b21, c22 = a20 * b02 + a21 * b12 + a22 * b22;
                a00 = c00; a01 = c01; a02 = c02; a10 = c10; a11 = c11; a12 = c12; a20 = c20; a21 = c21; a22 = c22;
            }
            Matrix4x4 m;
            m.m00 = a00 * scale; m.m01 = a01 * scale; m.m02 = a02 * scale; m.m03 = p.x;
            m.m10 = a10 * scale; m.m11 = a11 * scale; m.m12 = a12 * scale; m.m13 = p.y;
            m.m20 = a20 * scale; m.m21 = a21 * scale; m.m22 = a22 * scale; m.m23 = p.z;
            m.m30 = 0f; m.m31 = 0f; m.m32 = 0f; m.m33 = 1f;
            return m;
        }

        /// <summary>Rotation matrix of Quaternion.Euler(x, y, z): R = Ry * Rx * Rz.</summary>
        private static void Euler(float xd, float yd, float zd, out float m00, out float m01, out float m02, out float m10, out float m11, out float m12, out float m20, out float m21, out float m22)
        {
            const float D = Mathf.Deg2Rad;
            float cx = (float)System.Math.Cos(xd * D), sx = (float)System.Math.Sin(xd * D);
            float cy = (float)System.Math.Cos(yd * D), sy = (float)System.Math.Sin(yd * D);
            float cz = (float)System.Math.Cos(zd * D), sz = (float)System.Math.Sin(zd * D);
            // Ry*Rx
            float r00 = cy, r01 = sy * sx, r02 = sy * cx;
            float r10 = 0f, r11 = cx, r12 = -sx;
            float r20 = -sy, r21 = cy * sx, r22 = cy * cx;
            // (Ry*Rx)*Rz, Rz = [[cz,-sz,0],[sz,cz,0],[0,0,1]]
            m00 = r00 * cz + r01 * sz; m01 = -r00 * sz + r01 * cz; m02 = r02;
            m10 = r10 * cz + r11 * sz; m11 = -r10 * sz + r11 * cz; m12 = r12;
            m20 = r20 * cz + r21 * sz; m21 = -r20 * sz + r21 * cz; m22 = r22;
        }

        private static void DrawPlaceholder()
        {
            Vector3 origin = Datum.originPosition;
            float now = Time.time;
            int n = 0;
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
            for (int i = 0; i < Swarm.HighWater; i++)
            {
                CreatureState s = Swarm.State[i];
                if (s == CreatureState.Free) continue;
                Vector3 p = Swarm.Pos[i] + origin;
                float roll = 0f;
                if (s == CreatureState.Airborne) { matrices[n++] = Matrix4x4.TRS(p, Quaternion.Euler(0f, Swarm.Yaw[i], 0f) * Quaternion.Euler(Swarm.Tumble[i]), Vector3.one); mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); continue; }
                if (s == CreatureState.Corpse) { roll = 85f; p.y += 0.1f - Mathf.Clamp01((now - Swarm.DeathTime[i] - 15f) / 10f) * 0.9f; }
                matrices[n++] = Matrix4x4.TRS(p, Quaternion.Euler(0f, Swarm.Yaw[i], roll), Vector3.one);
                mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p);
            }
            if (n == 0) return;
            var bounds = new Bounds((mn + mx) * 0.5f, (mx - mn) + new Vector3(6f, 6f, 6f));
            var rpBody = new RenderParams(bodyMat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
            var rpGlow = new RenderParams(glowMat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off };
            for (int start = 0; start < n; start += Batch)
            {
                int count = Mathf.Min(Batch, n - start);
                System.Array.Copy(matrices, start, chunk, 0, count);
                Graphics.RenderMeshInstanced(rpBody, body, 0, chunk, count, 0);
                Graphics.RenderMeshInstanced(rpGlow, glow, 0, chunk, count, 0);
            }
        }

        /// <summary>The baked creature models for the living bridges: material, all frames (full, then simpler, then simplest), and where the run and idle clips sit.</summary>
        internal static bool BridgeKit(out Material mat, out Mesh[] meshes, out int frames, out int runCount, out int idleStart, out int idleCount)
        {
            mat = skin; meshes = bucketMesh; frames = nb;
            runCount = run != null ? run.Length : 0;
            idleCount = idle != null ? idle.Length : 0;
            idleStart = nb - idleCount;
            if (idleCount == 0 && attack != null) { idleStart = runCount; idleCount = attack.Length; }
            return baked && skin != null && bucketMesh != null && runCount > 0;
        }

        private static void Setup()
        {
            triedSetup = true;
            Shader shader = FindShader("Universal Render Pipeline/Lit")
                         ?? FindShader("Universal Render Pipeline/Simple Lit")
                         ?? FindShader("Universal Render Pipeline/Unlit");
            if (shader == null)
            {
                SwarmPlugin.Log.LogError("No URP shader found for swarm rendering");
                BloomLog.Add("Rendering off: no URP shader found");
                return;
            }
            ShaderName = shader.name;
            bodyMat = MakeMaterial(shader, new Color(0.16f, 0.22f, 0.21f), Color.black, 0.35f);
            glowMat = MakeMaterial(shader, new Color(1f, 0.62f, 0.18f), new Color(1f, 0.55f, 0.12f) * 4f, 0.2f);
            body = CreatureMesh.BuildBody();
            glow = CreatureMesh.BuildGlow();
            try
            {
                run = FlockRenderer.LoadFrames("skitter_run.bin.gz", true);
                attack = FlockRenderer.LoadFrames("skitter_attack.bin.gz", true);
                flail = FlockRenderer.LoadFrames("skitter_flail.bin.gz", true);
                emerge = FlockRenderer.LoadFrames("skitter_emerge.bin.gz", true);
                strafe = FlockRenderer.LoadFrames("skitter_strafe.bin.gz", true);
                if (flail == null) emerge = null; // bucket layout assumes flail frames come first
                if (flail == null || emerge == null) strafe = null;
                idle = strafe != null ? FlockRenderer.LoadFrames("skitter_idle.bin.gz", true) : null;
                if (run != null && attack != null)
                {
                    skin = new Material(shader) { enableInstancing = true, name = "BloomSkitter" };
                    skin.SetColor("_BaseColor", Color.white);
                    Texture2D albedo = FlockRenderer.LoadTex("Skitter_albedo.png", false);
                    Texture2D glowTex = FlockRenderer.LoadTex("Skitter_glow.png", false);
                    if (albedo != null) { skin.SetTexture("_BaseMap", albedo); skin.SetTexture("_MainTex", albedo); }
                    Matte(skin);
                    if (glowTex != null)
                    {
                        skin.EnableKeyword("_EMISSION");
                        skin.SetTexture("_EmissionMap", glowTex);
                        skin.SetColor("_EmissionColor", new Color(1f, 0.6f, 0.2f) * 1.1f);
                        skin.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    }
                    var all = new List<Mesh>();
                    all.AddRange(run); all.AddRange(attack);
                    if (flail != null) all.AddRange(flail);
                    if (emerge != null) all.AddRange(emerge);
                    if (strafe != null) all.AddRange(strafe);
                    if (idle != null) all.AddRange(idle);
                    nb = all.Count;
                    var look = MeshLod.Look("Skitter_albedo.png", "Skitter_glow.png", new Color(1f, 0.6f, 0.2f) * 1.1f);
                    Mesh[] mid = MeshLod.Simplify(all, 22f, look), far = MeshLod.Simplify(all, 9f, look); // finer than before (14/6) so the switch shows less
                    List<Mesh> rip = LoadKind2(shader, nb);
                    hasKind2 = rip != null;
                    bucketMesh = new Mesh[nb * (hasKind2 ? 6 : 3)];
                    for (int b = 0; b < nb; b++) { bucketMesh[b] = all[b]; bucketMesh[nb + b] = mid[b]; bucketMesh[2 * nb + b] = far[b]; }
                    if (hasKind2)
                    {
                        var rlook = MeshLod.Look("Riptail_albedo.png", "Riptail_glow.png", new Color(1f, 0.35f, 0.2f) * 1.1f);
                        Mesh[] rmid = MeshLod.Simplify(rip, 22f, rlook), rfar = MeshLod.Simplify(rip, 9f, rlook);
                        for (int b = 0; b < nb; b++) { bucketMesh[3 * nb + b] = rip[b]; bucketMesh[4 * nb + b] = rmid[b]; bucketMesh[5 * nb + b] = rfar[b]; }
                        foreach (Mesh fm in rip) fm.UploadMeshData(true);
                        SwarmPlugin.Log.LogInfo($"Riptail crowd: {rip[0].vertexCount} verts, {nb} frames");
                    }
                    bucketFill = new int[bucketMesh.Length];
                    SwarmPlugin.Log.LogInfo($"Swarm mesh normals repaired: {MeshLod.Fixed}");
                    SwarmPlugin.Log.LogInfo($"Swarm LODs: {all[0].vertexCount} / {mid[0].vertexCount} / {far[0].vertexCount} verts, {all[0].triangles.Length / 3} / {mid[0].triangles.Length / 3} / {far[0].triangles.Length / 3} triangles");
                    foreach (Mesh fm in all) fm.UploadMeshData(true); // the CPU copy was only needed for the simpler models
                    baked = true;
                }
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogError("Skitter mesh load failed: " + ex.Message); }
            ready = true;
            SwarmPlugin.Log.LogInfo(baked ? $"Swarm renderer using {shader.name}, Skitter {run.Length}+{attack.Length} frames, {run[0].vertexCount} verts" : $"Swarm renderer using {shader.name}, placeholder body");
        }

        public static Shader FindLit() => FindShader("Universal Render Pipeline/Lit") ?? FindShader("Universal Render Pipeline/Simple Lit");

        private static Shader FindShader(string name)
        {
            Shader s = Shader.Find(name);
            if (s != null) return s;
            foreach (Shader sh in Resources.FindObjectsOfTypeAll<Shader>())
                if (sh != null && sh.name == name) return sh;
            return null;
        }

        /// <summary>
        /// Matte like the stock vehicles: no sun highlight and no sky reflection. Packed thousands deep, any shine
        /// added up into a white glare across the whole view (Nick 12-28 16:59).
        /// </summary>
        internal static void Matte(Material m)
        {
            m.SetFloat("_Smoothness", 0.06f);
            m.SetFloat("_Glossiness", 0.06f);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_SpecularHighlights", 0f);
            m.SetFloat("_EnvironmentReflections", 0f);
            m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        }

        private static Material MakeMaterial(Shader shader, Color baseColor, Color emission, float smooth)
        {
            var m = new Material(shader) { enableInstancing = true, name = "BloomSwarm" };
            m.SetColor("_BaseColor", baseColor);
            m.SetColor("_Color", baseColor);
            Matte(m);
            if (emission.maxColorComponent > 0f)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            return m;
        }
    }

    /// <summary>
    /// Original placeholder creature built from simple shapes: a low reptile body
    /// with a heavy head, a tail and four legs, about 2.6 m long. Glow mesh holds
    /// the eyes and a row of back spots.
    /// </summary>
    internal static class CreatureMesh
    {
        public static Mesh BuildBody()
        {
            var b = new Builder();
            b.Ellipsoid(new Vector3(0f, 0.62f, 0f), new Vector3(0.30f, 0.26f, 0.68f), 10, 7);        // torso
            b.Ellipsoid(new Vector3(0f, 0.70f, 0.72f), new Vector3(0.19f, 0.17f, 0.30f), 8, 6);      // head
            b.Ellipsoid(new Vector3(0f, 0.58f, 0.86f), new Vector3(0.15f, 0.08f, 0.26f), 8, 5);      // jaw
            b.Ellipsoid(new Vector3(0f, 0.60f, -0.78f), new Vector3(0.14f, 0.12f, 0.42f), 8, 5);     // tail root
            b.Ellipsoid(new Vector3(0f, 0.56f, -1.32f), new Vector3(0.07f, 0.06f, 0.34f), 6, 4);     // tail tip
            b.Ellipsoid(new Vector3(0f, 0.86f, -0.05f), new Vector3(0.06f, 0.10f, 0.50f), 6, 4);     // back ridge
            foreach (float side in new[] { -1f, 1f })
            {
                b.Limb(new Vector3(0.24f * side, 0.58f, 0.40f), new Vector3(0.36f * side, 0f, 0.52f), 0.07f);
                b.Limb(new Vector3(0.24f * side, 0.56f, -0.38f), new Vector3(0.38f * side, 0f, -0.50f), 0.08f);
            }
            return b.ToMesh("BloomSkitterPlaceholder");
        }

        public static Mesh BuildGlow()
        {
            var b = new Builder();
            foreach (float side in new[] { -1f, 1f })
                b.Ellipsoid(new Vector3(0.12f * side, 0.78f, 0.90f), new Vector3(0.035f, 0.035f, 0.035f), 6, 4);
            for (int k = 0; k < 4; k++)
                b.Ellipsoid(new Vector3(0f, 0.93f, 0.25f - k * 0.22f), new Vector3(0.035f, 0.03f, 0.05f), 5, 3);
            return b.ToMesh("BloomSkitterGlow");
        }

        private sealed class Builder
        {
            private readonly List<Vector3> v = new List<Vector3>();
            private readonly List<int> t = new List<int>();

            public void Ellipsoid(Vector3 c, Vector3 r, int seg, int rings)
            {
                int start = v.Count;
                for (int y = 0; y <= rings; y++)
                {
                    float a = Mathf.PI * y / rings;
                    for (int x = 0; x <= seg; x++)
                    {
                        float b = 2f * Mathf.PI * x / seg;
                        v.Add(c + new Vector3(Mathf.Sin(a) * Mathf.Cos(b) * r.x, Mathf.Cos(a) * r.y, Mathf.Sin(a) * Mathf.Sin(b) * r.z));
                    }
                }
                for (int y = 0; y < rings; y++)
                {
                    for (int x = 0; x < seg; x++)
                    {
                        int i0 = start + y * (seg + 1) + x, i1 = i0 + 1, i2 = i0 + seg + 1, i3 = i2 + 1;
                        t.Add(i0); t.Add(i1); t.Add(i2);
                        t.Add(i1); t.Add(i3); t.Add(i2);
                    }
                }
            }

            /// <summary>A tapered four-sided leg from hip to foot.</summary>
            public void Limb(Vector3 hip, Vector3 foot, float w)
            {
                Vector3 knee = Vector3.Lerp(hip, foot, 0.5f) + new Vector3(Mathf.Sign(foot.x) * 0.10f, 0.08f, 0f);
                Segment(hip, knee, w);
                Segment(knee, foot, w * 0.7f);
            }

            private void Segment(Vector3 a, Vector3 b, float w)
            {
                Vector3 dir = (b - a).normalized;
                Vector3 side = Vector3.Cross(dir, Vector3.forward);
                if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
                side = side.normalized;
                Vector3 up = Vector3.Cross(side, dir).normalized;
                int s = v.Count;
                Vector3[] ring = { side + up, -side + up, -side - up, side - up };
                foreach (Vector3 o in ring) v.Add(a + o * w);
                foreach (Vector3 o in ring) v.Add(b + o * w * 0.8f);
                for (int k = 0; k < 4; k++)
                {
                    int k1 = (k + 1) % 4;
                    t.Add(s + k); t.Add(s + 4 + k); t.Add(s + k1);
                    t.Add(s + k1); t.Add(s + 4 + k); t.Add(s + 4 + k1);
                }
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(v);
                m.SetTriangles(t, 0);
                m.RecalculateNormals();
                m.RecalculateBounds();
                m.UploadMeshData(true);
                return m;
            }
        }
    }
}
