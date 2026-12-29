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
        // The racks on both flanks turn on their own and throw a volley at whatever the animal is hunting on that side.
        private const float QuillReach = 1100f, QuillSpeed = 250f, QuillDrop = 0.4f;
        private readonly List<Weapon> racks = new List<Weapon>();
        private WeaponStation quills;
        private Unit prey;
        private float nextLook;
        private bool open;

        private void FixedUpdate()
        {
            if (skate || unit.disabled || !unit.LocalSim || unit.Player != null || !Plugin.InGame) return;
            if (quills == null)
            {
                foreach (var s in unit.weaponStations)
                    foreach (var w in s.Weapons)
                        if (w != null && w.name == "Quillback_Quills") { quills = s; racks.Add(w); }
                if (quills == null) return;
            }
            if (Time.time > nextLook)
            {
                nextLook = Time.time + 0.5f;
                prey = null;
                var list = unit.weaponManager.GetTargetList();
                if (list.Count > 0) prey = list[0];
                else foreach (var s in unit.weaponStations) foreach (var t in s.Turrets) if (t != null && t.GetTarget() != null) prey = t.GetTarget();
                open = prey != null && !prey.disabled && !(prey is Missile) && (prey.transform.position - transform.position).magnitude < QuillReach && prey.LineOfSight(transform.position - Vector3.up * 4f, 5f);
            }
            if (!open || prey == null || prey.disabled) return;
            foreach (var w in racks)
            {
                if (w == null || !w.IsAttached()) continue;
                Transform rack = w.transform.parent;
                float side = Mathf.Sign(transform.InverseTransformPoint(rack.position).x);
                Vector3 to = prey.transform.position + Vector3.up - rack.position;
                float time = to.magnitude / QuillSpeed;
                Vector3 speed = (prey.rb != null ? prey.rb.linearVelocity : Vector3.zero) - unit.rb.linearVelocity;
                to += speed * time + Vector3.up * (4.905f * QuillDrop * time * time);
                Vector3 local = transform.InverseTransformDirection(to.normalized);
                if (Vector3.Angle(local, new Vector3(side, 0f, 0.9f)) > 70f || local.y > 0.35f) continue;
                rack.rotation = Quaternion.LookRotation(to, transform.up);
                w.Fire(unit, prey, unit.rb.linearVelocity, quills, default);
            }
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
        private static Sprite flock;

        // A flock has its own sign on the map and in the target list. It has to be in place before the map draws the unit.
        private static void Prefix(Aircraft __instance)
        {
            if (!Plugin.InGame || !Flyer.Is(__instance) || !Flyer.IsCarrier(__instance)) return;
            if (flock == null)
            {
                var t = Pictures.Sheet("flock");
                if (t == null) return;
                flock = Sprite.Create(t, new Rect(0f, 0f, t.width, t.height), new Vector2(0.5f, 0.5f), 100f);
                flock.name = t.name;
                flock.hideFlags = HideFlags.HideAndDontSave;
            }
            var def = __instance.definition;
            if (def.mapIcon == flock) return;
            def.mapIcon = flock;
            def.mapIconSize *= 1.35f; // three small animals need more room than one
        }

        private static void Postfix(Aircraft __instance)
        {
            if (!Plugin.InGame || !Flyer.Is(__instance)) return;
            Senses.Dull(__instance);
            if (!Flyer.IsCarrier(__instance)) Flyer.Add(__instance);
            else if (__instance.GetComponent<Still>() == null) __instance.gameObject.AddComponent<Still>();
        }
    }

    // The unseen aircraft of a flock is moved by hand, so its wheels, tanks and propeller have nothing to do.
    // They would still run on every physics step.
    internal class Still : MonoBehaviour
    {
        private static readonly HashSet<string> idle = new HashSet<string> { "LandingGear", "VaporEffect", "TrailEmitter", "FuelTank", "ConstantSpeedProp", "Airbrake", "HighLiftDevice", "BayDoor" };

        // a second later, when every part has been set up
        private void Start() => Invoke(nameof(Rest), 1f);

        private void Rest()
        {
            foreach (var part in GetComponentsInChildren<MonoBehaviour>(true))
                if (part != null && idle.Contains(part.GetType().Name)) part.enabled = false;
        }
    }

    // Within 15 km of the camera the game takes an aircraft apart into a body for every part, held together with joints.
    // That cost physics time for every flock, and the loose parts stayed behind when the flock moved on. The Great Skates and
    // Quillbacks stay in one piece as well: they have no wings to tear off, and far away the game flies every aircraft like that.
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    internal static class OneBodyPatch
    {
        private static bool Prefix(Aircraft __instance) => !(Flyer.Is(__instance) && (Flyer.IsCarrier(__instance) || Plugin.OneBody.Value));
    }

    // Bloom flyers hunt by eye. The stock airframes they are made from bring a radar along, so it is taken out of sight
    // of the game: no radar search, no warning tone for the hunted, nothing to home on. The eyes of the same part stay.
    internal static class Senses
    {
        private const float Sight = 4000f;
        private static readonly AccessTools.FieldRef<TargetDetector, float> range = AccessTools.FieldRefAccess<TargetDetector, float>("visualRange"), zoom = AccessTools.FieldRefAccess<TargetDetector, float>("magnification");
        private static readonly AccessTools.FieldRef<TargetDetector, bool> shared = AccessTools.FieldRefAccess<TargetDetector, bool>("shared");
        private static readonly AccessTools.FieldRef<Aircraft, TargetDetector> spare = AccessTools.FieldRefAccess<Aircraft, TargetDetector>("defaultRadar");

        internal static void Dull(Aircraft a)
        {
            foreach (var r in a.GetComponentsInChildren<Radar>(true))
            {
                r.RadarParameters.maxRange = 0f;
                shared(r) = false;
                if (a.NetworkHQ != null) a.NetworkHQ.DeregisterRadar(r);
                if (Flyer.IsCarrier(a)) continue;
                range(r) = Mathf.Max(range(r), Sight);
                zoom(r) = Mathf.Max(zoom(r), 1f);
            }
            a.radar = null;
            spare(a) = null;
        }
    }

    // an animal carries no flares
    [HarmonyPatch(typeof(FlareEjector), nameof(FlareEjector.Fire))]
    internal static class NoFlarePatch
    {
        private static bool Prefix(FlareEjector __instance) => !Flyer.Is(__instance.aircraft);
    }

    // nor a radar jammer
    [HarmonyPatch(typeof(RadarJammer), nameof(RadarJammer.Fire))]
    internal static class NoJammerPatch
    {
        private static bool Prefix(RadarJammer __instance) => !Flyer.Is(__instance.aircraft);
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

    // Sacs are soft and wobble as they fall, so they come down around the target and not all on top of it.
    [HarmonyPatch(typeof(Missile), nameof(Missile.SetAimpoint))]
    internal static class ScatterPatch
    {
        private const float Spread = 42f;

        private static void Prefix(Missile __instance, ref GlobalPosition __0)
        {
            if (!Plugin.InGame || !Plugin.Is(__instance, "Bloom_AcidSac")) return;
            uint id = __instance.persistentID.Id * 2654435761u;
            float turn = (id & 0xffff) / 65535f * Mathf.PI * 2f, reach = Mathf.Sqrt((id >> 16) / 65535f) * Spread;
            __0 += new Vector3(Mathf.Cos(turn) * reach, 0f, Mathf.Sin(turn) * reach);
        }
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
