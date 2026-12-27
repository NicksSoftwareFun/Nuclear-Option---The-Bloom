using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Nick's rule: supply containers and pallets blow up when destroyed and take the
    /// creatures around them along. Uses a stock small-bomb explosion for the look and its
    /// own shockwave, and applies the blast to the swarm and flocks directly.
    /// </summary>
    [HarmonyPatch(typeof(Container), nameof(Container.UnitDisabled))]
    internal static class ContainerPatch
    {
        private static GameObject effect;
        private static bool searched;
        public static int Explosions;

        private static void Postfix(Container __instance, bool newState)
        {
            if (!newState || __instance == null || !Settings.ContainersExplode.Value) return;
            if (Swarm.AliveCount == 0 && Flocks.AliveCount == 0) return;
            Vector3 local = __instance.transform.position;
            Vector3 g = local - Datum.originPosition;
            Explosions++;
            GameObject fx = Effect();
            if (fx != null)
            {
                GameObject go = Object.Instantiate(fx, Datum.origin);
                go.transform.SetPositionAndRotation(local, Quaternion.identity);
            }
            else
            {
                DamageEffects.BlastFrag(Settings.ContainerBlastYield.Value, local, PersistentID.None, PersistentID.None);
            }
            SwarmBlast.Apply(Settings.ContainerBlastYield.Value, g, true);
            BloomLog.Add($"Container {__instance.unitName} exploded", true);
        }

        /// <summary>Finds the game's own 100 kg bomb explosion among loaded prefabs.</summary>
        private static GameObject Effect()
        {
            if (searched) return effect;
            searched = true;
            foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (go == null || go.scene.IsValid()) continue; // prefabs only
                string n = go.name.ToLowerInvariant();
                if (n.StartsWith("explosion_100kg")) { effect = go; break; }
            }
            SwarmPlugin.Log.LogInfo("Container explosion effect: " + (effect != null ? effect.name : "none, blast only"));
            return effect;
        }
    }
}
