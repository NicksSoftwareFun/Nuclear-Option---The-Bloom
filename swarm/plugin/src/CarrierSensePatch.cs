using HarmonyLib;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Swarm carriers (the hidden stand-ins for packs and flocks) never search for targets with the game's sensors:
    /// the swarm picks its own targets, and Skates are mindless flyers, not combat aircraft (Nick 12-28). Each search
    /// is a visual sweep over the units in range, repeated by every carrier.
    /// </summary>
    [HarmonyPatch(typeof(TargetDetector), "TargetSearch")]
    internal static class CarrierSensePatch
    {
        public static long Skipped;
        private static readonly AccessTools.FieldRef<TargetDetector, Unit> unitOf = AccessTools.FieldRefAccess<TargetDetector, Unit>("attachedUnit");

        private static bool Prefix(TargetDetector __instance)
        {
            Unit u = __instance != null ? unitOf(__instance) : null;
            if (u == null || !Carriers.Is(u)) return true;
            Skipped++;
            return false;
        }
    }
}
