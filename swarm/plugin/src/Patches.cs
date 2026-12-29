using HarmonyLib;
using NuclearOption.Jobs;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Bullets: before the game traces a bullet step, test the same segment against
    /// the swarm. A hit damages that creature and ends the bullet there. Creatures
    /// have no colliders, so vehicle ground rays and frag traces never see them.
    /// </summary>
    [HarmonyPatch(typeof(BulletSim.Bullet), nameof(BulletSim.Bullet.TrajectoryTrace))]
    internal static class BulletPatch
    {
        private static readonly int occluders =
            ~((1 << PhysicsLayers.ExclusionZones) | (1 << PhysicsLayers.IgnoreCollisions) | (1 << PhysicsLayers.MusicArea));

        private static int errors;

        private static bool Prefix(BulletSim.Bullet __instance, WeaponInfo info, Unit owner,
            ParticleEffectManager.PrefabEffect[] impactEffects, bool visualOnly, float deltaTime, ref GlobalPosition targetPos)
        {
            // The game's proximity fuse reads owner.GlobalPosition(); once the shooter is destroyed
            // that throws on every step for its remaining rounds. Fuse those rounds off instead.
            if (__instance.proximityFuse && owner == null) __instance.proximityFuse = false;
            long t0 = Prof.Now;
            try { return Run(__instance, info, visualOnly, deltaTime, ref targetPos); }
            catch (System.Exception ex)
            {
                // A bullet whose shooter or target is gone: leave it to the game. Log the first few only.
                if (errors++ < 3) SwarmPlugin.Log.LogWarning("Bullet trace skipped: " + ex);
                return true;
            }
            finally { Prof.Add(Prof.Bullets, t0); }
        }

        private static bool Run(BulletSim.Bullet __instance, WeaponInfo info, bool visualOnly, float deltaTime, ref GlobalPosition targetPos)
        {
            if (info == null) return true;
            bool flyers = Flocks.AliveCount > 0;
            if (!Swarm.HasBounds && !flyers && !LivingBridges.Any && !EggFields.Any) return true;
            Vector3 start = __instance.position.AsVector3();
            Vector3 seg = __instance.velocity * (1.5f * deltaTime);

            // Proximity fuses on rounds fired at a flock work off the nearest flyer.
            if (flyers && __instance.target is Unit tu && tu != null && Flocks.ByCarrier.TryGetValue(__instance.target, out Flock fl))
            {
                int near = Flocks.NearestMember(fl, start);
                if (near >= 0) targetPos = new GlobalPosition(Flocks.Pos[near]);
            }

            float t = 1f, tf = 1f;
            Vector3 bodyN = Vector3.up;
            int fly = flyers ? Flocks.RaycastSegment(start, seg, out tf, out bodyN) : -1;
            int idx = Swarm.HasBounds ? Swarm.RaycastSegment(start, seg, out t) : -1;
            if (fly >= 0 && (idx < 0 || tf < t)) { idx = -1; t = tf; }
            else fly = -1;
            // Bodies in living bridges, and creatures on their way out to them.
            if (LivingBridges.Any && LivingBridges.RaycastSegment(start, seg, out float tb, out BridgeSite bSite, out int bSlot, out Crawler bCrawler)
                && ((idx < 0 && fly < 0) || tb < t))
            {
                Vector3 bHit = start + seg * tb;
                // Water does not shield the bodies: they float in it with their backs out.
                // Nor does the bridge's own solid deck, which lies over their backs.
                if (Physics.Linecast(start + Datum.originPosition, bHit + Datum.originPosition, out RaycastHit occ, occluders & ~(1 << Terrain.WaterLayer), QueryTriggerInteraction.Ignore) && !LivingBridges.IsDeck(occ.collider)) return true;
                BloomFx.Blood(bHit + Datum.originPosition, Vector3.up, Vector3.zero, __instance.velocity, Swarm.SizeScale * 0.6f);
                if (!visualOnly)
                {
                    float bmv = Mathf.Max(info.muzzleVelocity, 1f);
                    float bdmg = info.pierceDamage * __instance.velocity.sqrMagnitude / (bmv * bmv) / Mathf.Max(0.01f, Settings.PierceTolerance.Value)
                               + info.blastDamage / Mathf.Max(0.01f, Settings.BlastTolerance.Value);
                    if (LivingBridges.Damage(bSite, bSlot, bCrawler, bdmg)) Swarm.KilledByBullets++;
                    if (info.blastDamage >= 0.3f) SwarmBlast.Apply(info.blastDamage, bHit, false);
                }
                __instance.position = new GlobalPosition(bHit);
                __instance.impacted = true;
                __instance.active = false;
                return false;
            }
            // Eggs in an egg field.
            if (EggFields.Any && EggFields.RaycastSegment(start, seg, out float te, out EggField eField, out int egg) && ((idx < 0 && fly < 0) || te < t))
            {
                Vector3 eHit = start + seg * te;
                if (Physics.Linecast(start + Datum.originPosition, eHit + Datum.originPosition, occluders, QueryTriggerInteraction.Ignore)) return true;
                BloomFx.Blood(eHit + Datum.originPosition, Vector3.up, Vector3.zero, __instance.velocity, Swarm.SizeScale * 0.8f);
                if (!visualOnly)
                {
                    float emv = Mathf.Max(info.muzzleVelocity, 1f);
                    float edmg = info.pierceDamage * __instance.velocity.sqrMagnitude / (emv * emv) / Mathf.Max(0.01f, Settings.PierceTolerance.Value)
                               + info.blastDamage / Mathf.Max(0.01f, Settings.BlastTolerance.Value);
                    EggFields.Damage(eField, egg, edmg);
                    if (info.blastDamage >= 0.3f) SwarmBlast.Apply(info.blastDamage, eHit, false);
                }
                __instance.position = new GlobalPosition(eHit);
                __instance.impacted = true;
                __instance.active = false;
                return false;
            }
            if (idx < 0 && fly < 0) return true;

            Vector3 origin = Datum.originPosition;
            Vector3 hitG = start + seg * t;
            Vector3 localStart = start + origin;
            Vector3 localHit = hitG + origin;
            // Something solid in front of the creature: let the game handle the bullet.
            if (Physics.Linecast(localStart, localHit, occluders, QueryTriggerInteraction.Ignore)) { if (idx >= 0) Swarm.BulletsBlocked++; return true; }

            if (fly >= 0)
            {
                // Amber blood sprays out of the body where the round went in.
                BloomFx.Blood(localHit, bodyN, Flocks.Vel[fly], __instance.velocity);
            }
            else
            {
                Vector3 n = hitG - (Swarm.Pos[idx] + Vector3.up * 0.6f);
                BloomFx.Blood(localHit, n.sqrMagnitude > 1e-4f ? n.normalized : Vector3.up, Swarm.Vel[idx], __instance.velocity, Swarm.SizeScale * 0.6f);
            }

            if (!visualOnly)
            {
                float mv = Mathf.Max(info.muzzleVelocity, 1f);
                float pierce = info.pierceDamage * __instance.velocity.sqrMagnitude / (mv * mv);
                float dmg = pierce / Mathf.Max(0.01f, Settings.PierceTolerance.Value)
                          + info.blastDamage / Mathf.Max(0.01f, Settings.BlastTolerance.Value);
                if (fly >= 0) Flocks.Damage(fly, dmg, __instance.velocity);
                else if (Swarm.Damage(idx, dmg)) Swarm.KilledByBullets++;
                // High explosive shells splash the creatures around the one they hit.
                if (info.blastDamage >= 0.3f) SwarmBlast.Apply(info.blastDamage, hitG, false);
            }

            __instance.position = new GlobalPosition(hitG);
            __instance.impacted = true;
            __instance.active = false;
            return false;
        }
    }

    /// <summary>Every bomb, missile and shell blast also hits creatures by their own distance.</summary>
    [HarmonyPatch(typeof(DamageEffects), nameof(DamageEffects.BlastFrag))]
    internal static class BlastPatch
    {
        private static void Postfix(float blastYield, Vector3 blastPosition)
        {
            if (!Swarm.HasBounds && Flocks.AliveCount == 0 && !LivingBridges.Any && !EggFields.Any) return;
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
            long t0 = Prof.Now;
            SwarmBlast.Apply(blastYield, blastPosition - Datum.originPosition, true);
            Prof.Add(Prof.Blasts, t0);
        }
    }

    /// <summary>Clinging creatures drag vehicles down to a fraction of their speed.</summary>
    [HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.UpdateJobFields))]
    internal static class SlowPatch
    {
        private static readonly AccessTools.FieldRef<GroundVehicle, PtrAllocation<GroundVehicleFields>> jobFields =
            AccessTools.FieldRefAccess<GroundVehicle, PtrAllocation<GroundVehicleFields>>("JobFields");

        private static void Postfix(GroundVehicle __instance)
        {
            if (Targets.SlowFactor.Count == 0) return;
            if (!Targets.SlowFactor.TryGetValue(__instance, out float f)) return;
            ref PtrAllocation<GroundVehicleFields> fields = ref jobFields(__instance);
            if (!fields.IsCreated) return;
            fields.Ref().speedLimit *= f;
        }
    }

    internal static class SwarmBlast
    {
        private const int MaxOcclusionRays = 48;
        public static int LastKills;
        public static float LastYield;

        /// <summary>
        /// Same falloff as the game's frag trace: overpressure 25000 / (d / p)^3 with
        /// p = yield^(1/3), out to 20p. Hills between the blast and a creature block it.
        /// </summary>
        /// <summary>True when a living creature or flock is within range of center (map frame). Used to decide whether a shot into the sea goes off.</summary>
        public static bool Near(Vector3 center, float range)
        {
            if (!Swarm.HasBounds) return false;
            Vector3 mn = Swarm.BoundsMin, mx = Swarm.BoundsMax;
            if (center.x < mn.x - range || center.x > mx.x + range || center.z < mn.z - range || center.z > mx.z + range) return false;
            Swarm.Join();
            float r2 = range * range;
            bool useHash = SpatialHash.CellsFor(range) <= 4000;
            int n = useHash ? SpatialHash.Query(center, range) : Swarm.HighWater;
            int[] buf = SpatialHash.QueryBuffer;
            for (int q = 0; q < n; q++)
            {
                int i = useHash ? buf[q] : q;
                if (Swarm.IsAlive(i) && (Swarm.Pos[i] - center).sqrMagnitude <= r2) return true;
            }
            return false;
        }

        public static void Apply(float yield, Vector3 center, bool log)
        {
            if (yield <= 0f) return;
            int flyKills = Flocks.ApplyBlast(yield, center);
            int bridgeKills = LivingBridges.ApplyBlast(yield, center);
            Swarm.KilledByBlast += bridgeKills;
            EggFields.ApplyBlast(yield, center);
            if (!Swarm.HasBounds) return;
            float p = Mathf.Pow(yield, 0.3333f);
            float range = 20f * p;
            float tol = Mathf.Max(0.01f, Settings.BlastTolerance.Value);
            Vector3 origin = Datum.originPosition;
            Vector3 localCenter = center + origin + Vector3.up * 0.5f;
            int rays = 0, kills = 0;

            Swarm.Join();
            bool useHash = SpatialHash.CellsFor(range) <= 4000;
            int n = useHash ? SpatialHash.Query(center, range) : Swarm.HighWater;
            int[] buf = SpatialHash.QueryBuffer;
            for (int q = 0; q < n; q++)
            {
                int i = useHash ? buf[q] : q;
                if (!Swarm.IsAlive(i)) continue;
                Vector3 c = Swarm.Pos[i];
                c.y += Swarm.BodyHeight;
                float d = Vector3.Distance(c, center);
                if (d > range) continue;
                float scaled = Mathf.Max(d / p, 1f);
                float over = 25000f / (scaled * scaled * scaled);
                float dmg = over / tol;
                if (dmg < 1f) continue;
                if (d > 4f && rays < MaxOcclusionRays)
                {
                    rays++;
                    if (Physics.Linecast(localCenter, c + origin, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)) continue;
                }
                bool died = Swarm.Damage(i, dmg);
                if (died) { kills++; Swarm.KilledByBlast++; }
                // Bigger blasts throw bodies and survivors: away from the centre and up, harder up close.
                float kb = Settings.BlastKnockback.Value;
                if (kb > 0f && yield >= 0.4f && d < range * 0.6f)
                {
                    float near01 = 1f - d / (range * 0.6f);
                    Vector3 away = c - center; away.y = 0f;
                    away = away.sqrMagnitude > 0.01f ? away.normalized : Random.insideUnitSphere;
                    float push = kb * Mathf.Lerp(4f, 16f, near01) * Mathf.Clamp(Mathf.Pow(yield, 0.25f), 0.8f, 2f);
                    Vector3 v = away * push + Vector3.up * push * Random.Range(0.5f, 0.9f);
                    Swarm.Launch(i, v);
                }
            }
            if (log && kills > 0)
            {
                LastKills = kills;
                LastYield = yield;
                BloomLog.Add($"Blast {yield:0.##} killed {kills}");
            }
        }
    }
}
