using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace TheBloom
{
    // Gun pods with anti-swarm shells. Each one is a copy of a stock pod, made when the game loads its weapon list, so it keeps the stock
    // model, sounds and handling. The shells scatter more and hardly pierce armour, and every one bursts where it lands. The burst reaches
    // far into the crowd; against vehicles it is an ordinary small shell.
    internal static class GunPods
    {
        private class Pod
        {
            public string stock, key, name, weapon, shortName, text; // stock is the key of the mount that is copied
            public string effects;                           // the mount whose impact effects the shells borrow
            public string aircraft;                          // unit names or keys that can carry it, separated by |
            public float pierce, blast, spread, speed, burst; // pierce, blast (kg), spread (m/s), muzzle velocity (m/s), burst in the crowd (kg)
        }

        private static readonly Pod[] pods =
        {
            // stock: pierce 650, blast 0.03, spread 7.5, 1100 m/s. One burst clears about 7 m of crowd, and it fires 50 a second
            new Pod { stock = "gun_30mm_rotary_pod", key = "Bloom_gun_30mm_rotary_pod_HE", name = "30mm Rotary Cannon HE (1200 rounds)", weapon = "30mm Rotary Cannon HE", shortName = "GUN 30MM HE", aircraft = "CAS1", effects = "gun_57mm_pod",
                text = "The 30mm rotary gun pod loaded with anti-swarm shells. They scatter more and barely scratch armor, but every shell bursts where it lands and clears the crowd around it.",
                pierce = 120f, blast = 0.1f, spread = 22f, speed = 950f, burst = 0.3f },
        };

        private static readonly Dictionary<WeaponInfo, Pod> shells = new Dictionary<WeaponInfo, Pod>();
        private static readonly AccessTools.FieldRef<Gun, float> spreadOf = AccessTools.FieldRefAccess<Gun, float>("bulletSpread");
        private static Transform shelf;
        private static Action<float, Vector3, bool> crowd;
        private static bool looked;

        internal static float Burst(WeaponInfo info) => info != null && shells.TryGetValue(info, out var p) ? p.burst : 0f;

        // runs before the game indexes its weapons, so the copies get a number and a place in the lookup like every other mount
        internal static void AddTo(Encyclopedia book)
        {
            foreach (var p in pods)
            {
                if (book.weaponMounts.Any(m => m != null && m.jsonKey == p.key)) continue;
                var stock = book.weaponMounts.FirstOrDefault(m => m != null && m.jsonKey == p.stock);
                if (stock == null || stock.prefab == null || stock.info == null) { Plugin.Log.LogWarning("Gun pods: no stock mount " + p.stock); continue; }
                var mount = Copy(stock, p, book.weaponMounts.FirstOrDefault(m => m != null && m.jsonKey == p.effects));
                book.weaponMounts.Add(mount);
                int fits = 0;
                foreach (var a in book.aircraft)
                {
                    if (a == null || a.unitPrefab == null || !p.aircraft.Split('|').Contains(a.jsonKey)) continue;
                    var wm = a.unitPrefab.GetComponent<WeaponManager>() ?? a.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                    if (wm == null) continue;
                    // at the end of the list: old missions store the number of a weapon in it
                    foreach (var set in wm.hardpointSets) if (set.weaponOptions.Contains(stock) && !set.weaponOptions.Contains(mount)) { set.weaponOptions.Add(mount); fits++; }
                }
                Plugin.Log.LogInfo("Gun pods: " + p.name + " on " + fits + " stations");
            }
        }

        private static WeaponMount Copy(WeaponMount stock, Pod p, WeaponMount big)
        {
            if (shelf == null)
            {
                var g = new GameObject("Bloom gun pods") { hideFlags = HideFlags.HideAndDontSave };
                g.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(g);
                shelf = g.transform;
            }
            var info = UnityEngine.Object.Instantiate(stock.info);
            info.name = p.key + "_info";
            info.hideFlags = HideFlags.HideAndDontSave;
            info.weaponName = p.weapon;
            info.shortName = p.shortName;
            info.description = p.text;
            info.pierceDamage = p.pierce;
            info.blastDamage = p.blast;
            info.muzzleVelocity = p.speed;
            info.maxSpeed = -1f;
            shells[info] = p;
            var body = UnityEngine.Object.Instantiate(stock.prefab, shelf);
            body.name = p.key;
            foreach (var gun in body.GetComponentsInChildren<Gun>(true))
            {
                if (gun.info != stock.info) continue;
                gun.info = info;
                spreadOf(gun) = p.spread;
                Dress(gun, big);
            }
            var mount = UnityEngine.Object.Instantiate(stock);
            mount.name = p.key;
            mount.hideFlags = HideFlags.HideAndDontSave;
            mount.jsonKey = p.key;
            mount.mountName = p.name;
            mount.description = p.text;
            mount.info = info;
            mount.prefab = body;
            return mount;
        }

        // a larger stock burst, so that the pilot sees where the shells go off
        private static void Dress(Gun gun, WeaponMount big)
        {
            var from = big != null && big.prefab != null ? big.prefab.GetComponentInChildren<Gun>(true) : null;
            if (from == null) return;
            foreach (var name in new[] { "impactEffectGround", "impactEffectConcrete", "impactEffectArmor", "impactEffectWater" })
            {
                var f = AccessTools.Field(typeof(Gun), name);
                f.SetValue(gun, f.GetValue(from));
            }
        }

        // The crowd belongs to the swarm plugin. at is in the frame of the map, not of the scene
        internal static void Splash(float yield, Vector3 at)
        {
            if (!looked)
            {
                looked = true;
                var t = AccessTools.TypeByName("TheBloom.Swarm.SwarmBlast");
                var m = t != null ? t.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(float), typeof(Vector3), typeof(bool) }, null) : null;
                if (m != null) crowd = (Action<float, Vector3, bool>)Delegate.CreateDelegate(typeof(Action<float, Vector3, bool>), m);
                else Plugin.Log.LogInfo("Gun pods: no swarm plugin, shells burst on units only");
            }
            crowd?.Invoke(yield, at, false);
        }
    }

    [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[0])]
    internal static class GunPodListPatch
    {
        private static void Prefix(Encyclopedia __instance)
        {
            try { GunPods.AddTo(__instance); }
            catch (Exception e) { Plugin.Log.LogError("Gun pods: " + e); }
        }
    }

    // A stock shell that lands beside its target does nothing. These burst wherever they land. Runs before the swarm plugin counts the kills.
    [HarmonyPatch(typeof(BulletSim.Bullet), nameof(BulletSim.Bullet.TrajectoryTrace))]
    internal static class GunPodShellPatch
    {
        private static void Prefix(BulletSim.Bullet __instance, out bool __state) => __state = __instance.impacted;

        [HarmonyPriority(Priority.First)]
        private static void Postfix(BulletSim.Bullet __instance, bool __state, bool __runOriginal, WeaponInfo info, Unit owner, ParticleEffectManager.PrefabEffect[] impactEffects, bool visualOnly)
        {
            if (__state || !__instance.impacted) return;
            float burst = GunPods.Burst(info);
            if (burst <= 0f) return;
            __instance.active = false; // no ricochets
            Vector3 at = __instance.position.ToLocalPosition();
            // the swarm plugin stops a shell in the body of an animal, and then the game shows no burst
            if (!__runOriginal) impactEffects[0]?.Play(at, Quaternion.LookRotation(Vector3.up));
            if (visualOnly || at.y < Datum.LocalSeaY - 1f) return;
            GunPods.Splash(burst, __instance.position.AsVector3());
        }
    }
}
