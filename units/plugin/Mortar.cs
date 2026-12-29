using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace TheBloom
{
    // The Bloom's artillery. A reef with several throats that coughs up big glowing globs of acid. They climb in a high arc, take half a minute
    // to arrive, can be seen all the way and can be shot down. Where one lands the ground stays covered in acid for a while.
    internal class Mortar : MonoBehaviour
    {
        internal const string Key = "Bloom_Mortar", Glob = "Bloom_MortarGlob";
        private const float MostRange = 8000f, LeastRange = 700f, Steep = 58f, Swell = 1.5f, Feels = 5000f;
        private Building unit;
        private readonly List<Transform> mouths = new List<Transform>();
        private readonly List<Vector3> aimed = new List<Vector3>();

        private IEnumerator Start()
        {
            unit = GetComponent<Building>();
            foreach (var t in GetComponentsInChildren<Transform>(true)) if (t.name.StartsWith("muzzle_")) mouths.Add(t);
            if (mouths.Count == 0) { Plugin.Log.LogError(Key + " has no muzzles"); yield break; }
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) yield break;
            var s = HiveSettings.Read(unit.SavedUnit as SavedBuilding) ?? HiveSettings.Default(Key);
            var told = WaveSwitch.Of(unit);
            if (s["hold"] != 0) told.On = false;
            told.Finished = true; // it sends no animals
            yield return new WaitForSeconds(s["first"] + Random.Range(0f, 4f));
            while (unit != null && !unit.disabled)
            {
                if (!told.On && told.Extra == 0) { yield return new WaitForSeconds(1f); continue; }
                var prey = Pick(s["range"] * 1000f);
                if (prey == null) { yield return new WaitForSeconds(5f); continue; }
                if (told.Extra > 0) told.Extra--;
                yield return Salvo(prey, s["shots"]);
                yield return new WaitForSeconds(s["every"] * Random.Range(0.9f, 1.15f));
            }
        }

        // The densest group of slow ground targets that its side knows about. Targets hit by the last salvos come later, so the fire moves around.
        private Unit Pick(float range)
        {
            range = Mathf.Min(range, MostRange);
            var hq = unit.NetworkHQ;
            if (hq == null) return null;
            var seen = new List<Unit>();
            foreach (var u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq || !(u is GroundVehicle || u is Building || u is Ship) || u.speed > 22f) continue;
                float d = Flat(u.transform.position - transform.position).magnitude;
                if (d < LeastRange || d > range || (d > Feels && !hq.IsTargetBeingTracked(u))) continue; // near ones it feels through the ground, others have to be spotted
                seen.Add(u);
            }
            Unit best = null;
            float top = 0f;
            foreach (var u in seen)
            {
                float score = u is Building ? 0.6f : 1f;
                // the throats lean forward, so it would rather fire that way
                if (Vector3.Dot(Flat(u.transform.position - transform.position), transform.forward) < 0f) score *= 0.5f;
                foreach (var o in seen) if (o != u && (o.transform.position - u.transform.position).sqrMagnitude < 70f * 70f) score += 0.5f;
                foreach (var a in aimed) if ((a - u.GlobalPosition().AsVector3()).sqrMagnitude < 150f * 150f) score *= 0.45f;
                score *= Random.Range(0.8f, 1.2f);
                if (score > top) { top = score; best = u; }
            }
            return best;
        }

        private IEnumerator Salvo(Unit prey, int count)
        {
            if (!Encyclopedia.i.TryGetPrefab(Glob, out var prefab)) { Plugin.Log.LogError(Glob + " is not registered"); yield break; }
            aimed.Add(prey.GlobalPosition().AsVector3());
            if (aimed.Count > 3) aimed.RemoveAt(0);
            var spot = prey.GlobalPosition();
            float far = Flat(spot.ToLocalPosition() - transform.position).magnitude, scatter = Mathf.Lerp(14f, 55f, far / MostRange);
            for (int i = 0; i < count && unit != null && !unit.disabled; i++)
            {
                StartCoroutine(Cough(prefab, mouths[i % mouths.Count], prey, spot, scatter, i == 0 ? count : 0));
                yield return new WaitForSeconds(0.7f);
            }
            yield return new WaitForSeconds(Swell);
        }

        // one throat swells and lets go of a glob
        private IEnumerator Cough(GameObject prefab, Transform mouth, Unit prey, GlobalPosition spot, float scatter, int tell)
        {
            if (mouth == null) yield break;
            var anim = mouth.parent.GetComponentInChildren<Animator>();
            if (anim != null) anim.SetTrigger("cough");
            yield return new WaitForSeconds(Swell);
            // a broken heart takes its mouths with it
            if (unit == null || unit.disabled || mouth == null || !mouth.gameObject.activeInHierarchy) yield break;
            if (prey != null && !prey.disabled) spot = prey.GlobalPosition();
            Vector2 off = Random.insideUnitCircle * scatter;
            Vector3 p = mouth.position, goal = spot.ToLocalPosition() + new Vector3(off.x, 0f, off.y);
            if (!Arc(p, goal, out var speed, out float time)) yield break;
            // half the way it would need to lead a moving target, so that a driver who changes direction gets away
            if (prey != null && !prey.disabled && prey.rb != null) Arc(p, goal + Flat(prey.rb.linearVelocity) * time * 0.5f, out speed, out time);
            var m = NetworkSceneSingleton<Spawner>.i.SpawnMissile(prefab, p, Quaternion.LookRotation(speed), speed, null, unit);
            Soften(m);
            m.gameObject.AddComponent<BoulderFlight>().Begin(m, speed, null);
            Gore.Splat(p, 5f);
            Gore.Spores(p + speed.normalized * 4f, 2.2f);
            if (tell > 0) Plugin.Log.LogInfo($"{unit.unitName} fires {tell} globs, {Flat(goal - p).magnitude:0} m, {speed.magnitude:0} m/s, {time:0} s of flight");
        }

        // the speed that carries a glob to a place at the steep angle
        private static bool Arc(Vector3 from, Vector3 to, out Vector3 speed, out float time) => Arc(from, to, Steep, out speed, out time);

        // The bundle's glob carries a 40 kg blast that wrecked parked aircraft from the grass beside a taxiway (Nick 12-29): 8 kg now.
        // Ground vehicles inside the splash still burn in the acid pool.
        private const float GlobYield = 8f;
        private static readonly HarmonyLib.AccessTools.FieldRef<Missile, float> yieldOf = HarmonyLib.AccessTools.FieldRefAccess<Missile, float>("blastYield");
        internal static void Soften(Missile m) { if (m != null) yieldOf(m) = GlobYield; }

        internal static bool Arc(Vector3 from, Vector3 to, float steep, out Vector3 speed, out float time)
        {
            Vector3 flat = Flat(to - from);
            float x = flat.magnitude, a = steep * Mathf.Deg2Rad, g = -Physics.gravity.y, below = 2f * Mathf.Cos(a) * Mathf.Cos(a) * (x * Mathf.Tan(a) + from.y - to.y);
            speed = Vector3.zero;
            time = 0f;
            if (x < 1f || below <= 0f) return false;
            float v = Mathf.Sqrt(g * x * x / below);
            speed = flat / x * (v * Mathf.Cos(a)) + Vector3.up * (v * Mathf.Sin(a));
            time = x / (v * Mathf.Cos(a));
            return true;
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }

    // The look of a glob in flight, on every machine: it wobbles, drips and leaves a smear in the air.
    internal class GlobLook : MonoBehaviour
    {
        private Transform mesh;
        private Vector3 size;
        private float next, seed;
        private Missile m;

        private void Start()
        {
            m = GetComponent<Missile>();
            mesh = transform.Find("rock");
            if (mesh != null) size = mesh.localScale;
            seed = Random.value * 50f;
        }

        private void Update()
        {
            if (m == null || m.disabled) { if (mesh != null) mesh.gameObject.SetActive(false); enabled = false; return; }
            float w = 0.13f * Mathf.Sin(Time.time * 7f + seed);
            if (mesh != null) mesh.localScale = new Vector3(size.x * (1f - w), size.y * (1f + w), size.z * (1f - 0.5f * w));
            if (Time.time < next) return;
            next = Time.time + 0.06f;
            Gore.Trail(transform.position, m.rb != null ? m.rb.linearVelocity : Vector3.zero, 3.2f);
        }
    }

    // Acid on the ground after a glob has landed. It burns vehicles that stay in it, so a parked battery has to move.
    internal class AcidPool : MonoBehaviour
    {
        private const float Radius = 13f, Lasts = 24f, Bite = 380f;
        private float end, nextLook, nextBite;
        private PersistentID owner;
        private FactionHQ side;

        internal static void Make(Vector3 at, Missile from)
        {
            if (!Ground.Find(at, out var hit) || Mathf.Abs(hit.point.y - at.y) > 12f || WaterManager.IsUnderWater(hit.point, out _)) return;
            var g = new GameObject("Bloom acid pool");
            g.transform.SetParent(Datum.origin, false);
            g.transform.position = hit.point;
            var p = g.AddComponent<AcidPool>();
            p.end = Time.time + Lasts;
            p.owner = from.ownerID;
            p.side = from.NetworkHQ;
            if (!GameManager.IsHeadless) p.Pour(hit.normal);
        }

        private readonly List<Transform> puddles = new List<Transform>();
        private readonly List<Vector3> sizes = new List<Vector3>();

        // The puddle is a handful of globs pressed flat onto the ground, so it has the colour and the glow of the shot.
        private void Pour(Vector3 up)
        {
            if (!Encyclopedia.i.TryGetPrefab(Mortar.Glob, out var glob) || glob.transform.Find("rock") == null) return;
            for (int i = 0; i < 9; i++)
            {
                Vector2 o = i == 0 ? Vector2.zero : (Vector2)(Quaternion.Euler(0f, 0f, i * 45f + Random.Range(-15f, 15f)) * Vector2.right) * Radius * Random.Range(0.4f, 0.75f);
                if (!Ground.Find(transform.position + new Vector3(o.x, 0f, o.y), out var hit)) continue;
                var h = new GameObject("puddle").transform;
                h.SetParent(transform, false);
                h.position = hit.point;
                var look = Instantiate(glob.transform.Find("rock").gameObject, h, false);
                look.SetActive(true);
                foreach (var c in look.GetComponentsInChildren<Collider>()) Destroy(c);
                var all = look.GetComponentsInChildren<Renderer>();
                if (all.Length == 0) return;
                var b = all[0].bounds;
                foreach (var one in all) { b.Encapsulate(one.bounds); one.enabled = true; one.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
                look.transform.position += h.position - b.center;
                float wide = i == 0 ? Radius * 1.1f : Radius * Random.Range(0.35f, 0.75f);
                h.rotation = Quaternion.FromToRotation(Vector3.up, hit.normal) * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
                puddles.Add(h);
                sizes.Add(new Vector3(wide / Mathf.Max(b.size.x, 0.1f), Random.Range(0.5f, 0.9f) / Mathf.Max(b.size.y, 0.1f), wide * Random.Range(0.8f, 1.2f) / Mathf.Max(b.size.z, 0.1f)));
                h.localScale = Vector3.zero;
            }
        }

        private void Update()
        {
            if (Time.time > end) { Destroy(gameObject); return; }
            // it spreads within half a second and dries up at the end, with a slow heave on top
            float age = Lasts - (end - Time.time), spread = Mathf.Sqrt(Mathf.Clamp01(age / 0.5f)) * Mathf.Clamp01((end - Time.time) / 3f);
            for (int i = 0; i < puddles.Count; i++)
            {
                float heave = 1f + 0.25f * Mathf.Sin(Time.time * 2.6f + i * 1.7f);
                puddles[i].localScale = new Vector3(sizes[i].x * spread, sizes[i].y * heave * Mathf.Min(spread * 1.5f, 1f), sizes[i].z * spread);
            }
            float left = Mathf.Clamp01((end - Time.time) / Lasts);
            if (Time.time > nextLook)
            {
                nextLook = Time.time + 0.12f;
                Vector2 o = Random.insideUnitCircle * Radius * Mathf.Lerp(0.5f, 1f, left);
                Vector3 at = transform.position + new Vector3(o.x, 0f, o.y);
                if (Ground.Find(at, out var hit)) Gore.Fizz(hit.point, 2.6f);
            }
            if (Time.time < nextBite) return;
            nextBite = Time.time + 1f;
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
            foreach (var u in UnitRegistry.allUnits.ToArray())
            {
                if (!(u is GroundVehicle v) || v.disabled || v.NetworkHQ == side || (v.transform.position - transform.position).sqrMagnitude > (Radius + 2f) * (Radius + 2f)) continue;
                var part = v.partLookup.FirstOrDefault(q => q != null && !q.IsDetached());
                if (part != null) part.TakeDamage(Bite, 0f, 1f, 0f, 0f, owner);
            }
        }
    }
}
