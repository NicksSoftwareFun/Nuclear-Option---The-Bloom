using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace TheBloom
{
    // Gun pods and a nose gun with anti-swarm shells. Each one is a copy of a stock mount, made when the game loads its weapon list, so it
    // keeps the stock model, sounds and handling. The shells hardly pierce armour, and every one bursts where it lands. The burst reaches
    // far into the crowd; against vehicles it is an ordinary small shell.
    internal static class GunPods
    {
        private class Pod
        {
            public string stock, key, name, weapon, shortName, text; // stock is the key of the mount that is copied
            public string effects;                           // the mount whose impact effects the shells borrow
            public float pierce, blast, spread, speed, burst; // pierce, blast (kg), spread (m/s), muzzle velocity (m/s), burst in the crowd (kg)
        }

        // spread: the shells fill a circle 90 m wide, a pack of 100, at the maximum range of the gun, fired from an aircraft at attack speed
        private static readonly Pod[] pods =
        {
            new Pod { stock = "Gunpod12.7mm", key = "Bloom_Gunpod12.7mm_HE", name = "SWM HE 12.7mm Gunpod (500 rounds)", weapon = "SWM HE 12.7mm Machine Gun", shortName = "SWM HE 12.7MM", effects = "gunpod_20mm",
                text = "Anti-swarm explosive 12.7mm rounds. Each one bursts where it lands and kills creatures within about 4 meters. The spread covers a whole swarm pack at maximum range. Very little armor penetration.",
                pierce = 30f, blast = 0.02f, spread = 19.8f, speed = 800f, burst = 0.08f },
            new Pod { stock = "gunpod_20mm", key = "Bloom_gunpod_20mm_HE", name = "SWM HE 20mm Autocannon (250 rounds)", weapon = "SWM HE 20mm Autocannon", shortName = "SWM HE 20MM", effects = "gun_30mm_rotary_pod",
                text = "Anti-swarm high explosive 20mm shells. Each one bursts where it lands and kills creatures within about 5 meters. The spread covers a whole swarm pack at maximum range. Very little armor penetration.",
                pierce = 75f, blast = 0.05f, spread = 20.6f, speed = 950f, burst = 0.15f },
            new Pod { stock = "gun_20mm_VTOLTrainer1_pod", key = "Bloom_gun_20mm_VTOLTrainer1_pod_HE", name = "SWM HE 20mm Rotary Cannon (680 rounds)", weapon = "SWM HE 20mm Rotary Cannon", shortName = "SWM HE 20MM ROT", effects = "gun_30mm_rotary_pod",
                text = "Anti-swarm high explosive 20mm shells for the rotary pod. Each one bursts where it lands and kills creatures within about 5 meters. The spread covers a whole swarm pack at maximum range. Very little armor penetration.",
                pierce = 75f, blast = 0.05f, spread = 22.9f, speed = 950f, burst = 0.15f },
            new Pod { stock = "gunpod_25mm_trainer", key = "Bloom_gunpod_25mm_trainer_HE", name = "SWM HE 25mm Rotary Cannon (460 rounds)", weapon = "SWM HE 25mm Rotary Cannon", shortName = "SWM HE 25MM", effects = "gun_30mm_rotary_pod",
                text = "Anti-swarm high explosive 25mm shells. Each one bursts where it lands and kills creatures within about 6 meters. The spread covers a whole swarm pack at maximum range. Very little armor penetration.",
                pierce = 90f, blast = 0.07f, spread = 22.9f, speed = 950f, burst = 0.2f },
            new Pod { stock = "Gunpod_25mm_flex", key = "Bloom_Gunpod_25mm_flex_HE", name = "SWM HE 25mm Flex Mount Gunpod (250 rounds)", weapon = "SWM HE 25mm Flex Gun", shortName = "SWM HE 25MM FLX", effects = "gun_30mm_rotary_pod",
                text = "Anti-swarm high explosive 25mm shells for the flexible mount. Each one bursts where it lands and kills creatures within about 6 meters. The spread covers a whole swarm pack at maximum range. Very little armor penetration.",
                pierce = 90f, blast = 0.07f, spread = 18.9f, speed = 950f, burst = 0.2f },
            new Pod { stock = "gun_30mm_rotary_pod", key = "Bloom_gun_30mm_rotary_pod_HE", name = "SWM HE 30mm Rotary Cannon (1200 rounds)", weapon = "SWM HE 30mm Rotary Cannon", shortName = "SWM HE 30MM", effects = "gun_57mm_pod",
                text = "Anti-swarm high explosive 30mm shells. Each one bursts where it lands and kills creatures within about 7 meters. The spread covers a whole swarm pack at maximum range. Very little armor penetration.",
                pierce = 120f, blast = 0.1f, spread = 13.5f, speed = 950f, burst = 0.3f },
            new Pod { stock = "gun_57mm_pod", key = "Bloom_gun_57mm_pod_HE", name = "SWM HE 57mm Cannon (150 rounds)", weapon = "SWM HE 57mm Cannon", shortName = "SWM HE 57MM", effects = "gun_57mm_pod",
                text = "Anti-swarm high explosive 57mm shells. Each one bursts where it lands and kills creatures within about 11 meters. The spread covers a whole swarm pack at maximum range. Very little armor penetration.",
                pierce = 140f, blast = 0.5f, spread = 7.5f, speed = 1050f, burst = 1.5f },
            new Pod { stock = "turret_30mmHE_750", key = "Bloom_turret_30mmHE_750_HE", name = "SWM HE 30mm Nose Gun (750 rounds)", weapon = "SWM HE 30mm Nose Gun", shortName = "SWM HE 30MM", effects = "gun_57mm_pod",
                text = "Anti-swarm high explosive 30mm shells for the chin turret. Each one bursts where it lands and kills creatures within about 7 meters. The spread covers a whole swarm pack at maximum range. Very little armor penetration.",
                pierce = 90f, blast = 0.1f, spread = 15f, speed = 750f, burst = 0.3f },
        };

        private static readonly Dictionary<WeaponInfo, Pod> shells = new Dictionary<WeaponInfo, Pod>();
        private static readonly AccessTools.FieldRef<Gun, float> spreadOf = AccessTools.FieldRefAccess<Gun, float>("bulletSpread");
        private static readonly Dictionary<WeaponInfo, Gun> looks = new Dictionary<WeaponInfo, Gun>();
        private static readonly string[] marks = { "impactEffectGround", "impactEffectConcrete", "impactEffectArmor", "impactEffectWater" };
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
                var big = book.weaponMounts.FirstOrDefault(m => m != null && m.jsonKey == p.effects);
                var mount = Copy(stock, p, big != null && big.prefab != null ? big.prefab.GetComponentInChildren<Gun>(true) : null);
                book.weaponMounts.Add(mount);
                int fits = 0;
                var on = new List<string>();
                foreach (var a in book.aircraft)
                {
                    if (a == null || a.unitPrefab == null) continue;
                    var wm = a.unitPrefab.GetComponent<WeaponManager>() ?? a.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                    if (wm == null) continue;
                    // at the end of the list: old missions store the number of a weapon in it
                    foreach (var set in wm.hardpointSets) if (set.weaponOptions.Contains(stock) && !set.weaponOptions.Contains(mount)) { set.weaponOptions.Add(mount); fits++; on.Add(a.jsonKey); }
                }
                Plugin.Log.LogInfo("Gun pods: " + p.name + " on " + fits + " stations: " + string.Join(", ", on.Distinct()));
            }
        }

        private static WeaponMount Copy(WeaponMount stock, Pod p, Gun big)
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
            looks[info] = big;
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
        private static void Dress(Gun gun, Gun big)
        {
            if (big == null) return;
            foreach (var name in marks) { var f = AccessTools.Field(typeof(Gun), name); f.SetValue(gun, f.GetValue(big)); }
        }

        // A nose gun is part of the aircraft and only takes its shell from the mount, so the rest is changed when it is loaded.
        internal static void Load(Gun gun)
        {
            bool ours = shells.TryGetValue(gun.info, out var p);
            var was = gun.GetComponent<StockGun>();
            if (was == null ? !ours || Mathf.Approximately(spreadOf(gun), p.spread) : was.info == gun.info) return;
            if (was == null)
            {
                was = gun.gameObject.AddComponent<StockGun>();
                was.spread = spreadOf(gun);
                was.effects = (GameObject[])gun.ImpactEffectsPrefabs.Clone();
            }
            was.info = gun.info;
            spreadOf(gun) = ours ? p.spread : was.spread;
            AccessTools.Field(typeof(Gun), "muzzleVelocity").SetValue(gun, gun.info.muzzleVelocity);
            AccessTools.Field(typeof(Gun), "bulletSim").SetValue(gun, null); // shells in the air keep their own kind
            looks.TryGetValue(gun.info, out var big);
            for (int i = 0; i < marks.Length; i++) gun.ImpactEffectsPrefabs[i] = ours && big != null ? (GameObject)AccessTools.Field(typeof(Gun), marks[i]).GetValue(big) : was.effects[i];
        }

        private class StockGun : MonoBehaviour
        {
            internal WeaponInfo info;
            internal float spread;
            internal GameObject[] effects;
        }

        internal static bool Ours(WeaponMount m) => m != null && m.info != null && shells.ContainsKey(m.info);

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

    [HarmonyPatch(typeof(Gun), nameof(Gun.LoadAmmunition))]
    internal static class GunPodLoadPatch
    {
        private static void Postfix(Gun __instance, WeaponMount weaponMount)
        {
            if (weaponMount == null || __instance.info == null || __instance.ImpactEffectsPrefabs == null) return;
            try { GunPods.Load(__instance); }
            catch (Exception e) { Plugin.Log.LogError("Gun pods: " + e); }
        }
    }

    // The AI picks its weapons at random. It gets these shells only where a mission hands them out, so ordinary matches stay as they were.
    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SelectAIAircraftWeapons))]
    internal static class GunPodPickPatch
    {
        internal static bool Picking;
        private static void Prefix() => Picking = true;
        private static void Finalizer() => Picking = false;
    }

    [HarmonyPatch(typeof(WeaponChecker), nameof(WeaponChecker.GetAvailableWeaponsNonAlloc))]
    internal static class GunPodOfferPatch
    {
        private static void Postfix(List<WeaponMount> outAvailable) { if (GunPodPickPatch.Picking) outAvailable.RemoveAll(GunPods.Ours); }
    }
}
