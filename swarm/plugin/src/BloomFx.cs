using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Amber blood when a Skate is hit, and an amber and purple goo burst when one dies.
    /// Two shared world-space particle systems, filled with Emit calls, so any number of hits
    /// cost two draw calls.
    /// </summary>
    internal static class BloomFx
    {
        private static ParticleSystem drops, mist;
        private static bool tried;

        private static readonly Color32 Amber = new Color32(255, 176, 64, 255); // creep glow amber #FFB040
        private static readonly Color32 AmberDark = new Color32(235, 150, 45, 255);
        private static readonly Color32 Purple = new Color32(120, 40, 170, 255);
        private static readonly Color32 PurpleDark = new Color32(70, 20, 110, 255);

        private static bool Ready()
        {
            if (drops != null && mist != null) return true;
            if (tried) return false;
            tried = true;
            try
            {
                Shader sh = FindShader("Universal Render Pipeline/Particles/Unlit");
                if (sh == null) { SwarmPlugin.Log.LogWarning("Bloom effects: particle shader not found"); return false; }
                Texture2D dot = MakeDot(64, 0.75f);
                Texture2D soft = MakeDot(64, 0.0f);

                // Prefer a clone of the game's own particle material: its shader variant is known to be
                // in the build, where keyword variants made from Shader.Find can render as flat squares.
                Material gameMat = GameParticleMaterial();
                if (gameMat != null)
                {
                    var dm = new Material(gameMat) { name = "BloomGooDrops" };
                    dm.mainTexture = dot; if (dm.HasProperty("_BaseMap")) dm.SetTexture("_BaseMap", dot);
                    var mm = new Material(gameMat) { name = "BloomGooMist" };
                    mm.mainTexture = soft; if (mm.HasProperty("_BaseMap")) mm.SetTexture("_BaseMap", soft);
                    drops = Make("BloomGooDrops", dm, 4000, 2.6f);
                    mist = Make("BloomGooMist", mm, 1500, 0.15f);
                    SwarmPlugin.Log.LogInfo($"Bloom effects use the game's particle material ({gameMat.shader.name})");
                    return true;
                }
                var dropMat = new Material(sh) { name = "BloomGooDrops" };
                dropMat.SetTexture("_BaseMap", dot);
                // HDR tint so the goo glows like the creep under the game's bloom.
                dropMat.SetColor("_BaseColor", new Color(2.2f, 2.2f, 2.2f, 1f));
                dropMat.SetFloat("_AlphaClip", 1f);
                dropMat.SetFloat("_Cutoff", 0.5f);
                dropMat.EnableKeyword("_ALPHATEST_ON");

                var mistMat = new Material(sh) { name = "BloomGooMist" };
                mistMat.SetTexture("_BaseMap", soft);
                mistMat.SetColor("_BaseColor", new Color(1.4f, 1.4f, 1.4f, 1f));
                mistMat.SetFloat("_Surface", 1f);
                mistMat.SetFloat("_Blend", 0f);
                mistMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mistMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mistMat.SetInt("_ZWrite", 0);
                mistMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mistMat.renderQueue = 3000;

                drops = Make("BloomGooDrops", dropMat, 4000, 1.6f);
                mist = Make("BloomGooMist", mistMat, 1500, 0.15f);
                return true;
            }
            catch (System.Exception ex)
            {
                SwarmPlugin.Log.LogWarning("Bloom effects off: " + ex.Message);
                return false;
            }
        }

        private static Material GameParticleMaterial()
        {
            var pem = SceneSingleton<ParticleEffectManager>.i;
            if (pem == null) return null;
            var f = typeof(ParticleEffectManager).GetField("globalParticleSystems", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var arr = f?.GetValue(pem) as System.Array;
            if (arr == null) return null;
            Material pick = null;
            var names = new System.Text.StringBuilder();
            foreach (object g in arr)
            {
                if (g == null) continue;
                string n = g.GetType().GetField("name")?.GetValue(g) as string;
                var ps = g.GetType().GetField("system")?.GetValue(g) as ParticleSystem;
                names.Append(n).Append(' ');
                var r = ps != null ? ps.GetComponent<ParticleSystemRenderer>() : null;
                if (r == null || r.sharedMaterial == null) continue;
                if (n == "ContactDust" || pick == null) pick = r.sharedMaterial;
            }
            SwarmPlugin.Log.LogInfo("Game particle systems: " + names);
            return pick;
        }

        private static Shader FindShader(string name)
        {
            Shader s = Shader.Find(name);
            if (s != null) return s;
            foreach (Shader x in Resources.FindObjectsOfTypeAll<Shader>()) if (x != null && x.name == name) return x;
            return null;
        }

        /// <summary>Round sprite; hard = 0 gives a soft puff, near 1 a sharp drop.</summary>
        private static Texture2D MakeDot(int n, float hard)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01((1f - r) / Mathf.Max(0.05f, 1f - hard));
                    byte shade = (byte)(200 + 55 * (1f - r * 0.6f));
                    px[y * n + x] = new Color32(shade, shade, shade, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        private static ParticleSystem Make(string name, Material mat, int max, float gravity)
        {
            var go = new GameObject(name);
            Object.DontDestroyOnLoad(go);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = gravity;
            main.startLifetime = 2f;
            main.startSpeed = 0f;
            main.startSize = 0.3f;
            var em = ps.emission; em.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.colorKeys = new GradientColorKey[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) };
            g.alphaKeys = new GradientAlphaKey[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) };
            col.color = g;
            var drag = ps.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 0.8f;
            drag.limit = 1000f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            if (gravity > 1f)
            {
                // Drops stretch along their motion so a burst reads as splatter, not floating balls.
                r.renderMode = ParticleSystemRenderMode.Stretch;
                r.velocityScale = 0.05f;
                r.lengthScale = 1.5f;
            }
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        private static void Emit(ParticleSystem ps, Vector3 pos, Vector3 vel, float size, float life, Color32 c)
        {
            var e = new ParticleSystem.EmitParams
            {
                position = pos,
                velocity = vel,
                startSize = size,
                startLifetime = life,
                startColor = c,
                applyShapeToPosition = false
            };
            ps.Emit(e, 1);
        }

        /// <summary>A round hits a Skate: a short amber spurt out of the wound plus a little mist.</summary>
        public static void Blood(Vector3 localPos, Vector3 bodyNormal, Vector3 flyerVel, Vector3 bulletVel, float scale = 1f)
        {
            if (!Ready()) return;
            if (!drops.isPlaying) drops.Play();
            if (!mist.isPlaying) mist.Play();
            Vector3 through = bulletVel.sqrMagnitude > 1f ? bulletVel.normalized : -bodyNormal;
            int nb = Mathf.RoundToInt(10 * Settings.FxDensity.Value);
            for (int k = 0; k < nb; k++)
            {
                // Most spray leaves the entry wound, some is carried through with the round.
                Vector3 dir = (k < 7 ? bodyNormal : through) + Random.insideUnitSphere * 0.5f;
                Vector3 v = flyerVel * 0.9f + dir.normalized * Random.Range(4f, 11f) * Mathf.Sqrt(scale);
                // Orange and purple only: no red in Bloom blood.
                float r = Random.value;
                Color32 c = r < 0.55f ? Amber : (r < 0.75f ? AmberDark : Purple);
                Emit(drops, localPos, v, Random.Range(0.12f, 0.32f) * scale, Random.Range(0.5f, 1.1f), c);
            }
            for (int k = 0; k < 2; k++)
                Emit(mist, localPos, flyerVel * 0.8f + bodyNormal * 2f + Random.insideUnitSphere, Random.Range(1.2f, 2f) * scale, Random.Range(0.4f, 0.7f), new Color32(255, 176, 64, 150));
        }

        /// <summary>A Skate dies: it bursts into amber and purple goo.</summary>
        public static void Goo(Vector3 localPos, Vector3 flyerVel, Vector3 push)
        {
            if (!Ready()) return;
            if (!drops.isPlaying) drops.Play();
            if (!mist.isPlaying) mist.Play();
            // A quick wet spray of streaks that falls fast, not a cloud of balls.
            for (int k = 0; k < 30; k++)
            {
                bool purple = k % 5 >= 3;
                Color32 c = purple ? (Random.value < 0.5f ? Purple : PurpleDark) : (Random.value < 0.6f ? Amber : AmberDark);
                Vector3 v = flyerVel * 0.6f + push + Random.insideUnitSphere * Random.Range(8f, 20f);
                Emit(drops, localPos + Random.insideUnitSphere * 0.8f, v, Random.Range(0.1f, 0.3f), Random.Range(0.7f, 1.5f), c);
            }
            for (int k = 0; k < 3; k++)
            {
                bool purple = k == 1;
                Color32 c = purple ? new Color32(60, 20, 90, 70) : new Color32(150, 95, 35, 70);
                Emit(mist, localPos + Random.insideUnitSphere * 1f, flyerVel * 0.5f + Random.insideUnitSphere * 3f, Random.Range(1.2f, 2f), Random.Range(0.3f, 0.6f), c);
            }
        }

        /// <summary>A ground creature dies: a smaller splash of amber and purple goo.</summary>
        private static int gooFrame, gooThisFrame;

        public static void GroundGoo(Vector3 localPos, Vector3 push, float scale = 1f)
        {
            if (!Ready()) return;
            if (!drops.isPlaying) drops.Play();
            if (!mist.isPlaying) mist.Play();
            // A bomb can kill a hundred at once: past a dozen bursts in one frame, later ones get a token splash.
            if (gooFrame != Time.frameCount) { gooFrame = Time.frameCount; gooThisFrame = 0; }
            gooThisFrame++;
            Camera cam = Camera.main;
            if (cam != null && (cam.transform.position - localPos).sqrMagnitude > 1500f * 1500f) return;
            int n = gooThisFrame <= 12 ? 14 : (gooThisFrame <= 40 ? 4 : 0);
            n = Mathf.RoundToInt(n * Settings.FxDensity.Value);
            if (n == 0) return;
            for (int k = 0; k < n; k++)
            {
                bool purple = k % 5 >= 3;
                Color32 c = purple ? (Random.value < 0.5f ? Purple : PurpleDark) : (Random.value < 0.6f ? Amber : AmberDark);
                Vector3 v = push * 0.5f + new Vector3(Random.Range(-4f, 4f), Random.Range(2f, 8f), Random.Range(-4f, 4f)) * Mathf.Sqrt(scale);
                Emit(drops, localPos + Vector3.up * (0.6f * scale) + Random.insideUnitSphere * (0.5f * scale), v, Random.Range(0.08f, 0.25f) * scale, Random.Range(0.6f, 1.2f), c);
            }
            Emit(mist, localPos + Vector3.up * (0.8f * scale), Vector3.up * 1.5f, Random.Range(1.8f, 2.8f) * scale, Random.Range(0.6f, 1.0f), (Random.value < 0.5f) ? new Color32(110, 40, 160, 150) : new Color32(255, 176, 64, 150));
        }

        /// <summary>Creep growth going: a soft puff of purple and amber smoke (used when The Bloom's own puff is missing).</summary>
        public static void Smoke(Vector3 localPos, float size)
        {
            if (!Ready()) return;
            if (!mist.isPlaying) mist.Play();
            Camera cam = Camera.main;
            if (cam != null && (cam.transform.position - localPos).sqrMagnitude > 2500f * 2500f) return;
            int n = Mathf.Clamp(Mathf.RoundToInt((2 + size * 0.4f) * Settings.FxDensity.Value), 1, 8);
            for (int k = 0; k < n; k++)
            {
                Color32 c = k % 2 == 0 ? new Color32(120, 45, 175, 170) : new Color32(255, 176, 64, 160);
                Emit(mist, localPos + Random.insideUnitSphere * (0.4f * size), Vector3.up * Random.Range(1f, 3f) + Random.insideUnitSphere * 1.5f,
                    Random.Range(0.7f, 1.2f) * Mathf.Max(1.5f, size), Random.Range(1.2f, 2.2f), c);
            }
        }

        // Dust kicked up by the crowd, from the game's own pooled ground dust.
        private static int dustId = -2;

        public static void Dust(Vector3 globalPos, Vector3 vel)
        {
            if (Random.value > Settings.FxDensity.Value) return;
            var pem = SceneSingleton<ParticleEffectManager>.i;
            if (pem == null) return;
            if (dustId == -2) { try { dustId = pem.GetSystemID("ContactDust"); } catch { dustId = -1; } }
            if (dustId < 0) return;
            pem.EmitParticles(dustId, 1, new GlobalPosition(globalPos), vel * 0.3f, 2f, 2.5f, 0.5f, 4.5f, 0.4f, 1f, 0.14f, 0.06f);
        }

        public static int LiveParticles() => (drops != null ? drops.particleCount : 0) + (mist != null ? mist.particleCount : 0);

        public static void Clear()
        {
            if (drops != null) drops.Clear();
            if (mist != null) mist.Clear();
        }
    }
}
