using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Keeps the frame time out of the range where the game runs in slow motion. Past about 100 ms a frame
    /// Unity stops catching up its fixed physics steps, so game time falls behind real time. Nick will not
    /// accept slow motion (12-28), so the creature cap follows the frame time: no new creatures when frames
    /// pass TargetMs, and crowd creatures furthest from the player (unseen) are quietly retired when frames pass HardMs.
    /// </summary>
    public static class FrameGuard
    {
        // From the minimum frame rate in the Bloom menu (default 30): spawns pause below it, the cap regrows above
        // 0.93x of it, and unseen far creatures are retired below two thirds of it. With an FPS limit or vsync near
        // the setting, both thresholds sit just above the limiter's frame time, or the cap could only ever fall.
        public static float TargetMs => Mathf.Max(1000f / MinFps, LimiterMs * 1.08f);
        public static float RelaxMs => Mathf.Max(0.93f * 1000f / MinFps, LimiterMs * 1.03f);
        public static float HardMs => Mathf.Max(1000f / (MinFps * 0.667f), LimiterMs * 1.5f);
        private static float MinFps => Settings.MinFps != null ? Mathf.Clamp(Settings.MinFps.Value, 10f, 120f) : 30f;
        /// <summary>Frame time the game's FPS limit or vsync holds frames to, 0 if none.</summary>
        public static float LimiterMs
        {
            get
            {
                if (Application.targetFrameRate > 0) return 1000f / Application.targetFrameRate;
                if (QualitySettings.vSyncCount > 0)
                {
                    float hz = (float)Screen.currentResolution.refreshRateRatio.value;
                    if (hz > 1f) return 1000f * QualitySettings.vSyncCount / hz;
                }
                return 0f;
            }
        }
        /// <summary>Frames this slow hold spawns whatever the cause: the game runs in slow motion near 100 ms.</summary>
        private const float SlowMotionMs = 80f;

        /// <summary>Highest number alive the frame time allows right now.</summary>
        public static int Limit = int.MaxValue;
        public static int Retired;
        private static float avgMs, nextCheck;

        /// <summary>Real seconds the game clock fell behind (slow motion), and the longest frame, since the last report.</summary>
        public static float LostSeconds, MaxFrameMs;
        public static int MaxFrameGc;
        private static int gcSeen;

        public static void Tick()
        {
            // While recording, game time is locked to the film rate, so frame times say nothing about slow motion.
            if (Recorder.Recording) return;
            float dt = Time.unscaledDeltaTime * 1000f;
            if (Time.timeScale == 1f) LostSeconds += Mathf.Max(0f, Time.unscaledDeltaTime - Time.deltaTime);
            int gc = System.GC.CollectionCount(0);
            if (dt > MaxFrameMs) { MaxFrameMs = dt; MaxFrameGc = gc - gcSeen; }
            gcSeen = gc;
            // Fast forward and pause say nothing about what the player sees: 4x runs 240 physics steps a second and
            // held the cap at 6,149 of 20,200 in one session. Loading frames (2-3 s) dropped the cap to 2,000 at start.
            if (Time.timeScale != 1f || dt > 1000f) return;
            // Only in a running mission, and not in the first seconds after a level loads (the game's own frame
            // tracker skips the same window). Menu and loading hitches used to drop the cap before the first wave.
            if (!Director.InMission || !MissionManager.IsRunning || Time.timeSinceLevelLoad < 5f) return;
            avgMs = avgMs <= 0f ? dt : Mathf.Lerp(avgMs, dt, 0.03f);
            float now = Time.unscaledTime;
            if (now < nextCheck) return;
            nextCheck = now + 1f;
            int alive = Swarm.AliveCount;
            int baseCap = Settings.BaseCap;
            // The swarm's part of the frame. Creep and scatter are left out, so this reads a little low.
            // Work on worker threads runs while the frame is drawn and costs the frame nothing, so only the time the
            // main thread waited for it counts.
            float share = (Director.SimMs + Director.DrawMs + Swarm.AsyncWaitMs) / Mathf.Max(1f, avgMs);
            // Slow because of the swarm (or slow enough for slow motion whatever the cause): hold the cap just
            // under the number alive. A PC where the game alone is slow keeps its creatures.
            if ((avgMs > TargetMs && share > 0.15f) || avgMs > SlowMotionMs)
                Limit = Mathf.Max(2000, Mathf.Min(Limit, alive - Mathf.Max(100, alive / 100)));
            // Fast again, or the swarm is only a small part of the frame: let it grow a little at a time, never far
            // ahead of the number alive, so held waves come in gradually rather than all at once.
            else if ((avgMs < RelaxMs || share < 0.10f) && avgMs < SlowMotionMs && Limit != int.MaxValue)
            {
                int grown = Mathf.Min(Limit + Mathf.Max(300, baseCap / 100), Mathf.Max(Limit, alive) + Mathf.Max(1000, baseCap / 40));
                Limit = grown >= baseCap ? int.MaxValue : grown;
            }
            if (Settings.FrameGuardOn != null && !Settings.FrameGuardOn.Value) return;
            // Retire gently: a few hundred a second, only while frames stay this slow (stress80k13 lost half the
            // swarm at 2% a second).
            // Only when the swarm is a real part of the frame: in takeover4c a slow game retired 17,056 creatures
            // with the swarm at 7% of the frame, and frames stayed just as slow.
            if (avgMs > HardMs && alive > Limit && share > 0.15f) Retire(Mathf.Min(alive - Limit, Mathf.Max(100, alive / 200)));
        }

        // Removes crowd creatures (the weakest ground Bloom) furthest from the player first, skipping any a camera
        // drew in the last second (Nick 12-28). Distances go into 64 bands; the furthest bands are emptied first.
        private static readonly int[] band = new int[Swarm.Capacity];
        private static readonly int[] bandCount = new int[64];
        private static void Retire(int n)
        {
            int hw = Swarm.HighWater;
            if (hw == 0 || n <= 0) return;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            Camera cam = csm != null ? csm.mainCamera : Camera.main;
            Vector3 cg = cam != null ? cam.transform.position - Datum.originPosition : Swarm.Pos[0];
            int recent = Par.Frame - 60;
            float maxD2 = 1f;
            for (int i = 0; i < hw; i++)
            {
                if (Swarm.State[i] != CreatureState.Moving) continue;
                float dx = Swarm.Pos[i].x - cg.x, dz = Swarm.Pos[i].z - cg.z;
                float d2 = dx * dx + dz * dz;
                if (d2 > maxD2) maxD2 = d2;
            }
            float maxD = Mathf.Sqrt(maxD2);
            System.Array.Clear(bandCount, 0, 64);
            for (int i = 0; i < hw; i++)
            {
                band[i] = -1;
                if (Swarm.State[i] != CreatureState.Moving || SwarmRenderer.SeenFrame[i] > recent) continue;
                float dx = Swarm.Pos[i].x - cg.x, dz = Swarm.Pos[i].z - cg.z;
                int b = Mathf.Min(63, (int)(Mathf.Sqrt(dx * dx + dz * dz) / maxD * 64f));
                band[i] = b;
                bandCount[b]++;
            }
            // Lowest band that still has to go, given how many are needed.
            int cut = 63, have = 0;
            while (cut > 0 && have + bandCount[cut] < n) { have += bandCount[cut]; cut--; }
            int fromCut = n - have;
            for (int i = 0; i < hw && n > 0; i++)
            {
                if (band[i] < cut) continue;
                if (band[i] == cut) { if (fromCut <= 0) continue; fromCut--; }
                Swarm.Retire(i);
                Retired++;
                n--;
            }
        }

        /// <summary>Mission start and end: nothing carries over from the menu, loading or the last mission.</summary>
        public static void Reset() { Limit = int.MaxValue; avgMs = 0f; Retired = 0; nextCheck = Time.unscaledTime + 10f; }
    }
}
