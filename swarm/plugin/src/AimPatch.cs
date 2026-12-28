using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Guns locked on a flock carrier aim at one flyer and its lead, not at the
    /// flock centre. Each aim solver keeps its flyer for a few seconds, or until
    /// it dies, and prefers flyers no other gun is already on.
    /// </summary>
    [HarmonyPatch(typeof(AimSolver), nameof(AimSolver.GetAimVector))]
    internal static class AimPatch
    {
        private static readonly AccessTools.FieldRef<AimSolver, Unit> targetRef = AccessTools.FieldRefAccess<AimSolver, Unit>("currentTarget");
        private static readonly AccessTools.FieldRef<AimSolver, Unit> ownerRef = AccessTools.FieldRefAccess<AimSolver, Unit>("attachedUnit");
        private static readonly AccessTools.FieldRef<AimSolver, Transform> muzzleRef = AccessTools.FieldRefAccess<AimSolver, Transform>("firingTransform");
        private static readonly AccessTools.FieldRef<AimSolver, WeaponInfo> infoRef = AccessTools.FieldRefAccess<AimSolver, WeaponInfo>("weaponInfo");

        private static readonly System.Reflection.FieldInfo artilleryRef = AccessTools.Field(typeof(AimSolver), "artillery");
        private struct Pick { public int Member; public float Until; }
        private static readonly Dictionary<AimSolver, Pick> picks = new Dictionary<AimSolver, Pick>();
        private static readonly Dictionary<int, int> taken = new Dictionary<int, int>();
        public static readonly Dictionary<Unit, int> OwnerMember = new Dictionary<Unit, int>();

        public static void Clear()
        {
            picks.Clear();
            taken.Clear();
            OwnerMember.Clear();
        }

        private static void Postfix(AimSolver __instance, ref Vector3 __result, ref float targetRange)
        {
            if (Carriers.Count == 0 || targetRange <= 0f) return;
            long t0 = Prof.Now;
            try { Aim(__instance, ref __result, ref targetRange); } finally { Prof.Add(Prof.Aim, t0); }
        }

        private static void Aim(AimSolver __instance, ref Vector3 __result, ref float targetRange)
        {
            Unit target = targetRef(__instance);
            if (target == null) return;
            // Artillery keeps its own high arc onto the carrier, which sits in the middle of the crowd.
            if (artilleryRef != null && (bool)artilleryRef.GetValue(__instance)) return;
            if (Carriers.ByPack.TryGetValue(target, out Pack pack)) { AimAtPack(__instance, pack, ref __result, ref targetRange); return; }
            if (!Flocks.ByCarrier.TryGetValue(target, out Flock f)) return;
            Transform muzzle = muzzleRef(__instance);
            WeaponInfo info = infoRef(__instance);
            if (muzzle == null || info == null || info.missile) return;

            float now = Time.time;
            picks.TryGetValue(__instance, out Pick pick);
            bool valid = pick.Until > now && pick.Member >= 0 && pick.Member < Flocks.Alive.Length && Flocks.Alive[pick.Member] && Flocks.FlockId[pick.Member] == f.Id; // a pack pick (PackKey + i) is out of range here
            if (!valid)
            {
                if (pick.Member >= 0 && taken.TryGetValue(pick.Member, out int c)) { if (c <= 1) taken.Remove(pick.Member); else taken[pick.Member] = c - 1; }
                pick.Member = Choose(f, muzzleRef(__instance));
                pick.Until = now + 1.5f + Random.value;
                if (pick.Member < 0) return;
                taken.TryGetValue(pick.Member, out int c2);
                taken[pick.Member] = c2 + 1;
                picks[__instance] = pick;
            }

            int m = pick.Member;
            Unit owner = ownerRef(__instance);
            if (owner != null) OwnerMember[owner] = m;

            Vector3 origin = Datum.originPosition;
            Vector3 muzzleG = muzzle.position - origin;
            Vector3 shooterVel = owner != null && owner.rb != null && owner.speed > 1f ? owner.rb.linearVelocity : Vector3.zero;
            float v0 = Mathf.Max(50f, info.muzzleVelocity);
            float drag = Mathf.Max(0f, info.dragCoef);
            Vector3 aimPoint = Flocks.Pos[m];
            float t = 0f;
            for (int it = 0; it < 3; it++)
            {
                float x = Vector3.Distance(aimPoint, muzzleG);
                // Bullet drag in the game: dv/dt = -(dragCoef / muzzleVelocity) v^2.
                t = drag > 1e-4f ? (Mathf.Exp(drag * x / v0) - 1f) / drag : x / v0;
                aimPoint = Flocks.Pos[m] + (Flocks.Vel[m] - shooterVel) * t;
            }
            aimPoint += Vector3.up * (0.5f * 9.81f * info.gravMult * t * t);
            __result = aimPoint - muzzleG;
            targetRange = Vector3.Distance(Flocks.Pos[m], muzzleG);
        }

        private const int PackKey = 1 << 20;

        /// <summary>Guns on a ground pack aim at one creature in it, nearest first, with lead.</summary>
        private static void AimAtPack(AimSolver solver, Pack pack, ref Vector3 result, ref float targetRange)
        {
            Transform muzzle = muzzleRef(solver);
            WeaponInfo info = infoRef(solver);
            if (muzzle == null || info == null || info.missile) return;
            float now = Time.time;
            Vector3 origin = Datum.originPosition;
            Vector3 muzzleG = muzzle.position - origin;
            picks.TryGetValue(solver, out Pick pick);
            int cur = pick.Member - PackKey;
            bool valid = pick.Until > now && cur >= 0 && Swarm.IsAlive(cur) && Swarm.PackId[cur] == pack.Id;
            if (!valid)
            {
                if (pick.Member >= 0 && taken.TryGetValue(pick.Member, out int c)) { if (c <= 1) taken.Remove(pick.Member); else taken[pick.Member] = c - 1; }
                int best = -1, bestTaken = int.MaxValue;
                float bestD = float.MaxValue;
                foreach (int i in pack.Members)
                {
                    if (!Swarm.IsAlive(i)) continue;
                    taken.TryGetValue(i + PackKey, out int tc);
                    float d = (Swarm.Pos[i] - muzzleG).sqrMagnitude;
                    if (tc < bestTaken || (tc == bestTaken && d < bestD)) { bestTaken = tc; bestD = d; best = i; }
                }
                if (best < 0) return;
                pick.Member = best + PackKey;
                pick.Until = now + 1.5f + Random.value;
                taken.TryGetValue(pick.Member, out int c2);
                taken[pick.Member] = c2 + 1;
                picks[solver] = pick;
                cur = best;
            }
            Unit owner = ownerRef(solver);
            if (owner != null) OwnerMember[owner] = cur;
            float v0 = Mathf.Max(50f, info.muzzleVelocity);
            float drag = Mathf.Max(0f, info.dragCoef);
            Vector3 body = Swarm.Pos[cur] + Vector3.up * (0.8f * Swarm.SizeScale);
            Vector3 aimPoint = body;
            float t = 0f;
            for (int it = 0; it < 3; it++)
            {
                float x = Vector3.Distance(aimPoint, muzzleG);
                t = drag > 1e-4f ? (Mathf.Exp(drag * x / v0) - 1f) / drag : x / v0;
                aimPoint = body + Swarm.Vel[cur] * t;
            }
            aimPoint += Vector3.up * (0.5f * 9.81f * info.gravMult * t * t);
            result = aimPoint - muzzleG;
            targetRange = Vector3.Distance(body, muzzleG);
        }

        /// <summary>Nearest flyer to the gun that the fewest other guns are on.</summary>
        private static int Choose(Flock f, Transform muzzle)
        {
            Vector3 g = muzzle != null ? muzzle.position - Datum.originPosition : f.Center;
            int best = -1, bestTaken = int.MaxValue;
            float bestD = float.MaxValue;
            for (int k = 0; k < f.Members.Count; k++)
            {
                int i = f.Members[k];
                if (!Flocks.Alive[i]) continue;
                taken.TryGetValue(i, out int c);
                float d = (Flocks.Pos[i] - g).sqrMagnitude;
                if (c < bestTaken || (c == bestTaken && d < bestD)) { bestTaken = c; bestD = d; best = i; }
            }
            return best;
        }
    }

    /// <summary>
    /// The carrier moves without physics velocity, so radar would treat it as
    /// ground clutter. Give it a plain return instead.
    /// </summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.GetRadarReturn))]
    internal static class CarrierRadarPatch
    {
        private static void Postfix(Aircraft __instance, RadarParams radarParams, float dist, ref float __result)
        {
            if (Flocks.All.Count == 0 || !Carriers.Is(__instance)) return;
            if (dist > radarParams.maxRange) return;
            __result = Mathf.Max(__result, radarParams.minSignal * 3f);
        }
    }
}

