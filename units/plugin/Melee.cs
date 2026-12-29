using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace TheBloom
{
    // Close combat of the land animals against vehicles. Small ones circle their prey, change direction and leap at it.
    // Big ones close in, headbutt it or stomp on the ground beside it. The Plower takes a run-up, rams a vehicle and heaves it over.
    internal class Melee : MonoBehaviour
    {
        // a whole body attack clip: length and moment of contact in seconds, and how far the body reaches forward in it
        private class Strike { public string clip; public float takes, hit, step; public bool stomp; }
        private class Kind
        {
            public float mass, circle, dash, keep, rest, bite, bites, shove, lift, impact, stomp, stride;
            public bool rams;
            public Strike[] strikes;
        }

        // bite is the penetration of one hit and bites the number of such hits in one attack, so that the damage over time equals the old gun
        private static readonly Dictionary<string, Kind> kinds = new Dictionary<string, Kind>
        {
            { "Bloom_Skitter", new Kind { mass = 6400f, circle = 8.5f, dash = 15f, keep = 7f, rest = 1.6f, bite = 420f, bites = 3f, shove = 0.8f, stride = 4.4f,
                strikes = new[] { new Strike { clip = "Lunge", takes = 0.8f, hit = 0.37f, step = 2f }, new Strike { clip = "Swipe", takes = 0.8f, hit = 0.4f, step = 1.2f }, new Strike { clip = "Lunge", takes = 0.8f, hit = 0.37f, step = 2f } } } },
            { "Bloom_Lobber", new Kind { mass = 10400f, circle = 3.5f, dash = 8f, keep = 6f, rest = 2.4f, bite = 420f, bites = 2f, shove = 1f, stride = 2.9f,
                strikes = new[] { new Strike { clip = "Lunge", takes = 0.93f, hit = 0.43f, step = 2f } } } },
            { "Bloom_Ironback", new Kind { mass = 42000f, circle = 3.2f, dash = 9f, keep = 4f, rest = 1.8f, bite = 900f, bites = 3f, shove = 4.5f, lift = 1.2f, impact = 6f, stomp = 9f, stride = 3.4f,
                strikes = new[] { new Strike { clip = "Headbutt", takes = 1.13f, hit = 0.53f, step = 2.8f }, new Strike { clip = "Stomp", takes = 1.33f, hit = 0.73f, step = 1.5f, stomp = true } } } },
            { "Bloom_Matron", new Kind { mass = 76000f, circle = 4.5f, dash = 10f, keep = 5f, rest = 2f, bite = 900f, bites = 4f, shove = 6f, lift = 2f, impact = 10f, stomp = 13f, stride = 4.1f,
                strikes = new[] { new Strike { clip = "Headbutt", takes = 1.33f, hit = 0.63f, step = 4f }, new Strike { clip = "Stomp", takes = 1.6f, hit = 0.9f, step = 1.5f, stomp = true } } } },
            { "Bloom_Tusker", new Kind { mass = 18000f, circle = 4f, dash = 10f, keep = 5f, rest = 1.8f, bite = 700f, bites = 3f, shove = 3f, lift = 1f, impact = 5f, stride = 2.8f,
                strikes = new[] { new Strike { clip = "Headbutt", takes = 1.13f, hit = 0.5f, step = 2.4f }, new Strike { clip = "Lunge", takes = 0.8f, hit = 0.4f, step = 2f } } } },
            { "Bloom_Plower", new Kind { mass = 52000f, dash = 27f, keep = 48f, bite = 700f, bites = 3f, shove = 9f, lift = 5.5f, impact = 35f, rams = true } },
        };
        private enum Mood { None, Circle, Close, Strike, Away, Turn, Charge, Toss, Through }

        private static readonly AccessTools.FieldRef<GroundVehicle, bool> wake = AccessTools.FieldRefAccess<GroundVehicle, bool>("resetStationary");
        private static readonly AccessTools.FieldRef<GroundVehicle, bool> anchor = AccessTools.FieldRefAccess<GroundVehicle, bool>("anchored");
        private GroundVehicle self;
        private Beast beast;
        private Kind kind;
        private Transform model;
        private Vector3 home;
        private Quaternion stand;
        private Gun jaws;
        private GroundVehicle prey;
        private Mood mood;
        private float since, nextLook, nextAttack, nextFlip, side = 1f, half, pitch, roll, nextWake;
        private Strike strike;
        private bool struck;
        private Vector3 line;
        private const float TossAt = 0.34f;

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
            if (self.disabled) { Leave(); Pose(0f, 0f, 1f); enabled = false; return; }
            if (!self.LocalSim || beast.Pour > 0f) { if (Busy) Leave(); return; }
            if (Time.time >= nextLook) { nextLook = Time.time + 0.4f; Look(); }
            if (prey == null || prey.disabled) { if (Busy) Leave(); Pose(0f, 0f, 0.15f); return; }
            if (mood == Mood.None) Go(kind.rams ? Mood.Turn : Mood.Circle);
            if (Time.time > nextWake) { nextWake = Time.time + 1f; wake(self) = true; }
            if (self.rb.isKinematic) return;
            if (transform.up.y < 0.5f) return;
            if (kind.rams) Ram(); else Fight();
        }

        private void Leave()
        {
            beast.Sidestep(0f, 1f);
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
            foreach (var g in Herd.Near(transform.position, far))
            {
                if (g.NetworkHQ == null || g.NetworkHQ == self.NetworkHQ || Mathf.Abs(g.transform.position.y - transform.position.y) > 25f) continue;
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
            float d = gap.magnitude, ring = Touch + kind.keep;
            switch (mood)
            {
                case Mood.Close:
                    // it runs in until its attack can reach
                    Drive(drift + to * kind.dash, to, 7f);
                    Pose(0f, 0f, 0.2f);
                    if (d < Touch + strike.step + 0.4f) { Go(Mood.Strike); beast.Act(strike.clip); }
                    else if (Age > 1.8f) Rest();
                    break;
                case Mood.Strike:
                    Drive(drift + to * Mathf.Clamp((d - Touch - strike.step) * 2f, -3f, 5f), to, Age < strike.hit ? 5f : 1.5f);
                    Pose(0f, 0f, 0.3f);
                    if (!struck && Age >= strike.hit)
                    {
                        if (strike.stomp) { struck = true; Stomp(); }
                        else if (d < Touch + strike.step + 2f) Hit(to);
                        else struck = true;
                    }
                    if (Age > strike.takes) Rest();
                    break;
                default:
                    if (Time.time > nextFlip) { nextFlip = Time.time + Random.Range(2.2f, 5f); if (Random.value < 0.55f) side = -side; }
                    // it swings nearer and farther while it circles, so a pack does not walk on one ring
                    float want = ring + Mathf.Sin(Time.time * 0.9f + self.persistentID.Id) * 2.5f;
                    float pull = Mathf.Clamp((d - want) * 1.4f, -kind.circle, kind.circle * 1.5f);
                    float slide = kind.circle * Mathf.Clamp01(1.3f - Mathf.Abs(d - want) / 14f);
                    Drive(drift + across * (side * slide) + to * pull + beast.Push * 0.5f, to, 5f);
                    beast.Sidestep(slide > kind.circle * 0.55f ? side : 0f, kind.stride);
                    Pose(0f, side * slide * 0.5f, 0.12f);
                    if (Time.time > nextAttack && d < ring + 5f && Vector3.Angle(transform.forward, to) < 40f)
                    {
                        strike = kind.strikes[Random.Range(0, kind.strikes.Length)];
                        beast.Sidestep(0f, 1f);
                        Go(Mood.Close);
                    }
                    break;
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
                    if (d > Touch + kind.keep || Age > 9f) Go(Mood.Turn);
                    break;
                case Mood.Turn:
                    if (d < Touch + 16f && Age < 0.1f) { Go(Mood.Away); break; }
                    Drive(transform.forward * 3f, to, 2.6f);

                    if (Vector3.Angle(transform.forward, to) < 9f && Age > 0.8f) { Go(Mood.Charge); line = to; beast.Act("Charge"); }
                    else if (Age > 6f) { side = -side; Go(Mood.Away); }
                    break;
                case Mood.Charge:
                    // it leads its prey and can only turn a little at full speed, so a vehicle that swerves late gets away
                    Vector3 aim = Flat(gap + drift * (d / kind.dash)).normalized;
                    float speed = Mathf.Min(kind.dash, 6f + Age * 11f);
                    line = Vector3.RotateTowards(line, aim, (d < 25f ? 14f : 40f) * Mathf.Deg2Rad * Time.fixedDeltaTime, 0f);
                    Drive(line * speed, line, 6f);
                    // the head goes down under the vehicle a moment before contact
                    if (d < Touch + speed * TossAt && Vector3.Angle(line, to) < 50f) { beast.Act("Toss"); Go(Mood.Toss); }
                    else if (Vector3.Dot(line, to) < 0f || Age > 14f) { beast.Act("Move"); Go(Mood.Through); }
                    break;
                case Mood.Toss:
                    Drive(line * Mathf.Max(Flat(self.rb.linearVelocity).magnitude, 14f), line, 6f);
                    if (d < Touch + 0.8f && Age > TossAt * 0.8f) { Hit(line); Go(Mood.Through); }
                    else if (Age > 0.7f) Go(Mood.Through);
                    break;
                default:
                    // it brakes while the head comes up
                    Drive(line * Mathf.Max(0f, 7f - Age * 9f), line, 3f);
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
            if (self.radarAlt < 2f) flat = Vector3.MoveTowards(flat, speed, (mood == Mood.Close || mood == Mood.Toss || mood == Mood.Through ? 60f : 26f) * Time.fixedDeltaTime);
            rb.linearVelocity = new Vector3(flat.x, now.y, flat.z);
            float yaw = Vector3.SignedAngle(Flat(transform.forward), face, Vector3.up) * Mathf.Deg2Rad;
            Vector3 spin = rb.angularVelocity;
            spin.y = Mathf.MoveTowards(spin.y, Mathf.Clamp(yaw * turn, -3.2f, 3.2f), 14f * Time.fixedDeltaTime);
            rb.angularVelocity = spin;
            beast.Stride = flat.magnitude;
        }

        // a little lean on top of the animation: pitch down is positive
        private void Pose(float nose, float lean, float quick)
        {
            pitch = Mathf.Lerp(pitch, nose, quick);
            roll = Mathf.Lerp(roll, lean, quick);
            if (model == null) return;
            model.localRotation = Quaternion.Euler(pitch, 0f, -roll) * stand;
            model.localPosition = home;
        }

        // one attack that lands
        private void Hit(Vector3 way)
        {
            if (struck) return;
            struck = true;
            Vector3 at = transform.position + way * half + Vector3.up * 0.5f;
            var part = Nearest(prey, at, out var on);
            Gore.Soil(new Vector3(on.x, prey.transform.position.y - prey.definition.spawnOffset.y, on.z), way, kind.shove > 2f ? 2f : 0.8f, 0.6f);
            if (!self.IsServer) return;
            // the push comes first: a vehicle that dies from the blow still goes over
            if (kind.shove > 0f) Shove(prey, way, on, 1f);
            if (kind.shove > 2f) Plugin.Log.LogInfo(self.unitName + " rammed " + prey.unitName + " at " + self.rb.linearVelocity.magnitude.ToString("0") + " m/s");
            if (kind.rams) StartCoroutine(Pass(prey));
            if (part != null) for (int i = 0; i < kind.bites && !prey.disabled; i++) part.TakeDamage(kind.bite, 0f, 1f, 0f, i == 0 ? kind.impact : 0f, self.persistentID);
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
                Shove(g, to.sqrMagnitude > 0.1f ? to.normalized : transform.forward, on, near * 0.8f);
                if (part != null) for (int i = 0; i < 2 && !g.disabled; i++) part.TakeDamage(kind.bite * 0.8f, 0f, 1f, 0f, kind.impact * near, self.persistentID);
            }
            Plugin.Log.LogInfo(self.unitName + " stomped, " + hurt + " vehicles in reach");
        }

        internal static UnitPart Nearest(Unit u, Vector3 from, out Vector3 on)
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
            if (v.rb == null) return;
            float share = kind.mass / (kind.mass + v.rb.mass), push = kind.shove * share * 1.5f * power, lift = kind.lift * share * 1.5f * power;
            wake(v) = true;
            Vector3 spin = Vector3.Cross(Vector3.up, way) * Mathf.Min(lift * 0.7f, 4.2f);
            // the plow gets under one side and heaves: three of four light vehicles go over, wherever they were hit
            float heave = 0f;
            if (kind.rams && v.rb.mass < 45000f && Random.value < 0.75f)
            {
                Vector3 along = Flat(v.transform.forward).normalized;
                float hand = Vector3.Dot(along, spin);
                heave = (Mathf.Abs(hand) > 0.4f ? Mathf.Sign(hand) : Random.value < 0.5f ? -1f : 1f) * 2.9f;
                lift = Mathf.Max(lift, 5f);
                spin = Vector3.zero;
            }
            Plugin.Self.StartCoroutine(Throw(v, way * push + Vector3.up * lift, spin, heave, power > 0.3f && push > 1.5f));
        }

        // a parked vehicle is frozen by the game and needs a moment to come loose
        internal static IEnumerator Throw(GroundVehicle v, Vector3 speed, Vector3 spin, float heave, bool report)
        {
            // and one that was told to hold its position is anchored to the ground until it gets an order
            bool parked = v.rb.isKinematic;
            for (int i = 0; i < 12 && v != null && v.rb.isKinematic; i++) { anchor(v) = false; wake(v) = true; yield return new WaitForFixedUpdate(); }
            if (v == null || v.rb.isKinematic) yield break;
            if (report) RightingPatch.Tumble(v, 7f);
            v.rb.AddForce(speed, ForceMode.VelocityChange);
            v.rb.AddTorque(spin, ForceMode.VelocityChange);
            if (!report) yield break;
            float lowest = 1f, fastest = 0f, highest = 0f, floor = v.transform.position.y;
            string how = $" (heave {heave:0.0}, parked {parked}, {v.rb.mass / 1000f:0} t, start {v.transform.up.y:0.00}, speed {v.speed:0.0}";
            // the turn is kept up in the air until the vehicle is past its side, because wheels that still touch the ground would stop it
            for (float t = 0f; heave != 0f && t < 0.9f && v != null && !v.rb.isKinematic && v.transform.up.y > 0.05f; t += Time.fixedDeltaTime)
            {
                Vector3 axis = v.transform.forward;
                fastest = Mathf.Max(fastest, Mathf.Abs(Vector3.Dot(v.rb.angularVelocity, axis)));
                highest = Mathf.Max(highest, v.transform.position.y - floor);
                lowest = Mathf.Min(lowest, v.transform.up.y);
                v.rb.AddTorque(axis * (heave - Vector3.Dot(v.rb.angularVelocity, axis)) * 0.3f, ForceMode.VelocityChange);
                yield return new WaitForFixedUpdate();
            }
            if (v != null) how += $", turned {fastest:0.0} rad/s, rose {highest:0.0} m, upright {v.transform.up.y:0.00} after the heave, frozen {v.rb.isKinematic})";
            // thirty tons do not spin on: the roll gets slower past the side and stops on the roof, otherwise it would land on its wheels again
            for (float t = 0f; heave != 0f && t < 1.6f && v != null && !v.rb.isKinematic; t += Time.fixedDeltaTime)
            {
                Vector3 axis = v.transform.forward;
                float up = v.transform.up.y, want = up > -0.75f ? Mathf.Sign(heave) * 1.5f : 0f;
                lowest = Mathf.Min(lowest, up);
                v.rb.AddTorque(axis * (want - Vector3.Dot(v.rb.angularVelocity, axis)) * (up > -0.75f ? 0.12f : 0.25f), ForceMode.VelocityChange);
                if (up < -0.9f && t > 0.5f) break;
                yield return new WaitForFixedUpdate();
            }
            for (float t = 0f; t < 4f && v != null; t += Time.fixedDeltaTime) { lowest = Mathf.Min(lowest, v.transform.up.y); yield return new WaitForFixedUpdate(); }
            if (v != null) Plugin.Log.LogInfo(v.unitName + (lowest < -0.3f ? " was flipped over" : lowest < 0.5f ? " was thrown on its side" : " stayed upright") + (v.disabled ? " and died" : "") + $", ends {v.transform.up.y:0.00}" + how);
        }

        private Collider[] hide;

        private void Ignore(Collider other, bool on)
        {
            if (hide == null) hide = GetComponentsInChildren<Collider>();
            foreach (var c in hide) if (c != null && other != null && c != other) Physics.IgnoreCollision(c, other, on);
        }

        // it runs on under the vehicle it has just thrown, and does not climb it
        private IEnumerator Pass(GroundVehicle v)
        {
            var cols = v.GetComponentsInChildren<Collider>();
            foreach (var c in cols) Ignore(c, true);
            for (float t = 0f; v != null && !v.disabled && (t < 2f || Gap(v).magnitude < half + v.maxRadius + 3f) && t < 12f; t += 0.25f) yield return new WaitForSeconds(0.25f);
            if (v != null && !v.disabled) foreach (var c in cols) Ignore(c, false);
        }

        // The big ones step over dead vehicles and burnt out wrecks. They used to climb on top of them and get stuck there.
        private void OnCollisionEnter(Collision c)
        {
            if (kind == null || kind.mass < 20000f || c.collider == null || c.collider.sharedMaterial == GameAssets.i.terrainMaterial) return;
            var u = c.collider.GetComponentInParent<Unit>();
            if (u != null ? u is GroundVehicle && u.disabled : c.collider.attachedRigidbody == null && c.collider.bounds.size.magnitude < 16f && c.collider.transform.IsChildOf(Datum.origin)) Ignore(c.collider, true);
        }
    }

    // The game turns a tilted vehicle that stands still back onto its wheels, which also stopped every throw half way.
    // One that was just thrown is left alone for a few seconds and rights itself after that.
    [HarmonyPatch(typeof(GroundVehicle), "ApplyJobFields")]
    internal static class RightingPatch
    {
        private static readonly Dictionary<GroundVehicle, float> until = new Dictionary<GroundVehicle, float>();

        internal static void Tumble(GroundVehicle v, float seconds)
        {
            foreach (var gone in until.Where(p => p.Key == null || p.Value < Time.time).Select(p => p.Key).ToList()) until.Remove(gone);
            until[v] = Time.time + seconds;
        }

        // takes back exactly the turn the game has just added
        private static void Postfix(GroundVehicle __instance)
        {
            if (until.Count == 0 || !until.TryGetValue(__instance, out float end) || Time.time > end) return;
            var rb = __instance.rb;
            if (!__instance.enabled || rb.isKinematic || Mathf.Abs(__instance.speed) >= 1f || __instance.disabled || Vector3.Dot(__instance.transform.up, Vector3.up) >= 0.8f) return;
            Vector3 axis = Vector3.Dot(__instance.transform.right, Vector3.up) > 0f ? -__instance.transform.forward : __instance.transform.forward;
            rb.AddTorque(-axis * (0.3f - __instance.transform.InverseTransformDirection(rb.angularVelocity).z), ForceMode.VelocityChange);
        }
    }
}
