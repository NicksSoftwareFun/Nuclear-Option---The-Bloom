using NuclearOption.Networking;
using System.Collections.Generic;
using System.Globalization;
using NuclearOption.SavedMission;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Mission-set swarm waves. A Bloom hive, nest or warren whose settings text (factory productionType, "bloom:...")
    /// also holds "swarm=200/400/800" sends crowd waves of those sizes, one after another:
    ///   swarm=a/b/c...    creatures per wave
    ///   swarmfirst=S      seconds before wave 1 (default 45)
    ///   swarmrest=S       pause after a wave is beaten before the next one (default 40)
    ///   swarmmax=S        the next wave comes after this long even if the last one is still alive (default 360)
    ///   swarmflocks=a/b/c Skate flocks (40 each) per wave
    ///   reinforce=5/6     waves that bring friendly ground reinforcements, set as "reinforce5=MBT1+MBT1+SPAAG1"
    ///   reinforceat=x/z   where reinforcements arrive (global x/z), default 1.5 km behind the defended base
    /// The main mod's own parser skips keys whose values are not plain numbers, so these do not clash.
    /// </summary>
    public static class Waves
    {
        private class Plan
        {
            public Unit Source;
            public int[] Sizes = new int[0];
            public int[] Flocks = new int[0];
            public float First = 45f, Rest = 40f, Max = 360f;
            public int Start;               // creatures already out at mission start
            public int StartWave = 1;       // hard mode starts part way up the wave list (swarmstartwave=3)
            public float Spread = 600f;     // ...scattered this far around the source
            public float Hold = 0f;         // ...and holding still this long before they move
            public bool HasLine; public Vector2 LineA, LineB; // ...spread along this line instead of a circle
            public readonly Dictionary<int, string[]> Reinforce = new Dictionary<int, string[]>();
            public bool HasReinforceAt;
            public Vector2 ReinforceAt;
            public float Expand;            // swarmexpand=s: every s seconds a hive flings a hive rock toward the front
            public int ExpandMax = 16;      // swarmexpandmax: no more flinging once this many hives stand
            public int FlockSize = 40;      // swarmflocksize: Skates per flock
            public string Air;              // swarmair: full Bloom aircraft per wave, e.g. GreatSkate:2+Quillback:4 (grows with the wave)
            public int Grow;                // swarmgrow=n: after the listed waves, keep coming, each n bigger (up to Swarm.MaxAlive)
            public bool Held;               // hold=1: waits for a start order from a mission editor node
            public bool Stopped;            // a stop order ended it
            public int Guard;               // swarmguard=n: flocks kept circling each Bloom_ReefSpawner of the Bloom side
            public int GuardSize = 60;      // swarmguardsize: Skates per guard flock
            public int FlockCap;            // swarmflockcap=n: keep this many roaming flocks up at all times once waves run
            public string AirCap;           // swarmaircap=GreatSkate:4+Quillback:6: keep this many full Bloom aircraft up
            public readonly Dictionary<int, string> Boss = new Dictionary<int, string>(); // swarmboss=Dreadmaw@5+Dreadmaw@9: a boss joins that wave
            public int[] Riptail;           // swarmriptail=0,1,1,2: Riptail packs from the sea per wave (null: Riptail.PacksFor)
            public bool NoHivemind;         // hivemind=0: this mission runs the old way (waves from the hive, timed rocks)
        }

        private static Plan plan;
        private static Vector3 sourcePos;
        private static int released;

        // Every standing hive of the Bloom side sends waves; packs take turns between them.
        private static readonly List<Unit> hives = new List<Unit>();
        private static float hivesAt, nextExpand;

        private static void RefreshHives(float now)
        {
            if (now < hivesAt) return;
            hivesAt = now + 5f;
            hives.Clear();
            FactionHQ hq = plan.Source != null ? plan.Source.NetworkHQ : null;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.definition == null || u.definition.jsonKey == null) continue;
                string k = u.definition.jsonKey;
                if (!(k.StartsWith("Bloom_Hive") || k.StartsWith("Bloom_Warren")) || k.StartsWith("Bloom_HiveBoulder")) continue;
                if (hq != null && u.NetworkHQ != hq) continue;
                hives.Add(u);
            }
        }

        // Reefs at sea get flocks that stay over them (Nick 12-28 20:50: the offshore hive is defended by sea creatures and flocks).
        private static float guardsAt;
        private static readonly List<Unit> reefs = new List<Unit>();
        private static void TickGuards(float now)
        {
            if (plan.Guard <= 0 || now < guardsAt) return;
            guardsAt = now + 20f;
            FactionHQ hq = plan.Source != null ? plan.Source.NetworkHQ : null;
            // Collect first: spawning a flock adds a unit to the registry and broke the loop ("Collection was modified").
            reefs.Clear();
            foreach (Unit r in UnitRegistry.allUnits)
                if (r != null && !r.disabled && r.definition != null && r.definition.jsonKey == "Bloom_ReefSpawner" && (hq == null || r.NetworkHQ == hq)) reefs.Add(r);
            foreach (Unit u in reefs)
            {
                int have = 0;
                foreach (Flock f in Flocks.All) if (f.Guard == u) have++;
                // One new flock per reef per pass, so lost guards come back over a minute or two instead of all at once.
                if (have >= plan.Guard || Flocks.All.Count >= Settings.MaxFlocks.Value + plan.Guard) continue;
                Vector3 c = G(u) + new Vector3(Random.Range(-600f, 600f), 180f, Random.Range(-600f, 600f));
                Flock nf = Flocks.Spawn(c, plan.GuardSize);
                if (nf != null) { nf.Guard = u; BloomLog.Add($"Guard flock {nf.Id} over {u.unitName} ({have + 1}/{plan.Guard})"); }
            }
        }

        // Nick 12-28 21:57: flocks and full units are special and should sit at their caps nearly all the time.
        // Every 8 s, one roaming flock and one aircraft of each kind come up from a hive while below the cap.
        private static float capsAt;
        private static int capTurn;
        private static void TickCaps(float now)
        {
            if (now < capsAt || Wave <= 0 || plan.Stopped) return;
            capsAt = now + 8f;
            Unit h = hives.Count > 0 ? hives[capTurn++ % hives.Count] : plan.Source;
            Vector3 at = h != null && !h.disabled ? G(h) : sourcePos;
            if (plan.FlockCap > 0)
            {
                int roaming = 0;
                foreach (Flock f in Flocks.All) if (f.Guard == null) roaming++;
                if (roaming < plan.FlockCap)
                    Flocks.Spawn(at + new Vector3(Random.Range(-250f, 250f), 160f, Random.Range(-250f, 250f)), Mathf.Clamp(plan.FlockSize, 10, 400));
            }
            if (string.IsNullOrEmpty(plan.AirCap) || plan.Source == null) return;
            FactionHQ hq = plan.Source.NetworkHQ;
            Spawner sp = NetworkSceneSingleton<Spawner>.i;
            if (hq == null || sp == null) return;
            foreach (string part in plan.AirCap.Split('+'))
            {
                string[] kv = part.Split(':');
                if (kv.Length != 2 || !int.TryParse(kv[1], out int cap)) continue;
                string key = kv[0].StartsWith("Bloom_") ? kv[0] : "Bloom_" + kv[0];
                int alive = 0;
                foreach (Unit u in UnitRegistry.allUnits)
                    if (u != null && !u.disabled && u.NetworkHQ == hq && u.definition != null && u.definition.jsonKey == key) alive++;
                if (alive >= cap) continue;
                UnitDefinition def = Carriers.FindByKey(key);
                if (def == null || def.unitPrefab == null) continue;
                int ti = Targets.Nearest(at, 1e7f, null);
                Vector3 toward = ti >= 0 ? Targets.Entries[ti].Pos - at : Vector3.forward;
                toward.y = 0f;
                if (toward.sqrMagnitude < 1f) toward = Vector3.forward;
                toward.Normalize();
                Vector3 p = at + new Vector3(Random.Range(-300f, 300f), 500f, Random.Range(-300f, 300f));
                try
                {
                    sp.SpawnAircraft(null, def.unitPrefab, new Loadout(), 1f, default(LiveryKey), new GlobalPosition(p),
                        Quaternion.LookRotation(toward), toward * 90f, null, hq, $"Bloom {def.unitName} {alive + 1}", 0.6f, 0.6f);
                }
                catch (System.Exception ex) { SwarmPlugin.Log.LogWarning($"swarmaircap spawn {key} failed: {ex.Message}"); }
            }
        }

        private static Vector3 SpawnSpot(int k)
        {
            Vector3 src = sourcePos;
            if (hives.Count > 0)
            {
                Unit h = hives[(k / 3) % hives.Count];
                if (h != null && !h.disabled) src = G(h);
            }
            int ti = Targets.Nearest(src, 1e7f, null);
            Vector3 home = ti >= 0 ? Targets.Entries[ti].Pos : src;
            return SpotBetween(src, home, k);
        }

        /// <summary>
        /// Where pack k comes out between a hive (src) and what it is sent at (home): at the hive, or a third or 60% of
        /// the way, never closer than 1.8 km to home, on dry flat ground. Map frame.
        /// </summary>
        public static Vector3 SpotBetween(Vector3 src, Vector3 home, int k)
        {
            Vector3 d = home - src; d.y = 0f;
            float len = d.magnitude;
            Vector3 dir = len > 1f ? d / len : Vector3.forward;
            Vector3 right = new Vector3(dir.z, 0f, -dir.x);
            // Never closer than 1.8 km to the defenders.
            float f = (k % 3) == 0 ? 0f : (k % 3) == 1 ? 0.35f : 0.6f;
            float along = Mathf.Min(len * f, Mathf.Max(0f, len - 1800f));
            float ang = Random.value * Mathf.PI * 2f;
            // Dry ground only: step back toward the hive until the spot is land (waves were coming out over the bay).
            Vector3 o = Datum.originPosition;
            for (int tryN = 0; tryN < 8; tryN++)
            {
                float a = along * (1f - tryN / 8f);
                Vector3 p = src + dir * a + right * Random.Range(-250f, 250f) * (f > 0f ? 1f : 0.3f)
                    + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * Random.Range(20f, 80f);
                if (Physics.Raycast(new Vector3(p.x + o.x, 4000f + o.y, p.z + o.z), Vector3.down, out RaycastHit h, 8000f, (1 << PhysicsLayers.Statics) | (1 << 4), QueryTriggerInteraction.Ignore)
                    && h.collider.gameObject.layer != 4 && h.point.y - o.y > 1f && h.normal.y > 0.7f
                    && Scatter.IsGround(h.collider) && !Roads.DeckHeight(h.point - o, out _))
                {
                    p.y = h.point.y - o.y;
                    return p;
                }
            }
            return src;
        }
        private static FactionHQ defenders;
        private static bool scanned;
        private static float scanAt;
        public static int Wave; // 1-based, 0 before the first
        private static int toSpawn;
        private static float nextRelease, nextWaveAt, waveStart, clearedAt = -1f;
        private static readonly List<Pack> wavePacks = new List<Pack>();
        private static string banner;
        private static float bannerUntil;
        public static bool Running => plan != null;
        private static int beatenUpTo;

        // ---- Mission editor nodes (The Bloom's "Bloom Waves" outcome and "Bloom Status" objective) ----

        /// <summary>True when the swarm itself comes in waves, so that a mission's wave numbers mean the swarm's.</summary>
        public static bool Counts => plan != null && plan.Sizes.Length > 0;

        /// <summary>Living crowd creatures.</summary>
        public static int Alive => Swarm.AliveCount;

        /// <summary>Crowd creatures killed since the mission started.</summary>
        public static int Killed => Swarm.TotalKilled;

        /// <summary>True once wave 'wave' (1-based) has been brought down to its last tenth.</summary>
        public static bool IsBeaten(int wave) => wave >= 1 && wave <= beatenUpTo;

        /// <summary>True when every planned wave has been sent and beaten and nothing is still to come.</summary>
        public static bool AllBeaten()
        {
            if (plan == null || plan.Held || toSpawn > 0 || Wave == 0) return false;
            if (!plan.Stopped && Wave < plan.Sizes.Length) return false;
            return beatenUpTo >= Wave;
        }

        /// <summary>
        /// An order from a mission editor node, server only. order is "do=start|stop|now|set" plus any plan keys the
        /// author changed: wave (number of waves), every (longest gap between waves, s), swarm (creatures per wave from
        /// now on), swarmrest (pause after a wave is beaten), and the hive settings keys. source null means every hive.
        /// </summary>
        public static void Order(Unit source, string order)
        {
            try
            {
                if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
                if (string.IsNullOrEmpty(order)) return;
                var kv = new Dictionary<string, string>();
                foreach (string part in order.Split(','))
                {
                    int eq = part.IndexOf('=');
                    if (eq > 0) kv[part.Substring(0, eq).Trim().ToLowerInvariant()] = part.Substring(eq + 1).Trim();
                }
                kv.TryGetValue("do", out string act);
                act = (act ?? "set").ToLowerInvariant();
                bool hasSwarm = kv.ContainsKey("swarm");
                float now = Time.time;

                if (plan != null && source != null && plan.Source != source && !((act == "now" || act == "start") && hasSwarm)) return;
                if (plan == null)
                {
                    if (source == null && !(act == "now" || act == "start")) return;
                    if (source == null && act == "start" && !hasSwarm) return;
                    Unit src = source ?? AnyBloomSource();
                    if (src == null) { SwarmPlugin.Log.LogWarning("WAVES order " + order + ": no Bloom unit to send waves from"); return; }
                    plan = new Plan { Source = src, Held = true, First = 3f };
                    scanned = true;
                }
                else if (source != null && plan.Source != source) plan.Source = source;

                if (!setUp && plan.Source != null) { bool held = plan.Held; plan.Held = true; SetUp(now); plan.Held = held; }

                // Values first.
                int left = Mathf.Max(0, plan.Sizes.Length - Wave);
                int count = kv.TryGetValue("wave", out string ws) ? Mathf.Clamp((int)F(ws, 0f), 0, 999) : -1;
                foreach (var p in kv)
                {
                    switch (p.Key)
                    {
                        case "do": case "wave": case "swarm": break;
                        case "every": plan.Max = Mathf.Max(5f, F(p.Value, plan.Max)); break;
                        default: Apply(plan, p.Key, p.Value); break;
                    }
                }
                if (hasSwarm || count >= 0)
                {
                    int[] given = hasSwarm ? Ints(kv["swarm"]) : new int[0];
                    int per = given.Length > 0 ? given[given.Length - 1] : (plan.Sizes.Length > 0 ? plan.Sizes[plan.Sizes.Length - 1] : 200);
                    int total = count >= 0 ? count : Mathf.Max(Wave + Mathf.Max(left, given.Length), act == "now" ? Wave + 1 : 0);
                    var sizes = new List<int>(plan.Sizes);
                    while (sizes.Count > total && sizes.Count > Wave) sizes.RemoveAt(sizes.Count - 1);
                    while (sizes.Count < total) sizes.Add(per);
                    if (hasSwarm)
                        for (int w = Wave; w < sizes.Count; w++) sizes[w] = given.Length > 1 && w - Wave < given.Length ? given[w - Wave] : per;
                    plan.Sizes = sizes.ToArray();
                    int peak = 0; foreach (int z in plan.Sizes) peak = Mathf.Max(peak, z);
                    if (act == "set" && hasSwarm)
                    {
                        // A smaller plan (the offshore hive's calm order) has to shrink the land swarm: the cap drops to
                        // the new wave size and the rest of the current wave stays in the ground. Before this the cap
                        // kept the old 24,200 and the swarm never thinned (playtest 12-28 22:48).
                        int rest = 0; for (int w = Wave; w < plan.Sizes.Length; w++) rest = Mathf.Max(rest, plan.Sizes[w]);
                        if (rest > 0) Settings.CapOverride = Mathf.Min(Swarm.MaxAlive, rest + 200);
                        toSpawn = Mathf.Min(toSpawn, per);
                    }
                    else Settings.CapOverride = Mathf.Max(Settings.CapOverride, Mathf.Min(Swarm.MaxAlive, peak + 200));
                }

                switch (act)
                {
                    case "start":
                        plan.Stopped = false;
                        if (plan.Held) { plan.Held = false; Begin(now); if (!kv.ContainsKey("swarmfirst")) nextWaveAt = Mathf.Min(nextWaveAt, now + 3f); }
                        else if (Wave < plan.Sizes.Length && toSpawn == 0) nextWaveAt = Mathf.Min(nextWaveAt, now + (kv.ContainsKey("swarmfirst") ? plan.First : 3f));
                        break;
                    case "stop":
                        plan.Stopped = true;
                        toSpawn = 0;
                        Banner("The hive has gone quiet", 6f);
                        break;
                    case "now":
                        plan.Stopped = false; plan.Held = false;
                        if (Wave >= plan.Sizes.Length)
                        {
                            var l = new List<int>(plan.Sizes);
                            l.Add(plan.Sizes.Length > 0 ? plan.Sizes[plan.Sizes.Length - 1] : 200);
                            plan.Sizes = l.ToArray();
                        }
                        int carry = toSpawn;
                        StartWave(now);
                        toSpawn += carry; // the rest of a wave still coming out keeps coming
                        break;
                }
                BloomLog.Add($"WAVES order {order}: wave {Wave} of {plan.Sizes.Length}{(plan.Held ? ", held" : "")}{(plan.Stopped ? ", stopped" : "")}");
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogError("WAVES order failed: " + ex); }
        }

        /// <summary>The hive nearest the defenders flings a hive rock 1.5-2.8 km further toward them.</summary>
        private static void Expand(float now)
        {
            if (nextExpand <= 0f) nextExpand = now + plan.Expand;
            if (now < nextExpand) return;
            nextExpand = now + plan.Expand;
            if (hives.Count == 0 || hives.Count >= plan.ExpandMax || HiveDrop.RockInFlight)
            {
                SwarmPlugin.Log.LogInfo($"WAVES expand skipped: hives={hives.Count}/{plan.ExpandMax} rockInFlight={HiveDrop.RockInFlight}");
                return;
            }
            Unit front = null; float best = float.MaxValue; Vector3 toward = Vector3.zero;
            foreach (Unit h in hives)
            {
                if (h == null || h.disabled) continue;
                Vector3 hg = G(h);
                int ti = Targets.Nearest(hg, 1e7f, null);
                if (ti < 0) continue;
                Vector3 d = Targets.Entries[ti].Pos - hg; d.y = 0f;
                if (d.magnitude < best) { best = d.magnitude; front = h; toward = d; }
            }
            if (front == null) return;
            Vector3 dir = toward.normalized, right = new Vector3(dir.z, 0f, -dir.x);
            // Defenders already close to the front hive: spread sideways instead of stopping (escal1 stopped at minute 22).
            if (best < 2400f) { float a = Random.value < 0.5f ? 90f : -90f; dir = Quaternion.Euler(0f, a + Random.Range(-35f, 35f), 0f) * dir; right = new Vector3(dir.z, 0f, -dir.x); best = 4400f; }
            Vector3 o = Datum.originPosition;
            for (int tryN = 0; tryN < 10; tryN++)
            {
                float step = Mathf.Min(Random.Range(1500f, 2800f), best - 1600f);
                Vector3 g = G(front) + dir * step + right * Random.Range(-900f, 900f);
                if (!Physics.Raycast(new Vector3(g.x + o.x, 4000f + o.y, g.z + o.z), Vector3.down, out RaycastHit h, 8000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)) continue;
                if (h.normal.y < 0.9f || h.point.y - o.y < 2f || h.collider.GetComponentInParent<Unit>() != null) continue;
                g.y = h.point.y - o.y;
                if (HiveDrop.AutoDrop(g, front)) BloomLog.Add($"WAVES expand: {front.definition.jsonKey} flings a hive rock to ({g.x:0},{g.z:0}), {hives.Count} hives standing");
                else SwarmPlugin.Log.LogInfo("WAVES expand: drop refused");
                return;
            }
            SwarmPlugin.Log.LogInfo("WAVES expand: no flat open ground found ahead of the front hive");
        }

        private static Unit AnyBloomSource()
        {
            Unit best = null;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.definition == null || u.definition.jsonKey == null) continue;
                string k = u.definition.jsonKey;
                if (!k.StartsWith("Bloom_") || k == "Bloom_HiveBoulder") continue;
                if (k.StartsWith("Bloom_Hive") || k.StartsWith("Bloom_Warren")) return u;
                if (best == null && u is Building) best = u;
            }
            return best;
        }

        public static void Reset()
        {
            plan = null; defenders = null; scanned = false; Wave = 0; toSpawn = 0; wavePacks.Clear(); banner = null; clearedAt = -1f;
            beatenUpTo = 0; Swarm.TotalKilled = 0; setUp = false; hives.Clear(); hivesAt = 0f; nextExpand = 0f;
        }

        private static Plan Parse(Unit u, string text)
        {
            if (string.IsNullOrEmpty(text) || (!text.Contains("swarm=") && !text.Contains("swarmstart="))) return null;
            var p = new Plan { Source = u };
            int start = text.IndexOf(':');
            foreach (string part in text.Substring(start + 1).Split(','))
            {
                int eq = part.IndexOf('=');
                if (eq < 1) continue;
                Apply(p, part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim());
            }
            return p.Sizes.Length > 0 || p.Start > 0 ? p : null;
        }

        private static void Apply(Plan p, string k, string v)
        {
                switch (k)
                {
                    case "hold": p.Held = F(v, 0f) > 0.5f; break;
                    case "hivemind": p.NoHivemind = F(v, 1f) < 0.5f; break;
                    case "swarmexpand": p.Expand = Mathf.Max(0f, F(v, 0f)); break;
                    case "swarmexpandmax": p.ExpandMax = Mathf.Clamp((int)F(v, 16f), 1, 64); break;
                    case "swarmgrow": p.Grow = Mathf.Clamp((int)F(v, 0f), 0, 4000); break;
                    case "swarm": p.Sizes = Ints(v); break;
                    case "swarmflocks": p.Flocks = Ints(v); break;
                    case "swarmflocksize": int.TryParse(v, out p.FlockSize); break;
                    case "swarmair": p.Air = v; break;
                    case "swarmriptail": p.Riptail = Ints(v); break;
                    case "swarmboss":
                        foreach (string b in v.Split('+')) { string[] kw = b.Split('@'); if (kw.Length == 2 && int.TryParse(kw[1], out int bw)) p.Boss[bw] = kw[0].StartsWith("Bloom_") ? kw[0] : "Bloom_" + kw[0]; }
                        break;
                    case "swarmflockcap": p.FlockCap = Mathf.Clamp((int)F(v, 0f), 0, 64); break;
                    case "swarmaircap": p.AirCap = v; break;
                    case "swarmguard": p.Guard = Mathf.Clamp((int)F(v, 0f), 0, 8); break;
                    case "swarmguardsize": p.GuardSize = Mathf.Clamp((int)F(v, 60f), 10, 400); break;
                    case "swarmfirst": p.First = F(v, p.First); break;
                    case "swarmstartwave": p.StartWave = Mathf.Clamp((int)F(v, 1f), 1, 999); break;
                    case "swarmrest": p.Rest = F(v, p.Rest); break;
                    case "swarmmax": p.Max = F(v, p.Max); break;
                    case "swarmstart": p.Start = Mathf.Clamp((int)F(v, 0f), 0, Swarm.MaxAlive); break;
                    case "swarmspread": p.Spread = Mathf.Clamp(F(v, p.Spread), 50f, 5000f); break;
                    case "swarmhold": p.Hold = Mathf.Clamp(F(v, 0f), 0f, 3600f); break;
                    case "swarmline":
                    {
                        string[] q = v.Split('/');
                        if (q.Length == 4) { p.LineA = new Vector2(F(q[0], 0f), F(q[1], 0f)); p.LineB = new Vector2(F(q[2], 0f), F(q[3], 0f)); p.HasLine = true; }
                        break;
                    }
                    case "reinforceat":
                    {
                        string[] xz = v.Split('/');
                        if (xz.Length == 2) { p.ReinforceAt = new Vector2(F(xz[0], 0f), F(xz[1], 0f)); p.HasReinforceAt = true; }
                        break;
                    }
                    default:
                        if (k.StartsWith("reinforce") && int.TryParse(k.Substring(9), out int w)) p.Reinforce[w] = v.Split('+');
                        break;
                }
        }

        private static int[] Ints(string v)
        {
            var l = new List<int>();
            foreach (string s in v.Split('/')) if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) l.Add(Mathf.Max(0, n));
            return l.ToArray();
        }

        private static float F(string v, float d) => float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : d;

        private static Vector3 G(Unit u) => u.transform.position - Datum.originPosition;

        public static void Tick()
        {
            if (!MissionManager.IsRunning || Datum.origin == null) { if (scanned) { Reset(); Bosses.Reset(); SeaSpawn.Reset(); } return; }
            if (Assault.Active) return;
            float now = Time.time;
            Bosses.Tick(now);
            SeaSpawn.Tick(now);
            if (!scanned)
            {
                if (Time.timeSinceLevelLoad < 5f || now < scanAt) return;
                scanAt = now + 5f;
                if (plan == null) foreach (Unit u in UnitRegistry.allUnits)
                {
                    if (u == null || u.disabled || u.definition == null || u.definition.jsonKey == null || !u.definition.jsonKey.StartsWith("Bloom_")) continue;
                    string text = (u.SavedUnit as SavedBuilding)?.factoryOptions?.productionType;
                    Plan p = Parse(u, text);
                    if (p != null) { plan = p; break; }
                }
                if (Time.timeSinceLevelLoad > 30f || plan != null) scanned = true;
                if (plan == null) return;
                if (!setUp) SetUp(now);
                return;
            }
            if (plan == null) return;
            TickPlan(now);
        }

        private static bool setUp;

        private static void SetUp(float now)
        {
                setUp = true;
                if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-bloomwavesfast") >= 0)
                {
                    // Test runs: waves every 45 s whatever happens, so all six fire in a short run.
                    plan.First = 10f; plan.Rest = 10f; plan.Max = 45f;
                }
                sourcePos = G(plan.Source);
                // The waves attack the side that is not the hive's, whoever the local player is (or a spectator).
                FactionHQ bloom = plan.Source.NetworkHQ;
                foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                    if (hq != null && hq != bloom) { defenders = hq; break; }
                if (defenders != null) { Targets.ForcedHQ = defenders; Targets.Refresh(); }
                int peak = plan.Start; foreach (int s in plan.Sizes) peak = Mathf.Max(peak, s);
                Settings.CapOverride = Mathf.Max(Settings.CapOverride, Mathf.Min(Swarm.MaxAlive, peak + 200));
                if (plan.Held) { BloomLog.Add($"WAVES from {plan.Source.definition.jsonKey} held until a start order"); return; }
                Begin(now);
        }

        private static void Begin(float now)
        {
                nextWaveAt = now + plan.First;
                // Earlier waves count as already sent, so the first one out is StartWave.
                if (plan.StartWave > 1 && plan.Sizes.Length > 0) { Wave = Mathf.Min(plan.StartWave, plan.Sizes.Length) - 1; beatenUpTo = Wave; }
                if (plan.Start > 0) PreSpawn(now);
                BloomLog.Add($"WAVES planned from {plan.Source.definition.jsonKey}: {string.Join(", ", System.Array.ConvertAll(plan.Sizes, x => x.ToString()))}; first in {plan.First:0} s");
                if (plan.Sizes.Length > 0) Banner(plan.First < 1f ? "The hive is already moving" : $"The hive is stirring. First wave in {plan.First:0} seconds", 8f);
        }

        private static void TickPlan(float now)
        {
            if (plan.Held) return;
            RefreshHives(now);
            TickGuards(now);
            TickCaps(now);
            // The hivemind throws its rocks only to open assault lines, so the timed rocks stop while it runs.
            if (plan.Expand > 0f && !plan.Stopped && !Hivemind.Active) Expand(now);
            // During a relax period the next wave waits.
            if (Hivemind.Relaxing && Wave > 0 && toSpawn == 0) nextWaveAt += Time.deltaTime;
            if (plan.Grow > 0 && !plan.Stopped && Wave > 0 && Wave >= plan.Sizes.Length && toSpawn == 0)
            {
                var l = new List<int>(plan.Sizes);
                l.Add(Mathf.Min(Swarm.MaxAlive, (l.Count > 0 ? l[l.Count - 1] : 400) + plan.Grow));
                plan.Sizes = l.ToArray();
                Settings.CapOverride = Mathf.Max(Settings.CapOverride, Mathf.Min(Swarm.MaxAlive, plan.Sizes[plan.Sizes.Length - 1] + 200));
            }
            // Waves keep coming out of the ground where the hive stood even if the player destroys it.
            if (plan.Source != null && !plan.Source.disabled) sourcePos = G(plan.Source);

            // Release the current wave in packs from the source, a few seconds apart (the hivemind holds them back
            // near the players during a relax period).
            if (toSpawn > 0 && now >= nextRelease && Hivemind.MayRelease())
            {
                int size = Mathf.Clamp(Settings.PackUnit, 20, 1000);
                int n = Mathf.Min(size, toSpawn);
                // Packs burst out of the ground at the hive and at two points along the way to the defenders,
                // so the bulk of a wave is on the move within a minute instead of trickling out of one spot.
                bool hm = Hivemind.Route(out Vector3 hmSource, out Vector3 hmTarget);
                Vector3 c = hm ? SpotBetween(hmSource, hmTarget, released) : SpawnSpot(released);
                if (released < 3) BloomLog.Add($"WAVES spawn spot {released % 3} at ({c.x:0},{c.z:0})");
                released++;
                Director.LastSpawned.Clear();
                int made = Director.SpawnPacks(c, 1, n, hm, hm ? hmTarget : Vector3.zero, Settings.RunSpeed.Value);
                if (hm) Hivemind.Claim(Director.LastSpawned, hmTarget);
                wavePacks.AddRange(Director.LastSpawned);
                toSpawn -= Mathf.Max(made, n); // don't stall if the cap trims a pack
                nextRelease = now + 0.45f;
            }

            if (now >= nextReport) { nextReport = now + 10f; Report(); }

            if (plan.Stopped || Wave >= plan.Sizes.Length)
            {
                if (Wave > 0 && Wave <= plan.Sizes.Length && toSpawn == 0 && clearedAt < 0f && AliveInWave() <= Mathf.Max(10, plan.Sizes[Wave - 1] / 10)) { clearedAt = now; beatenUpTo = Wave; }
                if (plan.Stopped) return;
                if (Wave > 0 && toSpawn == 0 && AliveInWave() == 0 && banner != "Every wave beaten")
                    Banner("Every wave beaten", 12f);
                return;
            }

            // Next wave: after the last is (almost) beaten plus a rest, or after the longest wait.
            if (Wave > 0 && toSpawn == 0)
            {
                int alive = AliveInWave();
                int size = plan.Sizes[Wave - 1];
                if (clearedAt < 0f && alive <= Mathf.Max(10, size / 10))
                {
                    clearedAt = now;
                    beatenUpTo = Wave;
                    nextWaveAt = Mathf.Min(nextWaveAt, now + plan.Rest);
                    Banner($"Wave {Wave} beaten. Wave {Wave + 1} in {plan.Rest:0} seconds", 6f);
                }
            }
            if (now >= nextWaveAt && toSpawn == 0) StartWave(now);
        }

        /// <summary>Fills the area round the source with creatures that are already out when the mission starts.</summary>
        private static void PreSpawn(float now)
        {
            int left = plan.Start, made = 0;
            int size = Mathf.Clamp(Settings.PackUnit, 20, 1000);
            bool burrow = Settings.BurrowSpawn.Value;
            Settings.BurrowSpawn.Value = false; // they are already out, not digging up
            try
            {
                int packs = Mathf.CeilToInt(plan.Start / (float)size);
                for (int guard = 0; left > 0 && guard < 400; guard++)
                {
                    Vector3 c = StartSpot(guard % Mathf.Max(1, packs), packs);
                    Director.LastSpawned.Clear();
                    int n = Director.SpawnPacks(c, 1, Mathf.Min(size, left), false, Vector3.zero, Settings.RunSpeed.Value);
                    if (n <= 0) break;
                    foreach (Pack p in Director.LastSpawned) p.NextThink = now + plan.Hold + Random.Range(0f, 3f);
                    left -= n; made += n;
                }
            }
            finally { Settings.BurrowSpawn.Value = burrow; }
            BloomLog.Add($"WAVES {made} creatures out at the start within {plan.Spread:0} m, holding {plan.Hold:0} s");
        }

        private static float nextReport;

        /// <summary>Log line every 10 s: where the swarm is and what its packs are doing.</summary>
        private static void Report()
        {
            int ti = Targets.Nearest(sourcePos, 1e7f, null);
            Vector3 home = ti >= 0 ? Targets.Entries[ti].Pos : sourcePos;
            int engaged = 0, moving = 0, idle = 0, noRoute = 0;
            float nearest = float.MaxValue, sumD = 0f; int nd = 0;
            Pack lead = null;
            foreach (Pack p in Director.Packs)
            {
                if (p.Dead || p.Members.Count == 0) continue;
                if (p.Engaged) engaged++;
                else if (p.Route == null) noRoute++;
                else if (p.S >= p.Route.Length - 1f) idle++;
                else moving++;
                Vector3 d = p.Centroid - home; d.y = 0f;
                float m = d.magnitude; if (m < nearest) { nearest = m; lead = p; } sumD += m * p.Members.Count; nd += p.Members.Count;
            }
            SwarmPlugin.Log.LogInfo($"WAVES report wave={Wave} alive={Swarm.AliveCount} toSpawn={toSpawn} packs engaged={engaged} moving={moving} routeEnd={idle} noRoute={noRoute} garrisons={Director.GarrisonCount}/{Director.GarrisonCreatures} nearestPack={(nearest < 1e8f ? nearest : -1f):0} m meanDist={(nd > 0 ? sumD / nd : -1f):0} m from ({home.x:0},{home.z:0}) flood={Swarm.KilledByFlood} creepCells={Creep.Cells.Count} scatter={Scatter.Pieces}");
            int dv = 0, da = 0, db = 0;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || Carriers.Is(u) || !(Targets.ThreeWay ? Targets.IsEnemyHQ(u.NetworkHQ) : defenders != null && u.NetworkHQ == defenders)) continue;
                if (u is GroundVehicle) dv++; else if (u is Aircraft) da++; else if (u is Building) db++;
            }
            SwarmPlugin.Log.LogInfo($"WAVES perf fps={1000f / Mathf.Max(1f, Director.FrameMs):0} sim={Director.SimMs:0.0} ms draw={Director.DrawMs:0.0} ms (packs {Director.PacksMs:0.0} step {Director.StepMs:0.0} crowd {SwarmRenderer.RenderMs:0.0}) alive={Swarm.AliveCount} corpses={Swarm.CorpseCount} packs={Director.Packs.Count} packSize={Settings.PackUnit} drawn full/mid/far/culled={SwarmRenderer.DrawnFull}/{SwarmRenderer.DrawnMid}/{SwarmRenderer.DrawnFar}/{SwarmRenderer.Culled} threads={Par.Workers} cap={Settings.Cap} retired={FrameGuard.Retired} lostTime={FrameGuard.LostSeconds:0.00}s maxFrame={FrameGuard.MaxFrameMs:0}ms gcInMax={FrameGuard.MaxFrameGc} hives={hives.Count} defenders vehicles={dv} aircraft={da} buildings={db} killed={Swarm.TotalKilled}");
            FrameGuard.MaxFrameMs = 0f;
            if (lead != null)
            {
                // Why the front pack is where it is: its route, anchor speed, how spread out it is, and what it is after.
                Vector3 c = lead.Centroid, anchor = lead.Route != null && lead.Route.Points.Count > 0 ? lead.Route.PointAt(lead.S, out _, out _) : c;
                Vector3 end = lead.Route != null && lead.Route.Points.Count > 0 ? lead.Route.Points[lead.Route.Points.Count - 1] : c;
                float spd = 0f; int ns = 0;
                foreach (int i in lead.Members) if (Swarm.IsAlive(i)) { spd += Swarm.Vel[i].magnitude; ns++; }
                string tgt = lead.Target >= 0 && lead.Target < Targets.Entries.Count ? $"{Targets.Entries[lead.Target].Pos.x:0},{Targets.Entries[lead.Target].Pos.z:0}" : "none";
                SwarmPlugin.Log.LogInfo($"WAVES lead pack {lead.Id} n={lead.Members.Count} at ({c.x:0},{c.y:0},{c.z:0}) S={lead.S:0}/{(lead.Route != null ? lead.Route.Length : 0f):0} anchorSpeed={lead.AnchorSpeed:0.0} cohesion={lead.Cohesion:0.00} memberSpeed={(ns > 0 ? spd / ns : 0f):0.0} anchorGap={(anchor - c).magnitude:0} routeEnd=({end.x:0},{end.z:0}) target={tgt} goal={(lead.HasGoal ? $"{lead.Goal.x:0},{lead.Goal.z:0}" : "-")}");
            }
        }

        /// <summary>A starting spot: evenly along the swarmline (or in the circle), skipping slopes over 30 degrees.</summary>
        private static Vector3 StartSpot(int k, int packs)
        {
            Vector3 best = sourcePos;
            for (int tryN = 0; tryN < 8; tryN++)
            {
                Vector3 c;
                if (plan.HasLine)
                {
                    Vector2 a = plan.LineA, b = plan.LineB, d = b - a;
                    float t = Mathf.Clamp01((k + 0.5f + Random.Range(-0.4f, 0.4f)) / packs);
                    Vector2 n = d.sqrMagnitude > 1f ? new Vector2(-d.y, d.x).normalized : Vector2.right;
                    Vector2 q = a + d * t + n * Random.Range(-plan.Spread, plan.Spread);
                    c = new Vector3(q.x, sourcePos.y, q.y);
                }
                else
                {
                    Vector2 o = Random.insideUnitCircle * plan.Spread;
                    c = sourcePos + new Vector3(o.x, 0f, o.y);
                }
                Vector3 org = Datum.originPosition;
                if (Physics.Raycast(new Vector3(c.x + org.x, 4000f + org.y, c.z + org.z), Vector3.down, out RaycastHit h, 8000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore))
                {
                    c.y = h.point.y - org.y;
                    best = c;
                    if (h.normal.y >= 0.866f) return c; // 30 degrees or flatter
                }
                else best = c;
            }
            return best;
        }

        private static int AliveInWave()
        {
            // Packs merge into one another, so count every living creature: leftovers of earlier waves count too.
            return Swarm.AliveCount;
        }

        private static void StartWave(float now)
        {
            Wave++;
            int size = plan.Sizes[Wave - 1];
            toSpawn = size;
            nextRelease = now;
            waveStart = now;
            clearedAt = -1f;
            wavePacks.Clear();
            nextWaveAt = now + plan.Max;
            // Past the end of the list, later waves keep the last flock count (growing missions run on for many waves).
            int flocks = plan.Flocks.Length == 0 ? 0 : plan.Flocks[Mathf.Min(Wave - 1, plan.Flocks.Length - 1)];
            Vector3 c = sourcePos;
            int fsize = Mathf.Clamp(plan.FlockSize, 10, 400);
            // Each flock is one hidden aircraft the game simulates and shoots at; 64 of them sank the frame rate
            // (takeover1). Past MaxFlocks alive, the same Skates come in fewer, bigger flocks.
            int room = Mathf.Max(0, Settings.MaxFlocks.Value - Flocks.All.Count);
            if (flocks > room)
            {
                int total = flocks * fsize;
                flocks = room;
                if (flocks > 0) fsize = Mathf.Min(400, Mathf.CeilToInt(total / (float)flocks));
            }
            for (int k = 0; k < flocks; k++)
            {
                // Flocks rise from every hive in turn, not only the first, so the sky fills over the whole Bloom front.
                Vector3 fc = hives.Count > 0 && hives[k % hives.Count] != null ? G(hives[k % hives.Count]) : c;
                Flocks.Spawn(fc + new Vector3(Random.Range(-200f, 200f), 150f + 40f * (k / Mathf.Max(1, hives.Count)), Random.Range(-200f, 200f)), fsize);
            }
            string extra = flocks > 0 ? $" and {flocks * fsize} Skates" : "";
            int ripPacks = plan.Riptail != null ? (plan.Riptail.Length == 0 ? 0 : plan.Riptail[Mathf.Min(Wave - 1, plan.Riptail.Length - 1)]) : Riptail.PacksFor(Wave);
            if (ripPacks > 0)
            {
                int rti = Targets.Nearest(sourcePos, 1e7f, null);
                int rip = Hivemind.SeaRoute(out Vector3 rsrc, out Vector3 rhome)
                    ? Riptail.Send(rsrc, rhome, ripPacks)
                    : Riptail.Send(sourcePos, rti >= 0 ? Targets.Entries[rti].Pos : sourcePos, ripPacks);
                if (rip > 0) extra += $" and {rip} Riptails from the sea";
            }
            if (plan.Boss.TryGetValue(Wave, out string bossKey) && Bosses.Spawn(bossKey, sourcePos, plan.Source.NetworkHQ)) extra += " and a boss";
            int air = SpawnAir(plan.Air, Wave);
            if (air > 0) extra += $" and {air} flyers";
            Banner($"{WaveLabel()}: {size} Bloom{extra}", 8f);
            BloomLog.Add($"WAVE {Wave}: {size} creatures, {flocks} flocks");
            if (plan.Reinforce.TryGetValue(Wave, out string[] keys)) Reinforce(keys);
        }

        private static void Reinforce(string[] keys)
        {
            FactionHQ hq = defenders ?? Targets.TargetHQ;
            if (hq == null) return;
            Vector3 src = sourcePos;
            // The defended spot: the friendly unit nearest the hive's objective, i.e. the nearest target to the hive.
            int ti = Targets.Nearest(src, 1e7f, null);
            Vector3 home = ti >= 0 ? Targets.Entries[ti].Pos : src;
            Vector3 away = home - src; away.y = 0f;
            if (away.sqrMagnitude < 1f) away = Vector3.forward;
            away.Normalize();
            Vector3 at = plan.HasReinforceAt ? new Vector3(plan.ReinforceAt.x, home.y, plan.ReinforceAt.y) : home + away * 1500f;
            Quaternion face = Quaternion.LookRotation(-away, Vector3.up);
            Vector3 right = new Vector3(away.z, 0f, -away.x);
            int made = 0;
            Spawner sp = NetworkSceneSingleton<Spawner>.i;
            for (int k = 0; k < keys.Length; k++)
            {
                UnitDefinition def = Carriers.FindByKey(keys[k].Trim());
                if (def == null || def.unitPrefab == null) { BloomLog.Add("Reinforcement type not found: " + keys[k]); continue; }
                Vector3 p = at + right * ((k - (keys.Length - 1) * 0.5f) * 30f) - away * ((k % 2) * 25f);
                p.y = GroundY(p) + 1.5f;
                try
                {
                    if (sp.SpawnVehicle(def.unitPrefab, new GlobalPosition(p), face, Vector3.zero, hq, $"Reinforcement {Wave}-{k + 1}", 0.8f, false, null) != null) made++;
                }
                catch (System.Exception ex) { SwarmPlugin.Log.LogError("Reinforcement spawn failed: " + ex.Message); }
            }
            if (made > 0) Banner($"{WaveLabel()}: reinforcements have arrived ({made} vehicles)", 8f);
            BloomLog.Add($"WAVE {Wave}: {made} reinforcements at ({at.x:0},{at.z:0})");
        }

        private static float GroundY(Vector3 g)
        {
            Vector3 o = Datum.originPosition;
            if (Physics.Raycast(new Vector3(g.x + o.x, 4000f + o.y, g.z + o.z), Vector3.down, out RaycastHit h, 8000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore))
                return h.point.y - o.y;
            return g.y;
        }

        /// <summary>Full Bloom aircraft (Great Skates, Quillbacks) for a wave, flown by the game's own AI from above the hives.</summary>
        private static int SpawnAir(string spec, int wave)
        {
            if (string.IsNullOrEmpty(spec) || plan == null || plan.Source == null) return 0;
            FactionHQ hq = plan.Source.NetworkHQ;
            Spawner sp = NetworkSceneSingleton<Spawner>.i;
            if (hq == null || sp == null) return 0;
            int made = 0;
            Vector3 toward = defenders != null && Targets.Entries.Count > 0 ? Targets.Entries[0].Pos - sourcePos : Vector3.forward;
            toward.y = 0f;
            if (toward.sqrMagnitude < 1f) toward = Vector3.forward;
            toward.Normalize();
            foreach (string part in spec.Split('+'))
            {
                string[] kv = part.Split(':');
                if (kv.Length != 2 || !int.TryParse(kv[1], out int baseCount)) continue;
                string key = kv[0].StartsWith("Bloom_") ? kv[0] : "Bloom_" + kv[0];
                UnitDefinition def = Carriers.FindByKey(key);
                if (def == null || def.unitPrefab == null) { BloomLog.Add($"swarmair: no unit {key}"); continue; }
                int count = Mathf.Min(24, baseCount + baseCount * (wave - 1) / 3);
                for (int k = 0; k < count; k++)
                {
                    Unit h = hives.Count > 0 ? hives[(made + k) % hives.Count] : plan.Source;
                    Vector3 p = (h != null ? G(h) : sourcePos) + new Vector3(Random.Range(-300f, 300f), 500f + 40f * k, Random.Range(-300f, 300f));
                    try
                    {
                        Aircraft a = sp.SpawnAircraft(null, def.unitPrefab, new Loadout(), 1f, default(LiveryKey), new GlobalPosition(p),
                            Quaternion.LookRotation(toward), toward * 90f, null, hq, $"Bloom {def.unitName} W{wave}-{k + 1}", 0.6f, 0.6f);
                        if (a != null) made++;
                    }
                    catch (System.Exception ex) { SwarmPlugin.Log.LogWarning($"swarmair spawn {key} failed: {ex.Message}"); break; }
                }
            }
            if (made > 0) SwarmPlugin.Log.LogInfo($"WAVE {wave}: {made} Bloom aircraft from {spec}");
            return made;
        }

        /// <summary>Where the waves come from when no hive stands (the mission's first Bloom source, or where it stood).</summary>
        public static Vector3 SourcePos => sourcePos;

        /// <summary>The mission's hive settings hold hivemind=0.</summary>
        public static bool OptedOut => plan != null && plan.NoHivemind;
        /// <summary>Hard Mode style missions start part way up the wave list.</summary>
        public static bool IsHard => plan != null && plan.StartWave > 1;

        public static FactionHQ BloomHQ => plan != null && plan.Source != null ? plan.Source.NetworkHQ : null;
        public static void Banner(string text, float secs)
        {
            banner = text;
            bannerUntil = Time.time + secs;
            SwarmPlugin.Log.LogInfo("WAVES " + text);
        }

        private static GUIStyle style;

        public static void Draw()
        {
            if (banner == null || Time.time > bannerUntil) return;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(Screen.height / 44f), alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                style.normal.textColor = new Color(1f, 0.72f, 0.3f);
            }
            float a = Mathf.Clamp01(bannerUntil - Time.time);
            Color c = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f * a);
            Rect r = new Rect(0f, Screen.height * 0.70f, Screen.width, Screen.height / 18f); // lower third, clear of the HUD heading tape and gunsight
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), banner, style);
            GUI.color = new Color(1f, 1f, 1f, a);
            GUI.Label(r, banner, style);
            GUI.color = c;
        }

        /// <summary>Small corner counter: wave and Bloom alive.</summary>
        /// <summary>"Wave 4 of 5" when the list has an end; plain "Wave 15" when waves keep coming (Nick 12-28 20:47).</summary>
        private static string WaveLabel() => plan == null || plan.Grow > 0 ? $"Wave {Wave}" : $"Wave {Wave} of {plan.Sizes.Length}";

        private static GUIStyle counterStyle, counterKills;
        private static string counterText, killsText;
        private static float counterNext;
        private static int counterH;

        public static void DrawCounter()
        {
            if (plan == null || Wave == 0 || style == null) return;
            // Cockpit view only (Nick 12-28 18:58), and it can be switched off in the Bloom menu.
            if (Settings.ShowCounter != null && !Settings.ShowCounter.Value) return;
            if (CameraStateManager.cameraMode != CameraMode.cockpit) return;
            // Text and styles are rebuilt twice a second, not on every GUI event.
            if (counterStyle == null || Time.unscaledTime > counterNext || counterH != Screen.height)
            {
                counterNext = Time.unscaledTime + 0.5f;
                counterH = Screen.height;
                counterStyle = new GUIStyle(style) { fontSize = Mathf.RoundToInt(Screen.height / 60f), alignment = TextAnchor.UpperRight };
                counterKills = new GUIStyle(counterStyle);
                counterText = $"{WaveLabel()}   Bloom alive {Swarm.AliveCount + toSpawn}";
                killsText = $"Your kills {KillCredit.Player}";
            }
            var s = counterStyle;
            GUI.Label(new Rect(Screen.width - 420f, 12f, 400f, 40f), counterText, s);
            // The player's own kills (Nick 12-28 16:57). On a gain the number brightens a little and eases back, with a
            // small dim "+N" beside it (Nick 17:14: no swelling or cartoon flash).
            float since = Time.unscaledTime - KillCredit.LastGain;
            float lift = since < 0.8f ? 0.35f * (1f - since / 0.8f) : 0f;
            var k = counterKills;
            Color baseCol = s.normal.textColor;
            k.normal.textColor = Color.Lerp(baseCol, Color.white, lift);
            float y = 12f + Screen.height / 60f * 1.6f;
            if (since < 0.1f) killsText = $"Your kills {KillCredit.Player}";
            string line = killsText;
            GUI.Label(new Rect(Screen.width - 420f, y, 400f, 40f), line, k);
            if (since < 2f && KillCredit.LastAmount > 0)
            {
                var g = new GUIStyle(s) { alignment = TextAnchor.UpperRight };
                Color gc = baseCol; gc.a = 0.55f * (1f - since / 2f);
                g.normal.textColor = gc;
                float w = k.CalcSize(new GUIContent(line)).x;
                GUI.Label(new Rect(Screen.width - 420f - w - 10f, y, 400f, 40f), $"+{KillCredit.LastAmount}", g);
            }
        }
    }
}
