using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    [BepInPlugin(Guid, "The Bloom Swarm", Version)]
    [DefaultExecutionOrder(32000)]
    public class SwarmPlugin : BaseUnityPlugin
    {
        public const string Guid = "nick.nuclearoption.thebloom.swarm";
        public const string Version = "0.2.0";

        internal static SwarmPlugin Instance;
        internal static ManualLogSource Log;

        private Harmony harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            Settings.Bind(Config);
            harmony = new Harmony(Guid);
            foreach (System.Type t in new[] { typeof(BulletPatch), typeof(BlastPatch), typeof(SlowPatch), typeof(AimPatch), typeof(CarrierRadarPatch), typeof(CarrierEjectPatch), typeof(CarrierReturnPatch), typeof(CarrierDamagePatch), typeof(CarrierDisablePatch), typeof(CarrierFirePatch), typeof(BridgePatch), typeof(ContainerPatch) })
            {
                try { harmony.CreateClassProcessor(t).Patch(); }
                catch (System.Exception ex) { Log.LogError($"Patch {t.Name} failed: {ex}"); }
            }
            Log.LogInfo($"The Bloom Swarm {Version} loaded");
        }

        private void Update()
        {
            BloomLog.CheckKeys();
            Director.Tick(Time.deltaTime);
            Demo.Tick();
            Assault.Tick();
            Creep.Tick();
            CreepRenderer.Tick();
            LockWatch.Tick();
        }

        private void LateUpdate()
        {
            Demo.LateTick();
            Assault.LateTick();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            SwarmRenderer.Draw();
            FlockRenderer.Draw();
            float ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000f / System.Diagnostics.Stopwatch.Frequency;
            Director.DrawMs = Mathf.Lerp(Director.DrawMs, ms, 0.05f);
            Director.FrameMs = Mathf.Lerp(Director.FrameMs, Time.unscaledDeltaTime * 1000f, 0.05f);
        }

        private void OnGUI()
        {
            BloomLog.Draw();
        }

        private void OnDestroy()
        {
            harmony?.UnpatchSelf();
            Swarm.Shutdown();
        }
    }

    internal static class Settings
    {
        public static ConfigEntry<int> LiveCap;
        public static ConfigEntry<int> StressCap;
        public static ConfigEntry<bool> StressMode;
        public static ConfigEntry<int> PackSize;
        public static ConfigEntry<int> MaxPack;
        public static ConfigEntry<bool> DynamicPacks;
        public static ConfigEntry<bool> CreepEnabled;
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

        public static ConfigEntry<float> CreatureHitPoints;
        public static ConfigEntry<float> PierceTolerance;
        public static ConfigEntry<float> BlastTolerance;

        public static ConfigEntry<float> WaveInterval;
        public static ConfigEntry<KeyboardShortcut> SpawnKey;
        public static ConfigEntry<KeyboardShortcut> ClearKey;
        public static ConfigEntry<KeyboardShortcut> LogKey;
        public static ConfigEntry<KeyboardShortcut> WaveKey;
        public static ConfigEntry<KeyboardShortcut> FlockKey;
        public static ConfigEntry<KeyboardShortcut> RecordKey;

        public static ConfigEntry<int> FlockSize;
        public static ConfigEntry<float> FlockSpacing;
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
        public static int Cap => CapOverride > 0 ? CapOverride : (StressMode.Value ? StressCap.Value : LiveCap.Value);

        public static void Bind(ConfigFile cfg)
        {
            LiveCap = cfg.Bind("Swarm", "LiveCap", 200, "Most swarm creatures alive at once in normal play.");
            StressCap = cfg.Bind("Swarm", "StressCap", 800, "Most swarm creatures alive at once when StressMode is on.");
            StressMode = cfg.Bind("Swarm", "StressMode", false, "Use StressCap instead of LiveCap.");
            PackSize = cfg.Bind("Swarm", "CreaturesPerPack", 100, "Creatures per pack (10 to 200). One hidden carrier unit per pack is what radar, lock-on and the AI see.");
            MaxPack = cfg.Bind("Swarm", "MaxPackInOpenGround", 400, "Packs merge up to this size in open ground with no enemy near.");
            PreferBloomCarriers = cfg.Bind("Pack", "PreferBloomCarriers", true, "Use the Bloom_PackCarrier and Bloom_FlockCarrier units from The Bloom when they are installed, else the stock stand-ins below.");
            ContainersExplode = cfg.Bind("Targets", "ContainersExplode", true, "Supply containers and pallets blow up when destroyed, killing nearby creatures.");
            ContainerBlastYield = cfg.Bind("Targets", "ContainerBlastYield", 3f, "Blast size of an exploding container against the swarm.");
            CreepEnabled = cfg.Bind("Creep", "Enabled", true, "Grow and draw Bloom creep on the ground.");
            CreepHiveGrowth = cfg.Bind("Creep", "HiveGrowthMetresPerSecond", 1.0f, "How fast creep spreads outward from a hive.");
            CreepHiveMaxRadius = cfg.Bind("Creep", "HiveMaxRadius", 600f, "Furthest creep reaches from a hive, in metres.");
            DynamicPacks = cfg.Bind("Swarm", "DynamicPacks", true, "Merge packs in open ground, split them near enemies and on bridges.");
            SplitRange = cfg.Bind("Swarm", "SplitRange", 1500f, "Big packs split into normal packs when an enemy is this close, m.");
            PacksPerWave = cfg.Bind("Swarm", "PacksPerWave", 4, "Packs spawned by one wave.");
            TargetFaction = cfg.Bind("Swarm", "TargetFaction", "", "Faction the Bloom attacks. Empty means the local player's faction, or the faction with the most units when spectating.");

            RunSpeed = cfg.Bind("Movement", "RunSpeed", 9f, "Creature run speed on land, m/s.");
            SwimSpeedFactor = cfg.Bind("Movement", "SwimSpeedFactor", 0.35f, "Speed multiplier in water.");
            CreatureRadius = cfg.Bind("Movement", "CreatureRadius", 0.9f, "Sphere radius used for crowd spacing, m.");
            RibbonWidth = cfg.Bind("Movement", "RibbonWidth", 12f, "Width of a pack's column along a road, m.");
            BridgeRibbonWidth = cfg.Bind("Movement", "BridgeRibbonWidth", 8f, "Column width on bridges, m.");
            RoutePenalty = cfg.Bind("Movement", "RoutePenalty", 0.12f, "Extra route cost per pack already on a road, so packs spread over parallel roads.");
            SolverPasses = cfg.Bind("Movement", "SolverPasses", 3, "Crowd spacing passes per frame.");

            AggroRange = cfg.Bind("Combat", "AggroRange", 600f, "Packs break off their route to attack targets inside this range, m.");
            ChaseGiveUpSeconds = cfg.Bind("Combat", "ChaseGiveUpSeconds", 60f, "A pack that has not reached its target after this long gives up on it.");
            ClawDamagePerSecond = cfg.Bind("Combat", "ClawDamagePerSecond", 1.25f, "Damage per second from one clinging creature on an armour tier 0 target.");
            ClawArmorScale = cfg.Bind("Combat", "ClawArmorScale", 1f, "Claw damage is divided by (1 + armorTier x this).");
            MaxClawArmorTier = cfg.Bind("Combat", "MaxClawArmorTier", 4f, "Buildings above this armour tier are ignored by small creatures.");
            SlowPerClinger = cfg.Bind("Combat", "SlowPerClinger", 0.1f, "Vehicle speed lost per clinging creature.");
            SlowFloor = cfg.Bind("Combat", "SlowFloor", 0.15f, "Vehicles keep at least this fraction of their speed.");
            CrushSpeed = cfg.Bind("Combat", "CrushSpeed", 5f, "Vehicles faster than this crush creatures under them, m/s.");

            CreatureHitPoints = cfg.Bind("Creature", "HitPoints", 100f, "Small creature hit points.");
            PierceTolerance = cfg.Bind("Creature", "PierceTolerance", 1.5f, "Bullet damage is divided by this.");
            BlastTolerance = cfg.Bind("Creature", "BlastTolerance", 0.25f, "Blast damage is divided by this. Lower means wider kill radius.");

            WaveInterval = cfg.Bind("Waves", "WaveInterval", 0f, "Seconds between automatic waves at the last spawn point. 0 turns automatic waves off.");
            SpawnKey = cfg.Bind("Keys", "SpawnWave", new KeyboardShortcut(KeyCode.F9), "Spawn a wave on the ground where the camera looks.");
            ClearKey = cfg.Bind("Keys", "ClearSwarm", new KeyboardShortcut(KeyCode.F9, KeyCode.LeftShift), "Remove every swarm creature.");
            LogKey = cfg.Bind("Keys", "BloomLog", new KeyboardShortcut(KeyCode.F10), "Show or hide the Bloom Log.");
            FlockKey = cfg.Bind("Keys", "SpawnFlock", new KeyboardShortcut(KeyCode.F8, KeyCode.LeftShift), "Spawn a Skate flock 3 km out, heading for the nearest target.");
            RecordKey = cfg.Bind("Keys", "Record", new KeyboardShortcut(KeyCode.F11, KeyCode.LeftShift), "Start or stop recording frames.");

            FlockSize = cfg.Bind("Flock", "FlockSize", 40, "Skates per flock.");
            FlockSpacing = cfg.Bind("Flock", "Spacing", 14f, "Typical distance between Skates in a flock, m.");
            FlockSpeed = cfg.Bind("Flock", "Speed", 42f, "Flock cruise speed, m/s.");
            FlockAltitude = cfg.Bind("Flock", "Altitude", 220f, "Flock height above ground on the way in, m.");
            FlockAirRange = cfg.Bind("Flock", "AirTargetRange", 5000f, "Flocks go after enemy aircraft and helicopters within this range, m.");
            FlockDiveInterval = cfg.Bind("Flock", "DiveInterval", 0.5f, "Average seconds between attack dives from one flock.");
            FlockStrikeDamage = cfg.Bind("Flock", "StrikeDamage", 25f, "Impact damage when a Skate slams into an aircraft (it dies doing it).");
            FlockBiteDamage = cfg.Bind("Flock", "BiteDamage", 4f, "Impact damage per diving bite on a ground unit.");
            FlockOrbitRadius = cfg.Bind("Flock", "OrbitRadius", 550f, "Flocks circle their target at this radius, m.");
            FlyerHitPoints = cfg.Bind("Flock", "HitPoints", 30f, "Skate hit points. One 30 mm hit is about 260.");
            PackCarriers = cfg.Bind("Pack", "Carriers", true, "Give each ground pack a hidden stand-in vehicle so defenders, artillery and aircraft can target it.");
            PackCarrierVehicle = cfg.Bind("Pack", "CarrierVehicle", "Truck2-L", "jsonKey of the unarmed vehicle that stands in for a ground pack.");
            FlyerBlastTolerance = cfg.Bind("Flock", "BlastTolerance", 0.12f, "Blast damage to Skates is divided by this. 0.12 lets an AeroSentry flak burst kill Skates within about 8 m.");
            CarrierAircraft = cfg.Bind("Flock", "CarrierAircraft", "COIN", "jsonKey of the hidden stock aircraft (COIN is the CI-22 Cricket) that stands in for a flock so air defences can lock it.");

            RecordFolder = cfg.Bind("Record", "Folder", "", "Where recorded frames go. Empty means BloomFrames next to the game.");
            RecordWidth = cfg.Bind("Record", "Width", 1280, "Recorded frame width; height follows the screen's aspect.");
            RecordFps = cfg.Bind("Record", "Fps", 30, "Frames per second of game time while recording.");

            WaveKey = cfg.Bind("Keys", "ToggleAutoWaves", new KeyboardShortcut(KeyCode.F10, KeyCode.LeftShift), "Start or stop automatic waves at the last spawn point.");
        }
    }
}
