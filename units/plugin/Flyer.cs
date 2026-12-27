using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom
{
    // Animates a Bloom flyer on top of the aircraft that carries it.
    internal class Flyer : MonoBehaviour
    {
        private static readonly int Speed = Animator.StringToHash("speed"), Pace = Animator.StringToHash("pace"), Attack = Animator.StringToHash("attack"), Act = Animator.StringToHash("act"), Dead = Animator.StringToHash("dead");
        private static readonly Dictionary<Unit, Flyer> all = new Dictionary<Unit, Flyer>();
        private Aircraft unit;
        private Animator anim;
        private AudioSource wings;
        private bool skate, fallen;
        private float shown, nextAttack, regrow;

        internal static bool Is(Unit u) => u is Aircraft && u.definition != null && u.definition.jsonKey != null && u.definition.jsonKey.StartsWith("Bloom_");
        // the unseen unit of a flock belongs to the swarm plugin
        internal static bool IsCarrier(Unit u) => u.definition != null && u.definition.jsonKey != null && u.definition.jsonKey.EndsWith("Carrier");
        internal static Flyer Of(Unit u) => u != null && all.TryGetValue(u, out var f) ? f : null;

        internal static void Add(Aircraft a)
        {
            if (all.ContainsKey(a)) return;
            var f = a.gameObject.AddComponent<Flyer>();
            f.unit = a;
            f.skate = a.definition.jsonKey == "Bloom_GreatSkate";
            var model = a.transform.Find("model");
            if (model != null)
            {
                f.anim = model.GetComponent<Animator>();
                f.wings = model.GetComponent<AudioSource>();
                if (f.anim != null) f.anim.Play("Move", 0, Random.value);
                if (f.wings != null && f.wings.clip != null) { f.wings.time = Random.value * f.wings.clip.length; f.wings.pitch = Random.Range(0.92f, 1.08f); f.wings.Play(); }
            }
            all[a] = f;
            Bleed.On(a);
        }

        private void Update()
        {
            if (anim == null) return;
            if (unit.disabled)
            {
                if (fallen) return;
                fallen = true;
                anim.SetBool(Dead, true);
                if (wings != null) wings.Stop();
                return;
            }
            float want;
            if (skate)
            {
                // it beats its wings to climb or to gather speed and glides the rest of the time
                float climb = unit.rb.linearVelocity.y;
                want = Mathf.Clamp01(Mathf.InverseLerp(-2f, 8f, climb) + Mathf.InverseLerp(0.75f, 1f, unit.GetInputs().throttle) * 0.5f);
                shown = Mathf.MoveTowards(shown, want, Time.deltaTime * 0.6f);
                anim.SetFloat(Pace, Mathf.Lerp(0.9f, 1.25f, shown));
            }
            else
            {
                want = unit.speed;
                shown = Mathf.Lerp(shown, want, 2f * Time.deltaTime);
                anim.SetFloat(Pace, 1.6f);
            }
            anim.SetFloat(Speed, shown);
            if (unit.IsServer) { Regrow(); CheckDowned(); }
        }

        // It cannot take off again with broken wings, so one that ends up lying on the ground dies there.
        private void CheckDowned()
        {
            if (unit.radarAlt > 15f) { flown = true; lying = 0f; return; }
            if (!flown || unit.speed > 4f || unit.radarAlt > unit.definition.spawnOffset.y + 2f) { lying = 0f; return; }
            lying += Time.deltaTime;
            if (lying > 3f) unit.DisableUnit();
        }
        private bool flown;
        private float lying;

        // new sacs and quills grow in the air, because these animals have no airbase to go back to
        private void Regrow()
        {
            if (Time.time < regrow) return;
            regrow = Time.time + 5f;
            foreach (var s in unit.weaponStations)
                if (s.Ammo <= 0 && s.FullAmmo > 0)
                {
                    if (empty == 0f) { empty = Time.time; return; }
                    if (Time.time - empty < 40f) return;
                    s.Rearm(s.FullAmmo);
                    empty = 0f;
                }
        }
        private float empty;

        internal void Shoot(bool act)
        {
            if (anim == null || unit.disabled || Time.time < nextAttack) return;
            nextAttack = Time.time + (act ? 1.8f : 1.3f);
            anim.SetTrigger(act ? Act : Attack);
        }

        private void OnDestroy()
        {
            if (!ReferenceEquals(unit, null)) all.Remove(unit);
        }
    }

    [HarmonyPatch(typeof(Aircraft), "OnStartClient")]
    internal static class FlyerPatch
    {
        private static void Postfix(Aircraft __instance)
        {
            if (Plugin.InGame && Flyer.Is(__instance) && !Flyer.IsCarrier(__instance)) Flyer.Add(__instance);
        }
    }

    // an animal has no ejection seat
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
    internal static class NoEjectPatch
    {
        private static bool Prefix(Aircraft __instance) => !Flyer.Is(__instance);
    }

    [HarmonyPatch(typeof(MountedMissile), nameof(MountedMissile.Fire))]
    internal static class DropPatch
    {
        private static void Prefix(Unit owner) => Flyer.Of(owner)?.Shoot(true);
    }

    // the acid of a burst sac
    [HarmonyPatch(typeof(Missile), nameof(Missile.Detonate))]
    internal static class SacPatch
    {
        private static void Prefix(Missile __instance)
        {
            if (!__instance.disabled && Plugin.InGame && Plugin.Is(__instance, "Bloom_AcidSac")) Gore.Burst(__instance.transform.position + Vector3.up, Vector3.up * 6f, 24f);
        }
    }
}
