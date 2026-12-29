using System.Collections.Generic;
using System.Diagnostics;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    internal sealed class Pack
    {
        public int Id;
        public readonly List<int> Members = new List<int>();
        public Route Route;
        public float S;
        public float NextSort;
        public float AnchorSpeed;
        public float Cohesion = 1f;
        public int Target = -1;
        public float TargetSince;
        public float OnTargetSince;
        public Vector3 ProgressPos; public float ProgressAt, DetourUntil; public int Detours; public float DetoursSince; // stall watch: where the pack last made headway  // when the pack took this target; a fight this long means the claws do nothing to it
        public bool Engaged;
        public Vector3 Centroid;
        public Vector3 AimPoint;    // global: middle of the densest knot of creatures, where the carrier (and lock) sits
        public float NextAim;
        public Vector3 CarrierVel;  // eased walking velocity given to the stand-in's body (AI lead)
        public Vector3 AimOffset, AimOffsetGoal; // knot position relative to the centroid, eased so locks don't jump
        public Vector3 RouteGoal;
        public float LastRouteTime;
        public float NextThink;
        public float IdleSince;
        public readonly Dictionary<int, float> SkipUntil = new Dictionary<int, float>();
        public readonly HashSet<int> Skip = new HashSet<int>();
        public bool Dead;
        public bool Far;
        public bool StepThisFrame, Marching;
        public float FoeDist = 1e9f; // to the nearest defender, refreshed by Think            // far from every camera and not fighting: moved every few frames
        // Hidden stand-in vehicle the game targets.
        public Unit Carrier;
        public List<UnityEngine.Rigidbody> Bodies;
        public float NextHide, CarrierBorn;
        public Vector3 Heading;
        // Set by the assault demo: where the pack goes when nothing is in reach.
        public bool HasGoal;
        public List<Vector3> Waypoints;
        public float SpeedScale = 1f;
        public float NextRegroup;
        public Vector3 Goal;
        // Garrison: stays on ground the swarm has taken, roams slowly around Home, fights what comes close.
        public bool Garrison;
        public Vector3 Home;
        public float NextWander, LastFight = -1e9f;
        // A member died to fire: the pack scrambles faster until then (Nick 12-28 20:17).
        public float ScrambleUntil;
        // Living bridges: the bridge this pack is building and waiting at, and the one its route goes over.
        public BridgeSite BridgeSite, ViaSite;
        public int BridgeEnd;
        public int ViaEnd;                 // the end of ViaSite the pack goes onto it at
        public float ViaExitS = -1f;       // route distance where the pack's route leaves ViaSite
        public float ViaHoldSince = -1f;   // when the front started waiting past the far end for the rest to come over
        public float ViaBehind;            // share of the pack not yet over ViaSite (refreshed twice a second)
    }

    /// <summary>
    /// Runs the swarm each frame: pack decisions, route following, surround slots,
    /// crowd step, terrain sampling and waves.
    /// </summary>
    internal static class Director
    {
        public const float RowSpacing = 2.3f * Swarm.SizeScale;
        public const float ColSpacing = 2.0f * Swarm.SizeScale;
        public const float EngageExtra = 120f;
        public const float DirectRange = 250f;

        public static readonly List<Pack> Packs = new List<Pack>();
        public static float SimMs;
        public static float SimMsPeak;
        public static int WaveIndex;
        public static bool AutoWaves;
        public static Vector3 LastSpawnPoint;
        public static bool HasSpawnPoint;

        private static int nextPackId = 1;
        private static float nextAutoWave;
        private static bool wasInGame;
        private static readonly Stopwatch watch = new Stopwatch();
        /// <summary>Smoothed plugin draw time and whole frame time, in ms.</summary>
        public static float DrawMs, FrameMs;

        private static bool InGame()
        {
            GameState gs = GameManager.gameState;
            if (gs != GameState.SinglePlayer && gs != GameState.Multiplayer) return false;
            return LevelInfo.i != null && Datum.origin != null;
        }

        private static bool IsServer() =>
            NetworkManagerNuclearOption.i != null && NetworkManagerNuclearOption.i.Server.Active;

        private static int[] packIdx = new int[Swarm.Capacity];

        /// <summary>Packs that lost a creature to fire since last frame start scrambling.</summary>
        private static void MarkScrambles(float now)
        {
            if (Swarm.RecentDeaths.Count == 0) return;
            float secs = Settings.ScrambleSeconds.Value;
            if (secs > 0f && Settings.ScrambleBoost.Value > 1f)
            {
                for (int k = 0; k < Swarm.RecentDeaths.Count; k++) packIdx[Swarm.RecentDeaths[k]] = -1;
                for (int p = 0; p < Packs.Count; p++)
                {
                    List<int> m = Packs[p].Members;
                    for (int k = 0; k < m.Count; k++) if (packIdx[m[k]] == -1) packIdx[m[k]] = p + 1;
                }
                for (int k = 0; k < Swarm.RecentDeaths.Count; k++)
                {
                    int p = packIdx[Swarm.RecentDeaths[k]];
                    if (p > 0) Packs[p - 1].ScrambleUntil = now + secs;
                    packIdx[Swarm.RecentDeaths[k]] = 0;
                }
            }
            Swarm.RecentDeaths.Clear();
        }

        public static void Tick(float dt)
        {
            MarkScrambles(Time.time);
            bool inGame = InGame();
            if (!inGame)
            {
                if (wasInGame) ResetAll();
                wasInGame = false;
                return;
            }
            if (!wasInGame) FrameGuard.Reset();
            wasInGame = true;
            // Version 0.1 simulates on the host only. Clients get creature sync in a later build.
            if (!IsServer()) return;

            watch.Reset();
            watch.Start();
            dt = Mathf.Min(dt, 0.1f);

            long tq = Prof.Now;
            bool bg = Settings.AsyncCrowdStep.Value; // ground rays then go with the background step
            if (!bg) Terrain.Complete();
            Parts[0] += Prof.Now - tq; tq = Prof.Now;
            Targets.Tick(dt);
            Parts[1] += Prof.Now - tq; tq = Prof.Now;

            float now = Time.time;
            for (int p = Packs.Count - 1; p >= 0; p--)
            {
                Pack pack = Packs[p];
                Prune(pack);
                if (pack.Members.Count == 0) { RemovePack(p); continue; }
                if (now >= pack.NextThink)
                {
                    pack.NextThink = now + 1f + Random.Range(0f, 0.2f);
                    Think(pack, now);
                    if (pack.Dead) { RemovePack(p); continue; }
                }
            }
            if (Split.Count > 0) { Packs.AddRange(Split); Split.Clear(); }
            LivingBridges.Tick(dt, now);
            int gc = 0, gn = 0;
            foreach (Pack gp in Packs) if (gp.Garrison) { gc++; gn += gp.Members.Count; }
            GarrisonCount = gc; GarrisonCreatures = gn;

            Parts[2] += Prof.Now - tq; tq = Prof.Now;
            double tPacks = watch.Elapsed.TotalMilliseconds;
            int ncam = CameraPoints(camPts);
            float farSq = Settings.FarSimDistance.Value * Settings.FarSimDistance.Value;
            int frame = Par.Frame;
            // Performance/AsyncPackMoves: where every creature wants to go is worked out by the background step,
            // right before it moves them, instead of here.
            packsQueued = false;
            if (bg && dt > 0f && Settings.AsyncPackMoves != null && Settings.AsyncPackMoves.Value)
            {
                qDt = dt; qNow = now; qFarSq = farSq; qFrame = frame; qCams = ncam;
                packsQueued = true;
            }
            else PackMoves(dt, now, farSq, frame, ncam, true);
            long tpp = Prof.Now;
            int maxCarriers = Settings.MaxCarriers.Value;
            // At the cap, a stand-in moves from the pack furthest from the defenders to a closer pack that has none
            // (playtest 12-28: 20-50 packs near the front could not be seen or locked at the cap of 90).
            if (Carriers.Count >= maxCarriers && now >= nextCarrierSwap)
            {
                nextCarrierSwap = now + 0.5f;
                Pack needy = null, holder = null;
                foreach (Pack pack in Packs)
                {
                    if (pack.Dead || pack.Members.Count == 0) continue;
                    if (pack.Carrier == null)
                    {
                        if ((pack.Engaged || pack.Target >= 0 || pack.FoeDist < Settings.CarrierRange.Value) && now - pack.CarrierBorn > 3f && (needy == null || pack.FoeDist < needy.FoeDist)) needy = pack;
                    }
                    else if (!pack.Engaged && now - pack.CarrierBorn > 30f && (holder == null || pack.FoeDist > holder.FoeDist))
                    {
                        if (AIStandIns.On && AIStandIns.Targeted(pack.Carrier)) { AIStandIns.Spared(true, pack.Carrier); continue; } // an aircraft is lining up on it
                        holder = pack;
                    }
                }
                if (needy != null && holder != null && needy.FoeDist + 500f < holder.FoeDist)
                {
                    Carriers.Destroy(holder.Carrier);
                    holder.Carrier = null;
                    holder.CarrierBorn = now;
                }
            }
            foreach (Pack pack in Packs)
            {
                // Hidden stand-in units are what the game's AI, radar and lock-on see. Each is a full game unit, so
                // only packs near a fight get one, up to MaxCarriers (stress80k: 200 of them with 300 defenders).
                bool wants = pack.Engaged || pack.Target >= 0 || pack.FoeDist < Settings.CarrierRange.Value;
                if (pack.Carrier == null && now - pack.CarrierBorn > 3f && Settings.PackCarriers.Value && wants && Carriers.Count < maxCarriers)
                {
                    pack.CarrierBorn = now;
                    Carriers.SpawnForPack(pack);
                }
                else if (pack.Carrier != null && !wants && now - pack.CarrierBorn > 30f && Carriers.Count > maxCarriers * 3 / 4
                         && !(AIStandIns.On && AIStandIns.Targeted(pack.Carrier) && Spare(pack.Carrier)))
                {
                    Carriers.Destroy(pack.Carrier);
                    pack.Carrier = null;
                    pack.CarrierBorn = now;
                }
                Carriers.MovePackCarrier(pack, now);
                // A little dust from the moving crowd: about one puff per 8 creatures per second.
                if (!pack.Engaged && pack.Members.Count > 0 && Random.value < pack.Members.Count * dt / 20f)
                {
                    int i = pack.Members[Random.Range(0, pack.Members.Count)];
                    if (Swarm.Vel[i].sqrMagnitude > 4f && !Swarm.InWater[i]) BloomFx.Dust(Swarm.Pos[i], Swarm.Vel[i]);
                }
            }

            PackParts[2] += Prof.Now - tpp;
            double tStep = watch.Elapsed.TotalMilliseconds;
            Parts[3] += Prof.Now - tq; tq = Prof.Now;
            if (Settings.AsyncCrowdStep.Value) Swarm.StepQueued(dt);
            else { Swarm.CancelQueued(); Swarm.AsyncStepMs = 0f; Swarm.AsyncWaitMs = 0f; Swarm.Step(dt); }
            Parts[4] += Prof.Now - tq; tq = Prof.Now;
            Swarm.StepAirborne(dt);
            Parts[5] += Prof.Now - tq; tq = Prof.Now;
            double tAfter = watch.Elapsed.TotalMilliseconds;
            PacksMs = Mathf.Lerp(PacksMs, (float)(tStep - tPacks), 0.05f);
            StepMs = Mathf.Lerp(StepMs, (float)(tAfter - tStep), 0.05f);
            Flocks.Tick(dt);
            Parts[6] += Prof.Now - tq; tq = Prof.Now;
            Targets.CountClingers();
            Swarm.UpdateCorpses();
            Parts[7] += Prof.Now - tq; tq = Prof.Now;
            if (!bg) Terrain.Schedule();
            Parts[8] += Prof.Now - tq;

            if (AutoWaves && HasSpawnPoint && Settings.WaveInterval.Value > 0f && now >= nextAutoWave)
            {
                nextAutoWave = now + Settings.WaveInterval.Value;
                SpawnWave(LastSpawnPoint, true);
            }

            watch.Stop();
            float ms = (float)watch.Elapsed.TotalMilliseconds;
            SimMs = Mathf.Lerp(SimMs, ms, 0.05f);
            SimMsPeak = Mathf.Max(SimMsPeak * 0.999f, ms);
        }

        private static bool packsQueued;
        private static float qDt, qNow, qFarSq;
        private static int qFrame, qCams;
        /// <summary>Worker time spent on pack moves by the background step, for the PROFILE line.</summary>
        public static long PackBgTicks;

        /// <summary>Background step: the pack moves queued by this frame's tick.</summary>
        public static void PackMovesBackground()
        {
            if (!packsQueued) return;
            packsQueued = false;
            long t = Prof.Now;
            PackMoves(qDt, qNow, qFarSq, qFrame, qCams, false);
            PackBgTicks += Prof.Now - t;
        }

        /// <summary>
        /// Where every creature wants to go this frame: fighting packs claim their target's slots one pack at a time,
        /// marching packs take their places along the route on worker threads. Plain data only, so it runs on any thread.
        /// </summary>
        private static void PackMoves(float dt, float now, float farSq, int frame, int ncam, bool timed)
        {
            long tq = Prof.Now;
            foreach (Pack pack in Packs)
            {
                // Packs nobody is looking at closely and that are not fighting move every few frames.
                bool far = !pack.Engaged && farSq > 0f && ncam > 0;
                for (int c = 0; c < ncam && far; c++)
                {
                    float dx = pack.Centroid.x - camPts[c].x, dz = pack.Centroid.z - camPts[c].z;
                    // Scaled by zoom: a pack watched through a zoomed targeting camera counts as close.
                    if ((dx * dx + dz * dz) * camZoomD[c] < farSq) far = false;
                }
                pack.Far = far;
                pack.StepThisFrame = !(far && ((pack.Id + frame) & (Swarm.FarStride - 1)) != 0);
                if (!pack.StepThisFrame) continue;
                // Refreshed for every member on each update, so creatures that join from merges and splits follow it.
                List<int> pm = pack.Members;
                // Scrambling under fire, or the hivemind's peak of aggression (the larger of the two).
                float boost = Mathf.Max(pack.ScrambleUntil > now ? Settings.ScrambleBoost.Value : 1f, pack.Garrison ? 1f : Hivemind.SpeedFactor);
                for (int k = 0; k < pm.Count; k++) if (Mine(pack, pm[k])) { Swarm.Far[pm[k]] = far; Swarm.Boost[pm[k]] = boost; }
                // Fighting packs claim target slots (shared state): done here. Marching packs go to worker threads below.
                pack.Marching = !UpdatePackMain(pack, now);
            }
            if (timed) PackParts[0] += Prof.Now - tq;
            long tpp = Prof.Now;
            Roads.Prepare();
            marching.Clear();
            foreach (Pack pack in Packs) if (pack.StepThisFrame && pack.Marching) marching.Add(pack);
            float tnowAll = now;
            System.Threading.Tasks.Parallel.For(0, marching.Count, Par.Options, k =>
            {
                Pack pk = marching[k];
                March(pk, pk.Far ? dt * Swarm.FarStride : dt, tnowAll);
            });
            if (timed) PackParts[1] += Prof.Now - tpp;
        }

        public static float PacksMs, StepMs;
        private static float nextCarrierSwap;
        /// <summary>Timer ticks: ground read, targets, prune+think, pack moves, step, airborne, flocks, clingers+corpses, ground rays.</summary>
        public static readonly long[] Parts = new long[9];
        /// <summary>Timer ticks inside packMoves: pack updates on the main thread (fighting packs), marching packs, carriers and dust.</summary>
        public static readonly long[] PackParts = new long[3];
        private static readonly Vector3[] camPts = new Vector3[ViewCams.Max];
        private static readonly float[] camZoomD = new float[ViewCams.Max];

        /// <summary>Global positions of the cameras that are drawing (main view, targeting camera...).</summary>
        internal static int CameraPoints(Vector3[] pts)
        {
            Vector3 o = Datum.originPosition;
            int n = 0;
            foreach (Camera c in ViewCams.Get())
                if (n < pts.Length) { camZoomD[n] = SwarmRenderer.Zoom(c); pts[n++] = c.transform.position - o; }
            return n;
        }

        /// <summary>True while a level is loaded and the director runs (set each tick).</summary>
        public static bool InMission => wasInGame;

        public static void ResetAll()
        {
            Swarm.Join();
            FrameGuard.Reset();
            packsQueued = false;
            Swarm.ClearAll();
            Flocks.Clear();
            Carriers.Clear();
            foreach (Pack p in Packs) Roads.Use(p.Route, -1);
            Packs.Clear();
            Targets.Clear();
            Roads.Reset();
            Creep.Clear();
            CreepRenderer.Clear();
            AutoWaves = false;
            HasSpawnPoint = false;
            WaveIndex = 0;
            Swarm.KilledByBlast = Swarm.BulletsBlocked = Swarm.KilledByFall = Swarm.KilledByFlood = Swarm.KilledByBullets = Swarm.KilledByCrush = Swarm.KilledByGas = Swarm.Absorbed = 0;
        }

        public static void ToggleAutoWaves()
        {
            AutoWaves = !AutoWaves;
            nextAutoWave = Time.time + Mathf.Max(5f, Settings.WaveInterval.Value);
            BloomLog.Add(AutoWaves
                ? (Settings.WaveInterval.Value > 0f ? $"Automatic waves on, every {Settings.WaveInterval.Value:0} s" : "Automatic waves on, but WaveInterval is 0 in the config")
                : "Automatic waves off");
        }

        private static void Prune(Pack pack)
        {
            List<int> m = pack.Members;
            Vector3 sum = Vector3.zero, vsum = Vector3.zero;
            int w = 0;
            for (int k = 0; k < m.Count; k++)
            {
                int i = m[k];
                if (!Swarm.IsAlive(i) || Swarm.PackId[i] != pack.Id) continue;
                m[w++] = i;
                sum += Swarm.Pos[i];
                vsum += Swarm.Vel[i];
            }
            if (w < m.Count) m.RemoveRange(w, m.Count - w);
            if (w > 0)
            {
                pack.Centroid = sum / w;
                Vector3 hv = vsum / w; hv.y = 0f;
                if (hv.sqrMagnitude > 0.5f) pack.Heading = hv.normalized;
            }
        }

        private static bool Spare(Unit u) { AIStandIns.Spared(false, u); return true; }

        private static void RemovePack(int index)
        {
            Pack pack = Packs[index];
            // A stand-in under attack goes to the nearest pack without one (merges end packs often), so the
            // aircraft's run carries on at the creatures it was aiming at.
            if (pack.Carrier != null && !pack.Carrier.disabled && AIStandIns.On && AIStandIns.Targeted(pack.Carrier))
            {
                Pack heir = null; float best = 800f * 800f;
                foreach (Pack q in Packs)
                {
                    if (q == pack || q.Dead || q.Carrier != null || q.Members.Count == 0) continue;
                    float d = (q.Centroid - pack.Centroid).sqrMagnitude;
                    if (d < best) { best = d; heir = q; }
                }
                if (heir != null)
                {
                    heir.Carrier = pack.Carrier; heir.Bodies = pack.Bodies; heir.CarrierBorn = pack.CarrierBorn; heir.NextHide = pack.NextHide;
                    heir.AimPoint = pack.AimPoint; heir.AimOffset = pack.AimPoint - heir.Centroid; heir.AimOffsetGoal = heir.AimOffset; heir.CarrierVel = pack.CarrierVel;
                    Carriers.ByPack[heir.Carrier] = heir;
                    pack.Carrier = null;
                    AIStandIns.HandedOn();
                }
            }
            Carriers.Destroy(pack.Carrier);
            pack.Carrier = null;
            Roads.Use(pack.Route, -1);
            pack.Route = null;
            Packs.RemoveAt(index);
        }

        public static void OnTargetLost(int target)
        {
            Swarm.Join();
            foreach (Pack p in Packs)
            {
                if (p.Target != target) continue;
                p.Target = -1;
                p.Engaged = false;
                p.NextThink = 0f;
            }
        }

        private static readonly List<Pack> Split = new List<Pack>();
        public static int Merges, Splits;

        /// <summary>
        /// Dynamic pack size. In open ground with no enemy near, packs fold into big hosts (up to
        /// MaxPack). Near enemy forces, or on a bridge or viaduct, big hosts break into packs of
        /// about PackSize so they come at a position from several sides and fit through the gap.
        /// </summary>
        private static bool Regroup(Pack pack, float now)
        {
            int n = pack.Members.Count;
            if (pack.Garrison || pack.Engaged || now < pack.NextRegroup) return false;
            pack.NextRegroup = now + 4f;
            int unit = Mathf.Clamp(Settings.PackUnit, 10, 1000);
            int max = Mathf.Clamp(Settings.PackMax, unit, 2500);
            bool enemyNear = Targets.Nearest(pack.Centroid, Settings.SplitRange.Value, pack.Skip) >= 0;
            bool choke = Roads.DeckHeight(pack.Centroid, out _) || LivingBridges.NearCrossing(pack);
            if ((enemyNear || choke) && n > unit * 3 / 2)
            {
                // Split along the direction of travel: the front chunk keeps going, the rest follow.
                Vector3 fwd = pack.Heading.sqrMagnitude > 0.01f ? pack.Heading : Vector3.forward;
                pack.Members.Sort((a, b) => Vector3.Dot(Swarm.Pos[b], fwd).CompareTo(Vector3.Dot(Swarm.Pos[a], fwd)));
                int chunks = Mathf.CeilToInt(n / (float)unit);
                int per = Mathf.CeilToInt(n / (float)chunks);
                for (int c = 1; c < chunks; c++)
                {
                    int from = c * per, to = Mathf.Min(n, from + per);
                    if (from >= to) break;
                    var q = new Pack { Id = nextPackId++, NextThink = now + 0.5f + c * 0.2f, IdleSince = now, HasGoal = pack.HasGoal, Goal = pack.Goal,
                        CarrierBorn = now - 2.5f + c * 0.3f, SpeedScale = pack.SpeedScale, NextRegroup = now + 20f,
                        Waypoints = pack.Waypoints != null ? new List<Vector3>(pack.Waypoints) : null };
                    Vector3 sum = Vector3.zero;
                    for (int k = from; k < to; k++) { int i = pack.Members[k]; ReleaseCling(i); Swarm.PackId[i] = q.Id; q.Members.Add(i); sum += Swarm.Pos[i]; }
                    q.Centroid = sum / q.Members.Count;
                    q.Heading = pack.Heading;
                    Split.Add(q);
                }
                pack.Members.RemoveRange(per, n - per);
                pack.NextRegroup = now + 20f;
                pack.Route = null;
                Splits++;
                return true;
            }
            if (!enemyNear && !choke && n < max && pack.Target < 0)
            {
                // Open ground and nobody about: join the nearest pack heading the same way.
                Pack other = null;
                float best = 180f * 180f;
                foreach (Pack q in Packs)
                {
                    if (q == pack || q.Dead || q.Garrison || q.Engaged || q.Target >= 0 || q.Members.Count + n > max || q.Members.Count < n) continue;
                    if (Vector3.Dot(q.Heading, pack.Heading) < 0.5f) continue;
                    float d = (q.Centroid - pack.Centroid).sqrMagnitude;
                    if (d < best) { best = d; other = q; }
                }
                if (other != null)
                {
                    foreach (int i in pack.Members) { ReleaseCling(i); Swarm.PackId[i] = other.Id; other.Members.Add(i); }
                    pack.Members.Clear();
                    pack.Dead = true;
                    other.NextRegroup = now + 8f;
                    Merges++;
                    return true;
                }
            }
            return false;
        }

        private static void Think(Pack pack, float now)
        {
            if (Settings.DynamicPacks.Value && Regroup(pack, now) && pack.Dead) return;
            int n = pack.Members.Count;

            // Worn-down packs join a neighbour.
            if (n < 8 || n < Settings.PackUnit / 6)
            {
                Pack other = null;
                float best = 250f * 250f;
                foreach (Pack q in Packs)
                {
                    if (q == pack || q.Dead || q.Garrison != pack.Garrison || q.Members.Count + n > Settings.PackUnit * 5 / 4) continue;
                    float d = (q.Centroid - pack.Centroid).sqrMagnitude;
                    if (d < best) { best = d; other = q; }
                }
                if (other != null)
                {
                    foreach (int i in pack.Members)
                    {
                        ReleaseCling(i);
                        Swarm.PackId[i] = other.Id;
                        other.Members.Add(i);
                    }
                    pack.Members.Clear();
                    pack.Dead = true;
                    return;
                }
            }

            // Living bridges: a route over a bridge that has since lost a body is planned again (the pack then helps
            // refill it); a pack feeding a bridge sends creatures out, and moves on over it once it is finished.
            if (pack.ViaSite != null && !pack.ViaSite.Complete) { pack.ViaSite = null; Replan(pack, pack.RouteGoal, now); }
            if (pack.BridgeSite != null && LivingBridges.PackThink(pack, now)) { pack.BridgeSite = null; Replan(pack, pack.RouteGoal, now); }

            // Expire the give-up list.
            if (pack.SkipUntil.Count > 0)
            {
                List<int> expired = null;
                foreach (var kv in pack.SkipUntil)
                    if (now >= kv.Value) (expired ?? (expired = new List<int>())).Add(kv.Key);
                if (expired != null)
                    foreach (int k in expired) { pack.SkipUntil.Remove(k); pack.Skip.Remove(k); }
            }

            int target = Targets.Nearest(pack.Garrison ? pack.Home : pack.Centroid, pack.Garrison ? GarrisonAggro : Settings.AggroRange.Value, pack.Skip);
            if (pack.Engaged || target >= 0) pack.LastFight = now;
            if (target >= 0)
            {
                TargetEntry e = Targets.Entries[target];
                pack.FoeDist = Flat(e.Pos - pack.Centroid);
                if (target != pack.Target)
                {
                    pack.Target = target;
                    pack.TargetSince = now;
                    pack.OnTargetSince = now;
                    SwarmEvents.OnPackCharge(pack.Centroid, pack.Members.Count, e.Pos);
                    Replan(pack, e.Pos, now);
                }
                else if (!pack.Engaged && (e.Pos - pack.RouteGoal).sqrMagnitude > 60f * 60f)
                {
                    Replan(pack, e.Pos, now);
                }
                pack.IdleSince = now;
            }
            else if (pack.Garrison)
            {
                pack.Target = -1;
                pack.FoeDist = 1e9f;
                Wander(pack, now);
                pack.IdleSince = now;
            }
            else
            {
                // The fight here is over: leave some of the pack behind to hold the ground.
                if (pack.Target >= 0 || now - pack.LastFight < 15f) TryGarrison(pack, now);
                pack.Target = -1;
                int objective = Targets.Nearest(pack.Centroid, 1e7f, pack.Skip);
                pack.FoeDist = objective >= 0 ? Flat(Targets.Entries[objective].Pos - pack.Centroid) : 1e9f;
                while (pack.Waypoints != null && pack.Waypoints.Count > 0 && Flat(pack.Waypoints[0] - pack.Centroid) < 160f)
                    pack.Waypoints.RemoveAt(0);
                Vector3 cg = pack.Waypoints != null && pack.Waypoints.Count > 0 ? pack.Waypoints[0] : pack.Goal;
                if (pack.HasGoal && Flat(cg - pack.Centroid) > 150f)
                {
                    // Also replan as soon as the anchor has run off the end of a route that stopped short of the goal,
                    // instead of leaving the pack collapsed onto that end point.
                    bool ranOut = pack.Route != null && pack.S >= pack.Route.Length - 1f && now - pack.LastRouteTime > 3f;
                    if (pack.Route == null || ranOut || (cg - pack.RouteGoal).sqrMagnitude > 50f * 50f || now - pack.LastRouteTime > 45f)
                        Replan(pack, cg, now);
                    pack.IdleSince = now;
                }
                else if (objective >= 0)
                {
                    Vector3 goal = Targets.Entries[objective].Pos;
                    if (pack.Route == null || (goal - pack.RouteGoal).sqrMagnitude > 200f * 200f || now - pack.LastRouteTime > 30f)
                        Replan(pack, goal, now);
                    pack.IdleSince = now;
                }
                else if (pack.Route == null)
                {
                    Replan(pack, pack.Centroid, now);
                }
            }

            pack.Engaged = false;
            if (pack.Target >= 0)
            {
                TargetEntry e = Targets.Entries[pack.Target];
                float d = Flat(e.Pos - pack.Centroid);
                // A route that ends short of the target (target off the road graph) must not leave the pack waiting
                // at the end of it: go straight for the target from there.
                bool routeDone = pack.Route != null && pack.S >= pack.Route.Length - 1f;
                pack.Engaged = d < e.Radius + EngageExtra || (routeDone && d < 700f);

                bool anyClinging = false;
                foreach (int i in pack.Members)
                    if (Swarm.State[i] == CreatureState.Clinging && Swarm.ClingTarget[i] == pack.Target) { anyClinging = true; break; }
                if (anyClinging) pack.TargetSince = now;
                // Nick 12-28 22:13: a pack sat swirling round something it could not hurt. Two minutes on one target
                // and it moves on and leaves that target alone for five.
                if (pack.Engaged && now - pack.OnTargetSince > 120f)
                {
                    BloomLog.Add($"Pack {pack.Id} gives up on {(e.Unit != null ? e.Unit.unitName : "?")} after 120 s");
                    pack.SkipUntil[pack.Target] = now + 300f;
                    pack.Skip.Add(pack.Target);
                    pack.Target = -1;
                    pack.Engaged = false;
                    pack.Route = null;
                }
                else if (!anyClinging && now - pack.TargetSince > Settings.ChaseGiveUpSeconds.Value)
                {
                    // Give up the chase and carry on.
                    pack.SkipUntil[pack.Target] = now + 90f;
                    pack.Skip.Add(pack.Target);
                    pack.Target = -1;
                    pack.Engaged = false;
                    pack.Route = null;
                }
            }

            // Playtest 12-28 (From Bad to Worse): big packs sat for minutes 1 km from the hive, route anchor running ahead
            // and every replan pulling it back to the stuck crowd. A marching pack that has not moved 80 m in 20 s
            // takes a detour: 600 m off to one side, then on to where it was going.
            if (pack.Engaged || pack.Garrison || pack.Route == null || Flat(pack.Centroid - pack.ProgressPos) > 80f || pack.ProgressAt <= 0f)
            {
                if (pack.Engaged || pack.Garrison || Flat(pack.Centroid - pack.ProgressPos) > 80f || pack.ProgressAt <= 0f) { pack.ProgressPos = pack.Centroid; pack.ProgressAt = now; }
            }
            else if (now - pack.ProgressAt > 20f && now >= pack.DetourUntil && pack.ViaSite == null && pack.BridgeSite == null
                     && !(pack.Route.Length > 0f && pack.S >= pack.Route.Length - 1f) && pack.FoeDist > 1500f
                     && (now - pack.DetoursSince > 300f || pack.Detours < 3))
            {
                // Not at the route's end, not waiting near a fight, and at most 3 detours per pack in 5 minutes
                // (playtest 12-28 22:48: 735 detours, up to 18 per pack, at the same spots).
                if (now - pack.DetoursSince > 300f) { pack.DetoursSince = now; pack.Detours = 0; }
                pack.Detours++;
                Vector3 goal = pack.RouteGoal;
                Vector3 to = goal - pack.Centroid; to.y = 0f;
                float len = to.magnitude;
                if (len > 200f)
                {
                    Vector3 dir = to / len;
                    Vector3 side = new Vector3(dir.z, 0f, -dir.x) * (Random.value < 0.5f ? -1f : 1f);
                    Roads.Use(pack.Route, -1);
                    var r = new Route();
                    r.Add(pack.Centroid, false);
                    r.Add(pack.Centroid + side * 600f + dir * Mathf.Min(400f, len * 0.3f), false);
                    r.Add(goal, false);
                    pack.Route = r;
                    pack.S = 0f;
                    pack.LastRouteTime = now;
                    pack.DetourUntil = now + 45f;
                    BloomLog.Add($"Pack {pack.Id} ({pack.Members.Count}) stuck at {pack.Centroid.x:0},{pack.Centroid.z:0}: detour");
                }
                pack.ProgressPos = pack.Centroid; pack.ProgressAt = now;
            }

            // Small groups with nothing to do die off and sink into the creep.
            if (n <= 3 && pack.Target < 0 && now - pack.IdleSince > 30f)
            {
                foreach (int i in pack.Members) { Swarm.Absorbed++; Swarm.Kill(i); }
                pack.Members.Clear();
                pack.Dead = true;
            }
        }

        public const float GarrisonAggro = 900f;
        public const float GarrisonSpacing = 1400f;
        public static int GarrisonCount, GarrisonCreatures;

        /// <summary>
        /// Splits a share of a pack off as a garrison where it has just won a fight, so taken ground stays
        /// full of Bloom instead of going empty when the column moves on (Nick 12-28: the map should feel taken).
        /// At most one garrison per GarrisonSpacing, and garrisons hold at most a quarter of the cap.
        /// </summary>
        private static void TryGarrison(Pack pack, float now)
        {
            if (!Settings.Garrisons.Value || pack.Garrison) return;
            int n = pack.Members.Count;
            if (n < 40) return;
            if (GarrisonCreatures > Settings.Cap / 4) return;
            Vector3 c = pack.Centroid;
            foreach (Pack q in Packs)
                if (q.Garrison && !q.Dead && Flat(q.Home - c) < GarrisonSpacing) return;
            foreach (Pack q in Split)
                if (q.Garrison && Flat(q.Home - c) < GarrisonSpacing) return;
            int k = Mathf.Clamp(n / 3, 20, Mathf.Max(20, Settings.PackUnit / 2));
            if (k >= n - 10) return;
            // The rear of the pack stays.
            Vector3 fwd = pack.Heading.sqrMagnitude > 0.01f ? pack.Heading : Vector3.forward;
            pack.Members.Sort((a, b) => Vector3.Dot(Swarm.Pos[b], fwd).CompareTo(Vector3.Dot(Swarm.Pos[a], fwd)));
            var g = new Pack { Id = nextPackId++, NextThink = now + 1f, IdleSince = now, CarrierBorn = now - 2.5f, SpeedScale = 0.35f,
                Garrison = true, Home = c, NextWander = now + Random.Range(2f, 8f), NextRegroup = 1e9f, LastFight = now };
            Vector3 sum = Vector3.zero;
            for (int j = n - k; j < n; j++) { int i = pack.Members[j]; ReleaseCling(i); Swarm.PackId[i] = g.Id; g.Members.Add(i); sum += Swarm.Pos[i]; }
            pack.Members.RemoveRange(n - k, k);
            g.Centroid = sum / k;
            g.Heading = -fwd;
            Split.Add(g);
            SwarmPlugin.Log.LogInfo($"GARRISON left {k} at ({c.x:0},{c.z:0}); garrisons {GarrisonCount + 1}");
        }

        /// <summary>Makes the nearest idle pack within 1.5 km hold this spot (taken bases), unless a garrison already does.</summary>
        public static void PlaceGarrison(Vector3 c)
        {
            foreach (Pack q in Packs) if (q.Garrison && !q.Dead && Flat(q.Home - c) < 600f) return;
            Pack best = null; float bd = 1500f;
            foreach (Pack q in Packs)
            {
                if (q.Dead || q.Garrison || q.Engaged || q.Members.Count < 40) continue;
                float d = Flat(q.Centroid - c);
                if (d < bd) { bd = d; best = q; }
            }
            if (best == null) return;
            float now = Time.time;
            best.Garrison = true; best.Home = c; best.SpeedScale = 0.35f; best.NextRegroup = 1e9f; best.NextWander = now; best.Target = -1; best.Route = null; best.HasGoal = false; best.Waypoints = null;
            SwarmPlugin.Log.LogInfo($"GARRISON pack {best.Id} ({best.Members.Count}) holds ({c.x:0},{c.z:0})");
        }

        // Slow roaming around Home: a new spot within 300 m every 25-50 s.
        private static void Wander(Pack pack, float now)
        {
            if (now < pack.NextWander && pack.Route != null) return;
            pack.NextWander = now + Random.Range(25f, 50f);
            Vector2 r = Random.insideUnitCircle * 300f;
            Replan(pack, pack.Home + new Vector3(r.x, 0f, r.y), now);
        }

        private static void Replan(Pack pack, Vector3 goal, float now)
        {
            // While a stalled pack takes its detour, ordinary replans would only send it back into the choke.
            if (now < pack.DetourUntil && pack.Route != null && Flat(goal - pack.Centroid) > 700f) return;
            Roads.Use(pack.Route, -1);
            pack.Route = Roads.Build(pack.Centroid, goal);
            Route living = LivingBridges.Plan(pack, pack.Centroid, goal, pack.Route, now);
            if (living != null)
            {
                pack.Route = living;
                // A pack that waited on the bank had made no headway for minutes: without this the stall watch sent it
                // off on a detour along the bank the moment the bridge was finished (bridge test 12-29: no one crossed).
                pack.ProgressPos = pack.Centroid;
                pack.ProgressAt = now;
            }
            Roads.Use(pack.Route, 1);
            pack.RouteGoal = goal;
            pack.LastRouteTime = now;
            int cols = Mathf.Max(1, Mathf.FloorToInt(Settings.RibbonWidth.Value / ColSpacing));
            int rows = Mathf.CeilToInt(pack.Members.Count / (float)cols);
            pack.S = Mathf.Min(pack.Route.Length, rows * RowSpacing * 0.5f);
        }

        private static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

        private static void ReleaseCling(int i)
        {
            if (Swarm.ClingTarget[i] >= 0) Targets.ReleaseSlot(Swarm.ClingTarget[i], Swarm.ClingSlot[i]);
            Swarm.ClingTarget[i] = -1;
            Swarm.ClingSlot[i] = -1;
            if (Swarm.State[i] == CreatureState.Clinging) Swarm.State[i] = CreatureState.Moving;
        }

        private static Vector3 Steer(int i, Vector3 point, Vector3 follow, float maxSpeed)
        {
            Vector3 d = point - Swarm.Pos[i];
            d.y = 0f;
            float dist = d.magnitude;
            if (Swarm.InWater[i]) maxSpeed *= Swarm.Kind[i] == 1 ? Riptail.SwimFactor : Settings.SwimSpeedFactor.Value;
            maxSpeed *= Swarm.Boost[i];
            if (dist < 0.25f) return follow;
            float speed = Mathf.Min(maxSpeed, dist * 1.4f + follow.magnitude);
            return d * (speed / dist);
        }

        private static readonly List<Pack> marching = new List<Pack>();
        [System.ThreadStatic] private static List<KeyValuePair<float, int>> sortKeysT;

        // The member list is cleaned once a frame in Tick. Pack moves can run later than that (background step), so a
        // creature killed or handed to another pack in between is skipped here.
        private static bool Mine(Pack pack, int i) => Swarm.PackId[i] == pack.Id && Swarm.IsAlive(i);

        /// <summary>Main-thread part of a pack update. Returns true if the pack is done for this frame (fighting).</summary>
        private static bool UpdatePackMain(Pack pack, float now)
        {
            List<int> m = pack.Members;
            if (m.Count == 0) return true;
            if (pack.Engaged && pack.Target >= 0 && Targets.Entries[pack.Target].Active)
            {
                UpdateEngaged(pack, Targets.Entries[pack.Target], now);
                return true;
            }
            for (int k = 0; k < m.Count; k++) if (Mine(pack, m[k]) && (Swarm.ClingTarget[m[k]] >= 0 || Swarm.State[m[k]] == CreatureState.Clinging)) ReleaseCling(m[k]);
            return false;
        }

        /// <summary>Marching pack: formation slots along its route. Runs on worker threads (one pack each).</summary>
        private static void March(Pack pack, float dt, float tnow)
        {
            List<int> m = pack.Members;
            if (m.Count == 0) return;
            Route route = pack.Route;
            if (route == null || route.Points.Count == 0)
            {
                for (int k = 0; k < m.Count; k++) Swarm.Desired[m[k]] = Vector3.zero;
                return;
            }

            float run = Settings.RunSpeed.Value * Hivemind.SpeedFactor; // faster during the hivemind's peak
            // Spread-out packs ease off so stragglers can catch up, but never crawl: big merged packs measured
            // cohesion near 0 for minutes and marched at 3 m/s (escal1).
            pack.AnchorSpeed = run * 0.8f * pack.SpeedScale * (pack.Cohesion > 0.5f ? 1f : (pack.Cohesion > 0.2f ? 0.85f : 0.7f));
            if (pack.ScrambleUntil > tnow) pack.AnchorSpeed *= Settings.ScrambleBoost.Value;
            BridgeSite via = pack.ViaSite;
            if (via != null && (!via.Complete || via.Removed)) via = null;
            if (via != null && pack.ViaExitS > 0f)
            {
                if (pack.S < pack.ViaExitS + 5f)
                {
                    // Over a living bridge at full run, without easing off for the spread: the bodies hold the deck.
                    pack.AnchorSpeed = run * pack.SpeedScale * (pack.ScrambleUntil > tnow ? Settings.ScrambleBoost.Value : 1f);
                    pack.ViaHoldSince = -1f;
                }
                else if (pack.ViaBehind > 0.12f && pack.S >= pack.ViaExitS + LivingBridges.ReformAhead)
                {
                    // Past the far end: the front waits there and forms up until the rest is over (at most 45 s).
                    if (pack.ViaHoldSince < 0f) pack.ViaHoldSince = tnow;
                    if (tnow - pack.ViaHoldSince < 45f) pack.AnchorSpeed = 0f;
                }
            }
            pack.S = Mathf.Min(pack.S + pack.AnchorSpeed * dt, route.Length);
            bool atEnd = pack.S >= route.Length - 0.1f;

            // Front slots go to the creatures already in front. Without this, creatures at the back are
            // handed front spots and try to push through the whole crowd, which jams narrow decks.
            if (tnow >= pack.NextSort && m.Count > 1)
            {
                pack.NextSort = tnow + 0.5f;
                Vector3 ac = route.PointAt(pack.S, out Vector3 at, out _);
                List<KeyValuePair<float, int>> sortKeys = sortKeysT ?? (sortKeysT = new List<KeyValuePair<float, int>>(1024));
                sortKeys.Clear();
                for (int k = 0; k < m.Count; k++)
                {
                    Vector3 dp = Swarm.Pos[m[k]] - ac;
                    sortKeys.Add(new KeyValuePair<float, int>(-(dp.x * at.x + dp.z * at.z), m[k]));
                }
                sortKeys.Sort((x, y) => x.Key.CompareTo(y.Key));
                for (int k = 0; k < m.Count; k++) m[k] = sortKeys[k].Value;
                if (via != null) pack.ViaBehind = LivingBridges.ShareNotOver(via, pack.ViaEnd, m);
            }

            // Big packs spread into a field off the road instead of a long thin column.
            float wide = Mathf.Clamp(Mathf.Sqrt(m.Count) * ColSpacing * 1.3f, Mathf.Min(40f, Settings.RibbonWidth.Value * Swarm.SizeScale), 90f);
            float narrow = Mathf.Min(14f, (Assault.Active ? Mathf.Max(8f, Settings.BridgeRibbonWidth.Value) : Settings.BridgeRibbonWidth.Value) * Swarm.SizeScale);
            int placed = 0, row = 0, close = 0;
            while (placed < m.Count)
            {
                float arc = pack.S - row * RowSpacing;
                Vector3 tan;
                bool bridge;
                Vector3 c = route.PointAt(Mathf.Max(arc, 0f), out tan, out bridge);
                if (arc < 0f) c -= tan * (-arc);
                bool living = via != null && LivingBridges.OnLivingDeck(via, c);
                float width = living ? LivingBridges.LaneWidth(via) : ((bridge || Roads.DeckHeight(c, out _)) ? narrow : wide);
                int cols = Mathf.Max(1, Mathf.FloorToInt(width / ColSpacing));
                Vector3 right = new Vector3(tan.z, 0f, -tan.x);
                Vector3 follow = atEnd ? Vector3.zero : tan * pack.AnchorSpeed;
                for (int col = 0; col < cols && placed < m.Count; col++, placed++)
                {
                    int i = m[placed];
                    if (!Mine(pack, i)) continue;
                    // Loose crowd rather than a parade block: fixed per-creature scatter plus a slow sway.
                    uint h = (uint)i * 2654435761u;
                    float j1 = ((h >> 8) & 1023) / 1023f - 0.5f;
                    float j2 = ((h >> 18) & 1023) / 1023f - 0.5f;
                    float sway = Mathf.Sin(tnow * (0.7f + 0.6f * (j1 + 0.5f)) + i * 1.7f);
                    // Each creature keeps its own spot across the lane (hashed from its id), so there are
                    // no columns; separation spaces them out. Nick 12-27: no straight rows.
                    float j3 = ((((uint)i * 2246822519u + 374761393u) >> 20) & 1023) / 1023f - 0.5f;
                    float lateral = j3 * width * 0.95f + (j1 * 0.6f + sway * 0.35f) * ColSpacing;
                    float maxLat = width * 0.5f;
                    lateral = Mathf.Clamp(lateral, -maxLat, maxLat);
                    Vector3 slot = c + right * lateral + tan * (j2 * RowSpacing * 2.6f);
                    // A place on (or past) a living bridge is reached by its end, not by swimming straight at it.
                    if (via != null) slot = LivingBridges.Funnel(via, pack.ViaEnd, Swarm.Pos[i], slot);
                    Swarm.Desired[i] = Steer(i, slot, follow, Swarm.MaxSpeed[i] * 1.15f);
                    float dx = slot.x - Swarm.Pos[i].x, dz = slot.z - Swarm.Pos[i].z;
                    if (dx * dx + dz * dz < 35f * 35f) close++;
                }
                row++;
            }
            pack.Cohesion = close / (float)m.Count;
        }

        private const float StrafeSeconds = 1.1f;
        private static readonly List<KeyValuePair<float, int>> sortKeys = new List<KeyValuePair<float, int>>(256);

        private static void UpdateEngaged(Pack pack, TargetEntry e, float now)
        {
            List<int> m = pack.Members;
            int target = pack.Target;
            Vector3 follow = new Vector3(e.Vel.x, 0f, e.Vel.z);
            float waitRadius = e.Radius + 3.5f * Swarm.SizeScale;
            for (int k = 0; k < m.Count; k++)
            {
                int i = m[k];
                if (!Mine(pack, i)) continue;
                if (Swarm.ClingTarget[i] != target) ReleaseCling(i);
                if (Swarm.ClingTarget[i] < 0)
                {
                    int slot = Targets.ClaimSlot(target, i);
                    if (slot >= 0)
                    {
                        Swarm.ClingTarget[i] = target;
                        Swarm.ClingSlot[i] = slot;
                    }
                }

                Vector3 pos = Swarm.Pos[i];
                if (Swarm.ClingSlot[i] >= 0)
                {
                    Vector3 sp = Targets.SlotPosition(e, Swarm.ClingSlot[i], pos.y);
                    // Strike-and-strafe cycle: claw for a few seconds, then break off sideways and back,
                    // circle a little and lunge in again, so the ring keeps moving instead of standing still.
                    float period = 3.6f + (i % 7) * 0.35f;
                    float cyc = (now + i * 0.613f) % period;
                    bool strafing = Settings.MeleeStrafe.Value && cyc > period - StrafeSeconds;
                    if (strafing)
                    {
                        if (Swarm.State[i] == CreatureState.Clinging) { Swarm.State[i] = CreatureState.Moving; Swarm.Vel[i] = Vector3.zero; }
                        Vector3 outw = sp - e.Pos; outw.y = 0f;
                        if (outw.sqrMagnitude < 0.01f) outw = Vector3.forward;
                        outw.Normalize();
                        Vector3 tang = new Vector3(outw.z, 0f, -outw.x) * ((i & 1) == 0 ? 1f : -1f);
                        float k01 = (cyc - (period - StrafeSeconds)) / StrafeSeconds; // 0..1 through the strafe
                        float back = Mathf.Sin(k01 * Mathf.PI) * 2.2f * Swarm.SizeScale;
                        Vector3 dodge = sp + outw * back + tang * (k01 * 3f * Swarm.SizeScale);
                        Swarm.Desired[i] = Steer(i, dodge, follow, Swarm.MaxSpeed[i] * 1.3f);
                        Swarm.StrafeUntil[i] = now + 0.25f;
                        Swarm.StrafeLook[i] = e.Pos;
                    }
                    else if (Swarm.State[i] == CreatureState.Clinging)
                    {
                        Swarm.ClingPos[i] = sp;
                        Vector3 look = e.Pos - sp;
                        Swarm.Yaw[i] = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
                    }
                    else
                    {
                        float dx = sp.x - pos.x, dz = sp.z - pos.z;
                        if (dx * dx + dz * dz < 1.2f * 1.2f)
                        {
                            Swarm.State[i] = CreatureState.Clinging;
                            Swarm.ClingPos[i] = sp;
                            Swarm.Vel[i] = Vector3.zero;
                        }
                        else
                        {
                            Swarm.Desired[i] = Steer(i, sp, follow, Swarm.MaxSpeed[i] * 1.2f);
                        }
                    }
                }
                else
                {
                    // Every slot is taken: crowd round in a second ring and wait for a gap.
                    Vector3 away = pos - e.Pos;
                    away.y = 0f;
                    // Nick 12-28 22:09: a whole pack squeezing onto one vehicle shook and froze in place. Only the ones
                    // already near the fight press in; the rest mill round it at their own distance, drifting slowly
                    // closer, so the crowd keeps moving and never packs itself solid.
                    float far = waitRadius + 7f * Swarm.SizeScale;
                    float d2 = away.sqrMagnitude;
                    if (d2 > far * far)
                    {
                        float d = Mathf.Sqrt(d2);
                        Vector3 outn = away / d;
                        float sgn = (i & 1) == 0 ? 1f : -1f;
                        Vector3 tangent = new Vector3(outn.z, 0f, -outn.x) * sgn;
                        float inward = Mathf.Clamp01((d - far) / 40f) * 0.6f;
                        Vector3 heading = (tangent * (0.5f + (i % 5) * 0.1f) - outn * inward).normalized;
                        Vector3 mill = pos + heading * 12f;
                        Swarm.Desired[i] = Steer(i, mill, follow, Swarm.MaxSpeed[i] * (0.35f + (i % 4) * 0.08f));
                        continue;
                    }
                    // The second ring lunges in through gaps and claws too, at a fraction of a clinger's rate.
                    if (away.sqrMagnitude < (waitRadius + 3f * Swarm.SizeScale) * (waitRadius + 3f * Swarm.SizeScale)) e.Waiters++;
                    if (away.sqrMagnitude < 0.01f) away = Vector3.forward;
                    // Circle the fight while waiting, each creature at its own pace and distance, feinting in and out.
                    away.Normalize();
                    float dir = (i & 1) == 0 ? 1f : -1f;
                    float lead = dir * (0.5f + (i % 5) * 0.08f);
                    float ca = Mathf.Cos(lead), sa = Mathf.Sin(lead);
                    Vector3 orbit = new Vector3(away.x * ca - away.z * sa, 0f, away.x * sa + away.z * ca);
                    float feint = Settings.MeleeStrafe.Value ? Mathf.Sin(now * 1.3f + i * 1.7f) * 1.5f * Swarm.SizeScale : 0f;
                    Vector3 ringPoint = e.Pos + (Settings.MeleeStrafe.Value ? orbit : away) * (waitRadius + feint);
                    if (Settings.MeleeStrafe.Value) { Swarm.StrafeUntil[i] = now + 0.25f; Swarm.StrafeLook[i] = e.Pos; }
                    Swarm.Desired[i] = Steer(i, ringPoint, follow, Swarm.MaxSpeed[i]);
                }
            }
        }

        public static bool TryGetAimPoint(out Vector3 globalPoint)
        {
            globalPoint = Vector3.zero;
            Camera cam = Camera.main;
            if (cam == null) return false;
            var ray = new Ray(cam.transform.position, cam.transform.forward);
            if (!Physics.Raycast(ray, out RaycastHit hit, 30000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)) return false;
            globalPoint = hit.point - Datum.originPosition;
            return true;
        }

        /// <summary>Spawns packs around a point; with a goal they march there when nothing is in reach.</summary>
        public static readonly List<Pack> LastSpawned = new List<Pack>();

        public static int SpawnPacks(Vector3 center, int packs, int size, bool hasGoal, Vector3 goal, float speed)
        {
            int spawned = 0;
            float now = Time.time;
            for (int p = 0; p < packs; p++)
            {
                int budget = Settings.Cap - Swarm.AliveCount - LivingBridges.HeldForCap;
                if (budget <= 0) break;
                int count = Mathf.Min(size, budget);
                var pack = new Pack { Id = nextPackId++, NextThink = now + p * 0.1f, IdleSince = now, HasGoal = hasGoal, Goal = goal, CarrierBorn = now - 2.5f + p * 0.15f, SpeedScale = speed / Mathf.Max(1f, Settings.RunSpeed.Value) };
                float ang = p * 2.39996f + Random.value;
                Vector3 pc = center + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * (p == 0 ? 0f : 12f + 6f * Mathf.Sqrt(p) * 4f);
                float discR = Mathf.Sqrt(count) * 1.3f * Swarm.SizeScale;
                for (int k = 0; k < count; k++)
                {
                    Vector2 off = Random.insideUnitCircle * discR;
                    int i = Swarm.Spawn(pc + new Vector3(off.x, 0f, off.y), pack.Id, speed);
                    if (i < 0) break;
                    pack.Members.Add(i);
                    spawned++;
                }
                if (pack.Members.Count == 0) break;
                pack.Centroid = pc;
                Packs.Add(pack);
                LastSpawned.Add(pack);
            }
            if (spawned > 0 && Settings.BurrowSpawn.Value) SwarmEvents.OnEmerge(center, spawned);
            return spawned;
        }

        /// <summary>Spawns packs spaced along a line, each a narrow strip on it (for bridge decks).</summary>
        public static int SpawnColumn(Vector3 a, Vector3 b, int packs, int size, float halfWidth, bool hasGoal, Vector3 goal, float speed)
        {
            int spawned = 0;
            float now = Time.time;
            Vector3 along = b - a; along.y = 0f;
            float len = along.magnitude;
            Vector3 dir = len > 1f ? along / len : Vector3.forward;
            Vector3 right = new Vector3(dir.z, 0f, -dir.x);
            for (int p = 0; p < packs; p++)
            {
                int budget = Settings.Cap - Swarm.AliveCount - LivingBridges.HeldForCap;
                if (budget <= 0) break;
                int count = Mathf.Min(size, budget);
                var pack = new Pack { Id = nextPackId++, NextThink = now + p * 0.1f, IdleSince = now, HasGoal = hasGoal, Goal = goal, CarrierBorn = now - 2.5f + p * 0.15f, SpeedScale = speed / Mathf.Max(1f, Settings.RunSpeed.Value) };
                Vector3 pc = Vector3.Lerp(a, b, packs == 1 ? 0.5f : p / (float)(packs - 1));
                float halfLen = Mathf.Clamp(count * 1.6f / (halfWidth * 2f) * 1.6f * Swarm.SizeScale * Swarm.SizeScale, 6f, 220f);
                for (int k = 0; k < count; k++)
                {
                    Vector3 pos = pc + dir * Random.Range(-halfLen, halfLen) + right * Random.Range(-halfWidth, halfWidth);
                    int i = Swarm.Spawn(pos, pack.Id, speed);
                    if (i < 0) break;
                    pack.Members.Add(i);
                    spawned++;
                }
                if (pack.Members.Count == 0) break;
                pack.Centroid = pc;
                Packs.Add(pack);
                LastSpawned.Add(pack);
            }
            return spawned;
        }

        public static void SpawnWave(Vector3 center, bool auto)
        {
            int budget = Settings.Cap - Swarm.AliveCount - LivingBridges.HeldForCap;
            if (budget <= 0)
            {
                BloomLog.Add($"Wave skipped: {Swarm.AliveCount} alive is at the cap of {Settings.Cap}");
                return;
            }
            WaveIndex++;
            int packs = Settings.PacksPerWave.Value + (auto ? (WaveIndex - 1) / 3 : 0);
            int size = Mathf.Clamp(Settings.PackUnit, 4, 1000);
            int spawned = 0, made = 0;
            float now = Time.time;
            for (int p = 0; p < packs && budget > 0; p++)
            {
                int count = Mathf.Min(size, budget);
                var pack = new Pack { Id = nextPackId++, NextThink = now + p * 0.1f, IdleSince = now };
                float ang = p * 2.39996f;
                Vector3 pc = center + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * (p == 0 ? 0f : 25f + 8f * p);
                float discR = Mathf.Sqrt(count) * 1.3f * Swarm.SizeScale;
                for (int k = 0; k < count; k++)
                {
                    Vector2 off = Random.insideUnitCircle * discR;
                    int i = Swarm.Spawn(pc + new Vector3(off.x, 0f, off.y), pack.Id, Settings.RunSpeed.Value);
                    if (i < 0) break;
                    pack.Members.Add(i);
                    spawned++;
                }
                if (pack.Members.Count == 0) break;
                pack.Centroid = pc;
                Packs.Add(pack);
                LastSpawned.Add(pack);
                budget -= pack.Members.Count;
                made++;
            }
            LastSpawnPoint = center;
            HasSpawnPoint = true;
            BloomLog.Add($"Wave {WaveIndex}: {made} packs, {spawned} creatures ({Swarm.AliveCount} alive, cap {Settings.Cap})", true);
        }
    }
}
