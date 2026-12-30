using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>One push by the Bloom at one target: a defender airbase, or the nearest defenders when no base is left.</summary>
    internal sealed class Offensive
    {
        public int Id;
        public Airbase Base;          // null: a push at the nearest defenders
        public string Name;
        public Vector3 Target;        // map frame
        public Unit Source;           // the hive its creatures come out of
        public Vector3 SourcePos;
        public bool Staging;          // waiting for a hive rock to land at StageAt
        public Vector3 StageAt;
        public float StageSince;
        public int StageTries;
        public int Restages;          // rocks thrown again after its forward hive died
        public float Started;
        public bool Done;
        public bool Coastal;          // open water near the target: sea units and Riptails come in here
        public Vector3 SeaAt, Shore, DeepAt;  // where sea units come up, and the shore point they are sent to
        public float ClearSince = -1f;
        public bool Ready => !Done && !Staging && (Source != null || SourcePos != Vector3.zero);
    }

    /// <summary>
    /// The Bloom hivemind (Nick 12-29 19:45). Host only, ticks every 2 s on top of the wave plan:
    /// - a hive on every active airbase the Bloom holds, placed straight onto the ground (start and after each capture);
    /// - offensives at one target each; hive rocks only open an assault line toward a target far from every hive;
    /// - wave packs and reserve packs come out at the offensive's hive and walk to its target;
    /// - creatures, large animals and flocks far from every player and doing nothing go back into the hive (reserve)
    ///   and come out again where the fight is;
    /// - large animal and sea unit caps, topped up from the offensive's hive or the sea off its target;
    /// - a pressure number drives build-up, peak and relax so the fight comes in surges;
    /// - bosses only at a peak; egg fields on captured bases (EggFields.cs).
    /// All places are in the map frame (scene position minus the floating origin).
    /// </summary>
    internal static class Hivemind
    {
        public enum Phase { BuildUp, Peak, Relax }

        // ---- Settings ----
        public static ConfigEntry<bool> On;
        public static ConfigEntry<bool> AirbaseHives, Bosses, SeaUnits;
        public static ConfigEntry<float> CaptureHiveDelay, CaptureHiveGrace, AssaultReach, CullRange, RelaxCullRange, RelaxSeconds, PeakSeconds, TrackMemory, RelaxMinSeconds, QuietSeconds, PeakSpeed;
        /// <summary>Speed multiplier for crowds and flocks: PeakSpeed during a peak, 1 otherwise, eased. Read by worker threads.</summary>
        public static volatile float SpeedFactor = 1f;
        public static ConfigEntry<int> MaxHives, MaxOffensives;
        public static ConfigEntry<string> UnitCaps, SeaCaps, BossKey;

        public static void Bind(ConfigFile cfg, string prefix)
        {
            string s = prefix + "Hivemind";
            On = cfg.Bind(s, "Enabled", true, "The hivemind runs Bloom missions: hives on Bloom airbases, offensives at one target at a time, assault-line hive rocks, idle Bloom pulled back into the hive, egg fields, and surges of pressure with breaks between.");
            AirbaseHives = cfg.Bind(s, "AirbaseHives", true, "Every active airbase the Bloom holds gets a hive, at the start and after each capture.");
            CaptureHiveDelay = cfg.Bind(s, "CaptureHiveDelay", 300f, "A base the Bloom takes during the mission grows a hive only after being held this long, s.");
            CaptureHiveGrace = cfg.Bind(s, "CaptureHiveGrace", 900f, "No hive grows on a captured base in the first this many seconds of a mission, s.");
            AssaultReach = cfg.Bind(s, "AssaultReach", 6000f, "A target further than this from every Bloom hive gets a hive rock thrown 3.5-4.5 km short of it first, m.");
            MaxHives = cfg.Bind(s, "MaxHives", 16, "Most Bloom hives standing at once (airbase hives count).");
            MaxOffensives = cfg.Bind(s, "MaxOffensives", 2, "Most offensives at once (one during the first 10 minutes).");
            CullRange = cfg.Bind(s, "PullBackRange", 30000f, "Idle Bloom go back into the hive only when further than this from every player and out of every player's field of view, m (Nick 12-29: visual detection reaches 10 km and the datalink keeps targets further out).");
            RelaxCullRange = cfg.Bind(s, "PullBackRangeRelaxed", 30000f, "The same during a relax period, m.");
            TrackMemory = cfg.Bind(s, "DatalinkMemorySeconds", 60f, "Bloom a defender has seen within this many seconds count as known and are never pulled back, s.");
            PeakSeconds = cfg.Bind(s, "PeakSeconds", 180f, "How long a peak of pressure is held before the Bloom eases off, s.");
            RelaxSeconds = cfg.Bind(s, "RelaxSeconds", 300f, "Longest relax period, s (Hard Mode missions use at most 120).");
            RelaxMinSeconds = cfg.Bind(s, "RelaxMinSeconds", 90f, "Shortest relax period, s.");
            PeakSpeed = cfg.Bind(s, "PeakSpeed", 1.35f, "Bloom crowds and flocks move this much faster during a peak of aggression (eased in and out over about 10 s).");
            QuietSeconds = cfg.Bind(s, "QuietSeconds", 240f, "When the players have had almost nothing to fight for this long, the Bloom pushes at the base nearest them, s.");
            UnitCaps = cfg.Bind(s, "LargeUnitCaps", "Ironback:6,Lobber:6,Matron:3,Plower:4,Roostback:3,Spewer:2,Tusker:2", "Large Bloom land animals the hivemind keeps up, per type.");
            SeaUnits = cfg.Bind(s, "SeaUnits", true, "Sea animals come up off coastal targets and are sent to the shore nearest the target.");
            SeaCaps = cfg.Bind(s, "SeaUnitCaps", "Snapjaw:6,BrineTyrant:2,Warbell:3", "Sea animals the hivemind keeps up when the target is coastal, per type.");
            Bosses = cfg.Bind(s, "Bosses", true, "The hivemind sends a boss during a peak, from wave 4, at most one every 10 minutes.");
            BossKey = cfg.Bind(s, "Boss", "Dreadmaw", "Boss the hivemind sends.");
            EggFields.Bind(cfg, prefix);
        }

        // ---- State ----
        public static Phase State = Phase.BuildUp;
        public static float Pressure;
        public static int Reserve;                       // crowd creatures waiting in the hive
        public static int FlockReserve;
        public static int PulledBack, PulledBackUnits, PulledBackFlocks, ReserveSpent;
        private static readonly Dictionary<string, int> unitReserve = new Dictionary<string, int>();
        public static readonly List<Offensive> Offensives = new List<Offensive>();
        private static int nextOffId = 1;
        private static float nextTick, nextCull, nextTopUp, nextSea, nextObjective, phaseSince, calmSince = -1f, lastBoss = -1e9f, started;
        private static bool setUp;
        private static FactionHQ bloom;
        private static readonly List<Unit> hives = new List<Unit>();
        private static Airbase[] bases = new Airbase[0];
        private static float basesAt;
        private static readonly HashSet<Airbase> hived = new HashSet<Airbase>();
        private static readonly Dictionary<Airbase, float> skipBase = new Dictionary<Airbase, float>();
        private static readonly List<Vector3> players = new List<Vector3>();
        private static readonly List<Vector3> playerAir = new List<Vector3>(); // aircraft high above the ground
        private static int releaseTurn;

        public static bool Active => setUp && bloom != null && On != null && On.Value;
        public static FactionHQ BloomHQ => bloom;
        public static bool Relaxing => Active && State == Phase.Relax;
        public static IReadOnlyList<Vector3> Players => players;

        private static bool startNoted;
        private static readonly HashSet<Airbase> startHeld = new HashSet<Airbase>();
        private static readonly Dictionary<Airbase, float> heldSince = new Dictionary<Airbase, float>();

        public static void Reset()
        {
            startNoted = false; startHeld.Clear(); heldSince.Clear();
            setUp = false; bloom = null; SpeedFactor = 1f; State = Phase.BuildUp; Pressure = 0f; Reserve = 0; FlockReserve = 0;
            PulledBack = PulledBackUnits = PulledBackFlocks = ReserveSpent = 0;
            unitReserve.Clear(); seaSent.Clear(); seaNext.Clear(); reefs.Clear(); Offensives.Clear(); hives.Clear(); hived.Clear(); skipBase.Clear(); bases = new Airbase[0];
            nextTick = nextCull = nextTopUp = nextSea = nextObjective = basesAt = 0f; calmSince = -1f; lastBoss = -1e9f;
            progress.Clear(); candidates.Clear(); unitSeen.Clear(); lostLog.Clear(); defendersBefore = -1;
            EggFields.Clear();
        }

        private static bool IsServer() => NetworkManagerNuclearOption.i != null && NetworkManagerNuclearOption.i.Server.Active;

        /// <summary>Called every frame after Waves.Tick.</summary>
        public static void Tick()
        {
            if (!MissionManager.IsRunning || Datum.origin == null) { if (setUp || EggFields.Any) Reset(); return; }
            if (On == null || !On.Value || !IsServer() || Assault.Active) { SpeedFactor = 1f; return; }
            float now = Time.time;
            if (!setUp)
            {
                if (!Waves.Running || Waves.BloomHQ == null || Waves.OptedOut) return;
                setUp = true;
                bloom = Waves.BloomHQ;
                started = now;
                phaseSince = now;
                nextTick = now + 1f;
                BloomLog.Add("HIVEMIND awake");
            }
            try { EggFields.Tick(now); } catch (System.Exception ex) { if (errors++ < 5) SwarmPlugin.Log.LogError("HIVEMIND eggs: " + ex); }
            float want = State == Phase.Peak ? Mathf.Max(1f, PeakSpeed.Value) : 1f;
            SpeedFactor = Mathf.MoveTowards(SpeedFactor, want, Time.deltaTime * 0.04f);
            if (now < nextTick) return;
            nextTick = now + 2f;
            try
            {
                FindPlayers();
                RefreshHives(now);
                if (AirbaseHives.Value) HiveBases(now);
                TickPressure(now);
                TickOffensives(now);
                if (now >= nextCull) { nextCull = now + 4f; PullBack(now); }
                SpendReserve(now);
                if (now >= nextTopUp) { nextTopUp = now + 6f; TopUpUnits(now); }
                if (SeaUnits.Value && now >= nextSea) { nextSea = now + 10f; TopUpSea(now); }
                if (Bosses.Value) TrySendBoss(now);
                EggFields.Think(now, bases, bloom);
                if (now >= nextReport) { nextReport = now + 10f; Report(); }
            }
            catch (System.Exception ex) { if (errors++ < 5) SwarmPlugin.Log.LogError("HIVEMIND: " + ex); }
        }
        private static int errors;
        private static float nextReport;

        // ---- Players ----

        /// <summary>Every player's aircraft or pilot on foot, plus the local cameras (spectators).</summary>
        private static void FindPlayers()
        {
            players.Clear(); playerAir.Clear(); viewers.Clear(); camPlanes.Clear();
            Vector3 o = Datum.originPosition;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null) continue;
                List<Player> list;
                try { list = hq.GetPlayers(false); } catch { continue; }
                if (list == null) continue;
                foreach (Player pl in list)
                {
                    if (pl == null) continue;
                    Unit u = pl.Aircraft != null && !pl.Aircraft.disabled ? (Unit)pl.Aircraft : pl.PilotDismounted;
                    if (u == null || u.disabled) continue;
                    Vector3 g = u.transform.position - o;
                    players.Add(g);
                    viewers.Add(new KeyValuePair<Vector3, Vector3>(g, u.transform.forward));
                    if (u is Aircraft && u.radarAlt > 1500f) playerAir.Add(g);
                }
            }
            foreach (Camera c in ViewCams.Get())
            {
                if (c == null) continue;
                players.Add(c.transform.position - o);
                camPlanes.Add(GeometryUtility.CalculateFrustumPlanes(c));
            }
        }

        private static readonly List<KeyValuePair<Vector3, Vector3>> viewers = new List<KeyValuePair<Vector3, Vector3>>();
        private static readonly List<Plane[]> camPlanes = new List<Plane[]>();

        /// <summary>
        /// Inside a player's field of view: any local camera's view (with a margin), or within 75 degrees of where a
        /// player's aircraft or pilot points (other players' cameras can't be read, so their nose stands in). Map frame.
        /// </summary>
        public static bool InView(Vector3 g, float radius)
        {
            Vector3 w = g + Datum.originPosition;
            float r = radius + 100f;
            foreach (Plane[] pl in camPlanes)
            {
                bool inside = true;
                for (int k = 0; k < pl.Length && inside; k++) if (pl[k].GetDistanceToPoint(w) < -r) inside = false;
                if (inside) return true;
            }
            foreach (var v in viewers)
            {
                Vector3 to = g - v.Key;
                if (to.sqrMagnitude < 1f) return true;
                if (Vector3.Angle(v.Value, to) < 75f) return true;
            }
            return false;
        }

        /// <summary>Flat distance to the nearest player (or camera), 1e9 if none.</summary>
        public static float PlayerDist(Vector3 g)
        {
            float best = 1e18f;
            foreach (Vector3 p in players) { float dx = p.x - g.x, dz = p.z - g.z, d = dx * dx + dz * dz; if (d < best) best = d; }
            return best >= 1e18f ? 1e9f : Mathf.Sqrt(best);
        }

        /// <summary>A player within range of g on the ground or low enough to see it (aircraft under 1500 m above the ground).</summary>
        public static bool PlayerNear(Vector3 g, float range)
        {
            float r2 = range * range;
            foreach (Vector3 p in players)
            {
                float dx = p.x - g.x, dz = p.z - g.z;
                if (dx * dx + dz * dz >= r2) continue;
                bool high = false;
                foreach (Vector3 a in playerAir) if (a == p) { high = true; break; }
                if (!high) return true;
            }
            return false;
        }

        // ---- Hives ----

        private static void RefreshHives(float now)
        {
            hives.Clear();
            reefs.Clear();
            if (seaSent.Count > 200) { var dead = new List<Unit>(); foreach (var kv in seaSent) if (kv.Key == null || kv.Key.disabled) dead.Add(kv.Key); foreach (Unit d in dead) seaSent.Remove(d); }
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ != bloom || u.definition == null || u.definition.jsonKey == null) continue;
                string k = u.definition.jsonKey;
                if ((k.StartsWith("Bloom_Hive") || k.StartsWith("Bloom_Warren")) && !k.StartsWith("Bloom_HiveBoulder")) hives.Add(u);
                else if (k == "Bloom_ReefSpawner") reefs.Add(G(u));
            }
            if (now >= basesAt) { basesAt = now + 30f; bases = Object.FindObjectsByType<Airbase>(FindObjectsSortMode.None); }
        }

        public static int HiveCount => hives.Count;

        private static Unit NearestHive(Vector3 g, out float dist)
        {
            Unit best = null; dist = 1e9f;
            foreach (Unit h in hives)
            {
                if (h == null || h.disabled) continue;
                float d = Flat(G(h) - g);
                if (d < dist) { dist = d; best = h; }
            }
            return best;
        }

        public static bool BaseActive(Airbase ab) => ab != null && ab.center != null && (ab.SavedAirbase == null || !ab.SavedAirbase.Disabled);

        /// <summary>A hive on every active airbase the Bloom holds, spawned onto the ground with no rock.</summary>
        private static void HiveBases(float now)
        {
            if (hives.Count >= MaxHives.Value) return;
            if (!startNoted && bases.Length > 0)
            {
                startNoted = true;
                foreach (Airbase ab in bases) if (ab != null && ab.CurrentHQ == bloom) startHeld.Add(ab);
            }
            foreach (Airbase ab in bases)
            {
                if (ab == null || ab.CurrentHQ != bloom) { if (ab != null) heldSince.Remove(ab); continue; }
                if (!heldSince.ContainsKey(ab)) heldSince[ab] = now;
                if (!BaseActive(ab) || hived.Contains(ab)) continue;
                // A base taken during the mission grows a hive only after it has been held a while, and never early in the
                // mission: otherwise the Bloom could grab a nearby base in the first minute and spawn beyond it at once.
                if (!startHeld.Contains(ab) && (now - heldSince[ab] < CaptureHiveDelay.Value || now - started < CaptureHiveGrace.Value)) continue;
                Vector3 c = ab.center.position - Datum.originPosition;
                NearestHive(c, out float d);
                if (d < 1500f) { hived.Add(ab); continue; }
                if (PlaceHive(ab, c)) { hived.Add(ab); return; } // one per tick
                hived.Add(ab); // no room found: don't retry every tick
            }
        }

        /// <summary>The Bloom took a base (Overrun): hive and egg fields there.</summary>
        public static void OnBaseTaken(Airbase ab, Vector3 c)
        {
            if (!Active || ab == null) return;
            hived.Remove(ab);
            heldSince[ab] = Time.time;
            foreach (Offensive o in Offensives) if (o.Base == ab && !o.Done) End(o, "taken");
            EggFields.OnBaseTaken(ab, c, bloom);
        }

        private static bool PlaceHive(Airbase ab, Vector3 c)
        {
            UnitDefinition def = Carriers.FindByKey("Bloom_Hive");
            Spawner sp = NetworkSceneSingleton<Spawner>.i;
            if (def == null || def.unitPrefab == null || sp == null) return false;
            if (!FindOpenGround(ab, c, 150f, 650f, 45f, out Vector3 at)) { BloomLog.Add($"HIVEMIND no room for a hive at {BaseName(ab)}"); return false; }
            Vector3 face = Vector3.forward;
            int ti = Targets.Nearest(at, 1e7f, null);
            if (ti >= 0) { face = Targets.Entries[ti].Pos - at; face.y = 0f; }
            if (face.sqrMagnitude < 1f) face = Vector3.forward;
            try
            {
                Building b = sp.SpawnBuilding(def.unitPrefab, new GlobalPosition(at), Quaternion.LookRotation(face.normalized), bloom, null, null, false, null);
                if (b == null) return false;
                Creep.FeedDisc(at, 220f, 0.8f);
                BloomLog.Add($"HIVEMIND hive grows at {BaseName(ab)} ({at.x:0},{at.z:0})");
                return true;
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("HIVEMIND hive spawn failed: " + ex.Message); return false; }
        }

        /// <summary>
        /// Flat open ground between rMin and rMax from c: off every runway (half width + 60 m), clear of units and
        /// buildings within 'clear' m, not water. Map frame.
        /// </summary>
        public static bool FindOpenGround(Airbase ab, Vector3 c, float rMin, float rMax, float clear, out Vector3 at)
        {
            Vector3 o = Datum.originPosition;
            float sea = Datum.LocalSeaY - o.y;
            for (int tryN = 0; tryN < 40; tryN++)
            {
                float ang = Random.value * Mathf.PI * 2f, r = Random.Range(rMin, rMax);
                Vector3 p = c + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * r;
                if (!Ground(p, out float y, out Vector3 n, out Collider col) || n.y < 0.96f || y < sea + 1.5f) continue;
                if (col != null && col.GetComponentInParent<Unit>() != null) continue;
                p.y = y;
                if (ab != null && NearRunway(ab, p)) continue;
                bool ok = true;
                for (int k = 0; k < 6 && ok; k++)
                {
                    Vector3 q = p + Quaternion.Euler(0f, k * 60f, 0f) * Vector3.forward * clear;
                    if (!Ground(q, out float qy, out _, out Collider qc) || Mathf.Abs(qy - y) > 4f || (qc != null && qc.GetComponentInParent<Unit>() != null)) ok = false;
                }
                if (!ok) continue;
                foreach (Unit u in UnitRegistry.allUnits)
                {
                    if (u == null || u.disabled || Carriers.Is(u)) continue;
                    Vector3 d = u.transform.position - o - p;
                    if (d.x * d.x + d.z * d.z < clear * clear * 1.5f) { ok = false; break; }
                }
                if (!ok) continue;
                at = p;
                return true;
            }
            at = c;
            return false;
        }

        private static bool NearRunway(Airbase ab, Vector3 p)
        {
            if (ab.runways == null) return false;
            Vector3 o = Datum.originPosition;
            foreach (Airbase.Runway rw in ab.runways)
            {
                if (rw == null || rw.Start == null || rw.End == null) continue;
                Vector3 a = rw.Start.position - o, b = rw.End.position - o;
                float half = 40f;
                try { half = rw.GetWidth() * 0.5f; } catch { }
                if (DistToSegment(p, a, b) < half + 60f) return true;
            }
            return false;
        }

        private static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector2 P = new Vector2(p.x, p.z), A = new Vector2(a.x, a.z), B = new Vector2(b.x, b.z), AB = B - A;
            float t = AB.sqrMagnitude > 1f ? Mathf.Clamp01(Vector2.Dot(P - A, AB) / AB.sqrMagnitude) : 0f;
            return (A + AB * t - P).magnitude;
        }

        // ---- Pressure and phases ----

        private static int defendersBefore = -1;
        private static readonly List<KeyValuePair<float, int>> lostLog = new List<KeyValuePair<float, int>>();
        public static int CrowdNearPlayers, BeastsNearPlayers, DefendersLostMinute;

        private static void TickPressure(float now)
        {
            int crowd = 0;
            foreach (Pack p in Director.Packs)
                if (!p.Dead && p.Members.Count > 0 && PlayerDist(p.Centroid) < 2500f) crowd += p.Members.Count;
            int beasts = 0, defenders = 0;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || Carriers.Is(u)) continue;
                if (u.NetworkHQ == bloom)
                {
                    if ((u is GroundVehicle || u is Ship) && PlayerDist(u.transform.position - Datum.originPosition) < 3000f) beasts++;
                }
                else if (u.NetworkHQ != null && !(u is Aircraft)) defenders++;
            }
            if (defendersBefore >= 0 && defenders < defendersBefore) lostLog.Add(new KeyValuePair<float, int>(now, defendersBefore - defenders));
            defendersBefore = defenders;
            lostLog.RemoveAll(kv => now - kv.Key > 60f);
            int lost = 0; foreach (var kv in lostLog) lost += kv.Value;
            CrowdNearPlayers = crowd; BeastsNearPlayers = beasts; DefendersLostMinute = lost;

            float raw = Mathf.Clamp01(crowd / 400f) * 0.5f + Mathf.Clamp01(beasts / 6f) * 0.3f + Mathf.Clamp01(lost / 8f) * 0.4f;
            if (Director.FrameMs > FrameGuard.TargetMs) raw += 0.3f; // a struggling PC gets a breather
            raw = Mathf.Clamp01(raw);
            Pressure = Mathf.Lerp(Pressure, raw, 0.035f); // 2 s ticks: about a minute to settle, so one strafing run is not a peak

            float relaxMax = Waves.IsHard ? Mathf.Min(120f, RelaxSeconds.Value) : RelaxSeconds.Value;
            float relaxMin = Mathf.Min(relaxMax, Waves.IsHard ? 45f : RelaxMinSeconds.Value);
            switch (State)
            {
                case Phase.BuildUp:
                    if (Pressure > 0.7f) Go(Phase.Peak, now);
                    if (Pressure < 0.1f) { if (calmSince < 0f) calmSince = now; } else calmSince = -1f;
                    break;
                case Phase.Peak:
                    if (now - phaseSince > PeakSeconds.Value) Go(Phase.Relax, now);
                    break;
                case Phase.Relax:
                    if ((Pressure < 0.25f && now - phaseSince > relaxMin) || now - phaseSince > relaxMax) Go(Phase.BuildUp, now);
                    break;
            }
        }

        private static void Go(Phase p, float now)
        {
            if (State == p) return;
            BloomLog.Add($"HIVEMIND {State} -> {p} (pressure {Pressure:0.00}, crowd near players {CrowdNearPlayers}, large {BeastsNearPlayers}, defenders lost/min {DefendersLostMinute})");
            State = p;
            phaseSince = now;
            calmSince = -1f;
        }

        /// <summary>Waves ask before releasing a pack: during a relax period nothing comes out within 6 km of a player.</summary>
        public static bool MayRelease()
        {
            if (!Active) return true;
            if (State != Phase.Relax) return true;
            Offensive o = NextReady(false);
            return o != null && PlayerDist(o.SourcePos) > 6000f;
        }

        // ---- Offensives ----

        private static void TickOffensives(float now)
        {
            foreach (Offensive o in Offensives) if (!o.Done) TickOffensive(o, now);
            Offensives.RemoveAll(o => o.Done && now - o.Started > 600f);
            int running = 0; foreach (Offensive o in Offensives) if (!o.Done) running++;
            int allowed = now - started < 600f ? 1 : Mathf.Max(1, MaxOffensives.Value);
            bool calm = calmSince >= 0f && now - calmSince > QuietSeconds.Value;
            if ((running < allowed && State != Phase.Peak && now >= nextObjective) || (calm && running < allowed + 1))
            {
                nextObjective = now + 20f;
                Offensive o = PickObjective(now, calm);
                if (o != null)
                {
                    Offensives.Add(o);
                    if (calm) { calmSince = -1f; BloomLog.Add("HIVEMIND the front went quiet: pushing at the base nearest the player"); }
                }
            }
        }

        private static Offensive PickObjective(float now, bool nearPlayer)
        {
            Airbase best = null; float bestScore = float.MaxValue; Vector3 bestC = Vector3.zero;
            foreach (Airbase ab in bases)
            {
                if (!BaseActive(ab) || ab.CurrentHQ == null || ab.CurrentHQ == bloom) continue;
                if (Targets.ThreeWay ? !Targets.IsEnemyHQ(ab.CurrentHQ) : false) continue;
                if (skipBase.TryGetValue(ab, out float until) && now < until) continue;
                bool taken = false; foreach (Offensive o in Offensives) if (!o.Done && o.Base == ab) taken = true;
                if (taken) continue;
                Vector3 c = ab.center.position - Datum.originPosition;
                NearestHive(c, out float dh);
                float dp = PlayerDist(c);
                float score = nearPlayer ? dp : dh + (dp < 1e8f ? 0.6f * dp : 0f);
                if (score < bestScore) { bestScore = score; best = ab; bestC = c; }
            }
            Vector3 target;
            string name;
            if (best != null) { target = bestC; name = BaseName(best); }
            else
            {
                // No base left to take: the defenders nearest the Bloom.
                foreach (Offensive o in Offensives) if (!o.Done && o.Base == null) return null;
                Vector3 from = hives.Count > 0 ? G(hives[0]) : (Players.Count > 0 ? players[0] : Vector3.zero);
                int ti = Targets.Nearest(from, 1e7f, null);
                if (ti < 0) return null;
                target = Targets.Entries[ti].Pos; name = "the nearest defenders";
            }
            var off = new Offensive { Id = nextOffId++, Base = best, Name = name, Target = target, Started = now };
            Unit src = NearestHive(target, out float dist);
            off.Source = src;
            off.SourcePos = src != null ? G(src) : Waves.SourcePos;
            if (src == null && Flat(off.SourcePos - target) < 2000f) return null; // nowhere sensible to come from
            if (src != null && dist > AssaultReach.Value && hives.Count < MaxHives.Value) TryStage(off, now);
            FindSea(off);
            BloomLog.Add($"HIVEMIND offensive {off.Id} at {name} ({target.x:0},{target.z:0}) from {(src != null ? src.unitName : "-")} {dist / 1000f:0.0} km{(off.Staging ? ", hive rock thrown ahead" : "")}{(off.Coastal ? ", coastal" : "")}");
            return off;
        }

        private static void TryStage(Offensive off, float now)
        {
            if (HiveDrop.RockInFlight) { off.Staging = true; off.StageSince = now; off.StageAt = Vector3.zero; return; }
            Vector3 from = off.SourcePos, to = off.Target;
            Vector3 dir = from - to; dir.y = 0f;
            if (dir.sqrMagnitude < 1f) return;
            dir.Normalize();
            Vector3 side = new Vector3(dir.z, 0f, -dir.x);
            float sea = Datum.LocalSeaY - Datum.originPosition.y;
            for (int k = 0; k < 16; k++)
            {
                // The rock lands 3.5-4.5 km short of the target, but never more than 1.5 x AssaultReach from the hive it
                // comes from: the front moves in steps instead of jumping past bases the Bloom hasn't fought for.
                float back = Mathf.Max(Random.Range(3500f, 4500f), Flat(from - to) - AssaultReach.Value * 1.5f);
                Vector3 p = to + dir * back + side * Random.Range(-700f, 700f) * (k < 8 ? 0.5f : 1.2f);
                if (!Ground(p, out float y, out Vector3 n, out Collider col) || n.y < 0.9f || y < sea + 2f) continue;
                if (col != null && col.GetComponentInParent<Unit>() != null) continue;
                if (!Scatter.IsGround(col)) continue;
                p.y = y;
                if (Targets.Nearest(p, 2500f, null) >= 0) continue;
                if (HiveDrop.AutoDrop(p, off.Source))
                {
                    off.Staging = true; off.StageAt = p; off.StageSince = now; off.StageTries++;
                    BloomLog.Add($"HIVEMIND rock opens an assault line toward {off.Name}: lands at ({p.x:0},{p.z:0})");
                    return;
                }
            }
            off.StageTries++;
            off.Staging = off.StageTries < 3;
            off.StageSince = now;
            off.StageAt = Vector3.zero;
        }

        private static void TickOffensive(Offensive o, float now)
        {
            if (o.Staging)
            {
                if (o.StageAt == Vector3.zero)
                {
                    // waiting for a rock slot, or retrying after no spot was found
                    if (now - o.StageSince > 8f && !HiveDrop.RockInFlight)
                    {
                        if (o.StageTries >= 3) { o.Staging = false; BloomLog.Add($"HIVEMIND offensive {o.Id}: no assault line, coming from {(o.Source != null ? o.Source.unitName : "the hive")}"); }
                        else TryStage(o, now);
                    }
                    return;
                }
                foreach (Unit h in hives)
                    if (h != null && !h.disabled && Flat(G(h) - o.StageAt) < 600f)
                    {
                        o.Source = h; o.SourcePos = G(h); o.Staging = false;
                        BloomLog.Add($"HIVEMIND offensive {o.Id}: forward hive up, {Flat(o.SourcePos - o.Target) / 1000f:0.0} km from {o.Name}");
                        return;
                    }
                if (now - o.StageSince > 70f && !HiveDrop.RockInFlight)
                {
                    if (o.StageTries >= 3) { o.Staging = false; BloomLog.Add($"HIVEMIND offensive {o.Id}: the rocks failed, coming from {(o.Source != null ? o.Source.unitName : "the hive")}"); }
                    else TryStage(o, now);
                }
                return;
            }
            if (o.Source != null && o.Source.disabled)
            {
                // Its hive is gone: the nearest standing one takes over. The ground where it stood still works until then.
                Unit h = NearestHive(o.Target, out float hd);
                if (h != null) { o.Source = h; o.SourcePos = G(h); }
                else o.Source = null;
                // The next hive is far away: throw a new rock ahead of the target rather than march across the map.
                if ((h == null || hd > AssaultReach.Value) && o.Restages < 2 && hives.Count < MaxHives.Value && !HiveDrop.RockInFlight)
                {
                    o.Restages++; o.StageTries = 0;
                    BloomLog.Add($"HIVEMIND offensive {o.Id}: forward hive lost, next hive {(h != null ? hd / 1000f : 0f):0.0} km out, new rock");
                    TryStage(o, now);
                    return;
                }
            }
            // A push that has run for 20 minutes without taking its base, and now only reaches it from far away, is called off.
            if (now - o.Started > 1200f && Flat(o.SourcePos - o.Target) > AssaultReach.Value * 1.5f)
            {
                if (o.Base != null) skipBase[o.Base] = now + 600f;
                End(o, "stalled");
                return;
            }
            if (o.Base != null)
            {
                if (o.Base.CurrentHQ == bloom) { End(o, "taken"); return; }
                if (o.Base.CurrentHQ == null || !BaseActive(o.Base)) { End(o, "gone"); return; }
                // The base can't be taken (not capturable) and its defenders are gone: move on.
                bool defended = Targets.Nearest(o.Target, 1500f, null) >= 0;
                if (!defended) { if (o.ClearSince < 0f) o.ClearSince = now; } else o.ClearSince = -1f;
                if (o.ClearSince >= 0f && now - o.ClearSince > 90f) { skipBase[o.Base] = now + 600f; End(o, "cleared"); }
            }
            else if (Targets.Nearest(o.Target, 2000f, null) < 0)
            {
                int ti = Targets.Nearest(o.Target, 1e7f, null);
                if (ti < 0) { End(o, "no defenders left"); return; }
                o.Target = Targets.Entries[ti].Pos;
            }
        }

        private static void End(Offensive o, string why)
        {
            o.Done = true;
            BloomLog.Add($"HIVEMIND offensive {o.Id} at {o.Name} ends: {why}");
            // Its marching packs go to the next push, or wander to the nearest defenders.
            Offensive next = null;
            foreach (Offensive q in Offensives) if (!q.Done && q != o) { next = q; break; }
            foreach (Pack p in Director.Packs)
            {
                if (p.Dead || p.Garrison || !p.HasGoal || Flat(p.Goal - o.Target) > 300f) continue;
                if (next != null) { p.Goal = next.Target; p.Waypoints = null; }
                else p.HasGoal = false;
            }
        }

        /// <summary>The next offensive with a hive to come out of, in turn. Staging ones count only if wantStaging.</summary>
        private static Offensive NextReady(bool advance)
        {
            int n = Offensives.Count;
            for (int k = 0; k < n; k++)
            {
                Offensive o = Offensives[(releaseTurn + k) % n];
                if (!o.Ready) continue;
                if (advance) releaseTurn = (releaseTurn + k + 1) % Mathf.Max(1, n);
                return o;
            }
            return null;
        }

        /// <summary>Waves: where pack k of a wave comes out. False leaves it to the old rule.</summary>
        public static bool Route(out Vector3 source, out Vector3 target)
        {
            source = target = Vector3.zero;
            if (!Active) return false;
            Offensive o = NextReady(true);
            if (o == null) return false;
            source = o.Source != null && !o.Source.disabled ? G(o.Source) : o.SourcePos;
            target = o.Target;
            return true;
        }

        /// <summary>Riptail packs from the wave plan: the coastal offensive's hive and target, if there is one.</summary>
        public static bool SeaRoute(out Vector3 source, out Vector3 target)
        {
            source = target = Vector3.zero;
            if (!Active) return false;
            foreach (Offensive o in Offensives)
                if (o.Ready && o.Coastal) { source = o.SourcePos; target = o.Target; return true; }
            return false;
        }

        /// <summary>Waves and the reserve hand new packs to the offensive whose target they are walking to.</summary>
        public static void Claim(List<Pack> packs, Vector3 target)
        {
            if (!Active || packs == null) return;
            foreach (Pack p in packs)
            {
                if (p == null || p.Dead) continue;
                p.HasGoal = true;
                p.Goal = target;
                p.Waypoints = null;
            }
        }

        // ---- Pulling back idle Bloom ----

        private class Progress { public Vector3 Pos; public float At; public float RouteEndSince = -1f; }
        private static readonly Dictionary<Pack, Progress> progress = new Dictionary<Pack, Progress>();
        private static readonly Dictionary<object, float> candidates = new Dictionary<object, float>();
        private static readonly Dictionary<Unit, float> unitSeen = new Dictionary<Unit, float>();
        private static readonly List<Pack> pullPacks = new List<Pack>();
        private static readonly List<object> stale = new List<object>();

        private static bool Observed(Unit u)
        {
            if (u == null) return false;
            if (AIStandIns.On && AIStandIns.Targeted(u)) return true;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || hq == bloom || hq.trackingDatabase == null) continue;
                if (hq.trackingDatabase.TryGetValue(u.persistentID, out TrackingInfo ti) && ti != null && Time.timeSinceLevelLoad - ti.lastSpottedTime < TrackMemory.Value) return true;
            }
            return false;
        }

        private static void PullBack(float now)
        {
            float range = State == Phase.Relax ? RelaxCullRange.Value : CullRange.Value;
            bool anyPlayer = players.Count > 0;
            if (!anyPlayer) return; // nobody to keep the fight near
            // Crowd packs.
            pullPacks.Clear();
            var seenPacks = new HashSet<Pack>();
            foreach (Pack p in Director.Packs)
            {
                if (p.Dead || p.Members.Count == 0) continue;
                seenPacks.Add(p);
                if (!progress.TryGetValue(p, out Progress pr)) { progress[p] = pr = new Progress { Pos = p.Centroid, At = now }; }
                bool moved = Flat(p.Centroid - pr.Pos) > 300f;
                if (moved) { pr.Pos = p.Centroid; pr.At = now; }
                bool routeEnd = p.Route != null && p.Route.Length > 0f && p.S >= p.Route.Length - 1f;
                if (routeEnd) { if (pr.RouteEndSince < 0f) pr.RouteEndSince = now; } else pr.RouteEndSince = -1f;

                bool candidate = !p.Garrison && !p.Engaged && p.Target < 0 && p.BridgeSite == null && p.ViaSite == null
                    && p.FoeDist > 2500f && PlayerDist(p.Centroid) > range && !InView(p.Centroid, 300f) && !TheBloom.Swarm.Bosses.IsEscort(p)
                    && !(p.Carrier != null && Observed(p.Carrier))
                    && now - started > 180f // creatures placed by the mission at the start are left alone for a while
                    && ((pr.RouteEndSince >= 0f && now - pr.RouteEndSince > 30f) || now - pr.At > 60f);
                if (!candidate) { candidates.Remove(p); continue; }
                if (!candidates.TryGetValue(p, out float since)) { candidates[p] = now; continue; }
                if (now - since >= 12f) pullPacks.Add(p);
            }
            stale.Clear();
            foreach (var kv in progress) if (!seenPacks.Contains(kv.Key)) stale.Add(kv.Key);
            foreach (object k in stale) { progress.Remove((Pack)k); candidates.Remove(k); }
            if (pullPacks.Count > 0)
            {
                Swarm.Join();
                int total = 0;
                foreach (Pack p in pullPacks)
                {
                    int n = 0;
                    foreach (int i in p.Members) if (Swarm.PackId[i] == p.Id && Swarm.State[i] == CreatureState.Moving) { Swarm.Retire(i); n++; }
                    // Thrown or falling ones stay in the pack (it dies off on its own once it is down to a few).
                    p.Members.RemoveAll(i => Swarm.State[i] == CreatureState.Free || Swarm.PackId[i] != p.Id);
                    if (p.Members.Count == 0) p.Dead = true;
                    candidates.Remove(p);
                    total += n;
                }
                Reserve += total; PulledBack += total;
                if (total > 0) SwarmPlugin.Log.LogInfo($"HIVEMIND pulled {total} idle creatures in {pullPacks.Count} packs back into the hive; reserve {Reserve}");
            }

            // Large animals and sea animals with nothing to do far from every player.
            int units = 0;
            var gone = new List<Unit>();
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ != bloom || Carriers.Is(u) || !(u is GroundVehicle || u is Ship) || u.definition == null) continue;
                string key = u.definition.jsonKey;
                if (key == null || !key.StartsWith("Bloom_")) continue;
                if (TheBloom.Swarm.Bosses.IsBoss(u)) continue;
                if (!unitSeen.ContainsKey(u)) unitSeen[u] = now;
                Vector3 g = G(u);
                if (NearReef(g) || EggFields.IsDefender(u) || u.SavedUnit != null) continue; // mission-placed units stay too // guards of the offshore reefs and of taken bases stay
                bool idle = now - unitSeen[u] > 90f && PlayerDist(g) > range && !InView(g, 100f) && Targets.Nearest(g, 3000f, null) < 0 && !Observed(u)
                            && (u.rb == null || u.rb.linearVelocity.sqrMagnitude < 4f || State == Phase.Relax);
                if (!idle) { candidates.Remove(u); continue; }
                if (!candidates.TryGetValue(u, out float since)) { candidates[u] = now; continue; }
                if (now - since < 30f) continue;
                gone.Add(u);
            }
            foreach (Unit u in gone)
            {
                string key = u.definition.jsonKey;
                candidates.Remove(u); unitSeen.Remove(u);
                Carriers.Destroy(u); // removed with no kill or score, like a stand-in
                unitReserve[key] = (unitReserve.TryGetValue(key, out int r) ? r : 0) + 1;
                units++;
            }
            if (units > 0) { PulledBackUnits += units; SwarmPlugin.Log.LogInfo($"HIVEMIND pulled {units} idle large animals back into the hive"); }
            if (unitSeen.Count > 400) { var dead = new List<Unit>(); foreach (var kv in unitSeen) if (kv.Key == null || kv.Key.disabled) dead.Add(kv.Key); foreach (Unit d in dead) unitSeen.Remove(d); }

            // Roaming flocks that are not after anything.
            for (int n = Flocks.All.Count - 1; n >= 0; n--)
            {
                Flock f = Flocks.All[n];
                bool idle = f.Guard == null && f.AirTarget == null && PlayerDist(f.Center) > range && !InView(f.Center, 400f) && now - f.Born > 60f && !(f.Carrier != null && Observed(f.Carrier))
                            && Targets.Nearest(f.Center, 3000f, null) < 0;
                if (!idle) { candidates.Remove(f); continue; }
                if (!candidates.TryGetValue(f, out float since)) { candidates[f] = now; continue; }
                if (now - since < 20f) continue;
                candidates.Remove(f);
                int k = Flocks.Absorb(f);
                if (k > 0) { FlockReserve++; PulledBackFlocks++; SwarmPlugin.Log.LogInfo($"HIVEMIND flock {f.Id} ({k}) pulled back into the hive"); }
            }
        }

        // ---- Spending the reserve ----

        private static void SpendReserve(float now)
        {
            if (State == Phase.Relax && !Waves.IsHard) return;
            Offensive o = NextReady(false);
            if (o == null) return;
            Vector3 src = o.Source != null && !o.Source.disabled ? G(o.Source) : o.SourcePos;
            if (State == Phase.Relax && PlayerDist(src) < 6000f) return;
            int unit = Mathf.Clamp(Settings.PackUnit, 20, 1000);
            if (Reserve >= Mathf.Min(unit / 2, 40) && Swarm.AliveCount + unit <= Settings.Cap)
            {
                int n = Mathf.Min(unit, Reserve);
                Vector3 c = Waves.SpotBetween(src, o.Target, releaseTurn++);
                Director.LastSpawned.Clear();
                int made = Director.SpawnPacks(c, 1, n, true, o.Target, Settings.RunSpeed.Value);
                Claim(Director.LastSpawned, o.Target);
                if (made > 0) { Reserve -= made; ReserveSpent += made; }
            }
            if (FlockReserve > 0 && Flocks.All.Count < Settings.MaxFlocks.Value)
            {
                Flock f = Flocks.Spawn(src + new Vector3(Random.Range(-250f, 250f), 160f, Random.Range(-250f, 250f)), Mathf.Clamp(Settings.FlockSize.Value, 10, 400));
                if (f != null) FlockReserve--;
            }
        }

        // ---- Large animals ----

        private static Dictionary<string, int> ParseCaps(string spec)
        {
            var d = new Dictionary<string, int>();
            if (string.IsNullOrEmpty(spec)) return d;
            foreach (string part in spec.Split(','))
            {
                string[] kv = part.Split(':');
                if (kv.Length != 2 || !int.TryParse(kv[1].Trim(), out int n)) continue;
                string k = kv[0].Trim();
                d[k.StartsWith("Bloom_") ? k : "Bloom_" + k] = Mathf.Clamp(n, 0, 60);
            }
            return d;
        }

        private static readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        private static void CountBloom()
        {
            counts.Clear();
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ != bloom || Carriers.Is(u) || u.definition == null || u.definition.jsonKey == null) continue;
                string k = u.definition.jsonKey;
                counts[k] = (counts.TryGetValue(k, out int n) ? n : 0) + 1;
            }
        }

        private static int topUpTurn;

        private static void TopUpUnits(float now)
        {
            CountBloom();
            Offensive o = NextReady(false);
            // Orders: every large land animal walks to the offensive nearest it (they march in their own wide front).
            OrderLandUnits();
            if (o == null || State == Phase.Relax || State == Phase.Peak && !Waves.IsHard) return;
            var caps = ParseCaps(UnitCaps.Value);
            if (caps.Count == 0) return;
            var keys = new List<string>(caps.Keys);
            for (int k = 0; k < keys.Count; k++)
            {
                string key = keys[(topUpTurn + k) % keys.Count];
                int have = counts.TryGetValue(key, out int n) ? n : 0;
                if (have >= caps[key]) continue;
                topUpTurn = (topUpTurn + k + 1) % keys.Count;
                if (SpawnLand(key, o)) { if (unitReserve.TryGetValue(key, out int r) && r > 0) unitReserve[key] = r - 1; }
                return; // one every 6 s
            }
        }

        private static bool SpawnLand(string key, Offensive o)
        {
            UnitDefinition def = Carriers.FindByKey(key);
            Spawner sp = NetworkSceneSingleton<Spawner>.i;
            if (def == null || def.unitPrefab == null || sp == null) return false;
            Vector3 src = o.Source != null && !o.Source.disabled ? G(o.Source) : o.SourcePos;
            Vector3 line = o.Target - src; line.y = 0f;
            if (line.sqrMagnitude < 1f) line = Vector3.forward;
            line.Normalize();
            Vector3 p = src + line * Random.Range(80f, 200f) + new Vector3(line.z, 0f, -line.x) * Random.Range(-150f, 150f);
            if (!Ground(p, out float y, out _, out _)) return false;
            p.y = y + def.spawnOffset.y;
            try
            {
                GroundVehicle v = sp.SpawnVehicle(def.unitPrefab, new GlobalPosition(p), Quaternion.LookRotation(line), Vector3.zero, bloom, null, 0.9f, false, null);
                if (v == null) return false;
                Order(v, o.Target);
                return true;
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning($"HIVEMIND {key} spawn failed: {ex.Message}"); return false; }
        }

        private static System.Reflection.MethodInfo orderMethod;
        private static bool orderLooked;

        /// <summary>Gives a large Bloom land animal a place to march to (TheBloom.March.Order, found by name).</summary>
        public static void Order(Unit u, Vector3 g)
        {
            if (!orderLooked)
            {
                orderLooked = true;
                System.Type t = AccessTools.TypeByName("TheBloom.March");
                orderMethod = t != null ? AccessTools.Method(t, "Order", new[] { typeof(Unit), typeof(Vector3) }) : null;
                if (orderMethod == null) SwarmPlugin.Log.LogWarning("HIVEMIND: TheBloom.March.Order not found, large animals pick their own targets");
            }
            if (orderMethod == null || u == null) return;
            try { orderMethod.Invoke(null, new object[] { u, g }); } catch { }
        }

        private static void OrderLandUnits()
        {
            if (Offensives.Count == 0) return;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ != bloom || !(u is GroundVehicle) || Carriers.Is(u) || u.definition == null || u.definition.jsonKey == null) continue;
                if (!u.definition.jsonKey.StartsWith("Bloom_") || TheBloom.Swarm.Bosses.IsBoss(u) && Bosses.Value == false) continue;
                if (EggFields.IsDefender(u) || u.SavedUnit != null) continue; // they hold the base they hatched on
                Vector3 g = G(u);
                if (NearReef(g)) continue;
                Offensive best = null; float bd = float.MaxValue;
                foreach (Offensive o in Offensives)
                {
                    if (o.Done) continue;
                    float d = Flat(o.Target - g);
                    if (d < bd) { bd = d; best = o; }
                }
                if (best != null) Order(u, best.Target);
            }
        }

        // ---- Sea animals ----

        private static void FindSea(Offensive o)
        {
            Vector3 src = o.SourcePos, home = o.Target;
            Vector3 line = home - src; line.y = 0f;
            if (line.sqrMagnitude < 1f) line = Vector3.forward;
            line.Normalize();
            Vector3 side = new Vector3(line.z, 0f, -line.x);
            if (!Riptail.Sea(home, side, line, out Vector3 at) && !Riptail.Sea(home, -side, line, out at)) return;
            o.Coastal = true;
            o.SeaAt = at;
            // Shore: walk from the sea spot toward the target until the ground comes up out of the water.
            Vector3 d = home - at; d.y = 0f;
            float len = d.magnitude;
            d /= Mathf.Max(1f, len);
            float sea = Datum.LocalSeaY - Datum.originPosition.y;
            Vector3 last = at;
            for (float s = 0f; s < len; s += 100f)
            {
                Vector3 p = at + d * s;
                if (Ground(p, out float y, out _, out _) && y > sea - 3f) break;
                last = p;
            }
            o.Shore = new Vector3(last.x, sea, last.z);
            // Warbells hold in water at least 20 m deep, as close to the shore as that allows.
            o.DeepAt = at;
            for (float f = 0.6f; f > 0.05f; f -= 0.1f)
            {
                Vector3 p = Vector3.Lerp(at, o.Shore, f);
                if (Ground(p, out float bed, out _, out _) && sea - bed >= 20f) { o.DeepAt = new Vector3(p.x, sea, p.z); break; }
            }
        }

        private static void TopUpSea(float now)
        {
            Offensive o = null;
            foreach (Offensive q in Offensives) if (!q.Done && q.Coastal) { o = q; break; }
            if (o == null) return;
            CountBloom();
            // Sea animals already out head for the coastal target's shore; Warbells hang back in deep water.
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (!(u is Ship s) || u.disabled || u.NetworkHQ != bloom || Carriers.Is(u) || u.SavedUnit != null || u.definition == null || u.definition.jsonKey == null || !u.definition.jsonKey.StartsWith("Bloom_")) continue;
                Vector3 to = u.definition.jsonKey == "Bloom_Warbell" ? o.DeepAt : o.Shore;
                Vector3 g = G(u);
                if (NearReef(g) && !seaSent.ContainsKey(u)) continue; // reef guards stay with their reef
                if (Flat(g - to) < 300f || (seaSent.TryGetValue(u, out Vector3 was) && Flat(was - to) < 250f)) continue;
                seaSent[u] = to;
                try { s.UnitCommand?.SetDestination(new GlobalPosition(to + new Vector3(Random.Range(-120f, 120f), 0f, Random.Range(-120f, 120f))), false); } catch { }
            }
            if (State == Phase.Relax) return;
            var caps = ParseCaps(SeaCaps.Value);
            foreach (var kv in caps)
            {
                int have = counts.TryGetValue(kv.Key, out int n) ? n : 0;
                if (have >= kv.Value) continue;
                if (SpawnSea(kv.Key, o)) return; // one per pass
            }
        }

        private static readonly Dictionary<Unit, Vector3> seaSent = new Dictionary<Unit, Vector3>();
        private static readonly Dictionary<string, float> seaNext = new Dictionary<string, float>();
        private static readonly List<Vector3> reefs = new List<Vector3>();

        /// <summary>Within 3 km of an offshore reef spawner (its guards).</summary>
        private static bool NearReef(Vector3 g)
        {
            foreach (Vector3 r in reefs) if (Flat(r - g) < 3000f) return true;
            return false;
        }

        private static bool SpawnSea(string key, Offensive o)
        {
            UnitDefinition def = Carriers.FindByKey(key);
            Spawner sp = NetworkSceneSingleton<Spawner>.i;
            if (def == null || def.unitPrefab == null || sp == null) return false;
            // Big swimmers need deep water and come up slowly: at most one of a kind every few minutes.
            bool big = key == "Bloom_Warbell" || key == "Bloom_BrineTyrant";
            float now = Time.time;
            if (seaNext.TryGetValue(key, out float next) && now < next) return false;
            float need = big ? 20f : 12f;
            float sea = Datum.LocalSeaY - Datum.originPosition.y;
            Vector3 at = Vector3.zero;
            bool found = false;
            for (int k = 0; k < 12 && !found; k++)
            {
                Vector3 p = o.SeaAt + new Vector3(Random.Range(-600f, 600f), 0f, Random.Range(-600f, 600f)) + (o.SeaAt - o.Shore).normalized * (k * 150f);
                if (!Ground(p, out float bed, out _, out _) || sea - bed < need) continue;
                at = p; found = true;
            }
            if (!found) { seaNext[key] = now + 60f; return false; }
            seaNext[key] = now + (big ? 300f : 90f);
            Vector3 to = o.Shore - at; to.y = 0f;
            if (to.sqrMagnitude < 1f) to = Vector3.forward;
            at.y = sea + def.spawnOffset.y;
            try
            {
                if (def.unitPrefab.GetComponent<Ship>() != null)
                {
                    Ship s = sp.SpawnShip(def.unitPrefab, new GlobalPosition(at), Quaternion.LookRotation(to.normalized), bloom, null, 0.8f, false);
                    if (s == null) return false;
                    Vector3 dest = key == "Bloom_Warbell" ? o.DeepAt : o.Shore;
                    s.UnitCommand?.SetDestination(new GlobalPosition(dest), false);
                    seaSent[s] = dest;
                }
                else
                {
                    GroundVehicle v = sp.SpawnVehicle(def.unitPrefab, new GlobalPosition(at), Quaternion.LookRotation(to.normalized), Vector3.zero, bloom, null, 0.8f, false, null);
                    if (v == null) return false;
                    Order(v, o.Target);
                }
                BloomLog.Add($"HIVEMIND {def.unitName} comes up off {o.Name} at ({at.x:0},{at.z:0})");
                return true;
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning($"HIVEMIND sea {key} spawn failed: {ex.Message}"); return false; }
        }

        // ---- Bosses ----

        private static void TrySendBoss(float now)
        {
            if (State != Phase.Peak || Waves.Wave < 4 || now - lastBoss < 600f) return;
            string key = BossKey.Value.StartsWith("Bloom_") ? BossKey.Value : "Bloom_" + BossKey.Value;
            foreach (Unit u in UnitRegistry.allUnits)
                if (u != null && !u.disabled && TheBloom.Swarm.Bosses.IsBoss(u)) return; // one alive at most
            Offensive o = NextReady(false);
            if (o == null) return;
            lastBoss = now;
            Vector3 src = o.Coastal ? o.SeaAt : (o.Source != null && !o.Source.disabled ? G(o.Source) : o.SourcePos);
            if (TheBloom.Swarm.Bosses.Spawn(key, src, bloom)) BloomLog.Add($"HIVEMIND sends a {key.Substring(6)} at {o.Name}");
        }

        // ---- Report ----

        private static void Report()
        {
            var sb = new System.Text.StringBuilder();
            foreach (Offensive o in Offensives) if (!o.Done) sb.Append($" [{o.Id} {o.Name}{(o.Staging ? " staging" : "")} {Flat(o.SourcePos - o.Target) / 1000f:0.0}km]");
            int ur = 0; foreach (var kv in unitReserve) ur += kv.Value;
            SwarmPlugin.Log.LogInfo($"HIVEMIND {State} pressure={Pressure:0.00} crowdNearPlayers={CrowdNearPlayers} largeNear={BeastsNearPlayers} lostMin={DefendersLostMinute} reserve={Reserve} unitReserve={ur} flockReserve={FlockReserve} pulled={PulledBack}/{PulledBackUnits}/{PulledBackFlocks} spent={ReserveSpent} hives={hives.Count} eggFields={EggFields.All.Count} players={players.Count} offensives:{sb}");
        }

        public static string Status()
        {
            if (!Active) return "Hivemind: off";
            int ready = 0; foreach (Offensive o in Offensives) if (!o.Done) ready++;
            return $"Hivemind: {State}, pressure {Pressure:0.00}, offensives {ready}, reserve {Reserve}, egg fields {EggFields.All.Count}";
        }

        // ---- Helpers ----

        public static string BaseName(Airbase ab) => ab == null ? "?" : ab.SavedAirbase != null && !string.IsNullOrEmpty(ab.SavedAirbase.DisplayName) ? ab.SavedAirbase.DisplayName : ab.name;

        public static Vector3 G(Unit u) => u.transform.position - Datum.originPosition;

        public static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

        /// <summary>Ground (statics) under a map-frame point: height, normal and the collider hit.</summary>
        public static bool Ground(Vector3 g, out float y, out Vector3 normal, out Collider col)
        {
            Vector3 o = Datum.originPosition;
            if (Physics.Raycast(new Vector3(g.x + o.x, 4000f + o.y, g.z + o.z), Vector3.down, out RaycastHit h, 9000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore))
            {
                y = h.point.y - o.y; normal = h.normal; col = h.collider;
                return true;
            }
            y = g.y; normal = Vector3.up; col = null;
            return false;
        }
    }
}
