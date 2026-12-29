using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.Jobs;
using UnityEngine;

namespace TheBloom
{
    // The Dreadmaw, the alligator boss. It is a land animal that does not drown: in deep water it swims at the surface with its own
    // steering and swim clip, and where the bottom comes up it walks ashore and the land rules (March) take over. It bites with its jaws
    // (the gun on its mouth) and swings its tail at vehicles beside and behind it, which throws them aside.
    internal class Dreadmaw : MonoBehaviour
    {
        internal const string Key = "Bloom_Dreadmaw";
        private const float SwimDepth = 6f, Pivot = 4.5f, SwimSpeed = 14f, TurnRate = 9f, Ride = 1.2f;
        private const float TailEvery = 5f, TailReach = 48f, TailHit = 0.77f;
        internal static readonly List<Dreadmaw> All = new List<Dreadmaw>();

        private GroundVehicle self;
        private Beast beast;
        private Animator anim;
        private float half, nextTail, nextThink;
        private bool swimming;
        // wading: when the walker is stuck at a river or a bank it pushes straight for its goal over ground and water
        private const float WadeSpeed = 6f, StuckFor = 20f, WadeFor = 40f;
        private bool wading;
        private float wadeEnd, lift, stuckSince = -1f, nextCheck;
        private Vector3 lastSpot;
        private Vector3 goal;
        private bool hasGoal;
        internal bool Swimming => swimming;
        internal bool Ashore { get; private set; }
        internal GroundVehicle Unit => self;

        internal static void On(Unit u, Beast b)
        {
            if (!Plugin.Is(u, Key) || !(u is GroundVehicle g)) return;
            var d = u.gameObject.AddComponent<Dreadmaw>();
            d.self = g;
            d.beast = b;
            d.anim = u.GetComponentInChildren<Animator>();
            d.half = u.definition.length * 0.5f;
            All.Add(d);
        }

        private void OnDestroy() => All.Remove(this);

        // water depth under the middle of the body; 0 on land
        private float floor = float.NaN;

        private float Depth(out float surface)
        {
            floor = float.NaN;
            Vector3 p = transform.position;
            surface = WaterManager.GetPositionOnWater(p).y;
            // no terrain found (not loaded yet, or a map piece of another material): keep the current state rather than guess water
            if (!Ground.Find(p, out var hit)) return swimming ? 999f : 0f;
            floor = hit.point.y;
            return Mathf.Max(0f, surface - hit.point.y);
        }

        private void FixedUpdate()
        {
            if (self == null || self.disabled) { if (self != null && self.rb.isKinematic && self.IsServer) self.rb.isKinematic = false; enabled = false; return; }
            float depth = Depth(out float surface);
            bool swim = swimming ? depth > SwimDepth - 1.5f : depth > SwimDepth;
            if (swim != swimming) Switch(swim);
            if (!swimming)
            {
                Ashore = depth < 1f;
                // fell into the ground (a bad swim height or a physics push): put it back on top
                if (self.IsServer && !float.IsNaN(floor) && transform.position.y < floor - 2f)
                {
                    self.rb.position = new Vector3(transform.position.x, floor + Pivot, transform.position.z);
                    self.rb.linearVelocity = Vector3.zero;
                    Plugin.Log.LogWarning(self.unitName + " was under the ground and is put back on top");
                }
                Tail();
                if (self.IsServer) Wade(surface);
                return;
            }
            if (!self.IsServer) return;
            if (Time.time > nextThink) { nextThink = Time.time + 2f; hasGoal = Pick(out goal); }
            Vector3 at = transform.position;
            Vector3 way = transform.forward;
            float speed = 0f;
            if (hasGoal)
            {
                Vector3 to = goal - at; to.y = 0f;
                if (to.sqrMagnitude > 1f) way = Vector3.RotateTowards(Flat(transform.forward), to.normalized, TurnRate * Mathf.Deg2Rad * Time.fixedDeltaTime, 0f);
                speed = SwimSpeed * beast.Haste;
            }
            Vector3 next = at + way * speed * Time.fixedDeltaTime;
            next.y = Mathf.Lerp(at.y, surface + Ride, 2f * Time.fixedDeltaTime);
            self.rb.MovePosition(next);
            self.rb.MoveRotation(Quaternion.LookRotation(way, Vector3.up));
            if (anim != null) anim.SetFloat(Animator.StringToHash("pace"), Mathf.Max(0.6f, speed / SwimSpeed));
        }

        private void Wade(float surface)
        {
            Vector3 at = transform.position;
            if (!wading)
            {
                if (Time.time < nextCheck) return;
                nextCheck = Time.time + 2f;
                if ((at - lastSpot).sqrMagnitude > 16f || beast.Fighting) { lastSpot = at; stuckSince = Time.time; return; }
                if (Time.time - stuckSince < StuckFor || !Pick(out goal) || Flat(goal - at).magnitude < 150f) return;
                lift = Ground.Find(at, out var g0) ? Mathf.Clamp(at.y - g0.point.y, 1f, 8f) : 4.5f;
                wading = true;
                wadeEnd = Time.time + WadeFor;
                self.rb.isKinematic = true;
                if (anim != null) anim.CrossFadeInFixedTime("Move", 0.4f, 0);
                Plugin.Log.LogInfo($"{self.unitName} is stuck and wades straight for its goal");
                return;
            }
            if (Time.time > wadeEnd || beast.Fighting)
            {
                wading = false;
                self.rb.isKinematic = false;
                lastSpot = at; stuckSince = Time.time;
                return;
            }
            if (Time.time > nextThink) { nextThink = Time.time + 2f; if (!Pick(out goal)) { wadeEnd = 0f; return; } }
            Vector3 to = Flat(goal - at);
            Vector3 way = to.sqrMagnitude > 1f ? Vector3.RotateTowards(Flat(transform.forward), to.normalized, TurnRate * Mathf.Deg2Rad * Time.fixedDeltaTime, 0f) : Flat(transform.forward);
            Vector3 next = at + way * WadeSpeed * beast.Haste * Time.fixedDeltaTime;
            float floor = Ground.Find(next, out var g) ? g.point.y + lift : at.y;
            next.y = Mathf.Lerp(at.y, Mathf.Max(floor, surface + Ride), 3f * Time.fixedDeltaTime);
            self.rb.MovePosition(next);
            self.rb.MoveRotation(Quaternion.LookRotation(way, Vector3.up));
        }

