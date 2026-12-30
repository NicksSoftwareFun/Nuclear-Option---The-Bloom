using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Keeps Bloom aircraft out of other mods' aircraft lists. Equalizer Mod (com.equalizer.unified) scans every
    /// AircraftDefinition in memory and hands "modded" ones to the BDF and PALA as stock, which took in the hidden flock
    /// carrier (Nick 12-28 20:11). Its scan result is cleaned of Bloom types, and its allow check says no to them.
    /// Separately, no side is ever given a Bloom carrier as stock, whatever mod asks.
    /// </summary>
    internal static class OtherMods
    {
        public static bool IsBloom(UnitDefinition d) =>
            d != null && ((d.jsonKey != null && d.jsonKey.StartsWith("Bloom_", System.StringComparison.OrdinalIgnoreCase))
                          || (d.name != null && d.name.StartsWith("Bloom_", System.StringComparison.OrdinalIgnoreCase)));

        public static void Patch(Harmony h)
        {
            try
            {
                System.Type logic = AccessTools.TypeByName("EqualizerMod.EqualizerLogic");
                System.Type plugin = AccessTools.TypeByName("EqualizerMod.EqualizerPlugin");
                if (logic == null && plugin == null) return;
                int n = 0;
                MethodInfo scan = logic != null ? AccessTools.Method(logic, "ScanAircraft") : null;
                if (scan != null) { h.Patch(scan, postfix: new HarmonyMethod(typeof(OtherMods), nameof(AfterScan))); n++; }
                foreach (System.Type t in new[] { logic, plugin })
                {
                    if (t == null) continue;
                    foreach (MethodInfo m in AccessTools.GetDeclaredMethods(t))
                    {
                        if (m.Name != "IsAircraftAllowed" && m.Name != "BindAircraftConfig") continue;
                        if (m.ReturnType == typeof(bool)) h.Patch(m, prefix: new HarmonyMethod(typeof(OtherMods), nameof(NotForBloom)));
                        else if (m.ReturnType == typeof(void)) h.Patch(m, prefix: new HarmonyMethod(typeof(OtherMods), nameof(SkipForBloom)));
                        else continue;
                        n++;
                    }
                }
                SwarmPlugin.Log.LogInfo($"Equalizer Mod found: Bloom aircraft kept out of it ({n} hooks)");
                if (logic != null) Strip(logic);
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Equalizer Mod guard: " + ex.Message); }
        }

        private static void AfterScan(MethodBase __originalMethod) => Strip(__originalMethod.DeclaringType);

        // TierInfoMap: rank -> tier with ModdedAircraft / VanillaAircraft lists of AircraftDefinition.
        private static void Strip(System.Type logic)
        {
            try
            {
                object map = AccessTools.Field(logic, "TierInfoMap")?.GetValue(null);
                if (!(map is IDictionary dict)) return;
                int removed = 0;
                foreach (object tier in dict.Values)
                    foreach (string list in new[] { "ModdedAircraft", "VanillaAircraft" })
                    {
                        object l = tier == null ? null : (AccessTools.Field(tier.GetType(), list)?.GetValue(tier) ?? AccessTools.Property(tier.GetType(), list)?.GetValue(tier));
                        if (l is IList il)
                            for (int k = il.Count - 1; k >= 0; k--)
                                if (il[k] is UnitDefinition d && IsBloom(d)) { il.RemoveAt(k); removed++; }
                    }
                if (removed > 0) SwarmPlugin.Log.LogInfo($"Equalizer Mod: removed {removed} Bloom aircraft from its lists");
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Equalizer Mod strip: " + ex.Message); }
        }

        private static bool HasBloom(object[] args)
        {
            foreach (object a in args) if (a is UnitDefinition d && IsBloom(d)) return true;
            return false;
        }

        private static bool NotForBloom(object[] __args, ref bool __result)
        {
            if (!HasBloom(__args)) return true;
            __result = false;
            return false;
        }

        private static bool SkipForBloom(object[] __args) => !HasBloom(__args);

        private static bool done;

        /// <summary>Once, after every plugin has loaded (the other mod may load after this one).</summary>
        public static void Once(Harmony h)
        {
            if (done) return;
            done = true;
            Patch(h);
            ImprovedAICompat.Patch(h);
        }
    }

    /// <summary>No side is given a Bloom carrier (a hidden stand-in, never a real unit) as stock.</summary>
    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.AddSupplyUnit))]
    internal static class CarrierSupplyPatch
    {
        private static bool Prefix(UnitDefinition unitDefinition)
        {
            if (unitDefinition == null || unitDefinition.jsonKey == null) return true;
            return !(unitDefinition.jsonKey.StartsWith("Bloom_", System.StringComparison.OrdinalIgnoreCase) && unitDefinition.jsonKey.EndsWith("Carrier", System.StringComparison.OrdinalIgnoreCase));
        }
    }
}
