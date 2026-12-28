using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// A broken-off aircraft part with no mass of its own leaves the game's AeroPart.CreateRB with no rigidbody
    /// (it only adds one when mass &gt; 0). The part then throws in the aero jobs every physics step: thousands of
    /// errors a minute and the frame rate falls away (stress80k6, 14, takeover2, mostly with Bloom aircraft shot
    /// down). Give such a part a light body of its own before the game sets it up.
    /// </summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.CreateRB))]
    internal static class AeroBreakPatch
    {
        public static int Fixed;

        private static bool AttachValid(UnitPart p)
        {
            try { return Traverse.Create(p).Field("attachInfo").Field("Valid").GetValue<bool>(); }
            catch { return true; }
        }

        private static void Prefix(AeroPart __instance)
        {
            if (__instance == null) return;
            bool own = __instance.rb != null && __instance.rb.gameObject == __instance.gameObject;
            if (own) return;
            if (__instance.mass > 0f && AttachValid(__instance)) return; // the game adds one itself
            if (__instance.mass <= 0f) __instance.mass = 50f;
            __instance.rb = __instance.gameObject.GetComponent<Rigidbody>() ?? __instance.gameObject.AddComponent<Rigidbody>();
            if (Fixed++ < 20) SwarmPlugin.Log.LogInfo($"AeroBreak: gave {__instance.name} on {(__instance.parentUnit != null ? __instance.parentUnit.unitName : "?")} its own body");
        }
    }
}

namespace TheBloom.Swarm
{
    /// <summary>
    /// A Skate flock's carrier is a hidden, kinematic aircraft moved by hand, so the game's lift forces on it do
    /// nothing. Applying them also logged an error per wing, nose and pylon each physics step ("trying to apply force to
    /// Bloom_FlockCarrier at too great a distance"), which Blueprinter reported as an error flood in big waves.
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(AeroPart), nameof(AeroPart.ApplyJobFields))]
    internal static class CarrierAeroPatch
    {
        private static bool Prefix(AeroPart __instance)
        {
            Unit u = __instance != null ? __instance.parentUnit : null;
            // by name too: a carrier is on the list only while its pack is alive, and it exists a little longer on both sides
            return u == null || !(Carriers.Is(u) || (u.definition != null && u.definition.jsonKey == "Bloom_FlockCarrier"));
        }
    }
}

namespace TheBloom.Swarm
{
    /// <summary>
    /// A pack carrier spawned over a swimming pack ran one physics tick before it was hidden, found itself under water and
    /// was flooded out. The pack then asked for a new carrier every 3 s, which showed on the map as a unit blinking in the
    /// sea (Nick 12-28 20:40). Carriers are moved by hand and never run the vehicle's own physics.
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.ApplyJobFields))]
    internal static class CarrierFloodPatch
    {
        private static bool Prefix(GroundVehicle __instance)
        {
            if (__instance == null) return true;
            if (Carriers.Is(__instance)) return false;
            string n = __instance.unitName;
            return n == null || !n.StartsWith("Bloom Pack ", System.StringComparison.Ordinal);
        }
    }
}