        private void Switch(bool swim)
        {
            if (wading) { wading = false; stuckSince = Time.time; }
            swimming = swim;
            if (self.IsServer)
            {
                self.rb.isKinematic = swim;
                if (!swim) { self.rb.linearVelocity = transform.forward * SwimSpeed * 0.5f; }
            }
            if (anim != null) anim.CrossFadeInFixedTime(swim && beast.Has("Swim") ? "Swim" : "Move", 0.6f, 0);
            Plugin.Log.LogInfo(self.unitName + (swim ? " swims" : " walks ashore"));
        }

        // the place it heads for over water: its side's objective, else the nearest enemy on the ground that its side knows of
        private bool Pick(out Vector3 at)
        {
            at = default;
            if (MissionPosition.TryGetClosestPosition(self, out var place)) { at = place.ToLocalPosition(); return true; }
            if (self.NetworkHQ != null && self.NetworkHQ.TryGetNearestGroundEnemy(self.GlobalPosition(), out var foe)) { at = foe.lastKnownPosition.ToLocalPosition(); return true; }
            var u = Ground.NearestFoe(self.NetworkHQ, transform.position);
            if (u != null) { at = u.transform.position; return true; }
            return false;
        }

        // a swing of the tail to the side with more enemy vehicles; they fly sideways and back
        private void Tail()
        {
            if (Time.time < nextTail || !self.IsServer) return;
            nextTail = Time.time + 0.5f;
            Vector3 back = transform.position - transform.forward * half * 0.45f;
            int left = 0, right = 0;
            foreach (var u in UnitRegistry.allUnits)
            {
                if (!(u is GroundVehicle g) || g.disabled || g.NetworkHQ == null || g.NetworkHQ == self.NetworkHQ || SwarmSide.Animal(g)) continue;
                Vector3 to = Flat(g.transform.position - back);
                if (to.magnitude > TailReach) continue;
                if (Vector3.Dot(to, transform.right) < 0f) left++; else right++;
            }
            if (left + right == 0) return;
            nextTail = Time.time + TailEvery;
            float side = left > right ? -1f : 1f;
            beast.Act(side < 0f ? "TailL" : "TailR");
            Plugin.Self.StartCoroutine(Swing(side));
        }

        private System.Collections.IEnumerator Swing(float side)
        {
            yield return new WaitForSeconds(TailHit);
            if (self == null || self.disabled) yield break;
            Vector3 back = transform.position - transform.forward * half * 0.45f, outward = transform.right * side;
            int thrown = 0;
            foreach (var u in UnitRegistry.allUnits.ToArray())
            {
                if (!(u is GroundVehicle g) || g.disabled || g.NetworkHQ == null || g.NetworkHQ == self.NetworkHQ || SwarmSide.Animal(g) || g.rb == null) continue;
                Vector3 to = Flat(g.transform.position - back);
                if (to.magnitude > TailReach || Vector3.Dot(to, outward) < -6f) continue;
                float near = 1f - 0.5f * to.magnitude / TailReach, light = Mathf.Clamp(60000f / Mathf.Max(g.rb.mass, 1000f), 0.35f, 2.2f);
                Vector3 fling = (outward * 0.8f - transform.forward * 0.6f).normalized * 14f * near * light + Vector3.up * 7f * near * light;
                Plugin.Self.StartCoroutine(Melee.Throw(g, fling, Vector3.Cross(Vector3.up, outward) * Mathf.Min(3f, 2f * light), 0f, true));
                var part = Melee.Nearest(g, back, out _);
                if (part != null) part.TakeDamage(1200f * near, 0f, 1f, 0f, 30f * near, self.persistentID);
                Gore.Soil(g.transform.position, outward, 3f, 1f);
                thrown++;
            }
            Plugin.Log.LogInfo($"{self.unitName} swung its tail {(side < 0f ? "left" : "right")}, {thrown} vehicles thrown");
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }

    // A land animal drowns when its middle is two metres under water. The Dreadmaw swims instead.
    [HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.ApplyJobFields))]
    internal static class DreadmawWaterPatch
    {
        private static readonly AccessTools.FieldRef<GroundVehicle, PtrAllocation<GroundVehicleFields>> jobs = AccessTools.FieldRefAccess<GroundVehicle, PtrAllocation<GroundVehicleFields>>("JobFields");

        private static void Prefix(GroundVehicle __instance)
        {
            if (__instance.disabled || !Plugin.Is(__instance, Dreadmaw.Key)) return;
            ref var f = ref jobs(__instance);
            if (f.IsCreated) f.Ref().underwater = default;
        }
    }
}
