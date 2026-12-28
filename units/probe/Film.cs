using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using UnityEngine;

namespace BloomProbe
{
    // Test tool only. Start the game with -bloomfilm: flies a film camera through the Bloom demo and logs when each shot starts.
    [BepInPlugin("nick.nuclearoption.bloomfilm", "The Bloom Film TEST BUILD", "0.1.30")]
    [DefaultExecutionOrder(32000)]
    public class Film : BaseUnityPlugin
    {
        private Unit subject;
        private GlobalPosition anchor, eye, lookAt;
        private bool rolling, fixedEye, fresh, ride;
        private readonly HashSet<Unit> seen = new HashSet<Unit>();
        private float nextBirth;
        private float nextHole, nextLaunch, nextGreat;
        private int greatTurn;
        private int skateTurn;
        private Unit toward;
        private Vector3 offset;
        private float yawRate, lift, lens, startYaw, shotStart;
        private Vector3 aimVel;
        private float nextHide;
        private Type canvas;
        private readonly HashSet<Unit> shownDead = new HashSet<Unit>();

        private void Awake()
        {
            if (!Environment.GetCommandLineArgs().Contains("-bloomfilm") || Environment.GetCommandLineArgs().Contains("-bloomflood")) { enabled = false; return; }
            Application.runInBackground = true;
            canvas = Type.GetType("UnityEngine.Canvas, UnityEngine.UIModule");
            StartCoroutine(Script());
        }

        private static IEnumerable<Unit> All(string key) => UnitRegistry.allUnits.Where(u => u != null && !u.disabled && u.definition != null && u.definition.jsonKey == key);
        private static bool Bloom(Unit u) => u is GroundVehicle && !u.disabled && u.definition != null && u.definition.jsonKey.StartsWith("Bloom_");
        private static float FoeGap(Unit u)
        {
            float d = 99999f;
            foreach (var o in UnitRegistry.allUnits) if (o is GroundVehicle && !o.disabled && o.NetworkHQ != null && o.NetworkHQ != u.NetworkHQ) d = Mathf.Min(d, (o.transform.position - u.transform.position).magnitude);
            return d;
        }

        // direction is relative to the subject's heading: +z ahead of it, +x to its right
        private void Shoot(string name, Unit u, Vector3 dir, float dist, float up, float fov, float turn)
        {
            if (SideCam.On) SideCam.Name(name);
            subject = u; startYaw = u.transform.eulerAngles.y; offset = dir.normalized * dist; lift = up; lens = fov; yawRate = turn; fixedEye = false; ride = false; toward = null; fresh = true; shotStart = Time.time; rolling = true;
            Logger.LogInfo($"FILM {DateTime.Now:HH:mm:ss.fff} t{Time.timeSinceLevelLoad:0.0} {name}");
        }

        private void LateUpdate()
        {
            if (!rolling || CameraStateManager.i == null || CameraStateManager.i.mainCamera == null) return;
            if (!SideCam.On && Time.unscaledTime > nextHide)
            {
                nextHide = Time.unscaledTime + 0.25f;
                foreach (var c in FindObjectsByType(canvas, FindObjectsSortMode.None).Cast<Behaviour>()) if (c.enabled && Convert.ToInt32(canvas.GetProperty("renderMode").GetValue(c)) != 2) c.enabled = false;
            }
            if (subject != null) anchor = subject.transform.position.ToGlobalPosition();
            Vector3 a = anchor.ToLocalPosition() + Vector3.up * lift;
            Vector3 aim = fresh || subject is Missile ? a : Vector3.SmoothDamp(lookAt.ToLocalPosition(), a, ref aimVel, 0.12f, 9999f, Time.deltaTime);
            if (fresh) aimVel = Vector3.zero;
            lookAt = aim.ToGlobalPosition();
            // some shots stay behind or ahead of a turning flyer
            if (ride && subject != null) startYaw = Mathf.LerpAngle(startYaw, subject.transform.eulerAngles.y, 1f - Mathf.Exp(-2.5f * Time.deltaTime));
            Vector3 e;
            if (fixedEye) e = eye.ToLocalPosition();
            else
            {
                // a chase is seen along the line to the prey, so both are in the picture
                Vector3 line = toward != null ? toward.transform.position - aim : Vector3.zero;
                if (line.magnitude > 15f) e = aim + Quaternion.LookRotation(line) * offset;
                else e = aim + Quaternion.Euler(0f, startYaw + yawRate * (Time.time - shotStart), 0f) * offset;
                if (Physics.Raycast(e + Vector3.up * 80f, Vector3.down, out var h, 300f, PhysicsLayers.StaticsMask) && e.y < h.point.y + 1f) e.y = h.point.y + 1f;
            }
            // never inside a rock, and with a free view: it rises until it is clear
            if (!(subject is Aircraft) && !(subject is Missile))
                // a ray does not notice a rock it starts in, so the second half of the view is checked from the subject outward
                for (int i = 0; i < 14 && (Physics.CheckSphere(e, 4f, PhysicsLayers.StaticsMask) || Physics.Raycast(e, aim - e, Mathf.Min((aim - e).magnitude * 0.5f, 60f), PhysicsLayers.StaticsMask) || Physics.Linecast(Vector3.Lerp(aim, e, 0.4f), e, PhysicsLayers.StaticsMask)); i++) e += Vector3.up * 6f;
            // never inside an animal or a tank
            foreach (var o in UnitRegistry.allUnits)
            {
                if (o == null || o == subject || o.definition == null || !(o is GroundVehicle)) continue;
                Vector3 gap = e - o.transform.position;
                if (new Vector2(gap.x, gap.z).magnitude < o.definition.length * 0.55f + 1f) e.y = Mathf.Max(e.y, o.transform.position.y + o.definition.height + 2f);
            }
            fresh = false;
            if (SideCam.On) { SideCam.Place(e, Quaternion.LookRotation(aim - e), lens); return; }
            var cam = CameraStateManager.i.mainCamera;
            cam.transform.SetPositionAndRotation(e, Quaternion.LookRotation(aim - e));
            cam.fieldOfView = lens;
        }

