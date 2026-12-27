using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using UnityEngine;

namespace BloomProbe
{
    // Test tool only. Start the game with "-bloomflood 150": films the dam flood in night vision, logs the water and the frame rate.
    // The number is the second at which the dam is broken if no bomb has done it by then (0 = never).
    [BepInPlugin("nick.nuclearoption.bloomflood", "The Bloom Flood Film TEST BUILD", "0.1.31")]
    [DefaultExecutionOrder(32001)]
    public class FloodFilm : BaseUnityPlugin
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private Dam dam;
        private Unit damUnit;
        private readonly List<WaterBlock> blocks = new List<WaterBlock>();
        private List<Unit> reefs = new List<Unit>();
        private readonly Dictionary<Unit, GlobalPosition> place = new Dictionary<Unit, GlobalPosition>();
        private readonly List<GlobalPosition> path = new List<GlobalPosition>();
        private Func<float, Vector3[]> move;
        private float shotStart, lens, shake, breakAt, brokeAt = -1f, nextHide;
        private GlobalPosition eye, aim;
        private Vector3 eyeVel, aimVel;
        private bool fresh, rolling;
        private Type canvas;
        private int frames;
        private float worst, second;

        private void Awake()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-bloomflood");
            if (i < 0) { enabled = false; return; }
            if (i + 1 < args.Length) float.TryParse(args[i + 1], out breakAt);
            Application.runInBackground = true;
            canvas = Type.GetType("UnityEngine.Canvas, UnityEngine.UIModule");
            StartCoroutine(Script());
            StartCoroutine(Water());
        }

        private static bool IsReef(Unit u) => u is Building && u.definition != null && u.definition.jsonKey.StartsWith("Bloom_");
        private bool Broken => brokeAt >= 0f;

        private bool Find()
        {
            if (!MissionManager.IsRunning || CameraStateManager.i == null || CameraStateManager.i.mainCamera == null) return false;
            var all = UnitRegistry.allUnits.Where(u => u != null && !u.disabled && IsReef(u) && u.definition.length > 60f).ToList();
            if (all.Count == 0) return false;
            Vector3 mid = Vector3.zero;
            foreach (var u in all) mid += u.transform.position / all.Count;
            dam = FindObjectsByType<Dam>(FindObjectsSortMode.None).OrderBy(d => (d.transform.position - mid).sqrMagnitude).FirstOrDefault();
            if (dam == null) return false;
            damUnit = (Unit)typeof(Dam).GetField("unit", Any).GetValue(dam);
            // the Dam component itself sits at the centre of the map, only its unit stands in the dam
            Vector3 wall = damUnit != null ? damUnit.transform.position : dam.transform.position;
            reefs = all.OrderBy(u => (u.transform.position - wall).sqrMagnitude).ToList();
            place.Clear(); path.Clear(); blocks.Clear(); brokeAt = -1f;
            path.Add(wall.ToGlobalPosition());
            foreach (var u in reefs) place[u] = u.GlobalPosition();
            // the way down the valley: the middle of every group of four reefs
            for (int i = 0; i < reefs.Count; i += 4)
            {
                var part = reefs.Skip(i).Take(4).ToList();
                Vector3 m = Vector3.zero;
                foreach (var u in part) m += u.GlobalPosition().AsVector3() / part.Count;
                path.Add(new GlobalPosition(m));
            }
            foreach (var name in new[] { "animatedTransforms", "floodAnimators" })
                foreach (var a in (Array)typeof(Dam).GetField(name, Any).GetValue(dam))
                    if (a.GetType().GetField("floodBlock", Any).GetValue(a) is WaterBlock w && w != null) blocks.Add(w);
            Logger.LogInfo($"FLOOD dam {(damUnit != null && damUnit.definition != null ? damUnit.definition.jsonKey + " / " + damUnit.UniqueName : "?")} at {wall.ToGlobalPosition().AsVector3():F0}, {blocks.Count} flood blocks, floodTime {typeof(Dam).GetField("floodTime", Any).GetValue(dam)}");
            return true;
        }

        // the water level, the reefs and the frame rate, for the write-up
        private IEnumerator Water()
        {
            while (true)
            {
                yield return new WaitForSeconds(3f);
                if (dam == null) continue;
                var sb = new System.Text.StringBuilder($"FLOOD t{Time.timeSinceLevelLoad:0} {(Broken ? "breach+" + (Time.time - brokeAt).ToString("0") : "dam stands")}, front {Front(out float at):F0} at {at:0} m from the dam");
                if (Broken)
                    foreach (var w in blocks.Where(w => w != null && w.gameObject.activeInHierarchy))
                    {
                        var t = w.transform;
                        sb.Append($"\n   block {w.name} at {t.position.ToGlobalPosition().AsVector3():F0} turned {t.eulerAngles:F0} size {t.lossyScale:F0}");
                    }
                foreach (var p in place)
                {
                    WaterManager.IsUnderWater(p.Value.ToLocalPosition(), out float deep);
                    sb.Append($"\n   {(p.Key == null || p.Key.disabled ? "gone" : "alive")} {p.Value.AsVector3():F0} water {deep:0.0}");
                }
                sb.Append("\n   alive: " + string.Join(", ", UnitRegistry.allUnits.Where(u => u != null && !u.disabled && u.definition != null && u.definition.jsonKey.StartsWith("Bloom_")).GroupBy(u => u.definition.jsonKey).Select(g => g.Key + " " + g.Count())));
                Logger.LogInfo(sb.ToString());
            }
        }

        // the farthest place on the way down the valley that is under flood water
        private Vector3 Front(out float along)
        {
            along = 0f;
            float total = 0f;
            Vector3 best = path[0].AsVector3();
            int dry = 0;
            for (int i = 0; i + 1 < path.Count; i++)
            {
                Vector3 a = path[i].AsVector3(), b = path[i + 1].AsVector3();
                float leg = new Vector2(b.x - a.x, b.z - a.z).magnitude;
                for (float s = 40f; s < leg; s += 40f)
                {
                    Vector3 p = Ground(new GlobalPosition(Vector3.Lerp(a, b, s / leg)).ToLocalPosition());
                    if (WaterManager.IsUnderWater(p + Vector3.up * 0.5f, out float d) && d > 0.5f) { best = p.ToGlobalPosition().AsVector3(); along = total + s; dry = 0; }
                    else if (++dry > 25 && along > 0f) return best;
                }
                total += leg;
            }
            return best;
        }

        private static Vector3 Ground(Vector3 p)
        {
            foreach (var h in Physics.RaycastAll(new Vector3(p.x, p.y + 2500f, p.z), Vector3.down, 5000f, PhysicsLayers.StaticsMask).OrderBy(h => h.distance))
                if (h.collider.GetComponentInParent<Unit>() == null) return h.point;
            return p;
        }

        // a place on the slope beside a target: high over it, near enough, and with a free view
        private Vector3 Slope(Vector3 target, Vector3 down, float near, float far, float over)
        {
            Vector3 side = Vector3.Cross(Vector3.up, down).normalized, best = target + side * near + Vector3.up * over;
            float score = float.MinValue;
            for (int s = -1; s <= 1; s += 2)
                for (float d = near; d <= far; d += 60f)
                    for (float f = -300f; f <= 500f; f += 200f)
                    {
                        Vector3 p = Ground(target + side * (d * s) + down * f) + Vector3.up * 14f;
                        float rise = p.y - target.y;
                        if (rise < over * 0.6f) p.y = target.y + over;
                        Vector3 to = target + Vector3.up * 40f - p;
                        bool free = !Physics.SphereCast(p, 3f, to, out var h, to.magnitude - 60f, PhysicsLayers.StaticsMask) || h.collider.GetComponentInParent<Unit>() != null;
                        float v = (free ? 1000f : 0f) - Mathf.Abs(rise - over * 1.4f) - to.magnitude * 0.25f + (f > 0f ? 60f : 0f);
                        if (v > score) { score = v; best = p; }
                    }
            return best;
        }

        private void Shoot(string name, float fov, float tremble, Func<float, Vector3[]> path)
        {
            move = path; lens = fov; shake = tremble; shotStart = Time.time; fresh = true; rolling = true;
            Logger.LogInfo($"FILM {DateTime.Now:HH:mm:ss.fff} t{Time.timeSinceLevelLoad:0.0} flood {name}");
        }

        // a slow, even move between two places, both looking at a target that may move too
        private Func<float, Vector3[]> Glide(Vector3 from, Vector3 to, Vector3 lookFrom, Vector3 lookTo, float time)
        {
            GlobalPosition a = from.ToGlobalPosition(), b = to.ToGlobalPosition(), c = lookFrom.ToGlobalPosition(), d = lookTo.ToGlobalPosition();
            return t =>
            {
                float k = Mathf.Clamp01(t / time);
                k = Mathf.Lerp(k, k * k * (3f - 2f * k), 0.6f);
                return new[] { Vector3.Lerp(a.ToLocalPosition(), b.ToLocalPosition(), k), Vector3.Lerp(c.ToLocalPosition(), d.ToLocalPosition(), k) };
            };
        }

        private void Update()
        {
            if (dam == null) return;
            if (!Broken && damUnit != null && damUnit.disabled) { brokeAt = Time.time; Logger.LogInfo($"FLOOD {DateTime.Now:HH:mm:ss.fff} t{Time.timeSinceLevelLoad:0.0} the dam breaks"); }
            if (!Broken && breakAt > 0f && Time.timeSinceLevelLoad > breakAt && damUnit != null && damUnit.IsServer) { Logger.LogInfo("FLOOD the film camera breaks the dam, no bomb did"); damUnit.DisableUnit(); }
            frames++; worst = Mathf.Max(worst, Time.unscaledDeltaTime);
            if (Time.unscaledTime - second >= 1f)
            {
                Logger.LogInfo($"FPS t{Time.timeSinceLevelLoad:0} {frames / (Time.unscaledTime - second):0} slowest frame {worst * 1000f:0} ms");
                frames = 0; worst = 0f; second = Time.unscaledTime;
            }
        }

        private void LateUpdate()
        {
            if (!rolling || CameraStateManager.i == null || CameraStateManager.i.mainCamera == null) return;
            if (Time.unscaledTime > nextHide)
            {
                nextHide = Time.unscaledTime + 0.25f;
                foreach (var c in FindObjectsByType(canvas, FindObjectsSortMode.None).Cast<Behaviour>()) if (c.enabled && Convert.ToInt32(canvas.GetProperty("renderMode").GetValue(c)) != 2) c.enabled = false;
                var nv = NightVision.i;
                if (nv != null && typeof(NightVision).GetField("postProcessing", Any).GetValue(nv) is Behaviour v && !v.enabled) typeof(NightVision).GetMethod("SetActive", Any).Invoke(nv, new object[] { true });
            }
            var want = move(Time.time - shotStart);
            Vector3 e = want[0], a = want[1];
            // never under the ground, in a rock or under the water
            float floor = Ground(e).y + 3f;
            if (e.y < floor) e.y = floor;
            for (int i = 0; i < 20 && Physics.CheckSphere(e, 3f, PhysicsLayers.StaticsMask); i++) e.y += 5f;
            if (WaterManager.IsUnderWater(e - Vector3.up * 6f, out float deep)) e.y += deep;
            if (!fresh)
            {
                e = Vector3.SmoothDamp(eye.ToLocalPosition(), e, ref eyeVel, 0.7f, 9999f, Time.deltaTime);
                a = Vector3.SmoothDamp(aim.ToLocalPosition(), a, ref aimVel, 0.5f, 9999f, Time.deltaTime);
            }
            else { eyeVel = aimVel = Vector3.zero; fresh = false; }
            eye = e.ToGlobalPosition(); aim = a.ToGlobalPosition();
            float n = Time.time * 1.3f, near = 0f;
            if (Broken) near = Mathf.Clamp01(1f - ((new GlobalPosition(front)).ToLocalPosition() - e).magnitude / 500f);
            float amp = shake * (0.35f + 2.2f * near);
            var hand = Quaternion.Euler((Mathf.PerlinNoise(n, 1f) - 0.5f) * amp + near * (Mathf.PerlinNoise(n * 9f, 5f) - 0.5f) * 0.7f, (Mathf.PerlinNoise(3f, n) - 0.5f) * amp, (Mathf.PerlinNoise(n, 7f) - 0.5f) * amp * 0.6f);
            var cam = CameraStateManager.i.mainCamera;
            cam.transform.SetPositionAndRotation(e, Quaternion.LookRotation(a - e) * hand);
            cam.fieldOfView = lens;
        }

        private Vector3 front;
        private IEnumerator Until(float time, Func<bool> stop)
        {
            float end = Time.time + time;
            while (Time.time < end && !stop()) yield return null;
        }

        private IEnumerator Script()
        {
            while (!Find()) yield return new WaitForSecondsRealtime(0.5f);
            yield return new WaitForSeconds(2f);
            front = path[0].AsVector3();
            Vector3 D() => path[0].ToLocalPosition();
            Vector3 R(Unit u) => place[u].ToLocalPosition();
            var first = reefs[0]; var last = reefs[reefs.Count - 1]; var heart = reefs[reefs.Count / 2];
            Vector3 Down(Vector3 at) { Vector3 d = at - D(); d.y = 0f; return d.normalized; }

            // before the bomb: the valley, the hive and its animals
            Vector3 down = Down(R(heart)), side = Vector3.Cross(Vector3.up, down);
            Vector3 far = Slope(R(last), Down(R(last)), 300f, 900f, 220f) + down * 250f;
            Shoot("valley", 48f, 0.5f, Glide(far, far - down * 160f - Vector3.up * 40f, R(heart), R(heart) + Vector3.up * 40f, 12f));
            yield return Until(11f, () => Broken);
            int turn = 0;
            float sign = 1f;
            while (!Broken)
            {
                var bomb = UnitRegistry.allUnits.Where(u => u is Missile && !u.disabled && (u.transform.position - D()).magnitude < 9000f && UnitRegistry.TryGetUnit(((Missile)u).targetID, out var aimed) && aimed == damUnit).OrderBy(u => (u.transform.position - D()).sqrMagnitude).FirstOrDefault();
                bool soon = bomb != null && (bomb.transform.position - D()).magnitude < Mathf.Max(bomb.speed, 150f) * 9f || breakAt > 0f && Time.timeSinceLevelLoad > breakAt - 6f;
                if (soon)
                {
                    Vector3 way = Down(R(first)), at = D() + way * 620f + Vector3.Cross(Vector3.up, way) * 240f;
                    at = Ground(at) + Vector3.up * 120f;
                    Shoot("dam", 46f, 0.6f, Glide(at, at + way * 90f, D() + Vector3.up * 10f, D(), 16f));
                    yield return Until(25f, () => Broken);
                    if (Broken) { yield return new WaitForSeconds(7f); break; }
                    continue;
                }
                bool Cut() => Broken || breakAt > 0f && Time.timeSinceLevelLoad > breakAt - 6f || bomb == null && UnitRegistry.allUnits.Any(u => u is Missile m && !m.disabled && UnitRegistry.TryGetUnit(m.targetID, out var x) && x == damUnit && (u.transform.position - D()).magnitude < Mathf.Max(u.speed, 150f) * 9f);
                sign = -sign;
                int kind = turn++ % 4;
                var reef = reefs[(turn * 2 + turn / 4) % reefs.Count];
                Vector3 r = R(reef), fwd = reef.transform.forward, right = reef.transform.right * sign;
                var bomber = UnitRegistry.allUnits.OfType<Aircraft>().Where(a => !a.disabled && a.definition != null && !a.definition.jsonKey.StartsWith("Bloom_") && a.radarAlt > 50f).OrderBy(a => (a.transform.position - D()).sqrMagnitude).FirstOrDefault();
                if (kind == 0) Shoot("gate " + reef.definition.jsonKey, 50f, 0.7f, Glide(r + fwd * 330f + right * 70f + Vector3.up * 22f, r + fwd * 240f + right * 20f + Vector3.up * 14f, r + Vector3.up * 45f, r + Vector3.up * 55f, 10f));
                else if (kind == 1)
                {
                    var beast = UnitRegistry.allUnits.Where(u => u is GroundVehicle && !u.disabled && u.definition != null && u.definition.jsonKey.StartsWith("Bloom_")).OrderByDescending(u => u.definition.length - (u.transform.position - r).magnitude * 0.02f).FirstOrDefault();
                    if (beast == null) { yield return null; continue; }
                    float len = Mathf.Max(beast.definition.length, 8f);
                    Vector3 off = beast.transform.rotation * new Vector3(0.7f * sign, 0.14f, 1f).normalized * (len * 2.1f + 6f);
                    Shoot("beast " + beast.definition.jsonKey, 42f, 0.9f, t => beast == null ? new[] { eye.ToLocalPosition(), aim.ToLocalPosition() } : new[] { beast.transform.position + Quaternion.Euler(0f, t * 2.5f * sign, 0f) * off, beast.transform.position + Vector3.up * len * 0.22f });
                }
                else if (kind == 2 && bomber != null)
                {
                    float len = Mathf.Max(bomber.definition.length, 12f);
                    Shoot("bomber " + bomber.definition.jsonKey, 40f, 0.5f, t => bomber == null ? new[] { eye.ToLocalPosition(), aim.ToLocalPosition() } : new[] { bomber.transform.position + bomber.transform.rotation * new Vector3(0.75f * sign * len, 0.35f * len, (1.1f + t * 0.06f) * len), bomber.transform.position });
                }
                else
                {
                    Vector3 up = r + right * 380f - fwd * 120f + Vector3.up * 150f;
                    Shoot("crane " + reef.definition.jsonKey, 46f, 0.4f, Glide(up, up + fwd * 260f - Vector3.up * 40f, r, r + fwd * 120f, 11f));
                }
                yield return Until(9f, Cut);
            }

            // the water: ahead of the wave until it is near a reef, then that reef until it is gone
            StartCoroutine(Follow());
            int low = 0;
            foreach (var reef in reefs)
            {
                Vector3 dn = Down(R(reef)); GlobalPosition at = place[reef];
                bool Near(float m)
                {
                    for (int s = -1; s <= 1; s++) if (WaterManager.IsUnderWater(Ground(at.ToLocalPosition() - dn * m + Vector3.Cross(Vector3.up, dn) * (150f * s)) + Vector3.up, out _)) return true;
                    return false;
                }
                bool Gone() => reef == null || reef.disabled;
                if (Gone()) continue;
                if (!Near(420f))
                {
                    float sg = low % 2 == 0 ? 1f : -1f;
                    Shoot("wave", 52f, 0.8f, t =>
                    {
                        Vector3 f = new GlobalPosition(front).ToLocalPosition(), d = at.ToLocalPosition() - f; d.y = 0f; d.Normalize();
                        return new[] { f + d * 330f + Vector3.Cross(Vector3.up, d) * (90f * sg) + Vector3.up * 75f, f - d * 60f + Vector3.up * 8f };
                    });
                    yield return Until(60f, () => Gone() || Near(420f));
                    if (Gone()) continue;
                }
                if (low++ % 2 == 0)
                {
                    Vector3 s = Slope(R(reef), dn, 280f, 800f, 130f);
                    Shoot("flooded from the slope " + reef.definition.jsonKey, 50f, 0.8f, Glide(s, s + dn * 60f, R(reef) - dn * 120f + Vector3.up * 20f, R(reef) + Vector3.up * 20f, 14f));
                }
                else
                {
                    // low behind the reef, looking up the valley at what comes; the camera floats up on the water
                    Vector3 s = R(reef) + dn * 330f + Vector3.Cross(Vector3.up, dn) * 60f; s.y = Ground(s).y + 24f;
                    Shoot("flooded head-on " + reef.definition.jsonKey, 48f, 1f, Glide(s, s + dn * 30f + Vector3.up * 12f, R(reef) + Vector3.up * 50f, R(reef) + Vector3.up * 25f, 16f));
                }
                yield return Until(28f, Gone);
                yield return new WaitForSeconds(Gone() ? 5f : 0f);
            }
            Vector3 end = Slope(R(heart), down, 400f, 1000f, 260f);
            Shoot("the drowned valley", 52f, 0.4f, Glide(end, end + down * 140f + Vector3.up * 50f, R(heart), R(first), 20f));
            yield return new WaitForSeconds(22f);
            Logger.LogInfo($"FLOOD {DateTime.Now:HH:mm:ss.fff} film finished");
        }

        private IEnumerator Follow()
        {
            while (true)
            {
                Vector3 now = Front(out _);
                for (float t = 0f; t < 0.5f; t += Time.deltaTime) { front = Vector3.Lerp(front, now, 1f - Mathf.Exp(-1.5f * Time.deltaTime)); yield return null; }
            }
        }
    }
}
