using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom
{
    // Bloom blood is the glowing amber of their ground growth (#FFB040) and their insides are orange and purple. There is no red in it on purpose: red blood gets games censored in China.
    // Two particle systems are shared by every animal, in the map's own coordinates so they stay put when the world origin moves.
    internal static class Gore
    {
        private static ParticleSystem drops, mist, wake, gas, gasBurst;
        private static Material dropMat, mistMat, wakeMat, gasMat;
        private static bool broken;
        private static float lastBurst;
        private static int close;

        private static readonly Color32 Amber = new Color32(255, 150, 40, 255), AmberDark = new Color32(255, 118, 20, 255);
        private static readonly Color32 Purple = new Color32(120, 40, 170, 255), PurpleDark = new Color32(70, 20, 110, 255);

        private static bool Ready()
        {
            if (broken || Datum.origin == null) return false;
            if (drops != null && mist != null && wake != null) return true;
            try
            {
                if (dropMat == null)
                {
                    // made in Unity and stored on the Skitter, so their shader variants are in the bundle
                    if (!Encyclopedia.i.TryGetPrefab("Bloom_Skitter", out var kit)) throw new Exception("no Bloom_Skitter prefab");
                    dropMat = kit.transform.Find("goreDrops").GetComponent<MeshRenderer>().sharedMaterial;
                    mistMat = kit.transform.Find("goreMist").GetComponent<MeshRenderer>().sharedMaterial;
                }
                drops = Make("BloomDrops", dropMat, 5000, 1.6f);
                mist = Make("BloomMist", mistMat, 4000, 0.12f);
                if (wakeMat == null)
                {
                    // the mist is too torn to join up into a trail, so the smoke has softer puffs of its own
                    wakeMat = new Material(mistMat);
                    var soft = Pictures.Sheet("smoke");
                    if (soft != null) wakeMat.SetTexture("_BaseMap", soft); else Plugin.Log.LogWarning("Bloom smoke has no picture of its own");
                }
                wake = Make("BloomWake", wakeMat, 14000, -0.004f);
                // the smoke curls where it hangs, spreads slowly and fades for most of its life
                var curl = wake.noise; curl.enabled = true; curl.separateAxes = false; curl.strength = 1.6f; curl.frequency = 0.05f; curl.scrollSpeed = 0.25f; curl.octaveCount = 2; curl.quality = ParticleSystemNoiseQuality.Medium;
                var widen = wake.sizeOverLifetime; widen.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.08f, 0.7f), new Keyframe(0.4f, 1f), new Keyframe(1f, 1.6f)));
                var fade = new Gradient();
                fade.colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.88f, 0.76f, 0.7f), 1f) };
                fade.alphaKeys = new[] { new GradientAlphaKey(0.4f, 0f), new GradientAlphaKey(1f, 0.02f), new GradientAlphaKey(0.55f, 0.35f), new GradientAlphaKey(0f, 1f) };
                var tint = wake.colorOverLifetime; tint.color = fade;
                return true;
            }
            catch (Exception e)
            {
                broken = true;
                Plugin.Log.LogWarning("Bloom gore is off: " + e.Message);
                return false;
            }
        }

        private static ParticleSystem Make(string name, Material mat, int max, float gravity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Datum.origin, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.Custom;
            main.customSimulationSpace = Datum.origin;
            main.gravityModifier = gravity;
            var em = ps.emission; em.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var g = new Gradient();
            g.colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) };
            g.alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.65f), new GradientAlphaKey(0f, 1f) };
            var col = ps.colorOverLifetime; col.enabled = true; col.color = g;
            var drag = ps.limitVelocityOverLifetime; drag.enabled = true; drag.drag = 0.6f; drag.limit = 1000f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true; sheet.numTilesX = 4; sheet.numTilesY = 4; sheet.animation = ParticleSystemAnimationType.WholeSheet;
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f, 0.999f);
            if (name == "BloomDrops")
            {
                // drops are drawn out along their flight
                r.renderMode = ParticleSystemRenderMode.Stretch; r.lengthScale = 1.1f; r.velocityScale = 0.035f;
            }
            else
            {
                var grow = ps.sizeOverLifetime; grow.enabled = true; grow.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.45f, 1f, 1f));
            }
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.maxParticleSize = name == "BloomDrops" ? 0.05f : 0.6f;
            ps.Play();
            return ps;
        }

        private static void Emit(ParticleSystem ps, Vector3 at, Vector3 vel, float size, float life, Color32 c)
        {
            ps.Emit(new ParticleSystem.EmitParams { position = Datum.origin.InverseTransformPoint(at), velocity = vel, startSize = size, startLifetime = life, startColor = c, rotation = ps != drops ? UnityEngine.Random.Range(0f, 360f) : 0f }, 1);
        }

        internal static bool Seen(Vector3 at, float far)
        {
            return Gap(at) < far;
        }

        // a second camera that looks at the scene beside the player's own
        internal static Transform Second;

        // metres to the nearest eye
        internal static float Gap(Vector3 at)
        {
            var c = CameraStateManager.i != null ? CameraStateManager.i.mainCamera : null;
            float d = c != null ? (c.transform.position - at).magnitude : 0f;
            return Second != null ? Mathf.Min(d, (Second.position - at).magnitude) : d;
        }

        // big is the length of the animal in metres
        internal static void Spurt(Vector3 at, Vector3 outward, Vector3 carry, float big)
        {
            if (!Seen(at, 1500f) || !Ready()) return;
            float k = Mathf.Clamp(big / 10f, 0.8f, 3f);
            for (int i = 0; i < 26; i++)
                Emit(drops, at, carry + (outward + UnityEngine.Random.insideUnitSphere * 0.6f).normalized * UnityEngine.Random.Range(3f, 9f) * Mathf.Sqrt(k), UnityEngine.Random.Range(0.12f, 0.42f) * k, UnityEngine.Random.Range(0.6f, 1.2f), UnityEngine.Random.value < 0.7f ? Amber : AmberDark);
            Emit(mist, at, carry + outward * 2f, UnityEngine.Random.Range(1.2f, 2.2f) * k, UnityEngine.Random.Range(0.4f, 0.8f), new Color32(255, 140, 40, 120));
        }

        // acid that lands: a low splash and a little steam
        internal static void Splat(Vector3 at, float size)
        {
            if (!Seen(at, 3000f) || !Ready()) return;
            for (int i = 0; i < 16; i++)
            {
                Vector3 v = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(2f, 7f);
                v.y = Mathf.Abs(v.y) + 2f;
                Emit(drops, at, v * Mathf.Sqrt(size), UnityEngine.Random.Range(0.12f, 0.4f) * size, UnityEngine.Random.Range(0.5f, 1.2f), UnityEngine.Random.value < 0.7f ? Amber : AmberDark);
            }
            for (int i = 0; i < 3; i++) Emit(mist, at + UnityEngine.Random.insideUnitSphere * 0.5f * size, Vector3.up * 2f, UnityEngine.Random.Range(1.5f, 2.6f) * size, UnityEngine.Random.Range(0.6f, 1.2f), new Color32(255, 150, 50, 110));
        }

        // the coral that spreads over the creep belongs to the swarm plugin, which calls this by name when a piece dies. size is its height
        internal static void Puff(Vector3 at, float size) => Poof(at + Vector3.up * size * 0.4f, Mathf.Clamp(size * 0.55f, 1f, 9f), UnityEngine.Random.Range(0, 5));

        // a spore cluster that bursts in the air
        internal static void Spores(Vector3 at, float size)
        {
            if (!Seen(at, 6000f) || !Ready()) return;
            for (int i = 0; i < 7; i++) Emit(mist, at + UnityEngine.Random.insideUnitSphere * size, UnityEngine.Random.insideUnitSphere * 5f, UnityEngine.Random.Range(2.5f, 4.5f) * size, UnityEngine.Random.Range(1f, 2.2f), (i & 1) == 1 ? new Color32(110, 40, 160, 170) : new Color32(150, 70, 190, 150));
            for (int i = 0; i < 14; i++) Emit(drops, at, UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(5f, 14f), UnityEngine.Random.Range(0.15f, 0.35f) * size, UnityEngine.Random.Range(0.6f, 1.3f), UnityEngine.Random.value < 0.6f ? Purple : Amber);
        }

        // An egg of this height bursts. The mist is wider than the animal inside, so nobody sees it appear.
        internal static void EggBurst(Vector3 at, float tall)
        {
            if (!Seen(at, 5000f) || !Ready()) return;
            float k = Mathf.Clamp(tall / 6f, 0.7f, 3f);
            for (int i = 0; i < 260; i++)
            {
                Vector3 way = UnityEngine.Random.onUnitSphere;
                way.y = Mathf.Abs(way.y) * 1.4f;
                Color32 c = i % 6 == 0 ? Purple : i % 3 == 0 ? AmberDark : Amber;
                Emit(drops, at + way * tall * 0.3f, way * UnityEngine.Random.Range(4f, 15f) * Mathf.Sqrt(k), (i % 7 == 0 ? UnityEngine.Random.Range(0.7f, 1.3f) : UnityEngine.Random.Range(0.15f, 0.55f)) * k, UnityEngine.Random.Range(1.3f, 3f), c);
            }
            for (int i = 0; i < 26; i++)
                Emit(mist, at + UnityEngine.Random.insideUnitSphere * tall * 0.55f, UnityEngine.Random.insideUnitSphere * 4f + Vector3.up * 1.5f, UnityEngine.Random.Range(0.7f, 1.2f) * tall, UnityEngine.Random.Range(0.8f, 1.9f), i % 3 == 0 ? new Color32(120, 50, 165, 220) : new Color32(255, 150, 50, 225));
        }

        // earth thrown up by something that digs its way out
        internal static void Soil(Vector3 at, Vector3 outward, float size, float power)
        {
            if (!Seen(at, 2500f) || !Ready()) return;
            for (int i = 0; i < 4; i++)
                Emit(drops, at, (outward * UnityEngine.Random.Range(1f, 4f) + Vector3.up * UnityEngine.Random.Range(4f, 9f) + UnityEngine.Random.insideUnitSphere * 1.5f) * (0.5f + power), UnityEngine.Random.Range(0.15f, 0.5f) * size, UnityEngine.Random.Range(0.8f, 1.6f), i == 0 ? AmberDark : new Color32(46, 32, 22, 255));
        }

        internal static void Dust(Vector3 at, float size)
        {
            if (!Seen(at, 3000f) || !Ready()) return;
            Emit(mist, at + Vector3.up * 0.3f * size, UnityEngine.Random.insideUnitSphere * 1.5f + Vector3.up * 1.2f, size * UnityEngine.Random.Range(0.6f, 1f), UnityEngine.Random.Range(1f, 2f), new Color32(92, 74, 56, 130));
        }

        // a growth goes up in smoke: purple, amber or teal, with a few glowing sparks
        internal static void Poof(Vector3 at, float size, int hue)
        {
            if (!Seen(at, 9000f) || !Ready()) return;
            hue = Mathf.Abs(hue) % 5;
            Color32 a = hue < 3 ? new Color32(150, 55, 205, 225) : hue == 3 ? new Color32(255, 160, 50, 215) : new Color32(40, 165, 165, 220), b = hue < 3 ? new Color32(100, 35, 165, 215) : hue == 3 ? new Color32(205, 95, 40, 205) : new Color32(75, 60, 175, 210);
            for (int i = 0; i < 9; i++) Emit(mist, at + UnityEngine.Random.insideUnitSphere * size * 0.7f, UnityEngine.Random.insideUnitSphere * size * 0.5f + Vector3.up * (1f + size * 0.3f), size * UnityEngine.Random.Range(1.3f, 2.4f), UnityEngine.Random.Range(2.5f, 5.5f), (i & 1) == 0 ? a : b);
            for (int i = 0; i < 6; i++) Emit(drops, at, UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(2f, 6f) + Vector3.up * 3f, UnityEngine.Random.Range(0.06f, 0.14f) * size, UnityEngine.Random.Range(0.6f, 1.4f), hue < 3 ? Purple : Amber);
        }

        // the big slow dust around a rock that comes down
        internal static void Cloud(Vector3 at, Vector3 away, float size)
        {
            if (!Seen(at, 12000f) || !Ready()) return;
            for (int i = 0; i < 2; i++)
                Emit(mist, at + UnityEngine.Random.insideUnitSphere * size * 0.5f, away * size * UnityEngine.Random.Range(0.3f, 0.7f) + Vector3.up * UnityEngine.Random.Range(0.08f, 0.3f) * size, size * UnityEngine.Random.Range(1.5f, 2.6f), UnityEngine.Random.Range(5f, 9f), i == 0 ? new Color32(186, 168, 150, 225) : new Color32(150, 134, 130, 220));
        }

        // stone dust that rolls away from a falling boulder
        internal static void Rockdust(Vector3 at, float size, float power)
        {
            if (!Seen(at, 9000f) || !Ready()) return;
            for (int i = 0; i < 2; i++)
            {
                Vector3 way = UnityEngine.Random.insideUnitSphere;
                way.y = Mathf.Abs(way.y) * 0.5f;
                Emit(mist, at + way * size * 0.4f, way * 5f * power + Vector3.up * 1.2f, size * UnityEngine.Random.Range(0.9f, 1.7f), UnityEngine.Random.Range(2.5f, 5f), i == 0 ? new Color32(96, 84, 88, 150) : new Color32(74, 62, 72, 150));
            }
            for (int i = 0; i < 3; i++) Emit(drops, at, UnityEngine.Random.onUnitSphere * 5f * power + Vector3.up * 4f, UnityEngine.Random.Range(0.05f, 0.13f) * size, UnityEngine.Random.Range(0.8f, 1.6f), new Color32(52, 46, 54, 255));
        }

        // white water around something that comes up from the deep
        internal static void Spray(Vector3 at, float size, float power)
        {
            if (!Seen(at, 5000f) || !Ready()) return;
            for (int i = 0; i < 5; i++) Emit(drops, at, (Vector3.up * UnityEngine.Random.Range(5f, 13f) + UnityEngine.Random.insideUnitSphere * 4f) * (0.5f + power), UnityEngine.Random.Range(0.1f, 0.3f) * size, UnityEngine.Random.Range(0.8f, 1.8f), new Color32(150, 165, 170, 200));
            Emit(mist, at, Vector3.up * 3f * power + UnityEngine.Random.insideUnitSphere * 2f, UnityEngine.Random.Range(1.2f, 2.4f) * size, UnityEngine.Random.Range(1f, 2f), new Color32(170, 185, 190, 110));
        }

        // a black smoker breathes out: slow dark mineral smoke, lit from below at the mouth
        internal static void Smoke(Vector3 at)
        {
            if (!Seen(at, 9000f) || !Ready()) return;
            Emit(mist, at, Vector3.up * UnityEngine.Random.Range(7f, 11f) + UnityEngine.Random.insideUnitSphere * 1.2f + new Vector3(2.5f, 0f, 1f), UnityEngine.Random.Range(9f, 15f), UnityEngine.Random.Range(6f, 9f), new Color32(34, 30, 38, 150));
            if (UnityEngine.Random.value < 0.4f) Emit(drops, at, Vector3.up * UnityEngine.Random.Range(9f, 16f) + UnityEngine.Random.insideUnitSphere * 3f, UnityEngine.Random.Range(0.3f, 0.7f), UnityEngine.Random.Range(1.5f, 2.5f), Amber);
        }

        // the chimneys of the great floating reef, which are to be seen from far out at sea
        internal static void Plume(Vector3 at)
        {
            if (!Seen(at, 40000f) || !Ready()) return;
            Emit(mist, at, Vector3.up * UnityEngine.Random.Range(9f, 14f) + UnityEngine.Random.insideUnitSphere * 2f + new Vector3(5f, 0f, 2f), UnityEngine.Random.Range(34f, 58f), UnityEngine.Random.Range(17f, 24f), new Color32(36, 31, 42, 165));
            if (Seen(at, 6000f)) for (int i = 0; i < 2; i++) Emit(drops, at, Vector3.up * UnityEngine.Random.Range(12f, 24f) + UnityEngine.Random.insideUnitSphere * 5f, UnityEngine.Random.Range(0.6f, 1.3f), UnityEngine.Random.Range(2f, 3.5f), Amber);
        }

        // one puff of the smoke behind a Bloom missile. strong is 0 for a thin breath and 1 for a thick one
        internal static void Breath(Vector3 at, Vector3 speed, float size, float life, float strong, float dark)
        {
            if (!Seen(at, 14000f) || !Ready()) return;
            Color32 c = Color32.Lerp(new Color32(255, 176, 64, 153), new Color32(215, 106, 28, 153), dark + UnityEngine.Random.Range(-0.15f, 0.15f));
            c.a = (byte)(c.a * Mathf.Lerp(0.45f, 1f, strong));
            Emit(wake, at, speed + UnityEngine.Random.insideUnitSphere * (0.5f + size * 0.05f), size, life, c);
            // sparks that fall out of the thick parts
            if (strong > 0.5f && UnityEngine.Random.value < 0.15f && Seen(at, 3500f)) Emit(drops, at, speed * 2f + UnityEngine.Random.insideUnitSphere * 2.5f, size * UnityEngine.Random.Range(0.015f, 0.035f), UnityEngine.Random.Range(0.9f, 2f), Amber);
        }

        // Nerve gas, green and yellow. The burst is seen at once in the air and rolls down to its place; the puffs that
        // keep the cloud alive come and go slowly, so that none is seen to appear.
        private static bool GasReady()
        {
            if (!Ready()) return false;
            if (gas != null && gasBurst != null) return true;
            if (gasMat == null)
            {
                // the puffs of the smoke fill a tenth of their squares, which leaves a gas cloud in tufts
                var soft = Pictures.Sheet("gas");
                gasMat = new Material(soft != null ? mistMat : wakeMat);
                if (soft != null) gasMat.SetTexture("_BaseMap", soft); else Plugin.Log.LogWarning("Bloom gas has no picture of its own");
            }
            if (gas != null) UnityEngine.Object.Destroy(gas.gameObject);
            if (gasBurst != null) UnityEngine.Object.Destroy(gasBurst.gameObject);
            gas = GasSystem("BloomGas", 0.9f,
                new AnimationCurve(new Keyframe(0f, 0.7f), new Keyframe(1f, 1.2f)),
                new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0.85f, 0.6f), new GradientAlphaKey(0f, 1f));
            gasBurst = GasSystem("BloomGasBurst", 0f,
                new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(0.05f, 0.6f), new Keyframe(0.25f, 0.9f), new Keyframe(1f, 1.25f)),
                new GradientAlphaKey(0.7f, 0f), new GradientAlphaKey(1f, 0.015f), new GradientAlphaKey(0.8f, 0.45f), new GradientAlphaKey(0f, 1f));
            // thrown out fast and at rest after a fifth of its life. Drag cannot do this: it takes the same few metres a
            // second off every puff, so the fast ones went on into the ground.
            var slow = gasBurst.limitVelocityOverLifetime; slow.enabled = false;
            var speed = gasBurst.velocityOverLifetime; speed.enabled = true; speed.speedModifier = new ParticleSystem.MinMaxCurve(1f, Throw);
            throwSum = 0f;
            for (int i = 0; i < 500; i++) throwSum += Throw.Evaluate((i + 0.5f) / 500f) / 500f;
            return true;
        }

        private static readonly AnimationCurve Throw = new AnimationCurve(new Keyframe(0f, 1f, -10f, -10f), new Keyframe(0.08f, 0.4f, -5f, -5f), new Keyframe(0.2f, 0.02f, 0f, 0f), new Keyframe(1f, 0.005f, 0f, 0f));
        private static float throwSum = 0.1f;

        // a puff of the burst that comes to rest this far from where it starts
        private static void ThrowGas(Vector3 at, Vector3 way, float size, float life, Color32 c) => EmitGas(gasBurst, at, way / (throwSum * life), size, life, c);

        private static ParticleSystem GasSystem(string name, float slow, AnimationCurve size, params GradientAlphaKey[] alpha)
        {
            var ps = Make(name, gasMat, 3000, 0f);
            var drag = ps.limitVelocityOverLifetime; drag.drag = slow; drag.multiplyDragByParticleSize = false; drag.multiplyDragByParticleVelocity = false;
            var curl = ps.noise; curl.enabled = true; curl.separateAxes = false; curl.strength = 1.2f; curl.frequency = 0.03f; curl.scrollSpeed = 0.2f; curl.octaveCount = 2; curl.quality = ParticleSystemNoiseQuality.Medium;
            var widen = ps.sizeOverLifetime; widen.size = new ParticleSystem.MinMaxCurve(1f, size);
            var fade = new Gradient();
            fade.colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.8f, 0.85f, 0.7f), 1f) };
            fade.alphaKeys = alpha;
            var tint = ps.colorOverLifetime; tint.color = fade;
            // a puff keeps one shape for its whole life and turns slowly
            var sheet = ps.textureSheetAnimation;
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.999f);
            var turn = ps.rotationOverLifetime; turn.enabled = true; turn.z = new ParticleSystem.MinMaxCurve(-0.06f, 0.06f);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.sortMode = ParticleSystemSortMode.Distance;
            r.maxParticleSize = 1f;
            return ps;
        }

        // the light is painted into the picture from above, so a puff is only tilted a little
        private static void EmitGas(ParticleSystem ps, Vector3 at, Vector3 vel, float size, float life, Color32 c)
        {
            ps.Emit(new ParticleSystem.EmitParams { position = Datum.origin.InverseTransformPoint(at), velocity = vel, startSize = size, startLifetime = life, startColor = c, rotation = UnityEngine.Random.Range(-30f, 30f) }, 1);
        }

        // high is 0 at the ground, where the gas is darkest, and 1 at the top of the cloud
        private static Color32 GasColor(float high)
        {
            Color32 c = Color32.Lerp(new Color32(176, 160, 30, 255), new Color32(240, 222, 64, 255), Mathf.Clamp01(high * 0.6f + UnityEngine.Random.value * 0.55f));
            c.a = (byte)UnityEngine.Random.Range(86, 128);
            return c;
        }

        // the cloud is an oval: shape.x across the way the shell flew, shape.y along it, both times the radius
        private static Vector3 cloudWay = Vector3.forward;
        private static Vector2 cloudShape = Vector2.one;
        private static float cloudFlat; // 0 when the cloud has just opened, 1 when it has settled low and wide
        internal static void GasShape(Vector3 way, Vector2 shape, float flat = 0f) { way.y = 0f; cloudWay = way.sqrMagnitude > 0.01f ? way.normalized : Vector3.forward; cloudShape = shape; cloudFlat = Mathf.Clamp01(flat); }

        private static Vector3 InCloud(Vector3 mid, float radius, out float high)
        {
            Vector2 flat = UnityEngine.Random.insideUnitCircle * 0.78f;
            high = Mathf.Pow(UnityEngine.Random.value, 1.6f);
            float tall = Mathf.Sqrt(1f - flat.sqrMagnitude) * Mathf.Lerp(0.5f, 0.1f, cloudFlat);
            Vector3 across = Vector3.Cross(Vector3.up, cloudWay);
            Vector3 at = mid + (across * flat.x * cloudShape.x + cloudWay * flat.y * cloudShape.y) * radius;
            // it follows a slope, unless the cloud hangs in the air
            if (Physics.Linecast(at + Vector3.up * radius * 0.5f, at - Vector3.up * radius * 0.5f, out var hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)) at.y = Mathf.Max(hit.point.y, Datum.LocalSeaY);
            return at + Vector3.up * (high * tall + 0.05f) * radius;
        }

        internal static void GasBurst(Vector3 at, Vector3 mid, float radius)
        {
            if (!Seen(at, 14000f) || !GasReady()) return;
            // the ball that hangs where the shell opened
            for (int i = 0; i < 24; i++)
                ThrowGas(at + UnityEngine.Random.insideUnitSphere * radius * 0.08f, UnityEngine.Random.insideUnitSphere * radius * 0.3f, radius * UnityEngine.Random.Range(0.4f, 0.7f), UnityEngine.Random.Range(2.5f, 4.5f), GasColor(1f));
            // the gas that is thrown out and down
            for (int i = 0; i < 60; i++)
            {
                Vector3 to = InCloud(mid, radius, out float high);
                ThrowGas(at + UnityEngine.Random.insideUnitSphere * radius * 0.05f, to - at, radius * UnityEngine.Random.Range(0.6f, 1f), UnityEngine.Random.Range(8f, 14f), GasColor(high));
            }
            // liquid that has not turned to gas yet
            for (int i = 0; i < 40; i++)
                Emit(drops, at, (InCloud(mid, radius, out _) - at) * UnityEngine.Random.Range(0.7f, 1.3f), radius * UnityEngine.Random.Range(0.008f, 0.02f), UnityEngine.Random.Range(0.6f, 1.6f), new Color32(200, 220, 60, 255));
        }

        // left is how many seconds the cloud still has
        internal static void GasPuff(Vector3 mid, float radius, float left)
        {
            if (!Seen(mid, 14000f) || !GasReady()) return;
            Vector3 at = InCloud(mid, radius, out float high);
            Vector3 way = at - mid; way.y = 0f;
            EmitGas(gas, at, way.normalized * UnityEngine.Random.Range(0f, 1.5f), radius * UnityEngine.Random.Range(0.7f, 1.05f) * Mathf.Lerp(1f, 0.5f, cloudFlat), Mathf.Min(UnityEngine.Random.Range(9f, 14f), left + 3f), GasColor(high));
        }

        // fewer and wider puffs for a missile that is far away
        internal static float Thin(Vector3 at)
        {
            return Mathf.Clamp(Gap(at) / 2500f, 1f, 3f);
        }

        // the smear around an artillery glob, seen from far away
        internal static void Trail(Vector3 at, Vector3 speed, float size)
        {
            if (!Seen(at, 9000f) || !Ready()) return;
            Emit(mist, at, speed * 0.04f + UnityEngine.Random.insideUnitSphere, size * UnityEngine.Random.Range(0.8f, 1.3f), UnityEngine.Random.Range(1f, 1.9f), new Color32(255, 150, 45, 120));
            Emit(drops, at + UnityEngine.Random.insideUnitSphere * size * 0.4f, speed * 0.25f + UnityEngine.Random.insideUnitSphere * 2f, size * UnityEngine.Random.Range(0.12f, 0.28f), UnityEngine.Random.Range(0.9f, 1.8f), Amber);
        }

        // acid that eats into the ground
        internal static void Fizz(Vector3 at, float size)
        {
            if (!Seen(at, 3500f) || !Ready()) return;
            Emit(mist, at + Vector3.up * 0.3f, Vector3.up * UnityEngine.Random.Range(1f, 2.5f), size * UnityEngine.Random.Range(0.8f, 1.5f), UnityEngine.Random.Range(0.8f, 1.6f), new Color32(255, 160, 50, 110));
            for (int i = 0; i < 3; i++) Emit(drops, at, Vector3.up * UnityEngine.Random.Range(2f, 5f) + UnityEngine.Random.insideUnitSphere * 1.5f, size * UnityEngine.Random.Range(0.08f, 0.2f), UnityEngine.Random.Range(0.4f, 0.8f), Amber);
        }

        // what falls off a shot in flight
        internal static void Drip(Vector3 at, Vector3 speed, float size, bool spore)
        {
            if (!Seen(at, 2500f) || !Ready()) return;
            Emit(drops, at + UnityEngine.Random.insideUnitSphere * 0.3f * size, Vector3.ClampMagnitude(speed * 0.1f, 14f) + UnityEngine.Random.insideUnitSphere * 2f, UnityEngine.Random.Range(0.18f, 0.42f) * size, UnityEngine.Random.Range(0.5f, 1.1f), spore && UnityEngine.Random.value < 0.25f ? Purple : Amber);
        }

        internal static void Burst(Vector3 at, Vector3 carry, float big)
        {
            if (!Seen(at, 4000f) || !Ready()) return;
            float k = Mathf.Clamp(big / 10f, 0.8f, 4f), fast = Mathf.Sqrt(k);
            // the rest of a pack that dies in the same instant shares one cloud and throws fewer drops
            int crowd = Time.time - lastBurst < 0.25f ? ++close : close = 0;
            lastBurst = Time.time;
            int n = Mathf.Max(60, 230 - crowd * 45);
            for (int i = 0; i < n; i++)
            {
                Color32 c = i % 5 >= 3 ? (UnityEngine.Random.value < 0.5f ? Purple : PurpleDark) : (UnityEngine.Random.value < 0.6f ? Amber : AmberDark);
                Vector3 v = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(3f, 11f);
                v.y = Mathf.Abs(v.y) * 1.3f;
                Emit(drops, at + UnityEngine.Random.insideUnitSphere * k, carry * 0.5f + v * fast, (i % 9 == 0 ? UnityEngine.Random.Range(0.5f, 0.9f) : UnityEngine.Random.Range(0.15f, 0.6f)) * k, UnityEngine.Random.Range(1.2f, 2.6f), c);
            }
            for (int i = 0; i < Mathf.Max(3, 12 - crowd * 3); i++)
                Emit(mist, at + UnityEngine.Random.insideUnitSphere * 1.5f * k, carry * 0.4f + UnityEngine.Random.insideUnitSphere * 3f * fast, UnityEngine.Random.Range(2.5f, 5f) * k, UnityEngine.Random.Range(0.9f, 1.8f), (i & 1) == 1 ? new Color32(110, 40, 160, 160) : new Color32(255, 140, 40, 150));
        }
    }

    // blood from every hit that does damage, on the server and on clients
    internal class Bleed : MonoBehaviour
    {
        private Unit unit;
        private float next;

        internal static void On(Unit u)
        {
            var b = u.gameObject.AddComponent<Bleed>();
            b.unit = u;
            foreach (var p in u.GetComponentsInChildren<UnitPart>()) { var part = p; part.onApplyDamage += d => b.Hit(part, d); }
        }

        private void Hit(UnitPart part, UnitPart.OnApplyDamage d)
        {
            if (this == null || unit == null || unit.disabled || Time.time < next || d.pierceDamage + d.blastDamage < 0.3f) return;
            next = Time.time + 0.07f;
            var beast = Beast.Of(unit);
            if (beast != null) beast.Hurt();
            var col = part.GetComponent<Collider>();
            Vector3 way = UnityEngine.Random.onUnitSphere;
            way.y = Mathf.Abs(way.y);
            Vector3 mid = col != null ? col.bounds.center : part.transform.position, at = col != null ? col.ClosestPoint(mid + way * 60f) : mid;
            Gore.Spurt(at, way, unit.rb != null ? unit.rb.linearVelocity * 0.8f : Vector3.zero, unit.definition.length);
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.UnitDisabled))]
    internal static class DeathPatch
    {
        private static void Postfix(Unit __instance, bool nowDisabled)
        {
            if (!nowDisabled || !Plugin.InGame || __instance.definition == null) return;
            string key = __instance.definition.jsonKey;
            if (key == null || !key.StartsWith("Bloom_") || key == "Bloom_HiveBoulder" || key == Mortar.Glob || key.EndsWith("Carrier")) return;
            if (key.StartsWith("Bloom_ReefWall")) { Crumble.Building(__instance); return; }
            WaveControl.Died(__instance);
            bool building = __instance is Building;
            if (__instance is Scenery) { Crumble.Coral(__instance); return; }
            if (building && __instance.GetComponent<Sprawl>() == null) Crumble.Building(__instance);
            Gore.Burst(__instance.transform.position + Vector3.up * (building ? __instance.definition.height * 0.35f : 0.5f), __instance.rb != null && !building ? __instance.rb.linearVelocity : Vector3.zero, __instance.definition.length);
        }
    }
}
