using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
#if !MERGED
    /// <summary>Stand-alone loader used until the swarm is merged into TheBloom.dll.</summary>
    [BepInPlugin(Guid, "The Bloom Swarm", Version)]
    public class SwarmPlugin : BaseUnityPlugin
    {
        public const string Guid = "nick.nuclearoption.thebloom.swarm";
        public const string Version = SwarmCore.Version;
        internal static ManualLogSource Log => SwarmCore.Log;

        private Harmony harmony;

        private void Awake()
        {
            harmony = new Harmony(Guid);
            SwarmCore.Init(gameObject, Config, Logger, harmony, "");
        }

        private void OnDestroy() => harmony?.UnpatchSelf();
    }
#else
    internal static class SwarmPlugin
    {
        internal static ManualLogSource Log => SwarmCore.Log;
    }
#endif

    /// <summary>
    /// Entry point for the swarm. The stand-alone plugin calls Init from its Awake; once merged,
    /// TheBloom.dll calls it at the end of its own Awake with its Harmony instance and config file.
    /// </summary>
    public static class SwarmCore
    {
        public const string Version = "0.2.0";
        internal static ManualLogSource Log;
        internal static SwarmRunner Runner;

        internal static readonly System.Type[] PatchTypes =
        {
            typeof(BulletPatch), typeof(BlastPatch), typeof(SlowPatch), typeof(AimPatch), typeof(CarrierRadarPatch),
            typeof(CarrierEjectPatch), typeof(CarrierReturnPatch), typeof(CarrierDamagePatch), typeof(CarrierDisablePatch),
            typeof(CarrierFirePatch), typeof(BridgePatch), typeof(ContainerPatch), typeof(SettingsTogglePatch), typeof(SwarmMarkerPatch), typeof(PhysicalMarkerPatch), typeof(BlastCreditPatch), typeof(NukeZonePatch), typeof(SwarmShock), typeof(CarrierSupplyPatch), typeof(PodZoomPatch), typeof(UnitKillCreditPatch), typeof(NukeZoneSeenPatch), typeof(BulletCreditPatch), typeof(LaserCreditPatch), typeof(AeroBreakPatch), typeof(AeroNoBodyPatch), typeof(CarrierAeroPatch), typeof(CarrierFloodPatch), typeof(CarrierSensePatch), typeof(GameTimers), typeof(MissileAimPatch), typeof(LaserAimPatch), typeof(AIStandIns)
        };

        /// <param name="host">GameObject that gets the swarm's update component.</param>
        /// <param name="sectionPrefix">Prefix for config sections, e.g. "Swarm." when sharing a config file.</param>
        public static Harmony HarmonyRef;

        public static void Init(GameObject host, ConfigFile cfg, ManualLogSource log, Harmony harmony, string sectionPrefix)
        {
            Log = log;
            Settings.Bind(cfg, sectionPrefix ?? "");
            foreach (System.Type t in PatchTypes)
            {
                try { harmony.CreateClassProcessor(t).Patch(); }
                catch (System.Exception ex) { Log.LogError($"Patch {t.Name} failed: {ex}"); }
            }
            host.AddComponent<SwarmJoiner>();
            Runner = host.AddComponent<SwarmRunner>();
            HarmonyRef = harmony;
            Log.LogInfo($"The Bloom Swarm {Version} loaded");
        }
    }

    /// <summary>Runs first in each frame so a background crowd step is finished before anything reads it.</summary>
    [DefaultExecutionOrder(-32000)]
    internal class SwarmJoiner : MonoBehaviour
    {
        private void FixedUpdate() { Swarm.Join(); }
        private void Update() { Swarm.Join(); }
    }

    /// <summary>Per-frame driver for the swarm, added to the host plugin's GameObject.</summary>
    [DefaultExecutionOrder(32000)]
    internal class SwarmRunner : MonoBehaviour
    {
        private void FixedUpdate() { Prof.FixedStep(); }

        private void Update()
        {
            if (Time.frameCount > 2) OtherMods.Once(SwarmCore.HarmonyRef);
            Prof.FixedEnd();
            Par.Frame++;
            long t = Prof.Now;
            BloomLog.CheckKeys();
            Director.Tick(Time.deltaTime);
            Prof.Add(Prof.Director, t); t = Prof.Now;
            Demo.Tick();
            Assault.Tick();
            BridgeTest.Tick();
            Overrun.Tick();
            SwarmMarker.Refresh(); HudOutlines.Tick(); KillCredit.Tick(); SwarmShock.Tick(); TheBloom.Swarm.VehicleHold.Tick();
            Nests.Tick(Time.time);
            Prof.Add(Prof.Other, t); t = Prof.Now;
            Waves.Tick();
            Hivemind.Tick();
            Prof.Add(Prof.Waves, t); t = Prof.Now;
            HudTest.Tick();
            Flood.Tick(Time.deltaTime);
            Prof.Add(Prof.Other, t); t = Prof.Now;
            Creep.Tick();
            Prof.Add(Prof.Creep, t); t = Prof.Now;
            CreepRenderer.Tick();
            Prof.Add(Prof.CreepDraw, t); t = Prof.Now;
            Scatter.Tick();
            Scatter.TickPuffs();
            Prof.Add(Prof.Scatter, t); t = Prof.Now;
            try { HiveDrop.Tick(); } catch (System.Exception ex) { SwarmPlugin.Log.LogError("HiveDrop: " + ex.Message); HiveDrop.Cancel(); }
            LockWatch.Tick();
            Prof.Add(Prof.Misc, t);
            Prof.Frame(Time.unscaledDeltaTime, Time.unscaledTime);
        }

        private void LateUpdate()
        {
            Demo.LateTick();
            Assault.LateTick();
            WaveFilm.LateTick();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            long tp = Prof.Now;
            SwarmRenderer.Draw();
            LivingBridges.Draw();
            Prof.Add(Prof.CrowdDraw, tp); tp = Prof.Now;
            FlockRenderer.Draw();
            Prof.Add(Prof.FlockDraw, tp); tp = Prof.Now;
            Scatter.Draw();
            Prof.Add(Prof.ScatterDraw, tp);
            float ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000f / System.Diagnostics.Stopwatch.Frequency;
            Director.DrawMs = Mathf.Lerp(Director.DrawMs, ms, 0.05f);
            Director.FrameMs = Mathf.Lerp(Director.FrameMs, Time.unscaledDeltaTime * 1000f, 0.05f);
            FrameGuard.Tick();
            Swarm.Kick();
        }

        private void OnGUI() { long t = Prof.Now; Swarm.Join(); long t1 = Prof.Now; SwarmMarker.Draw(); BloomLog.Draw(); Waves.Draw(); Waves.DrawCounter(); BloomMenu.Draw(); Prof.GuiTicks += Prof.Now - t1; Prof.GuiJoinTicks += t1 - t; }

        private void OnDestroy() => Swarm.Shutdown();
    }

    internal static class Settings
    {
        public static ConfigEntry<int> LiveCap;
        public static ConfigEntry<int> StressCap;
        public static ConfigEntry<bool> FrameGuardOn;
        public static ConfigEntry<float> MinFps;
        public static ConfigEntry<bool> Garrisons;
        public static ConfigEntry<bool> VehicleHold;
        public static ConfigEntry<bool> Overrun;
        public static ConfigEntry<bool> SwarmOutlines;
        public static ConfigEntry<bool> AIStandInHelp;
        public static ConfigEntry<bool> ImprovedAIPatch;
        public static ConfigEntry<bool> SwarmOutlineMerge;
        public static ConfigEntry<float> SwarmOutlineWidth;
        public static ConfigEntry<bool> ShowCounter;
        public static ConfigEntry<float> PodZoomOut, ScrambleBoost, ScrambleSeconds;
        public static ConfigEntry<int> MaxFlocks;
        public static ConfigEntry<bool> StressMode;
        public static ConfigEntry<int> PackSize;
        public static ConfigEntry<int> MaxPack;
        public static ConfigEntry<bool> DynamicPacks;
        public static ConfigEntry<bool> CreepEnabled;
        public static ConfigEntry<bool> BurrowSpawn;
        public static ConfigEntry<bool> MeleeStrafe;
        public static ConfigEntry<bool> ScatterEnabled;
        public static ConfigEntry<bool> MenuVisible;
        public static ConfigEntry<float> WaiterDamageShare;
        public static ConfigEntry<float> FxDensity;
        public static ConfigEntry<float> CrowdDrawDistance;
        public static ConfigEntry<float> FarSimDistance;
        public static ConfigEntry<bool> AsyncCrowdStep;
        public static ConfigEntry<bool> GroundCache;
        public static ConfigEntry<bool> AsyncCrowdDraw;
        public static ConfigEntry<bool> AsyncPackMoves;
        public static ConfigEntry<bool> AsyncCreepBuild;
        public static ConfigEntry<bool> AsyncScatter;
        public static ConfigEntry<int> WorkerThreads;
        public static ConfigEntry<bool> WorkersYield;
        public static ConfigEntry<bool> CrowdShadowProxy;
        public static ConfigEntry<int> MaxCarriers;
        public static ConfigEntry<float> CarrierRange;
        public static ConfigEntry<float> FullDetailDistance;
        public static ConfigEntry<float> MidDetailDistance;
        public static ConfigEntry<int> ScatterPerCell;
        public static ConfigEntry<float> ScatterRange;
        public static ConfigEntry<float> LethalFall;
        public static ConfigEntry<float> BlastKnockback;
        public static ConfigEntry<bool> ContainersExplode;
        public static ConfigEntry<float> ContainerBlastYield;
        public static ConfigEntry<bool> PreferBloomCarriers;
        public static ConfigEntry<float> CreepHiveGrowth;
        public static ConfigEntry<float> CreepHiveMaxRadius;
        public static ConfigEntry<float> SplitRange;
        public static ConfigEntry<int> PacksPerWave;
        public static ConfigEntry<string> TargetFaction;

        public static ConfigEntry<float> RunSpeed;
        public static ConfigEntry<float> SwimSpeedFactor;
        public static ConfigEntry<float> CreatureRadius;
        public static ConfigEntry<float> RibbonWidth;
        public static ConfigEntry<float> BridgeRibbonWidth;
        public static ConfigEntry<bool> BridgesEnabled;
        public static ConfigEntry<float> BridgeCrawlSpeed;
        public static ConfigEntry<float> BridgeMaxSpan, BridgeMinSpan, BridgeSlotSpacing, BridgeCollapseShare, BridgeBuildersPerSecond, BridgeRebuildDelay;
        public static ConfigEntry<int> BridgeRows, BridgeMaxSites;
        public static ConfigEntry<float> RoutePenalty;
        public static ConfigEntry<int> SolverPasses;

        public static ConfigEntry<float> AggroRange;
        public static ConfigEntry<float> ChaseGiveUpSeconds;
        public static ConfigEntry<float> ClawDamagePerSecond;
        public static ConfigEntry<float> ClawArmorScale;
        public static ConfigEntry<float> MaxClawArmorTier;
        public static ConfigEntry<float> SlowPerClinger;
        public static ConfigEntry<float> SlowFloor;
        public static ConfigEntry<float> CrushSpeed;
        public static ConfigEntry<float> CrushRefMass, CrushCreatureMass;

        public static ConfigEntry<float> CreatureHitPoints;
        public static ConfigEntry<float> PierceTolerance;
        public static ConfigEntry<float> BlastTolerance;

        public static ConfigEntry<float> WaveInterval;
        public static ConfigEntry<KeyboardShortcut> SpawnKey;
        public static ConfigEntry<KeyboardShortcut> ClearKey;
        public static ConfigEntry<KeyboardShortcut> LogKey;
        public static ConfigEntry<KeyboardShortcut> MenuKey;
        public static ConfigEntry<KeyboardShortcut> WaveKey;
        public static ConfigEntry<KeyboardShortcut> FlockKey;
        public static ConfigEntry<KeyboardShortcut> RecordKey;

        public static ConfigEntry<int> FlockSize;
        public static ConfigEntry<float> FlockSpacing;
        public static ConfigEntry<float> FlockSplitDistance;
        public static ConfigEntry<float> FlockSpeed;
        public static ConfigEntry<float> FlockAltitude;
        public static ConfigEntry<float> FlockAirRange;
        public static ConfigEntry<float> FlockDiveInterval;
        public static ConfigEntry<float> FlockStrikeDamage;
        public static ConfigEntry<float> FlockBiteDamage;
        public static ConfigEntry<float> FlockOrbitRadius;
        public static ConfigEntry<float> FlyerHitPoints;
        public static ConfigEntry<bool> PackCarriers;
        public static ConfigEntry<string> PackCarrierVehicle;
        public static ConfigEntry<float> FlyerBlastTolerance;
        public static ConfigEntry<string> CarrierAircraft;

        public static ConfigEntry<string> RecordFolder;
        public static ConfigEntry<int> RecordWidth;
        public static ConfigEntry<int> RecordFps;

        /// <summary>Set by the assault demo for one session; not saved to the config.</summary>
        public static int CapOverride;
        public static int BaseCap => CapOverride > 0 ? CapOverride : (StressMode.Value ? StressCap.Value : LiveCap.Value);
        /// <summary>The cap in force: the configured one, lowered while frames are slow (FrameGuard).</summary>
        public static int Cap => FrameGuardOn != null && !FrameGuardOn.Value ? BaseCap : Mathf.Min(BaseCap, FrameGuard.Limit);
        /// <summary>Creatures per pack, grown with the cap so tens of thousands of creatures still make
        /// a few hundred packs (each pack has one hidden carrier unit the game has to run).</summary>
        public static int PackUnit => Mathf.Clamp(Mathf.Max(PackSize.Value, BaseCap / 160), 4, 1000);
        public static int PackMax => Mathf.Clamp(Mathf.Max(MaxPack.Value, PackUnit * 2), PackUnit, 2500);

        public static void Bind(ConfigFile cfg, string prefix)
        {
            Hivemind.Bind(cfg, prefix);
            MaxFlocks = cfg.Bind(prefix + "Flock", "MaxFlocks", 16, "Most Skate flocks alive at once. Each flock is one hidden aircraft for the game, so more Skates come in bigger flocks past this.");
SwarmOutlineMerge = cfg.Bind(prefix + "Swarm", "HudOutlineMerge", true, "Swarm outlines that are not selected join into one outer perimeter; the selected pack shows its own full shape.");
            AIStandInHelp = cfg.Bind(prefix + "Swarm", "AIStandInHelp", true, "Game AI aircraft keep attacking the swarm pack they are lining up on instead of switching packs every few seconds; packs under attack keep their stand-in unit, report their walking speed for aiming, and hold a steadier aim point. Only touches choices between swarm packs.");
            ImprovedAIPatch = cfg.Bind(prefix + "Compat", "ImprovedAIPatch", true, "Only used when the Aircraft Survivability and Gunnery AI Improvements mod is installed: that mod leaves Bloom aircraft to the stock AI and does not count Bloom units as air defences or fighters to avoid. Vanilla units are unchanged.");
                        SwarmOutlines = cfg.Bind(prefix + "Swarm", "HudOutlines", true, "Swarm packs and flocks show on the HUD as a wobbling outline around the ground they cover instead of a diamond.");
            ScrambleBoost = cfg.Bind(prefix + "Swarm", "ScrambleSpeed", 2f, "Speed multiplier for a pack after one of its creatures is killed.");
            ScrambleSeconds = cfg.Bind(prefix + "Swarm", "ScrambleSeconds", 8f, "How long a pack scrambles after its last loss, s.");
            PodZoomOut = cfg.Bind(prefix + "Swarm", "PodZoomOut", 1f, "Targeting camera framing of a swarm pack, as a multiple of the ground the pack covers. Higher shows more around it.");
            ShowCounter = cfg.Bind(prefix + "Swarm", "ShowWaveCounter", true, "Wave, Bloom alive and your kills in the top corner, in the cockpit view only.");
            SwarmOutlineWidth = cfg.Bind(prefix + "Swarm", "HudOutlineWidth", 3f, "Line weight of the swarm outlines, as a multiple of the HUD's runway line.");
            Overrun = cfg.Bind(prefix + "Swarm", "Overrun", true, "The Bloom capture airbases and depots they have cleared of defenders, and keep a garrison there.");
            VehicleHold = cfg.Bind(prefix + "Swarm", "VehicleHold", true, "AI ground vehicles fighting the Bloom stop and fire from where they are once a swarm pack is within 120% of their weapon range, instead of driving into it.");
            Garrisons = cfg.Bind(prefix + "Swarm", "Garrisons", true, "Packs leave part of their number behind on ground they have won, roaming slowly and fighting what comes close.");
            MinFps = cfg.Bind(prefix + "Performance", "MinFrameRate", 30f, "Frame rate the Bloom tries to keep: new creatures wait below it, and far unseen ones are removed well below it.");
            FrameGuardOn = cfg.Bind(prefix + "Performance", "FrameGuard", true, "Lower the creature cap while frames are slow, so the game never runs in slow motion. Turn off only for stress tests.");
            LiveCap = cfg.Bind(prefix + "Swarm", "LiveCap", 200, "Most swarm creatures alive at once in normal play.");
            StressCap = cfg.Bind(prefix + "Swarm", "StressCap", 800, "Most swarm creatures alive at once when StressMode is on.");
            StressMode = cfg.Bind(prefix + "Swarm", "StressMode", false, "Use StressCap instead of LiveCap.");
            PackSize = cfg.Bind(prefix + "Swarm", "CreaturesPerPack", 100, "Creatures per pack (10 to 200). One hidden carrier unit per pack is what radar, lock-on and the AI see.");
            MaxPack = cfg.Bind(prefix + "Swarm", "MaxPackInOpenGround", 400, "Packs merge up to this size in open ground with no enemy near.");
            PreferBloomCarriers = cfg.Bind(prefix + "Pack", "PreferBloomCarriers", true, "Use the Bloom_PackCarrier and Bloom_FlockCarrier units from The Bloom when they are installed, else the stock stand-ins below.");
            ContainersExplode = cfg.Bind(prefix + "Targets", "ContainersExplode", true, "Supply containers and pallets blow up when destroyed, killing nearby creatures.");
            ContainerBlastYield = cfg.Bind(prefix + "Targets", "ContainerBlastYield", 3f, "Blast size of an exploding container against the swarm.");
            LethalFall = cfg.Bind(prefix + "Physics", "LethalFallMetres", 9f, "Creatures that fall further than this die on landing.");
            BlastKnockback = cfg.Bind(prefix + "Physics", "BlastKnockback", 1f, "How hard blasts throw creatures and bodies around (0 = off).");
            MeleeStrafe = cfg.Bind(prefix + "Swarm", "MeleeStrafe", true, "Creatures in a fight break off, strafe sideways and lunge back in, and the ones waiting for room circle the target.");
            BurrowSpawn = cfg.Bind(prefix + "Swarm", "BurrowSpawn", true, "New creatures dig up out of the ground and Skates burst up from it, instead of appearing.");
            WaiterDamageShare = cfg.Bind(prefix + "Combat", "SecondRingDamageShare", 0.35f, "Creatures crowding round a target in the second ring claw at this fraction of a clinging creature's rate.");
            MenuVisible = cfg.Bind(prefix + "Menu", "ShowBloomMenu", false, "Show the Bloom menu (also switched in the game's gameplay settings).");
            FxDensity = cfg.Bind(prefix + "Effects", "GooAndDustAmount", 1f, "Amount of goo, blood and dust particles (0 to 1). Lower it to protect the frame rate.");
            MaxCarriers = cfg.Bind(prefix + "Performance", "MaxHiddenCarrierUnits", 90, "Most hidden stand-in units for packs and flocks (what the game's AI, radar and lock-on see). Only packs near a fight get one.");
            CarrierRange = cfg.Bind(prefix + "Performance", "CarrierRange", 5000f, "Packs within this distance of a defender get a hidden stand-in unit (so they can be locked and shot at from range), m.");
            AsyncCrowdStep = cfg.Bind(prefix + "Performance", "AsyncCrowdStep", true, "Run the crowd step on worker threads while the game draws the frame. Creature moves show one frame later.");
            GroundCache = cfg.Bind(prefix + "Performance", "GroundCache", true, "Creatures read the ground height from a cached grid that is filled once per patch of ground, instead of one physics ray per creature every other frame.");
            AsyncCrowdDraw = cfg.Bind(prefix + "Performance", "AsyncCrowdDraw", true, "The background crowd step also sorts the creatures for drawing, so the main thread only hands the lists to the renderer. Needs AsyncCrowdStep.");
            AsyncPackMoves = cfg.Bind(prefix + "Performance", "AsyncPackMoves", true, "The background crowd step also works out where every creature wants to go (marching places, melee slots). Needs AsyncCrowdStep.");
            AsyncCreepBuild = cfg.Bind(prefix + "Performance", "AsyncCreepBuild", true, "Creep patches are rebuilt on a worker thread and shown a frame or two later.");
            AsyncScatter = cfg.Bind(prefix + "Performance", "AsyncScatter", true, "The coral and rock on the creep are laid out on a worker thread once a second.");
            WorkerThreads = cfg.Bind(prefix + "Performance", "WorkerThreads", 0, "How many threads one of the swarm's background loops may use. 0 uses every processor. A lower number leaves more of the processor to the game's own drawing and jobs.");
            Par.SetThreads(WorkerThreads.Value);
            WorkerThreads.SettingChanged += (o, e) => Par.SetThreads(WorkerThreads.Value);
            WorkersYield = cfg.Bind(prefix + "Performance", "WorkersYield", false, "The swarm's background loops run at a lower thread priority, so the game's own drawing and physics jobs get a processor first when both want one.");
            Par.LowPriority = WorkersYield.Value;
            Par.MainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            WorkersYield.SettingChanged += (o, e) => Par.LowPriority = WorkersYield.Value;
            CrowdShadowProxy = cfg.Bind(prefix + "Performance", "CrowdShadowProxy", false, "Shadows of nearby creatures are cast by the simpler model with a quarter of the animation frames. Less work for the graphics card; the shadows are a little less exact.");
            FarSimDistance = cfg.Bind(prefix + "Performance", "FarSimDistance", 1500f, "Packs further than this from every camera, and not fighting, move every 4th frame (0 = always every frame).");
            FullDetailDistance = cfg.Bind(prefix + "Performance", "FullDetailDistance", 350f, "Crowd creatures closer than this are drawn with the full model and shadows.");
            MidDetailDistance = cfg.Bind(prefix + "Performance", "MidDetailDistance", 1400f, "Crowd creatures closer than this (and past FullDetailDistance) use the simpler model; further out the simplest.");
            CrowdDrawDistance = cfg.Bind(prefix + "Swarm", "CrowdDrawDistance", 6000f, "Crowd creatures are drawn out to this distance from the camera, in metres.");
            ScatterEnabled = cfg.Bind(prefix + "Creep", "Scatter", true, "Coral and Bloom rock grow on creep that has been there a while, denser the older it is. Decoration only, no collision.");
            ScatterPerCell = cfg.Bind(prefix + "Creep", "ScatterPerCell", 8, "Most coral and rock pieces on each 20 m creep cell once it is old.");
            ScatterRange = cfg.Bind(prefix + "Creep", "ScatterRange", 2500f, "Coral and rock pieces are drawn out to this distance from the camera, in metres.");
            CreepEnabled = cfg.Bind(prefix + "Creep", "Enabled", true, "Grow and draw Bloom creep on the ground.");
            CreepHiveGrowth = cfg.Bind(prefix + "Creep", "HiveGrowthMetresPerSecond", 1.0f, "How fast creep spreads outward from a hive.");
            CreepHiveMaxRadius = cfg.Bind(prefix + "Creep", "HiveMaxRadius", 600f, "Furthest creep reaches from a hive, in metres.");
            DynamicPacks = cfg.Bind(prefix + "Swarm", "DynamicPacks", true, "Merge packs in open ground, split them near enemies and on bridges.");
            SplitRange = cfg.Bind(prefix + "Swarm", "SplitRange", 1500f, "Big packs split into normal packs when an enemy is this close, m.");
            PacksPerWave = cfg.Bind(prefix + "Swarm", "PacksPerWave", 4, "Packs spawned by one wave.");
            TargetFaction = cfg.Bind(prefix + "Swarm", "TargetFaction", "", "Faction the Bloom attacks. Empty means the local player's faction, or the faction with the most units when spectating.");

            RunSpeed = cfg.Bind(prefix + "Movement", "RunSpeed", 9f, "Creature run speed on land, m/s.");
            SwimSpeedFactor = cfg.Bind(prefix + "Movement", "SwimSpeedFactor", 0.35f, "Speed multiplier in water.");
            CreatureRadius = cfg.Bind(prefix + "Movement", "CreatureRadius", 0.9f, "Sphere radius used for crowd spacing, m.");
            RibbonWidth = cfg.Bind(prefix + "Movement", "RibbonWidth", 12f, "Width of a pack's column along a road, m.");
            BridgeRibbonWidth = cfg.Bind(prefix + "Movement", "BridgeRibbonWidth", 5f, "Column width on bridges, m.");
            BridgesEnabled = cfg.Bind(prefix + "Bridges", "Enabled", true, "Packs build living bridges out of their own bodies over water that roads only get round with a long detour, and over destroyed road bridges.");
            BridgeMaxSpan = cfg.Bind(prefix + "Bridges", "MaxSpan", 3500f, "Widest water a living bridge spans, m.");
            BridgeMinSpan = cfg.Bind(prefix + "Bridges", "MinSpan", 30f, "Narrower water than this is just swum, m.");
            BridgeRows = cfg.Bind(prefix + "Bridges", "Rows", 5, "Creatures side by side in the core of a living bridge (more cling to the edges near the shores and here and there along it).");
            BridgeSlotSpacing = cfg.Bind(prefix + "Bridges", "Spacing", 4.5f, "Metres between bodies along a living bridge (a creature is about 10 m long, so they overlap).");
            BridgeCollapseShare = cfg.Bind(prefix + "Bridges", "CollapseShare", 0.25f, "Share of a living bridge's bodies that must be killed before it collapses and everything in it and on it drowns.");
            BridgeBuildersPerSecond = cfg.Bind(prefix + "Bridges", "BuildersPerSecond", 10f, "Creatures a waiting pack sends out into its bridge each second.");
            BridgeCrawlSpeed = cfg.Bind(prefix + "Bridges", "CrawlSpeed", 20f, "How fast builders scramble out over the bodies already in place, m/s (they swim at under half that past the end).");
            BridgeRebuildDelay = cfg.Bind(prefix + "Bridges", "RebuildDelay", 20f, "Seconds after a collapse before the swarm starts the bridge again.");
            BridgeMaxSites = cfg.Bind(prefix + "Bridges", "MaxBridges", 6, "Most living bridges (built or being built) at once.");
            RoutePenalty = cfg.Bind(prefix + "Movement", "RoutePenalty", 0.12f, "Extra route cost per pack already on a road, so packs spread over parallel roads.");
            SolverPasses = cfg.Bind(prefix + "Movement", "SolverPasses", 3, "Crowd spacing passes per frame.");

            AggroRange = cfg.Bind(prefix + "Combat", "AggroRange", 600f, "Packs break off their route to attack targets inside this range, m.");
            ChaseGiveUpSeconds = cfg.Bind(prefix + "Combat", "ChaseGiveUpSeconds", 60f, "A pack that has not reached its target after this long gives up on it.");
            ClawDamagePerSecond = cfg.Bind(prefix + "Combat", "ClawDamagePerSecond", 2.5f, "Damage per second from one clinging creature on an armour tier 0 target.");
            if (Mathf.Approximately(ClawDamagePerSecond.Value, 1.25f)) ClawDamagePerSecond.Value = 2.5f; // old default: tanks barely took damage
            ClawArmorScale = cfg.Bind(prefix + "Combat", "ClawArmorScale", 1f, "Claw damage is divided by (1 + armorTier x this).");
            MaxClawArmorTier = cfg.Bind(prefix + "Combat", "MaxClawArmorTier", 4f, "Buildings above this armour tier are ignored by small creatures.");
            SlowPerClinger = cfg.Bind(prefix + "Combat", "SlowPerClinger", 0.1f, "Vehicle speed lost per clinging creature.");
            SlowFloor = cfg.Bind(prefix + "Combat", "SlowFloor", 0.15f, "Vehicles keep at least this fraction of their speed.");
            CrushSpeed = cfg.Bind(prefix + "Combat", "CrushSpeed", 5f, "A vehicle of CrushReferenceMass crushes creatures under it above this speed, m/s. Heavier vehicles crush at lower speed, lighter ones need more (0.4x to 4x).");
            CrushRefMass = cfg.Bind(prefix + "Combat", "CrushReferenceMass", 20000f, "Vehicle mass (kg, from the unit definition) that crushes at exactly CrushSpeed.");
            CrushCreatureMass = cfg.Bind(prefix + "Combat", "CrushCreatureMass", 400f, "Each creature crushed slows the vehicle as if it hit this much mass (kg), so a vehicle deep in a swarm drops below its crush speed and can only push its way out.");

            CreatureHitPoints = cfg.Bind(prefix + "Creature", "HitPoints", 100f, "Small creature hit points.");
            PierceTolerance = cfg.Bind(prefix + "Creature", "PierceTolerance", 1.5f, "Bullet damage is divided by this.");
            BlastTolerance = cfg.Bind(prefix + "Creature", "BlastTolerance", 0.25f, "Blast damage is divided by this. Lower means wider kill radius.");

            WaveInterval = cfg.Bind(prefix + "Waves", "WaveInterval", 0f, "Seconds between automatic waves at the last spawn point. 0 turns automatic waves off.");
            SpawnKey = cfg.Bind(prefix + "Keys", "SpawnWave", new KeyboardShortcut(KeyCode.F9), "Spawn a wave on the ground where the camera looks.");
            ClearKey = cfg.Bind(prefix + "Keys", "ClearSwarm", new KeyboardShortcut(KeyCode.F9, KeyCode.LeftShift), "Remove every swarm creature.");
            LogKey = cfg.Bind(prefix + "Keys", "BloomLog", new KeyboardShortcut(KeyCode.F10), "Show or hide the Bloom Log.");
            MenuKey = cfg.Bind(prefix + "Keys", "BloomMenu", new KeyboardShortcut(KeyCode.F7, KeyCode.LeftShift), "Show or hide the Bloom menu.");
            FlockKey = cfg.Bind(prefix + "Keys", "SpawnFlock", new KeyboardShortcut(KeyCode.F8, KeyCode.LeftShift), "Spawn a Skate flock 3 km out, heading for the nearest target.");
            RecordKey = cfg.Bind(prefix + "Keys", "Record", new KeyboardShortcut(KeyCode.F11, KeyCode.LeftShift), "Start or stop recording frames.");

            FlockSize = cfg.Bind(prefix + "Flock", "FlockSize", 40, "Skates per flock.");
FlockSplitDistance = cfg.Bind(prefix + "Flock", "SplitDistance", 350f, "A flock spread wider than this from its centre (m) splits in two. Split flocks may go over the flock cap. 0 = never split.");
                        FlockSpacing = cfg.Bind(prefix + "Flock", "Spacing", 14f, "Typical distance between Skates in a flock, m.");
            FlockSpeed = cfg.Bind(prefix + "Flock", "Speed", 42f, "Flock cruise speed, m/s.");
            FlockAltitude = cfg.Bind(prefix + "Flock", "Altitude", 220f, "Flock height above ground on the way in, m.");
            FlockAirRange = cfg.Bind(prefix + "Flock", "AirTargetRange", 5000f, "Flocks go after enemy aircraft and helicopters within this range, m.");
            FlockDiveInterval = cfg.Bind(prefix + "Flock", "DiveInterval", 0.5f, "Average seconds between attack dives from one flock.");
            FlockStrikeDamage = cfg.Bind(prefix + "Flock", "StrikeDamage", 25f, "Impact damage when a Skate slams into an aircraft (it dies doing it).");
            FlockBiteDamage = cfg.Bind(prefix + "Flock", "BiteDamage", 4f, "Impact damage per diving bite on a ground unit.");
            FlockOrbitRadius = cfg.Bind(prefix + "Flock", "OrbitRadius", 550f, "Flocks circle their target at this radius, m.");
            FlyerHitPoints = cfg.Bind(prefix + "Flock", "HitPoints", 60f, "Skate hit points. One 30 mm hit is about 260.");
            PackCarriers = cfg.Bind(prefix + "Pack", "Carriers", true, "Give each ground pack a hidden stand-in vehicle so defenders, artillery and aircraft can target it.");
            PackCarrierVehicle = cfg.Bind(prefix + "Pack", "CarrierVehicle", "Truck2-L", "jsonKey of the unarmed vehicle that stands in for a ground pack.");
            FlyerBlastTolerance = cfg.Bind(prefix + "Flock", "BlastTolerance", 0.12f, "Blast damage to Skates is divided by this. 0.12 lets an AeroSentry flak burst kill Skates within about 8 m.");
            CarrierAircraft = cfg.Bind(prefix + "Flock", "CarrierAircraft", "COIN", "jsonKey of the hidden stock aircraft (COIN is the CI-22 Cricket) that stands in for a flock so air defences can lock it.");

            RecordFolder = cfg.Bind(prefix + "Record", "Folder", "", "Where recorded frames go. Empty means BloomFrames next to the game.");
            RecordWidth = cfg.Bind(prefix + "Record", "Width", 1280, "Recorded frame width; height follows the screen's aspect.");
            RecordFps = cfg.Bind(prefix + "Record", "Fps", 30, "Frames per second of game time while recording.");

            WaveKey = cfg.Bind(prefix + "Keys", "ToggleAutoWaves", new KeyboardShortcut(KeyCode.F10, KeyCode.LeftShift), "Start or stop automatic waves at the last spawn point.");
        }
    }
}
