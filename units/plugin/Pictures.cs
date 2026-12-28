using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TheBloom
{
    // The Bloom's own main menu picture, and two loading pictures that only show for a mission with Bloom in it.
    // They sit in the plugin file because the menu opens before the unit bundle is ready.
    internal static class Pictures
    {
        private static readonly Dictionary<string, Sprite> made = new Dictionary<string, Sprite>();
        // looked up by name: the compiler for this framework cannot see past the method's newer overloads
        private static readonly System.Reflection.MethodInfo load = AccessTools.Method("UnityEngine.ImageConversion:LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });

        // a sheet of puffs for particles, with its transparency
        internal static Texture2D Sheet(string name)
        {
            using (var file = typeof(Pictures).Assembly.GetManifestResourceStream("TheBloom.art." + name + ".png"))
            {
                if (file == null) return null;
                var data = new byte[file.Length];
                int at = 0, n;
                while (at < data.Length && (n = file.Read(data, at, data.Length - at)) > 0) at += n;
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "Bloom_" + name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                if (load != null && (bool)load.Invoke(null, new object[] { t, data, true })) return t;
                Object.Destroy(t);
                return null;
            }
        }

        internal static Sprite Get(string name)
        {
            if (made.TryGetValue(name, out var s) && s != null) return s;
            using (var file = typeof(Pictures).Assembly.GetManifestResourceStream("TheBloom.art." + name + ".jpg"))
            {
                if (file == null) { Plugin.Log.LogWarning("picture " + name + " is missing"); return null; }
                var data = new byte[file.Length];
                int at = 0, n;
                while (at < data.Length && (n = file.Read(data, at, data.Length - at)) > 0) at += n;
                var t = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "Bloom_" + name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                if (load == null || !(bool)load.Invoke(null, new object[] { t, data, true })) { Plugin.Log.LogWarning("picture " + name + " cannot be read"); Object.Destroy(t); return null; }
                s = Sprite.Create(t, new Rect(0f, 0f, t.width, t.height), new Vector2(0.5f, 0.5f), 100f);
                s.name = t.name;
                s.hideFlags = HideFlags.HideAndDontSave;
                made[name] = s;
                return s;
            }
        }

        // The stock pictures are 2:1 and their fitter keeps that shape, so the fitter has to learn the new one.
        internal static void Hang(Image on, Sprite s)
        {
            on.sprite = s;
            var fit = on.GetComponent<AspectRatioFitter>();
            if (fit != null) fit.aspectRatio = s.rect.width / s.rect.height;
        }
    }

    [HarmonyPatch(typeof(MainMenu), "Awake")]
    internal static class MenuPicturePatch
    {
        private static void Postfix(MainMenu __instance)
        {
            if (GameManager.IsHeadless) return;
            int n = 0;
            foreach (var root in __instance.gameObject.scene.GetRootGameObjects())
                foreach (var image in root.GetComponentsInChildren<Image>(true))
                {
                    if (image.sprite == null || !image.sprite.name.StartsWith("MainMenuBackground")) continue;
                    var s = Pictures.Get("menu");
                    if (s == null) return;
                    Pictures.Hang(image, s);
                    n++;
                }
            Plugin.Log.LogInfo("Menu picture set on " + n + " image(s)");
        }
    }

    [HarmonyPatch(typeof(LoadingScreen), nameof(LoadingScreen.ShowLoadingScreen))]
    internal static class LoadingPicturePatch
    {
        private static float stockShape;

        private static void Postfix(LoadingScreen __instance, Sprite imageOverride, Image ___loadingImage, int ___activeCount)
        {
            if (GameManager.IsHeadless || imageOverride != null || ___loadingImage == null) return;
            // a mission start opens the screen first without a mission and asks again once it has one
            bool ours = FactionDress.Holds(MissionManager.CurrentMission), shown = ___loadingImage.sprite != null && ___loadingImage.sprite.name.StartsWith("Bloom_");
            if (___activeCount > 1 && (!ours || shown)) return;
            var fit = ___loadingImage.GetComponent<AspectRatioFitter>();
            if (stockShape == 0f && fit != null) stockShape = fit.aspectRatio;
            var s = ours ? Pictures.Get(Random.value < 0.5f ? "load1" : "load2") : null;
            if (s != null) { Pictures.Hang(___loadingImage, s); Plugin.Log.LogInfo("Loading picture " + s.name); }
            else if (fit != null && stockShape > 0f) fit.aspectRatio = stockShape;
        }
    }
}
