using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Guided weapons fired at a swarm aim at real creatures (Nick 12-28 16:08). Each missile, rocket or laser beam
    /// picks one live creature near the spot it was aimed at, preferring creatures no other weapon is already on, and
    /// follows it. When that creature dies the shot carries on to the body (its blast still splashes). Bombs keep the densest spot of the pack.
    /// Members are coded as ground index, or -(flyer index + 1) for flock Skates.
    /// </summary>
    internal static class GuidedAim
    {
        public const float PickRadius = 25f, RepickRadius = 40f;
        public static int Missiles, Bombs, LaserKills;
        private static readonly Dictionary<int, int> taken = new Dictionary<int, int>();
        private static readonly List<int> pool = new List<int>();

        public static void Clear() { taken.Clear(); MissileAimPatch.Clear(); LaserAimPatch.Clear(); }

        public static bool IsSwarm(Unit u) => u != null && (Carriers.ByPack.ContainsKey(u) || Flocks.ByCarrier.ContainsKey(u));

        public static bool Alive(int m, Unit carrier)
        {
            if (m >= 0) return Swarm.IsAlive(m) && Carriers.ByPack.TryGetValue(carrier, out Pack p) && Swarm.PackId[m] == p.Id;
            int f = -m - 1;
            return f < Flocks.Alive.Length && Flocks.Alive[f] && Flocks.ByCarrier.TryGetValue(carrier, out Flock fl) && Flocks.FlockId[f] == fl.Id;
        }

        /// <summary>Alive at all, whichever pack or flock it is in now (packs split and merge under a flying missile).</summary>
        public static bool AliveAny(int m) => m >= 0 ? Swarm.IsAlive(m) : (-m - 1 < Flocks.Alive.Length && Flocks.Alive[-m - 1]);

        /// <summary>Global position of the body of a member.</summary>
        public static Vector3 Body(int m) => m >= 0 ? Swarm.Pos[m] + Vector3.up * (0.8f * Swarm.SizeScale) : Flocks.Pos[-m - 1];
        public static Vector3 Vel(int m) => m >= 0 ? Swarm.Vel[m] : Flocks.Vel[-m - 1];

        /// <summary>Where a lock on this carrier points now, in global coordinates.</summary>
        public static Vector3 Anchor(Unit carrier)
        {
            if (Carriers.ByPack.TryGetValue(carrier, out Pack p)) return p.AimPoint;
            if (Flocks.ByCarrier.TryGetValue(carrier, out Flock f)) return f.Center;
            return carrier.transform.position - Datum.originPosition;
        }

        /// <summary>
        /// A random live member within PickRadius of the spot, among those the fewest weapons are on.
        /// With none that close, the nearest live member. Returns int.MinValue when the swarm is empty.
        /// </summary>
        public static int Pick(Unit carrier, Vector3 spotG, float radius)
        {
            List<int> members = null;
            bool flock = false;
            if (Carriers.ByPack.TryGetValue(carrier, out Pack p)) members = p.Members;
            else if (Flocks.ByCarrier.TryGetValue(carrier, out Flock f)) { members = f.Members; flock = true; }
            if (members == null) return int.MinValue;
            pool.Clear();
            int least = int.MaxValue, nearest = int.MinValue;
            float nearD = float.MaxValue, r2 = radius * radius;
            for (int k = 0; k < members.Count; k++)
            {
                int i = members[k];
                int m = flock ? -i - 1 : i;
                if (flock ? !Flocks.Alive[i] : !Swarm.IsAlive(i)) continue;
                float d = (Body(m) - spotG).sqrMagnitude;
                if (d < nearD) { nearD = d; nearest = m; }
                if (d > r2) continue;
                taken.TryGetValue(m, out int c);
                if (c < least) { least = c; pool.Clear(); }
                if (c == least) pool.Add(m);
            }
            if (pool.Count > 0) return pool[Random.Range(0, pool.Count)];
            return nearest;
        }

        public static void Take(int m) { if (m == int.MinValue) return; taken.TryGetValue(m, out int c); taken[m] = c + 1; }
        public static void Release(int m)
        {
            if (m == int.MinValue || !taken.TryGetValue(m, out int c)) return;
            if (c <= 1) taken.Remove(m); else taken[m] = c - 1;
        }
    }

    /// <summary>Missiles and rockets locked on a swarm steer at one creature. Bombs are left alone.</summary>
    [HarmonyPatch(typeof(Missile), nameof(Missile.SetAimpoint))]
    internal static class MissileAimPatch
    {
        private static readonly AccessTools.FieldRef<Missile, Unit> targetRef = AccessTools.FieldRefAccess<Missile, Unit>("target");
        private static readonly AccessTools.FieldRef<MissileSeeker, Unit> seekerTargetRef = AccessTools.FieldRefAccess<MissileSeeker, Unit>("targetUnit");

        private class State { public Unit Carrier; public int Member = int.MinValue; public Vector3 Last; public bool Laser; public bool Skip; public Transform Fuse; }
        private static readonly Dictionary<Missile, State> states = new Dictionary<Missile, State>();
        private static float nextSweep;

        public static void Clear()
        {
            foreach (var s in states.Values) if (s.Fuse != null) Object.Destroy(s.Fuse.gameObject);
            states.Clear();
        }

        private static void Prefix(Missile __instance, ref GlobalPosition aimPoint, ref Vector3 targetVel)
        {
            if (Carriers.Count == 0 && Flocks.ByCarrier.Count == 0) return;
            Unit target = targetRef(__instance);
            if (!states.TryGetValue(__instance, out State s))
            {
                if (target == null || !GuidedAim.IsSwarm(target)) return;
                s = new State { Carrier = target };
                WeaponInfo info = __instance.GetWeaponInfo();
                s.Skip = info != null && info.bomb;
                s.Laser = __instance.GetComponentInChildren<LaserSeeker>() != null;
                states[__instance] = s;
                if (s.Skip) GuidedAim.Bombs++; else GuidedAim.Missiles++;
                if (!s.Skip)
                {
                    s.Member = GuidedAim.Pick(target, GuidedAim.Anchor(target), GuidedAim.PickRadius);
                    GuidedAim.Take(s.Member);
                    if (s.Member != int.MinValue) s.Last = GuidedAim.Body(s.Member);
                    // Air-burst missiles at a flock: the proximity fuse watches the chosen Skate, not the flock centre.
                    if (s.Member < 0 && s.Member != int.MinValue) s.Fuse = new GameObject("BloomFuse").transform;
                }
                Sweep();
            }
            if (s.Skip) return;
            if (target != s.Carrier)
            {
                // The seeker switched to another unit; a new swarm gets a new pick.
                GuidedAim.Release(s.Member);
                s.Member = int.MinValue;
                s.Carrier = target;
                if (target == null || !GuidedAim.IsSwarm(target)) { states.Remove(__instance); if (s.Fuse != null) Object.Destroy(s.Fuse.gameObject); return; }
            }
            long t0 = Prof.Now;
            bool alive = s.Member != int.MinValue && GuidedAim.AliveAny(s.Member);
            // A laser rocket follows the laser: if the lock point has moved away from its creature, take one near the lock.
            bool locked = GuidedAim.IsSwarm(target); // the stand-in can be gone while its creatures live on in another pack
            if (alive && locked && s.Laser && (GuidedAim.Body(s.Member) - GuidedAim.Anchor(target)).sqrMagnitude > GuidedAim.RepickRadius * GuidedAim.RepickRadius)
            {
                GuidedAim.Release(s.Member);
                s.Member = GuidedAim.Pick(target, GuidedAim.Anchor(target), GuidedAim.PickRadius);
                GuidedAim.Take(s.Member);
                alive = s.Member != int.MinValue;
            }
            if (!alive)
            {
                // Nick 16:11: a missile whose creature died keeps going to that spot; its blast still catches the
                // creatures around the body. Only a missile that never had a creature picks one now.
                if (s.Member == int.MinValue)
                {
                    if (!locked) { Prof.Add(Prof.Aim, t0); return; } // the seeker's own aim point stands
                    s.Member = GuidedAim.Pick(target, GuidedAim.Anchor(target), GuidedAim.PickRadius);
                    GuidedAim.Take(s.Member);
                    if (s.Member == int.MinValue) { aimPoint = new GlobalPosition(GuidedAim.Anchor(target)); Prof.Add(Prof.Aim, t0); return; }
                }
                else
                {
                    if (s.Member >= 0 && Swarm.State[s.Member] == CreatureState.Corpse) s.Last = Swarm.Pos[s.Member] + Vector3.up * 0.3f;
                    aimPoint = new GlobalPosition(s.Last);
                    Prof.Add(Prof.Aim, t0);
                    return;
                }
            }
            if (s.Member != int.MinValue)
            {
                s.Last = GuidedAim.Body(s.Member);
                targetVel = GuidedAim.Vel(s.Member);
                if (s.Fuse != null)
                {
                    s.Fuse.position = s.Last + Datum.originPosition;
                    __instance.SetProxyFuse(s.Fuse, null);
                }
            }
            aimPoint = new GlobalPosition(s.Last);
            Prof.Add(Prof.Aim, t0);
        }

        /// <summary>Drops missiles that are gone.</summary>
        private static void Sweep()
        {
            if (Time.time < nextSweep) return;
            nextSweep = Time.time + 5f;
            List<Missile> dead = null;
            foreach (var kv in states)
                if (kv.Key == null || kv.Key.disabled) (dead ??= new List<Missile>()).Add(kv.Key);
            if (dead == null) return;
            foreach (Missile m in dead)
            {
                State s = states[m];
                GuidedAim.Release(s.Member);
                if (s.Fuse != null) Object.Destroy(s.Fuse.gameObject);
                states.Remove(m);
            }
        }
    }

    /// <summary>
    /// Laser weapons (Medusa and others) on a swarm hold the beam on one creature until it burns, then move to the
    /// next one near the lock point. The beam has no collider to hit, so the burn is applied here.
    /// </summary>
    [HarmonyPatch]
    internal static class LaserAimPatch
    {
        private static readonly AccessTools.FieldRef<Weapon, Unit> targetRef = AccessTools.FieldRefAccess<Weapon, Unit>("currentTarget");
        private static readonly AccessTools.FieldRef<Laser, Vector3> wanderTargetRef = AccessTools.FieldRefAccess<Laser, Vector3>("beamWanderTarget");
        private static readonly AccessTools.FieldRef<Laser, Vector3> wanderSmoothRef = AccessTools.FieldRefAccess<Laser, Vector3>("beamWanderSmoothed");
        private static readonly AccessTools.FieldRef<Laser, Renderer> beamRef = AccessTools.FieldRefAccess<Laser, Renderer>("beamRenderer");
        private static readonly AccessTools.FieldRef<Laser, float> powerRef = AccessTools.FieldRefAccess<Laser, float>("powerRatio");
        private static readonly AccessTools.FieldRef<Laser, Transform> dirRef = AccessTools.FieldRefAccess<Laser, Transform>("directionTransform");

        /// <summary>Seconds of full-power beam that burn one creature or Skate.</summary>
        public const float BurnSeconds = 0.6f;

        private struct Beam { public int Member; public Unit Carrier; }
        private static readonly Dictionary<Laser, Beam> beams = new Dictionary<Laser, Beam>();

        public static void Clear() => beams.Clear();

        private static int Current(Laser l, Unit carrier)
        {
            beams.TryGetValue(l, out Beam b);
            if (b.Carrier == carrier && b.Member != int.MinValue && GuidedAim.Alive(b.Member, carrier)) return b.Member;
            if (b.Carrier != null) GuidedAim.Release(b.Member);
            int m = GuidedAim.Pick(carrier, GuidedAim.Anchor(carrier), GuidedAim.PickRadius);
            GuidedAim.Take(m);
            beams[l] = new Beam { Member = m, Carrier = carrier };
            return m;
        }

        [HarmonyPatch(typeof(Laser), nameof(Laser.WanderBeam)), HarmonyPrefix]
        private static bool Wander(Laser __instance)
        {
            Unit target = targetRef(__instance);
            if (!GuidedAim.IsSwarm(target)) return true;
            int m = Current(__instance, target);
            if (m == int.MinValue) return true;
            Vector3 off = GuidedAim.Body(m) + Datum.originPosition - target.transform.position;
            wanderTargetRef(__instance) = off;
            wanderSmoothRef(__instance) = off; // no easing: the beam stays on the creature
            return false;
        }

        [HarmonyPatch(typeof(Laser), "FixedUpdate"), HarmonyPostfix]
        private static void Burn(Laser __instance)
        {
            Unit target = targetRef(__instance);
            if (!GuidedAim.IsSwarm(target)) return;
            Renderer beam = beamRef(__instance);
            if (beam == null || !beam.enabled) return;
            if (!global::NuclearOption.Networking.NetworkManagerNuclearOption.i.Server.Active) return;
            if (!beams.TryGetValue(__instance, out Beam b) || b.Member == int.MinValue || !GuidedAim.Alive(b.Member, target)) return;
            Vector3 body = GuidedAim.Body(b.Member);
            Transform dir = dirRef(__instance);
            Vector3 from = dir != null ? dir.position : __instance.transform.position;
            // Terrain or a building between the laser and the creature takes the beam.
            if (Physics.Linecast(from, body + Datum.originPosition - (body + Datum.originPosition - from).normalized * 2f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)) return;
            float eff = __instance.GetTheoreticalEffectiveness(new GlobalPosition(body), false);
            float share = Mathf.Clamp01(eff) * powerRef(__instance) * Time.fixedDeltaTime / BurnSeconds;
            if (share <= 0f) return;
            if (b.Member >= 0)
            {
                if (Swarm.Damage(b.Member, Settings.CreatureHitPoints.Value * share)) { Swarm.KilledByBullets++; GuidedAim.LaserKills++; }
            }
            else if (Flocks.Damage(-b.Member - 1, Settings.FlyerHitPoints.Value * share, (body + Datum.originPosition - from).normalized * 50f)) GuidedAim.LaserKills++;
        }
    }
}
