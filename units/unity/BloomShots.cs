using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Test pictures of the finished prefabs, taken in a throwaway preview scene.
public static class BloomShots
{
    const string OUT = "X:/Nuclear Option Mods/TheBloom/captures/";
    // spec: "path|x,y,z,yaw|clip|time;..." ; cam "x,y,z>tx,ty,tz"
    public static string Shot(string spec, string cam, float fov, string file, int w = 1600, int h = 900, bool markers = false)
    {
        var sc = EditorSceneManager.NewPreviewScene(); var s = "";
        try
        {
            var sun = new GameObject("sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = 1.6f; sun.shadows = LightShadows.Soft; sun.transform.eulerAngles = new Vector3(42, 215, 0); EditorSceneManager.MoveGameObjectToScene(sun.gameObject, sc);
            var fill = new GameObject("fill").AddComponent<Light>(); fill.type = LightType.Directional; fill.intensity = .5f; fill.color = new Color(.7f, .8f, 1); fill.transform.eulerAngles = new Vector3(20, 60, 0); EditorSceneManager.MoveGameObjectToScene(fill.gameObject, sc);
            var fl = GameObject.CreatePrimitive(PrimitiveType.Plane); fl.transform.localScale = Vector3.one * 60; var fm = new Material(Shader.Find("Universal Render Pipeline/Lit")); fm.color = new Color(.62f, .52f, .38f); fm.SetFloat("_Smoothness", .05f); fl.GetComponent<Renderer>().sharedMaterial = fm; EditorSceneManager.MoveGameObjectToScene(fl, sc);
            foreach (var one in spec.Split(';'))
            {
                var p = one.Split('|'); var pre = AssetDatabase.LoadAssetAtPath<GameObject>(BloomBuild.M + "Prefabs/" + p[0] + ".prefab"); var g = (GameObject)PrefabUtility.InstantiatePrefab(pre, sc); var v = p[1].Split(',').Select(float.Parse).ToArray();
                g.transform.position = new Vector3(v[0], v[1], v[2]); g.transform.eulerAngles = new Vector3(0, v[3], 0);
                if (p.Length > 2)
                {
                    var mo = g.transform.Find("model"); var an = mo != null ? mo.GetComponent<Animator>() : g.GetComponentInChildren<Animator>(); var clip = an.runtimeAnimatorController.animationClips.First(c => c.name == p[2]); var root = an.transform; var lp = root.localPosition; clip.SampleAnimation(root.gameObject, float.Parse(p[3])); s += g.name + " rootshift " + (root.localPosition - lp) + " " + root.localEulerAngles + " " + root.localScale + "\n";
                }
                foreach (var r in g.GetComponentsInChildren<Renderer>()) if (!(r is ParticleSystemRenderer)) s += r.name + " " + r.bounds.min.ToString("F2") + r.bounds.max.ToString("F2") + " mats " + string.Join(",", r.sharedMaterials.Select(m => m == null ? "NULL" : m.name)) + "\n";
                foreach (var lg in g.GetComponentsInChildren<LODGroup>()) lg.ForceLOD(0);
                if (markers) foreach (var t in g.GetComponentsInChildren<Transform>().Where(t => t.name == "muzzle" || t.name == "scanner" || t.name == "spawnPoint")) { var b = GameObject.CreatePrimitive(PrimitiveType.Sphere); b.transform.position = t.position; b.transform.localScale = Vector3.one * .3f; var m = new Material(Shader.Find("Universal Render Pipeline/Unlit")); m.color = Color.green; b.GetComponent<Renderer>().sharedMaterial = m; EditorSceneManager.MoveGameObjectToScene(b, sc); }
                if (markers) foreach (var bc in g.GetComponentsInChildren<BoxCollider>()) { var b = GameObject.CreatePrimitive(PrimitiveType.Cube); b.transform.position = bc.transform.TransformPoint(bc.center); b.transform.rotation = bc.transform.rotation; b.transform.localScale = bc.size; var m = new Material(Shader.Find("Universal Render Pipeline/Lit")); m.color = Color.magenta; m.SetFloat("_Surface", 1); b.GetComponent<Renderer>().sharedMaterial = m; b.transform.position += Vector3.right * 6; EditorSceneManager.MoveGameObjectToScene(b, sc); }
            }
            var cg = new GameObject("cam"); EditorSceneManager.MoveGameObjectToScene(cg, sc); var c = cg.AddComponent<Camera>(); c.scene = sc; c.clearFlags = CameraClearFlags.SolidColor; c.backgroundColor = new Color(.55f, .62f, .7f); c.fieldOfView = fov; c.farClipPlane = 3000; var q = cam.Split('>').Select(a => a.Split(',').Select(float.Parse).ToArray()).ToArray(); cg.transform.position = new Vector3(q[0][0], q[0][1], q[0][2]); cg.transform.LookAt(new Vector3(q[1][0], q[1][1], q[1][2]));
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 }; c.targetTexture = rt; c.Render(); RenderTexture.active = rt; var tx = new Texture2D(w, h, TextureFormat.RGB24, false); tx.ReadPixels(new Rect(0, 0, w, h), 0, 0); RenderTexture.active = null; File.WriteAllBytes(OUT + file, tx.EncodeToJPG(85)); c.targetTexture = null; rt.Release();
        }
        finally { EditorSceneManager.ClosePreviewScene(sc); }
        return s;
    }
}
