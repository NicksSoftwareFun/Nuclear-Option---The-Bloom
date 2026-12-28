using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;

namespace TheBloom.Swarm
{
    /// <summary>Times a few of the game's own systems (bullets, detection, flight jobs, turrets, guns) for the PROFILE line.</summary>
    [HarmonyPatch]
    internal static class GameTimers
    {
        public static readonly string[] Names = { "bullets", "detectJobs", "targetSearch", "radarSearch", "visualCheck", "flightEarly", "flightLate", "aircraft", "turrets", "guns" };
        public static readonly long[] Ticks = new long[Names.Length];
        public static readonly int[] Calls = new int[Names.Length];
        private static readonly Dictionary<MethodBase, int> slot = new Dictionary<MethodBase, int>();

        private static void Add(List<MethodBase> list, System.Type t, string name, int s)
        {
            MethodInfo m = t == null ? null : AccessTools.DeclaredMethod(t, name);
            if (m == null) { SwarmPlugin.Log.LogWarning($"GameTimers: {t?.Name}.{name} not found"); return; }
            slot[m] = s; list.Add(m);
        }

        // Only in test runs started with -bloomprobe, so players never pay for the timing.
        private static bool Prepare() => System.Environment.GetCommandLineArgs().Contains("-bloomprobe");

        private static IEnumerable<MethodBase> TargetMethods()
        {
            var list = new List<MethodBase>();
            Add(list, typeof(BulletSim), "FixedUpdate", 0);
            Add(list, typeof(BulletSim), "Update", 0);
            Add(list, typeof(global::NuclearOption.Jobs.DetectorManager), "Schedule", 1);
            Add(list, typeof(global::NuclearOption.Jobs.DetectorManager), "FinishJob", 1);
            Add(list, typeof(TargetDetector), "TargetSearch", 2);
            Add(list, typeof(Radar), "TargetSearch", 3);
            Add(list, typeof(TargetDetector), "VisualCheck", 4);
            Add(list, typeof(global::NuclearOption.Jobs.JobManager), "FixedUpdateEarly", 5);
            Add(list, typeof(global::NuclearOption.Jobs.JobManager), "FixedUpdateLate", 6);
            Add(list, typeof(Aircraft), "FixedUpdate", 7);
            Add(list, typeof(Turret), "FixedUpdate", 8);
            Add(list, typeof(Gun), "FixedUpdate", 9);
            Add(list, typeof(Gun), "Update", 9);
            return list;
        }

        private static void Prefix(out long __state) { __state = Stopwatch.GetTimestamp(); }

        private static void Postfix(long __state, MethodBase __originalMethod)
        {
            if (slot.TryGetValue(__originalMethod, out int s)) { Ticks[s] += Stopwatch.GetTimestamp() - __state; Calls[s]++; }
        }

        public static void Append(System.Text.StringBuilder sb, int frames)
        {
            if (frames <= 0 || slot.Count == 0) return;
            sb.Append(" | game parts:");
            for (int k = 0; k < Names.Length; k++)
            {
                sb.Append($" {Names[k]}={Ticks[k] * 1000.0 / Stopwatch.Frequency / frames:0.00}/{Calls[k] / (float)frames:0}");
                Ticks[k] = 0; Calls[k] = 0;
            }
        }
    }
}
