using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Keeps the frame time out of the range where the game runs in slow motion. Past about 100 ms a frame
    /// Unity stops catching up its fixed physics steps, so game time falls behind real time. Nick will not
    /// accept slow motion (12-28), so the creature cap follows the frame time: no new creatures when frames
    /// pass TargetMs, and unseen far creatures are quietly retired when frames pass HardMs.
    /// </summary>
    public static class FrameGuard
    {
        public const float TargetMs = 55f;   // about 18 fps: hold spawning above this
        public const float RelaxMs = 42f;    // about 24 fps: let the cap grow back below this
        public const float HardMs = 75f;     // retire unseen creatures above this, well short of 100 ms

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
            float dt = Time.unscaledDeltaTime * 1000f;
            if (Time.timeScale == 1f) LostSeconds += Mathf.Max(0f, Time.unscaledDeltaTime - Time.deltaTime);
            int gc = System.GC.CollectionCount(0);
            if (dt > MaxFrameMs) { MaxFrameMs = dt; MaxFrameGc = gc - gcSeen; }
            gcSeen = gc;
            avgMs = avgMs <= 0f ? dt : Mathf.Lerp(avgMs, dt, 0.03f);
            float now = Time.unscaledTime;
            if (now < nextCheck) return;
            nextCheck = now + 1f;
            int alive = Swarm.AliveCount;
            int baseCap = Settings.BaseCap;
            if (avgMs > TargetMs)
            {
                int lim = Mathf.Min(Limit, alive);
                Limit = Mathf.Max(2000, lim - Mathf.Max(200, lim / 50));
            }
            else if (avgMs < RelaxMs && Limit < baseCap)
            {
                Limit = Limit >= baseCap - baseCap / 50 ? int.MaxValue : Limit + Mathf.Max(500, baseCap / 50);
            }
            if (Settings.FrameGuardOn != null && !Settings.FrameGuardOn.Value) return;
            if (avgMs > HardMs && alive > Limit) Retire(Mathf.Min(alive - Limit, Mathf.Max(300, alive / 50)));
        }

        // Removes far creatures that no camera drew in the last second, without corpses. Starts at a
        // moving point so no single pack takes all the losses.
        private static int cursor;
        private static void Retire(int n)
        {
            int hw = Swarm.HighWater;
            if (hw == 0) return;
            int recent = Par.Frame - 60;
            for (int t = 0; t < hw && n > 0; t++)
            {
                cursor = (cursor + 7919) % hw;
                int i = cursor;
                if (!Swarm.Far[i] || Swarm.State[i] != CreatureState.Moving) continue;
                if (SwarmRenderer.SeenFrame[i] > recent) continue;
                Swarm.Retire(i);
                Retired++;
                n--;
            }
        }

        public static void Reset() { Limit = int.MaxValue; avgMs = 0f; Retired = 0; }
    }
}
