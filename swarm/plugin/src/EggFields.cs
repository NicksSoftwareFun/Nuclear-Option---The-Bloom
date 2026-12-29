using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>A patch of Bloom eggs laid on a captured airbase. Positions are in the map frame.</summary>
    internal sealed class EggField
    {
        public int Id;
        public Airbase Base;
        public string BaseName;
        public Vector3 Center;
        public Vector3[] Pos;
        public float[] Scale, Hp, BurstAt, Seed;
        public bool[] Dead, Burst;
        public GameObject[] Go;
        public Animator[] Anim;
        public int Creatures;           // crowd creatures still inside
        public int PerEgg;
        public string Units;            // large animals that climb out when it hatches
        public bool Hatching, Done;
        public float HatchStart, DoneAt, Laid;
        public int Carry;               // creatures from burst eggs not yet sent out as a pack
        public Unit StandIn;
        public readonly List<Rigidbody> Bodies = new List<Rigidbody>();
        public float NextHide;
        public bool Visible = true;
        public float Radius = 30f;
    }

    /// <summary>
    /// Egg fields (Nick 12-29 19:45): on a base the Bloom has captured, patches of eggs wait until a player turns up,
    /// then burst into crowd packs and large animals that defend the base. Eggs can be shot one by one and blasts kill
    /// them by distance; every egg lost takes its share of creatures with it. A hidden stand-in lets radar, the HUD
    /// and missiles lock a field. The eggs are copies of the egg the large animals already hatch from.
    /// Host only (the swarm runs on the host).
    /// </summary>
    internal static class EggFields
    {
        public static ConfigEntry<bool> On, StartBases;
        public static ConfigEntry<int> PerBase, EggsPerField, CreaturesPerField;
        public static ConfigEntry<string> UnitsPerField;
        public static ConfigEntry<float> HatchRange, VehicleRange, EggHitPoints, Relay;

        public static void Bind(ConfigFile cfg, string prefix)
        {
            string s = prefix + "EggFields";
            On = cfg.Bind(s, "Enabled", true, "Captured bases get egg fields that hatch into packs and large animals when a player comes near.");
            StartBases = cfg.Bind(s, "OnStartingBases", false, "Bases the Bloom holds at the start also get egg fields.");
            PerBase = cfg.Bind(s, "FieldsPerBase", 2, "Egg fields laid on each captured base.");
            EggsPerField = cfg.Bind(s, "EggsPerField", 30, "Eggs in one field.");
            CreaturesPerField = cfg.Bind(s, "CreaturesPerField", 300, "Crowd creatures that hatch from one field.");
            UnitsPerField = cfg.Bind(s, "LargeUnitsPerField", "Ironback:1,Plower:1,Roostback:1", "Large animals that climb out of a field when it hatches.");
            HatchRange = cfg.Bind(s, "AircraftRange", 12000f, "Any player or AI aircraft this close makes a field hatch, m.");
            VehicleRange = cfg.Bind(s, "VehicleRange", 6000f, "Any enemy ground vehicle or pilot on foot this close makes a field hatch, m.");
            EggHitPoints = cfg.Bind(s, "EggHitPoints", 40f, "Damage an egg takes before it bursts dead.");
            Relay = cfg.Bind(s, "RelaySeconds", 240f, "A base still held by the Bloom gets a new field this long after one hatched, if no player is within 6 km, s.");
        }

        public static readonly List<EggField> All = new List<EggField>();
        public static bool Any => All.Count > 0;
        public static int Hatched, EggsShot;
        private static int nextId = 1;
        private static float nextCheck, nextVis;
        private static readonly Dictionary<Airbase, float> lastHatch = new Dictionary<Airbase, float>();
        private static readonly HashSet<Airbase> startLaid = new HashSet<Airbase>();
        private static GameObject eggPrefab;
        private static bool prefabLooked;

        public static void Clear()
        {
            foreach (EggField f in All) Destroy(f);
            All.Clear(); lastHatch.Clear(); startLaid.Clear(); pending.Clear(); defenders.Clear();
            Hatched = EggsShot = 0;
            prefabLooked = false; eggPrefab = null;
        }

        private static void Destroy(EggField f)
        {
            if (f.Go != null) foreach (GameObject g in f.Go) if (g != null) Object.Destroy(g);
            if (f.StandIn != null) { Carriers.Destroy(f.StandIn); f.StandIn = null; }
        }

        // ---- Laying ----

        private static readonly HashSet<Airbase> pending = new HashSet<Airbase>();
        private static readonly HashSet<Unit> defenders = new HashSet<Unit>();

        /// <summary>Large animals that climbed out of a field: they hold that base and are not sent elsewhere.</summary>
        public static bool IsDefender(Unit u) => u != null && defenders.Contains(u);

        /// <summary>The Bloom took a base: fields are laid there once no player is close enough to see it happen.</summary>
        public static void OnBaseTaken(Airbase ab, Vector3 c, FactionHQ bloom)
        {
            if (On == null || !On.Value || ab == null) return;
            pending.Add(ab);
        }

        /// <summary>Every 2 s from the hivemind: starting bases (if switched on) and new fields on held bases.</summary>
        public static void Think(float now, Airbase[] bases, FactionHQ bloom)
        {
            if (On == null || !On.Value || bases == null) return;
            if (defenders.Count > 0) defenders.RemoveWhere(u => u == null || u.disabled);
            foreach (Airbase ab in bases)
            {
                if (!Hivemind.BaseActive(ab) || ab.CurrentHQ != bloom) continue;
                Vector3 c = ab.center.position - Datum.originPosition;
                int have = 0;
                foreach (EggField f in All) if (f.Base == ab && !f.Hatching && !f.Done) have++;
                if (pending.Contains(ab))
                {
                    if (Hivemind.PlayerDist(c) < HatchRange.Value + 1500f || Hivemind.InView(c, 600f)) continue;
                    pending.Remove(ab);
                    for (int k = have; k < Mathf.Clamp(PerBase.Value, 0, 6); k++) Lay(ab, c, CreaturesPerField.Value, k);
                    continue;
                }
                if (StartBases.Value && startLaid.Add(ab) && have == 0)
                {
                    for (int k = 0; k < Mathf.Clamp(PerBase.Value, 0, 6); k++) Lay(ab, c, CreaturesPerField.Value, k);
                    continue;
                }
                if (!lastHatch.TryGetValue(ab, out float t) || now - t < Relay.Value || have >= PerBase.Value) continue;
                if (Hivemind.PlayerDist(c) < HatchRange.Value + 1500f || Hivemind.InView(c, 600f)) continue;
                // A new field costs the hive: half a field's creatures out of the reserve at least.
                int want = CreaturesPerField.Value;
                if (Hivemind.Reserve < want / 2) continue;
                int take = Mathf.Min(want, Hivemind.Reserve);
                if (Lay(ab, c, take, have)) { Hivemind.Reserve -= take; lastHatch[ab] = now; }
            }
        }

        private static GameObject EggPrefab()
        {
            if (prefabLooked) return eggPrefab;
            prefabLooked = true;
            UnitDefinition kit = Carriers.FindByKey("Bloom_Skitter");
            Transform t = kit != null && kit.unitPrefab != null ? kit.unitPrefab.transform.Find("egg") : null;
            eggPrefab = t != null ? t.gameObject : null;
            if (eggPrefab == null) SwarmPlugin.Log.LogWarning("EGG FIELDS: the Skitter's egg model was not found, eggs drawn as plain shapes");
            return eggPrefab;
        }

        public static bool Lay(Airbase ab, Vector3 baseCenter, int creatures, int index)
        {
            if (!Hivemind.FindOpenGround(ab, baseCenter, 120f + 60f * index, 520f, 34f, out Vector3 at)) { BloomLog.Add($"EGG FIELD no room at {Hivemind.BaseName(ab)}"); return false; }
            foreach (EggField other in All) if (!other.Done && Hivemind.Flat(other.Center - at) < 90f) return false;
            int eggs = Mathf.Clamp(EggsPerField.Value, 4, 120);
            var f = new EggField
            {
                Id = nextId++, Base = ab, BaseName = Hivemind.BaseName(ab), Center = at, Laid = Time.time,
                Pos = new Vector3[eggs], Scale = new float[eggs], Hp = new float[eggs], BurstAt = new float[eggs], Seed = new float[eggs],
                Dead = new bool[eggs], Burst = new bool[eggs], Go = new GameObject[eggs], Anim = new Animator[eggs],
                Creatures = Mathf.Max(0, creatures), PerEgg = Mathf.CeilToInt(Mathf.Max(0, creatures) / (float)eggs), Units = UnitsPerField.Value,
            };
            Vector3 o = Datum.originPosition;
            GameObject prefab = EggPrefab();
            float golden = Mathf.PI * (3f - Mathf.Sqrt(5f));
            for (int i = 0; i < eggs; i++)
            {
                // Sunflower spread with a little jitter: a natural clutch, no grid.
                float r = f.Radius * Mathf.Sqrt((i + 0.5f) / eggs), a = i * golden + Random.Range(-0.3f, 0.3f);
                Vector3 p = at + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r) + new Vector3(Random.Range(-1.5f, 1.5f), 0f, Random.Range(-1.5f, 1.5f));
                if (Hivemind.Ground(p, out float y, out _, out _)) p.y = y;
                f.Pos[i] = p;
                f.Scale[i] = Random.Range(0.32f, 0.5f);
                f.Hp[i] = EggHitPoints.Value;
                f.Seed[i] = Random.value * 10f;
                GameObject g = prefab != null ? Object.Instantiate(prefab, p + o, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), Datum.origin)
                                              : GameObject.CreatePrimitive(PrimitiveType.Sphere);
                if (prefab == null) { g.transform.SetParent(Datum.origin, true); g.transform.position = p + o + Vector3.up * 1.2f; }
                g.name = "Bloom egg field " + f.Id;
                g.SetActive(true);
                foreach (Collider c in g.GetComponentsInChildren<Collider>(true)) c.enabled = false; // rounds are traced by the swarm code
                foreach (AudioSource s in g.GetComponentsInChildren<AudioSource>(true)) s.playOnAwake = false;
                g.transform.localScale = Vector3.one * f.Scale[i] * (prefab == null ? 6f : 1f);
                f.Go[i] = g;
                f.Anim[i] = g.GetComponentInChildren<Animator>();
                if (f.Anim[i] != null) f.Anim[i].speed = 0.6f;
            }
            Creep.FeedDisc(at, 70f, 0.9f);
            f.StandIn = Carriers.SpawnStandIn(at + Vector3.up * 1.5f, "Bloom Egg Field", f.Bodies);
            All.Add(f);
            BloomLog.Add($"EGG FIELD {f.Id} laid at {f.BaseName} ({at.x:0},{at.z:0}): {eggs} eggs, {f.Creatures} creatures, {f.Units}");
            return true;
        }

        // ---- Every frame ----

        public static void Tick(float now)
        {
            if (All.Count == 0) return;
            bool check = now >= nextCheck;
            if (check) { nextCheck = now + 0.5f; GatherWakers(); }
            bool vis = now >= nextVis;
            if (vis) nextVis = now + 1f;
            Vector3 o = Datum.originPosition;
            for (int n = All.Count - 1; n >= 0; n--)
            {
                EggField f = All[n];
                if (f.Done)
                {
                    if (now - f.DoneAt > 40f) { Destroy(f); All.RemoveAt(n); }
                    else Sink(f, now);
                    continue;
                }
                if (f.StandIn != null)
                {
                    if (f.StandIn.disabled) { Carriers.Unregister(f.StandIn); f.StandIn = null; }
                    else
                    {
                        if (now > f.NextHide) { f.NextHide = now + 2f; Carriers.Hide(f.StandIn, f.Bodies); }
                        Carriers.Place(f.StandIn, f.Bodies, f.Center + o + Vector3.up * 1.5f, Quaternion.identity);
                    }
                }
                if (vis)
                {
                    bool near = false;
                    foreach (Vector3 p in Hivemind.Players) { float dx = p.x - f.Center.x, dz = p.z - f.Center.z; if (dx * dx + dz * dz < (HatchRange.Value + 2000f) * (HatchRange.Value + 2000f)) { near = true; break; } }
                    if (Hivemind.Players.Count == 0) near = true;
                    if (near != f.Visible)
                    {
                        f.Visible = near;
                        for (int i = 0; i < f.Go.Length; i++) if (f.Go[i] != null && !f.Burst[i] && !f.Dead[i]) f.Go[i].SetActive(near);
                    }
                }
                if (!f.Hatching)
                {
                    if (f.Visible) Pulse(f, now);
                    if (check && Wakes(f)) StartHatch(f, now, "an enemy came near");
                }
                else HatchStep(f, now);
            }
        }

        private static void Pulse(EggField f, float now)
        {
            for (int i = 0; i < f.Go.Length; i++)
            {
                GameObject g = f.Go[i];
                if (g == null || f.Dead[i]) continue;
                float beat = 0.06f * Mathf.Max(0f, Mathf.Sin(now * 1.7f + f.Seed[i]));
                g.transform.localScale = new Vector3(1f + beat, 1f - beat * 0.7f, 1f + beat) * f.Scale[i];
            }
        }

        private static readonly List<Vector3> wakeAir = new List<Vector3>(), wakeGround = new List<Vector3>();

        /// <summary>Positions of every non-Bloom aircraft and ground vehicle (and pilots on foot), gathered once per wake check.</summary>
        private static void GatherWakers()
        {
            wakeAir.Clear(); wakeGround.Clear();
            FactionHQ bloom = Hivemind.BloomHQ;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == bloom) continue;
                if (u is Aircraft) wakeAir.Add(Hivemind.G(u));
                else if (u is GroundVehicle || u is PilotDismounted) wakeGround.Add(Hivemind.G(u));
            }
        }

        private static bool Within(List<Vector3> list, Vector3 c, float r)
        {
            float r2 = r * r;
            foreach (Vector3 p in list) { float dx = p.x - c.x, dz = p.z - c.z; if (dx * dx + dz * dz < r2) return true; }
            return false;
        }

        private static bool Wakes(EggField f)
        {
            return Within(wakeAir, f.Center, HatchRange.Value) || Within(wakeGround, f.Center, VehicleRange.Value);
        }

        private static void StartHatch(EggField f, float now, string why)
        {
            if (f.Hatching || f.Done) return;
            f.Hatching = true;
            f.HatchStart = now;
            // The eggs go one after another over about 6 s, in a random order.
            int eggs = f.Pos.Length;
            var order = new List<int>(eggs);
            for (int i = 0; i < eggs; i++) order.Add(i);
            for (int i = eggs - 1; i > 0; i--) { int j = Random.Range(0, i + 1); int t = order[i]; order[i] = order[j]; order[j] = t; }
            for (int k = 0; k < eggs; k++) f.BurstAt[order[k]] = now + 0.4f + 6f * k / Mathf.Max(1, eggs);
            for (int i = 0; i < eggs; i++) if (f.Go[i] != null && !f.Dead[i]) { f.Go[i].SetActive(true); if (f.Anim[i] != null) f.Anim[i].speed = 3f; }
            f.Visible = true;
            BloomLog.Add($"EGG FIELD {f.Id} at {f.BaseName} hatches: {why}");
            Waves.Banner($"Eggs are hatching at {f.BaseName}", 6f);
            SpawnUnits(f);
        }

        private static void HatchStep(EggField f, float now)
        {
            bool left = false;
            for (int i = 0; i < f.Pos.Length; i++)
            {
                if (f.Dead[i] || f.Burst[i]) continue;
                if (now < f.BurstAt[i]) { left = true; continue; }
                BurstEgg(f, i, false);
                f.Carry += f.PerEgg;
            }
            int take = Mathf.Min(f.Carry, f.Creatures);
            if (take >= 40 || (!left && take > 0)) { SendOut(f, take, now); }
            if (!left) { f.Done = true; f.DoneAt = now; Hatched++; lastHatch[f.Base] = now; if (f.StandIn != null) { Carriers.Destroy(f.StandIn); f.StandIn = null; } }
        }

        private static void SendOut(EggField f, int n, float now)
        {
            f.Carry = 0;
            f.Creatures -= n;
            // Out of the burst eggs, not up out of the ground.
            Vector3 c = f.Center + Random.insideUnitSphere.Flat() * f.Radius * 0.5f;
            bool burrow = Settings.BurrowSpawn.Value;
            Settings.BurrowSpawn.Value = false;
            try
            {
                Director.LastSpawned.Clear();
                Director.SpawnPacks(c, 1, n, false, Vector3.zero, Settings.RunSpeed.Value);
            }
            finally { Settings.BurrowSpawn.Value = burrow; }
            foreach (Pack p in Director.LastSpawned)
            {
                // They fight whatever is near and then stay on as the base's garrison.
                p.Garrison = true; p.Home = f.Center; p.NextRegroup = 1e9f; p.NextWander = now + 20f; p.LastFight = now; p.NextThink = now + 0.3f;
            }
        }

        private static void SpawnUnits(EggField f)
        {
            Spawner sp = NetworkSceneSingleton<Spawner>.i;
            FactionHQ hq = Hivemind.BloomHQ;
            if (sp == null || hq == null || string.IsNullOrEmpty(f.Units)) return;
            int k = 0;
            foreach (string part in f.Units.Split(','))
            {
                string[] kv = part.Split(':');
                if (kv.Length != 2 || !int.TryParse(kv[1].Trim(), out int count)) continue;
                string key = kv[0].Trim(); if (!key.StartsWith("Bloom_")) key = "Bloom_" + key;
                UnitDefinition def = Carriers.FindByKey(key);
                if (def == null || def.unitPrefab == null) continue;
                for (int j = 0; j < count && j < 8; j++, k++)
                {
                    // Round the edge of the clutch; the large animals grow in their own big egg (TheBloom's Emerge).
                    float a = k * 2.4f + Random.value;
                    Vector3 p = f.Center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (f.Radius + 12f);
                    if (!Hivemind.Ground(p, out float y, out _, out _)) continue;
                    p.y = y + def.spawnOffset.y;
                    try { GroundVehicle v = sp.SpawnVehicle(def.unitPrefab, new GlobalPosition(p), Quaternion.Euler(0f, a * Mathf.Rad2Deg, 0f), Vector3.zero, hq, null, 0.9f, false, null); if (v != null) defenders.Add(v); }
                    catch (System.Exception ex) { SwarmPlugin.Log.LogWarning($"EGG FIELD {key} spawn failed: {ex.Message}"); }
                }
            }
        }

        private static System.Reflection.MethodInfo eggBurst;
        private static bool burstLooked;

        private static void BurstEgg(EggField f, int i, bool killed)
        {
            f.Burst[i] = true;
            if (killed) f.Dead[i] = true;
            Vector3 local = f.Pos[i] + Datum.originPosition;
            GameObject g = f.Go[i];
            if (g != null)
            {
                g.SetActive(true);
                g.transform.localScale = Vector3.one * f.Scale[i];
                Animator an = f.Anim[i];
                if (an != null) { an.speed = 1f; an.SetTrigger("burst"); }
                AudioSource pop = g.GetComponentInChildren<AudioSource>();
                if (pop != null && pop.clip != null && f.Visible) pop.Play();
            }
            if (!burstLooked)
            {
                burstLooked = true;
                System.Type gore = AccessTools.TypeByName("TheBloom.Gore");
                eggBurst = gore != null ? AccessTools.Method(gore, "EggBurst", new[] { typeof(Vector3), typeof(float) }) : null;
            }
            float tall = 6f * f.Scale[i];
            try { if (eggBurst != null) eggBurst.Invoke(null, new object[] { local + Vector3.up * tall * 0.35f, tall }); else BloomFx.GroundGoo(local, Vector3.up * 3f, 1.5f); }
            catch { BloomFx.GroundGoo(local, Vector3.up * 3f, 1.5f); }
        }

        private static void Sink(EggField f, float now)
        {
            if (now - f.DoneAt < 25f) return;
            float dt = Time.deltaTime;
            foreach (GameObject g in f.Go) if (g != null) g.transform.position += Vector3.down * (0.6f * dt);
        }

        // ---- Damage ----

        private static float EggRadius(EggField f, int i) => 2.4f * f.Scale[i];

        /// <summary>A bullet step against every unhatched egg. start and seg in the map frame; t is the fraction along seg.</summary>
        public static bool RaycastSegment(Vector3 start, Vector3 seg, out float t, out EggField field, out int egg)
        {
            t = 1f; field = null; egg = -1;
            float segLen2 = seg.sqrMagnitude;
            if (segLen2 < 1e-6f) return false;
            foreach (EggField f in All)
            {
                if (f.Done) continue;
                // Whole clutch first.
                float bt = Mathf.Clamp01(Vector3.Dot(f.Center - start, seg) / segLen2);
                if ((start + seg * bt - f.Center).sqrMagnitude > (f.Radius + 6f) * (f.Radius + 6f)) continue;
                for (int i = 0; i < f.Pos.Length; i++)
                {
                    if (f.Dead[i] || f.Burst[i]) continue;
                    float r = EggRadius(f, i);
                    Vector3 c = f.Pos[i] + Vector3.up * r;
                    Vector3 m = start - c;
                    float b = Vector3.Dot(m, seg), cc = m.sqrMagnitude - r * r;
                    if (cc > 0f && b > 0f) continue;
                    float disc = b * b - segLen2 * cc;
                    if (disc < 0f) continue;
                    float ti = (-b - Mathf.Sqrt(disc)) / segLen2;
                    if (ti < 0f) ti = 0f;
                    if (ti <= 1f && ti < t) { t = ti; field = f; egg = i; }
                }
            }
            return field != null;
        }

        public static void Damage(EggField f, int i, float amount)
        {
            if (f == null || i < 0 || f.Dead[i] || f.Burst[i] || amount <= 0f) return;
            f.Hp[i] -= amount;
            if (f.Hp[i] > 0f) { if (!f.Hatching) StartHatch(f, Time.time, "the eggs were shot"); return; }
            EggsShot++;
            BurstEgg(f, i, true);
            f.Creatures = Mathf.Max(0, f.Creatures - f.PerEgg); // the ones inside die with it
            if (!f.Hatching) StartHatch(f, Time.time, "the eggs were shot");
        }

        /// <summary>Blast against eggs, same falloff as the crowd. center in the map frame.</summary>
        public static int ApplyBlast(float yield, Vector3 center)
        {
            if (All.Count == 0 || yield <= 0f) return 0;
            float p = Mathf.Pow(yield, 0.3333f), range = 20f * p, tol = Mathf.Max(0.01f, Settings.BlastTolerance.Value);
            int kills = 0;
            foreach (EggField f in All)
            {
                if (f.Done || Hivemind.Flat(f.Center - center) > range + f.Radius) continue;
                for (int i = 0; i < f.Pos.Length; i++)
                {
                    if (f.Dead[i] || f.Burst[i]) continue;
                    float d = Vector3.Distance(f.Pos[i] + Vector3.up * EggRadius(f, i), center);
                    if (d > range) continue;
                    float scaled = Mathf.Max(d / p, 1f);
                    float dmg = 25000f / (scaled * scaled * scaled) / tol;
                    if (dmg < 1f) continue;
                    bool was = f.Dead[i];
                    Damage(f, i, dmg);
                    if (!was && f.Dead[i]) kills++;
                }
            }
            return kills;
        }
    }

    internal static class VecFlat
    {
        public static Vector3 Flat(this Vector3 v) { v.y = 0f; return v; }
    }
}
