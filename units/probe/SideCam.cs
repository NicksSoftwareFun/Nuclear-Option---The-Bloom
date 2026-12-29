using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BloomProbe
{
    // Test tool only. With -bloomstills <folder> the film cameras leave the player's view, HUD and window alone. A second camera takes the
    // pictures and writes them to the folder, so the game can be watched, or run in the background, while a test is going.
    internal static class SideCam
    {
        private static string folder;
        private static bool looked;
        private static Camera cam;
        private static RenderTexture target;
        private static float next, started;
        private static string shot = "";
        private static int drawn;
        private static int waiting, number;

        internal static bool On
        {
            get
            {
                if (looked) return folder != null;
                looked = true;
                var a = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(a, "-bloomstills");
                if (i < 0 || i + 1 >= a.Length) return false;
                folder = a[i + 1];
                Directory.CreateDirectory(folder);
                return true;
            }
        }

        internal static void Name(string name) { shot = Regex.Replace(name, "[^A-Za-z0-9_]+", "_"); started = Time.time; next = Time.time + 0.4f; number++; drawn = 0; }

        // fast moments are taken ten times a second, the rest once a second
        private static float Step => shot.Contains("throw") || shot.StartsWith("impact") || shot.StartsWith("fall") || shot.StartsWith("burst") ? 0.1f : 1f;

        internal static void Place(Vector3 at, Quaternion facing, float lens)
        {
            var main = CameraStateManager.i.mainCamera;
            if (cam == null)
            {
                target = new RenderTexture(1280, 720, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.D32_SFloat_S8_UInt);
                cam = new GameObject("Bloom side camera").AddComponent<Camera>();
                cam.CopyFrom(main);
                cam.tag = "Untagged";
                cam.targetTexture = target;
                cam.depth = main.depth - 10f;
                cam.enabled = false;
                cam.aspect = 1280f / 720f;
                var mine = cam.GetUniversalAdditionalCameraData();
                var his = main.GetUniversalAdditionalCameraData();
                mine.renderType = CameraRenderType.Base;
                mine.renderPostProcessing = his.renderPostProcessing;
                mine.volumeLayerMask = his.volumeLayerMask;
                mine.volumeTrigger = cam.transform;
                mine.renderShadows = true;
                mine.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                drawn = 0;
                // the mod draws its blood and smoke only near a camera it knows about
                var gore = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("TheBloom.Gore")).FirstOrDefault(t => t != null);
                gore?.GetField("Second", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.SetValue(null, cam.transform);
            }
            else if (drawn >= 3 && waiting < 4) { next = Time.time + Step; drawn = 0; Save(); }
            cam.nearClipPlane = main.nearClipPlane;
            cam.farClipPlane = main.farClipPlane;
            cam.transform.SetPositionAndRotation(at, facing);
            cam.fieldOfView = lens;
            // it draws the two frames before each picture as well: the crowd is only drawn for cameras that were on when the frame began
            cam.enabled = Time.time >= next;
            if (cam.enabled) drawn++;
        }

        private static void Save()
        {
            string file = Path.Combine(folder, $"{number:000}_{shot}_{Time.time - started:00.0}.jpg");
            System.Threading.Interlocked.Increment(ref waiting);
            AsyncGPUReadback.Request(target, 0, GraphicsFormat.R8G8B8A8_SRGB, r =>
            {
                if (r.hasError) { System.Threading.Interlocked.Decrement(ref waiting); return; }
                var raw = r.GetData<byte>().ToArray();
                Task.Run(() =>
                {
                    try { File.WriteAllBytes(file, ImageConversion.EncodeArrayToJPG(raw, GraphicsFormat.R8G8B8A8_SRGB, 1280, 720, 0, 88)); }
                    catch (Exception) { }
                    System.Threading.Interlocked.Decrement(ref waiting);
                });
            });
        }

        // a test in the background is no reason to run the machine flat out. -bloomfps sets another limit, 0 takes it off
        internal static void Calm()
        {
            if (!On) return;
            if (limit < 0)
            {
                var a = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(a, "-bloomfps");
                limit = i >= 0 && i + 1 < a.Length && int.TryParse(a[i + 1], out int n) ? n : 30;
            }
            if (limit == 0) return;
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != limit) Application.targetFrameRate = limit;
        }
        private static int limit = -1;
    }
}
