using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom
{
    // Brings a Bloom unit into view when it joins a running mission. Animals run out of a hive's mouth or dig out of the ground,
    // swimmers come up from below, flyers unfold out of a cloud of spores, and hives and buildings push up through the soil.
    // The big land animals grow in an egg that bursts. They are inside it from the start, so whoever shoots the egg kills them.
    // Only the picture moves. The unit itself stands at its final place from the first moment.
    internal class Emerge : MonoBehaviour
    {
        private enum Way { Pour, Dig, Climb, Swim, Fly, Launch, Grow, Egg }
        private class Piece { public Transform t; public Vector3 home, size; public Quaternion turn; }

        private readonly List<Piece> pieces = new List<Piece>();
        private readonly List<Gun> guns = new List<Gun>();
        private Unit unit;
        private Beast beast;
        private Way way;
        private Transform hive;
        private Vector3 mouth;
        private float began, takes, deep, nextPuff, seed;
        private const float Ripe = 11f, Unfold = 1.1f, HuskStays = 15f;
        private GameObject egg;
        private Animator eggAnim;
        private float eggSize;
        private bool burst, climbing;
        private Animator body;
        private const float HoleFirst = 0.55f, ClimbRate = 0.75f;

        internal static void On(Unit u)
        {
            string key = u.definition != null ? u.definition.jsonKey : null;
            if (key == null || !key.StartsWith("Bloom_") || Flyer.IsCarrier(u) || u is Missile || Time.timeSinceLevelLoad < 5f || !MissionManager.IsRunning || u.GetComponent<Emerge>() != null) return;
            var e = u.gameObject.AddComponent<Emerge>();
            e.unit = u;
            e.Begin();
        }

        private void Begin()
        {
            began = Time.time;
            seed = Random.value * 20f;
            if (unit is Building)
            {
                way = Way.Grow;
                deep = unit.definition.height * 1.05f + 1f;
                takes = Mathf.Clamp(unit.definition.height * 0.35f, 3f, 6f);
                // props have their own growth, and lights stay where they are
                foreach (Transform t in transform) if (!t.name.EndsWith("_exit") && !t.name.EndsWith("_spawn") && t.name != "props" && t.name != "ImpactRim" && t.GetComponentInChildren<Renderer>(true) != null) Take(t);
            }
            else
            {
                var model = transform.Find("model");
                if (model == null) { Destroy(this); return; }
                Take(model);
                foreach (var g in GetComponentsInChildren<Gun>()) { g.Safety = true; guns.Add(g); }
                float len = unit.definition.length;
                if (unit is Ship) { way = Way.Swim; takes = 4f; deep = len * 0.45f; }
                else if (unit is Aircraft)
                {
                    hive = Opening(out mouth);
                    if (hive != null) Plugin.Log.LogInfo(unit.unitName + " leaves the rookery by " + hive.name);
                    way = hive != null ? Way.Launch : Way.Fly;
                    takes = hive == null ? 1.4f : Plugin.Is(unit, "Bloom_GreatSkate") ? 2.4f : 3.2f;
                }
                else
                {
                    beast = Beast.Of(unit);
                    hive = Opening(out mouth) ?? Mouth(out mouth);
                    if ((Plugin.Is(unit, "Bloom_Matron") || Plugin.Is(unit, "Bloom_Plower") || Plugin.Is(unit, Roost.Key) || Plugin.Is(unit, "Bloom_Ironback")) && hive?.name.EndsWith("_spawn") != true && !AtDoor() && Lay()) { way = Way.Egg; takes = Ripe + Unfold; Show(0f); return; }
                    way = hive != null ? Way.Pour : Way.Dig;
                    takes = way == Way.Pour ? Mathf.Clamp((transform.position - hive.TransformPoint(mouth)).magnitude / 13f, 1.2f, 8f) : 1.8f + len * 0.06f;
                    deep = unit.definition.height * 1.15f + 0.5f;
                    if (way == Way.Dig && Hole()) { Show(0f); return; }
                }
                if (way == Way.Fly) for (int i = 0; i < 3; i++) Gore.Spores(transform.position + Random.insideUnitSphere * len * 0.3f, len * 0.16f);
            }
            if (pieces.Count == 0) { Release(); return; }
            Show(0f);
        }

        private void Take(Transform t) => pieces.Add(new Piece { t = t, home = t.localPosition, turn = t.localRotation, size = t.localScale });

        // one that the depot has just pushed out would block the way for the rest of the convoy with its egg
        private bool AtDoor()
        {
            foreach (var u in UnitRegistry.allUnits)
                if (u is Building && !u.disabled && u.TryGetComponent<VehicleDepot>(out _) && Mathf.Abs(Vector3.Distance(transform.position, u.transform.position + u.transform.forward * 21f)) < 9f) return true;
            return false;
        }

        // the ground breaks open first, then the animal climbs out of the hole with its own animation
        private bool Hole()
        {
            body = GetComponentInChildren<Animator>();
            AnimationClip clip = null;
            if (body != null && body.runtimeAnimatorController != null) foreach (var c in body.runtimeAnimatorController.animationClips) if (c.name == "Emerge") clip = c;
            if (clip == null || !Encyclopedia.i.TryGetPrefab("Bloom_Skitter", out var kit) || kit.transform.Find("burrow") == null || !Ground.Find(transform.position, out var hit)) return false;
            var hole = Instantiate(kit.transform.Find("burrow").gameObject, hit.point, Quaternion.FromToRotation(Vector3.up, hit.normal) * Quaternion.Euler(0f, seed * 90f, 0f), Datum.origin);
            hole.transform.localScale = Vector3.one * Mathf.Clamp(Mathf.Max(unit.definition.width * 1.2f, unit.definition.length * 0.55f) / 9f, 0.5f, 2f);
            hole.SetActive(true);
            way = Way.Climb;
            takes = HoleFirst + clip.length / ClimbRate;
            hole.AddComponent<Burrow>().Open = takes + 3f;
            Bare(false);
            Plugin.Log.LogInfo(unit.unitName + " digs itself out");
            return true;
        }

        private void Climb(float k)
        {
            if (beast != null) beast.Pour = 0.1f;
            if (climbing || k * takes < HoleFirst) return;
            climbing = true;
            Bare(true);
            body.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            body.speed = ClimbRate;
            body.Play("Emerge", 0, 0f);
            body.Update(0f);
        }

        private bool Lay()
        {
            if (!Encyclopedia.i.TryGetPrefab("Bloom_Skitter", out var kit) || kit.transform.Find("egg") == null || !Ground.Find(transform.position, out var hit)) return false;
            egg = Instantiate(kit.transform.Find("egg").gameObject, hit.point, Quaternion.Euler(0f, seed * 90f, 0f), Datum.origin);
            egg.SetActive(true);
            eggAnim = egg.GetComponentInChildren<Animator>();
            // the model is 6 m tall
            eggSize = Mathf.Max(unit.definition.height * 1.25f, unit.definition.length * 0.6f) / 6f;
            Bare(false);
            return true;
        }

        private void Bare(bool on)
        {
            foreach (var p in pieces) if (p.t != null) foreach (var r in p.t.GetComponentsInChildren<Renderer>(true)) r.enabled = on;
        }

        private void Ripen(float k)
        {
            float age = k * takes, ripe = age / Ripe;
            if (!burst)
            {
                if (ripe >= 1f) { Pop(); return; }
                float grow = Mathf.SmoothStep(0.06f, 1f, Mathf.Clamp01(ripe * 1.25f)), beat = Mathf.Lerp(0.02f, 0.07f, ripe) * Mathf.Sin(Time.time * Mathf.Lerp(3f, 16f, ripe * ripe));
                if (egg != null) egg.transform.localScale = new Vector3(1f + beat, 1f - beat * 0.7f, 1f + beat) * (eggSize * grow);
                if (eggAnim != null) eggAnim.speed = Mathf.Lerp(0.7f, 3f, ripe);
                return;
            }
            float open = Mathf.Clamp01((age - Ripe) / Unfold), e = 1f - (1f - open) * (1f - open);
            foreach (var p in pieces)
            {
                if (p.t == null) continue;
                p.t.localScale = p.size * Mathf.Lerp(0.72f, 1f, e);
                p.t.SetPositionAndRotation(p.t.parent.TransformPoint(p.home) + Vector3.up * (Mathf.Sin(open * Mathf.PI) * 0.8f), Quaternion.AngleAxis(-22f * (1f - e), transform.right) * (p.t.parent.rotation * p.turn));
            }
        }

        // the goo and the mist cover the moment in which the animal appears
        private void Pop()
        {
            if (burst) return;
            burst = true;
            Bare(true);
            Plugin.Log.LogInfo("Egg of " + unit.unitName + (unit.disabled ? " was shot open" : " burst"));
            Gore.EggBurst(transform.position + Vector3.up * (unit.definition.height * 0.35f), 6f * eggSize);
            if (egg == null) return;
            egg.transform.localScale = Vector3.one * eggSize;
            if (eggAnim != null) { eggAnim.speed = 1f; eggAnim.SetTrigger("burst"); }
            var pop = egg.GetComponent<AudioSource>();
            if (pop != null) pop.Play();
            egg.AddComponent<Husk>().Stay = HuskStays;
            egg = null;
        }

        private void FixedUpdate()
        {
            if ((way != Way.Egg || burst) && way != Way.Climb || !enabled || unit == null || !unit.LocalSim || unit.rb == null || unit.rb.isKinematic) return;
            unit.rb.linearVelocity = new Vector3(0f, unit.rb.linearVelocity.y, 0f);
        }

        // the tunnel of a warren or a rookery that this animal has just come out of, as a point inside that looks the way out
        private Transform Opening(out Vector3 at)
        {
            at = default;
            Transform best = null;
            float near = unit is Aircraft ? 45f : 40f;
            foreach (var u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ != unit.NetworkHQ || !(unit is Aircraft ? Plugin.Is(u, HiveSettings.Rookery) : Plugin.Is(u, HiveSettings.Warren) || Plugin.Is(u, HiveSettings.Nest))) continue;
                foreach (Transform t in u.transform)
                {
                    if (!t.name.EndsWith("_exit") || unit is Aircraft && !t.name.StartsWith(unit.definition.jsonKey.Substring(6))) continue;
                    Vector3 to = transform.position - t.position;
                    if (to.magnitude >= near || to.magnitude > 3f && Vector3.Angle(to, t.forward) > 80f) continue;
                    near = to.magnitude;
                    best = u.transform.Find(t.name.Replace("_exit", "_spawn"));
                }
            }
            return best;
        }

        // the mouth of a hive or nest of the same side that this animal stands in front of
        private Transform Mouth(out Vector3 at)
        {
            at = default;
            foreach (var u in UnitRegistry.allUnits)
            {
                bool big = Plugin.Is(u, "Bloom_Hive");
                if (u == null || u.disabled || u.NetworkHQ != unit.NetworkHQ || !big) continue;
                Vector3 to = transform.position - u.transform.position;
                to.y = 0f;
                if (to.magnitude > u.definition.length * 0.5f + 42f || Vector3.Angle(to, u.transform.forward) > 62f) continue;
                at = new Vector3(0f, 0f, big ? 9f : 5f);
                return u.transform;
            }
            return null;
        }

        private void LateUpdate()
        {
            float k = (Time.time - began) / takes;
            if (unit == null || unit.disabled || k >= 1f) { Release(); return; }
            Show(k);
            if (way == Way.Egg || way == Way.Climb && k > 0.7f) return;
            if (Time.time >= nextPuff) { nextPuff = Time.time + 0.08f; Throw(k); }
        }

        private void Show(float k)
        {
            if (way == Way.Egg) { Ripen(k); if (beast != null) beast.Pour = burst ? 0f : 0.1f; return; }
            if (way == Way.Climb) { Climb(k); return; }
            float e = 1f - Mathf.Pow(1f - k, way == Way.Pour ? 1.3f : 2.2f), left = 1f - e;
            float shake = (way == Way.Grow || way == Way.Dig) ? left * 0.25f : 0f, t = Time.time * 23f + seed;
            Vector3 shiver = new Vector3(Mathf.Sin(t) * shake, 0f, Mathf.Cos(t * 1.3f) * shake);
            foreach (var p in pieces)
            {
                if (p.t == null) continue;
                Vector3 home = p.t.parent.TransformPoint(p.home), at = home;
                Quaternion turn = p.t.parent.rotation * p.turn;
                switch (way)
                {
                    case Way.Pour:
                        if (hive == null) break;
                        at = Vector3.Lerp(hive.TransformPoint(mouth) + (home - transform.position), home, e);
                        if (Ground.Find(at, out var floor) && Ground.Find(transform.position, out var stand)) at.y = home.y + floor.point.y - stand.point.y;
                        if (beast != null) beast.Pour = left > 0.02f ? 9f : 0f;
                        p.t.localScale = p.size * Mathf.Lerp(0.7f, 1f, Mathf.Clamp01(k * 3f));
                        break;
                    case Way.Dig:
                        at = home + Vector3.down * (deep * left) + shiver;
                        turn = Quaternion.AngleAxis(-38f * left, transform.right) * turn;
                        if (beast != null) beast.Pour = left > 0.05f ? 5f : 0f;
                        break;
                    case Way.Swim:
                        at = home + Vector3.down * (deep * left) - transform.forward * (deep * 0.5f * left);
                        turn = Quaternion.AngleAxis(-32f * left, transform.right) * turn;
                        break;
                    case Way.Launch:
                        // it gathers speed on the way out and joins its real place in the air
                        if (hive == null) break;
                        e = k * k * (3f - 2f * k);
                        at = Vector3.Lerp(hive.position, home, e);
                        turn = Quaternion.Slerp(Quaternion.LookRotation(hive.forward, hive.up) * p.turn, turn, Mathf.Clamp01(k * 1.6f));
                        p.t.localScale = p.size * Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(k * 2.5f));
                        break;
                    case Way.Fly:
                        p.t.localScale = p.size * Mathf.Lerp(0.15f, 1f, e);
                        continue;
                    case Way.Grow:
                        at = home + Vector3.down * (deep * left) + shiver;
                        break;
                }
                p.t.SetPositionAndRotation(at, turn);
            }
        }

        private void Throw(float k)
        {
            if (k > 0.85f || pieces[0].t == null) return;
            float wide = Mathf.Max(unit.definition.width * 0.5f, 1.5f), power = 1f - k;
            Vector3 at = transform.position;
            if (way == Way.Swim)
            {
                at.y = Datum.LocalSeaY + 0.3f;
                for (int i = 0; i < 5; i++) Gore.Spray(at + transform.forward * Random.Range(-0.4f, 0.4f) * unit.definition.length + transform.right * Random.Range(-1f, 1f) * wide, wide * 0.5f, power);
                return;
            }
            if (way == Way.Fly) return;
            if (way == Way.Launch)
            {
                if (hive == null || k > 0.5f) return;
                Gore.Spores(hive.position + Random.insideUnitSphere * wide * 0.4f, wide * 0.35f);
                Gore.Drip(hive.position, hive.forward * 9f, 2.5f, k < 0.25f);
                return;
            }
            if (way == Way.Pour)
            {
                if (hive == null || k > 0.35f) return;
                at = hive.TransformPoint(mouth);
                wide = 3f;
                Gore.Drip(at + Vector3.up * 2f, hive.forward * 6f, 2.5f, false);
                Gore.Drip(at + Vector3.up * 3f, hive.forward * 5f, 2.5f, true);
            }
            if (!Ground.Find(at, out var hit)) return;
            int n = way == Way.Grow ? 7 : 3;
            for (int i = 0; i < n; i++)
            {
                Vector2 c = Random.insideUnitCircle.normalized * wide * Random.Range(0.6f, 1.1f);
                Vector3 p = hit.point + new Vector3(c.x, 0.2f, c.y);
                Gore.Soil(p, new Vector3(c.x, 0f, c.y).normalized, Mathf.Clamp(wide * 0.3f, 0.8f, 4f), power);
                Gore.Dust(p, Mathf.Clamp(wide * 0.7f, 2f, 9f));
            }
        }

        private void OnDestroy() { if (egg != null) Destroy(egg); }

        private void Release()
        {
            if (way == Way.Egg) Pop();
            if (body != null && way == Way.Climb) { Bare(true); body.speed = 1f; body.cullingMode = AnimatorCullingMode.CullCompletely; }
            foreach (var p in pieces)
            {
                if (p.t == null) continue;
                p.t.localPosition = p.home;
                p.t.localRotation = p.turn;
                p.t.localScale = p.size;
            }
            pieces.Clear();
            foreach (var g in guns) if (g != null) g.Safety = false;
            guns.Clear();
            if (beast != null) beast.Pour = 0f;
            enabled = false;
        }
    }

    // the hole falls in on itself once the animal has walked off
    internal class Burrow : MonoBehaviour
    {
        internal float Open;
        private float age;
        private bool shut;

        private void Update()
        {
            age += Time.deltaTime;
            if (!shut && age > Open) { shut = true; GetComponentInChildren<Animator>().SetTrigger("collapse"); }
            if (age > Open + 2.5f) Destroy(gameObject);
        }
    }

    // what is left of an egg lies open for a while and then sinks into the ground
    internal class Husk : MonoBehaviour
    {
        internal float Stay;
        private float age;

        private void Update()
        {
            age += Time.deltaTime;
            if (age < Stay) return;
            transform.position += Vector3.down * (transform.localScale.y * 0.5f * Time.deltaTime);
            if (age > Stay + 8f) Destroy(gameObject);
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    internal static class EmergePatch
    {
        private static void Postfix(Unit __instance)
        {
            Footing.On(__instance);
            Sprawl.On(__instance);
            if (Plugin.InGame && !GameManager.IsHeadless) Emerge.On(__instance);
        }
    }
}
