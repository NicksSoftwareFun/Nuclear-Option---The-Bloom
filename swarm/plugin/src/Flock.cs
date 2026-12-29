using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace TheBloom.Swarm
{
    internal sealed class Flock
    {
        public int Id;
        public readonly List<int> Members = new List<int>();
        public Aircraft Carrier;
        public Vector3 Anchor;      // global
        public Vector3 AnchorVel;
        public float Heading;
        public float OrbitSign = 1f;
        public float Born;
        public Vector3 Center;
        public float Radius;
        public List<Rigidbody> Bodies;
        public float NextHide;
        public Unit AirTarget;
        public Unit Guard;          // a reef this flock stays over (swarmguard); null = roams like any flock
        public float NextAirScan, NextDive;
        public float NextSplitCheck;
    }

    /// <summary>
    /// Flocks of small flyers. Each flock flies around an anchor that carries a
    /// hidden stock aircraft (the carrier) so air defences can detect and lock it.
    /// Guns are then re-aimed at single flyers (see AimPatch), and every flyer can
    /// be hit by bullets and blasts on its own.
    /// </summary>
    internal static class Flocks
    {
        public const int Capacity = 8192;
        public const float HitRadius = 2.5f;   // bounding reach for flock spheres

        public static readonly Vector3[] Pos = new Vector3[Capacity];
        public static readonly Vector3[] Vel = new Vector3[Capacity];
        public static readonly Vector3[] Offset = new Vector3[Capacity];
        public static readonly float[] Hp = new float[Capacity];
        public static readonly float[] Phase = new float[Capacity];
        public static readonly float[] Bank = new float[Capacity];
        public static readonly int[] FlockId = new int[Capacity];
        public static readonly bool[] Alive = new bool[Capacity];
        // Attack runs: a member leaves the flock, dives at a unit, then splats on it (aircraft)
        // or bites and climbs back (ground).
        public static readonly bool[] Diving = new bool[Capacity];
        public static readonly Unit[] DiveUnit = new Unit[Capacity];
        public static readonly float[] DiveUntil = new float[Capacity];
        public static readonly bool[] Climbing = new bool[Capacity];
        public static int AirStrikes, GroundBites;
        public static int HighWater;
        public static int AliveCount;
        public static int Killed;

        public static readonly List<Flock> All = new List<Flock>();
        public static readonly Dictionary<Unit, Flock> ByCarrier = new Dictionary<Unit, Flock>();
        private static readonly Stack<int> free = new Stack<int>();
        private static int nextId = 1;
        private static bool init;

        // Debris from flyers that splat in the air.
        public const int DebrisCap = 2048;
        public static readonly Vector3[] DPos = new Vector3[DebrisCap];
        public static readonly Vector3[] DVel = new Vector3[DebrisCap];
        public static readonly Vector3[] DSpin = new Vector3[DebrisCap];
        public static readonly Vector3[] DRot = new Vector3[DebrisCap];
        public static readonly float[] DLife = new float[DebrisCap];
        public static readonly float[] DSize = new float[DebrisCap];
        public static readonly bool[] DGlow = new bool[DebrisCap];
        public static int DebrisCount;

        private static void Init()
        {
            if (init) return;
            init = true;
            for (int i = Capacity - 1; i >= 0; i--) free.Push(i);
        }

        public static string Name(FactionHQ hq) => hq != null && hq.faction != null ? hq.faction.factionName : "none";

        public static FactionHQ BloomHQ()
        {
            if (Targets.ThirdHQ != null && Targets.ThreeWay) return Targets.ThirdHQ;
            FactionHQ target = Targets.TargetHQ;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                if (hq != null && hq != target) return hq;
            return null;
        }

        public const float GuardRange = 7000f;

        public static Flock Spawn(Vector3 center, int count)
        {
            Init();
            float now = Time.time;
            var f = new Flock { Id = nextId++, Anchor = center, Born = now, OrbitSign = Random.value < 0.5f ? -1f : 1f };
            int ti = Targets.Nearest(center, 1e7f, null);
            Vector3 dir = ti >= 0 ? Targets.Entries[ti].Pos - center : Vector3.forward;
            dir.y = 0f;
            f.Heading = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            float spacing = Settings.FlockSpacing.Value;
            float r = spacing * Mathf.Pow(count, 1f / 3f) * 0.75f;
            for (int k = 0; k < count && free.Count > 0; k++)
            {
                int i = free.Pop();
                if (i >= HighWater) HighWater = i + 1;
                Vector3 o = Random.insideUnitSphere;
                o = new Vector3(o.x * r * 1.3f, o.y * r * 0.45f, o.z * r);
                Offset[i] = o;
                Pos[i] = center + Quaternion.Euler(0f, f.Heading, 0f) * o;
                Vel[i] = Quaternion.Euler(0f, f.Heading, 0f) * Vector3.forward * Settings.FlockSpeed.Value;
                if (Nests.LiftOut(center, out Vector3 hp, out Vector3 hv))
                {
                    Pos[i] = hp;
                    Vel[i] = hv;
                    if ((k & 3) == 0) BloomFx.Dust(hp, Vector3.up * 10f);
                }
                else if (Settings.BurrowSpawn.Value && GroundBelow(Pos[i], out float gy) && Pos[i].y - gy < 400f)
                {
                    // Skates burst up out of the ground and climb to the flock instead of popping in mid-air.
                    Pos[i] = new Vector3(Pos[i].x + Random.Range(-15f, 15f), gy - 1f, Pos[i].z + Random.Range(-15f, 15f));
                    Vel[i] = Vel[i] * 0.3f + Vector3.up * Random.Range(22f, 34f);
                    if ((k & 1) == 0) BloomFx.Dust(Pos[i], Vector3.up * 10f);
                }
                Hp[i] = Settings.FlyerHitPoints.Value;
                Phase[i] = Random.value * 24f;
                Bank[i] = 0f;
                FlockId[i] = f.Id;
                Alive[i] = true;
                AliveCount++;
                f.Members.Add(i);
            }
            f.Carrier = SpawnCarrier(f);
            All.Add(f);
            BloomLog.Add($"Flock {f.Id}: {f.Members.Count} Skates" + (f.Carrier != null ? "" : " (no carrier: air defence cannot lock it)"), true);
            return f;
        }

        private static bool GroundBelow(Vector3 g, out float y)
        {
            Vector3 o = Datum.originPosition;
            if (Physics.Raycast(new Vector3(g.x + o.x, g.y + o.y + 50f, g.z + o.z), Vector3.down, out RaycastHit h, 2000f, (1 << PhysicsLayers.Statics) | (1 << Terrain.WaterLayer), QueryTriggerInteraction.Ignore))
            { y = Mathf.Max(0f, h.point.y - o.y); return true; }
            y = 0f;
            return false;
        }

        private static Aircraft SpawnCarrier(Flock f)
        {
            try
            {
                UnitDefinition def = Settings.PreferBloomCarriers.Value ? Carriers.FindByKey("Bloom_FlockCarrier") : null;
                if (def == null) def = FindCarrierDefinition(Settings.CarrierAircraft.Value);
                if (def == null || def.unitPrefab == null)
                {
                    BloomLog.Add($"Carrier aircraft {Settings.CarrierAircraft.Value} not found");
                    return null;
                }
                FactionHQ hq = BloomHQ();
                if (hq == null) { BloomLog.Add("No faction left over to own the flock"); return null; }
                Spawner sp = NetworkSceneSingleton<Spawner>.i;
                Aircraft a = sp.SpawnAircraft(null, def.unitPrefab, new Loadout(), 1f, default(LiveryKey),
                    new GlobalPosition(f.Anchor), Quaternion.Euler(0f, f.Heading, 0f), Vector3.zero, null, hq,
                    "Bloom Flock " + f.Id, 0.5f, 0.5f);
                if (a == null) return null;
                SwarmPlugin.Log.LogInfo($"Flock {f.Id} carrier {def.jsonKey} owned by {Name(hq)}, attacking {Name(Targets.TargetHQ)}");
                ByCarrier[a] = f;
                Carriers.Register(a);
                f.Bodies = new List<Rigidbody>();
                Carriers.Hide(a, f.Bodies);
                return a;
            }
            catch (System.Exception ex)
            {
                SwarmPlugin.Log.LogError("Carrier spawn failed: " + ex);
                return null;
            }
        }

        private static UnitDefinition FindCarrierDefinition(string key)
        {
            if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition d) && d != null) return d;
            var list = Encyclopedia.i != null ? Encyclopedia.i.aircraft : null;
            if (list == null) return null;
            AircraftDefinition lightest = null;
            foreach (AircraftDefinition a in list)
            {
                if (a == null || a.unitPrefab == null) continue;
                if (a.jsonKey == key || a.name == key || (a.unitName != null && a.unitName.Contains(key))) return a;
                if (a.mass > 100f && (lightest == null || a.mass < lightest.mass)) lightest = a;
            }
            return lightest;
        }

        public static void Clear()
        {
            foreach (Flock f in All) DestroyCarrier(f);
            All.Clear();
            ByCarrier.Clear();
            for (int i = 0; i < HighWater; i++) Alive[i] = false;
            free.Clear();
            for (int i = Capacity - 1; i >= 0; i--) free.Push(i);
            init = true;
            HighWater = 0;
            AliveCount = 0;
            DebrisCount = 0;
            AimPatch.Clear(); GuidedAim.Clear(); KillCredit.Clear(); HudOutlines.Clear(); SwarmShock.Clear();
            BloomFx.Clear();
        }

        /// <summary>The whole flock goes back into the hive with no kills (hivemind). Returns the Skates removed.</summary>
        public static int Absorb(Flock f)
        {
            int n = 0;
            foreach (int i in f.Members)
            {
                if (!Alive[i] || FlockId[i] != f.Id) continue;
                Alive[i] = false;
                AliveCount--;
                free.Push(i);
                n++;
            }
            f.Members.Clear(); // the next tick drops the flock and its carrier
            return n;
        }

        private static void DestroyCarrier(Flock f)
        {
            if (f.Carrier == null) return;
            ByCarrier.Remove(f.Carrier);
            Carriers.Destroy(f.Carrier);
            f.Carrier = null;
        }

        public static bool Damage(int i, float amount, Vector3 hitVel)
        {
            if (!Alive[i] || amount <= 0f) return false;
            Hp[i] -= amount;
            if (Hp[i] > 0f) return false;
            Splat(i, hitVel);
            return true;
        }

        /// <summary>Small flyers burst in the air: the body is gone and chunks fall.</summary>
        private static void Splat(int i, Vector3 hitVel)
        {
            SwarmEvents.OnFlockSplat(Pos[i]);
            Alive[i] = false;
            AliveCount--;
            Killed++;
            free.Push(i);
            Vector3 push = hitVel.sqrMagnitude > 1f ? hitVel.normalized * 6f : Vector3.zero;
            BloomFx.Goo(Pos[i] + Datum.originPosition, Vel[i], push);
            for (int k = 0; k < 4 && DebrisCount < DebrisCap; k++)
            {
                int d = DebrisCount++;
                DPos[d] = Pos[i] + Random.insideUnitSphere * 0.8f;
                DVel[d] = Vel[i] * 0.6f + push + Random.insideUnitSphere * 11f;
                DSpin[d] = Random.insideUnitSphere * 720f;
                DRot[d] = Random.insideUnitSphere * 180f;
                DLife[d] = 2.5f + Random.value * 2f;
                DSize[d] = k < 1 ? 0.8f : 0.4f + Random.value * 0.5f;
                DGlow[d] = k == 1;
            }
        }

        public static void Tick(float dt)
        {
            if (dt <= 0f) return;
            float now = Time.time;
            for (int n = All.Count - 1; n >= 0; n--)
            {
                Flock f = All[n];
                f.Members.RemoveAll(i => !Alive[i] || FlockId[i] != f.Id);
                if (f.Members.Count == 0)
                {
                    DestroyCarrier(f);
                    All.RemoveAt(n);
                    BloomLog.Add($"Flock {f.Id} destroyed");
                    continue;
                }
                ScanAir(f, now);
                FlyAnchor(f, dt, now);
                LaunchDives(f, now);
                FlyMembers(f, dt, now);
                MoveCarrier(f, now);
                if (now >= f.NextSplitCheck) { f.NextSplitCheck = now + 2f; TrySplit(f, now); }
            }
            UpdateDebris(dt);
        }

        private static readonly List<int> partA = new List<int>(), partB = new List<int>(), cruising = new List<int>();

        /// <summary>
        /// A flock spread too wide (dives scatter it, stragglers fall behind) splits in two, so its HUD frame does not
        /// fill the view (Nick 12-29 03:07). The far half becomes a new flock with its own carrier. Split flocks may
        /// go over the flock cap: an edge case.
        /// </summary>
        private static void TrySplit(Flock f, float now)
        {
            float limit = Settings.FlockSplitDistance != null ? Settings.FlockSplitDistance.Value : 350f;
            if (limit <= 0f || f.Radius < limit || f.Members.Count < 12 || now - f.Born < 10f) return;
            // Skates mid-dive are meant to be spread out and stay with their flock; only the rest count.
            List<int> m = cruising; m.Clear();
            Vector3 cs = Vector3.zero;
            foreach (int i in f.Members) if (!Diving[i]) { m.Add(i); cs += Pos[i]; }
            if (m.Count < 12) return;
            Vector3 centre = cs / m.Count;
            float spread = 0f;
            foreach (int i in m) spread = Mathf.Max(spread, (Pos[i] - centre).sqrMagnitude);
            if (Mathf.Sqrt(spread) < limit) return;
            // Two groups along the widest spread: seed with the member furthest from the centre and the one furthest
            // from that, then a few rounds of nearest-seed assignment.
            int s0 = m[0]; float d0 = -1f;
            foreach (int i in m) { float d = (Pos[i] - centre).sqrMagnitude; if (d > d0) { d0 = d; s0 = i; } }
            int s1 = m[0]; float d1 = -1f;
            foreach (int i in m) { float d = (Pos[i] - Pos[s0]).sqrMagnitude; if (d > d1) { d1 = d; s1 = i; } }
            Vector3 c0 = Pos[s0], c1 = Pos[s1];
            for (int it = 0; it < 4; it++)
            {
                partA.Clear(); partB.Clear();
                Vector3 sa = Vector3.zero, sb = Vector3.zero;
                foreach (int i in m)
                {
                    if ((Pos[i] - c0).sqrMagnitude <= (Pos[i] - c1).sqrMagnitude) { partA.Add(i); sa += Pos[i]; }
                    else { partB.Add(i); sb += Pos[i]; }
                }
                if (partA.Count == 0 || partB.Count == 0) return;
                c0 = sa / partA.Count; c1 = sb / partB.Count;
            }
            if (partA.Count < 6 || partB.Count < 6) return;
            // The half nearer the anchor stays; the other half leaves.
            bool aStays = (c0 - f.Anchor).sqrMagnitude <= (c1 - f.Anchor).sqrMagnitude;
            List<int> leave = aStays ? partB : partA;
            Vector3 lc = aStays ? c1 : c0;
            var nf = new Flock
            {
                Id = nextId++, Anchor = lc, AnchorVel = f.AnchorVel, Heading = f.Heading, Born = now,
                OrbitSign = -f.OrbitSign, Guard = f.Guard, AirTarget = f.AirTarget, NextSplitCheck = now + 10f
            };
            Quaternion inv = Quaternion.Inverse(Quaternion.Euler(0f, nf.Heading, 0f));
            float spacing = Settings.FlockSpacing.Value;
            float r = spacing * Mathf.Pow(leave.Count, 1f / 3f) * 0.75f;
            foreach (int i in leave)
            {
                FlockId[i] = nf.Id;
                nf.Members.Add(i);
                // A fresh formation slot near where the Skate is now, inside the normal flock size.
                Vector3 o = inv * (Pos[i] - lc);
                o = new Vector3(Mathf.Clamp(o.x, -r * 1.3f, r * 1.3f), Mathf.Clamp(o.y, -r * 0.45f, r * 0.45f), Mathf.Clamp(o.z, -r, r));
                Offset[i] = o;
            }
            f.Members.RemoveAll(i => FlockId[i] != f.Id);
            nf.Center = lc;
            nf.Carrier = SpawnCarrier(nf);
            All.Add(nf);
            f.NextSplitCheck = now + 10f;
            BloomLog.Add($"Flock {f.Id} spread to {Mathf.Sqrt(spread):0} m: split, {nf.Members.Count} Skates form flock {nf.Id}", true);
        }

        private static float GroundY(Vector3 g)
        {
            Vector3 o = Datum.originPosition;
            if (Physics.Raycast(new Vector3(g.x + o.x, 9000f, g.z + o.z), Vector3.down, out RaycastHit h, 12000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore))
                return Mathf.Max(h.point.y - o.y, 0f);
            return 0f;
        }

        private static void FlyAnchor(Flock f, float dt, float now)
        {
            float speed = Settings.FlockSpeed.Value * Hivemind.SpeedFactor;
            if (f.AirTarget != null)
            {
                // Chase the aircraft: head for it and match its height.
                Vector3 tp = f.AirTarget.transform.position - Datum.originPosition;
                Vector3 to = tp - f.Anchor;
                Vector3 flat = new Vector3(to.x, 0f, to.z);
                f.Heading = Mathf.MoveTowardsAngle(f.Heading, Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg, 30f * dt);
                Vector3 fw = Quaternion.Euler(0f, f.Heading, 0f) * Vector3.forward;
                float floor = GroundY(f.Anchor) + 25f;
                float vyc = Mathf.Clamp((Mathf.Max(tp.y, floor) - f.Anchor.y) * 0.5f, -20f, 20f);
                f.AnchorVel = fw * speed * 1.4f + Vector3.up * vyc;
                f.Anchor += f.AnchorVel * dt;
                return;
            }
            bool guarding = f.Guard != null && !f.Guard.disabled;
            int ti = guarding ? -1 : Targets.Nearest(f.Anchor, 1e7f, null);
            float desiredHeading = f.Heading;
            float agl = Settings.FlockAltitude.Value;
            if (ti >= 0 || guarding)
            {
                // A guard flock circles its reef instead of heading for the nearest defenders.
                Vector3 to = (guarding ? f.Guard.transform.position - Datum.originPosition : Targets.Entries[ti].Pos) - f.Anchor;
                to.y = 0f;
                float d = to.magnitude;
                float orbitR = Settings.FlockOrbitRadius.Value;
                Vector3 dir;
                if (d > orbitR * 1.6f) dir = to / Mathf.Max(d, 1f);
                else
                {
                    // Circle the target, pulling in or out towards the orbit radius.
                    Vector3 radial = -to / Mathf.Max(d, 1f);
                    Vector3 tangent = new Vector3(-radial.z, 0f, radial.x) * f.OrbitSign;
                    dir = (tangent + radial * Mathf.Clamp((orbitR - d) / orbitR, -0.8f, 0.8f) * 1.5f).normalized;
                    agl = agl * 0.7f + Mathf.Sin(now * 0.15f + f.Id) * agl * 0.25f;
                }
                desiredHeading = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            }
            f.Heading = Mathf.MoveTowardsAngle(f.Heading, desiredHeading, 14f * dt);
            float ground = GroundY(f.Anchor);
            float vy = Mathf.Clamp((ground + agl - f.Anchor.y) * 0.4f, -12f, 12f);
            Vector3 fwd = Quaternion.Euler(0f, f.Heading, 0f) * Vector3.forward;
            f.AnchorVel = fwd * speed + Vector3.up * vy;
            f.Anchor += f.AnchorVel * dt;
        }

        private static void FlyMembers(Flock f, float dt, float now)
        {
            Quaternion rot = Quaternion.Euler(0f, f.Heading, 0f);
            float maxSpeed = Settings.FlockSpeed.Value * 1.7f * Hivemind.SpeedFactor;
            List<int> m = f.Members;
            Vector3 sum = Vector3.zero;
            for (int k = 0; k < m.Count; k++)
            {
                int i = m[k];
                if (Diving[i]) { DiveStep(f, i, dt, now); sum += Pos[i]; continue; }
                float s = i * 0.37f;
                Vector3 wander = new Vector3(Mathf.Sin(now * 0.31f + s), Mathf.Sin(now * 0.43f + s * 2f) * 0.5f, Mathf.Sin(now * 0.27f + s * 3f)) * 6f;
                Vector3 goal = f.Anchor + rot * Offset[i] + wander;
                Vector3 acc = (goal - Pos[i]) * 0.6f + (f.AnchorVel - Vel[i]) * 1.2f;
                // Keep clear of neighbours.
                // Neighbours by list position only (formation slots are laid out in order): the full all-pairs
                // check grew as the square of the flock size.
                int q0 = Mathf.Max(0, k - 10), q1 = Mathf.Min(m.Count, k + 11);
                for (int q = q0; q < q1; q++)
                {
                    int j = m[q];
                    if (j == i) continue;
                    Vector3 d = Pos[i] - Pos[j];
                    float d2 = d.sqrMagnitude;
                    if (d2 < 36f && d2 > 1e-4f) acc += d * (12f / d2);
                }
                Vector3 old = Vel[i];
                Vector3 v = old + Vector3.ClampMagnitude(acc, 25f) * dt;
                if (v.sqrMagnitude > maxSpeed * maxSpeed) v = v.normalized * maxSpeed;
                Vel[i] = v;
                Pos[i] += v * dt;
                Vector3 right = Vector3.Cross(Vector3.up, v).normalized;
                float lateral = Vector3.Dot((v - old) / dt, right);
                Bank[i] = Mathf.Lerp(Bank[i], Mathf.Clamp(-lateral * 4f, -55f, 55f), Mathf.Clamp01(3f * dt));
                Phase[i] += dt * 30f * (v.y > 6f ? 1.4f : 1f);
                sum += Pos[i];
            }
            f.Center = sum / m.Count;
            float r2 = 0f;
            for (int k = 0; k < m.Count; k++) r2 = Mathf.Max(r2, (Pos[m[k]] - f.Center).sqrMagnitude);
            f.Radius = Mathf.Sqrt(r2) + HitRadius;
        }

        /// <summary>Enemy aircraft and helicopters in the air, below the breathable ceiling, near the flock.</summary>
        private static void ScanAir(Flock f, float now)
        {
            if (now < f.NextAirScan) return;
            f.NextAirScan = now + 1.5f;
            if (f.AirTarget != null && (f.AirTarget.disabled || !Airborne(f.AirTarget))) f.AirTarget = null;
            float range = Settings.FlockAirRange.Value;
            float best = range * range;
            Unit pick = f.AirTarget;
            if (pick != null) best = Mathf.Min(best, ((pick.transform.position - Datum.originPosition) - f.Center).sqrMagnitude * 0.7f);
            FactionHQ bloom = BloomHQ();
            bool guarding = f.Guard != null && !f.Guard.disabled;
            Vector3 gp = guarding ? f.Guard.transform.position - Datum.originPosition : Vector3.zero;
            if (guarding && pick != null && ((pick.transform.position - Datum.originPosition) - gp).sqrMagnitude > GuardRange * GuardRange * 1.5f) { pick = null; best = range * range; }
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (!(u is Aircraft a) || u.disabled || Carriers.Is(u) || !Airborne(u)) continue;
                if (u.NetworkHQ == null || u.NetworkHQ == bloom) continue;
                if (!Targets.IsEnemyHQ(u.NetworkHQ)) continue;
                float d2 = ((u.transform.position - Datum.originPosition) - f.Center).sqrMagnitude;
                if (guarding && ((u.transform.position - Datum.originPosition) - gp).sqrMagnitude > GuardRange * GuardRange) continue;
                if (d2 < best) { best = d2; pick = u; }
            }
            if (pick != f.AirTarget && pick != null) BloomLog.Add($"Flock {f.Id} chasing {pick.unitName}");
            f.AirTarget = pick;
        }

        private static bool Airborne(Unit u) => u.radarAlt > 8f && (u.transform.position.y - Datum.originPosition.y) < 6000f;

        private static void LaunchDives(Flock f, float now)
        {
            if (now < f.NextDive) return;
            f.NextDive = now + Settings.FlockDiveInterval.Value * Random.Range(0.6f, 1.4f);
            Unit target = f.AirTarget;
            float reach = 900f;
            if (target == null)
            {
                int ti = Targets.Nearest(f.Center, Settings.FlockOrbitRadius.Value * 1.3f, null);
                if (ti < 0) return;
                target = Targets.Entries[ti].Unit;
                reach = Settings.FlockOrbitRadius.Value * 1.3f;
            }
            if (target == null || target.disabled) return;
            Vector3 tp = target.transform.position - Datum.originPosition;
            if ((tp - f.Center).sqrMagnitude > reach * reach) return;
            int diving = 0;
            foreach (int i in f.Members) if (Diving[i]) diving++;
            if (diving >= Mathf.Max(1, f.Members.Count * 2 / 5)) return;
            // The member closest to the target goes first.
            int pickI = -1; float pd = float.MaxValue;
            foreach (int i in f.Members)
            {
                if (Diving[i]) continue;
                float d = (Pos[i] - tp).sqrMagnitude;
                if (d < pd) { pd = d; pickI = i; }
            }
            if (pickI < 0) return;
            Diving[pickI] = true;
            SwarmEvents.OnFlockDive(Pos[pickI]);
            Climbing[pickI] = false;
            DiveUnit[pickI] = target;
            DiveUntil[pickI] = now + 14f;
        }

        private static void DiveStep(Flock f, int i, float dt, float now)
        {
            Unit u = DiveUnit[i];
            Vector3 v = Vel[i];
            if (u == null || u.disabled || now > DiveUntil[i] || Climbing[i])
            {
                // Climb back to the flock.
                Vector3 back = f.Anchor + Quaternion.Euler(0f, f.Heading, 0f) * Offset[i] - Pos[i];
                v = Vector3.MoveTowards(v, back.normalized * Settings.FlockSpeed.Value * 1.6f, 40f * dt);
                if (back.sqrMagnitude < 30f * 30f || now > DiveUntil[i] + 12f) { Diving[i] = false; Climbing[i] = false; DiveUnit[i] = null; }
            }
            else
            {
                Vector3 tp = u.transform.position - Datum.originPosition;
                Vector3 tv = u.rb != null ? u.rb.velocity : Vector3.zero;
                float dive = Settings.FlockSpeed.Value * 2.6f;
                float dist = (tp - Pos[i]).magnitude;
                Vector3 aim = tp + tv * Mathf.Min(4f, dist / Mathf.Max(30f, dive));
                bool air = u is Aircraft && Airborne(u);
                if (!air) aim.y = Mathf.Max(aim.y, tp.y + 1.5f);
                // Each Skate weaves its own way in, the swing shrinking to nothing at contact (Nick 12-28 22:42).
                Vector3 to = aim - Pos[i];
                Vector3 sideA = Vector3.Cross(to, Vector3.up);
                if (sideA.sqrMagnitude < 0.01f) sideA = Vector3.right;
                sideA.Normalize();
                Vector3 sideB = Vector3.Cross(sideA, to).normalized;
                uint hh = (uint)i * 2654435761u;
                float fq = 0.6f + ((hh >> 8) & 255) / 255f * 0.9f, ph = ((hh >> 16) & 255) / 255f * 6.283f;
                float swing = Mathf.Min(dist * 0.3f, 70f);
                aim += (sideA * Mathf.Sin(now * fq + ph) + sideB * Mathf.Cos(now * fq * 0.7f + ph) * 0.6f) * swing;
                Vector3 want = (aim - Pos[i]).normalized * dive;
                v = Vector3.MoveTowards(v, want, 90f * dt);
                float contact = Mathf.Max(3f, u.maxRadius * 0.8f) + 2f;
                if (dist < contact)
                {
                    if (air)
                    {
                        // Slams into the aircraft and bursts: a hard hit on one part, plus goo over the canopy.
                        HitUnit(u, Settings.FlockStrikeDamage.Value, f);
                        AirStrikes++;
                        Vel[i] = v;
                        Splat(i, tv - v);
                        return;
                    }
                    HitUnit(u, Settings.FlockBiteDamage.Value, f);
                    GroundBites++;
                    // Some don't pull out of the dive in time and burst on the target.
                    if (Random.value < 0.35f) { Vel[i] = v; Splat(i, tv - v); return; }
                    Climbing[i] = true;
                    v = Vector3.Reflect(v, Vector3.up) * 0.6f + Vector3.up * 25f;
                }
            }
            float ground = 0f;
            if (Pos[i].y < 400f) ground = GroundY(Pos[i]) + 2f;
            Vel[i] = v;
            Pos[i] += v * dt;
            if (Pos[i].y < ground) { Pos[i].y = ground; Vel[i].y = Mathf.Abs(Vel[i].y) * 0.3f; Climbing[i] = true; }
            Bank[i] = Mathf.Lerp(Bank[i], 0f, Mathf.Clamp01(3f * dt));
            Phase[i] += dt * 30f * 1.6f;
        }

        // Damage carries the flock's stand-in as the attacker, so a kill reads as killed by the Bloom, not as a crash
        // (Nick 12-28 22:25: a Cricket rammed down by Skates showed as "crashed").
        private static void HitUnit(Unit u, float damage, Flock f = null)
        {
            List<UnitPart> parts = u.partLookup;
            if (parts == null || parts.Count == 0) return;
            UnitPart part = parts[Random.Range(0, parts.Count)];
            if (part != null) part.TakeDamage(0f, 0f, 1f, 0f, damage, f != null && f.Carrier != null ? f.Carrier.persistentID : PersistentID.None);
        }

        private static void MoveCarrier(Flock f, float now)
        {
            if (f.Carrier == null) return;
            if (f.Carrier.disabled)
            {
                SwarmPlugin.Log.LogWarning($"Flock {f.Id} carrier was disabled (state {f.Carrier.unitState})");
                ByCarrier.Remove(f.Carrier); Carriers.Unregister(f.Carrier); f.Carrier = null; return;
            }
            Vector3 local = f.Center + Datum.originPosition;
            Quaternion rot = f.AnchorVel.sqrMagnitude > 1f ? Quaternion.LookRotation(f.AnchorVel) : Quaternion.identity;
            if (now < f.Born + 5f || now > f.NextHide)
            {
                // Parts can be set up after spawn, so keep them hidden and inert.
                f.NextHide = now + 2f;
                Carriers.Hide(f.Carrier, f.Bodies);
            }
            Carriers.Place(f.Carrier, f.Bodies, local, rot);
        }

        private static void UpdateDebris(float dt)
        {
            int n = DebrisCount;
            for (int d = n - 1; d >= 0; d--)
            {
                DLife[d] -= dt;
                Vector3 v = DVel[d];
                v.y -= 9.81f * dt;
                v *= 1f - 0.4f * dt;
                DVel[d] = v;
                DPos[d] += v * dt;
                DRot[d] += DSpin[d] * dt;
                if (DLife[d] <= 0f)
                {
                    int last = --DebrisCount;
                    DPos[d] = DPos[last]; DVel[d] = DVel[last]; DSpin[d] = DSpin[last]; DRot[d] = DRot[last];
                    DLife[d] = DLife[last]; DSize[d] = DSize[last]; DGlow[d] = DGlow[last];
                }
            }
        }

        /// <summary>First living flyer hit by a segment (global), or -1.</summary>
        // Body hitbox: a capsule along the Skate's spine (model metres, nose at +Z).
        // The wings and the thin tail are left out, so rounds pass through them.
        public const float BodyFront = 1.9f, BodyBack = -1.8f, BodyRadius = 0.6f;

        public static Vector3 Forward(int i)
        {
            Vector3 v = Vel[i];
            return v.sqrMagnitude > 1e-4f ? v.normalized : Vector3.forward;
        }

        /// <summary>
        /// First flyer body hit by the segment start..start+seg. bestT is the fraction along
        /// the segment, hitPoint the point on the body surface facing the round.
        /// </summary>
        public static int RaycastSegment(Vector3 start, Vector3 seg, out float bestT, out Vector3 bodyNormal)
        {
            bestT = 1f;
            bodyNormal = Vector3.up;
            int best = -1;
            float segLenSq = seg.sqrMagnitude;
            if (segLenSq < 1e-8f || All.Count == 0) return -1;
            float reach = Mathf.Max(BodyFront, -BodyBack) + BodyRadius;
            float r2 = BodyRadius * BodyRadius;
            foreach (Flock f in All)
            {
                // Segment against the flock's bounding sphere first.
                Vector3 w0 = f.Center - start;
                float t0 = Mathf.Clamp01(Vector3.Dot(w0, seg) / segLenSq);
                if ((start + seg * t0 - f.Center).sqrMagnitude > f.Radius * f.Radius) continue;
                foreach (int i in f.Members)
                {
                    if (!Alive[i]) continue;
                    Vector3 w = Pos[i] - start;
                    float tc = Vector3.Dot(w, seg) / segLenSq;
                    if ((start + seg * Mathf.Clamp01(tc) - Pos[i]).sqrMagnitude > reach * reach) continue;
                    Vector3 fwd = Forward(i);
                    Vector3 a = Pos[i] + fwd * BodyBack, b = Pos[i] + fwd * BodyFront;
                    ClosestSegSeg(start, seg, a, b - a, out float s1, out float s2);
                    Vector3 pBullet = start + seg * s1, pAxis = a + (b - a) * s2;
                    float d2 = (pBullet - pAxis).sqrMagnitude;
                    if (d2 > r2) continue;
                    // Step back along the round to the capsule surface.
                    float back = Mathf.Sqrt(Mathf.Max(0f, r2 - d2)) / Mathf.Sqrt(segLenSq);
                    float th = Mathf.Max(0f, s1 - back);
                    if (th > bestT) continue;
                    bestT = th;
                    best = i;
                    Vector3 n = start + seg * th - pAxis;
                    bodyNormal = n.sqrMagnitude > 1e-6f ? n.normalized : -seg.normalized;
                }
            }
            return best;
        }

        /// <summary>Closest points between segments p+s*d1 and q+t*d2, s and t in 0..1.</summary>
        private static void ClosestSegSeg(Vector3 p, Vector3 d1, Vector3 q, Vector3 d2, out float s, out float t)
        {
            Vector3 r = p - q;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float c = Vector3.Dot(d1, r), b = Vector3.Dot(d1, d2);
            float denom = a * e - b * b;
            s = denom > 1e-8f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
            t = (b * s + f) / e;
            if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
            else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
        }

        public static int NearestMember(Flock f, Vector3 g)
        {
            int best = -1;
            float bd = float.MaxValue;
            foreach (int i in f.Members)
            {
                if (!Alive[i]) continue;
                float d = (Pos[i] - g).sqrMagnitude;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>Blast damage to flyers, same falloff as the ground swarm.</summary>
        public static int ApplyBlast(float yield, Vector3 center)
        {
            if (AliveCount == 0) return 0;
            float p = Mathf.Pow(yield, 0.3333f);
            float range = 20f * p;
            float tol = Mathf.Max(0.01f, Settings.FlyerBlastTolerance.Value);
            int kills = 0;
            foreach (Flock f in All)
            {
                if ((f.Center - center).magnitude > range + f.Radius) continue;
                for (int k = 0; k < f.Members.Count; k++)
                {
                    int i = f.Members[k];
                    if (!Alive[i]) continue;
                    float d = Vector3.Distance(Pos[i], center);
                    if (d > range) continue;
                    float scaled = Mathf.Max(d / p, 1f);
                    float dmg = 25000f / (scaled * scaled * scaled) / tol;
                    if (Damage(i, dmg, Pos[i] - center)) kills++;
                }
            }
            return kills;
        }
    }
}
