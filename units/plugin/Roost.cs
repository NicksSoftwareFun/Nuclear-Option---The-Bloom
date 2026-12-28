using System.Collections.Generic;
using UnityEngine;

namespace TheBloom
{
    // The rock on the back of a Roostback. Missile Skates are thrown out of its holes and small ones burst out with them.
    // A few always fly around it, land and take off again while a camera is near. When the animal dies they scatter.
    internal class Roost : MonoBehaviour
    {
        internal const string Key = "Bloom_Roostback";
        private const int Flock = 6, Escort = 5;
        private const float Near = 1400f;

        private readonly List<Transform> holes = new List<Transform>();
        private readonly List<Mate> out_ = new List<Mate>();
        private Unit unit;
        private int last = -1;
        private float next;
        private bool over;

        internal static Roost Of(Unit u)
        {
            if (!Plugin.Is(u, Key)) return null;
            var r = u.GetComponent<Roost>();
            if (r != null) return r;
            r = u.gameObject.AddComponent<Roost>();
            r.unit = u;
            foreach (var t in u.GetComponentsInChildren<Transform>()) if (t.name.StartsWith("hole") && !t.name.EndsWith("_end")) r.holes.Add(t);
            if (r.holes.Count == 0) { Plugin.Log.LogError("Roostback without holes"); r.holes.Add(u.transform); }
            return r;
        }

        // middle of the rock
        internal Vector3 Heart
        {
            get
            {
                Vector3 c = Vector3.zero;
                foreach (var h in holes) c += h.position;
                return c / holes.Count;
            }
        }

        internal Vector3 Way(Transform hole)
        {
            Vector3 d = hole.position - Heart;
            return d.sqrMagnitude > 0.01f ? d.normalized : Vector3.up;
        }

        // the hole that looks most towards the target, and never the same one twice in a row
        internal Transform Pick(Vector3 towards)
        {
            towards = (towards.normalized + Vector3.up * 0.5f).normalized;
            int best = 0;
            float top = float.MinValue;
            for (int i = 0; i < holes.Count; i++)
            {
                float s = Vector3.Dot(Way(holes[i]), towards) + Random.value * 0.5f - (i == last ? 5f : 0f);
                if (s > top) { top = s; best = i; }
            }
            last = best;
            return holes[best];
        }

        internal Transform Closest(Vector3 at)
        {
            Transform best = holes[0];
            foreach (var h in holes) if ((h.position - at).sqrMagnitude < (best.position - at).sqrMagnitude) best = h;
            return best;
        }

        // the burst around a thrown Skate
        internal void Burst(Transform hole, Transform lead)
        {
            Vector3 way = Way(hole);
            Gore.Spores(hole.position + way, 0.9f);
            for (int i = 0; i < 8; i++) Gore.Drip(hole.position + way * 0.5f, way * Random.Range(60f, 140f), 1f, (i & 1) == 0);
            if (!Gore.Seen(hole.position, Near * 1.5f)) return;
            for (int i = 0; i < Escort; i++) Mate.Fly(this, hole, lead, Random.Range(0f, 0.45f));
        }

        private void Update()
        {
            if (over || unit == null) return;
            if (unit.disabled)
            {
                over = true;
                foreach (var h in holes) { Gore.Spores(h.position, 0.7f); Gore.Rockdust(h.position, 3f, 0.6f); }
                foreach (var m in out_) if (m != null) m.Scatter();
                if (Gore.Seen(transform.position, Near * 1.5f)) for (int i = 0; i < 8; i++) Mate.Fly(this, holes[i % holes.Count], null, 0f)?.Scatter();
                return;
            }
            if (Time.time < next) return;
            next = Time.time + Random.Range(0.6f, 1.6f);
            out_.RemoveAll(m => m == null || !m.isActiveAndEnabled || m.Home != this);
            if (out_.Count >= Flock || !Gore.Seen(transform.position, Near)) return;
            var n = Mate.Fly(this, holes[Random.Range(0, holes.Count)], null, 0f);
            if (n != null) out_.Add(n);
        }
    }

    // A small Skate that lives in the rock. For the eye only: it has no body in the game and hurts nobody.
    internal class Mate : MonoBehaviour
    {
        private static readonly Stack<Mate> idle = new Stack<Mate>();
        private static readonly int Pace = Animator.StringToHash("pace");
        private static int count;

        internal Roost Home { get; private set; }
        private Transform hole, lead;
        private Animator anim;
        private Vector3 full, way, side;
        private Quaternion turned;
        private float born, leave, speed, seed, spin, size, shown;
        private bool scattered;

