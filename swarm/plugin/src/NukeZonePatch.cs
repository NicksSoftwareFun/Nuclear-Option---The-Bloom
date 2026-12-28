using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// The game marks a nuclear exclusion zone only for a nuke launched at a target it knows. A free-fall nuke, or one
    /// aimed at a swarm, got no zone and no warning (Nick 12-28 17:16). When the game adds none, this marks one where
    /// the weapon's ballistic path meets the ground, through the game's own exclusion zone call (map marker, message,
    /// AI avoidance all as stock).
    /// </summary>
    [HarmonyPatch(typeof(Missile), "CheckExclusionZone")]
    internal static class NukeZonePatch
    {
        private static readonly AccessTools.FieldRef<Missile, float> yieldRef = AccessTools.FieldRefAccess<Missile, float>("blastYield");
        internal static bool Added;

        private static void Prefix() { Added = false; }

        private static void Postfix(Missile __instance)
        {
            try
            {
                if (Added || __instance == null || !__instance.LocalSim || __instance.NetworkHQ == null) return;
                // Only in a game with the Bloom in it: elsewhere free-fall nukes keep the stock behaviour (no zone).
                if (Swarm.AliveCount == 0 && Flocks.AliveCount == 0 && Carriers.Count == 0) return;
                float yield = yieldRef(__instance);
                if (yield <= 100000f) return;
                Rigidbody rb = __instance.rb;
                Vector3 p = __instance.transform.position;
                Vector3 v = rb != null ? rb.linearVelocity : __instance.transform.forward * 200f;
                Vector3 hitPoint = p;
                bool hit = false;
                const float dt = 0.25f;
                int mask = (1 << PhysicsLayers.Statics) | (1 << 4);
                for (int s = 0; s < 600 && !hit; s++)
                {
                    Vector3 nv = v + Physics.gravity * dt;
                    Vector3 np = p + (v + nv) * (0.5f * dt);
                    if (Physics.Linecast(p, np, out RaycastHit h, mask, QueryTriggerInteraction.Ignore)) { hitPoint = h.point; hit = true; }
                    p = np; v = nv;
                }
                if (!hit) hitPoint = p;
                float radius = Mathf.Pow(yield, 0.3333f) * 13f * 2f; // the game's own size for a nuke zone
                __instance.NetworkHQ.AddExclusionZone(__instance, hitPoint.ToGlobalPosition(), radius);
                SwarmPlugin.Log.LogInfo($"Nuke exclusion zone marked at predicted impact, radius {radius:0} m");
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Nuke zone: " + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.AddExclusionZone))]
    internal static class NukeZoneSeenPatch
    {
        private static void Prefix() { NukeZonePatch.Added = true; }
    }
}
