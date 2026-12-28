using System;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Films a waves run once the swarm is big: launch flag -bloomwavefilm N starts it when N creatures are alive
    /// (or 20 minutes in, whichever comes first) and records about two minutes of shots with Recorder, from a
    /// high overview of the whole swarm down to a low chase beside one pack.
    /// </summary>
    internal static class WaveFilm
    {
        private static readonly int startAt;
        private static readonly bool on;
        private static int stage; // 0 waiting, 1 filming, 2 done
        private static float filmStart, nextLog;
        private static int shot = -1;
        private static Pack focus;
        private static Vector3 eyeVel, lookVel, eyeG, lookG;
        private const float ShotLen = 18f;
        private static readonly string[] Names = { "overview", "orbit", "aerial", "lowchase", "front", "pullback", "overview2" };

        static WaveFilm()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-bloomwavefilm");
            if (i < 0) return;
            on = true;
            startAt = 60000;
            if (i + 1 < args.Length && int.TryParse(args[i + 1], out int n)) startAt = Mathf.Clamp(n, 100, Swarm.MaxAlive);
        }

        public static bool Filming => stage == 1;

        public static void LateTick()
        {
            if (!on || stage == 2) return;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm == null || csm.mainCamera == null) return;
            float now = Time.time;
            if (stage == 0)
            {
                if (Director.Packs.Count == 0) return;
                if (Swarm.AliveCount < startAt && now < 1200f) return;
                stage = 1;
                filmStart = now;
                SwarmPlugin.Log.LogInfo($"WAVEFILM start alive={Swarm.AliveCount} packs={Director.Packs.Count}");
                Recorder.Start();
            }
            float t = now - filmStart;
            int s = (int)(t / ShotLen);
            if (s >= Names.Length)
            {
                Recorder.Stop();
                stage = 2;
                SwarmPlugin.Log.LogInfo($"WAVEFILM DONE {Recorder.Frames} frames in {Recorder.Folder}; alive {Swarm.AliveCount}");
                return;
            }
            bool fresh = false;
            if (s != shot || focus == null || focus.Members.Count == 0 || !Director.Packs.Contains(focus))
            {
                fresh = s != shot;
                shot = s;
                focus = Pick(s);
                if (focus == null) return;
                SwarmPlugin.Log.LogInfo($"WAVEFILM shot {Names[s]} pack size {focus.Members.Count} alive={Swarm.AliveCount}");
            }
            if (now >= nextLog) { nextLog = now + 10f; SwarmPlugin.Log.LogInfo($"WAVEFILM t={t:0} alive={Swarm.AliveCount} frames={Recorder.Frames}"); }

            float st = t - s * ShotLen, u = st / ShotLen;
            Vector3 c = focus.Centroid;
            Vector3 fwd = focus.Heading.sqrMagnitude > 0.01f ? focus.Heading.normalized : Vector3.forward;
            Vector3 side = Vector3.Cross(Vector3.up, fwd);
            Vector3 mass = MassCentre(c, 4000f);
            Vector3 e, look;
            float fov = 50f;
            switch (Names[s])
            {
                case "overview":
                    // Very high over the main body of the swarm, drifting slowly.
                    e = mass - fwd * 1400f + side * 300f * (u - 0.5f) + Vector3.up * 1300f;
                    look = mass + fwd * 300f;
                    fov = 55f;
                    break;
                case "orbit":
                {
                    float a = u * 1.2f;
                    Vector3 r = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    e = c + r * 500f + Vector3.up * 320f;
                    look = c;
                    fov = 50f;
                    break;
                }
                case "aerial":
                    e = c - fwd * 90f + side * 40f + Vector3.up * 70f;
                    look = c + fwd * 60f;
                    fov = 50f;
                    break;
                case "lowchase":
                    e = c - fwd * 40f + side * 14f + Vector3.up * 8f;
                    look = c + fwd * 30f + Vector3.up * 1.5f;
                    fov = 58f;
                    break;
                case "front":
                    // Ahead of the pack, low, as it comes at the camera.
                    e = c + fwd * 70f + side * 12f + Vector3.up * 6f;
                    look = c + Vector3.up * 2f;
                    fov = 55f;
                    break;
                case "pullback":
                {
                    float h = Mathf.Lerp(60f, 2200f, u * u);
                    e = c - fwd * h * 0.8f + Vector3.up * h;
                    look = c + fwd * h * 0.2f;
                    fov = 55f;
                    break;
                }
                default: // overview2: sideways across the whole front
                    e = mass + side * 1800f + Vector3.up * 1100f - fwd * 400f * u;
                    look = mass;
                    fov = 55f;
                    break;
            }

            Vector3 origin = Datum.originPosition;
            // Keep the eye above ground and buildings.
            Vector3 le = e + origin;
            if (Physics.Raycast(le + Vector3.up * 3000f, Vector3.down, out RaycastHit hit, 6000f, 1 << PhysicsLayers.Statics) && le.y < hit.point.y + 4f)
                e.y = hit.point.y - origin.y + 4f;

            if (fresh) { eyeG = e; lookG = look; eyeVel = Vector3.zero; lookVel = Vector3.zero; }
            else
            {
                eyeG = Vector3.SmoothDamp(eyeG, e, ref eyeVel, 0.6f, 99999f, Time.deltaTime);
                lookG = Vector3.SmoothDamp(lookG, look, ref lookVel, 0.4f, 99999f, Time.deltaTime);
            }
            Vector3 eyeL = eyeG + origin;
            csm.mainCamera.transform.SetPositionAndRotation(eyeL, Quaternion.LookRotation((lookG + origin) - eyeL, Vector3.up));
            csm.mainCamera.fieldOfView = fov;
        }

        // Biggest pack for most shots; for the low shots, a big pack that is moving.
        private static Pack Pick(int s)
        {
            Pack best = null;
            float bestScore = -1f;
            foreach (Pack p in Director.Packs)
            {
                if (p.Members.Count == 0) continue;
                float score = p.Members.Count;
                if ((Names[s] == "lowchase" || Names[s] == "front") && p.Heading.sqrMagnitude < 0.01f) score *= 0.2f;
                if (score > bestScore) { bestScore = score; best = p; }
            }
            return best;
        }

        // Member-weighted centre of the packs within range of a point.
        private static Vector3 MassCentre(Vector3 c, float range)
        {
            Vector3 sum = Vector3.zero;
            float w = 0f;
            float r2 = range * range;
            foreach (Pack p in Director.Packs)
            {
                Vector3 d = p.Centroid - c;
                if (d.x * d.x + d.z * d.z > r2) continue;
                sum += p.Centroid * p.Members.Count;
                w += p.Members.Count;
            }
            return w > 0f ? sum / w : c;
        }
    }
}
