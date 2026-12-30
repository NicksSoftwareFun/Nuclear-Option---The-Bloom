using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace TheBloom
{
    [BepInPlugin("nick.nuclearoption.thebloom", "The Bloom", "0.1.72")]
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static Plugin Self;
        internal static BepInEx.Configuration.ConfigEntry<bool> OneBody, AiGas;

        private void Awake()
        {
            Log = Logger;
            Self = this;
            OneBody = Config.Bind("Performance", "OneBodyFlyers", true, "Bloom flyers near the camera keep one physics body instead of one for every part.");
            AiGas = Config.Bind("Gas", "AiPilotsTakeGas", true, "AI pilots carry the gas versions of the Kingpin and the PAB-125 when the Bloom is on the map.");
            var h = new Harmony("nick.nuclearoption.thebloom");
            foreach (var t in new[] { typeof(LegPatch), typeof(SwimPatch), typeof(StandOffPatch), typeof(MarchPatch), typeof(IdleFlyerPatch), typeof(DustPatch), typeof(BitePatch), typeof(BoulderPatch), typeof(GlobPatch), typeof(BuildingPatch), typeof(DeathPatch), typeof(NewHivePatch), typeof(CopyHivePatch), typeof(HivePanelPatch), typeof(LostTargetPatch), typeof(ClosedSidePatch), typeof(MissionTextPatch), typeof(MissionListPatch), typeof(ClosedSideSetPatch), typeof(NameTextPatch), typeof(NameHqPatch), typeof(PanelNamePatch), typeof(SidePatch), typeof(SideLabelPatch), typeof(SideLabelPatch2), typeof(FlyerPatch), typeof(NoEjectPatch), typeof(NoFlarePatch), typeof(OneBodyPatch), typeof(NoJammerPatch), typeof(DropPatch), typeof(SacPatch), typeof(DepotPatch), typeof(SupplyPatch), typeof(ScatterPatch), typeof(MenuPicturePatch), typeof(LoadingPicturePatch), typeof(ShotPatch), typeof(SkateStartPatch), typeof(SkateSeekerPatch), typeof(SkateFlarePatch), typeof(SkateAlarmPatch), typeof(EmergePatch), typeof(RightingPatch), typeof(HangarMenuPatch), typeof(DonateMenuPatch), typeof(SideModelPatch), typeof(SideStartPatch), typeof(SideMissionPatch), typeof(SideNetPatch), typeof(SideIndexPatch), typeof(SideBoardPatch), typeof(SideEntryPatch), typeof(SideSavePatch), typeof(SideFilterPatch), typeof(SideBothPatch), typeof(GunPodListPatch), typeof(GunPodShellPatch), typeof(GunPodLoadPatch), typeof(GunPodPickPatch), typeof(GunPodOfferPatch), typeof(GunPodTurretPatch), typeof(GasListPatch), typeof(GasBurstPatch), typeof(GasSpawnPatch), typeof(GasPickPatch), typeof(GasOfferPatch), typeof(GasTargetPatch), typeof(PitMatPatch), typeof(WaterShellPatch), typeof(WaterMissilePatch), typeof(DreadmawWaterPatch), typeof(WarbellBuoyancyPatch), typeof(EventContentPatch) }.Concat(NodePatches.All).Concat(new[] { typeof(VoiceStartPatch), typeof(VoiceDeathPatch), typeof(VoicePainPatch), typeof(VoiceTargetPatch), typeof(VoiceMoodPatch), typeof(VoiceBitePatch), typeof(VoiceStompPatch), typeof(VoiceEmergePatch), typeof(CrumbleSoundPatch), typeof(RubbleSoundPatch), typeof(PoofSoundPatch), typeof(SplatSoundPatch) }))
            {
                try { h.CreateClassProcessor(t).Patch(); }
                catch (Exception e) { Logger.LogError("The Bloom: " + t.Name + " failed: " + e.Message); }
            }
#if MERGED
            Swarm.SwarmCore.Init(gameObject, Config, Logger, h, "Swarm.");
#endif
            Logger.LogInfo("The Bloom loaded");
        }

        private void Update() { FactionDress.Tick(); EventContent.Tick(); }

        internal static bool Is(Unit u, string key) => u != null && u.definition != null && u.definition.jsonKey == key;
        internal static bool InGame => GameManager.gameState == GameState.SinglePlayer || GameManager.gameState == GameState.Multiplayer;
    }

    // Added to a Bloom animal the first time it moves. Feeds its speed to the animator so the feet keep up with the ground.
    internal class Beast : MonoBehaviour
    {
        // ground speed in m/s at which the walk and run clips look right at normal rate
        private static readonly Dictionary<string, float[]> Gait = new Dictionary<string, float[]>
        {
            { "Bloom_Skitter", new[] { 3.75f, 3f, 16f, 11f } },
            { "Bloom_Lobber", new[] { 3.2f, 2.2f, 0f, 0f } },
            { "Bloom_Ironback", new[] { 3.3f, 1.8f, 0f, 0f } },
            { "Bloom_Matron", new[] { 9.5f, 3.2f, 0f, 0f } },
            { "Bloom_Plower", new[] { 4.8f, 3.5f, 26f, 14f } },
            { Roost.Key, new[] { 2.9f, 2f, 0f, 0f } },
            { "Bloom_Snapjaw", new[] { 14f, 4f, 0f, 0f } },
            { "Bloom_BrineTyrant", new[] { 12f, 4f, 0f, 0f } },
            { "Bloom_Tusker", new[] { 2.7f, 2.7f, 13.6f, 9f } },
            { Spewer.Key, new[] { 3.4f, 3.4f, 0f, 0f } },
            { "Bloom_Dreadmaw", new[] { 7.5f, 7.5f, 0f, 0f } },
            { "Bloom_Warbell", new[] { 4f, 4f, 0f, 0f } },
        };
        private static readonly int Speed = Animator.StringToHash("speed"), Pace = Animator.StringToHash("pace"), Attack = Animator.StringToHash("attack");
        private static readonly Dictionary<Unit, Beast> all = new Dictionary<Unit, Beast>();
        private Animator anim;
        private float[] gait;
        private float shown, nextAttack;

        internal static Beast Of(Unit u)
        {
            if (all.TryGetValue(u, out var b)) return b;
            if (u.definition != null && u.definition.jsonKey != null && Gait.TryGetValue(u.definition.jsonKey, out var g))
            {
                b = u.gameObject.AddComponent<Beast>();
                b.gait = g;
                Bleed.On(u);
                b.anim = u.GetComponentInChildren<Animator>();
                if (b.anim != null) b.anim.Play("Move", 0, UnityEngine.Random.value);
                b.melee = Melee.On(u, b);
                Roost.Of(u);
                Crush.On(u);
                Spewer.On(u, b);
                Tusker.On(u, b);
                Dreadmaw.On(u, b);
                Warbell.On(u);
            }
            all[u] = b;
            return b;
        }

        private float roll;
        // a dead swimmer turns belly up around the waterline while its hull floods
        internal void RollOver()
        {
            if (anim == null || roll >= 1f) return;
            float before = Mathf.SmoothStep(0f, 1f, roll);
            roll = Mathf.Min(1f, roll + Time.deltaTime / 6f);
            anim.transform.Rotate(0f, 0f, (Mathf.SmoothStep(0f, 1f, roll) - before) * 165f, Space.Self);
        }

        // speed of the legs while it runs out of a hive or digs itself out
        internal float Pour;
        // speed of the legs in close combat, where it also moves sideways
        internal float Stride;
        private Melee melee;
        internal bool Fighting => melee != null && melee.Busy;
        internal Vector3 Push => push;
        internal bool Has(string clip) => anim != null && anim.HasState(0, Animator.StringToHash(clip));

        // plays a whole body attack, or the bite of the head when the model has no such clip
        internal void Act(string clip)
        {
            if (anim == null) return;
            if (Has(clip)) anim.CrossFadeInFixedTime(clip, 0.08f, 0);
            else if (clip != "Charge") anim.SetTrigger(Attack);
        }

        private float stepping, stepPace;
        // -1 steps to the left, 1 to the right and 0 goes back to walking. natural is the sideways speed of the clip in m/s
        internal void Sidestep(float way, float natural)
        {
            stepPace = natural;
            if (way == stepping || anim == null || !Has("StrafeL")) return;
            stepping = way;
            anim.CrossFadeInFixedTime(way < 0f ? "StrafeL" : way > 0f ? "StrafeR" : "Move", 0.2f, 0);
        }

        internal void Move(float speed)
        {
            if (anim == null) return;
            if (Mathf.Max(Pour, Stride) > Mathf.Abs(speed)) speed = Mathf.Max(Pour, Stride);
            shown = Mathf.Lerp(shown, Mathf.Abs(speed), 6f * Time.deltaTime);
            float natural = gait[0];
            if (gait[3] > 0f) natural = Mathf.Lerp(gait[0], gait[2], Mathf.InverseLerp(gait[1], gait[3], shown));
            if (stepping != 0f) natural = stepPace;
            anim.SetFloat(Speed, shown);
            anim.SetFloat(Pace, shown < 0.4f ? 1f : Mathf.Clamp(shown / natural, 0.6f, 5f));
        }

        internal void Bite()
        {
            if (anim == null || Time.time < nextAttack) return;
            nextAttack = Time.time + 1.1f;
            anim.SetTrigger(Attack);
        }

        // A hurt animal scrambles: it runs twice as fast until eight seconds have passed without another hit.
        private const float Scramble = 2f, ScrambleTime = 8f;
        private float hurt = -100f;
        private bool scrambling;
        internal float Haste => scrambling ? Scramble : 1f;

        internal void Hurt()
        {
            hurt = Time.time;
            if (!scrambling) Rush(true);
        }

        private void Rush(bool on)
        {
            if (self == null) return;
            var job = jobs(self);
            if (!job.IsCreated) return;
            scrambling = on;
            ref var f = ref job.Ref();
            f.topSpeedOnroad = onroad(self) * Haste;
            f.topSpeedOffroad = offroad(self) * Haste;
            f.acceleration = pull(self) * Haste;
        }
        private static readonly AccessTools.FieldRef<GroundVehicle, NuclearOption.Jobs.PtrAllocation<NuclearOption.Jobs.GroundVehicleFields>> jobs = AccessTools.FieldRefAccess<GroundVehicle, NuclearOption.Jobs.PtrAllocation<NuclearOption.Jobs.GroundVehicleFields>>("JobFields");
        private static readonly AccessTools.FieldRef<GroundVehicle, float> onroad = AccessTools.FieldRefAccess<GroundVehicle, float>("topSpeedOnroad"), offroad = AccessTools.FieldRefAccess<GroundVehicle, float>("topSpeedOffroad"), pull = AccessTools.FieldRefAccess<GroundVehicle, float>("acceleration");

        // A beast stops beside its prey instead of walking into it, and edges sideways away from its neighbours.
        internal bool Holding { get; private set; }
        private GroundVehicle self;
        private Vector3 push;
        private float nextLook, half;

        private void FixedUpdate()
        {
            if (self == null) { self = GetComponent<GroundVehicle>(); if (self == null) { enabled = false; return; } half = GetComponent<BoxCollider>().size.x * 0.5f; }
            if (self.disabled) { enabled = false; self.rb.linearDamping = 4f; self.rb.angularDamping = 4f; if (anim != null) Plugin.Self.StartCoroutine(Fall(anim, half, transform.right.y > 0f ? 1f : -1f, Clear())); return; }
            if (transform.up.y < 0.4f && !self.rb.isKinematic) self.rb.MoveRotation(Quaternion.RotateTowards(self.rb.rotation, Quaternion.FromToRotation(transform.up, Vector3.up) * self.rb.rotation, 90f * Time.fixedDeltaTime));
            if (Time.time >= nextLook) { nextLook = Time.time + 0.4f; Look(); if (scrambling && Time.time - hurt > ScrambleTime) Rush(false); }
            if (self.rb.isKinematic) return;
            if (Pour > 0f) Holding = true; // it cannot march off before it is out
            if (melee != null && melee.Busy) { Holding = true; return; } // it moves itself
            if (push != Vector3.zero) self.rb.AddForce(push, ForceMode.Acceleration);
            // it brakes hard in the last few metres so that it stops beside a hull and not against it
            if (Holding) { Vector3 v = self.rb.linearVelocity; v.y = 0f; self.rb.AddForce(Vector3.ClampMagnitude(-v * 4f, 18f), ForceMode.Acceleration); }
        }

        // how far a dying beast has to slide so that its body does not lie on a vehicle
        private Vector3 Clear()
        {
            Vector3 way = Vector3.zero;
            foreach (var u in UnitRegistry.allUnits)
            {
                if (u == null || u == self || !(u is GroundVehicle) || Of(u) != null) continue;
                Vector3 gap = transform.position - u.transform.position;
                gap.y = 0f;
                float need = u.maxRadius + self.definition.length * 0.45f - gap.magnitude;
                if (need > 0f) way += (gap.sqrMagnitude > 0.1f ? gap.normalized : transform.right) * need;
            }
            return Vector3.ClampMagnitude(way, 9f);
        }

        // A dead beast tips onto its side, lies there for a while and sinks into the ground.
        private static IEnumerator Fall(Animator body, float thick, float side, Vector3 slide)
        {
            Transform t = body.transform;
            Vector3 from = t.localPosition;
            Quaternion stand = t.localRotation;
            for (float k = 0f; k < 1f; k += Time.deltaTime / 0.9f)
            {
                if (t == null) yield break;
                body.speed = 1f - k;
                float e = k * k;
                t.localRotation = Quaternion.Euler(0f, 0f, 84f * side * e) * stand;
                t.localPosition = from + Vector3.up * (thick * e) + t.parent.InverseTransformVector(slide * Mathf.SmoothStep(0f, 1f, k));
                yield return null;
            }
            yield return new WaitForSeconds(3f);
            if (t == null) yield break;
            // the game hides and removes the unit five seconds after its death, so the body leaves it first
            t.SetParent(Datum.origin, true);
            foreach (var r in t.GetComponentsInChildren<Renderer>()) if (r.name.EndsWith("_LOD1")) r.enabled = false;
            yield return new WaitForSeconds(25f);
            for (float k = 0f; k < 1f; k += Time.deltaTime / 12f)
            {
                if (t == null) yield break;
                t.position += Vector3.down * (thick * 3f * Time.deltaTime / 12f);
                yield return null;
            }
            if (t != null) Destroy(t.gameObject);
        }

        private void Look()
        {
            Vector3 at = transform.position;
            float reach = self.definition.length * 0.5f;
            Holding = false;
            push = Vector3.zero;
            foreach (var u in Herd.Near(at, 40f))
            {
                if (u == self || u.NetworkHQ == null) continue;
                Vector3 gap = at - u.transform.position;
                gap.y = 0f;
                float d = gap.magnitude;
                if (d > 40f) continue;
                if (u.NetworkHQ != self.NetworkHQ) { if (d < reach + u.maxRadius + 4f) { Holding = true; if (d < reach + u.maxRadius) push += gap.normalized * 9f; } continue; }
                float want = reach + u.definition.length * 0.5f;
                if (d > want) continue;
                Vector3 side = Vector3.ProjectOnPlane(gap, transform.forward);
                side.y = 0f;
                if (side.sqrMagnitude < 0.01f) side = transform.right * (self.persistentID.Id % 2 == 0 ? 1f : -1f);
                push += side.normalized * (6f * (1f - d / want));
            }
            push = Vector3.ClampMagnitude(push, 10f);
        }

        private void OnDestroy()
        {
            var u = GetComponent<Unit>();
            if (!ReferenceEquals(u, null)) all.Remove(u);
        }
    }

    [HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.AnimateWheels))]
    internal static class LegPatch
    {
        private static void Prefix(GroundVehicle __instance, float speed)
        {
            var b = Beast.Of(__instance);
            if (b != null) b.Move(speed);
        }
    }

    [HarmonyPatch(typeof(Ship), "Update")]
    internal static class SwimPatch
    {
        // a dead swimmer goes limp while it sinks
        private static void Postfix(Ship __instance)
        {
            var b = Beast.Of(__instance);
            if (b == null) return;
            b.Move(__instance.disabled ? 0f : __instance.speed);
            if (__instance.disabled) b.RollOver();
        }
    }

    [HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.GetTopSpeed))]
    internal static class StandOffPatch
    {
        private static void Postfix(GroundVehicle __instance, ref float __result)
        {
            var b = Beast.Of(__instance);
            if (b != null) __result = b.Holding ? 0.5f : __result * b.Haste;
        }
    }

    // feet raise far less dust than tracks do
    [HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.ContactDustParticles))]
    internal static class DustPatch
    {
        private static bool Prefix(GroundVehicle __instance) => Beast.Of(__instance) == null || UnityEngine.Random.value < 0.05f;
    }

    [HarmonyPatch(typeof(Gun), "SpawnBullet")]
    internal static class BitePatch
    {
        private static readonly AccessTools.FieldRef<Weapon, Unit> unit = AccessTools.FieldRefAccess<Weapon, Unit>("attachedUnit");
        private static void Postfix(Gun __instance)
        {
            var g = unit(__instance);
            if (g == null) return;
            var f = Flyer.Of(g);
            if (f != null) { f.Shoot(__instance.name.EndsWith("Quills")); return; }
            var b = Beast.Of(g);
            if (b != null) b.Bite();
        }
    }

    // A boulder that reaches the ground becomes a hive. One broken in the air detonates without a ground hit and leaves nothing.
    [HarmonyPatch(typeof(Missile), nameof(Missile.Detonate))]
    internal static class BoulderPatch
    {
        private static void Prefix(Missile __instance, bool hitTerrain, ref bool __state)
        {
            __state = !__instance.disabled && hitTerrain && Plugin.Is(__instance, "Bloom_HiveBoulder");
        }

        private static void Postfix(Missile __instance, bool hitTerrain, bool __state)
        {
            if (Plugin.Is(__instance, Mortar.Glob))
            {
                Gore.Burst(__instance.transform.position, Vector3.zero, 30f); // a splash of acid as high as a house
                Gore.Spores(__instance.transform.position + Vector3.up * 2f, 3f);
                if (hitTerrain) AcidPool.Make(__instance.transform.position, __instance);
                return;
            }
            if (!Plugin.Is(__instance, "Bloom_HiveBoulder")) return;
            if (!__state) { Plugin.Log.LogInfo("Hive boulder broken up in flight at " + __instance.GlobalPosition().AsVector3()); return; }
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
            if (!Encyclopedia.i.TryGetPrefab("Bloom_Hive", out var prefab)) { Plugin.Log.LogError("Bloom_Hive is not registered"); return; }
            Vector3 at = __instance.transform.position;
            if (!Ground.Find(at, out var hit)) return;
            Vector3 face = Vector3.forward;
            var foe = Ground.NearestFoe(__instance.NetworkHQ, hit.point);
            if (foe != null) face = foe.transform.position - hit.point;
            face.y = 0f;
            if (face.sqrMagnitude < 1f) face = Vector3.forward;
            var flight = __instance.GetComponent<BoulderFlight>();
            Plugin.Self.StartCoroutine(Land(prefab, hit.point.ToGlobalPosition(), Quaternion.LookRotation(face), __instance.NetworkHQ, flight != null ? flight.Settings : null));
        }

        // the impact blast is still spreading when the boulder detonates and would kill a hive placed right away
        private static IEnumerator Land(GameObject prefab, GlobalPosition at, Quaternion facing, FactionHQ hq, HiveSettings settings)
        {
            yield return new WaitForSeconds(2.5f);
            if (!Plugin.InGame || NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) yield break;
            var hive = NetworkSceneSingleton<Spawner>.i.SpawnBuilding(prefab, at, facing, hq, null, null, false, null);
            hive.gameObject.AddComponent<HiveOrders>().Settings = settings;
            Plugin.Log.LogInfo("Hive landed at " + at.AsVector3() + ", unit " + hive.persistentID);
        }
    }

    [HarmonyPatch(typeof(Missile), "OnStartClient")]
    internal static class GlobPatch
    {
        private static void Postfix(Missile __instance)
        {
            if (!Plugin.InGame || GameManager.IsHeadless) return;
            Wake.On(__instance);
            if (Plugin.Is(__instance, Mortar.Glob)) __instance.gameObject.AddComponent<GlobLook>();
        }
    }

    [HarmonyPatch(typeof(Building), "OnStartClient")]
    internal static class BuildingPatch
    {
        private static void Postfix(Building __instance)
        {
            if (!Plugin.InGame) return;
            if (Plugin.Is(__instance, "Bloom_Hive")) __instance.gameObject.AddComponent<HiveGrowth>();
            if (__instance.definition != null && __instance.definition.jsonKey.StartsWith("Bloom_")) __instance.StartCoroutine(Crumble.Prepare(__instance.transform));
            if (__instance.IsServer && (Plugin.Is(__instance, "Bloom_Hive") || Plugin.Is(__instance, "Bloom_Nest") || Plugin.Is(__instance, HiveSettings.Brood) || Plugin.Is(__instance, HiveSettings.Warren) || Plugin.Is(__instance, HiveSettings.Rookery))) __instance.gameObject.AddComponent<HiveWaves>();
            if (Plugin.Is(__instance, "Bloom_Reef")) __instance.gameObject.AddComponent<ReefHurler>();
            if (Plugin.Is(__instance, Mortar.Key)) __instance.gameObject.AddComponent<Mortar>();
            // the jet took a helicopter's tail off with its first hits (Nick 12-29): less than half the old damage, set once on the shared shot data
            if (Plugin.Is(__instance, "Bloom_AcidSprayer"))
                foreach (var gun in __instance.GetComponentsInChildren<Gun>(true))
                    if (gun.info != null && gun.info.pierceDamage > 120f) { gun.info.pierceDamage = 110f; gun.info.blastDamage = 0.05f; Plugin.Log.LogInfo($"Acid Sprayer jet ({gun.info.name}): pierce 110, blast 0.05"); }
        }
    }

    internal static class Ground
    {
        private static readonly RaycastHit[] hits = new RaycastHit[16];

        // terrain only, so rocks, buildings and the hive itself are ignored
        internal static bool Find(Vector3 at, out RaycastHit best)
        {
            best = default;
            int n = Physics.RaycastNonAlloc(new Vector3(at.x, at.y + 400f, at.z), Vector3.down, hits, 3000f, PhysicsLayers.StaticsMask);
            bool found = false;
            for (int i = 0; i < n; i++)
                if (hits[i].collider.sharedMaterial == GameAssets.i.terrainMaterial && (!found || hits[i].point.y > best.point.y)) { best = hits[i]; found = true; }
            return found;
        }

        internal static bool Flat(Vector3 at, float radius, float limit)
        {
            for (int i = 0; i < 8; i++)
                if (!Find(at + Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * radius, out var hit) || Mathf.Abs(hit.point.y - at.y) > limit) return false;
            return true;
        }

        internal static Unit NearestFoe(FactionHQ hq, Vector3 at)
        {
            Unit best = null;
            float d = float.MaxValue;
            foreach (var u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq || !(u is GroundVehicle)) continue;
                float q = (u.transform.position - at).sqrMagnitude;
                if (q < d) { d = q; best = u; }
            }
            return best;
        }
    }

    // settings a reef hands to the hive it threw
    internal class HiveOrders : MonoBehaviour
    {
        internal HiveSettings Settings;
    }

    // The animals that come out of a hive or a nest, beside those its depot builds from the faction's supplies.
    internal class HiveWaves : MonoBehaviour
    {
        private static readonly string[][] Mixes =
        {
            new[] { "Bloom_Skitter" },
            // big ones first
            new[] { "Bloom_Matron", "Bloom_Ironback", "Bloom_Skitter", "Bloom_Skitter", "Bloom_Skitter", "Bloom_Lobber", "Bloom_Plower", "Bloom_Skitter", "Bloom_Skitter", "Bloom_Ironback", "Bloom_Skitter", "Bloom_Lobber", "Bloom_Skitter", "Bloom_Roostback", "Bloom_Skitter" },
            new[] { "Bloom_Matron", "Bloom_Plower", "Bloom_Roostback", "Bloom_Ironback", "Bloom_Ironback", "Bloom_Lobber", "Bloom_Skitter" },
        };
        private static readonly string[][] SeaMixes =
        {
            new[] { "Bloom_Snapjaw" },
            new[] { "Bloom_BrineTyrant", "Bloom_Snapjaw", "Bloom_Snapjaw" },
        };
        private static readonly string[][] AirMixes =
        {
            new[] { "Bloom_Quillback" },
            new[] { "Bloom_GreatSkate", "Bloom_Quillback", "Bloom_Quillback" },
        };
        private readonly List<Unit> alive = new List<Unit>();
        private int born, turn;

        private IEnumerator Start()
        {
            var hive = GetComponent<Building>();
            var orders = GetComponent<HiveOrders>();
            bool sea = Plugin.Is(hive, HiveSettings.Brood);
            HiveSettings s = orders != null ? orders.Settings : HiveSettings.Read(hive.SavedUnit as SavedBuilding);
            bool warren = Plugin.Is(hive, HiveSettings.Warren), rookery = Plugin.Is(hive, HiveSettings.Rookery), nest = Plugin.Is(hive, HiveSettings.Nest);
            var told = WaveSwitch.Of(hive);
            if (s == null && (sea || warren || rookery)) s = HiveSettings.Default(hive.definition.jsonKey); // these have no depot to fall back on
            // a hive from a mission without settings only uses its depot, until a mission node orders waves
            bool own = s != null || orders != null;
            if (s == null)
            {
                s = HiveSettings.Default(hive.definition.jsonKey);
                if (orders != null) { s["wave"] = 13; s["every"] = 0; s["alive"] = 30; s["mix"] = 1; }
            }
            if (!own || (orders == null && s["hold"] != 0)) told.On = false;
            float due = Time.time + Mathf.Max(orders != null ? 6f : own ? s["first"] : 1f, 1f);
            bool single = false; // the only wave of a hive without repeats has been sent
            while (!hive.disabled)
            {
                yield return new WaitForSeconds(0.25f);
                int every = told.Get(s, "every");
                told.Finished = told.Get(s, "wave") <= 0 || (single && every <= 0);
                bool extra = told.Extra > 0;
                if (!extra && (!told.On || told.Finished || Time.time < due)) continue;
                if (extra) told.Extra--; else single = true;
                int size = told.Get(s, "wave"), mix = s["mix"];
                if (size <= 0) continue;
                int wave = ++told.Sent;
                for (int i = 0; i < size && !hive.disabled && (extra || told.On); i++)
                {
                    alive.RemoveAll(u => u == null || u.disabled);
                    if (alive.Count >= told.Get(s, "alive")) break;
                    int before = alive.Count;
                    if (sea) Swim(hive, SeaMixes[mix], i); else if (rookery) Launch(hive, AirMixes[mix], i); else if (warren || nest) March(hive, Mixes[mix], i); else Hatch(hive, Mixes[mix], i);
                    for (int k = before; k < alive.Count; k++) told.Animals.Add(new KeyValuePair<int, Unit>(wave, alive[k]));
                    yield return new WaitForSeconds(sea || rookery ? 4f : 0.7f);
                }
                told.Animals.RemoveAll(a => a.Value == null || a.Value.disabled);
                every = told.Get(s, "every");
                if (!extra) due = Time.time + Mathf.Max(every, 1f);
            }
        }

        // two in three come out of the mouth, the others dig themselves out beside the hive
        private void Hatch(Building hive, string[] mix, int i)
        {
            // the eggs of the big ones grow beside the hive, out of the way of the rest
            string kind = mix[i % mix.Length];
            bool egg = kind == "Bloom_Matron" || kind == "Bloom_Ironback" || kind == "Bloom_Plower" || kind == Roost.Key;
            float yaw = (i % 2 == 0 ? 1f : -1f) * (egg || i % 3 == 2 ? 75f + i % 13 * 7f : 8f + i % 13 * 3.6f), reach = hive.definition.length * 0.5f + 12f + i % 3 * 11f;
            Quaternion way = Quaternion.Euler(0f, transform.eulerAngles.y + yaw, 0f);
            if (!Encyclopedia.i.TryGetPrefab(mix[i % mix.Length], out var prefab) || !Ground.Find(transform.position + way * Vector3.forward * reach, out var hit) || hit.point.y <= Datum.LocalSeaY) return;
            float up = prefab.GetComponent<Unit>().definition.spawnOffset.y;
            var g = NetworkSceneSingleton<Spawner>.i.SpawnVehicle(prefab, hit.point.ToGlobalPosition() + Vector3.up * up, way, Vector3.zero, hive.NetworkHQ, null, 1f, false, null);
            g.MoveFromDepot();
            alive.Add(g);
            Count(hive);
        }

        private List<Transform> gates, holes;

        private List<Transform> Exits(params string[] kinds)
        {
            var found = new List<Transform>();
            foreach (Transform t in transform) if (t.name.EndsWith("_exit")) foreach (var k in kinds) if (t.name.StartsWith(k)) found.Add(t);
            return found;
        }

        // The animals run out of all the tunnels in turn. Only the great gates in the middle are wide enough for the big ones.
        private void March(Building warren, string[] mix, int i)
        {
            string kind = mix[i % mix.Length];
            if (gates == null) { gates = Exits("Main"); holes = Exits("Side", "Main"); }
            var ways = kind == "Bloom_Skitter" || kind == "Bloom_Lobber" ? holes : gates;
            if (ways.Count == 0 || !Encyclopedia.i.TryGetPrefab(kind, out var prefab)) return;
            Transform exit = ways[turn++ % ways.Count];
            var def = prefab.GetComponent<Unit>().definition;
            for (int k = 0; k < 9; k++)
            {
                Vector3 p = exit.position + exit.forward * (4f + k / 3 * 12f) + exit.right * ((k % 3 == 1 ? 1f : k % 3 == 2 ? -1f : 0f) * 9f);
                if (!Ground.Find(p, out var hit) || hit.point.y <= Datum.LocalSeaY || Taken(hit.point, def)) continue;
                var g = NetworkSceneSingleton<Spawner>.i.SpawnVehicle(prefab, hit.point.ToGlobalPosition() + Vector3.up * def.spawnOffset.y, Quaternion.Euler(0f, exit.eulerAngles.y, 0f), Vector3.zero, warren.NetworkHQ, null, 1f, false, null);
                g.MoveFromDepot();
                alive.Add(g);
                Count(warren);
                return;
            }
        }

        // Quillbacks leave through the arches, a Great Skate through the great hall in the middle.
        private void Launch(Building rookery, string[] mix, int i)
        {
            bool great = mix[i % mix.Length] == "Bloom_GreatSkate";
            var ways = Exits(great ? "GreatSkate" : "Quillback");
            if (ways.Count == 0 || !Encyclopedia.i.TryGetPrefab(mix[i % mix.Length], out var prefab)) return;
            Transform exit = ways[turn++ % ways.Count];
            Vector3 way = exit.forward;
            way.y = 0f;
            way.Normalize();
            Vector3 p = exit.position + way * (great ? 14f : 8f) + Vector3.up * (great ? 22f : 4f);
            Quaternion facing = Quaternion.LookRotation(way) * Quaternion.Euler(great ? -18f : 0f, 0f, 0f);
            var a = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, prefab, null, 1f, default, p.ToGlobalPosition(), facing, facing * Vector3.forward * (great ? 120f : 15f), null, rookery.NetworkHQ, null, 0.8f, 0.8f);
            alive.Add(a);
            Count(rookery);
        }

        private bool Taken(Vector3 at, UnitDefinition def)
        {
            foreach (var u in alive) if (u != null && !u.disabled && (u.transform.position - at).magnitude < (u.definition.length + def.length) * 0.45f) return true;
            return false;
        }

        // Swimmers come up beside the reef, on the side facing the enemy, where the water is deep enough and nothing else is swimming.
        private void Swim(Building reef, string[] mix, int i)
        {
            if (!Encyclopedia.i.TryGetPrefab(mix[i % mix.Length], out var prefab)) return;
            var def = prefab.GetComponent<Unit>().definition;
            Unit foe = null;
            foreach (var u in UnitRegistry.allUnits)
                if (u is Ship && !u.disabled && u.NetworkHQ != null && u.NetworkHQ != reef.NetworkHQ && (foe == null || (u.transform.position - transform.position).sqrMagnitude < (foe.transform.position - transform.position).sqrMagnitude)) foe = u;
            Vector3 to = foe != null ? foe.transform.position - transform.position : transform.forward;
            float yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, reach = reef.definition.length * 0.5f + def.length * 0.5f + 12f;
            for (int k = 0; k < 12; k++)
            {
                Quaternion way = Quaternion.Euler(0f, yaw + (k % 2 == 0 ? 1f : -1f) * 30f * ((k + 1) / 2), 0f);
                Vector3 p = transform.position + way * Vector3.forward * reach;
                p.y = Datum.LocalSeaY;
                if (Ground.Find(p, out var bed) && bed.point.y > Datum.LocalSeaY - 12f) continue;
                if (Taken(p, def)) continue;
                var at = p.ToGlobalPosition() + Vector3.up * def.spawnOffset.y;
                var ship = NetworkSceneSingleton<Spawner>.i.SpawnShip(prefab, at, way, reef.NetworkHQ, null, 0.8f, false);
                alive.Add(ship);
                Put(ship, at, way);
                StartCoroutine(Settle(ship, at, way));
                Count(reef);
                return;
            }
        }

        // The game only sets the transform of a new ship. Its body can still hold the prefab's own spot and pull the animal to the middle of the loaded area.
        private static void Put(Ship ship, GlobalPosition at, Quaternion way)
        {
            Vector3 p = at.ToLocalPosition();
            ship.transform.SetPositionAndRotation(p, way);
            ship.rb.position = p;
            ship.rb.rotation = way;
            Physics.SyncTransforms();
        }

        private static IEnumerator Settle(Ship ship, GlobalPosition at, Quaternion way)
        {
            for (int i = 0; i < 5; i++)
            {
                yield return new WaitForFixedUpdate();
                if (ship == null || ship.disabled) yield break;
                if ((ship.transform.position - at.ToLocalPosition()).magnitude < 40f) continue;
                Plugin.Log.LogInfo(ship.definition.unitName + " was moved back to the reef");
                Put(ship, at, way);
                ship.rb.linearVelocity = Vector3.zero;
                ship.rb.angularVelocity = Vector3.zero;
            }
        }

        private void Count(Building hive)
        {
            if (++born % 10 == 0 || Plugin.Is(hive, HiveSettings.Brood)) Plugin.Log.LogInfo(hive.definition.unitName + " " + hive.persistentID + " has sent " + born + " animals, " + alive.Count + " alive");
        }
    }

    // Once an author has set waves on a hive or a nest, only those waves come out of it.
    [HarmonyPatch(typeof(VehicleDepot), nameof(VehicleDepot.TrySpawnVehicle))]
    internal static class DepotPatch
    {
        private static readonly Dictionary<VehicleDepot, bool> waves = new Dictionary<VehicleDepot, bool>();
        private static bool Native(UnitDefinition d) => d.jsonKey != null && d.jsonKey.StartsWith("Bloom_");

        private static bool Prefix(VehicleDepot __instance, VehicleDefinition vehicleDefinition, ref bool __result)
        {
            // The game sends a side's reserves out of whichever of its depots is free, so animals walked out of vehicle depots far in the rear, and
            // tanks could drive out of a hive. A depot only sends out its own kind. The reserve waits when none is left.
            var house = __instance.attachedUnit;
            if (Plugin.InGame && vehicleDefinition != null && house != null && house.definition != null && Native(vehicleDefinition) != Native(house.definition)) { __result = false; return false; }
            if (!waves.TryGetValue(__instance, out bool own))
            {
                foreach (var gone in new List<VehicleDepot>(waves.Keys)) if (gone == null) waves.Remove(gone);
                var b = __instance.attachedUnit as Building;
                var s = b == null || !Plugin.InGame ? null : HiveSettings.Read(b.SavedUnit as SavedBuilding);
                if (s == null && b != null && b.TryGetComponent<HiveOrders>(out var orders)) s = orders.Settings;
                waves[__instance] = own = s != null && s["wave"] > 0;
            }
            if (own) __result = false;
            return !own;
        }
    }

    // Bloom flyers only join a side when the mission says so. Mods that hand out aircraft by weight class must not give them to anyone, and players cannot pick them.
    [HarmonyPatch(typeof(FactionHQ), "OnMissionLoad")]
    internal static class SupplyPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(FactionHQ __instance, Mission mission)
        {
            if (!Plugin.InGame || !__instance.IsServer || mission == null || Encyclopedia.i == null) return;
            mission.GetFactionFromHq(__instance, out var side);
            foreach (var d in Encyclopedia.i.aircraft)
            {
                if (d == null || d.jsonKey == null || !d.jsonKey.StartsWith("Bloom_")) continue;
                int listed = 0;
                if (side != null && side.supplies != null) foreach (var s in side.supplies) if (s != null && s.UnitType == d.jsonKey) listed += s.Count;
                int now = __instance.GetUnitSupply(d);
                if (now != listed) { __instance.ModifyUnitSupply(d, listed - now); Plugin.Log.LogInfo(__instance.faction.factionName + ": " + d.jsonKey + " supply set from " + now + " to the mission's " + listed); }
                if (listed == 0 && !__instance.restrictedAircraft.Contains(d.jsonKey)) __instance.restrictedAircraft.Add(d.jsonKey);
            }
        }
    }

    // Lays the growth and the coral on the terrain and lets them spread outward from the rock.
    internal class HiveGrowth : MonoBehaviour
    {
        private const float SpreadTime = 45f;
        private bool instant;

        private static readonly AccessTools.FieldRef<VehicleDepot, Transform> door = AccessTools.FieldRefAccess<VehicleDepot, Transform>("spawnTransform");

        private IEnumerator Start()
        {
            var depot = GetComponent<VehicleDepot>();
            // on a slope the doorway can end up under the ground
            if (depot != null && door(depot) != null && Ground.Find(door(depot).position, out var step)) door(depot).position = step.point;
            var props = transform.Find("props");
            if (props == null) yield break;
            var list = new List<Transform>();
            foreach (Transform t in props) list.Add(t);
            list.Sort((a, b) => a.localPosition.sqrMagnitude.CompareTo(b.localPosition.sqrMagnitude));
            var full = new Vector3[list.Count];
            for (int i = 0; i < list.Count; i++) { full[i] = list[i].localScale; list[i].gameObject.SetActive(false); }
            float far = list.Count > 0 ? list[list.Count - 1].localPosition.magnitude : 1f, begin = Time.timeSinceLevelLoad;
            instant = begin < 5f;
            var growing = new List<int>();
            int next = 0;
            while (next < list.Count || growing.Count > 0)
            {
                float now = Time.timeSinceLevelLoad - begin;
                if (next < list.Count && (instant || now > SpreadTime * list[next].localPosition.magnitude / far))
                {
                    var t = list[next];
                    if (Place(t)) { t.gameObject.SetActive(true); if (instant) t.localScale = full[next]; else growing.Add(next); }
                    next++;
                }
                for (int k = growing.Count - 1; k >= 0; k--)
                {
                    int i = growing[k];
                    float s = Mathf.MoveTowards(list[i].localScale.x / full[i].x, 1f, Time.deltaTime / 6f);
                    list[i].localScale = full[i] * s;
                    if (s >= 1f) growing.RemoveAt(k);
                }
                yield return null;
            }
        }

        private bool Place(Transform t)
        {
            if (!Ground.Find(t.position, out var hit) || hit.point.y < Datum.LocalSeaY) return false;
            float sink = t.localPosition.y;
            t.position = new Vector3(t.position.x, hit.point.y + sink, t.position.z);
            if (t.name == "BloomGrowth")
            {
                foreach (var mf in t.GetComponentsInChildren<MeshFilter>(true)) Drape(mf, hit.point.y);
                return true;
            }
            t.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, hit.normal), 0.6f) * Quaternion.Euler(0f, t.eulerAngles.y, 0f);
            if (!instant) t.localScale *= 0.05f;
            return true;
        }

        private static void Drape(MeshFilter mf, float baseY)
        {
            var mesh = mf.mesh;
            var v = mesh.vertices;
            var m = mf.transform.localToWorldMatrix;
            var inv = mf.transform.worldToLocalMatrix;
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 w = m.MultiplyPoint3x4(v[i]);
                if (Ground.Find(w, out var hit)) w.y += hit.point.y - baseY;
                v[i] = inv.MultiplyPoint3x4(w);
            }
            mesh.vertices = v;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
        }
    }

    // The arm turns in its crater, winds up, lets go of the boulder and puts it on a low arc to a spot on land in front of the enemy.
    // Without its arm the reef throws nothing.
    internal class ReefHurler : MonoBehaviour
    {
        private const float ReleaseAt = 0.776f, Reload = 40f, Elevation = 30f, MaxRange = 20000f, StandOff = 700f;
        private Building unit;
        private Animator anim;
        private Transform held, arm;
        private HiveSettings settings;

        private IEnumerator Start()
        {
            unit = GetComponent<Building>();
            anim = GetComponentInChildren<Animator>();
            foreach (var t in GetComponentsInChildren<Transform>()) if (t.name == "held") held = t;
            arm = transform.Find("arm");
            if (arm != null)
            {
                unit.onDisableUnit += Drop;
                var part = arm.GetComponent<UnitPart>();
                if (part != null) part.onApplyDamage += d => { if (d.hitPoints <= 0f && arm != null) { Plugin.Log.LogInfo(unit.unitName + " lost its arm"); Drop(unit); } };
            }
            if (held == null || NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) yield break;
            settings = HiveSettings.Read(unit.SavedUnit as SavedBuilding);
            var s = settings ?? HiveSettings.Default(HiveSettings.Reef);
            int throws = s["count"];
            var told = WaveSwitch.Of(unit);
            if (s["hold"] != 0) told.On = false;
            float due = Time.time + s["throw"];
            for (int n = 0; !unit.disabled && arm != null;)
            {
                bool extra = told.Extra > 0;
                told.Finished = n >= throws;
                if (!extra && (!told.On || n >= throws || Time.time < due)) { yield return new WaitForSeconds(0.5f); continue; }
                if (!PickSpot(out var spot)) { yield return new WaitForSeconds(15f); continue; }
                if (extra) told.Extra--; else n++;
                yield return Throw(spot);
                due = Time.time + s["again"];
            }
        }

        private void Drop(Unit _)
        {
            if (arm == null) return;
            var a = arm;
            arm = null;
            if (Plugin.InGame) ArmFall.On(a);
        }

        private void OnDestroy() { if (unit != null) unit.onDisableUnit -= Drop; }

        private bool PickSpot(out Vector3 spot)
        {
            spot = default;
            var foe = Ground.NearestFoe(unit.NetworkHQ, transform.position);
            if (foe == null) return false;
            Vector3 f = foe.transform.position, back = transform.position - f;
            back.y = 0f;
            float gap = back.magnitude;
            back /= Mathf.Max(gap, 1f);
            for (int i = 0; i < 60; i++)
            {
                float d = Mathf.Min(StandOff, gap * 0.6f) * UnityEngine.Random.Range(0.8f, 1.25f);
                Vector3 p = f + Quaternion.Euler(0f, UnityEngine.Random.Range(-15f - i * 2f, 15f + i * 2f), 0f) * back * d;
                if (!Ground.Find(p, out var hit) || hit.point.y < Datum.LocalSeaY + 3f || hit.normal.y < 0.97f) continue;
                if ((hit.point - transform.position).magnitude > MaxRange || !Ground.Flat(hit.point, 30f, 3f)) continue;
                spot = hit.point;
                return true;
            }
            return false;
        }

        private IEnumerator Throw(Vector3 spot)
        {
            var aim = spot.ToGlobalPosition();
            Vector3 dir = spot - transform.position;
            dir.y = 0f;
            Quaternion from = arm.rotation, to = Quaternion.LookRotation(dir);
            float turn = Mathf.Max(Quaternion.Angle(from, to) / 18f, 1f);
            for (float t = 0f; t < 1f && arm != null; t += Time.deltaTime / turn) { arm.rotation = Quaternion.Slerp(from, to, Mathf.SmoothStep(0f, 1f, t)); yield return null; }
            if (arm == null) yield break;
            Plugin.Log.LogInfo($"{unit.unitName}: arm turned {Quaternion.Angle(from, arm.rotation):0} degrees, throwing");
            anim.SetTrigger("fling");
            // the hand opens in the middle of the swing, when it moves fastest: read from the clip itself, so the rock always leaves with it
            var culling = anim.cullingMode;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            for (float t = 0f; t < 12f && arm != null && !unit.disabled; t += Time.deltaTime)
            {
                var now = anim.GetCurrentAnimatorStateInfo(0);
                if (now.IsName("Fling") && now.normalizedTime >= ReleaseAt) break;
                yield return new WaitForEndOfFrame();
            }
            if (anim != null) anim.cullingMode = culling;
            if (unit.disabled || arm == null) yield break;
            if (Encyclopedia.i.TryGetPrefab("Bloom_HiveBoulder", out var prefab))
            {
                Vector3 p = held.position, target = aim.ToLocalPosition(), flat = target - p;
                float drop = p.y - target.y;
                flat.y = 0f;
                float x = flat.magnitude, a = Elevation * Mathf.Deg2Rad, g = -Physics.gravity.y;
                float v = Mathf.Sqrt(g * x * x / (2f * Mathf.Cos(a) * Mathf.Cos(a) * (x * Mathf.Tan(a) + drop)));
                Vector3 vel = flat / x * (v * Mathf.Cos(a)) + Vector3.up * (v * Mathf.Sin(a));
                held.gameObject.SetActive(false);
                var rock = NetworkSceneSingleton<Spawner>.i.SpawnMissile(prefab, p, Quaternion.LookRotation(vel), vel, null, unit);
                rock.gameObject.AddComponent<BoulderFlight>().Begin(rock, vel, settings);
                Plugin.Log.LogInfo($"Reef threw a boulder {x:0} m at {v:0} m/s, flight time {x / (v * Mathf.Cos(a)):0} s, aimed at {aim.AsVector3()}");
            }
            yield return new WaitForSeconds(Reload);
            if (!unit.disabled && arm != null) held.gameObject.SetActive(true);
        }
    }

    // Keeps the boulder on its arc against wind and drag, and turns it slowly.
    internal class BoulderFlight : MonoBehaviour
    {
        private Missile rock;
        private Vector3 velocity;
        private Transform mesh;
        private float wide;

        internal HiveSettings Settings { get; private set; }

        internal void Begin(Missile m, Vector3 v, HiveSettings s)
        {
            Settings = s;
            rock = m;
            velocity = v;
            mesh = transform.Find("rock");
            wide = TryGetComponent<CapsuleCollider>(out var c) ? c.radius : 0f;
        }

        private void FixedUpdate()
        {
            if (rock == null || rock.disabled) { enabled = false; return; }
            velocity += Physics.gravity * Time.fixedDeltaTime;
            rock.rb.linearVelocity = velocity;
            // the rock is so wide that it would skid along on its sides: the game only looks a few metres ahead of its middle
            if (wide < 6f || !rock.LocalSim || !rock.IsArmed() || velocity.y > 0f) return;
            Vector3 p = transform.position, way = velocity.normalized;
            if (!Physics.Linecast(p, p + way * (wide * 1.6f) + velocity * Time.fixedDeltaTime, out var hit, PhysicsLayers.StaticsMask)) return;
            enabled = false;
            transform.position = hit.point;
            rock.rb.position = hit.point;
            rock.Detonate(hit.normal, false, hit.point.y > Datum.LocalSeaY);
        }

        private void Update()
        {
            if (Plugin.Is(rock, Mortar.Glob)) { if (mesh != null && velocity.sqrMagnitude > 1f) mesh.rotation = Quaternion.LookRotation(velocity); } // nose first
            else if (mesh != null) mesh.Rotate(new Vector3(0.8f, 0.25f, 0.1f), 40f * Time.deltaTime, Space.World);
        }
    }
}
