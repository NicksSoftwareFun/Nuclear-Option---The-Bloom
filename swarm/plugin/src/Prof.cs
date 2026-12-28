using System.Diagnostics;
using Unity.Profiling;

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
        private static int gcAtLog = -1;
        private static bool recOn;
        private static ProfilerRecorder recMain, recGcAlloc, recDraws, recBatches, recTris, recSetPass, recGcUsed;
        private static long sumMain, sumGc, sumDraws, sumBatches, sumTris, sumSetPass, maxMain;

        private static void StartRecorders()
        {
            recOn = true;
            try
            {
                recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 15);
                recGcAlloc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
                recGcUsed = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Used Memory");
                recDraws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
                recBatches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
                recTris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
                recSetPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Profiler recorders unavailable: " + ex.Message); }
        }

        private static long Last(ProfilerRecorder r) => r.Valid ? r.LastValue : -1;

        public static long Now => Stopwatch.GetTimestamp();
        public static void Add(int part, long start) { ticks[part] += Stopwatch.GetTimestamp() - start; calls[part]++; }

        public static void Frame(float unscaledDt, float now)
        {
            if (!recOn) StartRecorders();
            frames++;
            frameMsSum += unscaledDt * 1000.0;
            long mt = Last(recMain);
            sumMain += mt; if (mt > maxMain) maxMain = mt;
            sumGc += Last(recGcAlloc); sumDraws += Last(recDraws); sumBatches += Last(recBatches); sumTris += Last(recTris); sumSetPass += Last(recSetPass);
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
            int gcs = System.GC.CollectionCount(0);
            sb.Append($" | engine: mainThread={sumMain / 1e6 / frames:0.0}ms (max {maxMain / 1e6:0}) gcAlloc/frame={sumGc / 1024.0 / frames:0}KB gcUsed={Last(recGcUsed) / 1048576.0:0}MB collections/10s={(gcAtLog < 0 ? 0 : gcs - gcAtLog)} draws={sumDraws / frames} batches={sumBatches / frames} setpass={sumSetPass / frames} tris={sumTris / frames / 1000}k");
            sb.Append($" fx particles={BloomFx.LiveParticles()} creepChunks full/mid/far={CreepRenderer.ChunksFull}/{CreepRenderer.ChunksMid}/{CreepRenderer.ChunksFar} cells={(global::TheBloom.Swarm.Creep.CellCount)} scatter={(global::TheBloom.Swarm.Scatter.Pieces)}");
            {
                string[] sn = { "steer", "hash", "separate", "footprints", "move", "followups", "hash2" };
                sb.Append(" | step parts:");
                for (int q = 0; q < sn.Length; q++) { sb.Append($" {sn[q]}={Swarm.StepParts[q] * 1000.0 / Stopwatch.Frequency / frames:0.00}"); Swarm.StepParts[q] = 0; }
                sb.Append($" airborne={Swarm.AirborneCount}");
                string[] dn = { "groundRead", "targets", "think", "packMoves", "step", "airborne", "flocks", "corpses", "groundRays" };
                sb.Append(" | director parts:");
                for (int q = 0; q < dn.Length; q++) { sb.Append($" {dn[q]}={TheBloom.Swarm.Director.Parts[q] * 1000.0 / Stopwatch.Frequency / frames:0.00}"); TheBloom.Swarm.Director.Parts[q] = 0; }
            }
            {
                double f = 1000.0 / Stopwatch.Frequency;
                string[] cn = { "slice", "second", "feed", "vehicles", "hives", "wither", "snapshot" };
                sb.Append(" | creep parts:");
                for (int q = 0; q < cn.Length; q++) { sb.Append($" {cn[q]}={TheBloom.Swarm.Creep.Parts[q] * f / frames:0.00}"); TheBloom.Swarm.Creep.Parts[q] = 0; }
                sb.Append($" secondMax={TheBloom.Swarm.Creep.SecondMax * f:0.0} scan={CreepRenderer.ScanTicks * f / frames:0.00} scanMax={CreepRenderer.ScanMax * f:0.0}");
                TheBloom.Swarm.Creep.SecondMax = 0; CreepRenderer.ScanTicks = 0; CreepRenderer.ScanMax = 0;
            }
            sb.Append($" | guided: missiles={GuidedAim.Missiles} bombs={GuidedAim.Bombs} laserKills={GuidedAim.LaserKills}");
            GameTimers.Append(sb, frames);
            gcAtLog = gcs;
            SwarmPlugin.Log.LogInfo(sb.ToString());
            frames = 0; frameMsSum = 0;
            sumMain = sumGc = sumDraws = sumBatches = sumTris = sumSetPass = maxMain = 0;
        }
    }
}
