using HarmonyLib;

namespace TheBloom
{
    // A guided shell asks its side every physics step whether its target is still tracked. When it has no target at all, the game asks about nothing
    // and every step of that shell ends in an error. Packs of the swarm come and go all the time, so this happens a lot here. Only that one case is
    // skipped: the shell keeps the last place it knew. A shell with a target runs the game's own code untouched, and so does everything else that
    // asks about tracking.
    [HarmonyPatch(typeof(InertialSeekerShell), "UpdateTargetPosition")]
    internal static class LostTargetPatch
    {
        private static bool told;

        private static bool Prefix(Unit ___targetUnit)
        {
            if (!ReferenceEquals(___targetUnit, null)) return true;
            if (!told) { told = true; Plugin.Log.LogInfo("A shell flies on without its lost target"); }
            return false;
        }
    }
}
