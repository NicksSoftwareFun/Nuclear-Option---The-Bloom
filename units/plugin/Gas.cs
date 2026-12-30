using HarmonyLib;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace TheBloom
{
    // Nick 12-28 23:40: the Kingpin and the PAB-125 with a gas filling. Same models, seekers and racks as the stock weapons. They burst in
    // the air shortly before they land, and the cloud stays on the ground. It goes through any armour and harms nothing but the Bloom.
    internal static class Gas
    {
        internal class Load
        {
            public string mark, word, text;       // mark is part of the stock weapon's name
            public float burst, radius, lasts; public Vector2 shape = Vector2.one; // shape: across and along the flight, times the radius    // metres before the ground at which it opens, radius of the cloud (m), seconds it stays
            public float crowd, unit, building;   // damage a second to swarm creatures (they have 100), to large Bloom units and to Bloom buildings
            public float cost;                    // of one round, millions
        }

        private static readonly Load[] loads =
        {
            new Load { mark = "Kingpin", word = "Kingpin", shape = new Vector2(1.6f, 0.65f), burst = 30f, radius = 40f, lasts = 30f, crowd = 40f, unit = 4f, building = 0.5f, cost = 0.12f,
                text = "Anti-swarm nerve gas. Bursts about 30 meters before the ground and leaves a cloud 80 meters wide for 30 seconds. The gas ignores armor and harms only the Bloom." },
            new Load { mark = "PAB-125", word = "PAB-125", shape = new Vector2(0.65f, 1.6f), burst = 45f, radius = 70f, lasts = 50f, crowd = 50f, unit = 5f, building = 0.75f, cost = 0.05f,
                text = "Anti-swarm nerve gas bomb. Bursts about 45 meters before the ground and leaves a cloud 140 meters wide for 50 seconds. The gas ignores armor and harms only the Bloom." },
        };

        private static readonly Dictionary<WeaponInfo, Load> infos = new Dictionary<WeaponInfo, Load>();
        private static readonly Dictionary<WeaponMount, WeaponMount> swaps = new Dictionary<WeaponMount, WeaponMount>(); // stock mount, its gas version
        private static readonly HashSet<WeaponMount> ours = new HashSet<WeaponMount>();
        private static readonly AccessTools.FieldRef<NetworkIdentity, int> hashOf = AccessTools.FieldRefAccess<NetworkIdentity, int>("_prefabHash");
        private static readonly AccessTools.FieldRef<Missile, float> yieldOf = AccessTools.FieldRefAccess<Missile, float>("blastYield"), pierceOf = AccessTools.FieldRefAccess<Missile, float>("pierceDamage");
        private static readonly AccessTools.FieldRef<Missile, WeaponInfo> infoOf = AccessTools.FieldRefAccess<Missile, WeaponInfo>("info");
        private static Transform shelf;

        internal static bool Is(WeaponInfo info) => info != null && infos.ContainsKey(info);
        internal static bool Ours(WeaponMount m) => m != null && ours.Contains(m);
        internal static Load Of(int i) => loads[i];

        // runs before the game indexes its weapons and missiles, as with the gun pods
        internal static void AddTo(Encyclopedia book)
        {
            for (int k = 0; k < loads.Length; k++)
            {
                var load = loads[k];
                var made = new Dictionary<WeaponInfo, WeaponInfo>();
                var on = new List<string>();
                int racks = 0;
                foreach (var stock in book.weaponMounts.ToArray())
                {
                    if (stock == null || stock.prefab == null || stock.info == null || stock.info.weaponName == null || ours.Contains(stock) || stock.NotAllowed(true)) continue;
                    if (stock.info.weaponPrefab == null || stock.info.weaponName.IndexOf(load.mark, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string key = "Bloom_" + stock.jsonKey + "_GAS";
                    if (book.weaponMounts.Any(m => m != null && m.jsonKey == key)) continue;
                    if (!made.TryGetValue(stock.info, out var info))
                    {
                        info = Shell(book, stock.info, k);
                        if (info == null) continue;
                        made[stock.info] = info;
                    }
                    var mount = Rack(stock, info, key, load);
                    book.weaponMounts.Add(mount);
                    swaps[stock] = mount;
                    ours.Add(mount);
                    racks++;
                    foreach (var a in book.aircraft)
                    {
                        if (a == null || a.unitPrefab == null) continue;
                        var wm = a.unitPrefab.GetComponent<WeaponManager>() ?? a.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                        if (wm == null) continue;
                        // at the end of the list: old missions store the number of a weapon in it
                        foreach (var set in wm.hardpointSets) if (set.weaponOptions.Contains(stock) && !set.weaponOptions.Contains(mount)) { set.weaponOptions.Add(mount); on.Add(a.jsonKey); }
                    }
                }
                if (racks == 0) Plugin.Log.LogWarning("Gas weapons: no stock mount of the " + load.word);
                else Plugin.Log.LogInfo("Gas weapons: " + load.word + ", " + racks + " racks on " + string.Join(", ", on.Distinct()));
            }
        }

        // the missile itself, with a place of its own in the game's list so that it can be sent over the network
        private static WeaponInfo Shell(Encyclopedia book, WeaponInfo stock, int kind)
        {
            var was = stock.weaponPrefab.GetComponent<Missile>();
            var old = was != null ? was.definition as MissileDefinition : null;
            if (old == null) { Plugin.Log.LogWarning("Gas weapons: " + stock.weaponName + " is not a missile"); return null; }
            if (shelf == null)
            {
                var g = new GameObject("Bloom gas weapons") { hideFlags = HideFlags.HideAndDontSave };
                g.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(g);
                shelf = g.transform;
            }
            var load = loads[kind];
            string key = "SWM_" + old.jsonKey + "_GAS"; // not "Bloom_", which marks the animals
            var body = UnityEngine.Object.Instantiate(stock.weaponPrefab, shelf);
            body.name = key;
            hashOf(body.GetComponent<NetworkIdentity>()) = Hash(key);
            var info = UnityEngine.Object.Instantiate(stock);
            info.name = key + "_info";
            info.hideFlags = HideFlags.HideAndDontSave;
            info.weaponPrefab = body;
            info.weaponName = "SWM GAS " + stock.weaponName;
            info.shortName = "SWM GAS " + stock.shortName;
            info.description = load.text;
            info.pierceDamage = 0f;
            info.blastDamage = 0f;
            info.armorTierEffectiveness = 100f;
            var def = UnityEngine.Object.Instantiate(old);
            def.name = key;
            def.hideFlags = HideFlags.HideAndDontSave;
            def.jsonKey = key;
            def.unitName = "SWM GAS " + old.unitName;
            def.unitPrefab = body;
            def.value = load.cost;
            var m = body.GetComponent<Missile>();
            m.definition = def;
            infoOf(m) = info;
            yieldOf(m) = 0.0001f; // the case opens without a blast worth the name
            pierceOf(m) = 0f;
            body.AddComponent<GasShell>().kind = kind;
            book.missiles.Add(def);
            infos[info] = load;
            return info;
        }

        private static WeaponMount Rack(WeaponMount stock, WeaponInfo info, string key, Load load)
        {
            var body = UnityEngine.Object.Instantiate(stock.prefab, shelf);
            body.name = key;
            var missile = info.weaponPrefab.GetComponent<Missile>().definition as MissileDefinition;
            foreach (var w in body.GetComponentsInChildren<Weapon>(true))
            {
                if (w.info == stock.info) w.info = info;
                if (w is MissileLauncher tube) tube.missile = missile;
            }
            var mount = UnityEngine.Object.Instantiate(stock);
            mount.name = key;
            mount.hideFlags = HideFlags.HideAndDontSave;
            mount.jsonKey = key;
            mount.mountName = info.weaponName;
            mount.description = load.text;
            mount.info = info;
            mount.prefab = body;
            return mount;
        }

        // the same on every machine
        private static int Hash(string s)
        {
            uint h = 2166136261;
            foreach (char c in s) h = (h ^ c) * 16777619;
            return h == 0 ? 1 : (int)h;
        }

        // Which enemies does this side face? Stand-ins of the swarm count as Bloom.
        private static void Foes(FactionHQ hq, out bool bloom, out bool others)
        {
            bloom = others = false;
            foreach (var u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u is Missile || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
                if (SwarmSide.Foe(u)) bloom = true;
                else if (u is Aircraft || u is GroundVehicle || u is Ship) others = true;
                if (bloom && others) return;
            }
        }

        // AI pilots take the gas version of what they were going to carry. Where people fight on the other side too, every second aircraft keeps the stock weapon.
        internal static Loadout Swap(Loadout was, FactionHQ hq)
        {
            if (!Plugin.AiGas.Value || was == null || hq == null || swaps.Count == 0 || was.mounts == null) return was;
            if (!was.mounts.Any(m => m.MountType == MountType.Weapon && m.WeaponMount != null && swaps.ContainsKey(m.WeaponMount))) return was;
            Foes(hq, out bool bloom, out bool others);
            if (!bloom || others && UnityEngine.Random.value < 0.5f) return was;
            var now = new Loadout(); // the stock loadout is shared by every aircraft of its kind
            int n = 0;
            foreach (var m in was.mounts)
            {
                if (m.MountType == MountType.Weapon && m.WeaponMount != null && swaps.TryGetValue(m.WeaponMount, out var gas) && WeaponChecker.MountAllowedHQ(gas, hq)) { now.mounts.Add(new Loadout.Mount(gas)); n++; }
                else now.mounts.Add(m.Clone());
            }
            if (n > 0 && told++ < 30) Plugin.Log.LogInfo("Gas weapons: an AI aircraft of " + (hq.faction != null ? hq.faction.factionName : "?") + " takes " + string.Join(", ", now.mounts.Where(m => Ours(m.WeaponMount)).Select(m => m.WeaponMount.mountName)));
            return now;
        }

        private static int told;
    }

    // what the gas may touch
    internal static class SwarmSide
    {
        private static Func<Unit, bool> standIn;
        private static Func<Vector3, float, float, PersistentID, int> cloud;
        private static Func<Vector3, Vector3, float, float, float, PersistentID, int> oval;
        private static bool looked;

        private static void Look()
        {
            if (looked) return;
            looked = true;
            var t = AccessTools.TypeByName("TheBloom.Swarm.SwarmGas");
            if (t == null) { Plugin.Log.LogInfo("Gas weapons: no swarm plugin, the gas works on Bloom units only"); return; }
            standIn = (Func<Unit, bool>)Delegate.CreateDelegate(typeof(Func<Unit, bool>), t.GetMethod("StandIn", BindingFlags.Public | BindingFlags.Static));
            cloud = (Func<Vector3, float, float, PersistentID, int>)Delegate.CreateDelegate(typeof(Func<Vector3, float, float, PersistentID, int>), t.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static));
            var o = t.GetMethod("ApplyOval", BindingFlags.Public | BindingFlags.Static);
            if (o != null) oval = (Func<Vector3, Vector3, float, float, float, PersistentID, int>)Delegate.CreateDelegate(typeof(Func<Vector3, Vector3, float, float, float, PersistentID, int>), o);
        }

        internal static bool StandIn(Unit u) { Look(); return standIn != null && standIn(u); }
        internal static bool Animal(Unit u) => u != null && u.definition != null && u.definition.jsonKey != null && u.definition.jsonKey.StartsWith("Bloom_");
        internal static bool Foe(Unit u) => Animal(u) || StandIn(u);
        // at is in the frame of the map
        internal static int Creatures(Vector3 at, float radius, float damage, PersistentID dealer) { Look(); return cloud != null ? cloud(at, radius, damage, dealer) : 0; }
        internal static int Creatures(Vector3 at, Vector3 way, float along, float across, float damage, PersistentID dealer)
        {
            Look();
            if (oval != null) return oval(at, way, along, across, damage, dealer);
            return cloud != null ? cloud(at, Mathf.Sqrt(along * across), damage, dealer) : 0;
        }
    }

    // On the missile. Opens it before it reaches the ground, the water or its target. Only the server decides.
    internal class GasShell : MonoBehaviour
    {
        public int kind;
        private Missile body;
        internal bool open;

        private void Awake() => body = GetComponent<Missile>();

        private void FixedUpdate()
        {
            if (body == null || body.disabled || !body.IsServer || body.timeSinceSpawn < 0.7f || body.rb == null || !body.IsArmed()) return;
            Vector3 v = body.rb.linearVelocity, at = transform.position;
            float speed = v.magnitude;
            if (speed < 5f) return;
            var load = Gas.Of(kind);
            float reach = load.burst + speed * Time.fixedDeltaTime;
            Vector3 end = at + v / speed * reach;
            bool now = end.y < Datum.LocalSeaY || Physics.Linecast(at, end, (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask, QueryTriggerInteraction.Ignore);
            if (!now && body.targetID.IsValid && UnitRegistry.TryGetUnit(body.targetID, out var target) && target != null)
            {
                Vector3 to = target.transform.position - at;
                now = to.sqrMagnitude < reach * reach && Vector3.Dot(to, v) > 0f;
            }
            if (now) body.Detonate(Vector3.up, false, false);
        }
    }

    // One cloud. Every machine draws its own, the server does the harm.
    internal class GasCloud : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<UnitPart, bool> vital = AccessTools.FieldRefAccess<UnitPart, bool>("criticalPart");
        private static readonly List<GasCloud> all = new List<GasCloud>();
        private const float CrowdStep = 0.5f, UnitStep = 1f;

        private Gas.Load load;
        private PersistentID dealer;
        private float age, nextCrowd = 0.6f, nextUnit = 1f, puff;
        private int kills, hurt;
        private Vector3 drift, way = Vector3.forward;

        internal static void Open(Gas.Load load, Vector3 at, Vector3 speed, PersistentID dealer)
        {
            // on the ground below, or in the air when it was opened high up
            Vector3 mid = at;
            float ground = Physics.Linecast(at + Vector3.up, at - Vector3.up * load.radius * 2f, out var hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ? hit.point.y : float.MinValue;
            ground = Mathf.Max(ground, Datum.LocalSeaY);
            Vector3 flat = new Vector3(speed.x, 0f, speed.z);
            if (at.y - ground < load.radius * 1.5f) mid = new Vector3(at.x, ground, at.z) + Vector3.ClampMagnitude(flat * 0.1f, load.burst * 0.7f);
            var g = new GameObject("Bloom gas");
            g.transform.SetParent(Datum.origin, false);
            g.transform.position = mid;
            var c = g.AddComponent<GasCloud>();
            c.load = load;
            c.dealer = dealer;
            Vector3 wind = NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.GetWind() : Vector3.zero;
            wind.y = 0f;
            c.drift = Vector3.ClampMagnitude(wind * 0.1f, 1f);
            if (flat.sqrMagnitude > 1f) c.way = flat.normalized;
            all.Add(c);
            Gore.GasShape(c.way, load.shape);
            Gore.GasBurst(at, mid, load.radius);
        }

        private void OnDestroy() => all.Remove(this);

        private void Update()
        {
            float dt = Time.deltaTime;
            age += dt;
            if (age > load.lasts || !Plugin.InGame)
            {
                if (kills + hurt > 0) Plugin.Log.LogInfo("Gas cloud of a " + load.word + ": " + kills + " creatures, " + hurt + " hits on large Bloom");
                Destroy(gameObject);
                return;
            }
            transform.position += drift * dt;
            // about fifty puffs at a time in one cloud, fewer in each when many hang in the air
            // smaller puffs as it settles, so more of them to cover the wider and flatter cloud
            puff += dt * 5f * (1f + 1.5f * Settle) / Mathf.Max(1f, all.Count / 12f);
            if (puff > 1f) Gore.GasShape(way, load.shape, Settle);
            while (puff > 1f) { puff -= 1f; if (age < load.lasts - 4f) Gore.GasPuff(transform.position, load.radius * Spread, load.lasts - age); }
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
            if (age > nextCrowd)
            {
                nextCrowd += CrowdStep;
                kills += SwarmSide.Creatures(Datum.origin.InverseTransformPoint(transform.position), way, Reach * load.shape.y, Reach * load.shape.x, load.crowd * CrowdStep, dealer);
            }
            if (age > nextUnit) { nextUnit += UnitStep; Units(); }
        }

        // it spreads for two seconds
        private float Reach => load.radius * Mathf.Clamp01(0.4f + age * 0.3f) * Spread;
        // after the first few seconds it sinks and spreads out, flat and a third wider by mid life
        private float Settle => Mathf.Clamp01((age - 3f) / (load.lasts * 0.5f));
        private float Spread => 1f + 0.35f * Settle;

        private void Units()
        {
            foreach (var u in UnitRegistry.allUnits.ToArray())
            {
                if (u == null || u.disabled || !SwarmSide.Animal(u) || SwarmSide.StandIn(u)) continue;
                if (u is Missile && !Plugin.Is(u, MissileSkate.Key)) continue; // shots are not alive
                if (Gap(u) > Reach) continue;
                // two clouds on one spot do not add up
                bool first = true;
                foreach (var c in all) { if (c == this) break; if (c.Gap(u) <= c.Reach) { first = false; break; } }
                if (!first) continue;
                hurt++;
                if (u is Missile skate) { skate.TakeDamage(100000f, 0f, 1f, 0f, 0f, dealer); continue; }
                float harm = (u is Building ? load.building : load.unit) * UnitStep;
                UnitPart any = null;
                bool done = false;
                foreach (var p in u.GetComponentsInChildren<UnitPart>())
                {
                    if (any == null) any = p;
                    if (!vital(p)) continue;
                    done = true;
                    p.TakeDamage(0f, 0f, 0f, 0f, harm, dealer); // the last kind of damage is the one that armour does not lower
                    if (u.disabled) break;
                }
                if (!done && any != null) any.TakeDamage(0f, 0f, 0f, 0f, harm, dealer);
            }
        }

        // metres from the middle of the cloud to the edge of a unit
        // measured in the oval's own stretch, so Reach stays the plain radius
        private float Gap(Unit u)
        {
            Vector3 d = u.transform.position - transform.position;
            Vector3 across = Vector3.Cross(Vector3.up, way);
            float a = Vector3.Dot(d, way) / load.shape.y, c = Vector3.Dot(d, across) / load.shape.x, h = d.y;
            return Mathf.Sqrt(a * a + c * c + h * h) - Mathf.Min(u.maxRadius * 0.7f, 60f) / Mathf.Min(load.shape.x, load.shape.y);
        }
    }

    [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[0])]
    internal static class GasListPatch
    {
        private static void Prefix(Encyclopedia __instance)
        {
            try { Gas.AddTo(__instance); }
            catch (Exception e) { Plugin.Log.LogError("Gas weapons: " + e); }
        }
    }

    // the cloud takes the place of the explosion
    [HarmonyPatch(typeof(Missile.Warhead), nameof(Missile.Warhead.Detonate))]
    internal static class GasBurstPatch
    {
        private static bool Prefix(Rigidbody rb, PersistentID ownerID, Vector3 position, bool armed)
        {
            if (rb == null || !armed || !rb.TryGetComponent<GasShell>(out var shell)) return true;
            if (shell.open) return false;
            shell.open = true;
            GasCloud.Open(Gas.Of(shell.kind), position, rb.isKinematic ? rb.transform.forward * 200f : rb.linearVelocity, ownerID);
            return false;
        }
    }

    // AI aircraft that come with a loadout: from the airbase or from the mission
    [HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnAircraft))]
    internal static class GasSpawnPatch
    {
        private static void Prefix(Player player, ref Loadout loadout, FactionHQ HQ)
        {
            if (player != null || loadout == null || !Plugin.InGame) return;
            try { loadout = Gas.Swap(loadout, HQ); }
            catch (Exception e) { Plugin.Log.LogError("Gas weapons: " + e); }
        }
    }

    // AI aircraft that pick their own. The gas is left out of the draw and swapped in afterwards.
    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SelectAIAircraftWeapons))]
    internal static class GasPickPatch
    {
        private static void Postfix(WeaponManager __instance, ref Loadout __result)
        {
            if (!Plugin.InGame) return;
            try { var a = __instance.GetComponentInParent<Aircraft>(); if (a != null) __result = Gas.Swap(__result, a.NetworkHQ); }
            catch (Exception e) { Plugin.Log.LogError("Gas weapons: " + e); }
        }
    }

    [HarmonyPatch(typeof(WeaponChecker), nameof(WeaponChecker.GetAvailableWeaponsNonAlloc))]
    internal static class GasOfferPatch
    {
        private static void Postfix(List<WeaponMount> outAvailable) { if (GunPodPickPatch.Picking) outAvailable.RemoveAll(Gas.Ours); }
    }

    // the AI does not waste gas on tanks and people
    [HarmonyPatch(typeof(CombatAI), nameof(CombatAI.AnalyzeTarget))]
    internal static class GasTargetPatch
    {
        private static void Postfix(WeaponStation weaponStation, TrackingInfo trackingInfo, ref OpportunityThreat __result)
        {
            if (!Gas.Is(weaponStation.WeaponInfo) || !trackingInfo.TryGetUnit(out var u) || SwarmSide.Foe(u)) return;
            __result = new OpportunityThreat(0f, __result.threat);
        }
    }
}
