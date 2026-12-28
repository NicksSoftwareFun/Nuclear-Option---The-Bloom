using System.Collections.Generic;
using UnityEngine;

namespace TheBloom
{
    // The smoke behind a living Bloom missile. A rocket motor leaves an even white line, so this one is amber and ragged:
    // it comes in breaths of different strength, stops now and then, wanders from side to side and curls while it hangs in the air.
    internal class Wake : MonoBehaviour
    {
        private struct Look { public float size, step, life, sway; public Look(float size, float step, float life, float sway) { this.size = size; this.step = step; this.life = life; this.sway = sway; } }

        // width of a puff in metres, metres between puffs, seconds a puff lasts, metres the trail wanders
        private static readonly Dictionary<string, Look> looks = new Dictionary<string, Look>
        {
            { MissileSkate.Key, new Look(10f, 2.4f, 5f, 4f) },
            { Mortar.Glob, new Look(14f, 3.6f, 5f, 4f) },
            { "Bloom_HiveBoulder", new Look(52f, 12f, 9f, 12f) },
            { "Bloom_AcidSac", new Look(8f, 2.2f, 3.5f, 1.5f) },
        };

        private static bool told;

        private Missile body;
        private Look look;
        private Vector3 last;
        private float seed, gone, next;

        internal static void On(Missile m)
        {
            if (m.definition == null || m.definition.jsonKey == null || !looks.TryGetValue(m.definition.jsonKey, out var look)) return;
            // whatever smoke the stock weapon had that this one was copied from
            int stock = 0;
            foreach (var t in m.GetComponentsInChildren<TrailEmitter>(true)) { t.enabled = false; stock++; }
            foreach (var p in m.GetComponentsInChildren<ParticleSystem>(true)) { p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); p.GetComponent<ParticleSystemRenderer>().enabled = false; }
            foreach (var r in m.GetComponentsInChildren<TrailRenderer>(true)) r.enabled = false;
            var w = m.gameObject.AddComponent<Wake>();
            w.body = m;
            w.look = look;
            w.seed = Random.value * 500f;
            w.last = Datum.origin.InverseTransformPoint(m.transform.position);
            w.next = look.step;
            if (!told) { told = true; Plugin.Log.LogInfo($"Amber smoke on {m.definition.jsonKey}, {stock} stock trails off"); }
        }

        private void Update()
        {
            if (body == null || body.disabled) { enabled = false; return; }
            // in the map's coordinates, because the world origin moves
            Vector3 now = Datum.origin.InverseTransformPoint(transform.position), way = now - last;
            float far = way.magnitude;
            if (far < 0.01f) return;
            if (far > 400f) { last = now; return; } // it was put somewhere else
            way /= far;
            Vector3 side = Vector3.Cross(way, Mathf.Abs(way.y) < 0.9f ? Vector3.up : Vector3.right).normalized, up = Vector3.Cross(side, way);
            float thin = Gore.Thin(transform.position), speed = far / Mathf.Max(Time.deltaTime, 0.001f), done = 0f;
            while (done + next <= far)
            {
                done += next;
                gone += next;
                // breath runs from 0 to 1 along the way: thick knots, thin stretches and short gaps
                float s = gone / look.step, breath = Mathf.PerlinNoise(seed, s * 0.11f) * 0.65f + Mathf.PerlinNoise(s * 0.37f, seed) * 0.35f;
                next = look.step * thin * Mathf.Lerp(1.35f, 0.6f, breath) * Random.Range(0.6f, 1.4f);
                if (breath < 0.27f) continue;
                float strong = Mathf.InverseLerp(0.27f, 0.75f, breath);
                Vector3 off = (side * (Mathf.PerlinNoise(seed + 9f, s * 0.07f) - 0.5f) + up * (Mathf.PerlinNoise(s * 0.06f, seed + 31f) - 0.5f)) * 2f * look.sway;
                Vector3 at = Datum.origin.TransformPoint(last + way * done + off);
                Gore.Breath(at, way * speed * 0.03f, look.size * Mathf.Lerp(0.55f, 1.35f, strong) * Random.Range(0.7f, 1.3f) * Mathf.Sqrt(thin), look.life * Mathf.Lerp(0.45f, 1.1f, strong) * Random.Range(0.75f, 1.25f), strong, Mathf.PerlinNoise(s * 0.05f, seed + 77f) * 1.6f - 0.3f);
            }
            next -= far - done;
            last = now;
        }
    }
}
