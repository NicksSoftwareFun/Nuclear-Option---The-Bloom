using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Compatibility with the "Aircraft Survivability and Gunnery AI Improvements" mod (AIPilotTuning.dll). Does
    /// nothing unless that mod is loaded. Nick 12-30: get kill counts against the Bloom to parity with stock AI.
    ///
    /// The 12-30 comparison (Bloom 0.1.72, AI mod 1.0.0, three [BLOOM] missions) found three causes in the AI mod's log:
    /// 1. It flew the Bloom's own aircraft (Great Skate, Quillback, flock carriers) as improved pilots: flares, ECM,
    ///    beaming, SAM avoidance, escort jobs. Bloom flyers survived much longer than with stock AI.
    /// 2. It listed Roostback, Reef Spore Colony, Spore Polyp (5 km) and flocks (3 km) as SAMs and fighters, so
    ///    defenders moved release points, broke off runs and dropped targets for 3 minutes.
    /// 3. Its helicopter code threw errors after a Quillback it was flying was disabled.
    ///
    /// The patch, each piece only for Bloom units: the AI mod leaves Bloom aircraft to the stock AI (its own "vanilla"
    /// rule), Bloom units are taken out of its threat list, and its threat reactions skip Bloom shooters. The stock
    /// missile evasion and the AI mod's own evasion against missiles in flight stay as they are. Vanilla units and other
    /// mods are untouched. cfg Compat/ImprovedAIPatch switches it off for A/B runs. Logs "AI-COMPAT:" once a minute.
    /// </summary>
    internal static class ImprovedAICompat
    {
        public static bool Found { get; private set; }

        private static FieldInfo threatUnit;
        private static readonly Dictionary<UnitDefinition, bool> defCache = new Dictionary<UnitDefinition, bool>();
        private static int pilotsHanded, threatsRemoved, reactsSkipped;
        private static float nextLog;

        private static bool On => Settings.ImprovedAIPatch == null || Settings.ImprovedAIPatch.Value;

        /// <summary>A Bloom unit: a Bloom_ unit type, a pack or egg stand-in, or a flock carrier (which may be a stock type).</summary>
        public static bool IsBloom(Unit u)
        {
            if (u == null) return false;
            if (Carriers.Is(u) || Flocks.ByCarrier.ContainsKey(u)) return true;
            UnitDefinition d = u.definition;
            if (d == null) return false;
            if (!defCache.TryGetValue(d, out bool b))
            {
                b = OtherMods.IsBloom(d);
                defCache[d] = b;
            }
            return b;
        }

        public static void Patch(Harmony h)
        {
            try
            {
                System.Type plugin = AccessTools.TypeByName("AIPilotTuning.Plugin");
                if (plugin == null) return;
                Found = true;
                int n = 0;
                MethodInfo active = AccessTools.Method(plugin, "Active", new[] { typeof(Unit) });
                if (active != null) { h.Patch(active, postfix: new HarmonyMethod(typeof(ImprovedAICompat), nameof(ActivePostfix))); n++; }

                System.Type memory = AccessTools.TypeByName("AIPilotTuning.Memory");
                System.Type threat = AccessTools.TypeByName("AIPilotTuning.Threat");
                threatUnit = threat != null ? AccessTools.Field(threat, "unit") : null;
                MethodInfo known = memory != null ? AccessTools.Method(memory, "Known") : null;
                if (known != null && threatUnit != null) { h.Patch(known, postfix: new HarmonyMethod(typeof(ImprovedAICompat), nameof(KnownPostfix))); n++; }

                System.Type brain = AccessTools.TypeByName("AIPilotTuning.Brain");
                if (brain != null)
                    foreach (string name in new[] { "React", "ReactGunfire" })
                    {
                        MethodInfo m = AccessTools.Method(brain, name);
                        if (m == null || m.ReturnType != typeof(void)) continue;
                        ParameterInfo[] ps = m.GetParameters();
                        if (ps.Length == 0 || ps[0].ParameterType != typeof(Unit)) continue;
                        h.Patch(m, prefix: new HarmonyMethod(typeof(ImprovedAICompat), nameof(ReactPrefix)));
                        n++;
                    }
                SwarmPlugin.Log.LogInfo($"AI-COMPAT: Aircraft Survivability and Gunnery AI Improvements found, Bloom patch {(On ? "on" : "off (Compat/ImprovedAIPatch)")} ({n} of 4 hooks)");
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("AI-COMPAT: patch failed: " + ex.Message); }
        }

        // Plugin.Active(Unit): false makes the AI mod treat the aircraft as stock, the same as a "vanilla" name.
        private static void ActivePostfix(Unit __0, ref bool __result)
        {
            if (!__result || !On || !IsBloom(__0)) return;
            __result = false;
            pilotsHanded++;
            Tick();
        }

        // Memory.Known(FactionHQ): the cached list of air defences and fighters a side knows about. Bloom entries are
        // removed in place, so the cached copy stays clean too.
        private static void KnownPostfix(object __result)
        {
            if (!On || !(__result is IList list) || list.Count == 0) return;
            try
            {
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (IsBloom(threatUnit.GetValue(list[i]) as Unit)) { list.RemoveAt(i); threatsRemoved++; }
                }
            }
            catch (System.Exception ex) { if (errors++ < 3) SwarmPlugin.Log.LogWarning("AI-COMPAT: threat list: " + ex.Message); }
            Tick();
        }
        private static int errors;

        // Brain.React(Unit, ...) / Brain.ReactGunfire(Unit, ...): break-offs, egress and 3 min target drops caused by a
        // Bloom unit seeing, locking or shooting at the aircraft.
        private static bool ReactPrefix(Unit __0)
        {
            if (!On || !IsBloom(__0)) return true;
            reactsSkipped++;
            Tick();
            return false;
        }

        private static void Tick()
        {
            float t = Time.time;
            if (t < nextLog) return;
            if (nextLog > 0f)
                SwarmPlugin.Log.LogInfo($"AI-COMPAT: last minute, Bloom aircraft left to stock AI {pilotsHanded} checks, Bloom threats removed {threatsRemoved}, threat reactions skipped {reactsSkipped}");
            nextLog = t + 60f;
            pilotsHanded = threatsRemoved = reactsSkipped = 0;
            if (defCache.Count > 2000) defCache.Clear();
        }
    }
}
