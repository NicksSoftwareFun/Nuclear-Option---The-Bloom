using System.Collections.Generic;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// The cameras that draw the swarm this frame: the main view first, then the others narrowest first, so a zoomed
    /// targeting camera always makes the list (Nick 12-28 16:53: the MFD at x40 still showed low-detail creatures
    /// because the cockpit's other cameras filled the old list of four).
    /// </summary>
    internal static class ViewCams
    {
        public const int Max = 8;
        public static readonly List<Camera> List = new List<Camera>();
        private static int builtFrame = -1;
        private static Camera[] buf = new Camera[32];

        public static List<Camera> Get()
        {
            if (builtFrame == Time.frameCount) return List;
            builtFrame = Time.frameCount;
            List.Clear();
            Camera main = Camera.main;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm != null && csm.mainCamera != null) main = csm.mainCamera;
            if (main != null) List.Add(main);
            int n = Camera.allCamerasCount;
            if (buf.Length < n) buf = new Camera[n * 2];
            n = Camera.GetAllCameras(buf);
            int start = List.Count;
            for (int k = 0; k < n; k++)
            {
                Camera c = buf[k];
                if (c == null || c == main || c.orthographic || (c.cullingMask & 1) == 0) continue;
                List.Add(c);
            }
            if (List.Count - start > 1) List.Sort(start, List.Count - start, Comparer<Camera>.Create((a, b) => a.fieldOfView.CompareTo(b.fieldOfView)));
            if (List.Count > Max) List.RemoveRange(Max, List.Count - Max);
            return List;
        }
    }
}
