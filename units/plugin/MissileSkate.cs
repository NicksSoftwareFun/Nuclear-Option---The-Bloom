using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom
{
    // A Skate thrown at an aircraft. It catches up, hangs behind the tail for a while, then dives in and bursts.
    // It turns less tightly than a fighter, so a hard turn during the dive shakes it off. Flares confuse it: it chases one until
    // it burns out, has lost the aircraft by then and has to look for it again.
    internal class MissileSkate : MonoBehaviour
    {
        internal const string Key = "Bloom_MissileSkate";
        private const float Launch = 90f, Gather = 55f, Top = 320f, Life = 35f, HuntTurn = 105f, DiveTurn = 65f, Reach = 9f, Flare = 0.7f, Sight = 1400f; // Nick 12-30: Roostbacks too deadly, Skates found their target again too easily
        private enum Mood { Leave, Hunt, Stalk, Dive, Lure, Search, Tired }
        private static readonly int Dive = Animator.StringToHash("dive"), Pace = Animator.StringToHash("pace");

        private Missile body;
        private Unit prey;
        private Animator anim;
        private Mood mood;
        private float born, since, found, patience, speed = Launch, seed, nextDrip, nextLook;
        private int dives;
        private bool noticed, told;
        private Vector3 way;
        private Transform lure;
        private Vector3 dodge;
        private Transform shape;
        private Vector3 full;
        private const float Unfolds = 0.7f;

        // small and with its wings folded at 0, full size at 1
        internal static Vector3 Unfold(Vector3 full, float k)
        {
            k = Mathf.Clamp01(k);
            return new Vector3(full.x * Mathf.Lerp(0.08f, 1f, k * k), full.y * Mathf.Lerp(0.25f, 1f, k), full.z * Mathf.Lerp(0.3f, 1f, k));
        }

        private const float Yield = 1.6f, Pierce = 100f;
        private static readonly HarmonyLib.AccessTools.FieldRef<Missile, float> yieldOf = HarmonyLib.AccessTools.FieldRefAccess<Missile, float>("blastYield");
        private static readonly HarmonyLib.AccessTools.FieldRef<Missile, float> pierceOf = HarmonyLib.AccessTools.FieldRefAccess<Missile, float>("pierceDamage");

        internal static void On(Missile m)
        {
            if (m.GetComponent<MissileSkate>() != null) return;
            var s = m.gameObject.AddComponent<MissileSkate>();
            s.body = m;
            // a hit should hurt, not take a helicopter's tail off at once (Nick 12-29): about 40% of the old warhead
            yieldOf(m) = Yield;
            pierceOf(m) = Pierce;
            s.born = s.since = Time.time;
            s.seed = Random.value * 50f;
            s.way = m.transform.forward;
            s.anim = m.GetComponentInChildren<Animator>();
            if (s.anim != null) s.anim.Play("Fly", 0, Random.value);
            UnitRegistry.TryGetUnit(m.targetID, out var t);
            UnitRegistry.TryGetUnit(m.ownerID, out var thrower);
            var roost = Roost.Of(thrower);
            if (roost != null)
            {
                Transform hole = m.LocalSim ? roost.Pick(t != null ? t.transform.position - thrower.transform.position : Vector3.up) : roost.Closest(m.transform.position);
                if (m.LocalSim)
                {
                    // the game puts the missile at this offset one physics step later
                    m.NetworkstartOffsetFromOwner = hole.position - thrower.transform.position;
                    m.transform.position = m.rb.position = hole.position;
                    s.way = (roost.Way(hole) + Vector3.up * 0.35f).normalized;
                    m.transform.rotation = m.rb.rotation = Quaternion.LookRotation(s.way);
                    s.speed = 40f;
                }
                s.shape = s.anim != null ? s.anim.transform : null;
                if (s.shape != null) { s.full = s.shape.localScale; s.shape.localScale = Unfold(s.full, 0f); }
                roost.Burst(hole, m.transform);
            }
            if (!m.LocalSim) return;
            m.rb.useGravity = false;
            m.rb.linearVelocity = s.way * s.speed;
            s.Hunt(t);
            s.mood = Mood.Leave;
            Plugin.Log.LogInfo("Missile Skate thrown at " + (t != null ? t.definition.unitName : "nothing"));
        }

        private void Hunt(Unit t)
        {
            if (prey != null) prey.onAddIRSource -= Flares;
            prey = t;
            if (prey != null) prey.onAddIRSource += Flares;
        }

        private void Flares(IRSource s)
        {
            if (!s.flare || s.transform == null || (s.transform.position - transform.position).magnitude > 700f || mood == Mood.Leave || mood == Mood.Tired) return;
            if (!noticed) { noticed = true; Plugin.Log.LogInfo("Missile Skate sees the first flare of " + prey.definition.unitName); }
            if (Random.value > Flare) return;
            lure = s.transform;
            if (mood != Mood.Lure) Plugin.Log.LogInfo("Missile Skate follows a flare");
            Turn(Mood.Lure);
            body.SetTarget(null); // it has lost the aircraft, so the warning stops until it finds it again
        }

        // one line per chase about what the pilot knows and does, to check the warning and the flares
        private void Tell()
        {
            if (told || !(prey is Aircraft a) || Time.time - born < 12f || (a.transform.position - transform.position).magnitude > 400f) return;
            told = true;
            var w = a.GetMissileWarningSystem();
            var pilot = a.pilots != null && a.pilots.Length > 0 ? a.pilots[0] : null;
            Plugin.Log.LogInfo($"Missile Skate behind {a.definition.unitName}: warned {w != null && w.knownMissiles.Contains(body)}, tag {body.GetSeekerType()}, pilot {(pilot != null && pilot.currentState != null ? pilot.currentState.GetType().Name + " " + pilot.currentState.stateDisplayName : "none")}, flares {a.countermeasureManager.GetFlareAmmoProportion():0.00}, trigger {a.countermeasureTrigger}, station {a.countermeasureManager.activeIndex}");
        }

        private void Turn(Mood m)
        {
            mood = m;
            since = Time.time;
            if (m == Mood.Stalk) patience = dives == 0 ? Random.Range(8f, 14f) : Random.Range(3f, 6f);
            if (m == Mood.Dive) { dives++; Plugin.Log.LogInfo("Missile Skate dives after " + (Time.time - born).ToString("F0") + " s"); }
        }

        private void FixedUpdate()
        {
            if (body == null || body.disabled) { enabled = false; Hunt(null); Hide(); return; }
            if (!body.LocalSim) return;
            float dt = Time.fixedDeltaTime, age = Time.time - born, held = Time.time - since;
            Vector3 at = body.transform.position;
            if (age > 1f && !body.IsTangible()) body.SetTangible(true);
            if (prey == null || prey.disabled)
            {
                Hunt(Next(at));
                if (mood != Mood.Lure && mood != Mood.Search) body.SetTarget(prey);
                if (mood != Mood.Leave && mood != Mood.Lure && mood != Mood.Search || prey == null) Turn(prey == null ? Mood.Tired : Mood.Hunt);
            }
            Tell();
            // the aircraft is only warned while it is the target
            if (prey != null && (mood == Mood.Hunt || mood == Mood.Stalk || mood == Mood.Dive) && body.targetID != prey.persistentID) body.SetTarget(prey);
            if (age > Life && mood != Mood.Dive && mood != Mood.Tired) Turn(Mood.Tired);

            Vector3 goal = at + way * 500f, carry = prey != null && prey.rb != null ? prey.rb.linearVelocity : Vector3.zero;
            float want = Top, turn = HuntTurn;
            switch (mood)
            {
                case Mood.Leave:
                    if (held > 0.8f) Turn(prey != null ? Mood.Hunt : Mood.Tired);
                    break;
                case Mood.Hunt:
                {
                    Vector3 spot = Slot(carry);
                    float gap = (spot - at).magnitude;
                    goal = spot + carry * Mathf.Min(gap / Mathf.Max(speed, 1f), 6f);
                    want = Mathf.Min(Top, carry.magnitude + 30f + gap * 0.25f);
                    if (gap < 60f) Turn(Mood.Stalk);
                    break;
                }
                case Mood.Stalk:
                {
                    Vector3 spot = Slot(carry), to = spot - at;
                    goal = spot + (carry.sqrMagnitude > 1f ? carry : prey.transform.forward * 30f) * 1.2f;
                    want = Mathf.Clamp(carry.magnitude + Vector3.Dot(to, way) * 0.9f, 45f, Top);
                    if (to.magnitude > 220f) Turn(Mood.Hunt);
                    else if (held > patience) Turn(Mood.Dive);
                    break;
                }
                case Mood.Dive:
                {
                    Vector3 to = prey.transform.position - at;
                    float gap = to.magnitude;
                    want = Mathf.Min(Top + 40f, carry.magnitude + 65f);
                    goal = prey.transform.position + carry * Mathf.Min(gap / Mathf.Max(speed, 1f), 2f);
                    turn = DiveTurn;
                    if (Bites(at, to, carry, dt)) { Plugin.Log.LogInfo("Missile Skate bursts on " + prey.definition.unitName); body.Detonate(-way, true, false); return; }
                    if ((gap > 25f && Vector3.Dot(to, way) < 0f) || held > 6f) Turn(age > Life || dives >= 2 ? Mood.Tired : Mood.Hunt); // two missed dives and it gives up
                    break;
                }
                case Mood.Lure:
                    if (lure == null || held > 6f) { found = 0f; dodge = Vector3.zero; Turn(Mood.Search); break; }
                    goal = lure.position;
                    want = 130f;
                    turn = 80f;
                    // it snaps at the flare and swallows it
                    if ((goal - at).magnitude < 12f) { Gore.Spores(goal, 1.2f); found = 0f; Turn(Mood.Search); }
                    break;
                case Mood.Search:
                {
                    // it casts about in wide turns until it notices the aircraft again
                    float w = Time.time * 1.1f + seed;
                    goal = at + Quaternion.Euler(0f, 75f * Mathf.Sin(w), 0f) * new Vector3(way.x, 0.15f * Mathf.Sin(w * 1.7f), way.z).normalized * 200f;
                    want = 120f;
                    turn = 70f;
                    Vector3 to = prey.transform.position - at;
                    bool sees = held > 3f && to.magnitude < Sight && (Vector3.Angle(way, to) < 35f || to.magnitude < 150f) && !Physics.Linecast(at, prey.transform.position, PhysicsLayers.StaticsMask);
                    found = sees ? found + dt : 0f;
                    if (found > 1.2f) { body.SetTarget(prey); Turn(Mood.Hunt); Plugin.Log.LogInfo("Missile Skate finds its target again"); }
                    else if (held > 9f) Turn(Mood.Tired);
                    break;
                }
                case Mood.Tired:
                    goal = at + new Vector3(way.x, -0.35f, way.z) * 300f;
                    want = 70f;
                    if (held > 6f) { body.Detonate(Vector3.up, false, false); return; }
                    break;
            }
            if (mood != Mood.Leave && mood != Mood.Tired) goal += Clear(at);

            Vector3 aim = goal - at;
            if (aim.sqrMagnitude > 1f) way = Vector3.RotateTowards(way, aim.normalized, turn / Mathf.Max(speed, 40f) * dt, 0f).normalized;
            speed = Mathf.MoveTowards(speed, want, (want > speed ? Gather : 40f) * dt);
            body.rb.linearVelocity = way * speed;
            body.rb.angularVelocity = Vector3.zero;
            Vector3 lean = Vector3.up + Vector3.ProjectOnPlane(aim.normalized, way) * 1.8f;
            body.rb.MoveRotation(Quaternion.Slerp(body.rb.rotation, Quaternion.LookRotation(way, lean), 6f * dt));
        }

        // A place behind the tail that drifts from side to side, so the pilot sees it in the mirror and it is hard to shoot.
        private Vector3 Slot(Vector3 carry)
        {
            Vector3 ahead = carry.sqrMagnitude > 100f ? carry.normalized : prey.transform.forward;
            Vector3 side = Vector3.Cross(Vector3.up, ahead).normalized;
            float t = Time.time + seed;
            return prey.transform.position - ahead * (55f + 12f * Mathf.Sin(t * 0.5f)) + side * (24f * Mathf.Sin(t * 0.9f)) + Vector3.up * (9f + 7f * Mathf.Sin(t * 1.3f));
        }

        // closest approach during the next physics step
        private bool Bites(Vector3 at, Vector3 to, Vector3 carry, float dt)
        {
            Vector3 rel = body.rb.linearVelocity - carry;
            float when = rel.sqrMagnitude > 1f ? Mathf.Clamp(Vector3.Dot(to, rel) / rel.sqrMagnitude, 0f, dt) : 0f;
            return (to - rel * when).magnitude < Reach;
        }

        // pulls up in front of hills and stays off the water
        private Vector3 Clear(Vector3 at)
        {
            if (Time.time >= nextLook)
            {
                nextLook = Time.time + 0.1f;
                dodge = Vector3.zero;
                float look = Mathf.Max(speed * 1.8f, 120f);
                if (Physics.Raycast(at, way, out var hit, look, PhysicsLayers.StaticsMask) || Physics.Raycast(at, Vector3.down, out hit, 14f, PhysicsLayers.StaticsMask)) dodge = Vector3.up * Mathf.Lerp(900f, 200f, hit.distance / look);
                if (at.y < Datum.LocalSeaY + 12f) dodge += Vector3.up * 200f;
            }
            return dodge;
        }

        private Unit Next(Vector3 at)
        {
            Unit best = null;
            float near = 5000f;
            foreach (var u in UnitRegistry.allUnits)
            {
                if (!(u is Aircraft) || u.disabled || u.NetworkHQ == null || u.NetworkHQ == body.NetworkHQ || u.radarAlt < 8f) continue;
                float d = (u.transform.position - at).magnitude;
                if (d < near) { near = d; best = u; }
            }
            return best;
        }

        private void Update()
        {
            if (body == null || body.disabled) { Hide(); return; }
            if (shape != null)
            {
                float k = (Time.time - born) / Unfolds;
                shape.localScale = Unfold(full, k);
                if (k >= 1f) shape = null;
            }
            float v = body.LocalSim ? speed : body.speed;
            bool diving = mood == Mood.Dive;
            if (!body.LocalSim && UnitRegistry.TryGetUnit(body.targetID, out var t)) diving = (t.transform.position - transform.position).sqrMagnitude < 40f * 40f;
            if (anim != null) { anim.SetBool(Dive, diving); anim.SetFloat(Pace, Mathf.Lerp(0.9f, 2.2f, v / Top)); }
            if (Time.time > nextDrip) { nextDrip = Time.time + 0.04f; Gore.Drip(transform.position - transform.forward * 2f, transform.forward * v, 1.1f, false); }
        }

        // the game only hides plain meshes when a missile bursts, and this one has a skeleton
        private void Hide()
        {
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            foreach (var l in GetComponentsInChildren<Light>()) l.enabled = false;
        }

        private void OnDestroy() => Hunt(null);
    }

    [HarmonyPatch(typeof(Missile), "StartMissile")]
    internal static class SkateStartPatch
    {
        private static void Postfix(Missile __instance)
        {
            if (Plugin.InGame && Plugin.Is(__instance, MissileSkate.Key)) MissileSkate.On(__instance);
        }
    }

    // The warning shows it as [BIO]. The Skate has the plain seeker without a kind of its own. It is asked of the seeker, because the short method on the missile itself may be compiled into its callers.
    [HarmonyPatch(typeof(MissileSeeker), nameof(MissileSeeker.GetSeekerType))]
    internal static class SkateSeekerPatch
    {
        internal const string Tag = "BIO";
        internal static bool AsHeat;

        private static void Postfix(MissileSeeker __instance, ref string __result)
        {
            if (Plugin.Is(__instance.GetComponent<Missile>(), MissileSkate.Key)) __result = AsHeat ? "IR" : Tag;
        }
    }

    // flares are the answer to it, for the flare selection of players and for the evasion of AI pilots
    [HarmonyPatch(typeof(CountermeasureManager), nameof(CountermeasureManager.ChooseCountermeasure))]
    internal static class SkateFlarePatch
    {
        private static void Prefix() => SkateSeekerPatch.AsHeat = true;
        private static void Finalizer() => SkateSeekerPatch.AsHeat = false;
    }

    // the threat list only shows kinds it has an alarm for
    [HarmonyPatch(typeof(ThreatList), nameof(ThreatList.SetAircraft))]
    internal static class SkateAlarmPatch
    {
        private static readonly System.Reflection.FieldInfo alarms = AccessTools.Field(typeof(ThreatList), "alarmLookup");

        private static void Postfix(ThreatList __instance)
        {
            if (alarms.GetValue(__instance) is System.Collections.IDictionary known && known.Contains("IR") && !known.Contains(SkateSeekerPatch.Tag)) known.Add(SkateSeekerPatch.Tag, known["IR"]);
        }
    }
}
