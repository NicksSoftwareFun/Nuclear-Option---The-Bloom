using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace TheBloom
{
    // The Red Belt opencut on the Inverno map has a lake on its floor, five metres deep. The game only draws it: nothing
    // stops at the surface, so a hive down there and everything it sends out stand on the bottom, out of sight.
    // In a mission with a Bloom building in that pit, a mat closes the lake just above the water. Other missions are left alone.
    internal static class PitMat
    {
        // map coordinates of the lake
        private const float X0 = -36860f, X1 = -35910f, Z0 = -28960f, Z1 = -27068f, Water = 710.65f, Top = 710.8f, Thick = 3f;
        private static GameObject mat;

        internal static void Lay(Mission mission)
        {
            if (mat != null) Object.Destroy(mat);
            mat = null;
            if (mission == null || mission.buildings == null || Datum.origin == null) return;
            if (!mission.buildings.Any(b => b != null && b.type != null && b.type.StartsWith("Bloom_") && Inside(b.globalPosition))) return;
            var lake = GameObject.Find("reservoir");
            if (lake == null || lake.transform.parent == null || !lake.transform.parent.name.StartsWith("Terrain_inland")) return;
            // the name marks it as open ground for the creep and the corals
            mat = new GameObject("terrain_BloomMat") { layer = PhysicsLayers.Statics };
            mat.transform.SetParent(Datum.origin, false);
            mat.transform.localPosition = new Vector3((X0 + X1) * 0.5f, Top - Thick * 0.5f, (Z0 + Z1) * 0.5f);
            var box = mat.AddComponent<BoxCollider>();
            box.size = new Vector3(X1 - X0, Thick, Z1 - Z0);
            box.sharedMaterial = GameAssets.i.terrainMaterial;
            Physics.SyncTransforms();
            Plugin.Log.LogInfo($"The pit lake is closed at {Top:0.0} m, {Top - Water:0.00} m above the water");
        }

        private static bool Inside(GlobalPosition p) => p.x > X0 && p.x < X1 && p.z > Z0 && p.z < Z1 && p.y < Top + 20f;
    }

    [HarmonyPatch(typeof(MissionManager), nameof(MissionManager.StartMission))]
    internal static class PitMatPatch
    {
        private static void Prefix()
        {
            try { PitMat.Lay(MissionManager.CurrentMission); }
            catch (System.Exception e) { Plugin.Log.LogError("Pit mat: " + e); }
        }
    }
}
