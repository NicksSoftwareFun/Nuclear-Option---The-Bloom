using HarmonyLib;
using NuclearOption.Networking;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace TheBloom
{
    // In the stock game a shell that lands in the sea only splashes, and a missile without an impact fuse sinks as a dud. Bloom swim and
    // wade, so near them both go off at the surface. Where no Bloom animal or creature is in reach of the blast, nothing changes.
    internal static class WaterBlast
    {
        private static Func<Vector3, float, bool> crowdNear;
        private static bool looked;
        private static readonly List<Unit> animals = new List<Unit>(256);
        private static float listedAt = -10f;
        private static readonly Collider[] hits = new Collider[256];

        // at is in the frame of the scene
        internal static bool BloomNear(Vector3 at, float range)
        {
            if (!looked)
            {
                looked = true;
                var t = AccessTools.TypeByName("TheBloom.Swarm.SwarmBlast");
                var m = t?.GetMethod("Near", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Vector3), typeof(float) }, null);
                if (m != null) crowdNear = (Func<Vector3, float, bool>)Delegate.CreateDelegate(typeof(Func<Vector3, float, bool>), m);
            }
            if (Time.time - listedAt > 1f)
            {
                listedAt = Time.time;
                animals.Clear();
                foreach (var u in UnitRegistry.allUnits) if (u != null && !u.disabled && SwarmSide.Animal(u)) animals.Add(u);
            }
            for (int i = 0; i < animals.Count; i++)
            {
                var u = animals[i];
                if (u == null || u.disabled) continue;
                float r = range + u.maxRadius;
                if ((u.transform.position - at).sqrMagnitude < r * r) return true;
            }
            return crowdNear != null && crowdNear(Datum.origin.InverseTransformPoint(at), range);
        }

        internal static float Range(float yield) => 20f * Mathf.Pow(yield, 0.3333f);

        // A shell's burst at the surface. It hurts only Bloom, so a ship's own guns firing into the sea beside it change nothing for it.
        internal static void Shell(float yield, Vector3 at, PersistentID dealer)
        {
            float p = Mathf.Pow(yield, 0.3333f), range = 20f * p;
            int n = Physics.OverlapSphereNonAlloc(at, range, hits);
            for (int i = 0; i < n; i++)
            {
                var c = hits[i];
                if (c == null || !c.TryGetComponent<IDamageable>(out var d)) continue;
                if (!SwarmSide.Animal(d.GetUnit())) continue;
                DamageEffects.FragTrace(at, (c.transform.position - at).normalized * range, yield, p, c, dealer, Datum.origin);
            }
            GunPods.Splash(yield, Datum.origin.InverseTransformPoint(at));
        }

        internal static Vector3 Surface(Vector3 at)
        {
            Vector3 s = WaterManager.GetPositionOnWater(at);
            return new Vector3(at.x, s.y + 1.5f, at.z);
        }
    }

    // Runs after GunPodShellPatch: those shells already burst on the water.
    [HarmonyPatch(typeof(BulletSim.Bullet), nameof(BulletSim.Bullet.TrajectoryTrace))]
    internal static class WaterShellPatch
    {
        private static void Prefix(BulletSim.Bullet __instance, out bool __state) => __state = __instance.impacted;

        private static void Postfix(BulletSim.Bullet __instance, bool __state, bool __runOriginal, WeaponInfo info, Unit owner, ParticleEffectManager.PrefabEffect[] impactEffects, bool visualOnly)
        {
            // a stock hit on land or armour clears explosive; only the two sea branches leave it set
            if (__state || !__runOriginal || !__instance.impacted || __instance.active || !__instance.explosive) return;
            if (info == null || info.blastDamage <= 0f || GunPods.Burst(info) > 0f) return;
            try
            {
                Vector3 at = __instance.position.ToLocalPosition();
                at.y = WaterManager.GetPositionOnWater(at).y + 0.5f;
                if (!WaterBlast.BloomNear(at, WaterBlast.Range(info.blastDamage))) return;
                impactEffects[4]?.Play(at, Quaternion.LookRotation(Vector3.up));
                if (visualOnly || NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
                WaterBlast.Shell(info.blastDamage, at, owner != null ? owner.persistentID : PersistentID.None);
            }
            catch (Exception e) { Plugin.Log.LogError("Water blast: " + e); }
        }
    }

    // A missile or bomb in the water: one with an impact fuse goes off where it is, which can be metres deep, and one without sinks.
    // Near Bloom both go off at the surface instead.
    [HarmonyPatch(typeof(Missile), "DetectCollisions")]
    internal static class WaterMissilePatch
    {
        private static readonly AccessTools.FieldRef<Missile, bool> underwater = AccessTools.FieldRefAccess<Missile, bool>("underwater");
        private static readonly AccessTools.FieldRef<Missile, bool> impactFuse = AccessTools.FieldRefAccess<Missile, bool>("impactFuse");
        private static readonly HashSet<Missile> seen = new HashSet<Missile>();

        private static bool Prefix(Missile __instance)
        {
            if (!underwater(__instance) || __instance.disabled) return true;
            try
            {
                if (SwarmSide.Animal(__instance) || SwarmSide.Animal(__instance.owner) || !__instance.IsArmed()) return true;
                if (seen.Contains(__instance)) return true;
                if (seen.Count > 512) seen.Clear();
                seen.Add(__instance); // asked once per missile; a dud that sank away from the Bloom stays a dud
                Vector3 at = __instance.transform.position;
                if (!WaterBlast.BloomNear(at, WaterBlast.Range(__instance.GetYield()))) return true;
                Vector3 up = WaterBlast.Surface(at);
                __instance.transform.position = up;
                __instance.rb.position = up;
                if (impactFuse(__instance)) return true;
                __instance.Detonate(Vector3.up, false, false);
                __instance.rb.linearVelocity = Vector3.zero;
                return false;
            }
            catch (Exception e) { Plugin.Log.LogError("Water blast: " + e); return true; }
        }
    }
}
