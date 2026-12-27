using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom
{
    // Close combat of the land animals against vehicles. Small ones circle their prey, dodge from side to side and throw themselves at it.
    // Big ones close in, headbutt it or rear up and stomp. The Plower takes a run-up, rams a vehicle and heaves it over.
    internal class Melee : MonoBehaviour
    {
        private class Kind
        {
            public float mass, circle, dash, keep, rest, bite, bites, shove, lift, impact, stomp;
            public bool rams;
        }

        // bite is the penetration of one hit and bites the number of such hits in one attack, so that the damage over time equals the old gun
        private static readonly Dictionary<string, Kind> kinds = new Dictionary<string, Kind>
        {
            { "Bloom_Skitter", new Kind { mass = 6400f, circle = 8.5f, dash = 15f, keep = 7f, rest = 1.7f, bite = 420f, bites = 3f, shove = 0.8f } },
            { "Bloom_Ironback", new Kind { mass = 42000f, circle = 3f, dash = 9f, keep = 4f, rest = 2.2f, bite = 900f, bites = 3f, shove = 4.5f, lift = 1.2f, impact = 6f, stomp = 9f } },
            { "Bloom_Matron", new Kind { mass = 76000f, circle = 4.5f, dash = 10f, keep = 5f, rest = 2.4f, bite = 900f, bites = 4f, shove = 6f, lift = 2f, impact = 10f, stomp = 13f } },
            { "Bloom_Plower", new Kind { mass = 52000f, circle = 0f, dash = 27f, keep = 48f, rest = 1.5f, bite = 700f, bites = 3f, shove = 9f, lift = 5.5f, impact = 35f, rams = true } },
        };
        private enum Mood { None, Circle, Wind, Dash, Back, Rear, Slam, Away, Turn, Charge, Through }

        private static readonly AccessTools.FieldRef<GroundVehicle, bool> wake = AccessTools.FieldRefAccess<GroundVehicle, bool>("resetStationary");
        private GroundVehicle self;
        private Beast beast;
        private Kind kind;
        private Transform model;
        private Vector3 home;
        private Quaternion stand;
        private Gun jaws;
        private GroundVehicle prey;
        private Mood mood;
        private float since, nextLook, nextAttack, nextFlip, side = 1f, half, pitch, roll, sink, nextWake;
        private bool struck;
        private Vector3 line;

        internal bool Busy => mood != Mood.None;

        internal static Melee On(Unit u, Beast b)
        {
            if (!(u is GroundVehicle g) || !kinds.TryGetValue(u.definition.jsonKey, out var k)) return null;
            var model = u.transform.Find("model");
            if (model == null) return null;
            var m = u.gameObject.AddComponent<Melee>();
            m.self = g;
            m.beast = b;
            m.kind = k;
            m.model = model;
            m.home = model.localPosition;
            m.stand = model.localRotation;
            m.half = u.definition.length * 0.45f;
            m.side = Random.value < 0.5f ? -1f : 1f;
            // the first weapon of each of these animals is its bite, which the attacks below replace
            foreach (var gun in u.GetComponentsInChildren<Gun>()) if (gun.name.EndsWith("_Bite") || gun.name.EndsWith("_Gore")) m.jaws = gun;
            return m;
        }

        private void Go(Mood m) { mood = m; since = Time.time; struck = false; }
        private float Age => Time.time - since;

        private void FixedUpdate()
        {
            if (self.disabled) { Leave(); Pose(0f, 0f, 0f, 1f); enabled = false; return; }
            if (!self.LocalSim || beast.Pour > 0f) { if (Busy) Leave(); return; }
            if (Time.time >= nextLook) { nextLook = Time.time + 0.4f; Look(); }
            if (prey == null || prey.disabled) { if (Busy) Leave(); Pose(0f, 0f, 0f, 0.15f); return; }
            if (mood == Mood.None) Go(kind.rams ? Mood.Turn : Mood.Circle);
            if (Time.time > nextWake) { nextWake = Time.time + 1f; wake(self) = true; }
            if (self.rb.isKinematic) return;
            if (transform.up.y < 0.5f) return;
            if (kind.rams) Ram(); else Fight();
        }

        private void Leave()
        {
            if (mood == Mood.Charge) beast.Act("Move");
            mood = Mood.None;
            beast.Stride = 0f;
            if (jaws != null) jaws.Safety = false;
        }

        private void Look()
        {
            float far = kind.rams ? 260f : half + 34f, best = float.MaxValue;
            // it stays on its prey unless another vehicle is much closer
            if (prey != null && !prey.disabled && Gap(prey).magnitude < far * 1.3f) best = Gap(prey).magnitude * 0.6f; else prey = null;
            foreach (var u in UnitRegistry.allUnits)
            {
                if (!(u is GroundVehicle g) || g.disabled || g.NetworkHQ == null || g.NetworkHQ == self.NetworkHQ || Mathf.Abs(g.transform.position.y - transform.position.y) > 25f) continue;
                float d = Gap(g).magnitude;
                if (d > far || d >= best) continue;
                best = d;
                prey = g;
            }
            if (jaws != null) jaws.Safety = prey != null;
        }

        // flat way from this animal to the other unit
        private Vector3 Gap(Unit u)
        {
            Vector3 v = u.transform.position - transform.position;
            v.y = 0f;
            return v;
        }

        private float Touch => half + Mathf.Max(prey.definition.width * 0.5f, prey.maxRadius * 0.75f);

        private void Fight()
        {
            Vector3 gap = Gap(prey), to = gap.normalized, across = Vector3.Cross(Vector3.up, to), drift = Flat(prey.rb.linearVelocity);
            float d = gap.magnitude, ring = Touch + kind.keep, big = kind.stomp > 0f ? 1f : 0f;
            switch (mood)
            {
                case Mood.Circle:
                    if (Time.time > nextFlip) { nextFlip = Time.time + Random.Range(2.2f, 5f); if (Random.value < 0.55f) side = -side; }
                    // it swings nearer and farther while it circles, so a pack does not walk on one ring
                    float want = ring + Mathf.Sin(Time.time * 0.9f + self.persistentID.Id) * 2.5f;
                    float pull = Mathf.Clamp((d - want) * 1.4f, -kind.circle, kind.circle * 1.5f);
                    float slide = kind.circle * Mathf.Clamp01(1.3f - Mathf.Abs(d - want) / 14f);
                    Drive(drift + across * (side * slide) + to * pull + beast.Push * 0.5f, Quaternion.AngleAxis(-side * 24f * (slide / kind.circle), Vector3.up) * to, 5f);
                    Pose(0f, side * slide * 0.9f, 0f, 0.12f);
                    if (Time.time > nextAttack && d < ring + 5f && Vector3.Angle(transform.forward, to) < 40f)
                    {
                        if (big > 0f && Random.value < 0.45f) { Go(Mood.Rear); beast.Act("Stomp"); }
                        else { Go(Mood.Wind); beast.Act(big > 0f ? "Headbutt" : Random.value < 0.6f ? "Lunge" : "Swipe"); }
                    }
                    break;
                case Mood.Wind:
                    // it crouches and leans back
                    Drive(drift - to * 2f, to, 7f);
                    Pose(big > 0f ? 7f : -7f, 0f, big > 0f ? 0.25f : 0.35f, 0.2f);
                    if (Age > (big > 0f ? 0.5f : 0.28f)) Go(Mood.Dash);
                    break;
                case Mood.Dash:
                    Drive(drift + to * kind.dash, to, 7f);
                    Pose(big > 0f ? 10f : -4f, 0f, big > 0f ? 0.2f : -0.5f, 0.3f);
                    if (d < Touch + 0.6f) { Hit(to); Go(Mood.Back); }
                    else if (Age > 1.3f) Go(Mood.Back);
                    break;
                case Mood.Back:
                    float left = Mathf.Clamp01(1f - Age / 0.7f);
                    Drive(drift - to * (kind.dash * 0.55f * left) + across * (side * kind.circle * 0.6f), to, 5f);
                    Pose(-9f * left, 0f, 0f, 0.2f);
                    if (Age > 0.7f) Rest();
                    break;
                case Mood.Rear:
                    // it walks up to its prey on its hind legs and comes down on the ground beside it
                    Drive(drift + to * Mathf.Clamp((d - Touch - 1f) * 1.5f, -4f, kind.dash * 0.7f), to, 5f);
                    Pose(beast.Has("Stomp") ? 0f : -24f, 0f, 0f, 0.09f);
                    if (Age > 0.85f && d < Touch + 4f) Go(Mood.Slam);
                    else if (Age > 2.2f) Rest();
                    break;
                case Mood.Slam:
                    Drive(drift, to, 3f);
                    Pose(beast.Has("Stomp") ? 0f : 9f, 0f, 0.3f, 0.45f);
                    if (!struck && Age > 0.16f) { struck = true; Stomp(); }
                    if (Age > 0.6f) Rest();
                    break;
                default: Go(Mood.Circle); break;
            }
        }

        private void Rest()
        {
            nextAttack = Time.time + kind.rest * Random.Range(0.7f, 1.4f);
            if (Random.value < 0.4f) side = -side;
            Go(Mood.Circle);
        }

        private void Ram()
        {
            Vector3 gap = Gap(prey), to = gap.normalized, drift = Flat(prey.rb.linearVelocity);
            float d = gap.magnitude;
            switch (mood)
            {
                case Mood.Away:
                    // it trots off in a wide arc to get room for the next run
                    Vector3 off = Quaternion.AngleAxis(side * 35f, Vector3.up) * -to;
                    Drive(transform.forward * 11f, off, 2.2f);
                    Pose(0f, 0f, 0f, 0.1f);
                    if (d > Touch + kind.keep || Age > 9f) Go(Mood.Turn);
                    break;
                case Mood.Turn:
                    if (d < Touch + 16f && Age < 0.1f) { Go(Mood.Away); break; }
                    Drive(transform.forward * 3f, to, 2.6f);
                    Pose(4f, 0f, 0f, 0.08f);
                    if (Vector3.Angle(transform.forward, to) < 9f && Age > 0.8f) { Go(Mood.Charge); line = to; beast.Act("Charge"); }
                    else if (Age > 6f) { side = -side; Go(Mood.Away); }
                    break;
                case Mood.Charge:
                    // it leads its prey and can only turn a little at full speed, so a vehicle that swerves late gets away
                    Vector3 aim = Flat(gap + drift * (d / kind.dash)).normalized;
                    float speed = Mathf.Min(kind.dash, 6f + Age * 11f);
                    line = Vector3.RotateTowards(line, aim, (d < 25f ? 14f : 40f) * Mathf.Deg2Rad * Time.fixedDeltaTime, 0f);
                    Drive(line * speed, line, 6f);
                    Pose(7f, 0f, 0.15f, 0.1f);
                    if (d < Touch + 1f && Vector3.Angle(line, to) < 60f) { beast.Act("Toss"); Hit(line); Go(Mood.Through); }
                    else if (Vector3.Dot(line, to) < 0f || Age > 14f) { beast.Act("Move"); Go(Mood.Through); }
                    break;
                default:
                    // the head comes up and it brakes
                    Drive(line * Mathf.Max(0f, 9f - Age * 9f), line, 3f);
                    Pose(Age < 0.35f ? -20f : 0f, 0f, 0f, 0.3f);
                    if (Age > 1.4f) { side = Random.value < 0.5f ? -1f : 1f; Go(Mood.Away); }
                    break;
            }
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        // The legs move it where it wants to go, also sideways, which the game's own driving cannot do. Slopes and jumps stay with the game.
        private void Drive(Vector3 speed, Vector3 face, float turn)
        {
            var rb = self.rb;
            Vector3 now = rb.linearVelocity, flat = Flat(now);
            if (self.radarAlt < 2f) flat = Vector3.MoveTowards(flat, speed, (mood == Mood.Dash ? 70f : 26f) * Time.fixedDeltaTime);
            rb.linearVelocity = new Vector3(flat.x, now.y, flat.z);
            float yaw = Vector3.SignedAngle(Flat(transform.forward), face, Vector3.up) * Mathf.Deg2Rad;
            Vector3 spin = rb.angularVelocity;
            spin.y = Mathf.MoveTowards(spin.y, Mathf.Clamp(yaw * turn, -3.2f, 3.2f), 14f * Time.fixedDeltaTime);
            rb.angularVelocity = spin;
            beast.Stride = flat.magnitude;
        }

        // whole body lean on top of the animation: pitch down is positive, sink is a share of a metre per metre of height
        private void Pose(float nose, float lean, float low, float quick)
        {
            pitch = Mathf.Lerp(pitch, nose, quick);
            roll = Mathf.Lerp(roll, lean, quick);
            sink = Mathf.Lerp(sink, low, quick);
            if (model == null) return;
            model.localRotation = Quaternion.Euler(pitch, 0f, -roll) * stand;
            // it turns around its hind feet when it rears
            float back = self.definition.length * 0.28f, up = pitch < 0f ? Mathf.Sin(-pitch * Mathf.Deg2Rad) * back : 0f;
            model.localPosition = home + new Vector3(0f, up - sink * self.definition.height * 0.12f, 0f);
        }

        // one attack that lands
        private void Hit(Vector3 way)
        {
            if (struck) return;
            struck = true;
            Vector3 at = transform.position + way * half + Vector3.up * 0.5f;
            var part = Nearest(prey, at, out var on);
            Gore.Soil(new Vector3(on.x, prey.transform.position.y - prey.definition.spawnOffset.y, on.z), way, kind.stomp > 0f || kind.rams ? 2f : 0.8f, 0.6f);
            if (!self.IsServer) return;
            if (part != null) for (int i = 0; i < kind.bites && !prey.disabled; i++) part.TakeDamage(kind.bite, 0f, 1f, 0f, i == 0 ? kind.impact : 0f, self.persistentID);
            if (kind.shove > 2f) Plugin.Log.LogInfo(self.unitName + " rammed " + prey.unitName + " at " + self.rb.linearVelocity.magnitude.ToString("0") + " m/s");
            if (kind.shove > 0f) Shove(prey, way, on, 1f);
        }

        private void Stomp()
        {
            Vector3 at = transform.position + transform.forward * half;
            int hurt = 0;
            if (Ground.Find(at, out var hit)) at = hit.point;
            for (int i = 0; i < 26; i++)
            {
                Vector3 r = Quaternion.Euler(0f, i * 14f, 0f) * Vector3.forward;
                Gore.Soil(at + r * Random.Range(0.6f, 3.5f), r, 2f, 0.9f);
            }
            if (!self.IsServer) return;
            foreach (var u in UnitRegistry.allUnits.ToArray())
            {
                if (!(u is GroundVehicle g) || g.disabled || g.NetworkHQ == null || g.NetworkHQ == self.NetworkHQ) continue;
                Vector3 to = Flat(g.transform.position - at);
                float reach = kind.stomp + g.maxRadius * 0.5f;
                if (to.magnitude > reach) continue;
                hurt++;
                float near = 1f - 0.6f * to.magnitude / reach;
                var part = Nearest(g, at, out var on);
                if (part != null) for (int i = 0; i < 2 && !g.disabled; i++) part.TakeDamage(kind.bite * 0.8f, 0f, 1f, 0f, kind.impact * near, self.persistentID);
                Shove(g, to.sqrMagnitude > 0.1f ? to.normalized : transform.forward, on, near * 0.6f);
            }
            Plugin.Log.LogInfo(self.unitName + " stomped, " + hurt + " vehicles in reach");
        }

        private static UnitPart Nearest(Unit u, Vector3 from, out Vector3 on)
        {
            UnitPart best = null;
            on = u.transform.position;
            float d = float.MaxValue;
            foreach (var p in u.partLookup)
            {
                if (p == null || p.IsDetached()) continue;
                var c = p.GetComponent<Collider>();
                if (c == null || !c.enabled) continue;
                Vector3 q = c.bounds.ClosestPoint(from);
                float e = (q - from).sqrMagnitude;
                if (e >= d) continue;
                d = e;
                best = p;
                on = q;
            }
            return best;
        }

        // Pushes a vehicle away and tips it over the side that was hit. A light one flies, a tank only slides and rocks.
        private void Shove(GroundVehicle v, Vector3 way, Vector3 on, float power)
        {
            if (v.disabled || v.rb == null) return;
            float share = kind.mass / (kind.mass + v.rb.mass), push = kind.shove * share * 1.5f * power, lift = kind.lift * share * 1.5f * power;
            wake(v) = true;
            Plugin.Self.StartCoroutine(Throw(v, way * push + Vector3.up * lift, Vector3.Cross(Vector3.up, way) * Mathf.Min(lift * 0.75f, 3.6f), power > 0.3f && push > 1.5f));
        }

        // a parked vehicle is frozen by the game and needs a moment to come loose
        private static IEnumerator Throw(GroundVehicle v, Vector3 speed, Vector3 spin, bool report)
        {
            for (int i = 0; i < 12 && v != null && v.rb.isKinematic; i++) yield return new WaitForFixedUpdate();
            if (v == null || v.rb.isKinematic) yield break;
            v.rb.AddForce(speed, ForceMode.VelocityChange);
            v.rb.AddTorque(spin, ForceMode.VelocityChange);
            if (!report) yield break;
            float lowest = 1f;
            for (float t = 0f; t < 4f && v != null; t += Time.fixedDeltaTime) { lowest = Mathf.Min(lowest, v.transform.up.y); yield return new WaitForFixedUpdate(); }
            if (v != null) Plugin.Log.LogInfo(v.unitName + (lowest < -0.3f ? " was flipped over" : lowest < 0.5f ? " was thrown on its side" : " stayed upright") + (v.disabled ? " and died" : ""));
        }
    }
}
