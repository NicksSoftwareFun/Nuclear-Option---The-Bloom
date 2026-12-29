using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace TheBloom.Swarm
{
    internal enum CreatureState : byte
    {
        Free = 0,
        Moving = 1,
        Clinging = 2,
        Corpse = 3,
        Airborne = 4, // thrown by a blast or fallen off an edge: ballistic, tumbling, flailing
    }

    /// <summary>
    /// All small swarm creatures, stored as parallel arrays. Positions are global
    /// (floating origin removed) so they survive origin shifts.
    /// </summary>
    internal static class Swarm
    {
        public const int Capacity = 102400;
        /// <summary>Most creatures the plugin will keep alive (Nick 12-27: 10x the old 8000).</summary>
        public const int MaxAlive = 100000;
        /// <summary>Creatures far from every camera and not fighting move every FarStride-th frame with a longer step.</summary>
        public const int FarStride = 4;
        public static readonly bool[] Far = new bool[Capacity];
        /// <summary>Plugin frame of the last step, for drawing in-between positions of far creatures.</summary>
        public static readonly int[] StepFrame = new int[Capacity];
        internal static readonly float[] StepDt = new float[Capacity];
        private static readonly byte[] act = new byte[Capacity];
        private static readonly Vector3[] actVel = new Vector3[Capacity];
        /// <summary>Overall size of the land swarm creatures. Nick 12-27: crowd Skitters match the full-unit Skitter at 9.9 m long (model is 7.0 m at scale 0.42).</summary>
        public const float SizeScale = 9.9f / (7.0f * 0.42f);
        public const float BodyHeight = 0.6f * SizeScale;
        /// <summary>Swimming creatures sit about half under the surface and bob as they paddle (Nick 12-28 20:13).</summary>
        public const float WaterSink = BodyHeight * 0.8f, PaddleBob = 0.25f;
        public const float HitRadius = 0.75f * SizeScale;
        public static float Radius => Settings.CreatureRadius.Value * SizeScale;
        public const float CorpseSeconds = 25f;
        /// <summary>Furthest a walking creature may stray from a bridge deck's centre line.</summary>
        public const float DeckHalfWidth = 7f;

        public static readonly Vector3[] Pos = new Vector3[Capacity];
        public static readonly Vector3[] Vel = new Vector3[Capacity];
        public static readonly Vector3[] Pred = new Vector3[Capacity];
        public static readonly Vector3[] Desired = new Vector3[Capacity];
        public static readonly float[] GroundY = new float[Capacity];
        public static readonly bool[] InWater = new bool[Capacity];
        public static readonly byte[] Kind = new byte[Capacity]; // 0 Skitter, 1 Riptail
        public static readonly float[] Hp = new float[Capacity];
        public static readonly float[] Yaw = new float[Capacity];
        public static readonly float[] Phase = new float[Capacity];
        public static readonly float[] MaxSpeed = new float[Capacity];
        public static readonly float[] DeathTime = new float[Capacity];
        public static readonly int[] PackId = new int[Capacity];
        public static readonly int[] ClingTarget = new int[Capacity];
        public static readonly int[] ClingSlot = new int[Capacity];
        public static readonly Vector3[] ClingPos = new Vector3[Capacity];
        public static readonly CreatureState[] State = new CreatureState[Capacity];
        public static readonly Vector3[] AirVel = new Vector3[Capacity];
        public static readonly Vector3[] Spin = new Vector3[Capacity];
        public static readonly Vector3[] Tumble = new Vector3[Capacity];
        public static readonly float[] AirPeakY = new float[Capacity];
        public static readonly bool[] AirDead = new bool[Capacity];
        /// <summary>Carried off by flood water until this time, then removed (0 = not washed away).</summary>
        public static readonly float[] WashUntil = new float[Capacity];
        public static int KilledByFlood;
        /// <summary>Creatures killed (by anything) since Waves last reset it at mission start.</summary>
        public static int TotalKilled;

        /// <summary>Flood water picks a creature (or corpse) up and carries it off; it disappears at 'until'.</summary>
        public static void WashAway(int i, Vector3 vel, float until)
        {
            CreatureState s = State[i];
            bool alive = s == CreatureState.Moving || s == CreatureState.Clinging;
            Launch(i, vel);
            if (State[i] != CreatureState.Airborne) return;
            if (alive) { AliveCount--; KilledByFlood++; TotalKilled++; SwarmEvents.OnDeath(Pos[i], true); }
            AirDead[i] = true;
            WashUntil[i] = until;
            Spin[i] *= 0.5f;
        }
        /// <summary>Time a creature started digging itself out of the ground (spawn), or -1.</summary>
        public static readonly float[] EmergeStart = new float[Capacity];
        /// <summary>Run out of a warren tunnel from TunnelA to TunnelB, starting at TunnelStart (-1 = not in a tunnel).</summary>
        /// <summary>Until this time the creature sidesteps facing StrafeLook instead of turning to its motion.</summary>
        public static readonly float[] StrafeUntil = new float[Capacity];
        public static readonly Vector3[] StrafeLook = new Vector3[Capacity];
        public static readonly Vector3[] TunnelA = new Vector3[Capacity];
        public static readonly Vector3[] TunnelB = new Vector3[Capacity];
        public static readonly float[] TunnelStart = new float[Capacity];
        public static readonly float[] TunnelSecs = new float[Capacity];

        /// <summary>-1 waiting inside, 0..1 running out, 1 out (or never in a tunnel).</summary>
        public static float Tunnel01(int i) => Tunnel01(i, Time.time);
        public static float Tunnel01(int i, float now)
        {
            float st = TunnelStart[i];
            if (st < 0f) return 1f;
            if (now < st) return -1f;
            float t = (now - st) / TunnelSecs[i];
            if (t >= 1f) { TunnelStart[i] = -1f; return 1f; }
            return t;
        }
        public const float EmergeSeconds = 40f / 30f; // the Emerge clip's length

        /// <summary>0 while still under ground, 1 once fully out (or not emerging).</summary>
        public static float Emerge01(int i) => Emerge01(i, Time.time);
        public static float Emerge01(int i, float now)
        {
            float st = EmergeStart[i];
            if (st < 0f) return 1f;
            float t = (now - st) / EmergeSeconds;
            if (t >= 1f) { EmergeStart[i] = -1f; return 1f; }
            return Mathf.Max(0f, t);
        }
        public static int AirborneCount;
        public static int Launched;

        public static int HighWater;
        public static int AliveCount;
        public static int CorpseCount;

        private static readonly int[] freeStack = new int[Capacity];
        private static int freeTop;
        private static bool initialised;

        // Stats for the Bloom Log.
        public static int KilledByBullets;
        public static int BulletsBlocked; // rounds that reached a creature with the ground or an object in front of it
        public static int KilledByBlast;
        public static int KilledByGas;
        /// <summary>Speed multiplier while the creature's pack scrambles under fire (1 = normal).</summary>
        public static readonly float[] Boost = new float[Capacity];
        /// <summary>Creatures killed by damage since the director last looked (it finds their packs).</summary>
        public static readonly List<int> RecentDeaths = new List<int>();
        public static int ShockKills;
        public static int KilledByFall;
        public static int KilledByCrush;
        public static int Absorbed;

        // Bounds of living creatures (global), refreshed every tick.
        public static Vector3 BoundsMin, BoundsMax;
        public static bool HasBounds;

        public static void Init()
        {
            if (initialised) return;
            initialised = true;
            freeTop = 0;
            for (int i = Capacity - 1; i >= 0; i--) freeStack[freeTop++] = i;
            HighWater = 0;
        }

        public static int Spawn(Vector3 globalPos, int pack, float speed)
        {
            Join();
            Init();
            if (freeTop == 0) return -1;
            int i = freeStack[--freeTop];
            Far[i] = false;
            StepFrame[i] = Par.Frame;
            if (i >= HighWater) HighWater = i + 1;
            Pos[i] = globalPos;
            Pred[i] = globalPos;
            Vel[i] = Vector3.zero;
            Desired[i] = Vector3.zero;
            GroundY[i] = globalPos.y;
            InWater[i] = false;
            Kind[i] = Riptail.Next ? (byte)1 : (byte)0;
            Hp[i] = Settings.CreatureHitPoints.Value;
            Yaw[i] = Random.Range(0f, 360f);
            Phase[i] = Random.Range(0f, 6.28f);
            MaxSpeed[i] = speed * Random.Range(0.9f, 1.1f);
            Boost[i] = 1f;
            PackId[i] = pack;
            ClingTarget[i] = -1;
            ClingSlot[i] = -1;
            State[i] = CreatureState.Moving;
            AliveCount++;
            Terrain.MarkFresh(i);
            // Creatures dig their way up out of the ground instead of popping in.
            EmergeStart[i] = Settings.BurrowSpawn.Value ? Time.time + Random.Range(0f, 0.6f) : -1f;
            TunnelStart[i] = -1f;
            StrafeUntil[i] = 0f;
            WashUntil[i] = 0f;
            if (Nests.PourOut(i)) return i;
            if (EmergeStart[i] >= 0f && (i & 1) == 0) BloomFx.Dust(globalPos, Vector3.up * 6f);
            return i;
        }

        public static bool IsAlive(int i) => State[i] == CreatureState.Moving || State[i] == CreatureState.Clinging
                                             || (State[i] == CreatureState.Airborne && !AirDead[i]);

        /// <summary>
        /// Throws a creature (living or freshly dead) into the air with the given global velocity.
        /// It tumbles and flails until it lands; a long drop or hard landing kills it.
        /// </summary>
        public static void Launch(int i, Vector3 vel)
        {
            Join();
            CreatureState s = State[i];
            if (s == CreatureState.Free || s == CreatureState.Airborne) { if (s == CreatureState.Airborne) AirVel[i] += vel; return; }
            bool dead = s == CreatureState.Corpse;
            if (dead) CorpseCount--;
            if (ClingTarget[i] >= 0) Targets.ReleaseSlot(ClingTarget[i], ClingSlot[i]);
            ClingTarget[i] = -1;
            ClingSlot[i] = -1;
            State[i] = CreatureState.Airborne;
            AirDead[i] = dead;
            AirVel[i] = vel;
            AirPeakY[i] = Pos[i].y;
            float sp = dead ? 200f : 420f;
            Spin[i] = new Vector3(Random.Range(-sp, sp), Random.Range(-sp, sp) * 0.5f, Random.Range(-sp, sp));
            Tumble[i] = Vector3.zero;
            AirborneCount++;
            Launched++;
        }

        private static readonly RaycastHit[] airHit = new RaycastHit[1];

        /// <summary>Ballistic flight for thrown and falling creatures, with a landing test against the ground.</summary>
        public static void StepAirborne(float dt)
        {
            Join();
            if (AirborneCount == 0 || dt <= 0f) return;
            Vector3 origin = Datum.originPosition;
            int mask = (1 << PhysicsLayers.Statics) | (1 << Terrain.WaterLayer);
            int count = 0;
            for (int i = 0; i < HighWater; i++)
            {
                if (State[i] != CreatureState.Airborne) continue;
                count++;
                if (WashUntil[i] > 0f)
                {
                    // Tumbling along in the flood, bobbing near where it was picked up, then gone.
                    Vector3 wv = AirVel[i];
                    wv.y *= 1f - 2f * dt;
                    AirVel[i] = wv;
                    Pos[i] += wv * dt;
                    Tumble[i] += Spin[i] * dt;
                    Phase[i] += 14f * dt;
                    if (Time.time >= WashUntil[i]) { WashUntil[i] = 0f; AirborneCount--; count--; Free(i); }
                    continue;
                }
                Vector3 v = AirVel[i];
                v.y -= 9.81f * dt;
                v *= 1f - 0.05f * dt; // a little air drag
                Vector3 from = Pos[i];
                Vector3 to = from + v * dt;
                AirVel[i] = v;
                Tumble[i] += Spin[i] * dt;
                Phase[i] += 14f * dt;
                if (to.y > AirPeakY[i]) AirPeakY[i] = to.y;
                // Landing: ray from the old position to just below the new one.
                Vector3 seg = to - from;
                seg.y -= 0.3f;
                float len = seg.magnitude;
                bool landed = false;
                float groundY = 0f;
                bool water = false;
                // Cheap skip: well above the last known ground and still rising or high up, no ray needed.
                bool needRay = to.y < GroundY[i] + 6f + Mathf.Max(0f, -v.y) * dt * 2f || v.y < -25f;
                if (needRay && len > 1e-3f && Physics.RaycastNonAlloc(from + origin + Vector3.up * 0.3f, seg / len, airHit, len + 0.3f, mask, QueryTriggerInteraction.Ignore) > 0)
                {
                    landed = true;
                    to = airHit[0].point - origin;
                    groundY = to.y;
                    water = airHit[0].collider != null && airHit[0].collider.gameObject.layer == Terrain.WaterLayer;
                }
                else if (Roads.DeckHeight(to, out float deckY) && from.y >= deckY - 0.5f && to.y <= deckY)
                {
                    // Bridge decks have gaps in their colliders: land on the deck line instead of falling through.
                    landed = true; to.y = deckY; groundY = deckY;
                }
                else if (to.y <= 0f) { landed = true; to.y = 0f; groundY = 0f; water = true; }
                else if (to.y < GroundY[i] - 400f) { landed = true; groundY = to.y; } // slipped through the ground: count it as a fatal fall
                Pos[i] = to;
                if (!landed) continue;

                float drop = AirPeakY[i] - groundY;
                float impact = -v.y;
                AirborneCount--;
                Tumble[i] = Vector3.zero;
                if (AirDead[i])
                {
                    State[i] = CreatureState.Corpse;
                    DeathTime[i] = Time.time;
                    CorpseCount++;
                    if (!water) BloomFx.GroundGoo(to + origin, Vector3.down * 3f, SizeScale * 0.4f);
                    continue;
                }
                if (!water && (drop > Settings.LethalFall.Value || impact > 16f))
                {
                    State[i] = CreatureState.Moving; // so Kill applies
                    BloomFx.GroundGoo(to + origin, Vector3.down * 5f, SizeScale * 0.6f);
                    KilledByFall++;
                    Kill(i, true);
                    continue;
                }
                State[i] = CreatureState.Moving;
                GroundY[i] = groundY;
                InWater[i] = water;
                Vel[i] = new Vector3(v.x, 0f, v.z) * 0.3f;
                Pred[i] = to;
            }
            AirborneCount = count == 0 ? 0 : AirborneCount;
        }

        public static void Kill(int i, bool leaveCorpse = true)
        {
            Join();
            if (!IsAlive(i)) return;
            if (ClingTarget[i] >= 0) Targets.ReleaseSlot(ClingTarget[i], ClingSlot[i]);
            ClingTarget[i] = -1;
            ClingSlot[i] = -1;
            AliveCount--;
            TotalKilled++;
            SwarmEvents.OnDeath(Pos[i], false);
            if (State[i] == CreatureState.Airborne)
            {
                if (leaveCorpse) { AirDead[i] = true; Creep.OnCorpse(Pos[i]); }
                else { AirborneCount--; Free(i); }
                return;
            }
            if (leaveCorpse)
            {
                State[i] = CreatureState.Corpse;
                DeathTime[i] = Time.time;
                Vel[i] = Vector3.zero;
                CorpseCount++;
                Creep.OnCorpse(Pos[i]);
            }
            else
            {
                Free(i);
            }
        }

        /// <summary>Removes a creature with no death, corpse or score (FrameGuard).</summary>
        public static void Retire(int i)
        {
            Join();
            if (State[i] != CreatureState.Moving) return;
            if (ClingTarget[i] >= 0) Targets.ReleaseSlot(ClingTarget[i], ClingSlot[i]);
            ClingTarget[i] = -1;
            ClingSlot[i] = -1;
            AliveCount--;
            Free(i);
        }

        private static void Free(int i)
        {
            if (State[i] == CreatureState.Corpse) CorpseCount--;
            State[i] = CreatureState.Free;
            PackId[i] = -1;
            freeStack[freeTop++] = i;
        }

        public static void ClearAll()
        {
            LivingBridges.Clear();
            CancelQueued();
            SwarmRenderer.WaitFill();
            Init();
            for (int i = 0; i < HighWater; i++)
            {
                if (State[i] != CreatureState.Free)
                {
                    if (ClingTarget[i] >= 0) Targets.ReleaseSlot(ClingTarget[i], ClingSlot[i]);
                    ClingTarget[i] = -1;
                    ClingSlot[i] = -1;
                    State[i] = CreatureState.Free;
                    PackId[i] = -1;
                }
            }
            freeTop = 0;
            for (int i = Capacity - 1; i >= 0; i--) freeStack[freeTop++] = i;
            HighWater = 0;
            AliveCount = 0;
            CorpseCount = 0;
            AirborneCount = 0;
            HasBounds = false;
            SpatialHash.Clear();
            Terrain.Reset();
        }

        public static void Shutdown()
        {
            CancelQueued();
            SwarmRenderer.WaitFill();
            Terrain.Dispose();
        }

        /// <summary>Damage from a bullet or claw. Returns true if the creature died.</summary>
        public static bool Damage(int i, float amount)
        {
            Join();
            if (!IsAlive(i) || amount <= 0f) return false;
            Hp[i] -= amount;
            if (Hp[i] <= 0f)
            {
                BloomFx.GroundGoo(Pos[i] + Datum.originPosition, Vector3.zero, Swarm.SizeScale * 0.6f);
                if (RecentDeaths.Count < 20000) RecentDeaths.Add(i);
                Kill(i);
                return true;
            }
            return false;
        }

        /// <summary>Corpses sink into the creep and are freed after a while.</summary>
        public static void UpdateCorpses()
        {
            Join();
            float now = Time.time;
            for (int i = 0; i < HighWater; i++)
            {
                if (State[i] == CreatureState.Airborne && AirDead[i] && Pos[i].y < -50f) { AirborneCount--; Free(i); continue; }
                if (State[i] == CreatureState.Corpse && now - DeathTime[i] > CorpseSeconds) Free(i);
            }
        }

        /// <summary>
        /// One crowd step: steer towards the desired velocity, then push overlapping
        /// spheres apart (position based, one layer deep, no stacking), then push
        /// creatures out of vehicle and building footprints.
        /// </summary>
        public static void Step(float dt)
        {
            if (dt <= 0f) return;
            Roads.Prepare(); // deck lookups below run on worker threads
            int passes = Mathf.Clamp(Settings.SolverPasses.Value, 1, 6);
            if (AliveCount > 30000 && passes > 2) passes = 2; // tens of thousands: two spacing passes (separate was the biggest step part)
            Targets.PrepareFootprints();
            StepCore(dt, Par.Frame, Time.time, HighWater, passes, SwarmRenderer.HasEmergeClip, null);
            ApplyFollowUps(HighWater);
        }

        // Background crowd step (cfg Performance/AsyncCrowdStep). The step for frame N starts at the end of
        // LateUpdate, after drawing, and runs on worker threads while the main thread renders. It is joined
        // at the start of the next frame, before any game or mod code reads creature positions. Effects and
        // falls it asks for are applied on the main thread at the usual point in the director tick.
        private static System.Threading.Tasks.Task stepTask;
        private static float pendingDt;
        private static bool pendingApply;
        private static int applyHw;
        private static System.Exception stepError;
        private static int stepErrors;
        private static readonly List<int> crushed = new List<int>(), crushedBy = new List<int>();
        private static int mainThread = -1;
        /// <summary>Smoothed ms of the background step, and ms the main thread waited for it.</summary>
        public static float AsyncStepMs, AsyncWaitMs;
        /// <summary>Longest wait of a step for a worker thread since the last PROFILE line, ms.</summary>
        public static float StartDelayMax;
        /// <summary>Written by the worker, logged by the main thread at the next join.</summary>
        public static string SlowStepNote;
        private static long lastSlowLog;
        public static bool AsyncActive => stepTask != null || pendingApply;

        /// <summary>Director tick, async mode: queue this frame's step and apply the last finished one.</summary>
        public static void StepQueued(float dt)
        {
            Join();
            if (pendingApply) { pendingApply = false; ApplyFollowUps(applyHw); }
            pendingDt = dt;
        }

        /// <summary>End of LateUpdate: start the queued step on worker threads.</summary>
        public static void Kick()
        {
            if (stepTask != null || pendingDt <= 0f) return;
            SwarmRenderer.WaitFill();
            mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            float dt = pendingDt;
            pendingDt = 0f;
            Roads.Prepare();
            int passes = Mathf.Clamp(Settings.SolverPasses.Value, 1, 6);
            if (AliveCount > 30000 && passes > 2) passes = 2;
            int frame = Par.Frame + 1; // drawn next frame: the renderer's StepFrame test compares against that frame
            float now = Time.time;
            int hw = HighWater;
            bool clip = SwarmRenderer.HasEmergeClip;
            applyHw = hw;
            Targets.PrepareFootprints();
            Terrain.CompleteJob();
            // The next frame's draw list is made in a task of its own that starts when the step ends. It only reads
            // creature data, so it may run on into the next frame; the renderer waits for it before drawing.
            System.Threading.Tasks.Task fill = SwarmRenderer.CaptureForBackground(Time.deltaTime) ? SwarmRenderer.NewFillTask() : null;
            crushed.Clear();
            long queued = Prof.Now;
            int gc0 = System.GC.CollectionCount(0);
            stepTask = System.Threading.Tasks.Task.Run(() =>
            {
                long t = Prof.Now, t1 = t, t2 = t, t3 = t;
                try
                {
                    Terrain.ApplyBackground(); t1 = Prof.Now;
                    try { Director.PackMovesBackground(); } catch (System.Exception ex) { stepError = ex; }
                    t2 = Prof.Now;
                    StepCore(dt, frame, now, hw, passes, clip, crushed); t3 = Prof.Now;
                    Terrain.BuildBackground();
                }
                catch (System.Exception ex) { stepError = ex; }
                if (fill != null) fill.Start();
                long te = Prof.Now;
                double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                AsyncStepMs = AsyncStepMs + ((float)((te - t) * f) - AsyncStepMs) * 0.05f;
                float startMs = (float)((t - queued) * f);
                if (startMs > StartDelayMax) StartDelayMax = startMs;
                // A step that takes this long is worth a line of its own (at most one every 5 s).
                if ((te - queued) * f > 100.0 && te - lastSlowLog > 5 * System.Diagnostics.Stopwatch.Frequency)
                {
                    lastSlowLog = te;
                    System.Threading.ThreadPool.GetMaxThreads(out int mx, out _);
                    System.Threading.ThreadPool.GetAvailableThreads(out int av, out _);
                    SlowStepNote = $"SLOW STEP {(te - queued) * f:0} ms: start {startMs:0.0} ground {(t1 - t) * f:0.0} packs {(t2 - t1) * f:0.0} step {(t3 - t2) * f:0.0} tiles {(te - t3) * f:0.0} alive {AliveCount} collections {System.GC.CollectionCount(0) - gc0} poolBusy {mx - av}";
                }
            });
        }

        /// <summary>Waits for a running background step. Safe to call any number of times.</summary>
        public static void Join()
        {
            System.Threading.Tasks.Task t = stepTask;
            if (t == null) return;
            if (System.Threading.Thread.CurrentThread.ManagedThreadId != mainThread) return; // only the main thread waits
            long w = Prof.Now;
            try { t.Wait(); } catch (System.Exception ex) { stepError = ex; }
            stepTask = null;
            pendingApply = true;
            if (SlowStepNote != null) { SwarmPlugin.Log.LogInfo(SlowStepNote); SlowStepNote = null; }
            Terrain.ApplyDeferred();
            Terrain.ScheduleBuilt();
            AsyncWaitMs = Mathf.Lerp(AsyncWaitMs, (Prof.Now - w) * 1000f / System.Diagnostics.Stopwatch.Frequency, 0.05f);
            if (stepError != null)
            {
                // First three in full, then a count now and then: an error every frame trips other mods' error-flood banners.
                stepErrors++;
                if (stepErrors <= 3) SwarmPlugin.Log.LogError("Background crowd step: " + stepError);
                else if ((stepErrors & 1023) == 0) SwarmPlugin.Log.LogWarning($"Background crowd step: {stepErrors} errors so far");
                stepError = null;
            }
        }

        /// <summary>Drops a queued step without applying it (mission end, clear).</summary>
        public static void CancelQueued()
        {
            Join();
            pendingApply = false;
            pendingDt = 0f;
        }

        /// <summary>
        /// The crowd step itself. Runs on any thread: no Unity calls, all inputs passed in.
        /// </summary>
        private static void StepCore(float dt, int frame, float now, int hw, int passes, bool emergeClip, List<int> crushedOut)
        {
            float r = Swarm.Radius;
            float minDist = 2f * r;
            long t0 = Prof.Now;

            // Steer. Far creatures only take every FarStride-th frame, with a longer step.
            Par.For(hw, 2048, (a, b) =>
            {
                for (int i = a; i < b; i++)
                {
                    switch (State[i])
                    {
                        case CreatureState.Moving:
                        {
                            float sd = dt;
                            if (Far[i])
                            {
                                if (((i + frame) & (FarStride - 1)) != 0) { StepDt[i] = 0f; Pred[i] = Pos[i]; continue; }
                                sd = Mathf.Min(dt * FarStride, 0.25f);
                            }
                            StepDt[i] = sd;
                            float accel = Mathf.Clamp01(4f * sd);
                            Vector3 v = Vel[i];
                            Vector3 d = Desired[i];
                            v.x += (d.x - v.x) * accel;
                            v.z += (d.z - v.z) * accel;
                            Vel[i] = v;
                            Pred[i] = new Vector3(Pos[i].x + v.x * sd, Pos[i].y, Pos[i].z + v.z * sd);
                            break;
                        }
                        case CreatureState.Clinging:
                            StepDt[i] = dt;
                            Pred[i] = ClingPos[i];
                            break;
                        default:
                            StepDt[i] = 0f;
                            break;
                    }
                }
            });

            StepParts[0] += Prof.Now - t0; t0 = Prof.Now;
            SpatialHash.Build(Pred, minDist);
            SpatialHash.SortByCell();
            StepParts[1] += Prof.Now - t0; t0 = Prof.Now;
            for (int p = 0; p < passes; p++) SpatialHash.Separate(Pred, minDist);
            // Vehicle and building footprints once, last, so nothing ends inside a hull.
            StepParts[2] += Prof.Now - t0; t0 = Prof.Now;
            Targets.PushOutOfFootprints(Pred, r, crushedOut, crushedOut != null ? crushedBy : null);
            StepParts[3] += Prof.Now - t0; t0 = Prof.Now;

            Par.For(hw, 2048, (a, b) =>
            {
                for (int i = a; i < b; i++) act[i] = 0;
                for (int i = a; i < b; i++)
                {
                    CreatureState s = State[i];
                    if (s != CreatureState.Moving && s != CreatureState.Clinging) continue;
                    float sd = StepDt[i];
                    if (sd <= 0f) continue;
                    StepFrame[i] = frame;
                    float invDt = 1f / sd;

                    Vector3 np = Pred[i];
                    // Smooth the solver's push-back so creatures packed into a jam settle instead of
                    // shaking back and forth every frame.
                    if (s == CreatureState.Moving)
                    {
                        Vector3 step = np - Pos[i];
                        Vector3 prevStep = Vel[i] * sd;
                        Vector3 smooth = Vector3.Lerp(prevStep, step, 0.35f);
                        if (Vector3.Dot(step, prevStep) < 0f) smooth *= 0.5f; // direction flip = jitter
                        np = new Vector3(Pos[i].x + smooth.x, np.y, Pos[i].z + smooth.z);
                    }
                    Vector3 nv = (np - Pos[i]) * invDt;
                    nv.y = 0f;
                    float cap = MaxSpeed[i] * Boost[i] * 1.6f;
                    if (s == CreatureState.Moving && nv.sqrMagnitude > cap * cap) nv = nv.normalized * cap;
                    if (s == CreatureState.Moving) Vel[i] = nv;

                    // Running out of a warren tunnel: follow it, ignoring the pack until outside.
                    if (s == CreatureState.Moving && TunnelStart[i] >= 0f)
                    {
                        float t01 = Tunnel01(i, now);
                        if (t01 < 1f)
                        {
                            Vector3 ta = TunnelA[i], tb = TunnelB[i];
                            Pos[i] = t01 < 0f ? ta : Vector3.Lerp(ta, tb, t01);
                            if (t01 >= 0.98f) GroundY[i] = tb.y;
                            Pred[i] = Pos[i];
                            Vector3 d = tb - ta;
                            Yaw[i] = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                            Vel[i] = t01 < 0f ? Vector3.zero : new Vector3(d.x, 0f, d.z) / TunnelSecs[i];
                            Phase[i] += (t01 < 0f ? 0f : 9f) * sd;
                            if (t01 > 0.85f && ((i + frame) & 7) == 0) act[i] = 1;
                            continue;
                        }
                        GroundY[i] = TunnelB[i].y;
                        Terrain.MarkFresh(i);
                    }

                    // Still digging out: hold position and rise out of the ground.
                    if (s == CreatureState.Moving && EmergeStart[i] >= 0f)
                    {
                        float e01 = Emerge01(i, now);
                        if (e01 < 1f)
                        {
                            float gy0 = InWater[i] ? GroundY[i] - WaterSink : GroundY[i];
                            Pos[i] = new Vector3(Pos[i].x, emergeClip ? gy0 : gy0 - BodyHeight * 2.2f * (1f - e01), Pos[i].z);
                            Pred[i] = Pos[i];
                            Vel[i] = Vector3.zero;
                            Phase[i] += 6f * sd;
                            if (((i + frame) & 15) == 0) act[i] = 2;
                            continue;
                        }
                    }

                    // On a bridge deck, stay inside the deck's lanes instead of spilling over the edge.
                    // Every frame, and the push into the edge is dropped so creatures slide along it: clamping one frame
                    // in four let them step out and snap back, a glitchy diagonal shuffle along the side wall (Nick 12-28 22:39).
                    if (s == CreatureState.Moving && Roads.ClampToDeck(ref np, Pos[i].y, DeckHalfWidth, out Vector3 deckDir))
                    {
                        Pred[i] = np;
                        if (deckDir != Vector3.zero) { float dotA = nv.x * deckDir.x + nv.z * deckDir.z; nv = new Vector3(deckDir.x * dotA, nv.y, deckDir.z * dotA); Vel[i] = nv; }
                    }

                    // Height follows the terrain samples, smoothed.
                    float gy = InWater[i] ? GroundY[i] - WaterSink + PaddleBob * Mathf.Sin(Phase[i] * 0.5f) : GroundY[i];
                    if (s == CreatureState.Moving && gy < Pos[i].y - 4f && !InWater[i] && Roads.NearDeck(Pos[i]))
                    {
                        // Pushed to a deck edge by the crowd: stay on the deck. Only blasts throw creatures off.
                        // Keep walking along the deck rather than stopping dead at the edge.
                        Vector3 keep = new Vector3(np.x, Pos[i].y, np.z);
                        Roads.ClampToDeck(ref keep, Pos[i].y, DeckHalfWidth - 1f, out Vector3 dd);
                        Pos[i] = keep; Pred[i] = keep;
                        Vel[i] = dd != Vector3.zero ? dd * (nv.x * dd.x + nv.z * dd.z) : Vel[i] * 0.3f;
                        continue;
                    }
                    if (s == CreatureState.Moving && gy < Pos[i].y - 4f && !InWater[i])
                    {
                        // Ground fell away (stepped off a ledge, deck edge or cliff): fall instead of snapping down.
                        Pos[i] = new Vector3(np.x, Pos[i].y, np.z);
                        act[i] = 3;
                        actVel[i] = new Vector3(nv.x, 1.5f, nv.z);
                        continue;
                    }
                    np.y = Mathf.Lerp(Pos[i].y, gy, Mathf.Clamp01(10f * sd));
                    if (np.y - gy < -8f) np.y = gy;
                    Pos[i] = np;

                    float speed = Mathf.Sqrt(nv.x * nv.x + nv.z * nv.z);
                    if (s == CreatureState.Moving && speed > 1.5f)
                    {
                        float targetYaw = Mathf.Atan2(nv.x, nv.z) * Mathf.Rad2Deg;
                        if (StrafeUntil[i] > now) { Vector3 lk = StrafeLook[i] - np; targetYaw = Mathf.Atan2(lk.x, lk.z) * Mathf.Rad2Deg; }
                        Yaw[i] = Mathf.MoveTowardsAngle(Yaw[i], targetYaw, 360f * sd);
                    }
                    // In water the legs keep paddling even when the creature drifts slowly (Nick 12-28 20:13).
                    Phase[i] += (s == CreatureState.Clinging ? 9f : Mathf.Max(InWater[i] ? 7f : 0f, (speed > 1f ? speed : 0f) * 1.9f / SizeScale)) * sd;
                }
            });

            StepParts[4] += Prof.Now - t0; t0 = Prof.Now;
            // Swarm bounds. Creatures about to fall (act 3) are left out; they leave the crowd.
            bool any = false;
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < hw; i++)
            {
                CreatureState s = State[i];
                if (s != CreatureState.Moving && s != CreatureState.Clinging) continue;
                if (act[i] == 3) continue;
                Vector3 q = Pos[i];
                if (q.x < mn.x) mn.x = q.x;
                if (q.y < mn.y) mn.y = q.y;
                if (q.z < mn.z) mn.z = q.z;
                if (q.x > mx.x) mx.x = q.x;
                if (q.y > mx.y) mx.y = q.y;
                if (q.z > mx.z) mx.z = q.z;
                any = true;
            }

            HasBounds = any;
            if (any)
            {
                BoundsMin = mn - new Vector3(2f, 2f, 2f);
                BoundsMax = mx + new Vector3(2f, 3f, 2f);
            }

            StepParts[5] += Prof.Now - t0; t0 = Prof.Now;
            // Final positions go into the hash used by bullets and blasts.
            SpatialHash.Build(Pos, minDist);
            StepParts[6] += Prof.Now - t0;
        }

        /// <summary>Main-thread follow-ups the step asked for: dust and falls.</summary>
        private static void ApplyFollowUps(int hw)
        {
            for (int c = 0; c < crushed.Count; c++)
            {
                int i = crushed[c];
                if (State[i] != CreatureState.Moving) continue;
                if (c < crushedBy.Count) Targets.CrushSlow(crushedBy[c]);
                KilledByCrush++;
                BloomFx.GroundGoo(Pos[i] + Datum.originPosition, Vector3.zero, Swarm.SizeScale * 0.6f);
                Kill(i);
            }
            crushed.Clear(); crushedBy.Clear();
            if (hw > HighWater) hw = HighWater;
            for (int i = 0; i < hw; i++)
            {
                byte ac = act[i];
                if (ac == 0) continue;
                act[i] = 0;
                CreatureState s = State[i];
                if (s != CreatureState.Moving && s != CreatureState.Clinging) continue;
                if (ac == 1) BloomFx.Dust(Pos[i], Vector3.up * 4f);
                else if (ac == 2) BloomFx.Dust(Pos[i] + Vector3.up * BodyHeight, Vector3.up * 3f);
                else if (ac == 3) Launch(i, actVel[i]);
            }
        }

        /// <summary>Timer ticks per part of Step: steer, hash, separate, footprints, move, follow-ups, hash again.</summary>
        public static readonly long[] StepParts = new long[7];

        /// <summary>
        /// First living creature hit by a segment (global coordinates), or -1.
        /// </summary>
        public static int RaycastSegment(Vector3 start, Vector3 delta, out float hitT)
        {
            Join();
            hitT = 1f;
            if (!HasBounds) return -1;
            Vector3 end = start + delta;
            // Quick reject against the swarm bounding box.
            if (Mathf.Max(start.y, end.y) < BoundsMin.y || Mathf.Min(start.y, end.y) > BoundsMax.y) return -1;
            if (Mathf.Max(start.x, end.x) < BoundsMin.x || Mathf.Min(start.x, end.x) > BoundsMax.x) return -1;
            if (Mathf.Max(start.z, end.z) < BoundsMin.z || Mathf.Min(start.z, end.z) > BoundsMax.z) return -1;
            return SpatialHash.Raycast(start, delta, HitRadius, BodyHeight, out hitT);
        }
    }
}
