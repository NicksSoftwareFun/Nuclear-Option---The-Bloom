using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace TheBloom.Swarm
{
    /// <summary>
    /// A hidden camera for test films (Nick 12-28 18:49: a test must keep running, and leave his view alone, while he
    /// watches in the spectator camera or uses the PC with the game in the background). Shots move this camera, never
    /// the player's, and the recorder reads frames from its own picture instead of the screen.
    /// </summary>
    internal static class FilmCam
    {
        public const int Width = 1280, Height = 720;
        public static Camera Cam;
        public static RenderTexture Target;
        public static bool Active => Cam != null && Cam.enabled;

        public static void Place(Vector3 local, Quaternion rot, float fov)
        {
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            Camera main = csm != null && csm.mainCamera != null ? csm.mainCamera : Camera.main;
            if (main == null) return;
            if (Cam == null)
            {
                Target = new RenderTexture(Width, Height, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.D32_SFloat_S8_UInt);
                Cam = new GameObject("Bloom film camera").AddComponent<Camera>();
                Object.DontDestroyOnLoad(Cam.gameObject);
                Cam.CopyFrom(main);
                Cam.tag = "Untagged";
                Cam.targetTexture = Target;
                Cam.depth = main.depth - 10f;
                Cam.aspect = Width / (float)Height;
                CopyUrp(main, Cam);
            }
            Cam.enabled = true;
            Cam.nearClipPlane = main.nearClipPlane;
            Cam.farClipPlane = Mathf.Max(main.farClipPlane, 30000f);
            Cam.transform.SetPositionAndRotation(local, rot);
            Cam.fieldOfView = fov;
        }

        // The pipeline's per-camera settings (post effects, volumes, shadows), copied by name: this plugin builds
        // without the render pipeline assembly.
        private static void CopyUrp(Camera from, Camera to)
        {
            try
            {
                Component his = null;
                foreach (Component c in from.GetComponents<Component>()) if (c != null && c.GetType().Name == "UniversalAdditionalCameraData") { his = c; break; }
                if (his == null) return;
                System.Type t = his.GetType();
                Component mine = to.GetComponent(t) ?? to.gameObject.AddComponent(t);
                foreach (string p in new[] { "renderPostProcessing", "volumeLayerMask", "renderShadows", "antialiasing", "antialiasingQuality", "requiresDepthTexture", "requiresColorTexture" })
                {
                    var prop = t.GetProperty(p);
                    if (prop != null && prop.CanRead && prop.CanWrite) prop.SetValue(mine, prop.GetValue(his));
                }
                var trig = t.GetProperty("volumeTrigger");
                if (trig != null && trig.CanWrite) trig.SetValue(mine, to.transform);
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Film camera settings: " + ex.Message); }
        }

        public static void Off() { if (Cam != null) Cam.enabled = false; }

        /// <summary>The camera that decides close-up detail: the film camera while filming, else the player's.</summary>
        public static Camera Focus()
        {
            if (Active) return Cam;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            return csm != null && csm.mainCamera != null ? csm.mainCamera : Camera.main;
        }
    }
}