        private float nextMountain;
        private int mountainTurn;
        private static bool Flinging(Unit u) => u != null && u.GetComponentsInChildren<Animator>().Any(a => a.GetCurrentAnimatorStateInfo(0).IsName("Fling") || a.IsInTransition(0) && a.GetNextAnimatorStateInfo(0).IsName("Fling"));
        private int airTurn, roostTurn;
        private readonly Dictionary<Unit, float> deadAt = new Dictionary<Unit, float>();
        private void Update()
        {
            foreach (var u in UnitRegistry.allUnits)
                if (u != null && u.disabled && (u is GroundVehicle || u is Aircraft) && u.definition != null && u.definition.jsonKey.StartsWith("Bloom_") && !deadAt.ContainsKey(u)) deadAt[u] = Time.time;
        }
        private bool FreshDead() => deadAt.Any(d => d.Key != null && Time.time - d.Value < 0.15f && !shownDead.Contains(d.Key));
        private Unit NewDead()
        {
            var u = deadAt.Where(d => d.Key != null && Time.time - d.Value < 0.15f && !shownDead.Contains(d.Key)).Select(d => d.Key).FirstOrDefault();
            if (u != null) shownDead.Add(u);
            return u;
        }

        // the crumble mission: goes from building to building and kills each one in front of the camera
        private IEnumerator Demolish()
        {
            yield return new WaitForSeconds(9f);
            var all = UnitRegistry.allUnits.Where(u => u is Building && !u.disabled && u.definition != null && u.definition.jsonKey.StartsWith("Bloom_")).OrderBy(u => u.UniqueName).ToList();
            Logger.LogInfo("DEMOLISH " + string.Join(", ", all.Select(u => u.UniqueName)));
            foreach (var u in all)
            {
                if (u == null || u.disabled) continue;
                string id = u.UniqueName;
                float len = Mathf.Max(u.definition.length, u.definition.width, 12f), sg = id.GetHashCode() % 2 == 0 ? 1f : -1f;
                bool reef = u.transform.Cast<Transform>().Any(t => t.name.StartsWith("rock_")), close = id.Contains("close");
                if (reef) Shoot("fall " + id, u, new Vector3(0.6f * sg, close ? 0.16f : 0.3f, 1f), u.definition.jsonKey == "Bloom_Reef" ? 850f : close ? 190f : 360f, close ? 28f : 18f, 55f, 1.6f * sg);
                else Shoot("fall " + id, u, new Vector3(0.6f * sg, 0.25f, 1f), 12f + len * 1.7f, u.definition.height * 0.35f, 52f, 2f * sg);
                yield return new WaitForSeconds(3.5f);
                if (u == null) continue;
                var parts = u.GetComponentsInChildren<UnitPart>();
                if (id.Contains("piecewise"))
                    // rocks shot off one after another while the heart still stands
                    foreach (var p in parts.Where(p => p.name.StartsWith("rock_") && !p.name.StartsWith("rock_0") && !p.name.Contains("Outcrop")).Take(3)) { Hurt(p); yield return new WaitForSeconds(3.5f); }
                // the camera stays where it is, also when the building sinks away
                bool sea = u != null && u.definition.jsonKey == "Bloom_Reef";
                subject = null;
                Hurt(parts.FirstOrDefault(p => p != null && p.name.StartsWith("rock_0_")) ?? (u != null ? u.GetComponent<UnitPart>() : null));
                yield return null;
                Logger.LogInfo($"FELL {id} by damage: {u == null || u.disabled}");
                if (u != null && !u.disabled) u.Networkdisabled = true;
                float low = 999f, sum = 0f;
                int n = 0;
                for (float t = 0f; t < (sea ? 45f : reef ? 17f : 11f); t += Time.unscaledDeltaTime) { low = Mathf.Min(low, 1f / Mathf.Max(Time.unscaledDeltaTime, 0.001f)); sum += Time.unscaledDeltaTime; n++; yield return null; }
                Logger.LogInfo($"FPS {id} mean {n / sum:0} lowest {low:0}");
            }
            Logger.LogInfo("DEMOLISH done");
        }

