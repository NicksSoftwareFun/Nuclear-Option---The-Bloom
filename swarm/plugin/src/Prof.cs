using System.Diagnostics;

namespace TheBloom.Swarm
{
    /// <summary>Main-thread time per part of the plugin, averaged per frame and logged every 10 s.</summary>
    internal static class Prof
    {
        public static readonly string[] Names = { "director", "waves", "creep", "creepDraw", "scatter", "fxHive", "crowdDraw", "flockDraw", "scatterDraw", "bullets", "blasts", "aim", "other" };
        public const int Director = 0, Waves = 1, Creep = 2, CreepDraw = 3, Scatter = 4, Misc = 5, CrowdDraw = 6, FlockDraw = 7, ScatterDraw = 8, Bullets = 9, Blasts = 10, Aim = 11, Other = 12;
        private static readonly long[] ticks = new long[Names.Length];
        private static readonly int[] calls = new int[Names.Length];
        private static int frames;
        private static double frameMsSum;
        private static float nextLog;

        public static long Now => Stopwatch.GetTimestamp();
        public static void Add(int part, long start) { ticks[part] += Stopwatch.GetTimestamp() - start; calls[part]++; }

        public static void Frame(float unscaledDt, float now)
        {
            frames++;
            frameMsSum += unscaledDt * 1000.0;
            if (now < nextLog) return;
            nextLog = now + 10f;
            if (frames == 0) return;
            var sb = new System.Text.StringBuilder("PROFILE per frame:");
            double ours = 0;
            for (int k = 0; k < Names.Length; k++)
            {
                double ms = ticks[k] * 1000.0 / Stopwatch.Frequency / frames;
                ours += ms;
                if (ms >= 0.05 || calls[k] > 0) sb.Append($" {Names[k]}={ms:0.00}ms/{calls[k] / (float)frames:0.#}");
                ticks[k] = 0; calls[k] = 0;
            }
            double frame = frameMsSum / frames;
            int units = 0;
            try { foreach (var u in UnitRegistry.allUnits) units++; } catch { }
            sb.Append($" | bloom total={ours:0.0}ms frame={frame:0.0}ms rest(game+gpu)={frame - ours:0.0}ms units={units} carriers={Carriers.Count} alive={Swarm.AliveCount}");
            SwarmPlugin.Log.LogInfo(sb.ToString());
            frames = 0; frameMsSum = 0;
        }
    }
}