namespace TheBloom.Swarm
{
    /// <summary>
    /// The carrier is a hidden, motionless aircraft, so its AI pilot soon decides to bail out,
    /// which disables the unit and drops the flock off radar. Carriers never eject or return
    /// to inventory; the plugin removes them itself when the flock dies.
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
    internal static class CarrierEjectPatch
    {
        private static bool Prefix(Aircraft __instance) => !Carriers.Is(__instance);
    }

    [HarmonyLib.HarmonyPatch(typeof(Aircraft), nameof(Aircraft.ReturnToInventory))]
    internal static class CarrierReturnPatch
    {
        private static bool Prefix(Aircraft __instance) => !Carriers.Is(__instance);
    }
}

namespace TheBloom.Swarm
{
    /// <summary>
    /// The carrier is moved by setting its transform, so the pilot's G meter sees a spike
    /// on the first physics step and kills the crew. Carriers take no damage of any kind
    /// and are never disabled by the game; the flock's own hit points decide its fate.
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(Unit), nameof(Unit.Damage))]
    internal static class CarrierDamagePatch
    {
        private static bool Prefix(Unit __instance) => !Carriers.Is(__instance);
    }

    [HarmonyLib.HarmonyPatch(typeof(Unit), "ServerDisableUnit")]
    internal static class CarrierDisablePatch
    {
        private static bool Prefix(Unit __instance) => !Carriers.Is(__instance);
    }
}

namespace TheBloom.Swarm
{
    /// <summary>The carrier's AI pilot still flies its stock missions; carriers never fire anything.</summary>
    [HarmonyLib.HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.Fire))]
    internal static class CarrierFirePatch
    {
        private static bool Prefix(Unit owner) => !Carriers.Is(owner);
    }
}
