using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace TheBloom
{
    // Event content (the nuclear Tusko and the like) is on whenever the Bloom are in a mission (Nick 12-30 02:22).
    // The game reads one mission setting for it; a Bloom mission, a mission with Bloom units placed in it, or a mission
    // where the Bloom have appeared gets that setting turned on. Missions without the Bloom are left as they are.
    internal static class EventContent
    {
        private static Mission seen;
        private static bool bloomMission;
        private static float nextLook;

        // the mission itself: its name, or any Bloom unit placed in it
        private static bool BloomMission(Mission m)
        {
            if (m != seen)
            {
                seen = m;
                bloomMission = false;
                if (m != null)
                {
                    if (m.Name != null && m.Name.StartsWith("[BLOOM]")) bloomMission = true;
                    else
                    {
                        foreach (var u in m.vehicles) if (u != null && u.type != null && u.type.StartsWith("Bloom_")) { bloomMission = true; break; }
                        if (!bloomMission) foreach (var u in m.ships) if (u != null && u.type != null && u.type.StartsWith("Bloom_")) { bloomMission = true; break; }
                        if (!bloomMission) foreach (var u in m.buildings) if (u != null && u.type != null && u.type.StartsWith("Bloom_")) { bloomMission = true; break; }
                        if (!bloomMission) foreach (var u in m.aircraft) if (u != null && u.type != null && u.type.StartsWith("Bloom_")) { bloomMission = true; break; }
                    }
                }
            }
            return bloomMission;
        }

        private static void TurnOn(Mission m, string why)
        {
            if (m == null || m.missionSettings == null || m.missionSettings.allowEventContent) return;
            m.missionSettings.allowEventContent = true;
            Plugin.Log.LogInfo("Event content turned on: " + why);
        }

        // In a running mission: once a Bloom unit or a swarm pack shows up, event content goes on for the rest of it.
        internal static void Tick()
        {
            if (!Plugin.InGame || Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 5f;
            var m = MissionManager.CurrentMission;
            if (m == null || m.missionSettings == null || m.missionSettings.allowEventContent) return;
            if (BloomMission(m)) { TurnOn(m, "Bloom mission"); return; }
            foreach (var u in UnitRegistry.allUnits)
                if (u != null && SwarmSide.Foe(u)) { TurnOn(m, "the Bloom appeared"); return; }
        }

        internal static bool Wanted(Mission m) => BloomMission(m);
    }

    [HarmonyPatch(typeof(MissionManager), nameof(MissionManager.AllowEventContent), MethodType.Getter)]
    internal static class EventContentPatch
    {
        private static void Postfix(ref bool __result)
        {
            if (__result) return;
            var m = MissionManager.CurrentMission;
            if (m != null && EventContent.Wanted(m)) __result = true;
        }
    }
}