        internal static Mate Fly(Roost home, Transform hole, Transform lead, float delay)
        {
            Mate m = null;
            while (idle.Count > 0 && m == null) m = idle.Pop();
            if (m == null)
            {
                if (count > 120 || !Encyclopedia.i.TryGetPrefab(MissileSkate.Key, out var prefab)) return null;
                var model = prefab.transform.Find("Skate");
                if (model == null) return null;
                var g = Instantiate(model.gameObject, Datum.origin);
                g.name = "Bloom_Mate";
                foreach (var r in g.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m = g.AddComponent<Mate>();
                m.full = model.localScale;
                m.turned = model.localRotation;
                m.anim = g.GetComponent<Animator>();
                count++;
            }
            m.Home = home;
            m.hole = hole;
            m.lead = lead;
            m.born = Time.time + delay;
            m.leave = m.born + (lead != null ? Random.Range(1.6f, 3f) : Random.Range(9f, 22f));
            m.seed = Random.value * 100f;
            m.spin = Random.value < 0.75f ? 1f : -1f;
            m.size = Random.Range(0.26f, 0.42f);
            m.speed = lead != null ? Random.Range(28f, 42f) : Random.Range(9f, 13f);
            m.side = Random.insideUnitSphere;
            m.way = (home.Way(hole) + m.side * 0.35f).normalized;
            m.scattered = false;
            m.shown = 0f;
            m.transform.position = hole.position - home.Way(hole);
            m.transform.localScale = Vector3.zero;
            m.gameObject.SetActive(true);
            if (m.anim != null) m.anim.Play("Fly", 0, Random.value);
            return m;
        }

        internal void Scatter()
        {
            scattered = true;
            lead = null;
            leave = Time.time + Random.Range(4f, 8f);
            side = Random.onUnitSphere;
            side.y = Mathf.Abs(side.y) * 0.6f + 0.35f;
        }

        private void OnDestroy() => count--;

        private void Rest()
        {
            Home = null;
            lead = hole = null;
            gameObject.SetActive(false);
            idle.Push(this);
        }

        private void Update()
        {
            float age = Time.time - born, dt = Time.deltaTime;
            if (age < 0f) { if (hole != null) transform.position = hole.position; return; }
            if (!scattered && (Home == null || hole == null)) Scatter();
            Vector3 at = transform.position, goal;
            float want, turn = 150f;
            bool back = false;
            if (scattered)
            {
                goal = at + side * 100f;
                want = 32f;
                if (Time.time > leave) { Gore.Poof(at, 0.8f, 0); Rest(); return; }
            }
            else if (age < 0.35f) { goal = at + way * 50f; want = speed; }
            else if (Time.time > leave)
            {
                // back into its hole
                back = true;
                Vector3 mouth = hole.position + Home.Way(hole) * 2.5f, to = hole.position - at;
                goal = to.magnitude < 5f ? hole.position : mouth;
                want = Mathf.Clamp(to.magnitude * 1.4f, 6f, 30f);
                turn = 260f;
                if (to.magnitude < 1.2f || Time.time > leave + 12f) { Rest(); return; }
            }
            else if (lead != null)
            {
                goal = lead.position + side * 7f;
                want = 46f;
            }
            else
            {
                // rounds about the rock, some high and some low
                Vector3 c = Home.Heart, r = at - c;
                r.y = 0f;
                float t = Time.time * 0.5f + seed, wide = 11f + 3.5f * Mathf.Sin(t * 0.7f);
                Vector3 ahead = Quaternion.Euler(0f, 50f * spin, 0f) * (r.sqrMagnitude > 0.1f ? r.normalized : way) * wide;
                goal = c + ahead + Vector3.up * (2f + 4.5f * Mathf.Sin(t));
                want = 12f + 3f * Mathf.Sin(t * 1.3f);
            }
            Vector3 aim = (goal - at).normalized;
            if (aim.sqrMagnitude > 0f) way = Vector3.RotateTowards(way, aim, turn * Mathf.Deg2Rad * dt, 0f);
            speed = Mathf.MoveTowards(speed, want, 30f * dt);
            Vector3 lean = Vector3.up + Vector3.ProjectOnPlane(aim, way) * 1.4f;
            transform.SetPositionAndRotation(at + way * speed * dt, Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(way, lean) * turned, 10f * dt));
            float room = back ? Mathf.Clamp01((hole.position - at).magnitude / 4f) : 1f;
            shown = Mathf.MoveTowards(shown, room, 3f * dt);
            transform.localScale = MissileSkate.Unfold(full * size, shown);
            if (anim != null) anim.SetFloat(Pace, Mathf.Lerp(1.3f, 2.6f, speed / 40f));
        }
    }
}
