using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheBloom.Swarm
{
    /// <summary>One living bridge: a water gap between two banks that swarm creatures span with their bodies.</summary>
    internal sealed class BridgeSite
    {
        public int Id;
        public Vector3 A, B;          // global, the last land point on each bank
        public Vector3 Dir, Right;    // flat unit vectors, A to B and to its right
        public float Span, WaterY, DeckY, BodyY;
        public Vector3 BMin, BMax;    // bounds of the bodies, for hit tests
        public int Rows, Along, Total;
        public int[] RowStart;        // first slot of each step along the bridge; RowStart[Along] = Total
        public float HalfWidth;       // m from the centre line to the outermost body, plus half a row
        public Vector3[] SlotPos;
        public float[] SlotS, SlotYaw, SlotPitch, SlotRoll, Hp;
        public byte[] Slot;           // Empty, Frozen or Hole
        public bool[] Reserved;
        public int Filled, Holes, Crawling;
        public bool Complete, Removed;
        public Vector3[] DeckLine;
        public float RestUntil, LastUsed, Born;
        public bool FromRoadBridge;
        public int Collapses;
        /// <summary>Finished at least once since it was started or last collapsed: it is now a "building" and its bodies no longer count towards the cap.</summary>
        public bool Converted;
        public Unit StandIn;                 // hidden unit at the middle that players and AI lock onto
        public List<Rigidbody> StandInBodies;
        public float StandInRetry, StandInHide;
        public GameObject Deck;              // solid deck so single big Bloom units can drive over
        public Matrix4x4[] Pose;             // rotation and scale of each body, without its position

        public const byte Empty = 0, Frozen = 2, Hole = 4;

        public Vector3 End(int e) => e == 0 ? A : B;
        public int Missing => Total - Filled;
    }

    /// <summary>A creature that has left its pack and is crawling or swimming out to its place in a bridge.</summary>
    internal sealed class Crawler
    {
        public BridgeSite Site;
        public int Slot, End;
        public Vector3 Pos;
        public float U;          // distance out along the bridge from its end
        public bool OnLine;      // reached the end and is now going out along the bridge
        public float Hp, Phase, Yaw, Born;
    }

    /// <summary>
    /// Living bridges (Nick 12-29 19:23, like fire ants): when a pack's way to its goal crosses water that roads only
    /// get round with a long detour, the pack builds a bridge out of its own bodies between two banks. Creatures leave
    /// the pack one by one, swim out to their place and freeze. A frozen creature takes no actions and does not count
    /// towards the creature cap, but it can be shot. Once every place is filled the bridge is a deck the rest of the
    /// swarm walks over. Any body killed opens a hole: the deck is gone until a new creature fills it. When a quarter
    /// of the bridge has been killed (cfg Bridges/CollapseShare, Nick 19:25) the whole thing collapses, and every
    /// creature in it and on it sinks and dies.
    /// </summary>
    internal static class LivingBridges
    {
        public static readonly List<BridgeSite> Sites = new List<BridgeSite>();
        private static readonly List<Crawler> crawlers = new List<Crawler>();
        private static int nextId = 1;
        public static int KilledInBridges, CollapseKills, BridgesBuilt, BridgesCollapsed;

        private const float ProbeStep = 10f;
        private const float RowGap = 3.3f;   // m between body rows across the bridge
        private const float CrawlerTimeout = 150f;

        public static bool Any => Sites.Count > 0;

        /// <summary>
        /// Bodies of bridges still being built, and the creatures on their way out to them, count towards the cap (Nick 12-29
        /// 19:51): the player sees the swarm struggling to make the bridge. Once it is finished the room comes free and new
        /// waves fill it, while the horde waiting on the bank pours across.
        /// </summary>
        public static int HeldForCap
        {
            get
            {
                int n = 0;
                foreach (BridgeSite s in Sites) if (!s.Converted) n += s.Filled + s.Crawling;
                return n;
            }
        }
        /// <summary>Test runs: packs take a bridge site whenever it leads towards their goal, even if a road is as short.</summary>
        public static bool PreferBridges;

        /// <summary>Test runs: a site on the water gap along a to b (bridge decks are looked through), or null.</summary>
        public static BridgeSite TestSite(Vector3 a, Vector3 b)
        {
            Gap g = FindGap(a, b, Flat(b - a));
            if (!g.Found) { SwarmPlugin.Log.LogInfo($"BRIDGE test: no gap between ({a.x:0},{a.z:0}) and ({b.x:0},{b.z:0})"); return null; }
            return SiteNear(g.A, g.B, 150f) ?? MakeSite(g, Time.time, false);
        }

        /// <summary>Test runs: kills n bodies around the middle of the bridge (one burst), as a gun run would.</summary>
        public static int TestKill(BridgeSite s, int n)
        {
            int killed = 0;
            int mid = s.Along / 2;
            for (int off = 0; off < s.Along && killed < n; off++)
                for (int sgn = -1; sgn <= 1 && killed < n; sgn += 2)
                {
                    int a = mid + sgn * off;
                    if (a < 0 || a >= s.Along || (off == 0 && sgn > 0)) continue;
                    for (int k = s.RowStart[a]; k < s.RowStart[a + 1] && killed < n; k++)
                    {
                        if (s.Slot[k] != BridgeSite.Frozen) continue;
                        if (Damage(s, k, null, 1e6f)) killed++;
                        if (s.Filled == 0) return killed; // collapsed
                    }
                }
            return killed;
        }

        /// <summary>Where the building front is (global): the furthest frozen body from end A.</summary>
        public static Vector3 Front(BridgeSite s)
        {
            float best = 0f;
            for (int k = 0; k < s.Total; k++) if (s.Slot[k] == BridgeSite.Frozen && s.SlotS[k] > best) best = s.SlotS[k];
            return new Vector3(s.A.x, s.WaterY, s.A.z) + s.Dir * best;
        }
        public static int FrozenCount { get { int n = 0; foreach (BridgeSite s in Sites) n += s.Filled; return n; } }
        public static int CrawlerCount => crawlers.Count;
        public static int CompleteCount { get { int n = 0; foreach (BridgeSite s in Sites) if (s.Complete) n++; return n; } }

        private static bool On => Settings.BridgesEnabled != null && Settings.BridgesEnabled.Value;

        public static void Clear()
        {
            foreach (BridgeSite s in Sites) { RemoveDeck(s); RemoveSolidDeck(s); RemoveStandIn(s); }
            Sites.Clear();
            crawlers.Clear();
            sinkers.Clear();
            probeCache.Clear();
            pendingRoads.Clear();
            KilledInBridges = CollapseKills = BridgesBuilt = BridgesCollapsed = 0;
        }

        // ---------------------------------------------------------------- finding gaps

        private struct Gap
        {
            public bool Found;
            public Vector3 A, B;
            public float WaterY, Span;
        }

        private struct CacheEntry { public Gap Gap; public float Until; }
        private static readonly Dictionary<long, CacheEntry> probeCache = new Dictionary<long, CacheEntry>();
        private static float nextProbe;
        public static int ProbeCount;
        private static readonly RaycastHit[] hit1 = new RaycastHit[1];

        private static long CacheKey(Vector3 a, Vector3 b)
        {
            int ax = Mathf.FloorToInt(a.x / 400f), az = Mathf.FloorToInt(a.z / 400f);
            int bx = Mathf.FloorToInt(b.x / 400f), bz = Mathf.FloorToInt(b.z / 400f);
            unchecked { return ((long)(ax & 0xFFFF) << 48) | ((long)(az & 0xFFFF) << 32) | ((long)(bx & 0xFFFF) << 16) | (long)(bz & 0xFFFF); }
        }

        /// <summary>Main thread. Land (false) or water (true) straight down at g, and the surface height.</summary>
        private static bool Wet(Vector3 g, out float y)
        {
            Vector3 o = Datum.originPosition;
            int mask = (1 << PhysicsLayers.Statics) | (1 << Terrain.WaterLayer);
            float top = 5000f;
            // Objects (bridge decks and their wreckage, buildings, piers) are looked through: only the ground and the
            // water count, so a broken bridge's pieces do not split the water into small gaps.
            for (int tries = 0; tries < 4; tries++)
            {
                if (Physics.RaycastNonAlloc(new Vector3(g.x + o.x, top, g.z + o.z), Vector3.down, hit1, 10000f, mask, QueryTriggerInteraction.Ignore) == 0) break;
                y = hit1[0].point.y - o.y;
                Collider c = hit1[0].collider;
                if (c != null && c.gameObject.layer == Terrain.WaterLayer) return true;
                if (y < 0.4f) { y = 0f; return true; } // the sea floor under the open sea (the sea has no collider)
                if (Scatter.IsGround(c)) return false;
                top = hit1[0].point.y - 0.5f;
            }
            y = 0f;
            return true;
        }

        /// <summary>The first water gap along a to b that has land on both sides and fits the span limits.</summary>
        private static Gap FindGap(Vector3 a, Vector3 b, float maxLen)
        {
            var g = new Gap();
            Vector3 d = b - a; d.y = 0f;
            float len = Mathf.Min(d.magnitude, maxLen);
            if (len < 10f) return g;
            Vector3 dir = d.normalized;
            float minSpan = Settings.BridgeMinSpan.Value, maxSpan = Settings.BridgeMaxSpan.Value;
            bool haveLand = false, inWater = false;
            Vector3 lastLand = a;
            float lastLandY = 0f, waterY = float.MinValue;
            int steps = Mathf.CeilToInt(len / ProbeStep);
            for (int k = 0; k <= steps; k++)
            {
                Vector3 p = a + dir * Mathf.Min(len, k * ProbeStep);
                bool wet = Wet(p, out float y);
                if (!wet)
                {
                    if (inWater && haveLand)
                    {
                        float span = Flat(p - lastLand);
                        if (span > maxSpan) return g; // too wide to bridge: the swarm swims or takes the road
                        // Banks must not tower over the water (a cliff top is no place to start a bridge).
                        if (span >= minSpan && lastLandY - waterY < 25f && y - waterY < 25f)
                        {
                            g.Found = true;
                            g.A = new Vector3(lastLand.x, lastLandY, lastLand.z);
                            g.B = new Vector3(p.x, y, p.z);
                            g.WaterY = Mathf.Max(0f, waterY);
                            g.Span = span;
                            return g;
                        }
                    }
                    haveLand = true;
                    inWater = false;
                    lastLand = p;
                    lastLandY = y;
                    waterY = float.MinValue;
                }
                else
                {
                    inWater = true;
                    if (y > waterY) waterY = y;
                }
            }
            return g;
        }

        /// <summary>The gap on a to b, then the narrowest crossing of the same water within a few hundred metres to either side.</summary>
        private static Gap Probe(Vector3 a, Vector3 b)
        {
            // Only the first stretch: a gap further on is found when the pack gets nearer.
            Gap g = FindGap(a, b, Mathf.Clamp(Settings.BridgeMaxSpan.Value + 1000f, 2000f, 5000f));
            if (!g.Found) return g;
            Vector3 dir = g.B - g.A; dir.y = 0f; dir.Normalize();
            Vector3 right = new Vector3(dir.z, 0f, -dir.x);
            for (int o = -3; o <= 3; o++)
            {
                if (o == 0) continue;
                Vector3 off = right * (o * 80f);
                Gap t = FindGap(g.A - dir * 150f + off, g.B + dir * 150f + off, g.Span + 300f);
                if (t.Found && t.Span < g.Span * 0.92f) g = t;
            }
            return g;
        }

        /// <summary>Cached probe of the straight line start to goal. False when the probe budget for now is spent.</summary>
        private static bool TryGap(Vector3 start, Vector3 goal, float now, out Gap gap)
        {
            long key = CacheKey(start, goal);
            if (probeCache.TryGetValue(key, out CacheEntry e) && now < e.Until) { gap = e.Gap; return true; }
            gap = default;
            if (now < nextProbe) return false;
            nextProbe = now + 0.5f;
            gap = Probe(start, goal);
            ProbeCount++;
            if (probeCache.Count > 4000) probeCache.Clear();
            probeCache[key] = new CacheEntry { Gap = gap, Until = now + (gap.Found ? 240f : 120f) };
            return true;
        }

        // ---------------------------------------------------------------- sites

        private static BridgeSite SiteNear(Vector3 a, Vector3 b, float range)
        {
            foreach (BridgeSite s in Sites)
            {
                if (s.Removed) continue;
                bool same = Flat(s.A - a) < range && Flat(s.B - b) < range;
                bool swapped = Flat(s.A - b) < range && Flat(s.B - a) < range;
                if (same || swapped) return s;
            }
            return null;
        }

        private static BridgeSite MakeSite(Gap g, float now, bool fromRoad)
        {
            if (Sites.Count >= Settings.BridgeMaxSites.Value)
            {
                // Make room: drop an empty, unused site.
                BridgeSite old = null;
                foreach (BridgeSite s in Sites) if (s.Filled == 0 && s.Crawling == 0 && (old == null || s.LastUsed < old.LastUsed)) old = s;
                if (old == null) return null;
                RemoveSite(old);
            }
            var site = new BridgeSite { Id = nextId++, A = g.A, B = g.B, WaterY = g.WaterY, Born = now, LastUsed = now, FromRoadBridge = fromRoad };
            Vector3 d = g.B - g.A; d.y = 0f;
            site.Span = d.magnitude;
            site.Dir = d / Mathf.Max(0.01f, site.Span);
            site.Right = new Vector3(site.Dir.z, 0f, -site.Dir.x);
            // Bodies float mostly under the surface with their backs out; walkers go along their backs.
            site.BodyY = site.WaterY - Swarm.BodyHeight * 0.45f;
            site.DeckY = site.WaterY + Swarm.BodyHeight * 0.5f;
            site.Rows = Mathf.Clamp(Settings.BridgeRows.Value, 1, 6);
            float spacing = Mathf.Max(1.5f, Settings.BridgeSlotSpacing.Value);
            site.Along = Mathf.Max(2, Mathf.CeilToInt(site.Span / spacing));
            // The core is Rows wide all the way across (the deck walkers use). Extra bodies cling to its sides: the
            // bridge flares out where it meets each shore and its edges wander, a little differently on each side.
            var rnd = new System.Random(site.Id * 7919 + 17);
            float flareLen = Mathf.Clamp(site.Span * 0.2f, 15f, 70f);
            float ph0 = (float)rnd.NextDouble() * 100f, ph1 = (float)rnd.NextDouble() * 100f;
            var extraL = new int[site.Along];
            var extraR = new int[site.Along];
            site.RowStart = new int[site.Along + 1];
            int n = 0;
            for (int a = 0; a < site.Along; a++)
            {
                float s = (a + 0.5f) * site.Span / site.Along;
                float shore = Mathf.Clamp01(1f - Mathf.Min(s, site.Span - s) / flareLen);
                float flare = shore * shore * 4.5f;
                float wl = Mathf.PerlinNoise(s * 0.025f + ph0, 0.37f) * 0.7f + Mathf.PerlinNoise(s * 0.11f + ph0, 4.1f) * 0.3f;
                float wr = Mathf.PerlinNoise(s * 0.025f + ph1, 7.73f) * 0.7f + Mathf.PerlinNoise(s * 0.11f + ph1, 9.9f) * 0.3f;
                extraL[a] = Mathf.Clamp(Mathf.FloorToInt(flare + Mathf.Max(0f, wl - 0.38f) * 4f + (float)rnd.NextDouble() * 0.6f), 0, 6);
                extraR[a] = Mathf.Clamp(Mathf.FloorToInt(flare + Mathf.Max(0f, wr - 0.38f) * 4f + (float)rnd.NextDouble() * 0.6f), 0, 6);
                site.RowStart[a] = n;
                n += site.Rows + extraL[a] + extraR[a];
            }
            site.RowStart[site.Along] = n;
            site.Total = n;
            site.SlotPos = new Vector3[n]; site.SlotS = new float[n]; site.SlotYaw = new float[n]; site.SlotPitch = new float[n]; site.SlotRoll = new float[n];
            site.Hp = new float[n]; site.Slot = new byte[n]; site.Reserved = new bool[n]; site.Pose = new Matrix4x4[n];
            float dirYaw = Mathf.Atan2(site.Dir.x, site.Dir.z) * Mathf.Rad2Deg;
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
            float maxLat = 0f;
            for (int a = 0; a < site.Along; a++)
                for (int j = -extraL[a]; j < site.Rows + extraR[a]; j++)
                {
                    int k = site.RowStart[a] + j + extraL[a];
                    bool edge = j < 0 || j >= site.Rows;
                    float s = (a + 0.5f) * site.Span / site.Along + (edge ? ((float)rnd.NextDouble() - 0.5f) * 1.6f : 0f);
                    float lat = (j - (site.Rows - 1) * 0.5f) * RowGap + ((float)rnd.NextDouble() - 0.5f) * (edge ? 1.4f : 0.8f);
                    maxLat = Mathf.Max(maxLat, Mathf.Abs(lat));
                    Vector3 p = site.A + site.Dir * s + site.Right * lat;
                    // Bodies on the fringe sit a little lower, half awash.
                    p.y = site.BodyY - (edge ? 0.15f + (float)rnd.NextDouble() * 0.25f : 0f);
                    site.SlotPos[k] = p;
                    site.SlotS[k] = s;
                    // Heads and tails alternate so neighbours lock together; each body lies a little askew.
                    site.SlotYaw[k] = dirYaw + (((a + j) & 1) == 0 ? 0f : 180f) + ((float)rnd.NextDouble() - 0.5f) * (edge ? 90f : 50f);
                    site.SlotPitch[k] = ((float)rnd.NextDouble() - 0.5f) * 14f;
                    site.SlotRoll[k] = ((float)rnd.NextDouble() - 0.5f) * 24f;
                    float sc = SwarmRenderer.ModelScale * (0.92f + (float)rnd.NextDouble() * 0.16f);
                    site.Pose[k] = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(site.SlotPitch[k], site.SlotYaw[k], site.SlotRoll[k]), new Vector3(sc, sc, sc));
                    mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p);
                }
            site.HalfWidth = maxLat + RowGap * 0.5f;
            site.BMin = mn - new Vector3(6f, 3f, 6f);
            site.BMax = mx + new Vector3(6f, Swarm.BodyHeight + 4f, 6f);
            // Walkers ramp from the bank down onto the first bodies and back up onto the far bank.
            // The ramps run 12 m out, so vehicles can climb onto the solid deck.
            float s0 = Mathf.Min(Mathf.Max(site.SlotS[0], 12f), site.Span * 0.3f), s1 = site.Span - s0;
            site.DeckLine = new[]
            {
                site.A,
                new Vector3(site.A.x, site.DeckY, site.A.z) + site.Dir * s0,
                new Vector3(site.A.x, site.DeckY, site.A.z) + site.Dir * s1,
                site.B,
            };
            Sites.Add(site);
            SwarmPlugin.Log.LogInfo($"BRIDGE site {site.Id} at ({site.A.x:0},{site.A.z:0}) to ({site.B.x:0},{site.B.z:0}): span {site.Span:0} m, water {site.WaterY:0.0} m, {site.Total} creatures{(fromRoad ? ", replaces a destroyed road bridge" : "")}");
            BloomLog.Add($"Living bridge started: {site.Span:0} m, needs {site.Total} creatures");
            return site;
        }

        private static void RemoveSite(BridgeSite s)
        {
            RemoveDeck(s);
            RemoveSolidDeck(s);
            RemoveStandIn(s);
            s.Removed = true;
            for (int k = crawlers.Count - 1; k >= 0; k--) if (crawlers[k].Site == s) crawlers.RemoveAt(k);
            Sites.Remove(s);
        }

        private static bool deckOn(BridgeSite s) => s.DeckLine != null && Roads.ExtraDecks.Contains(s.DeckLine);

        private static void AddDeck(BridgeSite s)
        {
            if (deckOn(s)) return;
            Swarm.Join();
            Roads.AddDeck(s.DeckLine);
            GroundGrid.MarkStale();
        }

        private static void RemoveDeck(BridgeSite s)
        {
            if (!deckOn(s)) return;
            Swarm.Join();
            Roads.RemoveDeck(s.DeckLine);
            GroundGrid.MarkStale();
        }

        // ---------------------------------------------------------------- the "building": lock point and solid deck

        public static Vector3 Middle(BridgeSite s) => new Vector3(s.A.x, s.DeckY, s.A.z) + s.Dir * (s.Span * 0.5f);

        private static void SpawnStandIn(BridgeSite s)
        {
            s.StandInBodies = s.StandInBodies ?? new List<Rigidbody>();
            s.StandIn = Carriers.SpawnStandIn("Bloom Living Bridge " + s.Id, Middle(s) + Vector3.up * 0.5f, s.StandInBodies);
            s.StandInHide = Time.time + 1f;
            if (s.StandIn == null) s.StandInRetry = Time.time + 10f;
        }

        private static void RemoveStandIn(BridgeSite s)
        {
            if (s.StandIn != null) Carriers.Destroy(s.StandIn);
            s.StandIn = null;
        }

        /// <summary>Keeps the lock point hidden and on the middle of the deck; a lost one comes back after a few seconds.</summary>
        private static void KeepStandIn(BridgeSite s, float now)
        {
            if (!s.Converted) return;
            if (s.StandIn == null) { if (now >= s.StandInRetry) SpawnStandIn(s); return; }
            if (s.StandIn.disabled) { Carriers.Unregister(s.StandIn); s.StandIn = null; s.StandInRetry = now + 5f; return; }
            if (now >= s.StandInHide) { s.StandInHide = now + 2f; Carriers.Hide(s.StandIn, s.StandInBodies); }
            Carriers.Place(s.StandIn, s.StandInBodies, Middle(s) + Vector3.up * 0.5f + Datum.originPosition, Quaternion.LookRotation(s.Dir, Vector3.up));
        }

        /// <summary>Colliders of all solid decks, so the bullet hook can see past them to the bodies.</summary>
        private static readonly HashSet<int> deckColliders = new HashSet<int>();
        public static bool IsDeck(Collider c) => c != null && deckColliders.Contains(c.GetInstanceID());

        /// <summary>
        /// A solid deck along the bodies (one box per stretch of the deck line) on the ground layer, so the game's
        /// vehicles find ground under their wheels there and its water check lets them drive on. Single big Bloom units
        /// cross on it. It goes as soon as a body is killed.
        /// </summary>
        private static void MakeSolidDeck(BridgeSite s)
        {
            if (s.Deck != null || Datum.origin == null) return;
            var root = new GameObject("Bloom living bridge deck " + s.Id);
            root.transform.SetParent(Datum.origin, false);
            root.transform.localPosition = Vector3.zero;
            float width = s.Rows * RowGap + 1.5f;
            Vector3[] line = s.DeckLine;
            for (int k = 0; k + 1 < line.Length; k++)
            {
                Vector3 a = line[k], b = line[k + 1];
                Vector3 d = b - a;
                float len = d.magnitude;
                if (len < 0.5f) continue;
                var go = new GameObject("deck " + k);
                go.layer = PhysicsLayers.Statics;
                go.transform.SetParent(root.transform, false);
                Quaternion rot = Quaternion.LookRotation(d / len, Vector3.up);
                go.transform.localRotation = rot;
                // The top face lies on the deck line.
                go.transform.localPosition = (a + b) * 0.5f - rot * Vector3.up * 1f;
                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(width, 2f, len + 1f);
                deckColliders.Add(box.GetInstanceID());
            }
            s.Deck = root;
        }

        private static void RemoveSolidDeck(BridgeSite s)
        {
            if (s.Deck == null) return;
            foreach (BoxCollider b in s.Deck.GetComponentsInChildren<BoxCollider>(true)) deckColliders.Remove(b.GetInstanceID());
            Object.Destroy(s.Deck);
            s.Deck = null;
        }

        /// <summary>
        /// For single big Bloom units (called by name from the units plugin): when a finished bridge takes them across
        /// water on the way from 'at' to 'goal', where to drive onto it and off it. Also true while on the deck.
        /// </summary>
        public static bool WayAcross(Vector3 at, Vector3 goal, out Vector3 enter, out Vector3 exit)
        {
            enter = exit = Vector3.zero;
            if (!On) return false;
            BridgeSite best = null;
            float bestCost = float.MaxValue;
            foreach (BridgeSite s in Sites)
            {
                if (!s.Complete || s.Removed) continue;
                Vector3 r = at - s.A;
                float along = r.x * s.Dir.x + r.z * s.Dir.z, side = r.x * s.Right.x + r.z * s.Right.z;
                bool onDeck = along > -5f && along < s.Span + 5f && Mathf.Abs(side) < s.Rows * RowGap * 0.5f + 3f;
                int e = Flat(goal - s.A) > Flat(goal - s.B) ? 0 : 1; // enter at the end away from the goal
                if (onDeck && OnDeck(s, at))
                {
                    enter = at; exit = s.End(1 - e) + (e == 0 ? s.Dir : -s.Dir) * 15f;
                    return true;
                }
                if (!Crosses(s, at, goal)) continue;
                float cost = Flat(at - s.End(e)) + s.Span + Flat(s.End(1 - e) - goal);
                if (cost < bestCost) { bestCost = cost; best = s; enter = s.End(e) - (e == 0 ? s.Dir : -s.Dir) * 15f; exit = s.End(1 - e) + (e == 0 ? s.Dir : -s.Dir) * 15f; }
            }
            if (best != null && bestCost < Flat(goal - at) * 3f) return true;
            enter = exit = Vector3.zero;
            return false;
        }

        // ---------------------------------------------------------------- routing

        /// <summary>
        /// Called by every pack replan. Returns a route that uses a living bridge (complete: over it; still building:
        /// to its near end, where the pack gives creatures to it), or null to keep the ordinary route.
        /// </summary>
        public static Route Plan(Pack pack, Vector3 start, Vector3 goal, Route ordinary, float now)
        {
            pack.BridgeSite = null;
            pack.ViaSite = null;
            pack.ViaExitS = -1f;
            if (!On || pack.Garrison || ordinary == null) return null;
            // Already on a finished bridge: carry on to the end nearer the goal (a replan half way over used to turn
            // packs round towards the end they came from).
            foreach (BridgeSite s in Sites)
            {
                if (!s.Complete || s.Removed || !OnDeck(s, start)) continue;
                int e = Flat(goal - s.A) > Flat(goal - s.B) ? 0 : 1; // the end they came from
                Vector3 deckExit = s.End(1 - e), deckOut = e == 0 ? s.Dir : -s.Dir;
                var rd = new Route();
                rd.Add(start, true);
                rd.Add(deckExit, true);
                Route rest = Roads.Build(deckExit + deckOut * 10f, goal);
                for (int k = 0; k < rest.Points.Count; k++) rd.Add(rest.Points[k], rest.Bridge[k]);
                rd.Roads.AddRange(rest.Roads);
                pack.ViaSite = s;
                pack.ViaEnd = e;
                pack.ViaExitS = rd.Cum.Count > 1 ? rd.Cum[1] : 0f;
                pack.ViaHoldSince = -1f;
                s.LastUsed = now;
                return rd;
            }
            float direct = Flat(goal - start);
            if (direct < 300f) return null;

            // Only look for water when the ordinary way is a straight line (no road helps, so it may swim) or a road
            // detour much longer than the straight line. A road about as long as the straight line needs no bridge.
            bool straight = ordinary.Roads.Count == 0;
            bool suspicious = straight || ordinary.Length > direct * 1.3f;
            Gap gap = default;
            bool known = suspicious && TryGap(start, goal, now, out gap);
            float swimPenalty = 1f / Mathf.Max(0.1f, Settings.SwimSpeedFactor.Value) - 1f;
            float current = ordinary.Length;
            if (straight && known && gap.Found) current += gap.Span * swimPenalty;

            BridgeSite best = null;
            int bestEnd = 0;
            float bestCost = current * 0.9f;
            foreach (BridgeSite s in Sites)
            {
                if (s.Removed) continue;
                int e = Flat(start - s.A) <= Flat(start - s.B) ? 0 : 1;
                Vector3 near = s.End(e), far = s.End(1 - e);
                if (Flat(far - goal) >= Flat(near - goal)) continue; // crossing it leads away from the goal
                float cost = Flat(start - near) + s.Span + Flat(far - goal);
                if (!s.Complete) cost += s.Missing * 0.5f; // a little for the wait while it is finished
                // A straight way that runs across this bridge's water would swim it.
                float against = bestCost;
                if (straight && !(known && gap.Found) && Crosses(s, start, goal)) against = Mathf.Min(current, bestCost) + s.Span * swimPenalty * 0.9f;
                if (PreferBridges) against = Mathf.Max(against, current * 3f);
                if (cost < against) { bestCost = cost; best = s; bestEnd = e; }
            }
            if (best == null && known && gap.Found)
            {
                float via = Flat(start - gap.A) + gap.Span + Flat(gap.B - goal);
                if (via < current * 0.85f && pack.Members.Count >= 10)
                {
                    best = SiteNear(gap.A, gap.B, 300f) ?? MakeSite(gap, now, false);
                    if (best != null) bestEnd = Flat(start - best.A) <= Flat(start - best.B) ? 0 : 1;
                }
            }
            if (best == null) return null;
            best.LastUsed = now;

            Vector3 nearEnd = best.End(bestEnd), farEnd = best.End(1 - bestEnd);
            Vector3 dirOut = bestEnd == 0 ? best.Dir : -best.Dir;
            if (!best.Complete)
            {
                // Wait on the bank, a little back from the water, and feed the bridge.
                pack.BridgeSite = best;
                pack.BridgeEnd = bestEnd;
                return Roads.Build(start, nearEnd - dirOut * 20f);
            }
            pack.ViaSite = best;
            pack.ViaEnd = bestEnd;
            pack.ViaHoldSince = -1f;
            Route r1 = Roads.Build(start, nearEnd - dirOut * 10f);
            Route r2 = Roads.Build(farEnd + dirOut * 10f, goal);
            var r = new Route();
            for (int k = 0; k < r1.Points.Count; k++) r.Add(r1.Points[k], r1.Bridge[k]);
            Vector3[] line = best.DeckLine;
            if (bestEnd == 0) for (int k = 0; k < line.Length; k++) r.Add(line[k], true);
            else for (int k = line.Length - 1; k >= 0; k--) r.Add(line[k], true);
            pack.ViaExitS = r.Length;
            for (int k = 0; k < r2.Points.Count; k++) r.Add(r2.Points[k], r2.Bridge[k]);
            r.Roads.AddRange(r1.Roads);
            r.Roads.AddRange(r2.Roads);
            return r;
        }

        // ---------------------------------------------------------------- crossing a finished bridge

        /// <summary>How far past the far end a crossing pack's front waits for the rest to come over.</summary>
        public const float ReformAhead = 70f;

        /// <summary>Column width for packs on a living deck: the core rows, less a margin so the edges stay dry.</summary>
        public static float LaneWidth(BridgeSite s) => Mathf.Max(4f, s.Rows * RowGap - 4f);

        public static bool OnLivingDeck(BridgeSite s, Vector3 p)
        {
            Vector3 r = p - s.A;
            float along = r.x * s.Dir.x + r.z * s.Dir.z, side = r.x * s.Right.x + r.z * s.Right.z;
            return along > -1f && along < s.Span + 1f && Mathf.Abs(side) < s.Rows * RowGap * 0.5f + 1f;
        }

        /// <summary>
        /// Where a creature of a crossing pack should head for its place. Creatures still on the near side whose place
        /// is out on the bridge or past it go to the bridge's end first; creatures in the water beside the bridge climb
        /// onto the nearest part of the deck ahead of them. Everyone else heads straight for the place.
        /// </summary>
        public static Vector3 Funnel(BridgeSite s, int end, Vector3 pos, Vector3 slot)
        {
            Vector3 fwd = end == 0 ? s.Dir : -s.Dir;
            Vector3 near = s.End(end);
            Vector3 rp = pos - near, rs = slot - near;
            float ap = rp.x * fwd.x + rp.z * fwd.z;   // along the crossing, from the near end
            float asl = rs.x * fwd.x + rs.z * fwd.z;
            if (asl < 2f) return slot;                  // place still on the near bank
            float sp = rp.x * s.Right.x + rp.z * s.Right.z;
            float half = s.Rows * RowGap * 0.5f;
            float laneHalf = LaneWidth(s) * 0.5f;
            if (ap > s.Span + 4f) return slot;          // already over
            if (ap < 2f)
            {
                // On the near bank: walk to the mouth of the bridge, then along it.
                float off = Mathf.Abs(sp) > laneHalf ? Mathf.Sign(sp) * laneHalf : sp;
                Vector3 mouth = near + s.Right * off + fwd * 6f;
                mouth.y = slot.y;
                if (Mathf.Abs(sp) < half && ap > -25f) return slot; // lined up with it: straight on
                return mouth;
            }
            if (Mathf.Abs(sp) > half - 0.5f)
            {
                // Beside the deck in the water: climb onto it a few metres ahead.
                Vector3 onto = near + fwd * Mathf.Min(ap + 5f, s.Span - 2f) + s.Right * (Mathf.Sign(sp) * (laneHalf - 1f));
                onto.y = slot.y;
                return onto;
            }
            // On the deck: keep to the lane until past the far end.
            if (asl > s.Span)
            {
                Vector3 ahead = near + fwd * Mathf.Min(ap + 12f, s.Span + 6f) + s.Right * Mathf.Clamp(sp, -laneHalf, laneHalf);
                ahead.y = slot.y;
                return ahead;
            }
            return slot;
        }

        /// <summary>Share of the given creatures that are not yet past the far end of the bridge.</summary>
        public static float ShareNotOver(BridgeSite s, int end, List<int> members)
        {
            if (members.Count == 0) return 0f;
            Vector3 fwd = end == 0 ? s.Dir : -s.Dir;
            Vector3 far = s.End(1 - end);
            int behind = 0;
            for (int k = 0; k < members.Count; k++)
            {
                Vector3 r = Swarm.Pos[members[k]] - far;
                if (r.x * fwd.x + r.z * fwd.z < 2f) behind++;
            }
            return behind / (float)members.Count;
        }

        /// <summary>A big host about to go over a living bridge (or on it) breaks into packs that file over one after another.</summary>
        public static bool NearCrossing(Pack pack)
        {
            BridgeSite s = pack.ViaSite;
            if (s == null || !s.Complete || s.Removed) return false;
            Vector3 near = s.End(pack.ViaEnd);
            return Flat(pack.Centroid - near) < 350f || OnLivingDeck(s, pack.Centroid);
        }

        private static bool OnDeck(BridgeSite s, Vector3 g)
        {
            Vector3 r = g - s.A;
            float along = r.x * s.Dir.x + r.z * s.Dir.z, side = r.x * s.Right.x + r.z * s.Right.z;
            return along > 2f && along < s.Span - 2f && Mathf.Abs(side) < s.Rows * RowGap * 0.5f + 4f;
        }

        /// <summary>Living creatures standing on the bridge's deck (for the test log).</summary>
        public static int OnDeckCount(BridgeSite s)
        {
            int n = 0;
            for (int i = 0; i < Swarm.HighWater; i++)
                if (Swarm.IsAlive(i) && Swarm.Pos[i].y > s.WaterY + 0.3f && OnDeck(s, Swarm.Pos[i])) n++;
            return n;
        }

        /// <summary>True when the straight line a to b goes from one bank of the site's water to the other, near the site.</summary>
        private static bool Crosses(BridgeSite s, Vector3 a, Vector3 b)
        {
            Vector3 ra = a - s.A, rb = b - s.A;
            float ua = ra.x * s.Dir.x + ra.z * s.Dir.z, ub = rb.x * s.Dir.x + rb.z * s.Dir.z;
            if (!((ua < s.Span * 0.5f) ^ (ub < s.Span * 0.5f))) return false;
            float t = (s.Span * 0.5f - ua) / (ub - ua);
            Vector3 x = ra + (rb - ra) * t;
            float side = x.x * s.Right.x + x.z * s.Right.z;
            return Mathf.Abs(side) < s.Span * 0.5f + 300f;
        }

        /// <summary>
        /// Once a second for a pack feeding a bridge. Sends creatures out from the pack's end. Returns true when the pack
        /// should plan again (the bridge is finished or gone).
        /// </summary>
        public static bool PackThink(Pack pack, float now)
        {
            BridgeSite s = pack.BridgeSite;
            if (s == null || s.Removed || !On) return true;
            if (s.Complete) return true;
            s.LastUsed = now;
            if (now < s.RestUntil) return false;
            Vector3 end = s.End(pack.BridgeEnd);
            if (Flat(pack.Centroid - end) > 400f) return false;
            int free = 0;
            for (int k = 0; k < s.Total; k++) if (s.Slot[k] != BridgeSite.Frozen && !s.Reserved[k]) free++;
            int n = Mathf.Min(free, Mathf.Max(1, Mathf.RoundToInt(Settings.BridgeBuildersPerSecond.Value)));
            if (n <= 0) return false;
            // The creatures closest to the water go first.
            List<int> m = pack.Members;
            cands.Clear();
            for (int k = 0; k < m.Count; k++)
            {
                int i = m[k];
                if (Swarm.PackId[i] != pack.Id || Swarm.State[i] != CreatureState.Moving || Swarm.EmergeStart[i] >= 0f || Swarm.TunnelStart[i] >= 0f) continue;
                cands.Add(new KeyValuePair<float, int>(Flat(Swarm.Pos[i] - end), i));
            }
            cands.Sort((x, y) => x.Key.CompareTo(y.Key));
            Swarm.Join();
            for (int c = 0; c < cands.Count && n > 0; c++)
            {
                int i = cands[c].Value;
                int slot = Reserve(s, pack.BridgeEnd);
                if (slot < 0) break;
                var cr = new Crawler { Site = s, Slot = slot, End = pack.BridgeEnd, Pos = Swarm.Pos[i], Hp = Mathf.Max(1f, Swarm.Hp[i]), Phase = Swarm.Phase[i], Yaw = Swarm.Yaw[i], Born = now };
                Swarm.Retire(i); // leaves the swarm: no longer counted towards the cap
                if (Swarm.State[i] != CreatureState.Free) { s.Reserved[slot] = false; continue; }
                crawlers.Add(cr);
                s.Crawling++;
                n--;
            }
            return false;
        }

        private static readonly List<KeyValuePair<float, int>> cands = new List<KeyValuePair<float, int>>();

        /// <summary>The open place nearest the given end.</summary>
        private static int Reserve(BridgeSite s, int end)
        {
            int best = -1;
            float bs = float.MaxValue;
            for (int k = 0; k < s.Total; k++)
            {
                if (s.Slot[k] == BridgeSite.Frozen || s.Reserved[k]) continue;
                float d = end == 0 ? s.SlotS[k] : s.Span - s.SlotS[k];
                if (d < bs) { bs = d; best = k; }
            }
            if (best >= 0) s.Reserved[best] = true;
            return best;
        }

        // ---------------------------------------------------------------- per frame

        /// <summary>Director tick (server): crawlers move out and freeze, finished bridges become decks, old sites go.</summary>
        public static void Tick(float dt, float now)
        {
            if (pendingRoads.Count > 0) ProbeDestroyedRoads(now);
            if (Sites.Count == 0 && crawlers.Count == 0) return;
            float run = Settings.RunSpeed.Value;
            float crawl = Mathf.Max(run, Settings.BridgeCrawlSpeed.Value);
            float swim = crawl * 0.45f;
            for (int k = crawlers.Count - 1; k >= 0; k--)
            {
                Crawler c = crawlers[k];
                BridgeSite s = c.Site;
                if (s.Removed) { crawlers.RemoveAt(k); continue; }
                if (now - c.Born > CrawlerTimeout) { s.Reserved[c.Slot] = false; s.Crawling--; crawlers.RemoveAt(k); continue; } // lost on the way
                Vector3 end = s.End(c.End);
                Vector3 outDir = c.End == 0 ? s.Dir : -s.Dir;
                float targetU = c.End == 0 ? s.SlotS[c.Slot] : s.Span - s.SlotS[c.Slot];
                if (!c.OnLine)
                {
                    Vector3 to = end - c.Pos; to.y = 0f;
                    float d = to.magnitude;
                    float step = run * dt;
                    if (d <= step) { c.Pos = end; c.OnLine = true; c.U = 0f; }
                    else { c.Pos += to * (step / d); c.Pos.y = Mathf.Lerp(c.Pos.y, end.y, Mathf.Clamp01(dt * 2f)); }
                    if (d > 0.1f) c.Yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                    c.Phase += step * 1.9f / Swarm.SizeScale;
                    continue;
                }
                // Out along the bridge: over the backs of frozen creatures where there are some, swimming past them.
                bool overBodies = FrozenAt(s, c.End == 0 ? c.U : s.Span - c.U);
                float sp = overBodies ? crawl : swim;
                c.U = Mathf.Min(targetU, c.U + sp * dt);
                Vector3 slotP = s.SlotPos[c.Slot];
                Vector3 onLine = end + outDir * c.U;
                float lat01 = targetU > 1f ? Mathf.Clamp01(c.U / targetU) : 1f;
                Vector3 p = Vector3.Lerp(onLine, new Vector3(slotP.x, 0f, slotP.z) - outDir * (targetU - c.U), lat01 * lat01);
                float rampY = Mathf.Lerp(end.y, overBodies ? s.DeckY : s.WaterY - Swarm.WaterSink + Swarm.PaddleBob * Mathf.Sin(c.Phase * 0.5f), Mathf.Clamp01(c.U / 10f));
                p.y = rampY;
                c.Pos = p;
                c.Yaw = Mathf.Atan2(outDir.x, outDir.z) * Mathf.Rad2Deg;
                c.Phase += Mathf.Max(7f * dt, sp * dt * 1.9f / Swarm.SizeScale);
                if (c.U >= targetU - 0.05f)
                {
                    // In place: lock on and freeze.
                    int slot = c.Slot;
                    if (s.Slot[slot] == BridgeSite.Hole) s.Holes = Mathf.Max(0, s.Holes - 1);
                    s.Slot[slot] = BridgeSite.Frozen;
                    s.Reserved[slot] = false;
                    s.Hp[slot] = c.Hp;
                    s.Filled++;
                    s.Crawling--;
                    crawlers.RemoveAt(k);
                    if (s.Filled >= s.Total && !s.Complete) Finish(s);
                }
            }
            foreach (BridgeSite s in Sites) KeepStandIn(s, now);
            for (int k = Sites.Count - 1; k >= 0; k--)
            {
                BridgeSite s = Sites[k];
                // Unused, empty sites go after five minutes. Finished bridges stand until they are killed.
                if (!s.Complete && s.Filled == 0 && s.Crawling == 0 && now - s.LastUsed > 300f) RemoveSite(s);
            }
            for (int k = sinkers.Count - 1; k >= 0; k--) if (now - sinkers[k].T0 > SinkSeconds) sinkers.RemoveAt(k);
        }

        private static bool FrozenAt(BridgeSite s, float sFromA)
        {
            int a = Mathf.Clamp(Mathf.FloorToInt(sFromA / s.Span * s.Along), 0, s.Along - 1);
            for (int k = s.RowStart[a]; k < s.RowStart[a + 1]; k++) if (s.Slot[k] == BridgeSite.Frozen) return true;
            return false;
        }

        private static void Finish(BridgeSite s)
        {
            s.Complete = true;
            bool first = !s.Converted;
            s.Converted = true;
            BridgesBuilt++;
            AddDeck(s);
            MakeSolidDeck(s);
            if (s.StandIn == null) SpawnStandIn(s);
            if (first)
            {
                // The horde that piled up on the bank goes over in a rush.
                float now = Time.time;
                foreach (Pack p in Director.Packs)
                    if (p.BridgeSite == s) p.ScrambleUntil = now + Mathf.Max(8f, Settings.ScrambleSeconds.Value);
            }
            SwarmPlugin.Log.LogInfo($"BRIDGE {s.Id} complete: {s.Total} creatures over {s.Span:0} m");
            BloomLog.Add($"Living bridge complete: {s.Span:0} m, {s.Total} creatures", true);
        }

        /// <summary>Most open holes a finished bridge patches from its walkers before it counts as broken.</summary>
        private const int PatchMaxHoles = 24;
        public static int Patched;

        /// <summary>The nearest creature walking on the deck leaves its pack and runs along the deck to fill the hole.</summary>
        private static bool PatchFromDeck(BridgeSite s, int k)
        {
            Vector3 hole = s.SlotPos[k];
            int best = -1;
            float bd = float.MaxValue;
            Swarm.Join();
            for (int i = 0; i < Swarm.HighWater; i++)
            {
                if (!Swarm.IsAlive(i) || Swarm.State[i] != CreatureState.Moving || Swarm.EmergeStart[i] >= 0f || Swarm.TunnelStart[i] >= 0f) continue;
                Vector3 p = Swarm.Pos[i];
                if (p.y < s.WaterY + 0.3f) continue;
                float dx = p.x - hole.x, dz = p.z - hole.z, d = dx * dx + dz * dz;
                if (d >= bd || !OnLivingDeck(s, p)) continue;
                bd = d; best = i;
            }
            if (best < 0) { SwarmPlugin.Log.LogInfo($"BRIDGE {s.Id} hole not patched: no creature on the deck"); return false; }
            Vector3 r = Swarm.Pos[best] - s.A;
            float u = Mathf.Clamp(r.x * s.Dir.x + r.z * s.Dir.z, 0f, s.Span);
            int end = u <= s.SlotS[k] ? 0 : 1;
            var cr = new Crawler { Site = s, Slot = k, End = end, Pos = Swarm.Pos[best], Hp = Mathf.Max(1f, Swarm.Hp[best]), Phase = Swarm.Phase[best],
                Yaw = Swarm.Yaw[best], Born = Time.time, OnLine = true, U = end == 0 ? u : s.Span - u };
            Swarm.Retire(best);
            if (Swarm.State[best] != CreatureState.Free) { SwarmPlugin.Log.LogInfo($"BRIDGE {s.Id} hole not patched: creature {best} could not leave its pack"); return false; }
            Patched++;
            s.Reserved[k] = true;
            crawlers.Add(cr);
            s.Crawling++;
            return true;
        }

        /// <summary>A body was killed: the deck is gone until it is replaced; too many gone and it all collapses.</summary>
        private static void KillSlot(BridgeSite s, int k)
        {
            if (s.Slot[k] != BridgeSite.Frozen) return;
            Vector3 p = s.SlotPos[k];
            sinkers.Add(new Sinker { Pos = p, Yaw = s.SlotYaw[k], Roll = s.SlotRoll[k], T0 = Time.time });
            BloomFx.Blood(p + Datum.originPosition + Vector3.up * Swarm.BodyHeight * 0.5f, Vector3.up, Vector3.zero, Vector3.down * 50f, Swarm.SizeScale * 0.6f);
            s.Slot[k] = BridgeSite.Hole;
            s.Filled--;
            s.Holes++;
            Swarm.TotalKilled++;
            KilledInBridges++;
            // A creature crossing close by drops into the gap at once, so a few shot bodies do not stop the crossing
            // (bridge test 12-29: a 5-body hole put 150 walkers in the water and stopped every pack for 45 s).
            if (s.Complete && s.Holes <= PatchMaxHoles && PatchFromDeck(s, k)) return;
            if (s.Complete)
            {
                s.Complete = false;
                RemoveDeck(s);
                RemoveSolidDeck(s);
                BloomLog.Add($"Living bridge broken: {s.Holes} gone, refilling");
            }
            if (s.Holes >= Mathf.Max(1, Mathf.CeilToInt(s.Total * Mathf.Clamp01(Settings.BridgeCollapseShare.Value)))) Collapse(s);
        }

        /// <summary>The whole bridge goes down: every creature in it and walking on it sinks and dies.</summary>
        private static void Collapse(BridgeSite s)
        {
            Swarm.Join();
            float now = Time.time;
            int dead = 0;
            for (int k = 0; k < s.Total; k++)
            {
                if (s.Slot[k] == BridgeSite.Frozen)
                {
                    sinkers.Add(new Sinker { Pos = s.SlotPos[k], Yaw = s.SlotYaw[k], Roll = s.SlotRoll[k], T0 = now + Random.Range(0f, 1.2f) });
                    dead++;
                }
                s.Slot[k] = BridgeSite.Empty;
                s.Reserved[k] = false;
            }
            for (int k = crawlers.Count - 1; k >= 0; k--)
            {
                Crawler c = crawlers[k];
                if (c.Site != s) continue;
                sinkers.Add(new Sinker { Pos = c.Pos, Yaw = c.Yaw, Roll = 0f, T0 = now });
                crawlers.RemoveAt(k);
                dead++;
            }
            // Creatures walking on it go down with it (as on a destroyed road bridge).
            int walkers = 0;
            float half = s.Rows * RowGap * 0.5f + 4f;
            for (int i = 0; i < Swarm.HighWater; i++)
            {
                if (!Swarm.IsAlive(i)) continue;
                Vector3 p = Swarm.Pos[i];
                if (p.x < s.BMin.x - 4f || p.x > s.BMax.x + 4f || p.z < s.BMin.z - 4f || p.z > s.BMax.z + 4f) continue;
                if (p.y < s.WaterY + 0.3f) continue; // swimming beside it, not on it
                Vector3 rel = p - s.A;
                float along = rel.x * s.Dir.x + rel.z * s.Dir.z;
                float side = rel.x * s.Right.x + rel.z * s.Right.z;
                if (along < s.SlotS[0] - 2f || along > s.SlotS[s.Total - 1] + 2f || Mathf.Abs(side) > half) continue;
                BloomFx.GroundGoo(p + Datum.originPosition, Vector3.down * 4f, Swarm.SizeScale * 0.5f);
                Swarm.KilledByFall++;
                Swarm.Kill(i, false);
                walkers++;
            }
            Swarm.TotalKilled += dead;
            KilledInBridges += dead;
            CollapseKills += dead + walkers;
            BridgesCollapsed++;
            s.Collapses++;
            s.Filled = 0; s.Holes = 0; s.Crawling = 0; s.Complete = false; s.Converted = false;
            RemoveDeck(s);
            RemoveSolidDeck(s);
            RemoveStandIn(s);
            s.RestUntil = now + Mathf.Max(0f, Settings.BridgeRebuildDelay.Value);
            SwarmPlugin.Log.LogInfo($"BRIDGE {s.Id} collapsed: {dead} in the bridge and {walkers} on it died");
            BloomLog.Add($"Living bridge collapsed: {dead + walkers} creatures drowned", true);
        }

        // ---------------------------------------------------------------- damage

        /// <summary>Nearest bridge body or crawler hit by the segment (global), or false.</summary>
        public static bool RaycastSegment(Vector3 start, Vector3 delta, out float hitT, out BridgeSite site, out int slot, out Crawler crawler)
        {
            hitT = 1f; site = null; slot = -1; crawler = null;
            if (Sites.Count == 0) return false;
            Vector3 end = start + delta;
            Vector3 smin = Vector3.Min(start, end), smax = Vector3.Max(start, end);
            float r = Swarm.HitRadius * 0.85f, r2 = r * r;
            float dd = Vector3.Dot(delta, delta);
            if (dd < 1e-6f) return false;
            foreach (BridgeSite s in Sites)
            {
                if (smax.x < s.BMin.x || smin.x > s.BMax.x || smax.y < s.BMin.y || smin.y > s.BMax.y || smax.z < s.BMin.z || smin.z > s.BMax.z) continue;
                // A long bridge's box is large: test the round against the bridge's centre line first, then only the
                // bodies along the stretch it passes (a fight next to a bridge fires thousands of rounds a frame).
                Vector3 la = new Vector3(s.A.x, s.BodyY + Swarm.BodyHeight * 0.6f, s.A.z), lb = la + s.Dir * s.Span;
                float half = s.HalfWidth + r + 1f;
                if (SegSegDistSq(start, end, la, lb) > half * half) continue;
                Vector3 r0 = start - s.A, r1 = end - s.A;
                float u0 = r0.x * s.Dir.x + r0.z * s.Dir.z, u1 = r1.x * s.Dir.x + r1.z * s.Dir.z;
                float lo = Mathf.Max(0f, Mathf.Min(u0, u1) - r - 3f), hi = Mathf.Min(s.Span, Mathf.Max(u0, u1) + r + 3f);
                if (lo > hi) continue;
                int a0 = Mathf.Clamp(Mathf.FloorToInt(lo / s.Span * s.Along), 0, s.Along - 1);
                int a1 = Mathf.Clamp(Mathf.CeilToInt(hi / s.Span * s.Along), 0, s.Along - 1);
                for (int k = s.RowStart[a0]; k < s.RowStart[a1 + 1]; k++)
                {
                    if (s.Slot[k] != BridgeSite.Frozen) continue;
                    Vector3 c = s.SlotPos[k]; c.y += Swarm.BodyHeight * 0.6f;
                    if (SegSphere(start, delta, dd, c, r2, out float t) && t < hitT) { hitT = t; site = s; slot = k; crawler = null; }
                }
            }
            foreach (Crawler cr in crawlers)
            {
                Vector3 c = cr.Pos; c.y += Swarm.BodyHeight * 0.4f;
                if (c.x < smin.x - r || c.x > smax.x + r || c.z < smin.z - r || c.z > smax.z + r || c.y < smin.y - r - 2f || c.y > smax.y + r + 2f) continue;
                if (SegSphere(start, delta, dd, c, r2, out float t) && t < hitT) { hitT = t; site = null; slot = -1; crawler = cr; }
            }
            return site != null || crawler != null;
        }

        /// <summary>Squared closest distance between segments p1-q1 and p2-q2.</summary>
        private static float SegSegDistSq(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            Vector3 d1 = q1 - p1, d2 = q2 - p2, rr = p1 - p2;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, rr);
            float s, t;
            if (a <= 1e-6f && e <= 1e-6f) return rr.sqrMagnitude;
            if (a <= 1e-6f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, rr);
                if (e <= 1e-6f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2), den = a * e - b * b;
                    s = den > 1e-6f ? Mathf.Clamp01((b * f - c * e) / den) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            return (p1 + d1 * s - (p2 + d2 * t)).sqrMagnitude;
        }

        private static bool SegSphere(Vector3 s, Vector3 d, float dd, Vector3 c, float r2, out float t)
        {
            Vector3 m = s - c;
            float b = Vector3.Dot(m, d), cc = Vector3.Dot(m, m) - r2;
            t = 1f;
            if (cc > 0f && b > 0f) return false;
            float disc = b * b - dd * cc;
            if (disc < 0f) return false;
            t = Mathf.Max(0f, (-b - Mathf.Sqrt(disc)) / dd);
            return t <= 1f;
        }

        /// <summary>Damage to what RaycastSegment found. True if it died.</summary>
        public static bool Damage(BridgeSite site, int slot, Crawler crawler, float dmg)
        {
            if (dmg <= 0f) return false;
            if (crawler != null)
            {
                crawler.Hp -= dmg;
                if (crawler.Hp > 0f) return false;
                KillCrawler(crawler);
                return true;
            }
            if (site == null || slot < 0 || site.Slot[slot] != BridgeSite.Frozen) return false;
            site.Hp[slot] -= dmg;
            if (site.Hp[slot] > 0f) return false;
            KillSlot(site, slot);
            return true;
        }

        private static void KillCrawler(Crawler c)
        {
            int k = crawlers.IndexOf(c);
            if (k < 0) return;
            crawlers.RemoveAt(k);
            c.Site.Reserved[c.Slot] = false;
            c.Site.Crawling--;
            sinkers.Add(new Sinker { Pos = c.Pos, Yaw = c.Yaw, Roll = 0f, T0 = Time.time });
            BloomFx.Blood(c.Pos + Datum.originPosition + Vector3.up * Swarm.BodyHeight * 0.5f, Vector3.up, Vector3.zero, Vector3.down * 50f, Swarm.SizeScale * 0.6f);
            Swarm.TotalKilled++;
            KilledInBridges++;
        }

        /// <summary>Blast by distance with the game's falloff (same as the crowd). Returns kills.</summary>
        public static int ApplyBlast(float yield, Vector3 center)
        {
            if (Sites.Count == 0 && crawlers.Count == 0) return 0;
            float p = Mathf.Pow(yield, 0.3333f);
            float range = 20f * p;
            float tol = Mathf.Max(0.01f, Settings.BlastTolerance.Value);
            return AreaDamage(center, range, (d) =>
            {
                float scaled = Mathf.Max(d / p, 1f);
                return 25000f / (scaled * scaled * scaled) / tol;
            });
        }

        /// <summary>Gas cloud damage within the radius. Returns kills.</summary>
        public static int ApplyGas(Vector3 center, float radius, float damage)
        {
            if (Sites.Count == 0 && crawlers.Count == 0) return 0;
            return AreaDamage(center, radius, (d) => damage * Random.Range(0.6f, 1.4f));
        }

        private static int AreaDamage(Vector3 center, float range, System.Func<float, float> dmgAt)
        {
            int kills = 0;
            float r2 = range * range;
            for (int si = Sites.Count - 1; si >= 0; si--)
            {
                if (si >= Sites.Count) continue;
                BridgeSite s = Sites[si];
                if (center.x < s.BMin.x - range || center.x > s.BMax.x + range || center.z < s.BMin.z - range || center.z > s.BMax.z + range
                    || center.y < s.BMin.y - range || center.y > s.BMax.y + range) continue;
                for (int k = 0; k < s.Total; k++)
                {
                    if (s.Slot[k] != BridgeSite.Frozen) continue;
                    Vector3 c = s.SlotPos[k]; c.y += Swarm.BodyHeight * 0.5f;
                    float d2 = (c - center).sqrMagnitude;
                    if (d2 > r2) continue;
                    float dmg = dmgAt(Mathf.Sqrt(d2));
                    if (dmg < 1f) continue;
                    bool wasHere = !s.Removed && s.Slot[k] == BridgeSite.Frozen;
                    if (wasHere && Damage(s, k, null, dmg)) kills++;
                    if (s.Filled == 0 && s.Holes == 0) break; // collapsed
                }
            }
            for (int k = crawlers.Count - 1; k >= 0; k--)
            {
                if (k >= crawlers.Count) continue;
                Crawler c = crawlers[k];
                float d2 = (c.Pos - center).sqrMagnitude;
                if (d2 > r2) continue;
                if (Damage(null, -1, c, dmgAt(Mathf.Sqrt(d2)))) kills++;
            }
            return kills;
        }

        // ---------------------------------------------------------------- destroyed road bridges

        private struct PendingRoad { public Vector3 A, B; public float At; }
        private static readonly List<PendingRoad> pendingRoads = new List<PendingRoad>();

        /// <summary>A road bridge fell: a few seconds later (once its pieces are gone) its water gap becomes a bridge site.</summary>
        public static void OnRoadBridgeDestroyed(Vector3 a, Vector3 b)
        {
            if (!On) return;
            probeCache.Clear();
            pendingRoads.Add(new PendingRoad { A = a, B = b, At = Time.time + 4f });
        }

        private static void ProbeDestroyedRoads(float now)
        {
            for (int k = pendingRoads.Count - 1; k >= 0; k--)
            {
                PendingRoad pr = pendingRoads[k];
                if (now < pr.At) continue;
                pendingRoads.RemoveAt(k);
                Vector3 d = pr.B - pr.A; d.y = 0f;
                if (d.sqrMagnitude < 1f) continue;
                d.Normalize();
                // A long bridge is several roads: look well past both ends of this one for the banks.
                Gap g = FindGap(pr.A - d * 1200f, pr.B + d * 1200f, Flat(pr.B - pr.A) + 2400f);
                if (!g.Found || SiteNear(g.A, g.B, 150f) != null) continue;
                MakeSite(g, now, true);
            }
        }

        // ---------------------------------------------------------------- drawing

        private struct Sinker { public Vector3 Pos; public float Yaw, Roll, T0; }
        private static readonly List<Sinker> sinkers = new List<Sinker>();
        private const float SinkSeconds = 5f;
        private static readonly Dictionary<Mesh, List<Matrix4x4>> drawLists = new Dictionary<Mesh, List<Matrix4x4>>();
        private static readonly List<Mesh> usedMeshes = new List<Mesh>();
        private static readonly Matrix4x4[] batch = new Matrix4x4[1023];

        /// <summary>LateUpdate: bodies in the bridges, crawlers going out and the dead sinking.</summary>
        public static void Draw()
        {
            if (Sites.Count == 0 && crawlers.Count == 0 && sinkers.Count == 0) return;
            if (!SwarmRenderer.BridgeKit(out Material mat, out Mesh[] meshes, out int nb, out int nRun, out int idleStart, out int nIdle)) return;
            Camera cam = FilmCam.Focus();
            if (cam == null) return;
            Vector3 origin = Datum.originPosition;
            Vector3 camG = cam.transform.position - origin;
            float fullSq = Settings.FullDetailDistance.Value * Settings.FullDetailDistance.Value;
            float maxSq = Settings.CrowdDrawDistance.Value * Settings.CrowdDrawDistance.Value;
            float now = Time.time;
            float scale = SwarmRenderer.ModelScale;
            foreach (Mesh m in usedMeshes) drawLists[m].Clear();
            usedMeshes.Clear();
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;

            foreach (BridgeSite s in Sites)
            {
                Vector3 mid = (s.BMin + s.BMax) * 0.5f;
                float reach = (s.BMax - s.BMin).magnitude * 0.5f;
                float dc = Mathf.Max(0f, (mid - camG).magnitude - reach);
                if (dc * dc > maxSq) continue;
                for (int k = 0; k < s.Total; k++)
                {
                    if (s.Slot[k] != BridgeSite.Frozen) continue;
                    Vector3 p = s.SlotPos[k];
                    float d2 = (p - camG).sqrMagnitude;
                    int lod = d2 < fullSq ? 0 : 1;
                    // Holding on: the idle clip, very slow, each body at its own point in it.
                    uint h = (uint)(k + s.Id * 131) * 2654435761u;
                    int f = nIdle > 0 ? idleStart + (int)((now * 4f + (h >> 7) % 997) % nIdle) : 0;
                    float bob = Mathf.Sin(now * 0.8f + (h >> 12) % 100) * 0.12f;
                    Matrix4x4 m = s.Pose[k];
                    Vector3 lp = p + origin; lp.y += bob;
                    m.m03 = lp.x; m.m13 = lp.y; m.m23 = lp.z;
                    AddMatrix(meshes[lod * nb + f], m, lp, ref mn, ref mx);
                }
            }
            foreach (Crawler c in crawlers)
            {
                float d2 = (c.Pos - camG).sqrMagnitude;
                if (d2 > maxSq) continue;
                int lod = d2 < fullSq ? 0 : 1;
                int f = Mathf.FloorToInt(c.Phase * 3.5f) % nRun; if (f < 0) f += nRun;
                Add(meshes[lod * nb + f], c.Pos + origin, c.Yaw, 0f, 0f, scale, ref mn, ref mx);
            }
            foreach (Sinker sk in sinkers)
            {
                float t = (now - sk.T0) / SinkSeconds;
                if (t < 0f) t = 0f;
                Vector3 p = sk.Pos + Vector3.down * (t * t * Swarm.BodyHeight * 2.2f);
                int f = nIdle > 0 ? idleStart + nIdle / 2 : 0;
                Add(meshes[nb + f], p + origin, sk.Yaw, -25f * t, sk.Roll + 70f * t, scale, ref mn, ref mx);
            }
            if (usedMeshes.Count == 0) return;
            var bounds = new Bounds((mn + mx) * 0.5f, (mx - mn) + new Vector3(30f, 30f, 30f));
            var rp = new RenderParams(mat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
            foreach (Mesh m in usedMeshes)
            {
                List<Matrix4x4> l = drawLists[m];
                for (int st = 0; st < l.Count; st += batch.Length)
                {
                    int n = Mathf.Min(batch.Length, l.Count - st);
                    l.CopyTo(st, batch, 0, n);
                    Graphics.RenderMeshInstanced(rp, m, 0, batch, n, 0);
                }
            }
        }

        private static void AddMatrix(Mesh m, Matrix4x4 mat, Vector3 local, ref Vector3 mn, ref Vector3 mx)
        {
            if (m == null) return;
            if (!drawLists.TryGetValue(m, out List<Matrix4x4> l)) drawLists[m] = l = new List<Matrix4x4>(64);
            if (l.Count == 0) usedMeshes.Add(m);
            l.Add(mat);
            mn = Vector3.Min(mn, local); mx = Vector3.Max(mx, local);
        }

        private static void Add(Mesh m, Vector3 local, float yaw, float pitch, float roll, float scale, ref Vector3 mn, ref Vector3 mx)
        {
            if (m == null) return;
            if (!drawLists.TryGetValue(m, out List<Matrix4x4> l)) drawLists[m] = l = new List<Matrix4x4>(64);
            if (l.Count == 0) usedMeshes.Add(m);
            l.Add(Matrix4x4.TRS(local, Quaternion.Euler(pitch, yaw, roll), new Vector3(scale, scale, scale)));
            mn = Vector3.Min(mn, local); mx = Vector3.Max(mx, local);
        }

        private static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);
    }
}
