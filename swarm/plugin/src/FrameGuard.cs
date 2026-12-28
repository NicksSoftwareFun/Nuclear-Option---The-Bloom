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
        public const float HardMs = 85f;     // retire unseen creatures above this, short of 100 ms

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
            avgMs = avgMs <= 0f ? dt : Mathf.Lerp(avgMs, dt, 0.03f);
            float now = Time.unscaledTime;
            if (now < nextCheck) return;
            nextCheck = now + 1f;
            int alive = Swarm.AliveCount;
            int baseCap = Settings.BaseCap;
            // Slow: hold the cap just under the number alive (it then follows losses down, without
            // compounding on itself as the first version did: stress80k11 fell from 52k to the floor).
            if (avgMs > TargetMs)
                Limit = Mathf.Max(2000, Mathf.Min(Limit, alive - Mathf.Max(100, alive / 100)));
            // Fast again: let it grow a little at a time, never far ahead of the number alive, so held
            // waves come in gradually rather than all at once.
            else if (avgMs < RelaxMs && Limit != int.MaxValue)
            {
                int grown = Mathf.Min(Limit + Mathf.Max(300, baseCap / 100), Mathf.Max(Limit, alive) + Mathf.Max(1000, baseCap / 40));
                Limit = grown >= baseCap ? int.MaxValue : grown;
            }
            if (Settings.FrameGuardOn != null && !Settings.FrameGuardOn.Value) return;
            // Retire gently: a few hundred a second, only while frames stay this slow (stress80k13 lost half the
            // swarm at 2% a second).
            if (avgMs > HardMs && alive > Limit) Retire(Mathf.Min(alive - Limit, Mathf.Max(100, alive / 200)));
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