        private static void Hurt(UnitPart p)
        {
            if (p != null) p.TakeDamage(1e6f, 1e6f, 1f, 0f, 0f, PersistentID.None);
        }

        private IEnumerator Script()
        {
            var rnd = new System.Random();
            int turn = 0;
            bool landed = false;
            while (true)
            {
                if (!MissionManager.IsRunning || CameraStateManager.i == null || !UnitRegistry.allUnits.Any(u => u != null && u.definition != null && u.definition.jsonKey.StartsWith("Bloom_"))) { rolling = false; landed = false; turn = 0; yield return new WaitForSecondsRealtime(0.5f); continue; }
                if (UnitRegistry.allUnits.Any(u => u is Building && u.UniqueName == "02 Warren piecewise")) { yield return Demolish(); while (MissionManager.IsRunning) yield return null; continue; }
                var fallen = NewDead();
                if (fallen != null)
                {
                    float big = Mathf.Max(fallen.definition.length, 6f);
                    Shoot("death " + fallen.definition.jsonKey, fallen, new Vector3(rnd.Next(2) * 2 - 1, 0.3f, 0.5f), fallen is Aircraft ? big * 2.2f : 9f + big * 1.3f, 1f, 52f, 4f);
                    yield return new WaitForSeconds(fallen is Aircraft ? 6f : 2.8f);
                    continue;
                }
                // the Roostback: past its head, up at the rock, along its flank, and every fourth time a chase if there is one
                var roosts = All("Bloom_Roostback").ToList();
                if (roosts.Count > 0 && (roostTurn++ % 4 != 3 || !All("Bloom_MissileSkate").Any()))
                {
                    float rs = rnd.Next(2) * 2 - 1;
                    var rb = roosts.OrderBy(o => All("Bloom_MissileSkate").Select(m => (m.transform.position - o.transform.position).magnitude).DefaultIfEmpty(9999f).Min() + rnd.Next(200)).First();
                    int kind = roostTurn % 4;
                    if (kind == 1) Shoot("roostback front", rb, new Vector3(0.7f * rs, 0.12f, 0.9f), 34f, 4f, 50f, 3f * rs);
                    else if (kind == 2) Shoot("roostback rock", rb, new Vector3(0.9f * rs, 0.3f, 0.35f), 26f, 8f, 55f, 4f * rs);
                    else Shoot("roostback wide", rb, new Vector3(0.8f * rs, 0.2f, 0.6f), 75f, 12f, 55f, 3f * rs);
                    for (float t = 0f; t < 11f && rb != null && !rb.disabled; t += Time.deltaTime) yield return null;
                    continue;
                }
                // the missile Skate: first from behind it with its prey ahead, then from in front of the prey
                var hunter1 = All("Bloom_MissileSkate").OfType<Missile>().Where(m => m.timeSinceSpawn > 0.3f && UnitRegistry.TryGetUnit(m.targetID, out var aimed) && !aimed.disabled && (aimed.transform.position - m.transform.position).magnitude < 1200f).OrderByDescending(m => m.timeSinceSpawn).FirstOrDefault();
                if (hunter1 != null && UnitRegistry.TryGetUnit(hunter1.targetID, out var prey1))
                {
                    float gap = (hunter1.transform.position - prey1.transform.position).magnitude, sg = rnd.Next(2) * 2 - 1;
                    if (gap < 260f && skateTurn++ % 2 == 1) { Shoot("skate from prey", prey1, new Vector3(0.45f * sg, 0.16f, 1f), Mathf.Max(prey1.definition.length, 12f) * 1.5f, 1f, 52f, 0f); ride = true; }
                    else { Shoot("skate chase " + gap.ToString("0"), hunter1, new Vector3(0.22f * sg, 0.2f, -1f), 13f, 1f, 50f, 0f); toward = prey1; }
                    for (float t = 0f; t < 10f && hunter1 != null && !hunter1.disabled && prey1 != null && !prey1.disabled; t += Time.deltaTime) yield return null;
                    yield return hunter1 == null || hunter1.disabled || prey1 == null || prey1.disabled ? new WaitForSeconds(2.5f) : null;
                    continue;
                }
                // the hole of an animal that digs itself out, and the nearest moment of a launch from the rookery
                var hole = GameObject.Find("burrow(Clone)");
                if (hole != null && Time.time > nextHole)
                {
                    nextHole = Time.time + 40f;
                    var digger = UnitRegistry.allUnits.Where(Bloom).OrderBy(o => (o.transform.position - hole.transform.position).sqrMagnitude).FirstOrDefault();
                    if (digger != null) { Shoot("burrow " + digger.definition.jsonKey, digger, new Vector3(0.5f * (rnd.Next(2) * 2 - 1), 0.45f, 1f), 11f + digger.definition.length * 1.1f, 0.5f, 52f, 0f); yield return new WaitForSeconds(7f); continue; }
                }
                var nestling = UnitRegistry.allUnits.FirstOrDefault(o => o is Aircraft && !o.disabled && o.GetComponent("Emerge") is Behaviour em && em.enabled);
                if (nestling != null && Time.time > nextLaunch)
                {
                    nextLaunch = Time.time + 25f;
                    var roost = All("Bloom_Rookery").FirstOrDefault();
                    if (roost != null) { Shoot("launch " + nestling.definition.jsonKey, roost, new Vector3(1f, 0.3f, 0.5f), 240f, 30f, 55f, 2f); yield return new WaitForSeconds(7f); continue; }
                }
                // the mortar reef: its throats, one glob on its way, the place where they come down, and a sprayer at work
                var mortar = All("Bloom_Mortar").FirstOrDefault();
                var sprayers = All("Bloom_AcidSprayer").ToList();
                if (mortar != null || sprayers.Count > 0)
                {
                    float gs = rnd.Next(2) * 2 - 1;
                    var globs = All("Bloom_MortarGlob").OfType<Missile>().ToList();
                    var late = globs.OrderByDescending(m => m.timeSinceSpawn).FirstOrDefault();
                    var spraying = sprayers.FirstOrDefault(o => o.GetComponentsInChildren<Turret>().Any(t => t.GetTarget() != null));
                    if (late != null && late.timeSinceSpawn < 4f) { Shoot("glob ride", late, new Vector3(0.35f * gs, 0.25f, -1f), 34f, 0f, 55f, 0f); ride = true; for (float t = 0f; t < 9f && late != null && !late.disabled; t += Time.deltaTime) yield return null; }
                    else if (late != null && late.timeSinceSpawn > 12f)
                    {
                        // where the glob comes down by its speed, and the vehicle that stands there
                        Vector3 gp = late.transform.position, gv = late.rb.linearVelocity;
                        float drop = (gv.y + Mathf.Sqrt(Mathf.Max(0f, gv.y * gv.y + 19.62f * (gp.y - Datum.LocalSeaY - 20f)))) / 9.81f;
                        Vector3 fallsAt = gp + new Vector3(gv.x, 0f, gv.z) * drop;
                        fallsAt.y = Datum.LocalSeaY + 20f;
                        var struck = UnitRegistry.allUnits.Where(o => o is GroundVehicle && !o.disabled && !Bloom(o)).OrderBy(o => (o.transform.position - fallsAt).sqrMagnitude).FirstOrDefault();
                        if (struck == null) { yield return null; continue; }
                        Shoot("glob impact " + struck.definition.jsonKey, struck, new Vector3(0.8f * gs, 0.28f, 0.7f), 75f, 6f, 55f, 2f * gs);
                        for (float t = 0f; t < 30f && All("Bloom_MortarGlob").Any(); t += Time.deltaTime) yield return null;
                        yield return new WaitForSeconds(6f);
                    }
                    else if (spraying != null) { Shoot("sprayer", spraying, new Vector3(0.7f * gs, 0.12f, -1f), 95f, 14f, 60f, 3f * gs); for (float t = 0f; t < 7f && spraying != null && !spraying.disabled; t += Time.deltaTime) yield return null; }
                    else if (mortar != null)
                    {
                        Shoot("mortar", mortar, new Vector3(0.45f * gs, 0.24f, 1f), turn++ % 4 == 3 ? 260f : 130f, 24f, 55f, 2f * gs);
                        for (float t = 0f; t < 10f && mortar != null && !mortar.disabled && !(t > 4f && All("Bloom_MortarGlob").OfType<Missile>().Any(m => m.timeSinceSpawn > 2.5f && m.timeSinceSpawn < 4f)); t += Time.deltaTime) yield return null;
                    }
                    else { Shoot("sprayer", sprayers[0], new Vector3(0.7f * gs, 0.2f, 1f), 110f, 14f, 60f, 3f * gs); yield return new WaitForSeconds(5f); }
                    yield return null;
                    continue;
                }
                // the floating mountain: the throw from the front, otherwise a look at it from near and far every 30 seconds
                var mountain = All("Bloom_Reef").FirstOrDefault();
                if (mountain != null && !All("Bloom_HiveBoulder").Any() && (Flinging(mountain) || Time.time > nextMountain))
                {
                    nextMountain = Time.time + 30f;
                    float ms = rnd.Next(2) * 2 - 1;
                    if (!Flinging(mountain))
                    {
                        if (mountainTurn % 3 == 0) Shoot("mountain far", mountain, new Vector3(0.6f * ms, 0.05f, 1f), 2600f, 90f, 30f, 0.6f * ms);
                        else if (mountainTurn % 3 == 1) Shoot("mountain air", mountain, new Vector3(0.6f * ms, 0.35f, 1f), 900f, 70f, 55f, 1.5f * ms);
                        else Shoot("mountain water", mountain, new Vector3(1f * ms, 0.04f, 0.5f), 620f, 110f, 62f, 1.2f * ms);
                        mountainTurn++;
                        for (float t = 0f; t < 9f && !Flinging(mountain) && !mountain.disabled; t += Time.deltaTime) yield return null;
                    }
                    if (Flinging(mountain))
                    {
                        Shoot("mountain throw", mountain, new Vector3(0.75f * ms, 0.22f, 1f), 640f, 170f, 58f, 1f * ms);
                        for (float t = 0f; t < 9f && mountain != null && !mountain.disabled; t += Time.deltaTime) yield return null;
                        // then along with the rock, from ahead and far enough to see the smoke behind it
                        var thrown = All("Bloom_HiveBoulder").FirstOrDefault();
                        if (thrown != null) { Shoot("boulder smoke", thrown, new Vector3(0.9f * ms, 0.2f, 0.7f), 190f, 0f, 60f, 4f * ms); for (float t = 0f; t < 7f && thrown != null && !thrown.disabled; t += Time.deltaTime) yield return null; }
                    }
                    continue;
                }
                // the big reefs: from the air, from the ground in front of a gate, along the flank and from high above
                var great = new[] { "Bloom_Warren", "Bloom_Rookery", "Bloom_Nest", "Bloom_ReefMaw", "Bloom_CoralSpire", "Bloom_ReefNursery", "Bloom_AcidWell", "Bloom_SmokerVents", "Bloom_SeaFan" }.SelectMany(All).ToList();
                if (great.Count > 0 && Time.time > nextGreat)
                {
                    nextGreat = Time.time + 17f;
                    var w = great[greatTurn % great.Count];
                    int view = great.Count > 2 ? (greatTurn * 2 + greatTurn / great.Count) % 5 : greatTurn / great.Count % 5;
                    greatTurn++;
                    float g1 = rnd.Next(2) * 2 - 1;
                    if (view == 0) Shoot("reef air " + w.definition.jsonKey, w, new Vector3(0.55f * g1, 0.42f, 1f), 430f, 20f, 52f, 2.5f * g1);
                    else if (view == 1) Shoot("reef gate " + w.definition.jsonKey, w, new Vector3(0.16f * g1, 0.02f, 1f), 185f, 30f, 62f, 1.5f * g1);
                    else if (view == 2) Shoot("reef flank " + w.definition.jsonKey, w, new Vector3(1f * g1, 0.1f, 0.35f), 330f, 30f, 50f, 2f * g1);
                    else if (view == 3) Shoot("reef above " + w.definition.jsonKey, w, new Vector3(0.1f, 1f, 0.35f), 560f, 0f, 50f, 1f);
                    else Shoot("reef back " + w.definition.jsonKey, w, new Vector3(0.7f * g1, 0.22f, -1f), 300f, 25f, 55f, 2f * g1);
                    for (float t = 0f; t < 8f && w != null && !w.disabled; t += Time.deltaTime) yield return null;
                    if (w == null || w.disabled) yield return new WaitForSeconds(6f);
                    continue;
                }
                // something new comes out of the ground, the hive or the sea
                Unit birth = null;
                foreach (var u in UnitRegistry.allUnits) if (u != null && u.definition != null && u.definition.jsonKey.StartsWith("Bloom_") && !(u is Missile) && !(u is Scenery) && !u.definition.jsonKey.EndsWith("Carrier") && seen.Add(u) && !u.disabled) birth = u;
                if (birth != null && Time.timeSinceLevelLoad > 8f && Time.time > nextBirth)
                {
                    nextBirth = Time.time + 28f;
                    float bl = Mathf.Max(birth.definition.length, 8f);
                    Shoot("birth " + birth.definition.jsonKey, birth, new Vector3(0.55f * (rnd.Next(2) * 2 - 1), 0.5f, 1f), 12f + bl * 1.5f, 1.5f, 55f, 0f);
                    yield return new WaitForSeconds(birth is Building ? 8f : 5.5f);
                    continue;
                }
                var flyers = UnitRegistry.allUnits.Where(o => o is Aircraft && !o.disabled && o.radarAlt > 12f && o.definition != null && o.definition.jsonKey.StartsWith("Bloom_") && !o.definition.jsonKey.EndsWith("Carrier")).ToList();
                if (flyers.Count > 0 && (airTurn++ % 3 == 0 || !UnitRegistry.allUnits.Any(Bloom)))
                {
                    var f = flyers[airTurn % flyers.Count];
                    // a flyer on its way back over empty ground is dull, so most of those shots go to the defenders
                    var post = UnitRegistry.allUnits.Where(o => o is GroundVehicle && !o.disabled && o.NetworkHQ != null && o.NetworkHQ != f.NetworkHQ).OrderBy(o => (o.transform.position - f.transform.position).sqrMagnitude).ToList();
                    if (post.Count > 0 && airTurn % 3 != 0 && (post[0].transform.position - f.transform.position).magnitude > 1500f)
                    {
                        var g = post[rnd.Next(post.Count)];
                        Shoot("defender " + g.definition.jsonKey, g, new Vector3(0.8f * (rnd.Next(2) * 2 - 1), 0.22f, 0.7f), 22f, 1f, 50f, 4f);
                        for (float t = 0f; t < 6f && g != null && !g.disabled; t += Time.deltaTime) yield return null;
                        continue;
                    }
                    float len = Mathf.Max(f.definition.length, f.definition.width), sd = rnd.Next(2) * 2 - 1;
                    Vector3[] from = { new Vector3(0.8f * sd, 0.15f, 0.8f), new Vector3(0.5f * sd, 0.35f, -1f), new Vector3(1f * sd, -0.15f, 0.1f), new Vector3(0.35f * sd, 0.12f, 1f) };
                    var hunted = f is Aircraft hunter && hunter.weaponManager != null ? hunter.weaponManager.GetTargetList().FirstOrDefault(x => x != null && !x.disabled) ?? f.GetComponentsInChildren<Turret>().Select(x => x.GetTarget()).FirstOrDefault(x => x != null) : null;
                    if (hunted != null && f.definition.jsonKey == "Bloom_Quillback" && airTurn % 2 == 0)
                    {
                        // from behind the animal, looking past it at its prey
                        Vector3 d = (f.transform.position - hunted.transform.position).normalized;
                        d = Quaternion.Euler(0f, 14f * sd, 0f) * new Vector3(d.x, 0f, d.z).normalized + Vector3.up * 0.3f;
                        Shoot("air hunt " + f.definition.jsonKey, f, Quaternion.Euler(0f, -f.transform.eulerAngles.y, 0f) * d, len * 2f, 2f, 40f, 0f);
                    }
                    else Shoot("air " + f.definition.jsonKey, f, from[airTurn % from.Length], len * 1.5f, 0f, 48f, 5f * sd);
                    for (float t = 0f; t < 7f && f != null && !f.disabled; t += Time.deltaTime) yield return null;
                    continue;
                }
                Unit rock = All("Bloom_HiveBoulder").FirstOrDefault(), reef = All("Bloom_Reef").FirstOrDefault(), hive = All("Bloom_Hive").FirstOrDefault();
                if (rock != null && !landed)
                {
                    landed = true;
                    Shoot("boulder side", rock, new Vector3(-0.7f, 0.12f, 0.6f), 55f, 0f, 50f, 3f);
                    for (float t = 0f; t < 9f && rock != null && !rock.disabled; t += Time.deltaTime) yield return null;
                    if (rock == null || rock.disabled) continue;
                    Vector3 p = rock.transform.position, v = rock.rb.linearVelocity;
                    float ground = Datum.LocalSeaY + 20f, fall = (v.y + Mathf.Sqrt(Mathf.Max(0f, v.y * v.y + 19.62f * (p.y - ground)))) / 9.81f;
                    Vector3 spot = p + new Vector3(v.x, 0f, v.z) * fall, run = new Vector3(v.x, 0f, v.z).normalized;
                    spot.y = ground;
                    eye = (spot + run * 95f + Vector3.Cross(Vector3.up, run) * 85f + Vector3.up * 5f).ToGlobalPosition();
                    var stop = Time.time + fall - 6f;
                    while (Time.time < stop && rock != null && !rock.disabled) yield return null;
                    if (rock != null && !rock.disabled)
                    {
                        Shoot("impact", rock, Vector3.forward, 1f, 0f, 55f, 0f);
                        fixedEye = true;
                        while (rock != null && !rock.disabled) yield return null;
                        yield return new WaitForSeconds(11f); // the hive rises out of the crater
                    }
                    continue;
                }
                if (hive == null && All("Bloom_Snapjaw").Concat(All("Bloom_BrineTyrant")).Any())
                {
                    string[] sea = { "Bloom_ReefSpawner", "Bloom_ReefSporeColony", "Bloom_BrineTyrant", "Bloom_ReefHarvester", "Bloom_Snapjaw", "fight", "PatrolBoat1", "Bloom_Snapjaw", "Corvette1", "fight", "Bloom_BrineTyrant" };
                    string want = sea[turn++ % sea.Length];
                    var foes = UnitRegistry.allUnits.Where(o => o is Ship && !o.disabled && o.definition != null).ToList();
                    float Near(Unit o) => foes.Where(q => q.NetworkHQ != o.NetworkHQ).Select(q => (q.transform.position - o.transform.position).magnitude).DefaultIfEmpty(99999f).Min();
                    var pick = foes.Where(o => want == "fight" ? o.definition.jsonKey.StartsWith("Bloom_") : o.definition.jsonKey == want).OrderBy(Near).FirstOrDefault();
                    if (want.StartsWith("Bloom_Reef")) pick = All(want).FirstOrDefault();
                    var died = UnitRegistry.allUnits.FirstOrDefault(o => o is Ship && o.disabled && o.definition != null && o.definition.jsonKey.StartsWith("Bloom_") && shownDead.Add(o));
                    if (died != null)
                    {
                        Shoot("sea death", died, new Vector3(0.9f, 0.3f, 0.5f), Mathf.Max(died.definition.length, 30f) * 1.5f, 2f, 48f, 3f);
                        yield return new WaitForSeconds(9f);
                        continue;
                    }
                    if (pick == null) { yield return null; continue; }
                    float len = Mathf.Max(pick.definition.length, 30f), sgn = rnd.Next(2) * 2 - 1;
                    if (want == "fight")
                    {
                        // from behind the swimmer, looking past it at the ships
                        var foe = foes.Where(q => q.NetworkHQ != pick.NetworkHQ).OrderBy(q => (q.transform.position - pick.transform.position).magnitude).FirstOrDefault();
                        var d = foe == null ? -pick.transform.forward : (pick.transform.position - foe.transform.position).normalized; d.y = 0f;
                        Shoot("sea fight", pick, Quaternion.Euler(0f, -pick.transform.eulerAngles.y, 0f) * (d + Vector3.up * 0.22f + Vector3.Cross(Vector3.up, d) * 0.35f * sgn), len * 1.7f, 4f, 42f, 0f);
                    }
                    else Shoot("sea " + want, pick, new Vector3(0.8f * sgn, pick is Building ? 0.3f : 0.16f, 0.75f), len * (pick is Building ? 1.9f : 1.35f), pick is Building ? 6f : 2f, 48f, 3f * sgn);
                    for (float t = 0f; t < 8f && pick != null && !pick.disabled && !foes.Any(o => o != null && o.disabled && o.definition.jsonKey.StartsWith("Bloom_") && !shownDead.Contains(o)); t += Time.deltaTime) yield return null;
                    continue;
                }
                if (hive == null && UnitRegistry.allUnits.Any(x => x is Building && !x.disabled && x.definition != null && x.definition.jsonKey.StartsWith("Bloom_")))
                {
                    string[] col = { "wide", "Bloom_Nest", "Bloom_SpitterPolyp", "Bloom_SporePolyp", "MBT1", "Bloom_SpitterPolyp", "Bloom_Skitter", "Bloom_ReefMaw", "fight", "Bloom_SporePolyp", "MBT1", "Bloom_CoralSpire" };
                    string want = col[turn++ % col.Length];
                    float sgn = rnd.Next(2) * 2 - 1;
                    var u = want == "wide" ? All("Bloom_CoralSpire").Concat(All("Bloom_Nest")).Concat(All("Bloom_ReefMaw")).FirstOrDefault() : want == "fight" ? UnitRegistry.allUnits.Where(Bloom).OrderBy(FoeGap).FirstOrDefault() : All(want).OrderBy(FoeGap).Take(2).OrderBy(x => rnd.Next()).FirstOrDefault();
                    if (u == null) { yield return null; continue; }
                    float len = Mathf.Max(u.definition.length, 6f);
                    if (want == "wide") Shoot(want, u, new Vector3(0.5f * sgn, 0.4f, 1f), 150f, 5f, 48f, 2f * sgn);
                    else if (want.EndsWith("Polyp")) Shoot(want, u, new Vector3(0.9f * sgn, 0.12f, -0.7f), 19f, 5f, 55f, 3f * sgn); // over its shoulder, toward the tanks
                    else Shoot(want, u, new Vector3(0.7f * sgn, 0.2f, 0.75f), len * 2.2f, len * 0.25f, 50f, 3f * sgn);
                    for (float t = 0f; t < (want == "wide" ? 9f : 7f) && u != null && !u.disabled; t += Time.deltaTime) yield return null;
                    if (u != null && u.disabled) yield return new WaitForSeconds(2.5f);
                    continue;
                }
                if (hive == null && reef == null && UnitRegistry.allUnits.Any(Bloom))
                {
                    var u = UnitRegistry.allUnits.Where(Bloom).OrderBy(FoeGap).Take(3).OrderBy(x => rnd.Next()).First();
                    var foe = UnitRegistry.allUnits.Where(o => o is GroundVehicle && !o.disabled && o.NetworkHQ != null && o.NetworkHQ != u.NetworkHQ).OrderBy(o => (o.transform.position - u.transform.position).sqrMagnitude).FirstOrDefault();
                    float size = u.definition.length, s1 = rnd.Next(2) * 2 - 1;
                    bool near = foe != null && (foe.transform.position - u.transform.position).magnitude < 45f;
                    if (near && turn++ % 2 == 0) Shoot("close " + foe.definition.jsonKey + " and " + u.definition.jsonKey, foe, new Vector3(s1, 0.4f, 0.5f), 30f, 1.5f, 52f, s1 * 5f);
                    else Shoot("close " + u.definition.jsonKey, u, new Vector3(s1, 0.25f, 0.5f), 7f + size * 1.4f, 1f, 52f, s1 * 5f);
                    for (float t = 0f; t < 6f && subject != null && !subject.disabled && !(t > 1.5f && FreshDead()); t += Time.deltaTime) yield return null;
                    if (subject != null && subject.disabled) yield return new WaitForSeconds(2.5f);
                    continue;
                }
                if (hive == null)
                {
                    if (reef != null && (!rolling || subject != reef)) Shoot("reef", reef, new Vector3(-0.75f, 0.16f, 0.65f), 900f, 90f, 50f, 1.2f);
                    yield return null;
                    continue;
                }
                string[] order = { "hive", "Bloom_Plower", "fight", "Bloom_Matron", "Bloom_Plower", "Bloom_Ironback", "fight", "Bloom_Skitter", "Bloom_Lobber", "MBT1", "fight", "hive wide" };
                string key = order[turn++ % order.Length];
                float side = rnd.Next(2) * 2 - 1, hold = 7f;
                if (hive == null && key.StartsWith("hive")) key = "melee";
                if (key == "melee" || key == "fight" && turn % 2 == 1)
                {
                    // the vehicle in the middle and the animals around it
                    var victim = UnitRegistry.allUnits.Where(o => o is GroundVehicle && !o.disabled && o.definition != null && !Bloom(o) && UnitRegistry.allUnits.Any(b => Bloom(b) && (b.transform.position - o.transform.position).magnitude < 30f)).OrderBy(o => rnd.Next()).FirstOrDefault();
                    if (victim != null)
                    {
                        Shoot("melee " + victim.definition.jsonKey, victim, new Vector3(side, 0.32f, 0.5f), 27f, 1f, 55f, side * 3f);
                        for (float t = 0f; t < 11f && victim != null && !(victim.disabled && t > 5f); t += Time.deltaTime) yield return null;
                        continue;
                    }
                    if (key == "melee") { yield return null; continue; }
                }
                if (key == "hive") { Shoot(key, hive, new Vector3((float)rnd.NextDouble() * 1.8f - 0.9f, 0.1f + 0.25f * (float)rnd.NextDouble(), 0.8f), 50f + 35f * (float)rnd.NextDouble(), 5f, 50f, -2.5f * side); hold = 8f; }
                else if (key == "hive wide") Shoot(key, hive, new Vector3(0.3f, 0.3f, 1f), 170f, 0f, 45f, 2f);
                else
                {
                    var u = key == "fight" ? UnitRegistry.allUnits.Where(Bloom).OrderBy(FoeGap).FirstOrDefault() : All(key).OrderBy(FoeGap).Take(3).OrderBy(x => rnd.Next()).FirstOrDefault();
                    if (u == null) { yield return null; continue; }
                    float size = u.definition.length;
                    if (key == "MBT1") Shoot(key, u, new Vector3(side * 0.45f, 0.22f, -1f), 20f, 2f, 55f, side * -3f);
                    else if (key == "fight") Shoot(key + " " + u.definition.jsonKey, u, new Vector3(side, 0.28f, 0.15f), 10f + size * 1.5f, 1.5f, 50f, side * 5f);
                    else Shoot(key, u, new Vector3(side * 0.6f, 0.16f, 0.9f), 5f + size * 1.25f, size * 0.12f, 50f, side * 4f);
                }
                for (float t = 0f; t < hold && subject != null && !(subject.disabled && t > 3f); t += Time.deltaTime) yield return null;
            }
        }
    }
}
