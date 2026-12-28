using HarmonyLib;

namespace TheBloom
{
    // A guided shell asks its side every physics step whether its target is still tracked. When the target was gone before the shell started, the game
    // asks about nothing, and every step of that shell ends in an error. It then neither steers nor explodes. Packs of the swarm come and go all the
    // time, so this happens a lot here. A target that does not exist is not tracked, and the shell goes on to the place it was fired at.
    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.IsTargetBeingTracked))]
    internal static class LostTargetPatch
    {
        private static bool told;

        private static bool Prefix(Unit target, ref bool __result)
        {
            if (!ReferenceEquals(target, null)) return true;
            __result = false;
            if (!told) { told = true; Plugin.Log.LogInfo("A weapon flies on without its lost target"); }
            return false;
        }
    }
}
