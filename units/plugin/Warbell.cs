using System.Collections.Generic;
using UnityEngine;

namespace TheBloom
{
    // The Warbell drifts with a curtain of tentacles under it. A ship that comes into them is held back: it loses speed every half second
    // while it stays in reach, so a gunboat that closes in to finish it off gets stuck beside it. The sting itself is the gun on its mouth,
    // and the barb volleys are a flak gun, both made in Unity.
    internal class Warbell : MonoBehaviour
    {
        internal const string Key = "Bloom_Warbell";
        private const float Reach = 45f, Hold = 0.82f, Tick = 0.5f, Upright = 3f;
        private Ship self;
        private float next;
        private readonly HashSet<Unit> told = new HashSet<Unit>();

        internal static void On(Unit u)
        {
            if (!Plugin.Is(u, Key) || !(u is Ship s)) return;
            u.gameObject.AddComponent<Warbell>().self = s;
        }

        private void FixedUpdate()
        {
            if (self == null || self.disabled) { enabled = false; return; }
            // the tall bell rocks on the swell; keep it near upright so the game's capsize test never sees it
            if (self.rb != null && !self.rb.isKinematic)
            {
                Vector3 lean = Vector3.Cross(transform.up, Vector3.up);
                self.rb.AddTorque(lean * Upright - self.rb.angularVelocity * 0.8f, ForceMode.Acceleration);
            }
            if (Time.time < next || !self.IsServer) return;
            next = Time.time + Tick;
            Vector3 at = transform.position;
            foreach (var u in UnitRegistry.allUnits)
            {
                if (!(u is Ship s) || s.disabled || s.NetworkHQ == null || s.NetworkHQ == self.NetworkHQ || SwarmSide.Animal(s) || s.rb == null) continue;
                float r = Reach + s.maxRadius;
                if ((s.transform.position - at).sqrMagnitude > r * r) continue;
                s.rb.linearVelocity *= Hold;
                if (told.Add(s)) Plugin.Log.LogInfo($"{self.unitName} caught {s.unitName} in its tentacles");
            }
        }
    }

    // The game sinks a ship that leans past 45 degrees or lifts its bow 15 degrees. The Warbell's bell and tentacles pitch it past that
    // within seconds of spawning, so for the Warbell only the water-over-the-top test and a real roll-over (past 72 degrees) count.
    [HarmonyLib.HarmonyPatch(typeof(Ship), "CheckShipBuoyancy")]
    internal static class WarbellBuoyancyPatch
    {
        private static bool Prefix(Ship __instance)
        {
            if (!Plugin.Is(__instance, Warbell.Key) || __instance.disabled) return true;
            if (WaterManager.IsUnderWaterBy(__instance.transform.position, __instance.definition.spawnOffset.y)) return true;
            return Vector3.Dot(__instance.transform.up, Vector3.up) < 0.3f;
        }
    }
}
