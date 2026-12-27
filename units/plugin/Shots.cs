using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom
{
    // Draws what Bloom animals spit and throw. The game draws every shot as a glowing streak, which reads as gunfire,
    // so these weapons fire without tracers and their acid, spines and spores are drawn here as solid tumbling bodies.
    internal class Shots : MonoBehaviour
    {
        internal enum Kind { Acid, Spine, Spore, Stream }
        private struct Look { public Kind kind; public float size; public Look(Kind k, float s) { kind = k; size = s; } }
        private class Shot { public BulletSim.Bullet bullet; public float born, seed; public Vector3 speed; public bool live; }

        // width of a glob or length of a spine in metres
        private static readonly Dictionary<string, Look> looks = new Dictionary<string, Look>
        {
            { "Skitter_Spines", new Look(Kind.Spine, 2.8f) },
            { "Lobber_Acid", new Look(Kind.Acid, 2.6f) },
            { "Ironback_Spit", new Look(Kind.Acid, 2.1f) },
            { "Matron_Spray", new Look(Kind.Acid, 1.0f) },
            { "Matron_Spit", new Look(Kind.Acid, 3.0f) },
            { "Snapjaw_Spit", new Look(Kind.Acid, 3.2f) },
            { "Tyrant_Bile", new Look(Kind.Acid, 5.4f) },
            { "Tyrant_Spines", new Look(Kind.Spine, 6.9f) },
            { "Spitter_Acid", new Look(Kind.Acid, 2.2f) },
            { "Sprayer_Acid", new Look(Kind.Stream, 1.15f) },
            { "Spore_Burst", new Look(Kind.Spore, 2.7f) },
            { "Reef_Spores", new Look(Kind.Spore, 3.7f) },
            { "Quillback_Spit", new Look(Kind.Acid, 2.4f) },
            { "Quillback_Quills", new Look(Kind.Spine, 4.0f) },
        };
        private static readonly AccessTools.FieldRef<BulletSim, List<BulletSim.Bullet>> bulletsOf = AccessTools.FieldRefAccess<BulletSim, List<BulletSim.Bullet>>("bullets");
        private static readonly Mesh[] mesh = new Mesh[3];
        private static readonly Material[][] mats = new Material[3][];

        private BulletSim sim;
        private Look look;
        private float drip;
        private readonly List<Shot> shots = new List<Shot>();

        internal static void On(BulletSim sim, Gun gun)
        {
            if (gun == null || !looks.TryGetValue(gun.name, out var look) || !Ready()) return;
            var s = sim.gameObject.AddComponent<Shots>();
            s.sim = sim;
            s.look = look;
        }

        private static bool Ready()
        {
            if (mesh[0] != null) return true;
            if (!Encyclopedia.i.TryGetPrefab("Bloom_Skitter", out var kit)) return false;
            string[] names = { "shotAcid", "shotSpine", "shotSpore" };
            for (int i = 2; i >= 0; i--)
            {
                var t = kit.transform.Find(names[i]);
                if (t == null) { Plugin.Log.LogWarning("Bloom shots cannot be drawn: " + names[i] + " is missing"); return false; }
                mats[i] = t.GetComponent<MeshRenderer>().sharedMaterials;
                mesh[i] = t.GetComponent<MeshFilter>().sharedMesh;
            }
            return true;
        }

        private void LateUpdate()
        {
            var cam = CameraStateManager.i != null ? CameraStateManager.i.mainCamera : null;
            var list = bulletsOf(sim);
            foreach (var s in shots) s.live = false;
            foreach (var b in list)
            {
                if (!b.active) continue;
                Shot found = null;
                foreach (var s in shots) if (s.bullet == b) { found = s; break; }
                if (found == null) shots.Add(found = new Shot { bullet = b, born = Time.time, seed = Random.value * 100f });
                found.live = true;
                found.speed = b.velocity;
            }
            drip += Time.deltaTime;
            bool drop = drip > 0.05f;
            if (drop) drip = 0f;
            float ahead = Time.time - Time.fixedTime;
            for (int i = shots.Count - 1; i >= 0; i--)
            {
                var s = shots[i];
                Vector3 at = s.bullet.position.ToLocalPosition();
                if (!s.live)
                {
                    shots.RemoveAt(i);
                    if (look.kind == Kind.Spore) Gore.Spores(at, look.size);
                    else if (s.bullet.impacted) Gore.Splat(at, look.kind == Kind.Spine ? look.size * 0.25f : look.size);
                    continue;
                }
                at += s.speed * ahead;
                Draw(s, at, cam);
                if (drop && look.kind != Kind.Spine && (look.kind != Kind.Stream || Random.value < 0.12f)) Gore.Drip(at, s.speed, look.size, look.kind == Kind.Spore);
            }
        }

        private void Draw(Shot s, Vector3 at, Camera cam)
        {
            float age = Time.time - s.born, t = age + s.seed;
            float far = cam != null ? (cam.transform.position - at).magnitude : 0f;
            // it swells as it leaves the mouth, and never shrinks to nothing in the distance
            float size = Mathf.Max(look.size, far * 0.004f) * Mathf.Clamp01(0.35f + age * 4f);
            var fly = Quaternion.LookRotation(s.speed.sqrMagnitude > 0.01f ? s.speed : Vector3.forward);
            if (look.kind == Kind.Spine)
            {
                Put(1, at, fly * Quaternion.Euler(0f, 0f, t * 500f), new Vector3(size, size, size));
                return;
            }
            if (look.kind == Kind.Spore)
            {
                // a loose cluster that turns around itself
                for (int k = 0; k < 6; k++)
                {
                    Vector3 off = Quaternion.Euler(t * 90f + k * 60f, t * 130f + k * 117f, 0f) * Vector3.forward * size * (0.45f + 0.1f * Mathf.Sin(t * 5f + k));
                    Put(2, at + off, Quaternion.Euler(t * 70f + k * 40f, k * 90f, 0f), Vector3.one * size * (0.38f + 0.05f * (k % 3)));
                }
                return;
            }
            if (look.kind == Kind.Stream)
            {
                // a jet: long drops close behind each other, one mesh each, because hundreds of them are in the air
                Put(0, at, fly * Quaternion.Euler(0f, 0f, t * 60f), new Vector3(size, size, size * 3.4f));
                return;
            }
            float wobble = 0.12f * Mathf.Sin(t * 14f);
            Put(0, at, fly * Quaternion.Euler(0f, 0f, t * 80f), new Vector3(size * (1f - wobble), size * (1f + wobble), size * (1.35f + wobble)));
            // smaller globs torn off behind it
            Vector3 back = -s.speed.normalized;
            for (int k = 1; k <= 3; k++)
            {
                Vector3 side = fly * new Vector3(Mathf.Sin(t * 6f + k * 2f), Mathf.Cos(t * 5f + k * 3f), 0f) * size * 0.22f;
                Put(0, at + back * size * (0.55f + 0.6f * k) + side, fly, Vector3.one * size * (0.52f - 0.12f * k));
            }
        }

        private static void Put(int kind, Vector3 at, Quaternion turn, Vector3 size)
        {
            var m = Matrix4x4.TRS(at, turn, size);
            for (int i = 0; i < mats[kind].Length; i++) Graphics.DrawMesh(mesh[kind], m, mats[kind][i], 0, null, i, null, UnityEngine.Rendering.ShadowCastingMode.On, true);
        }
    }

    [HarmonyPatch(typeof(BulletSim), nameof(BulletSim.Create))]
    internal static class ShotPatch
    {
        private static void Postfix(BulletSim __result, Gun gun)
        {
            if (__result != null && Plugin.InGame && !GameManager.IsHeadless) Shots.On(__result, gun);
        }
    }
}
