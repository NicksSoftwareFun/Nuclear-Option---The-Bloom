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
        public static float RenderMs;
        public static string ShaderName = "none";

        // Baked Skitter clips (LOD1 mesh): run while moving, attack while clawing.
        private static Mesh[] run, attack, flail, emerge, strafe, idle;
        public static bool HasEmergeClip => emerge != null;
        private static Material skin;
        private static bool baked;
        public const float ModelScale = 0.42f * Swarm.SizeScale;
        private static Matrix4x4[][] buckets;
        private static int[] bucketCount;
        // Legs follow how far each creature really moved since the last frame. Pushed along by the crowd
        // its sim velocity can be near zero, which left it gliding with still legs (Nick 12-27, seen in the targeting view).
        private static readonly Vector3[] lastPos = new Vector3[Swarm.Capacity];
        private static readonly float[] legSpeed = new float[Swarm.Capacity], legPhase = new float[Swarm.Capacity];
        private static readonly Vector3[] camPts = new Vector3[4];

        public static void Draw()
        {
            if (Swarm.HighWater == 0 || (Swarm.AliveCount == 0 && Swarm.CorpseCount == 0)) return;
            if (!triedSetup) Setup();
            if (!ready) return;
            if (!baked) { DrawPlaceholder(); return; }

            watch.Reset();
            watch.Start();
            Vector3 origin = Datum.originPosition;
            Camera cam = Camera.main;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm != null && csm.mainCamera != null) cam = csm.mainCamera;
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            float maxDistSq = Settings.CrowdDrawDistance.Value * Settings.CrowdDrawDistance.Value;
            // Also draw around any other camera that is on, such as the targeting camera looking at a far pack.
            int ncam = 0;
            if (cam != null) camPts[ncam++] = camPos;
            foreach (Camera c in Camera.allCameras)
                if (ncam < camPts.Length && c != cam && (c.transform.position - camPos).sqrMagnitude > 1f) camPts[ncam++] = c.transform.position;
            float now = Time.time, dt = Mathf.Max(Time.deltaTime, 0.0001f);
            int nr = run.Length, na = attack.Length, nfl = flail != null ? flail.Length : 0, nem = emerge != null ? emerge.Length : 0, nst = strafe != null ? strafe.Length : 0, nid = idle != null ? idle.Length : 0;
            for (int b = 0; b < bucketCount.Length; b++) bucketCount[b] = 0;
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
            Vector3 scale = Vector3.one * ModelScale;

            for (int i = 0; i < Swarm.HighWater; i++)
            {
                CreatureState s = Swarm.State[i];
                if (s == CreatureState.Free) continue;
                Vector3 p = Swarm.Pos[i] + origin;
                Vector3 mv = Swarm.Pos[i] - lastPos[i];
                lastPos[i] = Swarm.Pos[i];
                float moved = Mathf.Sqrt(mv.x * mv.x + mv.z * mv.z) / dt;
                if (moved > 40f) moved = legSpeed[i]; // respawned or teleported
                legSpeed[i] = Mathf.Lerp(legSpeed[i], moved, Mathf.Clamp01(8f * dt));
                legPhase[i] += legSpeed[i] * 1.9f / Swarm.SizeScale * dt;
                if (ncam > 0)
                {
                    bool near = false;
                    for (int k = 0; k < ncam && !near; k++) near = (p - camPts[k]).sqrMagnitude <= maxDistSq;
                    if (!near) continue;
                }
                // A fixed per-creature twist so a halted crowd doesn't all face exactly the same way.
                float yaw = Swarm.Yaw[i] + ((((uint)i * 2246822519u) >> 22) / 1023f - 0.5f) * (Swarm.Vel[i].sqrMagnitude < 2.25f ? 140f : 8f);
                uint hz = (uint)i * 2654435761u;
                float sz = 0.9f + ((hz >> 9) & 255) / 255f * 0.22f; // each creature a slightly different size
                float ph = Swarm.Phase[i];
                int bk;
                Quaternion rot;
                switch (s)
                {
                    case CreatureState.Clinging:
                    {
                        int f = Mathf.FloorToInt(ph * 1.667f) % na; if (f < 0) f += na;
                        bk = nr + f;
                        rot = Quaternion.Euler(0f, yaw, 0f);
                        break;
                    }
                    case CreatureState.Airborne:
                    {
                        // Thrown or falling: tumble, and flail with the attack cycle played fast while alive.
                        Vector3 tb = Swarm.Tumble[i];
                        if (Swarm.AirDead[i]) bk = nr + na / 2;
                        else if (nfl > 0) { int f = Mathf.FloorToInt(ph * 2.2f) % nfl; if (f < 0) f += nfl; bk = nr + na + f; }
                        else { int f = Mathf.FloorToInt(ph * 4f) % na; if (f < 0) f += na; bk = nr + f; }
                        rot = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(tb.x, tb.y, tb.z);
                        break;
                    }
                    case CreatureState.Corpse:
                    {
                        float age = now - Swarm.DeathTime[i];
                        p.y += -Mathf.Clamp01((age - 15f) / 10f) * 1.2f;
                        bk = nr + na / 2;
                        rot = Quaternion.Euler(0f, yaw, 80f + (i % 3) * 5f);
                        p.y += 0.35f;
                        break;
                    }
                    default:
                    {
                        Vector3 v = Swarm.Vel[i];
                        float vs = Mathf.Max(Mathf.Sqrt(v.x * v.x + v.z * v.z), legSpeed[i]);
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
                            float t01 = Swarm.Tunnel01(i);
                            if (t01 < 0f) continue; // still waiting inside the warren
                            if (t01 < 1f) { int fr2 = Mathf.FloorToInt(ph * 3.5f) % nr; if (fr2 < 0) fr2 += nr; bk = fr2; }
                        }
                        float e01 = Swarm.Emerge01(i);
                        // Digging out: nose up, clawing (attack cycle), levelling off as it climbs out.
                        if (e01 < 1f && nem > 0) { bk = nr + na + nfl + Mathf.Min(nem - 1, Mathf.FloorToInt(e01 * nem)); rot = Quaternion.Euler(0f, yaw, 0f); }
                        else if (e01 < 1f) { int fa = Mathf.FloorToInt(ph * 3f) % na; if (fa < 0) fa += na; bk = nr + fa; rot = Quaternion.Euler(-55f * (1f - e01), yaw, 0f); }
                        else rot = Quaternion.Euler(0f, yaw, 0f);
                        // Sidestepping in a fight: facing the target while moving sideways.
                        if (e01 >= 1f && nst >= 2 && Swarm.StrafeUntil[i] > now && spd > 1.5f)
                        {
                            float yr = yaw * Mathf.Deg2Rad;
                            float lat = v.x * Mathf.Cos(yr) - v.z * Mathf.Sin(yr); // + = to the creature's right
                            int half = nst / 2;
                            if (lat * lat > spd * 0.3f) {
                            float rate = half * Mathf.Abs(lat) / (1.5721f * Swarm.SizeScale);
                            int fs = Mathf.FloorToInt(now * rate + i * 0.37f) % half;
                            bk = nr + na + nfl + nem + (lat >= 0f ? half : 0) + fs;
                            }
                        }
                        break;
                    }
                }
                buckets[bk][bucketCount[bk]++] = Matrix4x4.TRS(p, rot, scale * sz);
                mn = Vector3.Min(mn, p);
                mx = Vector3.Max(mx, p);
            }

            var bounds = new Bounds((mn + mx) * 0.5f, (mx - mn) + new Vector3(8f, 8f, 8f));
            var rp = new RenderParams(skin) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
            for (int b = 0; b < bucketCount.Length; b++)
            {
                int c = bucketCount[b];
                if (c == 0) continue;
                Mesh mesh = b < nr ? run[b] : b < nr + na ? attack[b - nr] : b < nr + na + nfl ? flail[b - nr - na] : b < nr + na + nfl + nem ? emerge[b - nr - na - nfl] : b < nr + na + nfl + nem + nst ? strafe[b - nr - na - nfl - nem] : idle[b - nr - na - nfl - nem - nst];
                for (int st = 0; st < c; st += Batch)
                {
                    int n = Mathf.Min(Batch, c - st);
                    System.Array.Copy(buckets[b], st, chunk, 0, n);
                    Graphics.RenderMeshInstanced(rp, mesh, 0, chunk, n, 0);
                }
            }
            watch.Stop();
            RenderMs = Mathf.Lerp(RenderMs, (float)watch.Elapsed.TotalMilliseconds, 0.05f);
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
                run = FlockRenderer.LoadFrames("skitter_run.bin.gz");
                attack = FlockRenderer.LoadFrames("skitter_attack.bin.gz");
                flail = FlockRenderer.LoadFrames("skitter_flail.bin.gz");
                emerge = FlockRenderer.LoadFrames("skitter_emerge.bin.gz");
                strafe = FlockRenderer.LoadFrames("skitter_strafe.bin.gz");
                if (flail == null) emerge = null; // bucket layout assumes flail frames come first
                if (flail == null || emerge == null) strafe = null;
                idle = strafe != null ? FlockRenderer.LoadFrames("skitter_idle.bin.gz") : null;
                if (run != null && attack != null)
                {
                    skin = new Material(shader) { enableInstancing = true, name = "BloomSkitter" };
                    skin.SetColor("_BaseColor", Color.white);
                    Texture2D albedo = FlockRenderer.LoadTex("Skitter_albedo.png", false);
                    Texture2D glowTex = FlockRenderer.LoadTex("Skitter_glow.png", false);
                    if (albedo != null) { skin.SetTexture("_BaseMap", albedo); skin.SetTexture("_MainTex", albedo); }
                    skin.SetFloat("_Smoothness", 0.4f);
                    skin.SetFloat("_Metallic", 0f);
                    if (glowTex != null)
                    {
                        skin.EnableKeyword("_EMISSION");
                        skin.SetTexture("_EmissionMap", glowTex);
                        skin.SetColor("_EmissionColor", new Color(1f, 0.6f, 0.2f) * 2.5f);
                        skin.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    }
                    int nb = run.Length + attack.Length + (flail != null ? flail.Length : 0) + (emerge != null ? emerge.Length : 0) + (strafe != null ? strafe.Length : 0) + (idle != null ? idle.Length : 0);
                    buckets = new Matrix4x4[nb][];
                    for (int b = 0; b < nb; b++) buckets[b] = new Matrix4x4[Swarm.Capacity];
                    bucketCount = new int[nb];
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

        private static Material MakeMaterial(Shader shader, Color baseColor, Color emission, float smooth)
        {
            var m = new Material(shader) { enableInstancing = true, name = "BloomSwarm" };
            m.SetColor("_BaseColor", baseColor);
            m.SetColor("_Color", baseColor);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", 0f);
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
