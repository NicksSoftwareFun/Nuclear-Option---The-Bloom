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

        public static void Tick()
        {
            float dt = Time.unscaledDeltaTime * 1000f;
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
            if (avgMs > HardMs && alive > Limit) Retire(Mathf.Min(alive - Limit, Mathf.Max(300, alive / 50)));
        }

        // Removes far, unseen creatures without corpses, from the back of the arrays.
        private static void Retire(int n)
        {
            for (int i = Swarm.HighWater - 1; i >= 0 && n > 0; i--)
            {
                if (!Swarm.Far[i] || Swarm.State[i] != CreatureState.Moving) continue;
                Swarm.Retire(i);
                Retired++;
                n--;
            }
        }

        public static void Reset() { Limit = int.MaxValue; avgMs = 0f; Retired = 0; }
    }
}
