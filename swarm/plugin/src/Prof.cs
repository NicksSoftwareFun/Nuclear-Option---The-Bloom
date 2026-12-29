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
        // Unity frame timing counters (ns): main thread work without waits, render thread work, GPU, total.
        private static ProfilerRecorder recCpuMain, recCpuRender, recGpu, recCpuTotal;
        private static double ftMain, ftRender, ftGpu, ftTotal; private static int ftFrames;
        private static ProfilerRecorder recMain, recGcAlloc, recDraws, recBatches, recTris, recSetPass, recGcUsed;
        private static long sumMain, sumGc, sumDraws, sumBatches, sumTris, sumSetPass, maxMain;

        // The game's own phase timers (PlayerLoopPerformanceTracker), summed per frame.
        private static bool phaseHooked;
        private static double phUpdate, phFixed, phLate, phRecv, phSend; private static int phFrames;
        private static void OnPhases(NuclearOption.Debugging.FrameTiming t)
        {
            phUpdate += t.UpdateTime; phFixed += t.FixedUpdateTime; phLate += t.LateUpdateTime; phRecv += t.ReceiveTime; phSend += t.SendTime; phFrames++;
        }

        private static object pcLoggedFor;
        private static void LogPc()
        {
            object mission = MissionManager.CurrentMission;
            if (ReferenceEquals(mission, pcLoggedFor)) return;
            pcLoggedFor = mission;
            try
            {
                SwarmPlugin.Log.LogInfo($"PC: cpu={UnityEngine.SystemInfo.processorType} logical={UnityEngine.SystemInfo.processorCount} MHz={UnityEngine.SystemInfo.processorFrequency} ram={UnityEngine.SystemInfo.systemMemorySize}MB gpu={UnityEngine.SystemInfo.graphicsDeviceName} vram={UnityEngine.SystemInfo.graphicsMemorySize}MB screen={UnityEngine.Screen.width}x{UnityEngine.Screen.height} vsync={UnityEngine.QualitySettings.vSyncCount} targetFps={UnityEngine.Application.targetFrameRate} jobWorkers={Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount} swarmWorkers={Par.Workers} workerLimit={Par.Options.MaxDegreeOfParallelism}");
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("PC details: " + ex.Message); }
        }

        private static void StartRecorders()
        {
            recOn = true;
            if (!phaseHooked)
            {
                phaseHooked = true;
                try { NuclearOption.Debugging.PlayerLoopPerformanceTracker.OnFrameFinished += OnPhases; }
                catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Phase timers unavailable: " + ex.Message); }
            }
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
            try
            {
                recCpuMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "CPU Main Thread Frame Time");
                recCpuRender = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "CPU Render Thread Frame Time");
                recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "GPU Frame Time");
                recCpuTotal = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "CPU Total Frame Time");
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Profiler recorders unavailable: " + ex.Message); }
        }

        private static long Last(ProfilerRecorder r) => r.Valid ? r.LastValue : -1;
        private static double Ns(ProfilerRecorder r) => r.Valid && r.LastValue > 0 ? r.LastValue * 1e-6 : 0.0;

        public static long Now => Stopwatch.GetTimestamp();
        /// <summary>Time in the plugin's OnGUI: its own drawing, and waiting there for the background step.</summary>
        public static long GuiTicks, GuiJoinTicks;

        // Fixed steps run before Update; the time from the first one to Update is the whole fixed loop (scripts + physics).
        private static bool inFixed;
        private static long fixedStart, fixedTicks;
        private static int fixedSteps;
        public static void FixedStep() { if (!inFixed) { inFixed = true; fixedStart = Stopwatch.GetTimestamp(); } fixedSteps++; }
        public static void FixedEnd() { if (inFixed) { fixedTicks += Stopwatch.GetTimestamp() - fixedStart; inFixed = false; } }

        private static readonly bool probe = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-bloomprobe") >= 0;

        private static string Census()
        {
            if (!probe) return "";
            int ac = 0, acDis = 0, acCar = 0, acBloom = 0, units = 0, unitsDis = 0;
            try
            {
                foreach (Unit u in UnitRegistry.allUnits)
                {
                    if (u == null) continue;
                    units++; if (u.disabled) unitsDis++;
                    if (!(u is Aircraft)) continue;
                    ac++;
                    if (u.disabled) acDis++;
                    if (Carriers.Is(u)) acCar++;
                    else if (u.definition != null && u.definition.jsonKey != null && u.definition.jsonKey.StartsWith("Bloom_")) acBloom++;
                }
            }
            catch { }
            int rb = 0, rbAwake = 0, rbKin = 0;
            try
            {
                foreach (UnityEngine.Rigidbody r in UnityEngine.Object.FindObjectsByType<UnityEngine.Rigidbody>(UnityEngine.FindObjectsSortMode.None))
                {
                    rb++;
                    if (r.isKinematic) rbKin++;
                    else if (!r.IsSleeping()) rbAwake++;
                }
            }
            catch { }
            int allAc = 0;
            try { allAc = UnityEngine.Object.FindObjectsByType<Aircraft>(UnityEngine.FindObjectsSortMode.None).Length; } catch { }
            return $" | census: units={units} (disabled {unitsDis}) aircraft={ac} (disabled {acDis}, carriers {acCar}, bloom {acBloom}) aircraftObjects={allAc} rigidbodies={rb} awake={rbAwake} kinematic={rbKin}";
        }
        public static void Add(int part, long start) { ticks[part] += Stopwatch.GetTimestamp() - start; calls[part]++; }

        public static void Frame(float unscaledDt, float now)
        {
            if (!recOn) StartRecorders();
            LogPc();
            frames++;
            frameMsSum += unscaledDt * 1000.0;
            ftMain += Ns(recCpuMain); ftRender += Ns(recCpuRender); ftGpu += Ns(recGpu); ftTotal += Ns(recCpuTotal); ftFrames++;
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
            sb.Append($" | fixed: steps/frame={fixedSteps / (float)frames:0.00} loop={fixedTicks * 1000.0 / Stopwatch.Frequency / frames:0.0}ms dt={UnityEngine.Time.fixedDeltaTime * 1000f:0.0}ms");
            fixedSteps = 0; fixedTicks = 0;
            sb.Append(Census());
            GameTimers.Append(sb, frames);
            // New fields go at the end of the line (comparison scripts read the fields before).
            if (phFrames > 0)
                sb.Append($" | phases: update={phUpdate / phFrames:0.0}ms fixed={phFixed / phFrames:0.0}ms late={phLate / phFrames:0.0}ms receive={phRecv / phFrames:0.00}ms send={phSend / phFrames:0.00}ms");
            else sb.Append(" | phases: none");
            phUpdate = phFixed = phLate = phRecv = phSend = 0; phFrames = 0;
            sb.Append($" speed={UnityEngine.Time.timeScale:0.##} guardLimit={(FrameGuard.Limit == int.MaxValue ? -1 : FrameGuard.Limit)} minFps={(Settings.MinFps != null ? Settings.MinFps.Value : 0f):0}");
            sb.Append($" asyncStep={(Settings.AsyncCrowdStep != null && Settings.AsyncCrowdStep.Value ? "on" : "off")} stepBg={Swarm.AsyncStepMs:0.0}ms stepWait={Swarm.AsyncWaitMs:0.00}ms");
            int ff = System.Math.Max(1, ftFrames);
            sb.Append($" | cpu: main={ftMain / ff:0.0}ms render={ftRender / ff:0.0}ms gpu={ftGpu / ff:0.0}ms total={ftTotal / ff:0.0}ms");
            ftMain = ftRender = ftGpu = ftTotal = 0; ftFrames = 0;
            var pp = TheBloom.Swarm.Director.PackParts;
            sb.Append($" | packParts: main={pp[0] * 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames):0.00} march={pp[1] * 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames):0.00} carriers={pp[2] * 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames):0.00}");
            pp[0] = pp[1] = pp[2] = 0;
            sb.Append($" | ground: cache={(Settings.GroundCache != null && Settings.GroundCache.Value ? "on" : "off")} tiles={GroundGrid.TileCount} rays={GroundGrid.RaysCast / (float)System.Math.Max(1, frames):0} sampleBg={GroundGrid.SampleTicks * 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames):0.00}");
            GroundGrid.RaysCast = 0; GroundGrid.SampleTicks = 0;
            sb.Append($" | draw: bg={SwarmRenderer.PreparedBg} inline={SwarmRenderer.PreparedInline} fillBg={SwarmRenderer.FillBgTicks * 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames):0.00}");
            SwarmRenderer.PreparedBg = 0; SwarmRenderer.PreparedInline = 0; SwarmRenderer.FillBgTicks = 0;
            sb.Append($" packsBg={TheBloom.Swarm.Director.PackBgTicks * 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames):0.00}");
            TheBloom.Swarm.Director.PackBgTicks = 0;
            sb.Append($" creepBg={CreepRenderer.BuildBgTicks * 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames):0.00}");
            CreepRenderer.BuildBgTicks = 0;
            sb.Append($" scatterBg={TheBloom.Swarm.Scatter.RebuildBgTicks * 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames):0.00}");
            TheBloom.Swarm.Scatter.RebuildBgTicks = 0;
            {
                double f = 1000.0 / Stopwatch.Frequency / System.Math.Max(1, frames);
                sb.Append($" | hud: gui={GuiTicks * f:0.00} guiJoin={GuiJoinTicks * f:0.00} outlines={HudOutlines.DrawTicks * f:0.00} lines={HudOutlines.LinesDrawn / System.Math.Max(1, frames)}");
                GuiTicks = GuiJoinTicks = 0; HudOutlines.DrawTicks = 0; HudOutlines.LinesDrawn = 0;
            }
            sb.Append($" | kills: bullets={Swarm.KilledByBullets} blast={Swarm.KilledByBlast} gas={Swarm.KilledByGas} fall={Swarm.KilledByFall} crush={Swarm.KilledByCrush} flood={Swarm.KilledByFlood} blocked={Swarm.BulletsBlocked}");
            sb.Append($" | wait: fill={SwarmRenderer.FillWaitMs:0.00} workerLimit={Par.Options.MaxDegreeOfParallelism} yield={(Par.LowPriority ? 1 : 0)} shadowProxy={(Settings.CrowdShadowProxy != null && Settings.CrowdShadowProxy.Value ? 1 : 0)} stepStartMax={Swarm.StartDelayMax:0.0}");
            Swarm.StartDelayMax = 0f;
            gcAtLog = gcs;
            SwarmPlugin.Log.LogInfo(sb.ToString());
            frames = 0; frameMsSum = 0;
            sumMain = sumGc = sumDraws = sumBatches = sumTris = sumSetPass = maxMain = 0;
        }
    }
}
