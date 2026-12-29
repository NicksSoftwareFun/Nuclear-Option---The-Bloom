using System.Collections.Generic;
using UnityEngine;

namespace TheBloom
{
    // Every large land animal looks for vehicles around it a few times a second. They share one list of the ground vehicles and their places,
    // so that each of them does not have to walk through all units of the map again.
    internal static class Herd
    {
        internal struct Entry { public GroundVehicle unit; public float x, z; }

        private const float Every = 0.2f, Slack = 12f; // a vehicle drives less than twelve metres between two looks
        private static readonly List<Entry> all = new List<Entry>();
        private static readonly List<GroundVehicle> near = new List<GroundVehicle>();
        private static float made = -1f;
        private static Vector3 origin;

        // vehicles within far metres of at, and a few just outside. Valid until the next call.
        internal static List<GroundVehicle> Near(Vector3 at, float far)
        {
            Vector3 now = Datum.origin.position; // the world moves under the camera
            if (Time.time >= made + Every || Time.time < made || now != origin) Fill(now);
            near.Clear();
            far += Slack;
            far *= far;
            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                float x = e.x - at.x, z = e.z - at.z;
                if (x * x + z * z < far && e.unit != null && !e.unit.disabled) near.Add(e.unit);
            }
            return near;
        }

        private static void Fill(Vector3 now)
        {
            made = Time.time;
            origin = now;
            all.Clear();
            foreach (var u in UnitRegistry.allUnits)
            {
                if (!(u is GroundVehicle g) || g == null || g.disabled) continue;
                Vector3 p = g.transform.position;
                all.Add(new Entry { unit = g, x = p.x, z = p.z });
            }
        }
    }
}
