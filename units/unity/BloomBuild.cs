using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Builds every Bloom prefab, material, animator and definition from the imported meshes and the stock donors.
public static class BloomBuild
{
    const string DS = "Assets/Blueprinter/_donotship/";
    public const string M = "Assets/Blueprinter/Mods/TheBloom/";
    static readonly System.Text.StringBuilder log = new System.Text.StringBuilder();

    // ---------- helpers
    static T Stock<T>(string path) where T : UnityEngine.Object
    {
        var o = AssetDatabase.LoadAssetAtPath<T>(DS + path);
        if (o == null) throw new Exception("stock asset missing: " + path);
        return o;
    }
    static GameObject StockPrefab(string n) => Stock<GameObject>("GameObject/" + n + "_PLACEHOLDER.prefab");
    static ScriptableObject StockData(string n) => Stock<ScriptableObject>("MonoBehaviour/" + n + "_PLACEHOLDER.asset");
    static Component Get(GameObject g, string type, int index = 0)
    {
        var c = g.GetComponents<Component>().Where(x => x != null && x.GetType().Name == type).ToArray();
        return index < c.Length ? c[index] : null;
    }
    static Component Need(GameObject g, string type) => Get(g, type) ?? throw new Exception(type + " missing on " + g.name);
    static Component AddLike(GameObject g, string type)
    {
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) { var t = a.GetName().Name == "Assembly-CSharp" ? a.GetType(type) : null; if (t != null) return g.AddComponent(t); }
        throw new Exception("type " + type);
    }
    // sets a serialized field by path; throws when the name is wrong so that a typo never ships quietly
    static void Set(SerializedObject so, string path, object v)
    {
        var p = so.FindProperty(path);
        if (p == null) throw new Exception("no field " + path + " on " + so.targetObject.GetType().Name);
        switch (p.propertyType)
        {
            case SerializedPropertyType.Float: p.floatValue = Convert.ToSingle(v); break;
            case SerializedPropertyType.Integer: p.intValue = Convert.ToInt32(v); break;
            case SerializedPropertyType.Enum: p.intValue = Convert.ToInt32(v); break;
            case SerializedPropertyType.Boolean: p.boolValue = (bool)v; break;
            case SerializedPropertyType.String: p.stringValue = (string)v; break;
            case SerializedPropertyType.Vector3: p.vector3Value = (Vector3)v; break;
            case SerializedPropertyType.ObjectReference: p.objectReferenceValue = (UnityEngine.Object)v; break;
            default: throw new Exception("type of " + path + " " + p.propertyType);
        }
    }
    static void Edit(UnityEngine.Object o, params object[] kv)
    {
        var so = new SerializedObject(o);
        for (int i = 0; i < kv.Length; i += 2) Set(so, (string)kv[i], kv[i + 1]);
        so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(o);
    }
    static void Arr(UnityEngine.Object o, string path, params UnityEngine.Object[] items)
    {
        var so = new SerializedObject(o); var p = so.FindProperty(path);
        if (p == null) throw new Exception("no array " + path + " on " + o.GetType().Name);
        p.arraySize = items.Length;
        for (int i = 0; i < items.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        so.ApplyModifiedPropertiesWithoutUndo();
    }
    static void Size(UnityEngine.Object o, string path, int n)
    {
        var so = new SerializedObject(o); var p = so.FindProperty(path);
        if (p == null) throw new Exception("no array " + path + " on " + o.GetType().Name);
        p.arraySize = n; so.ApplyModifiedPropertiesWithoutUndo();
    }
    static void Kill(GameObject g, params string[] types)
    {
        foreach (var t in types) foreach (var c in g.GetComponents<Component>().Where(x => x != null && x.GetType().Name == t).ToArray()) UnityEngine.Object.DestroyImmediate(c);
    }
    static void Drop(Transform root, string name) { var t = root.Find(name); if (t != null) UnityEngine.Object.DestroyImmediate(t.gameObject); }
    static T SaveData<T>(T o, string path) where T : ScriptableObject
    {
        var old = AssetDatabase.LoadAssetAtPath<T>(path);
        if (old == null) { AssetDatabase.CreateAsset(o, path); return o; }
        o.name = old.name; EditorUtility.CopySerialized(o, old); UnityEngine.Object.DestroyImmediate(o); EditorUtility.SetDirty(old); return old;
    }
    static ScriptableObject CloneData(string donor, string path, params object[] kv)
    {
        var c = UnityEngine.Object.Instantiate(StockData(donor)); c.name = Path.GetFileNameWithoutExtension(path);
        c = SaveData(c, path); Edit(c, kv); return c;
    }
    static void Folder(string f) { if (!Directory.Exists(f)) Directory.CreateDirectory(f); }

    // ---------- import settings
    [MenuItem("The Bloom/1 Import settings")]
    public static string Import()
    {
        log.Clear();
        foreach (var f in new[] { "Prefabs/Units", "Prefabs/Buildings", "Definitions", "Weapons", "Meshes", "Materials", "Textures", "Animation", "Effects", "Icons", "Missions", "Sounds" }) Folder(M + f);
        AssetDatabase.Refresh();
        foreach (var p in Directory.GetFiles(M + "Textures", "*.png"))
        {
            var ti = (TextureImporter)AssetImporter.GetAtPath(p.Replace('\\', '/')); bool nrm = p.Contains("_normal"), mask = p.Contains("_mask") || p.Contains("ReefKitDetail_albedo");
            var type = nrm ? TextureImporterType.NormalMap : TextureImporterType.Default;
            int size = nrm || mask || p.Contains("_glow") || p.Contains("Skitter_") || p.Contains("AcidSac") || p.Contains("/Skate_") || p.Contains("BloomEgg") || p.Contains("BloomReefG") || p.Contains("ReefKitRuins") || p.Contains("Lobber_") || p.Contains("HiveBoulder") || p.Contains("ReefFlinger") || p.Contains("ReefSpawner") || p.Contains("ReefSporeColony") || p.Contains("ReefHarvester") ? 1024 : 2048;
            if (ti.maxTextureSize == size && ti.textureType == type && ti.sRGBTexture == !(nrm || mask) && ti.streamingMipmaps) continue;
            ti.textureType = type; ti.sRGBTexture = !(nrm || mask); ti.mipmapEnabled = true; ti.streamingMipmaps = true; ti.maxTextureSize = size; ti.textureCompression = TextureImporterCompression.CompressedHQ; ti.anisoLevel = 4; ti.SaveAndReimport();
        }
        foreach (var p in Directory.GetFiles(M + "Icons", "*.png"))
        {
            var ti = (TextureImporter)AssetImporter.GetAtPath(p.Replace('\\', '/')); if (ti.textureType == TextureImporterType.Sprite && ti.spriteImportMode == SpriteImportMode.Single) continue;
            ti.textureType = TextureImporterType.Sprite; ti.spriteImportMode = SpriteImportMode.Single; ti.alphaIsTransparency = true; ti.mipmapEnabled = true; ti.maxTextureSize = 512; ti.textureCompression = TextureImporterCompression.CompressedHQ; ti.SaveAndReimport();
        }
        foreach (var p in Directory.GetFiles(M + "Meshes", "*.fbx"))
        {
            var path = p.Replace('\\', '/'); var mi = (ModelImporter)AssetImporter.GetAtPath(path); var takes = mi.defaultClipAnimations; bool rig = takes.Length > 0;
            mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importNormals = ModelImporterNormals.Import; mi.importTangents = ModelImporterTangents.Import; mi.isReadable = !rig && !path.Contains("_Ruin") || path.Contains("BloomGrowth") || path.Contains("HiveRock") || path.Contains("ReefFlinger") || path.Contains("MortarThroat"); // the plugin cuts buildings into stones mi.importCameras = false; mi.importLights = false;
            mi.animationType = rig ? ModelImporterAnimationType.Generic : ModelImporterAnimationType.None; mi.importAnimation = rig; mi.animationCompression = ModelImporterAnimationCompression.Optimal; mi.maxBonesPerVertex = 4;
            if (rig)
            {
                var keep = new List<ModelImporterClipAnimation>();
                foreach (var t in takes)
                {
                    var n = t.takeName.Substring(t.takeName.LastIndexOf('|') + 1); n = n.Substring(n.LastIndexOf('_') + 1); int dot = n.IndexOf('.'); if (dot > 0) n = n.Substring(0, dot);
                    if (keep.Any(k => k.name == n)) continue;
                    t.name = n; t.loopTime = n != "Attack" && n != "Fling" && n != "Volley" && n != "Drop" && n != "Burst" && n != "Cough" && !new[] { "Lunge", "Swipe", "Headbutt", "Stomp", "Toss", "TailL", "TailR" }.Contains(n) && n != "Emerge" && n != "Erupt" && n != "Collapse"; keep.Add(t);
                }
                mi.clipAnimations = keep.ToArray(); log.AppendLine(Path.GetFileName(p) + " clips " + string.Join(",", keep.Select(k => k.name + ":" + k.firstFrame + "-" + k.lastFrame)));
            }
            mi.SaveAndReimport();
        }
        return log.ToString();
    }

    // ---------- materials
    public static Material Mat(string n, float glow = 2.2f)
    {
        var path = M + "Materials/Bloom_" + n + ".mat"; var m = AssetDatabase.LoadAssetAtPath<Material>(path); var sh = Shader.Find("Universal Render Pipeline/Lit");
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh; Func<string, Texture2D> T = k => AssetDatabase.LoadAssetAtPath<Texture2D>(M + "Textures/" + n + "_" + k + ".png");
        if (T("albedo") == null) throw new Exception("no albedo for " + n);
        m.SetTexture("_BaseMap", T("albedo")); m.SetTexture("_MainTex", T("albedo")); m.SetColor("_BaseColor", n == "ImpactRim" ? new Color(.36f, .34f, .36f) : Color.white); m.SetTexture("_BumpMap", T("normal")); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", T("mask")); m.SetFloat("_Smoothness", .85f); m.SetFloat("_Metallic", 0f); m.EnableKeyword("_METALLICSPECGLOSSMAP");
        m.SetTexture("_EmissionMap", T("glow")); m.SetColor("_EmissionColor", Color.white * glow); m.EnableKeyword("_EMISSION"); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; m.enableInstancing = true; 
        // fine rock grain on the large reefs, which spread one sheet over two hundred metres
        if (n.StartsWith("ReefKit") && n != "ReefKitDetail") { Func<string, Texture2D> D = k => AssetDatabase.LoadAssetAtPath<Texture2D>(M + "Textures/ReefKitDetail_" + k + ".png"); m.SetTexture("_DetailAlbedoMap", D("albedo")); m.SetTexture("_DetailNormalMap", D("normal")); m.SetTextureScale("_DetailAlbedoMap", Vector2.one * 14f); m.SetFloat("_DetailAlbedoMapScale", 1f); m.SetFloat("_DetailNormalMapScale", 1f); m.EnableKeyword("_DETAIL_MULX2"); }
        EditorUtility.SetDirty(m); return m;
    }
    static GameObject Fbx(string n) => AssetDatabase.LoadAssetAtPath<GameObject>(M + "Meshes/" + n + ".fbx") ?? throw new Exception("no mesh " + n);
    static AnimationClip Clip(string n, string c) => AssetDatabase.LoadAllAssetsAtPath(M + "Meshes/" + n + ".fbx").OfType<AnimationClip>().FirstOrDefault(x => x.name == c);

    // ---------- animator: speed picks idle, walk or run; pace scales the leg speed; attack plays on neck and head only
    static AnimatorController Anim(string n, float walkAt, float runAt)
    {
        var path = M + "Animation/Bloom_" + n + ".controller"; AssetDatabase.DeleteAsset(path); var ac = AnimatorController.CreateAnimatorControllerAtPath(path);
        ac.AddParameter("speed", AnimatorControllerParameterType.Float); ac.AddParameter(new AnimatorControllerParameter { name = "pace", type = AnimatorControllerParameterType.Float, defaultFloat = 1f }); ac.AddParameter("attack", AnimatorControllerParameterType.Trigger);
        BlendTree bt; var st = ac.CreateBlendTreeInController("Move", out bt, 0); bt.blendType = BlendTreeType.Simple1D; bt.blendParameter = "speed"; bt.useAutomaticThresholds = false;
        bt.AddChild(Clip(n, "Idle") ?? Clip(n, "Swim"), 0f); var walk = Clip(n, "Walk") ?? Clip(n, "Swim"); if (walk != null) bt.AddChild(walk, walkAt); var run = Clip(n, "Run"); if (run != null) bt.AddChild(run, runAt);
        st.speedParameterActive = true; st.speedParameter = "pace";
        var climb = Clip(n, "Emerge"); // the plugin starts this one when the animal digs itself out
        if (climb != null) { var up = ac.layers[0].stateMachine.AddState("Emerge"); up.motion = climb; var on = up.AddTransition(st); on.hasExitTime = true; on.exitTime = .97f; on.duration = .1f; }
        foreach (var act in new[] { "Lunge", "Swipe", "Headbutt", "Stomp", "Toss", "TailL", "TailR" }) { var c = Clip(n, act); if (c == null) continue; var s = ac.layers[0].stateMachine.AddState(act); s.motion = c; var on = s.AddTransition(st); on.hasExitTime = true; on.exitTime = .93f; on.duration = .12f; }
        // a land animal that also swims (Dreadmaw) has its swim loop as a state of its own, started by the plugin
        if (Clip(n, "Walk") != null && Clip(n, "Swim") != null) { var sw = ac.layers[0].stateMachine.AddState("Swim"); sw.motion = Clip(n, "Swim"); sw.speedParameterActive = true; sw.speedParameter = "pace"; }
        foreach (var go2 in new[] { "Charge", "StrafeL", "StrafeR" }) { var c = Clip(n, go2); if (c == null) continue; var s = ac.layers[0].stateMachine.AddState(go2); s.motion = c; s.speedParameterActive = true; s.speedParameter = "pace"; }
        var atk = Clip(n, "Attack");
        if (atk != null)
        {
            var mask = new AvatarMask { name = "Bloom_" + n + "_upper" }; mask.AddTransformPath(Fbx(n).transform, true);
            for (int i = 0; i < mask.transformCount; i++) { var leaf = mask.GetTransformPath(i); leaf = leaf.Substring(leaf.LastIndexOf('/') + 1); mask.SetTransformActive(i, leaf == "neck" || leaf == "head" || leaf == "jaw" || leaf == "sac"); }
            AssetDatabase.CreateAsset(mask, M + "Animation/Bloom_" + n + "_upper.mask");
            var sm = new AnimatorStateMachine { name = "Attack", hideFlags = HideFlags.HideInHierarchy }; AssetDatabase.AddObjectToAsset(sm, ac);
            ac.AddLayer(new AnimatorControllerLayer { name = "Attack", defaultWeight = 1f, avatarMask = mask, blendingMode = AnimatorLayerBlendingMode.Override, stateMachine = sm });
            var none = sm.AddState("None"); var a = sm.AddState("Attack"); a.motion = atk; sm.defaultState = none; var go = none.AddTransition(a); go.AddCondition(AnimatorConditionMode.If, 0, "attack"); go.duration = .08f; go.hasExitTime = false; var back = a.AddTransition(none); back.hasExitTime = true; back.exitTime = .92f; back.duration = .15f;
        }
        EditorUtility.SetDirty(ac); return ac;
    }

    // model child: skinned mesh plus LOD1 under a LODGroup on the unit root
    static GameObject Model(GameObject root, string n, float y, AnimatorController ac, float cull, float glow = 2.2f)
    {
        var g = (GameObject)UnityEngine.Object.Instantiate(Fbx(n)); g.name = "model"; g.transform.SetParent(root.transform, false); g.transform.localPosition = new Vector3(0, y, 0); g.transform.localRotation = Quaternion.Euler(0, 180, 0); var mat = Mat(n, glow);
        Renderer hi = null, lo = null;
        foreach (var r in g.GetComponentsInChildren<Renderer>(true)) { r.sharedMaterials = new[] { mat }; if (r.name.EndsWith("_LOD1")) lo = r; else hi = r; var s = r as SkinnedMeshRenderer; if (s != null) { s.updateWhenOffscreen = false; s.quality = SkinQuality.Bone4; var b = s.localBounds; b.Expand(b.size * .15f); s.localBounds = b; } }
        var lg = root.GetComponent<LODGroup>(); if (lg == null) lg = root.AddComponent<LODGroup>();
        lg.SetLODs(lo != null ? new[] { new LOD(.08f, new[] { hi }), new LOD(cull, new[] { lo }) } : new[] { new LOD(cull, new[] { hi }) }); lg.RecalculateBounds();
        var an = g.GetComponent<Animator>(); if (ac != null) { if (an == null) an = g.AddComponent<Animator>(); an.runtimeAnimatorController = ac; an.applyRootMotion = false; an.cullingMode = AnimatorCullingMode.CullCompletely; } else if (an != null) UnityEngine.Object.DestroyImmediate(an);
        return g;
    }

    // ---------- weapons
    class Wpn { public string id, name; public float range, minRange, vel, grav = 1, drag, pierce, blast, spread, rate, reload = 6, life = 3, tracer = 1, size = 1, surf = .3f, air, missile, tier = 4; public int mag = 1; public bool los = true, arc, flak; public string sound; public string hit = "bulletHit"; public Vector3 muzzle; }
    static ScriptableObject Info(Wpn w)
    {
        return CloneData("Gun12.7mm", M + "Weapons/Bloom_" + w.id + ".asset", "effectiveness.antiSurface", w.surf, "effectiveness.antiAir", w.air, "effectiveness.antiMissile", w.missile, "targetRequirements.lineOfSight", w.los, "targetRequirements.maxRange", w.range, "targetRequirements.minRange", w.minRange, "weaponName", w.name, "shortName", w.name.ToUpperInvariant(), "description", w.name,
            "muzzleVelocity", w.vel, "maxSpeed", w.vel, "dragCoef", w.drag, "gravMult", w.grav, "pierceDamage", w.pierce, "blastDamage", w.blast, "armorTierEffectiveness", w.tier, "visibilityWhenFired", 600f, "targetRequirements.minAlignment", 30f, "costPerRound", 0f, "massPerRound", 0f);
    }
    static Component MakeGun(GameObject donorGun, Transform parent, Component unit, Rigidbody rb, Wpn w)
    {
        var g = (GameObject)UnityEngine.Object.Instantiate(donorGun, parent); g.name = w.id; g.transform.localPosition = Vector3.zero; g.transform.localRotation = Quaternion.identity; Kill(g, "MeshRenderer", "MeshFilter");
        var au = g.GetComponents<AudioSource>(); for (int i = au.Length - 1; i > 0; i--) UnityEngine.Object.DestroyImmediate(au[i]);
        au[0].clip = null; au[0].playOnAwake = false; au[0].minDistance = 12; au[0].maxDistance = 900; au[0].spatialBlend = 1;
        var muzzle = g.transform.Find("muzzle"); Kill(muzzle.gameObject, "ParticleSystemRenderer", "ParticleSystem"); muzzle.localPosition = w.muzzle; muzzle.localRotation = Quaternion.identity;
        var gun = Need(g, "Gun"); var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(M + "Sounds/" + w.sound + ".wav");
        Edit(gun, "attachedUnit", unit, "info", Info(w), "ammo", 0, "tracerRatio", w.tracer, "tracerSize", w.size, "bulletSelfDestruct", w.life, "bulletSpread", w.spread, "fireRate", w.rate, "reloadTime", w.reload, "magazineCapacity", w.mag, "magazines", 9999, "startLoaded", true, "Rearmable", false, "velocityInherit", rb, "fireStart", clip, "fireSustained", null, "fireEnd", null, "volume", 1f, "pitch", 1f, "pitchVariation", .12f,
            "impactEffectGround", StockPrefab(w.hit + "_dirt"), "impactEffectConcrete", StockPrefab(w.hit + "_concrete"), "impactEffectArmor", StockPrefab(w.hit + "_armour"));
        Arr(gun, "fireSounds", clip); Arr(gun, "muzzleParticles"); Arr(gun, "muzzles", muzzle);
        // the plugin draws spit, spines and spores and their splashes; tracers and sparks would look like gunfire
        if (w.tracer < 1000) Edit(gun, "tracerRatio", 100000, "impactEffectGround", null, "impactEffectConcrete", null, "impactEffectArmor", null, "impactEffectWater", null, "selfDestructEffect", null);
        return gun;
    }

    // the bodies of spit, spines and spores, one metre long, for the plugin to draw
    static Mesh SaveMesh(Mesh m, string name)
    {
        var path = M + "Meshes/" + name + ".asset"; m.name = name; var old = AssetDatabase.LoadAssetAtPath<Mesh>(path); if (old == null) { AssetDatabase.CreateAsset(m, path); return m; }
        EditorUtility.CopySerialized(m, old); EditorUtility.SetDirty(old); return old;
    }
    static Material Plain(string n, Color skin, Color glow, float smooth)
    {
        var path = M + "Materials/Bloom_" + n + ".mat"; var m = AssetDatabase.LoadAssetAtPath<Material>(path); if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
        m.SetColor("_BaseColor", skin); m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", smooth); m.SetColor("_EmissionColor", glow); m.EnableKeyword("_EMISSION"); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; m.enableInstancing = true; EditorUtility.SetDirty(m); return m;
    }
    // a lumpy ball, one metre across
    static Mesh GlobMesh(string name, float lumps, int seed)
    {
        const int R = 10, S = 14; var v = new List<Vector3>(); var t = new List<int>();
        for (int r = 0; r <= R; r++) for (int s = 0; s <= S; s++)
        {
            float a = Mathf.PI * r / R, b = 2 * Mathf.PI * (s % S) / S; var d = new Vector3(Mathf.Sin(a) * Mathf.Cos(b), Mathf.Sin(a) * Mathf.Sin(b), Mathf.Cos(a));
            v.Add(d * .5f * (1f - lumps * (.5f + .5f * Mathf.Sin(d.x * 7f + seed) * Mathf.Sin(d.y * 6f + seed * 2) * Mathf.Cos(d.z * 5f + seed))));
        }
        for (int r = 0; r < R; r++) for (int s = 0; s < S; s++) { int i = r * (S + 1) + s, j = i + S + 1; t.AddRange(new[] { i, j, i + 1, i + 1, j, j + 1 }); }
        var m = new Mesh(); m.SetVertices(v); m.SetTriangles(t, 0); m.SetNormals(v.Select(x => x.normalized).ToList()); m.RecalculateBounds(); return SaveMesh(m, name);
    }
    // a barbed quill, one metre long, dark in front and glowing at the root
    static Mesh SpineMesh(string name)
    {
        var ring = new[] { new Vector2(-.5f, .0f), new Vector2(-.46f, .05f), new Vector2(-.3f, .075f), new Vector2(-.12f, .06f), new Vector2(-.1f, .095f), new Vector2(.08f, .05f), new Vector2(.1f, .075f), new Vector2(.5f, .0f) }; const int S = 6;
        var v = new List<Vector3>(); var hot = new List<int>(); var dark = new List<int>();
        for (int r = 0; r + 1 < ring.Length; r++) for (int s = 0; s < S; s++)
        {
            Func<int, int, Vector3> P = (k, q) => { float b = 2 * Mathf.PI * q / S; return new Vector3(Mathf.Cos(b) * ring[k].y, Mathf.Sin(b) * ring[k].y, ring[k].x); };
            int i = v.Count; v.AddRange(new[] { P(r, s), P(r, s + 1), P(r + 1, s), P(r + 1, s + 1) }); (r < 3 ? hot : dark).AddRange(new[] { i, i + 1, i + 2, i + 1, i + 3, i + 2 });
        }
        var m = new Mesh(); m.SetVertices(v); m.subMeshCount = 2; m.SetTriangles(dark, 0); m.SetTriangles(hot, 1); m.RecalculateNormals(); m.RecalculateBounds(); return SaveMesh(m, name);
    }
    // the egg that the big land animals grow in. The plugin makes a copy for each of them
    static void EggKit(GameObject g)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(M + "Meshes/BloomEgg.fbx") == null) { log.AppendLine("no egg model yet"); return; }
        var e = new GameObject("egg"); var m = Place(e.transform, "BloomEgg", "BloomEgg", 3f); Lods(e, m.GetComponentsInChildren<Renderer>(), .1f, .004f);
        var path = M + "Animation/Bloom_Egg.controller"; AssetDatabase.DeleteAsset(path); var ac = AnimatorController.CreateAnimatorControllerAtPath(path); ac.AddParameter("burst", AnimatorControllerParameterType.Trigger);
        var sm = ac.layers[0].stateMachine; var idle = sm.AddState("Idle"); idle.motion = Clip("BloomEgg", "Idle"); var open = sm.AddState("Burst"); open.motion = Clip("BloomEgg", "Burst"); sm.defaultState = idle;
        if (idle.motion == null || open.motion == null) throw new Exception("egg clips missing"); var go = idle.AddTransition(open); go.hasExitTime = false; go.duration = .05f; go.AddCondition(AnimatorConditionMode.If, 0, "burst");
        var an = m.AddComponent<Animator>(); an.runtimeAnimatorController = ac; an.applyRootMotion = false; Glow(e.transform, new Vector3(0, 3.5f, 0), 16, 14);
        var au = e.AddComponent<AudioSource>(); au.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(M + "Sounds/eggpop.wav"); au.playOnAwake = false; au.spatialBlend = 1; au.minDistance = 25; au.maxDistance = 1500; e.transform.SetParent(g.transform, false); e.SetActive(false);
    }
    // the hole that breaks open where a land animal digs itself out
    static void BurrowKit(GameObject g)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(M + "Meshes/BloomBurrow.fbx") == null) { log.AppendLine("no burrow model yet"); return; }
        var e = new GameObject("burrow"); var m = Place(e.transform, "BloomBurrow", "BloomReefG", 2.4f); Lods(e, m.GetComponentsInChildren<Renderer>(), .1f, .006f);
        var path = M + "Animation/Bloom_Burrow.controller"; AssetDatabase.DeleteAsset(path); var ac = AnimatorController.CreateAnimatorControllerAtPath(path); ac.AddParameter("collapse", AnimatorControllerParameterType.Trigger);
        var sm = ac.layers[0].stateMachine; var open = sm.AddState("Erupt"); open.motion = Clip("BloomBurrow", "Erupt"); var shut = sm.AddState("Collapse"); shut.motion = Clip("BloomBurrow", "Collapse"); sm.defaultState = open;
        if (open.motion == null || shut.motion == null) throw new Exception("burrow clips missing"); var go = open.AddTransition(shut); go.hasExitTime = false; go.duration = .05f; go.AddCondition(AnimatorConditionMode.If, 0, "collapse");
        var an = m.AddComponent<Animator>(); an.runtimeAnimatorController = ac; an.applyRootMotion = false; an.cullingMode = AnimatorCullingMode.AlwaysAnimate; e.transform.SetParent(g.transform, false); e.SetActive(false);
    }
    static void ShotKit(GameObject g)
    {
        EggKit(g); BurrowKit(g);
        var amber = new Color(1f, .43f, .08f);
        foreach (var x in new[] {
            new { n = "shotAcid", mesh = GlobMesh("Bloom_shotAcid", .22f, 3), mats = new[] { Plain("ShotAcid", new Color(.85f, .42f, .08f), amber * 2.4f, .95f) } },
            new { n = "shotSpine", mesh = SpineMesh("Bloom_shotSpine"), mats = new[] { Plain("ShotSpine", new Color(.16f, .08f, .2f), amber * .12f, .6f), Plain("ShotSpineRoot", new Color(.8f, .4f, .1f), amber * 2.6f, .8f) } },
            new { n = "shotSpore", mesh = GlobMesh("Bloom_shotSpore", .4f, 8), mats = new[] { Plain("ShotSpore", new Color(.42f, .2f, .6f), new Color(.42f, .12f, .75f) * 1.8f, .7f) } } })
        { var c = new GameObject(x.n); c.AddComponent<MeshFilter>().sharedMesh = x.mesh; c.AddComponent<MeshRenderer>().sharedMaterials = x.mats; c.transform.SetParent(g.transform, false); c.SetActive(false); }
    }

    // ---------- the missile Skate: a Skate thrown at aircraft. The plugin flies it
    static ScriptableObject skateDef;
    static ScriptableObject MissileSkate()
    {
        if (skateDef != null) return skateDef;
        var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("SAM_IR1")); g.name = "Bloom_MissileSkate"; g.transform.position = Vector3.zero; g.transform.rotation = Quaternion.identity;
        Strip(g, new[] { g.transform.Find("missileCam") }); Kill(g, "MeshRenderer", "MeshFilter", "IRSeeker", "LODGroup"); const float big = 1.25f;
        var path = M + "Animation/Bloom_MissileSkate.controller"; AssetDatabase.DeleteAsset(path); var ac = AnimatorController.CreateAnimatorControllerAtPath(path);
        ac.AddParameter(new AnimatorControllerParameter { name = "pace", type = AnimatorControllerParameterType.Float, defaultFloat = 1f }); ac.AddParameter("dive", AnimatorControllerParameterType.Bool);
        var sm = ac.layers[0].stateMachine; var fly = sm.AddState("Fly"); fly.motion = Clip("Skate", "Fly"); fly.speedParameterActive = true; fly.speedParameter = "pace"; var dive = sm.AddState("Dive"); dive.motion = Clip("Skate", "Dive"); sm.defaultState = fly;
        var go = fly.AddTransition(dive); go.hasExitTime = false; go.duration = .25f; go.AddCondition(AnimatorConditionMode.If, 0, "dive"); var back = dive.AddTransition(fly); back.hasExitTime = false; back.duration = .3f; back.AddCondition(AnimatorConditionMode.IfNot, 0, "dive");
        var m = Place(g.transform, "Skate", "Skate", 3.4f); m.transform.localScale *= big; NoLod(m); foreach (var r in m.GetComponentsInChildren<Renderer>(true).Where(r => r.name.EndsWith("_LOD2")).ToArray()) UnityEngine.Object.DestroyImmediate(r.gameObject);
        var an = m.AddComponent<Animator>(); an.runtimeAnimatorController = ac; an.applyRootMotion = false; an.cullingMode = AnimatorCullingMode.CullCompletely; Lods(g, m.GetComponentsInChildren<Renderer>(), .05f, .0008f); Glow(g.transform, new Vector3(0, -.3f, .5f), 14, 16);
        var col = g.GetComponent<CapsuleCollider>(); col.direction = 2; col.radius = .9f; col.height = 5f; col.center = Vector3.zero;
        var seek = AddLike(g, "MissileSeeker"); var mis = Need(g, "Missile"); Edit(seek, "missile", mis, "triggerMissileWarning", true, "proximityFuse", false); Size(mis, "motors", 0);
        Edit(mis, "effectsTransform", g.transform, "mass", 180f, "finArea", .0001f, "torque", 0f, "RCS", .05f, "blastYield", 4f, "pierceDamage", 250f, "armorProperties.pierceArmor", 0f, "armorProperties.pierceTolerance", 4f, "armorProperties.blastArmor", 0f, "armorProperties.blastTolerance", .1f);
        var info = CloneData("info_SAM_IR1", M + "Weapons/Bloom_MissileSkate_Info.asset", "weaponName", "Missile Skate", "shortName", "SKATE", "description", "A Skate that follows an aircraft before it strikes.", "maxSpeed", 320f, "costPerRound", 0f, "massPerRound", 0f);
        var def = CloneData("SAM_IR1", M + "Definitions/Bloom_MissileSkate.asset", "jsonKey", "Bloom_MissileSkate", "unitName", "Bloom Missile Skate", "code", "SKATE", "description", "A Skate thrown at aircraft. It hangs behind its target for a while and then dives in. A hard turn shakes it off, flares distract it, and guns kill it.", "visibleRange", 6000f, "length", 6f, "width", 6f, "height", 2f, "mass", 180f);
        Edit(mis, "definition", def, "info", info); var pre = Save(g, "Prefabs/Units/Bloom_MissileSkate.prefab"); Edit(def, "unitPrefab", pre); Edit(info, "weaponPrefab", pre); log.AppendLine("missile skate ok"); return skateDef = def;
    }
    // no muzzle speed: the turret then points straight at the target, and the plugin gives the Skate its first push
    static Component SkateGun(Transform aim, Component unit, Vector3 muzzle, int mag, float reload)
    {
        var w = new Wpn { id = "Skate_Throw", name = "Missile Skate", range = 4800, minRange = 700, vel = 0, grav = 0, pierce = 0, blast = 1, rate = 20, mag = mag, reload = reload, surf = 0, air = 1, tier = 3, tracer = 100000, sound = "lob", muzzle = muzzle };
        var gun = MakeGun(StockPrefab("LCV45").transform.Find("mgTurret/mgBarrel").gameObject, aim, unit, null, w); Edit(gun, "guidedProjectile", MissileSkate());
        Edit((UnityEngine.Object)new SerializedObject(gun).FindProperty("info").objectReferenceValue, "maxSpeed", 280f, "pK", .5f, "targetRequirements.maxSpeed", 330f); return gun;
    }
    static void Stations(SerializedProperty ws, params Component[] guns)
    {
        guns = guns.Where(x => x != null).ToArray(); ws.arraySize = guns.Length;
        for (int i = 0; i < guns.Length; i++) { var wp = ws.GetArrayElementAtIndex(i).FindPropertyRelative("Weapons"); wp.arraySize = 1; wp.GetArrayElementAtIndex(0).objectReferenceValue = guns[i]; }
    }

    // ---------- ground creatures
    class Beast { public string id, name, code, desc; public float pivot, mass, onroad, offroad, walkAt, runAt; public Vector3 boxC, boxS, bellyC, bellyS, mouth; public float pierceArmor, pierceTol, blastArmor, blastTol, fireTol, over; public float value, tier, len, wid, hgt, visible, leader; public float surf, air; public bool obstacle; public float turn = 90, scale = 1.5f; public int skates; public Wpn[] guns = new Wpn[0]; }
    static readonly Beast[] beasts =
    {
        new Beast { id = "Plower", name = "Plower", code = "PLOW", desc = "A heavy charger with a bone plow on its skull. It takes a run-up, gets under a vehicle and heaves it over.", pivot = 3.2f, scale = 1, mass = 52000, onroad = 36, offroad = 33, walkAt = 3.5f, runAt = 14f,
            boxC = new Vector3(0, 0.7f, -0.5f), boxS = new Vector3(4.2f, 3.8f, 10), bellyC = new Vector3(0, -1.2f, -0.5f), bellyS = new Vector3(3.4f, 1.4f, 7), mouth = new Vector3(0, -0.8f, 5.5f), pierceArmor = 150, pierceTol = 70, blastArmor = 1100, blastTol = .28f, fireTol = 9, over = 18, value = 7f, tier = 4, len = 18f, wid = 8f, hgt = 7.6f, visible = 4500, surf = .7f, air = 0, obstacle = true, turn = 60,
            guns = new[] { new Wpn { id = "Plower_Gore", name = "Plow", range = 24, vel = 60, grav = 0, pierce = 900, rate = 40, mag = 60, life = .42f, tracer = 100000, spread = 2, surf = .7f, tier = 10, sound = "bite", muzzle = new Vector3(0, 0, 1.2f) } } },
        new Beast { id = "Roostback", name = "Roostback", code = "ROOST", desc = "A slow walker with a porous coral rock on its back. A flock of Skates lives in the tunnels and flies out at aircraft.", pivot = 4.2f, scale = 1, mass = 64000, onroad = 24, offroad = 22, walkAt = 2f, runAt = 0,
            boxC = new Vector3(0, 4.5f, -0.7f), boxS = new Vector3(7, 9, 9.5f), bellyC = new Vector3(0, -1.2f, -0.7f), bellyS = new Vector3(3.6f, 1.4f, 7), mouth = new Vector3(0, 11f, -0.5f), pierceArmor = 90, pierceTol = 90, blastArmor = 1100, blastTol = .28f, fireTol = 10, over = 20, value = 8f, tier = 4, len = 15.5f, wid = 9.7f, hgt = 15f, visible = 6000, surf = 0, air = .9f, obstacle = true, turn = 180, skates = 4 },
        new Beast { id = "Skitter", name = "Skitter", code = "SKIT", desc = "The common Bloom ground beast. It bites whatever it can reach and throws the spines on its back at anything it cannot.", pivot = 2.025f, mass = 6400, onroad = 45, offroad = 40, walkAt = 3f, runAt = 11f,
            boxC = new Vector3(0, 0.225f, -0.15f), boxS = new Vector3(1.95f, 1.65f, 5.1f), bellyC = new Vector3(0, -0.525f, -0.15f), bellyS = new Vector3(1.5f, 0.75f, 3.9f), mouth = new Vector3(0, 0.15f, 2.55f), pierceArmor = 0, pierceTol = 12, blastTol = .05f, fireTol = 3, over = 8, value = .4f, tier = 1, len = 9.9f, wid = 3.6f, hgt = 3.9f, visible = 2500, surf = .3f, air = .1f, obstacle = false, turn = 140,
            guns = new[] { new Wpn { id = "Skitter_Bite", name = "Bite", range = 19, vel = 60, grav = 0, pierce = 420, rate = 80, mag = 60, life = .35f, tracer = 100000, spread = 3, surf = .45f, tier = 8, sound = "bite", muzzle = new Vector3(0, -0.15f, 1.35f) },
                           new Wpn { id = "Skitter_Spines", name = "Thrown spines", range = 450, minRange = 13, vel = 100, grav = .5f, drag = 0, pierce = 170, rate = 150, mag = 6, reload = 7, life = 6, tracer = 1, size = .8f, spread = 9, surf = .22f, air = .12f, tier = 3, sound = "spines", muzzle = new Vector3(0, 1.35f, -1.35f) } } },
        new Beast { id = "Lobber", name = "Lobber", code = "LOB", desc = "Throws balls of acid in a high arc from the glowing sac under its jaw.", pivot = 1.95f, mass = 10400, onroad = 16, offroad = 15, walkAt = 2.2f, runAt = 0,
            boxC = new Vector3(0, 0.15f, 0), boxS = new Vector3(2.25f, 1.8f, 6), bellyC = new Vector3(0, -0.6f, 0), bellyS = new Vector3(1.65f, 0.75f, 4.2f), mouth = new Vector3(0, 1.35f, 2.55f), pierceArmor = 0, pierceTol = 25, blastTol = .1f, fireTol = 4, over = 8, value = .9f, tier = 1, len = 10.5f, wid = 4.5f, hgt = 4.8f, visible = 3000, surf = .5f, air = 0, obstacle = false,
            guns = new[] { new Wpn { id = "Lobber_Acid", name = "Acid lob", range = 1100, minRange = 60, vel = 112, grav = 1, pierce = 380, blast = 1.2f, rate = 40, mag = 3, reload = 11, life = 40, tracer = 1, size = 5, spread = 6, surf = .5f, los = false, arc = true, tier = 5, sound = "lob", hit = "grenadeHit", muzzle = new Vector3(0, 0.15f, 1.5f) } } },
        new Beast { id = "Ironback", name = "Ironback", code = "IRON", desc = "A slow digger under overlapping shell plates. Small arms do little to it from the front or the top.", pivot = 2.55f, mass = 42000, onroad = 16, offroad = 15, walkAt = 1.8f, runAt = 0,
            boxC = new Vector3(0, 0.525f, 0), boxS = new Vector3(3.9f, 2.85f, 7.5f), bellyC = new Vector3(0, -0.9f, 0), bellyS = new Vector3(3, 1.05f, 5.4f), mouth = new Vector3(0, -0.3f, 4.5f), pierceArmor = 165, pierceTol = 40, blastArmor = 1100, blastTol = .25f, fireTol = 8, over = 14, value = 4f, tier = 4, len = 12.9f, wid = 5.4f, hgt = 6.3f, visible = 3500, surf = .5f, air = 0, obstacle = true, turn = 60,
            guns = new[] { new Wpn { id = "Ironback_Gore", name = "Gore", range = 24, vel = 60, grav = 0, pierce = 900, rate = 40, mag = 60, life = .42f, tracer = 100000, spread = 2, surf = .6f, tier = 10, sound = "bite", muzzle = new Vector3(0, 0, 1.2f) },
                           new Wpn { id = "Ironback_Spit", name = "Heavy acid spit", range = 420, minRange = 19, vel = 85, grav = .6f, pierce = 520, rate = 70, mag = 3, reload = 9, life = 8, tracer = 1, size = 3.5f, spread = 5, surf = .4f, tier = 6, sound = "spit", hit = "grenadeHit", muzzle = new Vector3(0, 0.15f, 1.2f) } } },
        new Beast { id = "Matron", name = "Matron", code = "MATR", desc = "The largest Bloom animal that walks on land, half again as long as a Tyrannosaurus. It sprays acid up close and spits at range.", pivot = 5.4f, mass = 76000, onroad = 30, offroad = 28, walkAt = 3.2f, runAt = 0,
            boxC = new Vector3(0, 1.5f, 0), boxS = new Vector3(3.9f, 4.2f, 9), bellyC = new Vector3(0, -1.95f, 0), bellyS = new Vector3(3.6f, 2.4f, 4.2f), mouth = new Vector3(0, 1.5f, 6.75f), pierceArmor = 60, pierceTol = 120, blastArmor = 1100, blastTol = .3f, fireTol = 15, over = 25, value = 14f, tier = 5, len = 19.5f, wid = 6.75f, hgt = 12.45f, visible = 6000, surf = .8f, air = .3f, obstacle = true, turn = 70,
            guns = new[] { new Wpn { id = "Matron_Spray", name = "Acid spray", range = 95, vel = 62, grav = .8f, pierce = 260, rate = 300, mag = 50, reload = 8, life = 2.2f, tracer = 1, size = 2.6f, spread = 45, surf = .7f, air = .1f, tier = 7, sound = "spray", muzzle = new Vector3(0, 0, 1.2f) },
                           new Wpn { id = "Matron_Spit", name = "Acid bolt", range = 1300, minRange = 50, vel = 150, grav = .4f, pierce = 720, blast = .15f, rate = 50, mag = 3, reload = 8, life = 12, tracer = 1, size = 5, spread = 4, surf = .6f, air = .3f, tier = 8, sound = "spit", hit = "grenadeHit", muzzle = new Vector3(0, 0, 1.2f) } } },
        new Beast { id = "Tusker", name = "Tusker", code = "TUSK", desc = "A boar-like digger with shovel tusks. It walks up behind the front, roots into the ground and leaves a polyp, an acid sprayer or an egg where it dug.", pivot = 2.4f, scale = 1, mass = 18000, onroad = 34, offroad = 31, walkAt = 2.7f, runAt = 9f,
            boxC = new Vector3(0, 0.6f, 0), boxS = new Vector3(3.2f, 3.2f, 8), bellyC = new Vector3(0, -1f, 0), bellyS = new Vector3(2.4f, 1f, 6), mouth = new Vector3(0, 0.2f, 4f), pierceArmor = 40, pierceTol = 60, blastArmor = 600, blastTol = .15f, fireTol = 6, over = 12, value = 3f, tier = 3, len = 10.2f, wid = 4.5f, hgt = 6.3f, visible = 3500, surf = .5f, air = 0, obstacle = false, turn = 100,
            guns = new[] { new Wpn { id = "Tusker_Gore", name = "Tusks", range = 20, vel = 60, grav = 0, pierce = 700, rate = 40, mag = 60, life = .35f, tracer = 100000, spread = 2, surf = .5f, tier = 9, sound = "bite", muzzle = new Vector3(0, 0, 1.2f) } } },
        new Beast { id = "Spewer", name = "Spewer", code = "SPEW", desc = "A towering walker with a bloated acid sac that opens like a pitcher plant. It coughs up salvos of huge acid globs that fly up to 14 km and can be shot down.", pivot = 6f, scale = 1, mass = 120000, onroad = 14, offroad = 13, walkAt = 3.4f, runAt = 0,
            boxC = new Vector3(0, 6f, -1f), boxS = new Vector3(7, 16, 14), bellyC = new Vector3(0, -2f, -1f), bellyS = new Vector3(5, 1.4f, 10), mouth = new Vector3(0, 0.5f, 7.5f), pierceArmor = 80, pierceTol = 160, blastArmor = 1100, blastTol = .35f, fireTol = 16, over = 28, value = 16f, tier = 5, len = 20f, wid = 13f, hgt = 21f, visible = 9000, surf = .9f, air = 0, obstacle = true, turn = 50,
            guns = new[] { new Wpn { id = "Spewer_Spray", name = "Acid spray", range = 90, vel = 62, grav = .8f, pierce = 260, rate = 300, mag = 50, reload = 8, life = 2.2f, tracer = 1, size = 2.6f, spread = 45, surf = .6f, tier = 7, sound = "spray", muzzle = new Vector3(0, 0, 1.2f) } } },
        new Beast { id = "Dreadmaw", name = "Dreadmaw", code = "DRDM", desc = "An alligator more than seventy metres long that swims in from the sea and walks ashore. Its bite opens tanks and a swing of its tail throws vehicles aside.", pivot = 4.5f, scale = 1, mass = 900000, onroad = 30, offroad = 28, walkAt = 7.5f, runAt = 0,
            boxC = new Vector3(0, 1f, -4f), boxS = new Vector3(13, 7, 60), bellyC = new Vector3(0, -2.5f, -4f), bellyS = new Vector3(10, 2, 40), mouth = new Vector3(0, -0.9f, 28f), pierceArmor = 200, pierceTol = 3000, blastArmor = 1100, blastTol = 1.5f, fireTol = 40, over = 60, value = 200f, tier = 6, len = 73f, wid = 24f, hgt = 10.4f, visible = 12000, surf = 1f, air = 0, obstacle = true, turn = 30,
            guns = new[] { new Wpn { id = "Dreadmaw_Bite", name = "Bite", range = 45, vel = 80, grav = 0, pierce = 6000, blast = 1.5f, rate = 30, mag = 60, life = .6f, tracer = 100000, spread = 3, surf = 1f, tier = 12, sound = "bite", muzzle = new Vector3(0, 0, 2f) } } },
    };

    // the plugin takes the gore materials from the Skitter prefab, because a material made at run time has no compiled shader variant to draw with
    static Material GoreMat(string n, bool see, float bright)
    {
        // sixteen shapes on one sheet, a particle picks one of them
        var t = AssetDatabase.LoadAssetAtPath<Texture2D>(M + "Effects/" + n + ".png") ?? throw new Exception("no sheet " + n);
        var mp = M + "Effects/Bloom_" + n + ".mat"; var m = AssetDatabase.LoadAssetAtPath<Material>(mp); var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit"); if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, mp); }
        m.shader = sh; m.SetTexture("_BaseMap", t); m.SetColor("_BaseColor", new Color(bright, bright, bright, 1));
        m.SetFloat("_Surface", 1); m.SetFloat("_Blend", 0); m.SetFloat("_SrcBlend", 5); m.SetFloat("_DstBlend", 10); m.SetFloat("_SrcBlendAlpha", 1); m.SetFloat("_DstBlendAlpha", 10); m.SetFloat("_ZWrite", 0); m.SetOverrideTag("RenderType", "Transparent"); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.renderQueue = see ? 3000 : 3001; EditorUtility.SetDirty(m); return m;
    }
    static void GoreKit(GameObject g)
    {
        foreach (var x in new[] { new { n = "goreDrops", m = GoreMat("GoreDrops", false, 1.9f) }, new { n = "goreMist", m = GoreMat("GoreMist", true, 1.3f) } }) { var c = GameObject.CreatePrimitive(PrimitiveType.Quad); UnityEngine.Object.DestroyImmediate(c.GetComponent<Collider>()); c.name = x.n; c.GetComponent<MeshRenderer>().sharedMaterial = x.m; c.transform.SetParent(g.transform, false); c.SetActive(false); }
        ShotKit(g);
        // the faction emblem travels the same way
        foreach (var x in new[] { new { n = "emblem", s = "Emblem" }, new { n = "emblemGray", s = "EmblemGray" } }) { var c = new GameObject(x.n); c.AddComponent<SpriteRenderer>().sprite = Icon(x.s); c.transform.SetParent(g.transform, false); c.SetActive(false); }
    }
    static Sprite Icon(string n) => AssetDatabase.LoadAssetAtPath<Sprite>(M + "Icons/" + n + ".png") ?? throw new Exception("no icon " + n);

    static GameObject BuildBeast(Beast b)
    {
        var donor = StockPrefab("LCV45"); var g = (GameObject)UnityEngine.Object.Instantiate(donor); g.name = "Bloom_" + b.id; g.transform.position = Vector3.zero;
        Kill(g, "MeshRenderer", "MeshFilter", "SetGlobalParticles", "MeshCollider"); Drop(g.transform, "axle1"); Drop(g.transform, "axle2");
        var rb = g.GetComponent<Rigidbody>(); rb.mass = b.mass; var hide = Stock<PhysicsMaterial>("PhysicsMaterial/TankTread_PLACEHOLDER.physicMaterial");
        var box = g.GetComponent<BoxCollider>(); float top = b.boxC.y + b.boxS.y / 2, low = b.bellyC.y - b.bellyS.y / 2; box.center = new Vector3(b.boxC.x, (top + low) / 2, b.boxC.z); box.size = new Vector3(b.boxS.x, top - low, b.boxS.z); box.sharedMaterial = hide; box.enabled = true; // one box only: the ground ray starts at the pivot and would hit a second box below it
        foreach (var a in g.GetComponents<AudioSource>()) UnityEngine.Object.DestroyImmediate(a);
        var model = Model(g, b.id, -b.pivot, Anim(b.id, b.walkAt, b.runAt), .006f); model.transform.localScale *= b.scale; g.GetComponent<LODGroup>().RecalculateBounds();
        var unit = Need(g, "GroundVehicle"); float k = b.mass * 50f;
        Edit(unit, "topSpeedOnroad", b.onroad, "topSpeedOffroad", b.offroad, "suspensionTravel", b.pivot + b.mass * 9.81f / k, "springRate", k, "dampingRate", b.mass * 6f, "wreckage", null, "parachuteSystem", null, "engineIdleSound", null, "engineDriveSound", null); Size(unit, "wheels", 0);
        var part = Need(g, "UnitPart"); Edit(part, "mass", b.mass, "armorProperties.pierceArmor", b.pierceArmor, "armorProperties.blastArmor", b.blastArmor, "armorProperties.fireArmor", 0f, "armorProperties.pierceTolerance", b.pierceTol, "armorProperties.blastTolerance", b.blastTol, "armorProperties.fireTolerance", b.fireTol, "armorProperties.overpressureLimit", b.over); Size(part, "damageEffects", 0);
        // the turret is the mouth: an empty pivot that aims, with one gun per attack
        var tu = g.transform.Find("mgTurret").gameObject; tu.name = "mouth"; tu.transform.localPosition = b.mouth; var turret = Need(tu, "Turret"); Size(turret, "criticalParts", 0); Kill(tu, "UnitPart", "MeshRenderer", "MeshFilter", "BoxCollider");
        var scan = tu.transform.Find("scanner"); scan.localPosition = new Vector3(0, .75f, 0); var aim = new GameObject("aim").transform; aim.SetParent(tu.transform, false); var donorGun = tu.transform.Find("mgBarrel").gameObject; var guns = b.guns.Select(w => MakeGun(donorGun, aim, unit, rb, w)).ToArray(); if (b.skates > 0) { var sg = SkateGun(aim, unit, Vector3.zero, b.skates, 26f); Edit(sg, "fireRate", 45f); guns = guns.Append(sg).ToArray(); } UnityEngine.Object.DestroyImmediate(donorGun);
        var so = new SerializedObject(turret); var ws = so.FindProperty("weaponStations"); ws.arraySize = guns.Length;
        for (int i = 0; i < guns.Length; i++) { var w = ws.GetArrayElementAtIndex(i).FindPropertyRelative("Weapons"); w.arraySize = 1; w.GetArrayElementAtIndex(0).objectReferenceValue = guns[i]; }
        so.ApplyModifiedPropertiesWithoutUndo(); bool arc = b.guns.Any(w => w.arc);
        Edit(turret, "elevationTransform", aim, "traverseRate", b.turn, "elevationRate", 90f, "minElevation", -35f, "maxElevation", b.skates > 0 ? 88f : 70f, "traverseRange", b.skates > 0 ? 10000f : 1000f, "targetAssessmentInterval", 1f, "lockTime", .3f, "aimSolver.artillery", arc, "aimSolver.allowHighTrajectory", arc, "aimSolver.rakeAmount", .5f);
        var det = Need(tu, "TargetDetector"); Edit(det, "checkInterval", 2f, "visualRange", b.skates > 0 ? 5900f : Mathf.Max(1500f, b.guns.Max(w => w.range) * 1.4f)); if (b.skates > 0) Edit(det, "maxSpeed", 900f);
        var def = CloneData("LCV45", M + "Definitions/Bloom_" + b.id + ".asset", "jsonKey", "Bloom_" + b.id, "unitName", "Bloom " + b.name, "code", b.code, "description", b.desc, "visibleRange", b.visible, "IsObstacle", b.obstacle, "captureCapacity", 0, "captureStrength", b.mass / 5000f, "length", b.len, "width", b.wid, "height", b.hgt, "value", b.value, "mass", b.mass, "manpower", 0f, "armorTier", b.tier, "CanSlingLoad", false, "spawnOffset", new Vector3(0, b.pivot + .1f, 0), "roleIdentity.antiSurface", b.surf, "roleIdentity.antiAir", b.air, "radarSize", b.mass / 20000f);
        if (b.id == "Skitter") GoreKit(g); Edit(unit, "definition", def); var pre = Save(g, "Prefabs/Units/Bloom_" + b.id + ".prefab"); Edit(def, "unitPrefab", pre); log.AppendLine("beast " + b.id + " ok"); return pre;
    }
    static GameObject Save(GameObject g, string rel)
    {
        // stock parts name meshes that a Bloom unit no longer has, and the game trips over the empty entries when the unit breaks
        foreach (var c in g.GetComponentsInChildren<Component>(true))
        {
            if (c == null) continue; var so = new SerializedObject(c); bool cut = false;
            foreach (var path in new[] { "disintegrateObjects", "damageMaterial.renderers", c.GetType().Name == "SetGlobalParticles" ? "systems" : null })
            {
                var l = path == null ? null : so.FindProperty(path); if (l == null || !l.isArray) continue;
                for (int i = l.arraySize - 1; i >= 0; i--) if (l.GetArrayElementAtIndex(i).objectReferenceValue == null) { l.DeleteArrayElementAtIndex(i); cut = true; }
            }
            if (cut) so.ApplyModifiedPropertiesWithoutUndo();
        }
        var p = PrefabUtility.SaveAsPrefabAsset(g, M + rel, out bool ok); UnityEngine.Object.DestroyImmediate(g); if (!ok) throw new Exception("save failed " + rel); return p;
    }

    [MenuItem("The Bloom/2 Build beasts")]
    public static string Beasts() { log.Clear(); foreach (var b in beasts) BuildBeast(b); AssetDatabase.SaveAssets(); return log.ToString(); }

    // ---------- swimmers: a patrol boat clone whose hull is hidden inside the animal; the boat's hull parts stay as hit boxes and keep it afloat
    class Swimmer { public string id, name, code, desc; public float scale = 1, load = 1, speed, standoff, pierceArmor, pierceTol, blastTol, value, tier, len, wid, hgt, visible, thrust = 1, surf, air; public Vector3 mouth, headSize; public Wpn[] guns; }
    static readonly Swimmer[] swimmers =
    {
        new Swimmer { id = "Snapjaw", name = "Snapjaw", code = "SNAP", desc = "A long-jawed hunter the size of a patrol boat. It spits acid from a distance and bites hulls open up close.", speed = 95, thrust = 1.6f, standoff = 400, pierceArmor = 60, pierceTol = 500, blastTol = 130, value = 22, tier = 2, len = 34, wid = 9, hgt = 9, visible = 5000, surf = .8f, air = .1f, mouth = new Vector3(0, 1.3f, 14.7f), headSize = new Vector3(2.6f, 2.2f, 7f),
            guns = new[] { new Wpn { id = "Snapjaw_Bite", name = "Bite", range = 70, vel = 90, grav = 0, pierce = 2600, blast = .4f, rate = 40, mag = 60, life = .8f, tracer = 100000, spread = 2, surf = .8f, tier = 10, sound = "bite", muzzle = new Vector3(0, 0, 1.5f) },
                           new Wpn { id = "Snapjaw_Spit", name = "Acid bolt", range = 2200, minRange = 60, vel = 190, grav = .35f, pierce = 760, blast = .8f, rate = 80, mag = 4, reload = 8, life = 16, tracer = 1, size = 7, spread = 2, surf = .7f, air = .15f, tier = 8, sound = "spit", hit = "grenadeHit", muzzle = new Vector3(0, 0, 1.5f) } } },
        new Swimmer { id = "BrineTyrant", name = "Brine Tyrant", code = "TYRT", desc = "A mosasaur fifty metres long. It shells ships and the shore with heavy acid and throws spines at aircraft that come too close.", scale = 1.6f, load = 4.1f, thrust = 5f, speed = 65, standoff = 1400, pierceArmor = 160, pierceTol = 1200, blastTol = 340, value = 140, tier = 4, len = 50, wid = 13, hgt = 16, visible = 9000, surf = .9f, air = .4f, mouth = new Vector3(0, 1.9f, 21f), headSize = new Vector3(2.8f, 2.4f, 6f),
            guns = new[] { new Wpn { id = "Tyrant_Bile", name = "Heavy acid", range = 3600, minRange = 150, vel = 240, grav = .35f, pierce = 1500, blast = 6f, rate = 60, mag = 4, reload = 11, life = 21, tracer = 1, size = 12, spread = 1.5f, surf = .9f, tier = 10, sound = "lob", hit = "grenadeHit", muzzle = new Vector3(0, 0, 2f) },
                           new Wpn { id = "Tyrant_Spines", name = "Spine volley", range = 1700, vel = 280, grav = .4f, pierce = 330, blast = .08f, rate = 200, mag = 18, reload = 8, life = 8, tracer = 2, size = 1.2f, spread = 7, surf = .3f, air = .6f, tier = 4, sound = "spines", muzzle = new Vector3(0, .5f, 1f) },
                           new Wpn { id = "Tyrant_Bite", name = "Bite", range = 100, vel = 110, grav = 0, pierce = 5200, blast = 1.2f, rate = 30, mag = 60, life = 1f, tracer = 100000, spread = 2, surf = 1f, tier = 12, sound = "bite", muzzle = new Vector3(0, 0, 2f) } } },
        new Swimmer { id = "Warbell", name = "Warbell", code = "WRBL", desc = "A float like a Portuguese man o' war, as long as a corvette. Its trailing tentacles sting hulls and slow ships caught in them, and it shoots volleys of barbs that burst around low aircraft.", scale = 1.4f, load = 2.5f, thrust = 2.2f, speed = 30, standoff = 60, pierceArmor = 40, pierceTol = 1600, blastTol = 420, value = 60, tier = 3, len = 34, wid = 14, hgt = 19, visible = 8000, surf = .6f, air = .7f, mouth = new Vector3(0, 2f, 4f), headSize = new Vector3(8f, 6f, 20f),
            guns = new[] { new Wpn { id = "Warbell_Sting", name = "Stinging tentacles", range = 70, vel = 70, grav = 0, pierce = 1400, rate = 60, mag = 60, life = 1f, tracer = 100000, spread = 8, surf = .7f, tier = 10, sound = "bite", muzzle = new Vector3(0, -3f, 0) },
                           new Wpn { id = "Warbell_Barbs", name = "Barb volley", range = 2600, minRange = 80, vel = 420, grav = .3f, pierce = 120, blast = .35f, rate = 240, mag = 12, reload = 6, life = 6.5f, tracer = 2, size = 1.1f, spread = 5, surf = .1f, air = .9f, tier = 5, flak = true, sound = "spines", hit = "grenadeHit", muzzle = new Vector3(0, 6f, 0) } } },
    };
    static GameObject BuildSwimmer(Swimmer w)
    {
        const float Pivot = 2.5f; // the boat's pivot rides this far above the water
        var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("PatrolBoat1")); g.name = "Bloom_" + w.id; g.transform.position = Vector3.zero;
        Drop(g.transform, "lights_external"); Drop(g.transform, "stern/turretMount_R"); Drop(g.transform, "stern/missileStation"); Drop(g.transform, "bow/obstructionCone_F"); Drop(g.transform, "bow/turret_F/barrel/recoil");
        foreach (var r in g.GetComponentsInChildren<MeshRenderer>(true)) UnityEngine.Object.DestroyImmediate(r); foreach (var f in g.GetComponentsInChildren<MeshFilter>(true)) UnityEngine.Object.DestroyImmediate(f);
        var gp = new SerializedObject(Need(g, "SetGlobalParticles")).FindProperty("systems"); Arr(Need(g, "SetGlobalParticles"), "systems", Enumerable.Range(0, gp.arraySize).Select(i => gp.GetArrayElementAtIndex(i).objectReferenceValue).Where(x => x != null).ToArray());
        foreach (var n in new[] { "stern/engineSound", "stern/thrustSound" }) g.transform.Find(n).GetComponent<AudioSource>().clip = null;
        var bridge = g.transform.Find("bridge"); bridge.localPosition = new Vector3(0, .6f, -1f);
        // no water jets on an animal: they left a row of round puffs behind the tail
        foreach (var ps in g.GetComponentsInChildren<ParticleSystem>(true)) if (ps.name.Contains("thruster")) { var em = ps.emission; em.enabled = false; }
        // the ship script sets size and opacity of the wake itself, so they are changed there: an animal leaves a thin wake and no bow wave over its head
        var shp = new SerializedObject(Need(g, "Ship")); var wk = shp.FindProperty("wakeParticles");
        for (int i = 0; i < wk.arraySize; i++)
        {
            var e = wk.GetArrayElementAtIndex(i); var sys = e.FindPropertyRelative("system").objectReferenceValue; if (sys == null) continue; bool spray = sys.name == "bowSpray", foam = sys.name == "bowFoam";
            foreach (var f in new[] { "minSize", "maxSize" }) e.FindPropertyRelative(f).floatValue *= spray ? .4f : foam ? .25f : .3f;
            foreach (var f in new[] { "maxLife", "minLife" }) e.FindPropertyRelative(f).floatValue *= spray ? .5f : .5f;
            e.FindPropertyRelative("maxOpacity").floatValue = spray ? .3f : foam ? .35f : .45f;
        }
        shp.ApplyModifiedPropertiesWithoutUndo(); var bs = g.transform.Find("bow/bowSpray"); if (bs != null) bs.localPosition += new Vector3(0, 0, -9f);
        foreach (var p in g.GetComponentsInChildren<Component>(true).Where(c => c != null && c.GetType().Name == "ShipPart").ToArray())
        {
            var so = new SerializedObject(p); float m = so.FindProperty("mass").floatValue + (p.name == "stern" ? 1000f : 0f), d = so.FindProperty("displacement").floatValue;
            Edit(p, "mass", m * w.load, "displacement", d * w.load, "structuralThreshold", -1000000f, "armorProperties.pierceArmor", w.pierceArmor, "armorProperties.pierceTolerance", w.pierceTol, "armorProperties.blastArmor", 60f, "armorProperties.blastTolerance", w.blastTol); Size(p, "damageEffects", 0);
        }
        var prop = Need(g.transform.Find("stern").gameObject, "ShipPropulsion"); Edit(prop, "thrust", 220000f * w.thrust, "steeringThrust", 60000f * w.thrust);
        var ship = Need(g, "Ship"); var rb = g.GetComponent<Rigidbody>(); Edit(Need(g, "ShipAI"), "standoffDistance", w.standoff);
        var tu = g.transform.Find("bow/turret_F").gameObject; tu.name = "mouth"; tu.transform.position = new Vector3(0, w.mouth.y / w.scale - Pivot, w.mouth.z / w.scale);
        var hb = tu.GetComponent<BoxCollider>(); hb.size = w.headSize; hb.center = new Vector3(0, 0, -w.headSize.z / 2);
        var aim = tu.transform.Find("barrel"); aim.name = "aim"; Kill(aim.gameObject, "AudioSource"); aim.localPosition = Vector3.zero; var old = aim.Find("gun"); if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
        var turret = Need(tu, "Turret"); var donorGun = StockPrefab("LCV45").transform.Find("mgTurret/mgBarrel").gameObject; var guns = w.guns.Select(x => MakeGun(donorGun, aim, ship, rb, x)).ToArray(); for (int i = 0; i < guns.Length; i++) if (w.guns[i].flak) Edit(guns[i], "proximityTimer", true);
        Size(turret, "criticalParts", 0); Size(turret, "firingCones", 0); var ts = new SerializedObject(turret); var ws = ts.FindProperty("weaponStations"); ws.arraySize = guns.Length;
        for (int i = 0; i < guns.Length; i++) { var a = ws.GetArrayElementAtIndex(i).FindPropertyRelative("Weapons"); a.arraySize = 1; a.GetArrayElementAtIndex(0).objectReferenceValue = guns[i]; }
        ts.ApplyModifiedPropertiesWithoutUndo(); Edit(turret, "elevationTransform", aim, "traverseRate", 80f, "elevationRate", 60f, "minElevation", -25f, "maxElevation", 75f, "traverseRange", 1000f, "targetAssessmentInterval", 1f, "lockTime", .3f);
        var model = Model(g, w.id, -Pivot, Anim(w.id, 4f, 0f), .004f); if (w.scale != 1f) { g.transform.localScale = Vector3.one * w.scale; model.transform.localScale = model.transform.localScale / w.scale; g.GetComponent<LODGroup>().RecalculateBounds(); }
        var def = CloneData("PatrolBoat1", M + "Definitions/Bloom_" + w.id + ".asset", "jsonKey", "Bloom_" + w.id, "unitName", "Bloom " + w.name, "code", w.code, "description", w.desc, "visibleRange", w.visible, "captureCapacity", 0, "length", w.len, "width", w.wid, "height", w.hgt, "value", w.value, "mass", 97500f * w.load, "manpower", 0f, "armorTier", w.tier, "spawnOffset", new Vector3(0, Pivot * w.scale, 0), "roleIdentity.antiSurface", w.surf, "roleIdentity.antiAir", w.air, "roleIdentity.antiMissile", 0f, "shipInfo.mass", 55000f * w.load, "shipInfo.topSpeed", w.speed, "radarSize", w.load);
        Edit(ship, "definition", def); var pre = Save(g, "Prefabs/Units/Bloom_" + w.id + ".prefab"); Edit(def, "unitPrefab", pre); log.AppendLine("swimmer " + w.id + " ok"); return pre;
    }
    [MenuItem("The Bloom/6 Build swimmers")]
    public static string Swimmers() { log.Clear(); foreach (var w in swimmers) BuildSwimmer(w); AssetDatabase.SaveAssets(); return log.ToString(); }

    // ---------- hive: a vehicle depot clone with coral, growth and glowing props around it
    static void Prop(Transform root, string n, float x, float z, float yaw, float s, float sink)
    {
        var g = (GameObject)UnityEngine.Object.Instantiate(Fbx(n)); g.name = n; Kill(g, "Animator"); var h = new GameObject(n).transform; h.SetParent(root, false); h.localPosition = new Vector3(x, -sink, z); h.localEulerAngles = new Vector3(0, yaw, 0); h.localScale = Vector3.one * s; g.transform.SetParent(h, false); g.transform.localRotation = Quaternion.Euler(0, 180, 0) * g.transform.localRotation;
        var rr = g.GetComponentsInChildren<Renderer>(); foreach (var r in rr) { r.sharedMaterials = new[] { Mat(n, 2.4f) }; r.shadowCastingMode = n == "BloomGrowth" ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On; }
        var lg = h.gameObject.AddComponent<LODGroup>(); lg.SetLODs(new[] { new LOD(n == "BloomGrowth" ? .012f : .008f, rr) }); lg.RecalculateBounds();
    }
    static MeshCollider RootCollider(GameObject root, Renderer r, string name)
    {
        var sk = r as SkinnedMeshRenderer; Mesh src; if (sk != null) { src = new Mesh(); sk.BakeMesh(src, true); } else src = r.GetComponent<MeshFilter>().sharedMesh;
        var to = root.transform.worldToLocalMatrix * r.transform.localToWorldMatrix; var m = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 }; m.vertices = src.vertices.Select(v => to.MultiplyPoint3x4(v)).ToArray(); var tr = src.triangles; m.triangles = tr; m.RecalculateNormals(); m.RecalculateBounds();
        var path = M + "Meshes/" + name + ".asset"; var old = AssetDatabase.LoadAssetAtPath<Mesh>(path); if (old == null) { AssetDatabase.CreateAsset(m, path); old = m; } else { EditorUtility.CopySerialized(m, old); EditorUtility.SetDirty(old); }
        var mc = root.AddComponent<MeshCollider>(); mc.sharedMesh = old; mc.sharedMaterial = Stock<PhysicsMaterial>("PhysicsMaterial/TankTread_PLACEHOLDER.physicMaterial"); return mc;
    }
    static void Glow(Transform root, Vector3 at, float range, float power)
    {
        var l = new GameObject("glow").AddComponent<Light>(); l.transform.SetParent(root, false); l.transform.localPosition = at; l.type = LightType.Point; l.color = new Color(1f, .45f, .1f); l.range = range; l.intensity = power; l.shadows = LightShadows.None;
    }
    static void Strip(GameObject g, Transform[] keep)
    {
        foreach (var t in g.transform.Cast<Transform>().ToArray()) if (!keep.Contains(t)) UnityEngine.Object.DestroyImmediate(t.gameObject);
    }

    // ---------- Bloom structures: turrets, nest and the buildings of a captured base
    class Struct { public string id, name, code, desc, mesh, sheet, node, ruin, layout, blocked = "", ruinSheet = "BloomReefC"; public float value, tier = 3, pierceArmor = 60, pierceTol = 200, blastArmor = 60, blastTol = 8, len, wid, hgt, visible = 6000, minEl, maxEl, cull = .004f; public Wpn gun; public float surf, air, missile; }
    // The game divides blast damage by the size of the part, so the wide hearts need a small blastTol. A heart takes 3 to 5 GPO-500 bombs, the reef hurler 12
    static readonly Struct[] structs =
    {
        new Struct { id = "SpitterPolyp", name = "Spitter Polyp", code = "SPIT", sheet = "BloomReefC", ruin = "SpitterPolyp_Ruin", desc = "A rooted mouth that spits acid at anything on the ground.", value = .8f, tier = 2, pierceArmor = 30, pierceTol = 60, blastArmor = 20, blastTol = 45, len = 7, wid = 7, hgt = 7, visible = 2500, minEl = -10, maxEl = 60, surf = .6f, air = .1f,
            gun = new Wpn { id = "Spitter_Acid", name = "Acid stream", range = 1300, minRange = 8, vel = 160, grav = .4f, pierce = 640, blast = .4f, rate = 60, mag = 4, reload = 6, life = 11, tracer = 1, size = 4.5f, spread = 1, surf = .6f, air = .1f, tier = 7, sound = "spit", hit = "grenadeHit", muzzle = new Vector3(0, .1f, 4.3f) } },
        new Struct { id = "SporePolyp", name = "Spore Polyp", code = "SPOR", sheet = "BloomReefC", ruin = "SpitterPolyp_Ruin", desc = "Throws clusters of bursting spores at aircraft, and now and then a Skate that follows its target before it strikes.", value = 1.2f, tier = 2, pierceArmor = 30, pierceTol = 60, blastArmor = 20, blastTol = 30, len = 7, wid = 7, hgt = 9, visible = 3000, minEl = -3, maxEl = 85, surf = .05f, air = .9f,
            gun = new Wpn { id = "Spore_Burst", name = "Spore burst", range = 2200, minRange = 40, vel = 210, grav = .1f, pierce = 60, blast = .45f, rate = 60, mag = 6, reload = 5, life = 13, tracer = 1, size = 3f, spread = 10, surf = .05f, air = .9f, tier = 2, sound = "spines", hit = "grenadeHit", muzzle = new Vector3(0, 0, 5.6f) } },
        new Struct { id = "AcidSprayer", name = "Acid Sprayer", code = "SPRY", sheet = "ReefKitArtillery", ruin = "AcidSprayer_Ruin", ruinSheet = "ReefKitArtillery", desc = "A cluster of throats on a stalk that hoses missiles and aircraft with a dense jet of acid.", value = 4, tier = 3, pierceArmor = 60, pierceTol = 110, blastArmor = 40, blastTol = 40, len = 14, wid = 14, hgt = 15, visible = 5000, minEl = -5, maxEl = 85, surf = .25f, air = .8f, missile = .9f,
            gun = new Wpn { id = "Sprayer_Acid", name = "Acid jet", range = 1700, minRange = 15, vel = 380, grav = .25f, pierce = 260, blast = .12f, rate = 1200, mag = 40, reload = 1.6f, life = 5, tracer = 1, size = 2f, spread = 5, surf = .25f, air = .75f, missile = .9f, tier = 4, sound = "spit", hit = "bulletHit", muzzle = new Vector3(0, 0, 6f) } },
        new Struct { id = "Mortar", name = "Mortar Reef", code = "MORT", layout = MortarPlan, blocked = "", desc = "A reef with wide throats that point at the sky. It coughs up globs of glowing acid that fall on vehicles up to eight kilometres away.", value = 14, tier = 4, pierceArmor = 300, pierceTol = 120, blastArmor = 80, blastTol = 1.16f, visible = 9000, len = 191, wid = 289, hgt = 100 },
        new Struct { id = "ReefMaw", name = "Reef Maw", code = "MAW", layout = MawPlan, blocked = "0:Side1", desc = "A cavern with teeth, wide enough for the largest beasts.", value = 12, tier = 4, pierceArmor = 400, pierceTol = 140, blastArmor = 100, blastTol = 1.08f, len = 187, wid = 250, hgt = 100 },
        new Struct { id = "CoralSpire", name = "Coral Spire", code = "SPIRE", layout = SpirePlan, blocked = "", desc = "A living tower that watches the ground for kilometres around it.", value = 8, tier = 4, pierceArmor = 300, pierceTol = 120, blastArmor = 80, blastTol = 1.02f, visible = 12000, len = 177, wid = 207, hgt = 139 },
        new Struct { id = "ReefNursery", name = "Reef Nursery", code = "NURS", layout = NurseryPlan, blocked = "1:Side7", desc = "Halls of rock on thick pillars where young Bloom grow.", value = 15, tier = 4, pierceArmor = 300, pierceTol = 120, blastArmor = 80, blastTol = 0.86f, len = 201, wid = 284, hgt = 86 },
        new Struct { id = "AcidWell", name = "Acid Basins", code = "WELL", layout = AcidPlan, blocked = "", desc = "Terraces of stored acid.", value = 6, tier = 3, pierceArmor = 100, pierceTol = 60, blastArmor = 20, blastTol = 2.15f, len = 194, wid = 278, hgt = 49 },
        new Struct { id = "SmokerVents", name = "Smoker Ridge", code = "VENT", layout = SmokerPlan, blocked = "", desc = "A ridge of hot mineral chimneys that keeps a colony warm.", value = 10, tier = 4, pierceArmor = 300, pierceTol = 120, blastArmor = 80, blastTol = 0.99f, visible = 10000, len = 174, wid = 260, hgt = 99 },
        new Struct { id = "SeaFan", name = "Fan Ridge", code = "FAN", layout = FanPlan, blocked = "", desc = "Fans a hundred metres tall that feel movement in the air.", value = 8, tier = 3, pierceArmor = 150, pierceTol = 80, blastArmor = 30, blastTol = 1.79f, len = 165, wid = 230, hgt = 113 },
        new Struct { id = "Warren", name = "Brood Warren", code = "WARN", layout = WarrenPlan, blocked = "0:Side1 2:Side7", desc = "A living reef that has grown over half a kilometre of ground. Packs of land animals run out of its tunnels. It dies with the tall heart in the middle.", value = 20, tier = 4, pierceArmor = 500, pierceTol = 160, blastArmor = 140, blastTol = 0.94f, len = 212, wid = 226, hgt = 118 },
        new Struct { id = "Rookery", name = "Skate Rookery", code = "ROOK", layout = RookeryPlan, desc = "A sprawling reef of arches, chimneys and cliffs full of holes. Quillbacks and Great Skates fly out of it. It dies with the great hall in the middle.", value = 25, tier = 4, pierceArmor = 400, pierceTol = 160, blastArmor = 120, blastTol = 1.35f, len = 170, wid = 207, hgt = 130 },
        new Struct { id = "ReefWallA", mesh = "ReefWall", node = "ReefWall_A", name = "Reef Wall", code = "WALL", sheet = "BloomReefB", desc = "A ridge of rock and spines.", value = .4f, tier = 5, pierceArmor = 300, pierceTol = 500, blastArmor = 200, blastTol = 12, len = 6, wid = 18, hgt = 7 },
        new Struct { id = "ReefWallB", mesh = "ReefWall", node = "ReefWall_B", name = "Reef Wall, tall", code = "WALL", sheet = "BloomReefB", desc = "A ridge of rock and spines.", value = .4f, tier = 5, pierceArmor = 300, pierceTol = 500, blastArmor = 200, blastTol = 12, len = 6, wid = 18, hgt = 9 },
    };
    // puts a mesh file under a parent, facing +Z, with one material on every part
    static GameObject Place(Transform parent, string mesh, string sheet, float glow = 2.2f)
    {
        var m = (GameObject)UnityEngine.Object.Instantiate(Fbx(mesh)); m.name = mesh; Kill(m, "Animator"); m.transform.rotation = Quaternion.Euler(0, 180, 0) * m.transform.rotation; m.transform.SetParent(parent, true); m.transform.position = parent.position;
        foreach (var r in m.GetComponentsInChildren<Renderer>(true)) r.sharedMaterials = new[] { Mat(sheet, glow) };
        foreach (var t in m.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = parent.gameObject.layer; return m;
    }
    static void NoLod(GameObject g) { foreach (var r in g.GetComponentsInChildren<Renderer>(true).Where(r => r.name.EndsWith("_LOD1")).ToArray()) UnityEngine.Object.DestroyImmediate(r.gameObject); }
    static void Lods(GameObject on, Renderer[] rr, float cut, float cull)
    {
        var hi = rr.Where(r => !r.name.EndsWith("_LOD1")).ToArray(); var lo = rr.Where(r => r.name.EndsWith("_LOD1")).ToArray(); var lg = on.GetComponent<LODGroup>(); if (lg == null) lg = on.AddComponent<LODGroup>();
        lg.SetLODs(lo.Length > 0 ? new[] { new LOD(cut, hi), new LOD(cull, lo) } : new[] { new LOD(cull, hi) }); lg.RecalculateBounds();
    }
    static GameObject Ruin(string mesh, string sheet = "BloomReefC")
    {
        var g = new GameObject("Bloom_" + mesh); g.layer = 6; var m = Place(g.transform, mesh, sheet, 1f); var rr = m.GetComponentsInChildren<Renderer>(); Lods(g, rr, .05f, .006f); RootCollider(g, rr[0], mesh + "_collider"); return Save(g, "Prefabs/Buildings/Bloom_" + mesh + ".prefab");
    }
    // piece, metres right, metres forward, heading counter-clockwise, scale. The first piece is the heart
    const string WarrenPlan = "WarrenHeart 0 0 0 1; RibTrench -60 190 10 1; BroodGallery 140 40 -62 1; BroodGallery -146 -10 158 1; ReefTerraces 52 -132 160 1; ReefFingers -40 -176 168 1; ReefSpur -150 96 62 0.8; ReefSpur 214 -56 66 0.8; RibTrench 74 166 -20 0.8; ReefOutcrops 176 160 0 1; ReefOutcrops -236 50 60 1; ReefOutcrops 150 -190 130 0.9; ReefOutcrops -190 -120 200 0.9; ReefOutcrops 10 260 20 1; ReefOutcrops 262 40 280 1";
    const string RookeryPlan = "FlyerHeart 0 0 0 1; SkateCliff 122 82 -38 1; ReefArches -150 -18 12 1; TubeStand -84 112 152 1; TubeStand 122 -92 -40 0.85; ReefTerraces -40 -122 190 1; ReefNeedle -232 -66 25 1.1; ReefSpur -176 88 118 0.8; ReefSpur 214 -8 80 0.75; ReefOutcrops 24 176 0 1; ReefOutcrops -190 -120 60 1; ReefOutcrops 190 -140 130 0.9; ReefOutcrops -186 186 200 0.9; ReefOutcrops 232 130 20 1; ReefOutcrops 60 -190 280 1";
    const string NestPlan = "NestHeart 0 0 0 1; ReefTerraces 128 128 40 0.9; ReefFingers -150 112 60 0.9; ReefSpur -168 -58 150 0.9; ReefSpur 172 -66 20 0.85; ReefNeedle 62 -140 200 1; BroodGallery -40 168 14 0.85; ReefOutcrops -190 150 0 1; ReefOutcrops 120 176 60 1; ReefOutcrops -90 -160 130 0.9; ReefOutcrops 232 30 200 1; ReefOutcrops 170 -170 20 0.9";
    const string NurseryPlan = "NurseryHeart 0 0 0 1; BroodGallery 40 -112 190 1; ReefSpur -168 26 84 0.85; ReefSpur 182 40 100 0.8; ReefTerraces -120 -96 200 0.85; ReefFingers 196 -112 230 0.8; ReefOutcrops 12 160 0 1; ReefOutcrops -110 140 60 0.9; ReefOutcrops 150 150 130 1; ReefOutcrops -40 -196 20 1; ReefOutcrops 230 -40 280 0.9";
    const string SpirePlan = "SpireHeart 0 0 0 1; ReefNeedle 118 60 40 1.15; ReefNeedle -112 -58 200 0.9; ReefFingers 62 -92 190 0.85; ReefSpur -140 60 40 0.8; ReefOutcrops 30 130 0 1; ReefOutcrops -40 -140 60 1; ReefOutcrops 170 -40 130 0.9; ReefOutcrops -200 -20 20 0.9";
    const string MawPlan = "MawHeart 0 0 0 1; ReefSpur -168 118 110 0.8; ReefSpur 158 96 60 0.8; ReefTerraces 6 -104 180 0.95; ReefFingers 150 -70 210 0.8; ReefNeedle -138 -58 160 0.9; ReefOutcrops 90 150 0 0.8; ReefOutcrops -90 170 60 0.8; ReefOutcrops -110 -150 130 1; ReefOutcrops 110 -170 20 1; ReefOutcrops 236 10 280 0.9";
    const string AcidPlan = "AcidBasins 0 0 0 1; ReefTerraces -128 28 60 0.85; ReefSpur 30 -98 8 0.8; ReefFingers 150 66 40 0.75; ReefOutcrops 20 104 0 1; ReefOutcrops 120 -80 60 1; ReefOutcrops -150 -90 130 1; ReefOutcrops -90 130 20 0.8; ReefOutcrops 210 0 280 0.8";
    const string SmokerPlan = "SmokerRidge 0 0 0 1; ReefSpur -30 -98 190 0.85; ReefNeedle 128 46 60 0.85; ReefFingers -120 84 100 0.75; ReefOutcrops 40 96 0 1; ReefOutcrops -140 -70 60 1; ReefOutcrops 140 -90 130 1; ReefOutcrops -30 140 20 0.9; ReefOutcrops 200 20 280 0.8";
    const string FanPlan = "FanRidge 0 0 0 1; ReefArches 20 -112 186 0.7; ReefSpur -150 -40 70 0.75; ReefTerraces 140 -30 100 0.75; ReefOutcrops 10 100 0 1; ReefOutcrops -90 120 60 0.9; ReefOutcrops 100 110 130 0.9; ReefOutcrops -90 -130 20 1; ReefOutcrops 130 -140 280 0.9";
    const string MortarPlan = "MortarHeart 0 0 0 1; ReefTerraces -20 -122 180 0.9; ReefSpur 196 -64 60 0.85; ReefSpur -196 20 100 0.8; ReefFingers 128 -112 214 0.8; ReefNeedle -138 -96 160 0.9; ReefOutcrops 0 122 0 0.8; ReefOutcrops -120 120 60 0.8; ReefOutcrops 130 110 130 0.9; ReefOutcrops 60 -200 20 1; ReefOutcrops -120 -190 200 1";
    // heading and scale of the five throats of the mortar
    static readonly float[,] throats = { { 6f, 0.78f }, { 2f, 1.02f }, { 0f, 1.28f }, { -3f, 0.98f }, { -7f, 0.74f } };
    static readonly Dictionary<string, string> kitSheets = new Dictionary<string, string> { { "HurlerHeart", "ReefKitHurler" }, { "HurlerStack", "ReefKitHurler" }, { "MortarHeart", "ReefKitArtillery" }, { "AcidBasins", "ReefKitWorks" }, { "BroodGallery", "ReefKitWarren" }, { "FanRidge", "ReefKitWorks" }, { "FlyerHeart", "ReefKitFlyer" }, { "MawHeart", "ReefKitHearts" }, { "NestHeart", "ReefKitHearts" }, { "NurseryHeart", "ReefKitHearts" }, { "ReefArches", "ReefKitFlyer" }, { "ReefFingers", "ReefKitShared" }, { "ReefNeedle", "ReefKitShared" }, { "ReefOutcrops", "ReefKitShared" }, { "ReefSpur", "ReefKitShared" }, { "ReefTerraces", "ReefKitWarren" }, { "RibTrench", "ReefKitWarren" }, { "SkateCliff", "ReefKitFlyer" }, { "SmokerRidge", "ReefKitWorks" }, { "SpireHeart", "ReefKitHearts" }, { "TubeStand", "ReefKitFlyer" }, { "WarrenHeart", "ReefKitWarren" } };
    // A reef of many rocks on one building. Every rock is hit and broken on its own; the plugin (Sprawl.cs) sets them on the terrain and swaps in the ruins
    static void Rocks(GameObject g, Struct b, Component unit)
    {
        var count = new Dictionary<string, int>(); int k = 0; var root = Need(g, "UnitPart"); Edit(root, "criticalPart", false);
        foreach (var row in b.layout.Split(';'))
        {
            var q = row.Trim().Split(' '); string n = q[0]; Func<int, float> F = i => float.Parse(q[i], System.Globalization.CultureInfo.InvariantCulture); bool heart = k == 0;
            var rock = new GameObject("rock_" + k++ + "_" + n); rock.layer = g.layer; rock.transform.SetParent(g.transform, false);
            var m = Place(rock.transform, n, kitSheets[n]); m.name = "living"; var all = m.GetComponentsInChildren<Transform>(true); var solid = all.First(t => t.name == n + "_COL").GetComponent<Renderer>(); RootCollider(rock, solid, n + "_collider"); UnityEngine.Object.DestroyImmediate(solid.gameObject);
            foreach (var from in all.Where(t => t != null && t.name.EndsWith("_spawn")).ToArray())
            {
                var stem = from.name.Substring(0, from.name.Length - 6); var to = all.First(t => t != null && t.name == stem + "_exit"); Vector3 p = from.position, e = to.position, d = e - p; UnityEngine.Object.DestroyImmediate(from.gameObject); UnityEngine.Object.DestroyImmediate(to.gameObject);
                if (n == "TubeStand" && stem == "Tube9" || b.id == "Rookery" && stem.StartsWith("Side") || b.blocked.Split(' ').Contains((k - 1) + ":" + stem)) continue; // rock in the way, or no use for it
                var kind = stem.TrimEnd("0123456789".ToCharArray()); int no; count.TryGetValue(kind, out no); count[kind] = ++no; var up = Mathf.Abs(d.normalized.y) > .95f ? Vector3.forward : Vector3.up; if (d.y * d.y < d.sqrMagnitude * .1f) d.y = 0;
                foreach (var x in new[] { new { t = "_spawn", at = p }, new { t = "_exit", at = e } })
                {
                    // the mark rides on the rock, the opening itself sits on the building where the swarm plugin looks for it
                    var mark = new GameObject("mark " + kind + no + x.t).transform; mark.SetParent(rock.transform, false); mark.position = x.at; mark.rotation = Quaternion.LookRotation(d, up);
                }
                if (kind == "Main" || kind == "GreatSkate" || stem == "Side1" || stem == "Side5" || stem == "Skate1" || stem == "Skate7" || kind == "Quillback") Glow(rock.transform, Vector3.Lerp(p, e, .35f), kind == "Main" || kind == "GreatSkate" ? 55 : 30, kind == "Main" || kind == "GreatSkate" ? 150 : 45);
            }
            foreach (var t in all.Where(t => t != null && t.name.StartsWith("smoke_")).ToArray()) { var top = new GameObject(t.name).transform; top.SetParent(rock.transform, false); top.position = t.position; UnityEngine.Object.DestroyImmediate(t.gameObject); }
            if (n == "MortarHeart") Throats(rock, m, all);
            var rr = m.GetComponentsInChildren<Renderer>(); Lods(rock, rr, .1f, b.cull);
            if (File.Exists(M + "Meshes/" + n + "_Ruin.fbx"))
            {
                var ruin = new GameObject("ruin"); ruin.layer = g.layer; ruin.transform.SetParent(rock.transform, false); var w = Place(ruin.transform, n + "_Ruin", n == "MortarHeart" || n.StartsWith("Hurler") ? kitSheets[n] : "ReefKitRuins", 1f); var wr = w.GetComponentsInChildren<Renderer>(); RootCollider(ruin, wr[0], n + "_Ruin_collider"); Lods(ruin, wr, .05f, .004f); ruin.SetActive(false);
            }
            var part = AddLike(rock, "UnitPart"); EditorUtility.CopySerialized(root, part); Edit(part, "parentUnit", unit, "criticalPart", heart, "armorProperties.pierceArmor", b.pierceArmor, "armorProperties.pierceTolerance", b.pierceTol, "armorProperties.blastArmor", b.blastArmor, "armorProperties.blastTolerance", heart ? b.blastTol : b.blastTol * .6f); Size(part, "damageEffects", 0); Size(part, "damageMaterial.renderers", 0);
            rock.transform.localPosition = new Vector3(F(1), 0, F(2)); rock.transform.localEulerAngles = new Vector3(0, -F(3), 0); rock.transform.localScale = Vector3.one * F(4);
            foreach (var mark in rock.transform.Cast<Transform>().Where(t => t.name.StartsWith("mark ")).ToArray())
            {
                var o = new GameObject(mark.name.Substring(5)).transform; o.gameObject.layer = g.layer; o.SetParent(g.transform, false); o.SetPositionAndRotation(mark.position, mark.rotation); if (o.name.EndsWith("_exit")) log.Append(o.name + " " + o.position.ToString("0") + ", ");
            }
        }
        var hb = Get(g, "TerrainHeightMapBlocker"); if (hb != null) { var low = g.GetComponentsInChildren<MeshRenderer>().Where(r => r.name.EndsWith("_LOD1")).ToArray(); Size(hb, "Renderers", low.Length); for (int i = 0; i < low.Length; i++) Edit(hb, "Renderers.Array.data[" + i + "].Renderer", low[i]); Edit(hb, "IgnoreHighVertWarning", true); }
        log.AppendLine(); log.AppendLine("  " + k + " rocks, " + string.Join(", ", count.Select(c => c.Value + " " + c.Key)));
    }
    // the throats of the mortar: skinned, each with its own animator, and a mouth that points the way the throat leans
    static void Throats(GameObject rock, GameObject living, Transform[] all)
    {
        var path = M + "Animation/Bloom_MortarThroat.controller"; AssetDatabase.DeleteAsset(path); var ac = AnimatorController.CreateAnimatorControllerAtPath(path); ac.AddParameter("cough", AnimatorControllerParameterType.Trigger);
        var sm = ac.layers[0].stateMachine; var idle = sm.AddState("Idle"); idle.motion = Clip("MortarThroat", "Idle"); var shot = sm.AddState("Cough"); shot.motion = Clip("MortarThroat", "Cough"); sm.defaultState = idle; if (idle.motion == null || shot.motion == null) throw new Exception("throat clips missing");
        var go = idle.AddTransition(shot); go.hasExitTime = false; go.duration = .08f; go.AddCondition(AnimatorConditionMode.If, 0, "cough"); var back = shot.AddTransition(idle); back.hasExitTime = true; back.exitTime = 1f; back.duration = .1f;
        for (int i = 1; i <= 5; i++)
        {
            var spot = all.First(t => t != null && t.name == "throat_" + i); var hold = new GameObject("throat " + i).transform; hold.gameObject.layer = rock.layer; hold.SetParent(rock.transform, false); hold.position = spot.position;
            var m = Place(hold, "MortarThroat", "ReefKitArtillery"); var an = m.AddComponent<Animator>(); an.runtimeAnimatorController = ac; an.applyRootMotion = false; an.cullingMode = AnimatorCullingMode.CullUpdateTransforms; var tip = m.GetComponentsInChildren<Transform>().First(t => t.name.StartsWith("muzzle"));
            hold.localEulerAngles = new Vector3(0, -throats[i - 1, 0], 0); hold.localScale = Vector3.one * throats[i - 1, 1];
            var mouth = new GameObject("muzzle_" + i).transform; mouth.SetParent(hold, false); mouth.position = tip.position; mouth.rotation = Quaternion.LookRotation(tip.position - hold.position); tip.name = "tip";
            var low = m.GetComponentsInChildren<Renderer>().First(r => r.name.EndsWith("_LOD1")); RootCollider(rock, low, "MortarThroat" + i + "_collider"); hold.SetParent(living.transform, true); log.Append("mouth " + i + " " + mouth.position.ToString("0") + " towards " + mouth.forward.ToString("0.00") + ", ");
        }
        foreach (var t in all.Where(t => t != null && (t.name.StartsWith("throat_") || t.name.StartsWith("muzzle_"))).ToArray()) UnityEngine.Object.DestroyImmediate(t.gameObject);
    }
    static GameObject BuildStruct(Struct b)
    {
        bool tur = b.gun != null; string donor = tur ? "Emplacement1_23mm" : "storageTank", data = tur ? donor : "StorageTank"; var ruin = b.ruin == null ? null : Ruin(b.ruin, b.ruinSheet);
        var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab(donor)); g.name = "Bloom_" + b.id; g.transform.position = Vector3.zero;
        Strip(g, tur ? new[] { g.transform.Find("traverse"), g.transform.Find("scanner") } : new Transform[0]); Kill(g, "MeshRenderer", "MeshFilter", "MeshCollider", "BuildingLights");
        var unit = Need(g, "Building"); Renderer body = null; GameObject m = null;
        if (b.layout != null) { Kill(g, "LODGroup"); Rocks(g, b, unit); }
        else
        {
            m = Place(g.transform, b.mesh ?? b.id, b.sheet); if (b.node != null) foreach (var r in m.GetComponentsInChildren<Renderer>().ToArray()) if (r.name != b.node && r.name != b.node + "_LOD1") UnityEngine.Object.DestroyImmediate(r.gameObject);
            var rr = m.GetComponentsInChildren<Renderer>(); body = tur ? rr.First(r => r.name == "base") : rr.First(r => !r.name.EndsWith("_LOD1")); RootCollider(g, body, b.id + "_collider");
        }
        if (tur)
        {
            var tr = g.transform.Find("traverse"); Strip(tr.gameObject, new Transform[0]); Kill(tr.gameObject, "MeshRenderer", "MeshFilter"); tr.localPosition = Vector3.zero; tr.localRotation = Quaternion.identity;
            var all = m.GetComponentsInChildren<Transform>(); Transform head = all.First(t => t.name == "turret"), barrel = all.First(t => t.name == "barrel"), top = all.First(t => t.name == "scanner"); float hinge = barrel.position.y; float topY = top.position.y;
            var aim = new GameObject("aim").transform; aim.gameObject.layer = g.layer; aim.SetParent(tr, false); aim.localPosition = new Vector3(0, hinge, 0); head.SetParent(tr, true); barrel.SetParent(aim, true);
            var gun = MakeGun(StockPrefab("LCV45").transform.Find("mgTurret/mgBarrel").gameObject, aim, unit, null, b.gun); var tubes = barrel.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("muzzle_")).ToArray();
            Component skates = b.id == "SporePolyp" ? SkateGun(aim, unit, b.gun.muzzle, 1, 28f) : null;
            if (tubes.Length > 0)
            {
                var mz = new List<UnityEngine.Object>(); foreach (var t in tubes) { var e = new GameObject("muzzle").transform; e.SetParent(gun.transform, false); e.position = t.position; e.localRotation = Quaternion.identity; mz.Add(e); }
                UnityEngine.Object.DestroyImmediate(gun.transform.Find("muzzle").gameObject); Arr(gun, "muzzles", mz.ToArray()); Edit(gun, "proximityTimer", true);
            }
            var turret = Need(tr.gameObject, "Turret"); Size(turret, "criticalParts", 0); Size(turret, "firingCones", 0); var ts = new SerializedObject(turret); var ws = ts.FindProperty("weaponStations"); Stations(ws, gun, skates); ts.ApplyModifiedPropertiesWithoutUndo();
            Edit(turret, "elevationTransform", aim, "traverseRate", 60f, "elevationRate", 50f, "minElevation", b.minEl, "maxElevation", b.maxEl, "traverseRange", 10000f, "targetAssessmentInterval", 1.5f, "lockTime", .3f, "aimSolver.rakeAmount", .15f);
            var scan = g.transform.Find("scanner"); scan.localPosition = new Vector3(0, topY + .3f, 0); Edit(Need(scan.gameObject, "TargetDetector"), "checkInterval", 2f, "visualRange", skates != null ? 5900f : b.gun.range * 1.4f, "maxSpeed", 900f);
            var box = g.GetComponent<BoxCollider>(); box.center = new Vector3(0, hinge, .4f); box.size = new Vector3(2.8f, 3.2f, 3.2f); box.enabled = true; Glow(aim, new Vector3(0, -.4f, 2f), 14, 12);
        }
        if (b.layout == null) Lods(g, g.GetComponentsInChildren<Renderer>().Where(r => r is MeshRenderer || r is SkinnedMeshRenderer).ToArray(), tur ? .06f : .08f, .006f);
        var hb = Get(g, "TerrainHeightMapBlocker"); if (hb != null && b.layout == null) { Size(hb, "Renderers", body is MeshRenderer ? 1 : 0); if (body is MeshRenderer) Edit(hb, "Renderers.Array.data[0].Renderer", body); }
        Edit(unit, "wreckage", ruin, "repairPrefab", null, "repairTime", 1000000f, "collapseTime", 0f, "capturable", false);
        var part = Need(g, "UnitPart"); Edit(part, "armorProperties.pierceArmor", b.pierceArmor, "armorProperties.pierceTolerance", b.pierceTol, "armorProperties.blastArmor", b.blastArmor, "armorProperties.blastTolerance", b.blastTol); Size(part, "damageEffects", 0);
        var def = CloneData(data, M + "Definitions/Bloom_" + b.id + ".asset", "jsonKey", "Bloom_" + b.id, "unitName", "Bloom " + b.name, "code", b.code, "description", b.desc, "visibleRange", b.visible, "length", b.len, "width", b.wid, "height", b.hgt, "value", b.value, "manpower", 0f, "armorTier", b.tier);
        if (tur) Edit(def, "roleIdentity.antiSurface", b.surf, "roleIdentity.antiAir", b.air, "roleIdentity.antiMissile", b.missile);
        Edit(unit, "definition", def); var pre = Save(g, "Prefabs/Buildings/Bloom_" + b.id + ".prefab"); Edit(def, "unitPrefab", pre); log.AppendLine("structure " + b.id + " ok"); return pre;
    }
    [MenuItem("The Bloom/7 Build structures")]
    public static string Structures() { log.Clear(); foreach (var b in structs) BuildStruct(b); Nest(); AssetDatabase.SaveAssets(); return log.ToString(); }

    // a small spawner: the hive without the crash site around it
    static void Nest()
    {
        var b = new Struct { id = "Nest", layout = NestPlan, blocked = "1:Side1", pierceArmor = 400, pierceTol = 140, blastArmor = 100, blastTol = 0.83f };
        var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("VehicleDepot1")); g.name = "Bloom_Nest"; g.transform.position = Vector3.zero;
        var spawn = (Transform)new SerializedObject(Need(g, "VehicleDepot")).FindProperty("spawnTransform").objectReferenceValue; spawn.SetParent(g.transform, false); Strip(g, new[] { spawn, g.transform.Find("scanner") }); Kill(g, "MeshRenderer", "MeshFilter", "MeshCollider", "LODGroup");
        var unit = Need(g, "Building"); Rocks(g, b, unit); var gate = g.transform.Find("Main1_exit"); spawn.SetPositionAndRotation(gate.position, gate.rotation);
        Edit(unit, "wreckage", null, "repairPrefab", null, "repairTime", 1000000f, "collapseTime", 0f, "capturable", false); Edit(Need(g, "VehicleDepot"), "spawnCooldown", 8f);
        var def = CloneData("VehicleDepot1", M + "Definitions/Bloom_Nest.asset", "jsonKey", "Bloom_Nest", "unitName", "Bloom Nest", "code", "NEST", "description", "A canyon of giant eggs. Bloom beasts pour out of its three gates.", "length", 236f, "width", 263f, "height", 112f, "value", 15f);
        Edit(unit, "definition", def); var pre = Save(g, "Prefabs/Buildings/Bloom_Nest.prefab"); Edit(def, "unitPrefab", pre); log.AppendLine("nest ok");
    }

    // ---------- the boulder: an unpowered missile that carries the hive
    [MenuItem("The Bloom/4 Build boulder")]
    public static string Boulder()
    {
        log.Clear(); var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("bomb500")); g.name = "Bloom_HiveBoulder"; g.transform.position = Vector3.zero; Kill(g, "MeshRenderer", "MeshFilter"); Strip(g, new Transform[0]);
        var m = (GameObject)UnityEngine.Object.Instantiate(Fbx("HiveBoulder")); m.name = "rock"; Kill(m, "Animator"); NoLod(m); m.transform.localScale *= RockScale; m.transform.SetParent(g.transform, false); var rr = m.GetComponentsInChildren<Renderer>(); foreach (var r in rr) r.sharedMaterials = new[] { Mat("HiveBoulder", 3f) };
        var col = g.GetComponent<CapsuleCollider>(); col.radius = 9.6f; col.height = 19.8f; col.center = Vector3.zero;
        var mis = Need(g, "Missile"); Edit(mis, "mass", 400000f, "blastYield", 400f, "finArea", .0001f, "torque", 0f, "supersonicDrag", 0f, "armorProperties.pierceArmor", 430f, "armorProperties.pierceTolerance", 35f, "armorProperties.blastArmor", 250f, "armorProperties.blastTolerance", 10f, "armorProperties.fireTolerance", 30f, "RCS", 6f, "maxPitchSpeed", 500f);
        Edit(Need(g, "OpticalSeekerBomb"), "triggerMissileWarning", false, "tangibleDelay", .5f, "armDelay", 1f, "finDelay", 100000f, "guidanceDelay", 100000f);
        Glow(g.transform, Vector3.zero, 80, 200);
        var info = CloneData("info_blastFrag500", M + "Weapons/Bloom_HiveBoulder_Info.asset", "weaponName", "Hive boulder", "shortName", "BOULDER", "description", "A piece of hive thrown from the sea.");
        var def = CloneData("Bomb500", M + "Definitions/Bloom_HiveBoulder.asset", "jsonKey", "Bloom_HiveBoulder", "unitName", "Bloom Hive Boulder", "code", "ROCK", "description", "A piece of living hive thrown from the sea. If it reaches the ground it grows into a new hive. Break it in the air to stop that.", "visibleRange", 30000f, "radarSize", 12f, "length", 20f, "width", 20f, "height", 20f, "value", 8f, "mass", 400000f);
        Edit(mis, "definition", def, "info", info); var pre = Save(g, "Prefabs/Units/Bloom_HiveBoulder.prefab"); Edit(def, "unitPrefab", pre); AssetDatabase.SaveAssets(); return "boulder ok";
    }

    // what the mortar reef throws
    [MenuItem("The Bloom/8 Build mortar glob")]
    public static string Glob()
    {
        log.Clear(); var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("bomb500")); g.name = "Bloom_MortarGlob"; g.transform.position = Vector3.zero; Kill(g, "MeshRenderer", "MeshFilter"); Strip(g, new Transform[0]);
        var kit = AssetDatabase.LoadAssetAtPath<GameObject>(M + "Prefabs/Units/Bloom_Skitter.prefab").transform.Find("shotAcid"); GameObject m;
        if (File.Exists(M + "Meshes/MortarGlob.fbx")) { m = new GameObject("rock"); m.transform.SetParent(g.transform, false); NoLod(Place(m.transform, "MortarGlob", "ReefKitArtillery", 4f)); }
        else { m = new GameObject("rock"); m.AddComponent<MeshFilter>().sharedMesh = kit.GetComponent<MeshFilter>().sharedMesh; m.AddComponent<MeshRenderer>().sharedMaterials = kit.GetComponent<MeshRenderer>().sharedMaterials; m.transform.SetParent(g.transform, false); m.transform.localScale = Vector3.one * 3.4f; }
        m.name = "rock"; var col = g.GetComponent<CapsuleCollider>(); col.radius = 1.5f; col.height = 3.2f; col.center = Vector3.zero;
        var mis = Need(g, "Missile"); Edit(mis, "mass", 9000f, "blastYield", 40f, "finArea", .0001f, "torque", 0f, "supersonicDrag", 0f, "armorProperties.pierceArmor", 5f, "armorProperties.pierceTolerance", 30f, "armorProperties.blastArmor", 5f, "armorProperties.blastTolerance", 8f, "RCS", .3f, "maxPitchSpeed", 500f);
        Edit(Need(g, "OpticalSeekerBomb"), "triggerMissileWarning", false, "tangibleDelay", .8f, "armDelay", 1.5f, "finDelay", 100000f, "guidanceDelay", 100000f); Glow(g.transform, Vector3.zero, 30, 40);
        var info = CloneData("info_blastFrag500", M + "Weapons/Bloom_MortarGlob_Info.asset", "weaponName", "Acid glob", "shortName", "GLOB", "description", "A glob of acid thrown by a mortar reef.");
        var def = CloneData("Bomb500", M + "Definitions/Bloom_MortarGlob.asset", "jsonKey", "Bloom_MortarGlob", "unitName", "Bloom Acid Glob", "code", "GLOB", "description", "A slow glob of acid thrown by a mortar reef. It can be shot down.", "visibleRange", 9000f, "radarSize", .3f, "length", 3.2f, "width", 3f, "height", 3f, "value", .05f, "mass", 9000f);
        Edit(mis, "definition", def, "info", info); var pre = Save(g, "Prefabs/Units/Bloom_MortarGlob.prefab"); Edit(def, "unitPrefab", pre); AssetDatabase.SaveAssets(); return "glob ok";
    }

    // ---------- the reef hurler: a broken-off mountain of sea floor, 650 m across, with an arm in its crater that throws boulders
    const float RockScale = 2.2f;
    const string HurlerPlan = "HurlerHeart 0 0 0 1; HurlerStack 236 66 24 1; ReefNeedle -236 34 200 1.75; ReefArches -178 -58 196 1.15; ReefSpur 60 -196 14 1.25; ReefFingers -84 176 0 1.2; ReefTerraces 130 164 40 1.15; ReefSpur 178 -84 118 1.15; ReefNeedle -96 -186 40 1.25; ReefOutcrops 30 232 0 1.3; ReefOutcrops -270 -110 60 1.3; ReefOutcrops 300 -60 130 1.3; ReefOutcrops -230 150 200 1.2";
    [MenuItem("The Bloom/5 Build reef")]
    public static string Reef()
    {
        log.Clear(); var b = new Struct { id = "Reef", layout = HurlerPlan, pierceArmor = 620, pierceTol = 450, blastArmor = 100, blastTol = 1.24f, cull = .0008f };
        var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("VehicleDepot1")); g.name = "Bloom_Reef"; g.transform.position = Vector3.zero; var scan = g.transform.Find("scanner"); Strip(g, new[] { scan }); Kill(g, "MeshRenderer", "MeshFilter", "MeshCollider", "LODGroup", "TerrainHeightMapBlocker", "VehicleDepot");
        var unit = Need(g, "Building"); Rocks(g, b, unit);
        // nothing walks out of it, and it has no openings on the ground
        foreach (var t in g.GetComponentsInChildren<Transform>(true).Where(t => t != null && (t.name.StartsWith("mark ") || t.parent == g.transform && (t.name.EndsWith("_spawn") || t.name.EndsWith("_exit")))).ToArray()) UnityEngine.Object.DestroyImmediate(t.gameObject);
        var path = M + "Animation/Bloom_HurlerArm.controller"; AssetDatabase.DeleteAsset(path); var ac = AnimatorController.CreateAnimatorControllerAtPath(path); ac.AddParameter("fling", AnimatorControllerParameterType.Trigger); var sm = ac.layers[0].stateMachine; var idle = sm.AddState("Idle"); idle.motion = Clip("HurlerArm", "Idle"); var fl = sm.AddState("Fling"); fl.motion = Clip("HurlerArm", "Fling"); sm.defaultState = idle; if (idle.motion == null || fl.motion == null) throw new Exception("arm clips missing");
        var go = idle.AddTransition(fl); go.AddCondition(AnimatorConditionMode.If, 0, "fling"); go.duration = .2f; go.hasExitTime = false; var back = fl.AddTransition(idle); back.hasExitTime = true; back.exitTime = .97f; back.duration = .3f;
        // the arm turns in its crater and can be shot off on its own
        var arm = new GameObject("arm"); arm.layer = g.layer; arm.transform.SetParent(g.transform, false); arm.transform.localPosition = new Vector3(0, 96, 0);
        var model = Place(arm.transform, "HurlerArm", "ReefKitHurler", 2.8f); model.name = "model"; var an = model.AddComponent<Animator>(); an.runtimeAnimatorController = ac; an.applyRootMotion = false; an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        foreach (var s in model.GetComponentsInChildren<SkinnedMeshRenderer>()) { s.updateWhenOffscreen = false; s.quality = SkinQuality.Bone4; var lb = s.localBounds; lb.Expand(260f); s.localBounds = lb; }
        Lods(arm, model.GetComponentsInChildren<Renderer>(), .08f, .0008f);
        var cap = arm.AddComponent<CapsuleCollider>(); cap.center = new Vector3(0, 58, 0); cap.radius = 13f; cap.height = 150f;
        var root = Need(g, "UnitPart"); var part = AddLike(arm, "UnitPart"); EditorUtility.CopySerialized(root, part); Edit(part, "parentUnit", unit, "criticalPart", false, "armorProperties.pierceArmor", 420f, "armorProperties.pierceTolerance", 400f, "armorProperties.blastArmor", 220f, "armorProperties.blastTolerance", 4f); Size(part, "damageEffects", 0); Size(part, "damageMaterial.renderers", 0);
        // the held boulder sits between the fingers; the point is given in the bind pose
        var smr = model.GetComponentsInChildren<SkinnedMeshRenderer>().First(r => !r.name.EndsWith("_LOD1")); int bi = Array.FindIndex(smr.bones, q => q.name == "arm5"); var hand = smr.bones[bi]; var pose = smr.sharedMesh.bindposes[bi] * smr.transform.worldToLocalMatrix * model.transform.localToWorldMatrix; var held = new GameObject("held").transform; held.position = hand.localToWorldMatrix.MultiplyPoint3x4(pose.MultiplyPoint3x4(new Vector3(0, 140, 0))); held.SetParent(hand, true);
        var rock = (GameObject)UnityEngine.Object.Instantiate(Fbx("HiveBoulder")); Kill(rock, "Animator"); NoLod(rock); rock.transform.localScale *= RockScale; rock.transform.position = held.position; rock.transform.SetParent(held, true); foreach (var r in rock.GetComponentsInChildren<Renderer>()) r.sharedMaterials = new[] { Mat("HiveBoulder", 3f) };
        // foam round every rock at the waterline, modelled to fit the plan
        var foam = Place(g.transform, "HurlerFoam", "HiveBoulder"); foam.name = "foam"; foreach (var r in foam.GetComponentsInChildren<Renderer>()) { r.sharedMaterials = new[] { FoamMat() }; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
        Glow(g.transform, new Vector3(0, 120, 0), 130, 500); Glow(g.transform, new Vector3(0, 12, 60), 90, 250); Glow(g.transform, new Vector3(236, 14, 20), 90, 250); Glow(g.transform, new Vector3(20, 12, -120), 90, 250);
        Edit(unit, "wreckage", null, "repairPrefab", null, "repairTime", 1000000f, "collapseTime", 0f, "capturable", false);
        var def = CloneData("VehicleDepot1", M + "Definitions/Bloom_Reef.asset", "jsonKey", "Bloom_Reef", "unitName", "Bloom Reef Hurler", "code", "REEF", "description", "A mountain of seabed hive, torn loose and floating. The arm in its crater throws boulders onto land that grow into hives. The arm can be shot off.", "visibleRange", 50000f, "height", 250f, "length", 620f, "width", 680f, "value", 60f, "minEditorHeight", -1000f);
        Edit(unit, "definition", def); var pre = Save(g, "Prefabs/Buildings/Bloom_Reef.prefab"); Edit(def, "unitPrefab", pre); AssetDatabase.SaveAssets(); return "reef ok, held at " + pre.GetComponentsInChildren<Transform>().First(t => t.name == "held").position + "\n" + log;
    }

    // Reefs float with the deck just awash, and a ring of foam follows the outline of the rock.
    const float Awash = -1.1f;
    static Material FoamMat()
    {
        const string tex = M + "Effects/ReefFoam.png"; var ti = (TextureImporter)AssetImporter.GetAtPath(tex); if (ti.wrapModeV != TextureWrapMode.Clamp || !ti.alphaIsTransparency) { ti.wrapModeU = TextureWrapMode.Repeat; ti.wrapModeV = TextureWrapMode.Clamp; ti.alphaIsTransparency = true; ti.mipmapEnabled = true; ti.maxTextureSize = 1024; ti.textureCompression = TextureImporterCompression.CompressedHQ; ti.SaveAndReimport(); }
        var mp = M + "Effects/Bloom_ReefFoam.mat"; var mat = AssetDatabase.LoadAssetAtPath<Material>(mp); var sh = Shader.Find("Universal Render Pipeline/Lit"); if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, mp); }
        mat.shader = sh; mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex)); mat.SetColor("_BaseColor", new Color(.86f, .92f, .92f, 1f)); mat.SetFloat("_Smoothness", .1f); mat.SetFloat("_Metallic", 0f); mat.SetFloat("_Surface", 1); mat.SetFloat("_Blend", 0); mat.SetFloat("_SrcBlend", 5); mat.SetFloat("_DstBlend", 10); mat.SetFloat("_SrcBlendAlpha", 1); mat.SetFloat("_DstBlendAlpha", 10); mat.SetFloat("_ZWrite", 0); mat.SetOverrideTag("RenderType", "Transparent"); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); mat.renderQueue = 3000; EditorUtility.SetDirty(mat); return mat;
    }
    static void Foam(GameObject g, string id)
    {
        var mat = FoamMat();
        // the widest rock at the waterline in each direction
        const int N = 72; var rim = new float[N]; var body = g.GetComponent<MeshCollider>().sharedMesh; var bv = body.vertices; var bt = body.triangles;
        for (int i = 0; i < bt.Length; i += 3) for (int e = 0; e < 3; e++)
        {
            Vector3 a = bv[bt[i + e]], b = bv[bt[i + (e + 1) % 3]]; if ((a.y > .1f) == (b.y > .1f)) continue; var c = Vector3.Lerp(a, b, (.1f - a.y) / (b.y - a.y)); int k = Mathf.FloorToInt((Mathf.Atan2(c.z, c.x) / (2 * Mathf.PI) + 1f) * N) % N; rim[k] = Mathf.Max(rim[k], new Vector2(c.x, c.z).magnitude);
        }
        for (int k = 0; k < N; k++) if (rim[k] < 8f) rim[k] = Mathf.Max(rim[(k + N - 1) % N], rim[(k + 1) % N], 12f);
        // smoothed, so that the foam does not step at a corner of the rock
        for (int pass = 0; pass < 3; pass++) { var o = (float[])rim.Clone(); for (int k = 0; k < N; k++) rim[k] = Mathf.Max(o[k] - .8f, (o[(k + N - 1) % N] + 2f * o[k] + o[(k + 1) % N]) / 4f); }
        var vs = new List<Vector3>(); var uv = new List<Vector2>(); var tr = new List<int>();
        for (int k = 0; k <= N; k++)
        {
            float q = (rim[k % N] + rim[(k + N - 1) % N]) / 2f, an = k * 2 * Mathf.PI / N; var d = new Vector3(Mathf.Cos(an), 0, Mathf.Sin(an)); vs.Add(d * (q - 2.2f) + Vector3.up * .22f); vs.Add(d * (q + 7f) + Vector3.up * .16f); uv.Add(new Vector2(k * 4f / N, 0)); uv.Add(new Vector2(k * 4f / N, 1));
            if (k < N) { int o = k * 2; tr.AddRange(new[] { o, o + 2, o + 1, o + 1, o + 2, o + 3 }); }
        }
        var m = new Mesh { name = id + "_foam" }; m.SetVertices(vs); m.SetUVs(0, uv); m.SetTriangles(tr, 0); m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
        var path = M + "Meshes/" + id + "_foam.asset"; var old = AssetDatabase.LoadAssetAtPath<Mesh>(path); if (old == null) { AssetDatabase.CreateAsset(m, path); old = m; } else { EditorUtility.CopySerialized(m, old); EditorUtility.SetDirty(old); }
        var f = new GameObject("foam"); f.layer = g.layer; f.transform.SetParent(g.transform, false); f.AddComponent<MeshFilter>().sharedMesh = old; var r = f.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var lg = g.GetComponent<LODGroup>(); var ls = lg.GetLODs(); for (int i = 0; i < ls.Length; i++) ls[i].renderers = ls[i].renderers.Concat(new Renderer[] { r }).ToArray(); lg.SetLODs(ls);
    }

    // ---------- the other floating reefs: one breeds swimmers, one shoots spores at aircraft, one is a target
    static GameObject FloatingReef(string id, string name, string code, string desc, string donor, string data, float hgt, float value, float pierceTol, float visible, Vector3 light)
    {
        bool tur = donor != "VehicleDepot1"; var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab(donor)); g.name = "Bloom_" + id; g.transform.position = Vector3.zero;
        Strip(g, tur ? new[] { g.transform.Find("traverse"), g.transform.Find("scanner") } : new[] { g.transform.Find("scanner") }); Kill(g, "MeshRenderer", "MeshFilter", "MeshCollider", "BuildingLights", "LODGroup", "TerrainHeightMapBlocker", "VehicleDepot");
        var m = Place(g.transform, id, id, 2.8f); m.transform.localPosition += Vector3.up * Awash; var rr = m.GetComponentsInChildren<Renderer>(); RootCollider(g, rr.First(r => !r.name.EndsWith("_LOD1")), id + "_collider"); Lods(g, rr, .08f, .002f); Foam(g, id); Glow(g.transform, light, 55, 110);
        var unit = Need(g, "Building"); Edit(unit, "wreckage", null, "repairPrefab", null, "repairTime", 1000000f, "collapseTime", 9f, "capturable", false);
        var part = Need(g, "UnitPart"); Edit(part, "armorProperties.pierceArmor", 420f, "armorProperties.blastArmor", 200f, "armorProperties.pierceTolerance", pierceTol, "armorProperties.blastTolerance", 8f); Size(part, "damageEffects", 0);
        if (tur)
        {
            var w = new Wpn { id = "Reef_Spores", name = "Spore cloud", range = 2600, minRange = 60, vel = 230, grav = .1f, pierce = 60, blast = .45f, rate = 100, mag = 10, reload = 6, life = 14, tracer = 1, size = 3.4f, spread = 12, surf = .05f, air = .9f, tier = 2, sound = "spines", hit = "grenadeHit", muzzle = new Vector3(0, 0, 3.5f) };
            var tr = g.transform.Find("traverse"); Strip(tr.gameObject, new Transform[0]); Kill(tr.gameObject, "MeshRenderer", "MeshFilter"); tr.localPosition = Vector3.zero; tr.localRotation = Quaternion.identity;
            // the spores leave from above the glowing stalks, which stand up to 13 m over the water
            var aim = new GameObject("aim").transform; aim.gameObject.layer = g.layer; aim.SetParent(tr, false); aim.localPosition = new Vector3(0, 14.5f, 0); var gun = MakeGun(StockPrefab("LCV45").transform.Find("mgTurret/mgBarrel").gameObject, aim, unit, null, w); Edit(gun, "proximityTimer", true); var skates = SkateGun(aim, unit, w.muzzle, 3, 35f);
            var turret = Need(tr.gameObject, "Turret"); Size(turret, "criticalParts", 0); Size(turret, "firingCones", 0); var ts = new SerializedObject(turret); var ws = ts.FindProperty("weaponStations"); Stations(ws, gun, skates); ts.ApplyModifiedPropertiesWithoutUndo();
            Edit(turret, "elevationTransform", aim, "traverseRate", 60f, "elevationRate", 50f, "minElevation", -3f, "maxElevation", 85f, "traverseRange", 10000f, "targetAssessmentInterval", 1.5f, "lockTime", .3f, "aimSolver.rakeAmount", .15f);
            var scan = g.transform.Find("scanner"); scan.localPosition = new Vector3(0, 15f, 0); Edit(Need(scan.gameObject, "TargetDetector"), "checkInterval", 2f, "visualRange", 5900f, "maxSpeed", 900f); Kill(g, "BoxCollider");
        }
        var def = CloneData(data, M + "Definitions/Bloom_" + id + ".asset", "jsonKey", "Bloom_" + id, "unitName", "Bloom " + name, "code", code, "description", desc, "visibleRange", visible, "height", hgt, "length", 36f, "width", 36f, "value", value, "minEditorHeight", -1000f, "manpower", 0f, "armorTier", 4f);
        if (tur) Edit(def, "roleIdentity.antiSurface", .05f, "roleIdentity.antiAir", .9f, "roleIdentity.antiMissile", 0f);
        Edit(unit, "definition", def); var pre = Save(g, "Prefabs/Buildings/Bloom_" + id + ".prefab"); Edit(def, "unitPrefab", pre); log.AppendLine("reef " + id + " ok"); return pre;
    }
    [MenuItem("The Bloom/8 Build floating reefs")]
    public static string Reefs()
    {
        log.Clear();
        FloatingReef("ReefSpawner", "Reef Brood", "BROD", "A floating reef full of eggs. Snapjaws hatch from it and swim at the nearest ships.", "VehicleDepot1", "VehicleDepot1", 9f, 25f, 1100f, 15000f, new Vector3(0, 11, 3));
        FloatingReef("ReefSporeColony", "Reef Spore Colony", "SPRC", "A floating reef that throws clouds of bursting spores and hunting Skates at aircraft.", "Emplacement1_23mm", "Emplacement1_23mm", 14f, 15f, 900f, 15000f, new Vector3(0, 13, 3));
        FloatingReef("ReefHarvester", "Reef Harvester", "HARV", "A floating reef that strains food out of the sea for the hives. It cannot defend itself.", "VehicleDepot1", "VehicleDepot1", 12f, 30f, 700f, 15000f, new Vector3(0, 15, 3));
        AssetDatabase.SaveAssets(); return log.ToString();
    }

    [MenuItem("The Bloom/3 Build hive")]
    public static string Hive()
    {
        log.Clear(); var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("VehicleDepot1")); g.name = "Bloom_Hive"; g.transform.position = Vector3.zero;
        var keep = new[] { "scanner" }; var spawn = (Transform)new SerializedObject(Need(g, "VehicleDepot")).FindProperty("spawnTransform").objectReferenceValue;
        spawn.SetParent(g.transform, false); foreach (var t in g.transform.Cast<Transform>().ToArray()) if (t != spawn && !keep.Contains(t.name)) UnityEngine.Object.DestroyImmediate(t.gameObject);
        Kill(g, "MeshRenderer", "MeshFilter", "MeshCollider", "LODGroup");
        var rock = new GameObject("rock"); rock.transform.SetParent(g.transform, false); rock.layer = g.layer; var m = (GameObject)UnityEngine.Object.Instantiate(Fbx("HiveRock")); m.transform.SetParent(rock.transform, false); m.transform.localRotation = Quaternion.Euler(0, 180, 0) * m.transform.localRotation; rock.transform.localPosition = new Vector3(0, -.4f, 0);
        var mr = m.GetComponentsInChildren<MeshRenderer>().First(r => !r.name.EndsWith("_LOD1")); foreach (var r0 in m.GetComponentsInChildren<MeshRenderer>()) r0.sharedMaterials = new[] { Mat("HiveRock", 2.6f) }; foreach (var t in rock.GetComponentsInChildren<Transform>()) t.gameObject.layer = g.layer;
        RootCollider(g, mr, "Hive_collider"); Glow(g.transform, new Vector3(0, 4, 9), 32, 60); Glow(g.transform, new Vector3(-13, 2, 14), 18, 18); Glow(g.transform, new Vector3(14, 2, 13), 18, 18); Prop(g.transform, "ImpactRim", 0, 0, 0, 1, .2f);
        Lods(rock, m.GetComponentsInChildren<Renderer>(), .12f, .004f);
        spawn.localPosition = new Vector3(0, 0, 21f); spawn.localRotation = Quaternion.identity;
        var props = new GameObject("props").transform; props.SetParent(g.transform, false); var r = new System.Random(12); Func<double, double, float> U = (a, b) => (float)(a + (b - a) * r.NextDouble());
        for (int q = 0; q < 7; q++) { float a = q * .9f + .2f; Prop(props, "BloomGrowth", 17 * Mathf.Cos(a), 6 + 17 * Mathf.Sin(a), q * 50, .95f, -.06f); }
        foreach (var e in new[] { new Vector3(6, 40, .8f), new Vector3(-14, 44, .7f), new Vector3(22, 38, .65f), new Vector3(-32, 24, .7f), new Vector3(33, 20, .7f), new Vector3(-24, -20, .7f), new Vector3(20, -24, .7f) }) Prop(props, "BloomGrowth", e.x, e.y, e.x * 9, e.z, -.06f);
        var kinds = "CoralTree CoralFan GlowStalks EggClutch TubeWorms GlowStalks CoralTree ReefShard".Split(' '); var used = new List<Vector2>(); int k = 0;
        for (int i = 0; i < 900 && k < 54; i++)
        {
            float a = U(0, 6.2832), d = 15 + 30 * Mathf.Pow(U(0, 1), 1.2f), x = d * Mathf.Cos(a), z = 4 + d * Mathf.Sin(a);
            if (Mathf.Abs(x) < 8f && z > 0 || used.Any(p => (p - new Vector2(x, z)).sqrMagnitude < 16)) continue;
            used.Add(new Vector2(x, z)); Prop(props, kinds[k % kinds.Length], x, z, U(0, 360), U(.75, 1.5), .05f); k++;
        }
        var unit = Need(g, "Building"); Edit(unit, "wreckage", null, "repairPrefab", null, "repairTime", 1000000f, "collapseTime", 4f, "capturable", false);
        Edit(Need(g, "UnitPart"), "armorProperties.pierceArmor", 600f, "armorProperties.pierceTolerance", 180f, "armorProperties.blastArmor", 160f, "armorProperties.blastTolerance", 8f);
        Edit(Need(g, "VehicleDepot"), "spawnCooldown", 4f); var hb = Need(g, "TerrainHeightMapBlocker"); Edit(hb, "Renderers.Array.data[0].Renderer", mr);
        var def = CloneData("VehicleDepot1", M + "Definitions/Bloom_Hive.asset", "jsonKey", "Bloom_Hive", "unitName", "Bloom Hive", "code", "HIVE", "description", "A piece of the seabed hive. Bloom beasts keep walking out of it until it is destroyed.");
        Edit(unit, "definition", def); var pre = Save(g, "Prefabs/Buildings/Bloom_Hive.prefab"); Edit(def, "unitPrefab", pre); AssetDatabase.SaveAssets(); log.AppendLine("hive ok props " + k); return log.ToString();
    }

    // ---------- flyers: a stock aircraft flies the animal. Its parts stay as hit boxes, wings and engines, but none of its meshes, lights, flames or sounds are left
    class Flyer { public string id, donor, data, param, name, code, desc, idle, move, act, sound; public float moveAt, pierceArmor, pierceTol, blastArmor, blastTol, over, value, tier, len, wid, hgt, visible, radar, surf, air, maxSpeed, cruise; }
    static readonly Flyer quillback = new Flyer { id = "Quillback", donor = "AttackHelo1", data = "AttackHelo1", param = "AttackHelo1_Parameters", name = "Quillback", code = "QUIL", desc = "A four winged hunter that hovers over the front. It shoots quills from the racks on its flanks and spits acid from its mouth.",
        idle = "Hover", move = "Cruise", act = "Volley", sound = "wings", moveAt = 40, pierceArmor = 60, pierceTol = 26, blastArmor = 60, blastTol = 14, over = 25, value = 26, tier = 2, len = 15.5f, wid = 14.4f, hgt = 6, visible = 3500, radar = .06f, surf = .85f, air = .35f, maxSpeed = 75, cruise = .85f };
    static readonly Flyer skate = new Flyer { id = "GreatSkate", donor = "Darkreach", data = "SFB", param = "SFBParameters", name = "Great Skate", code = "GSKT", desc = "A flying ray thirty metres across. It carries sacs of acid under its belly and lets them fall on whatever is below.",
        idle = "Glide", move = "Fly", act = "Drop", sound = "glide", moveAt = 1, pierceArmor = 30, pierceTol = 60, blastArmor = 50, blastTol = 30, over = 30, value = 60, tier = 2, len = 34, wid = 32, hgt = 6, visible = 7000, radar = .5f, surf = 1, air = 0, maxSpeed = 190, cruise = .7f };

    static AnimatorController AnimFly(Flyer f)
    {
        var path = M + "Animation/Bloom_" + f.id + ".controller"; AssetDatabase.DeleteAsset(path); var ac = AnimatorController.CreateAnimatorControllerAtPath(path);
        ac.AddParameter("speed", AnimatorControllerParameterType.Float); ac.AddParameter(new AnimatorControllerParameter { name = "pace", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
        ac.AddParameter("attack", AnimatorControllerParameterType.Trigger); ac.AddParameter("act", AnimatorControllerParameterType.Trigger); ac.AddParameter("dead", AnimatorControllerParameterType.Bool);
        BlendTree bt; var st = ac.CreateBlendTreeInController("Move", out bt, 0); bt.blendType = BlendTreeType.Simple1D; bt.blendParameter = "speed"; bt.useAutomaticThresholds = false; bt.AddChild(Clip(f.id, f.idle), 0f); bt.AddChild(Clip(f.id, f.move), f.moveAt); st.speedParameterActive = true; st.speedParameter = "pace";
        var sm = ac.layers[0].stateMachine; sm.defaultState = st;
        foreach (var x in new[] { new { t = "attack", c = "Attack" }, new { t = "act", c = f.act } })
        {
            var a = sm.AddState(x.c); a.motion = Clip(f.id, x.c); var go = st.AddTransition(a); go.AddCondition(AnimatorConditionMode.If, 0, x.t); go.duration = .12f; go.hasExitTime = false; var back = a.AddTransition(st); back.hasExitTime = true; back.exitTime = .9f; back.duration = .2f;
        }
        var fall = sm.AddState("Fall"); fall.motion = Clip(f.id, "Fall"); var die = sm.AddAnyStateTransition(fall); die.AddCondition(AnimatorConditionMode.If, 0, "dead"); die.duration = .5f; die.hasExitTime = false; die.canTransitionToSelf = false;
        EditorUtility.SetDirty(ac); return ac;
    }
    static ScriptableObject Mount(string donor, string id, string name, ScriptableObject info, int ammo, GameObject prefab)
    {
        return CloneData(donor, M + "Weapons/Bloom_" + id + "_mount.asset", "jsonKey", "Bloom_" + id, "mountName", name, "description", name, "info", info, "ammo", ammo, "prefab", prefab, "emptyMass", 0f, "emptyCost", 0f, "drag", 0f, "emptyDrag", 0f, "RCS", 0f, "emptyRCS", 0f);
    }
    // leaves one hardpoint set per weapon, each with a single choice
    static void Hardpoint(SerializedProperty set, string name, ScriptableObject mount, UnityEngine.Object[] at, UnityEngine.Object[] parts, UnityEngine.Object[] guns, UnityEngine.Object[] turrets)
    {
        set.FindPropertyRelative("name").stringValue = name; set.FindPropertyRelative("SymmetryWithPrev").boolValue = false; set.FindPropertyRelative("SymmetryName").stringValue = ""; set.FindPropertyRelative("precludingHardpointSets").arraySize = 0;
        var o = set.FindPropertyRelative("weaponOptions"); o.arraySize = 2; o.GetArrayElementAtIndex(0).objectReferenceValue = null; o.GetArrayElementAtIndex(1).objectReferenceValue = mount; var hp = set.FindPropertyRelative("hardpoints"); hp.arraySize = at.Length;
        for (int i = 0; i < at.Length; i++)
        {
            var h = hp.GetArrayElementAtIndex(i); h.FindPropertyRelative("transform").objectReferenceValue = at[i]; h.FindPropertyRelative("part").objectReferenceValue = parts[i]; h.FindPropertyRelative("bayDoors").arraySize = 0; h.FindPropertyRelative("doorOpenDuration").floatValue = 0; h.FindPropertyRelative("pylonOptions").arraySize = 0; h.FindPropertyRelative("Pylon").objectReferenceValue = null; h.FindPropertyRelative("Plug").objectReferenceValue = null;
            foreach (var x in new[] { new { n = "BuiltInWeapons", l = guns }, new { n = "BuiltInTurrets", l = turrets } }) { var p = h.FindPropertyRelative(x.n); p.arraySize = x.l == null ? 0 : 1; if (x.l != null) p.GetArrayElementAtIndex(0).objectReferenceValue = x.l[i]; }
        }
    }
    static void Loadout(ScriptableObject par, params ScriptableObject[] mounts)
    {
        var so = new SerializedObject(par); so.FindProperty("StandardLoadouts").arraySize = 1; var one = so.FindProperty("StandardLoadouts").GetArrayElementAtIndex(0); one.FindPropertyRelative("disabled").boolValue = false; one.FindPropertyRelative("Name").stringValue = "Natural"; one.FindPropertyRelative("FuelRatio").floatValue = 1f;
        foreach (var l in new[] { so.FindProperty("DefaultPlayerLoadout"), one.FindPropertyRelative("loadout") })
        {
            var m = l.FindPropertyRelative("_mounts"); m.arraySize = mounts.Length; for (int i = 0; i < mounts.Length; i++) { var e = m.GetArrayElementAtIndex(i); e.FindPropertyRelative("WeaponMount").objectReferenceValue = mounts[i]; e.FindPropertyRelative("CargoLoad.Units").arraySize = 0; }
        }
        so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(par);
    }
    static Transform Deep(GameObject g, string n) => g.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n) ?? throw new Exception("no " + n + " in " + g.name);
    // the game reads the length of its engine sounds and starts copies of its fuel effects, so both are replaced and not removed
    static AudioClip Silence => AssetDatabase.LoadAssetAtPath<AudioClip>(M + "Sounds/silence.wav") ?? throw new Exception("no silence");
    static GameObject NoEffect()
    {
        var path = M + "Effects/Bloom_NoEffect.prefab"; var p = AssetDatabase.LoadAssetAtPath<GameObject>(path); if (p != null) return p;
        var g = new GameObject("Bloom_NoEffect"); var ps = g.AddComponent<ParticleSystem>(); var em = ps.emission; em.enabled = false; var main = ps.main; main.maxParticles = 0; main.playOnAwake = false; var au = g.AddComponent<AudioSource>(); au.clip = Silence; au.playOnAwake = false; g.GetComponent<ParticleSystemRenderer>().enabled = false; return Save(g, "Effects/Bloom_NoEffect.prefab");
    }
    static GameObject FlyerBody(Flyer f, out Component unit, bool animal = true)
    {
        var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab(f.donor)); g.name = "Bloom_" + f.id; g.transform.position = Vector3.zero; g.transform.rotation = Quaternion.identity;
        foreach (var x in g.GetComponentsInChildren<MeshFilter>(true)) x.sharedMesh = null; foreach (var x in g.GetComponentsInChildren<SkinnedMeshRenderer>(true)) x.sharedMesh = null;
        foreach (var x in g.GetComponentsInChildren<Light>(true)) { x.color = Color.black; x.intensity = 0; x.range = .01f; }
        foreach (var x in g.GetComponentsInChildren<ParticleSystem>(true)) { if (x.name == "downwash" || x.name == "waterRipples" || x.name == "water_spray") continue; var em = x.emission; em.enabled = false; var main = x.main; main.maxParticles = 0; }
        foreach (var x in g.GetComponentsInChildren<LODGroup>(true)) x.enabled = false;
        foreach (var x in g.GetComponentsInChildren<AudioSource>(true)) x.clip = Silence;
        foreach (var c in g.GetComponentsInChildren<Component>(true).Where(c => c != null).ToArray())
        {
            var t = c.GetType().Name;
            if (t == "AeroPart")
            {
                Edit(c, "armorProperties.pierceArmor", f.pierceArmor, "armorProperties.pierceTolerance", f.pierceTol, "armorProperties.blastArmor", f.blastArmor, "armorProperties.blastTolerance", f.blastTol, "armorProperties.overpressureLimit", f.over);
                Size(c, "damageEffects", 0); Size(c, "disintegrationEffects", 0); Size(c, "disintegrateObjects", 0); Size(c, "damageMaterial.renderers", 0); Size(c, "damageMaterial.indices", 0);
            }
            else if (t == "FuelTank") Edit(c, "leakThreshold", -1000f, "leakPerHP", 0f, "maxLeakRate", 0f, "ruptureGMin", 1000000f, "ruptureGMax", 2000000f, "ignitionGMin", 1000000f, "ignitionGMax", 2000000f, "ignitionPierceMin", 1000000f, "ignitionPierceMax", 2000000f, "ignitionBlastMin", 1000000f, "ignitionBlastMax", 2000000f, "leakEffect", NoEffect(), "fireEffect", NoEffect(), "fireball", NoEffect());
        }
        // rotor and fan scripts keep their own slow and fast meshes and put them back on when the engine turns
        foreach (var c in g.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (c == null) continue; var cs = new SerializedObject(c); var it = cs.GetIterator(); bool cut = false;
            while (it.Next(true)) if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is Mesh) { it.objectReferenceValue = null; cut = true; }
            if (cut) { cs.ApplyModifiedPropertiesWithoutUndo(); log.AppendLine("meshes taken from " + c.GetType().Name + " on " + c.name); }
        }
        unit = Need(g, "Aircraft"); var so = new SerializedObject(unit); so.FindProperty("groundEquipment").arraySize = 0; foreach (var n in new[] { "scrapeSound", "turbineAirInteriorSound", "turbineAirExteriorSound" }) { var p = so.FindProperty(n); if (p != null) p.objectReferenceValue = Silence; } so.ApplyModifiedPropertiesWithoutUndo();
        if (!animal) return g;
        var model = Model(g, f.id, 0, AnimFly(f), .003f); foreach (var s in model.GetComponentsInChildren<SkinnedMeshRenderer>()) { var b = s.localBounds; b.Expand(b.size * .35f); s.localBounds = b; }
        var au = model.AddComponent<AudioSource>(); au.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(M + "Sounds/" + f.sound + ".wav"); au.loop = true; au.playOnAwake = false; au.spatialBlend = 1; au.minDistance = 18; au.maxDistance = 900; au.volume = .7f; au.dopplerLevel = .4f;
        return g;
    }
    // one skin for both sides, because the animal has its own colours
    static void Skin(ScriptableObject par, string id)
    {
        var path = M + "Definitions/Bloom_" + id + "_Skin.asset"; var skin = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path); if (skin == null) { skin = ScriptableObject.CreateInstance("LiveryData"); AssetDatabase.CreateAsset(skin, path); }
        Edit(skin, "Texture", AssetDatabase.LoadAssetAtPath<Texture2D>(M + "Textures/" + id + "_albedo.png"), "Glossiness", .4f); EditorUtility.SetDirty(skin); AssetDatabase.SaveAssets();
        var so = new SerializedObject(par); var l = so.FindProperty("liveries"); l.arraySize = 1; var e = l.GetArrayElementAtIndex(0); e.FindPropertyRelative("name").stringValue = "Natural"; e.FindPropertyRelative("faction").objectReferenceValue = null; e.FindPropertyRelative("assetReference.m_AssetGUID").stringValue = AssetDatabase.AssetPathToGUID(path); so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(par);
    }
    static void FlyerSave(Flyer f, GameObject g, Component unit, ScriptableObject par)
    {
        Skin(par, f.id);
        var def = CloneData(f.data, M + "Definitions/Bloom_" + f.id + ".asset", "jsonKey", "Bloom_" + f.id, "WorkshopTag", "", "unitName", "Bloom " + f.name, "code", f.code, "description", f.desc, "visibleRange", f.visible, "radarSize", f.radar, "length", f.len, "width", f.wid, "height", f.hgt, "value", f.value, "manpower", 0f, "armorTier", f.tier, "captureCapacity", 0, "roleIdentity.antiSurface", f.surf, "roleIdentity.antiAir", f.air, "roleIdentity.antiRadar", 0f, "aircraftParameters", par, "aircraftInfo.maxSpeed", f.maxSpeed * 3.6f, "mapIcon", Icon("Icon" + f.id));
        Edit(unit, "definition", def); var pre = Save(g, "Prefabs/Units/Bloom_" + f.id + ".prefab"); Edit(def, "unitPrefab", pre); log.AppendLine("flyer " + f.id + " ok");
    }
    static void BuildQuillback()
    {
        var f = quillback; Component unit; var g = FlyerBody(f, out unit); var rb = g.GetComponent<Rigidbody>(); var lcv = StockPrefab("LCV45").transform.Find("mgTurret/mgBarrel").gameObject;
        Edit(Need(Deep(g, "rotorhub").gameObject, "RotorShaft"), "exteriorSound", Silence, "interiorSound", Silence, "rotorStrikeSound", Silence, "volume", 0f);
        // the chin turret is the mouth
        var tu = Deep(g, "turret").gameObject; tu.transform.position = new Vector3(0, -.1f, 5.4f); var old = Deep(g, "gun").gameObject;
        var spit = new Wpn { id = "Quillback_Spit", name = "Acid spit", range = 1000, minRange = 0, vel = 180, grav = .4f, pierce = 420, blast = .5f, rate = 80, mag = 5, reload = 4, life = 8, tracer = 1, size = 4, spread = 3, surf = .55f, air = .25f, tier = 5, sound = "spit", hit = "grenadeHit", muzzle = new Vector3(0, 0, 1f) };
        var gun = MakeGun(lcv, tu.transform, unit, rb, spit); UnityEngine.Object.DestroyImmediate(old); var turret = Need(tu, "Turret"); var ts = new SerializedObject(turret); ts.FindProperty("aimSafetyWeapon").objectReferenceValue = gun; var w = ts.FindProperty("weaponStations").GetArrayElementAtIndex(0).FindPropertyRelative("Weapons"); w.arraySize = 1; w.GetArrayElementAtIndex(0).objectReferenceValue = gun; ts.ApplyModifiedPropertiesWithoutUndo();
        // quill racks on both flanks shoot straight ahead
        var quill = new Wpn { id = "Quillback_Quills", name = "Quill volley", range = 1300, minRange = 150, vel = 250, grav = .4f, pierce = 560, blast = .12f, rate = 320, mag = 10, reload = 9, life = 8, tracer = 1, size = 1.4f, spread = 7, surf = .25f, air = .4f, tier = 6, sound = "spines", muzzle = Vector3.zero };
        var racks = new List<UnityEngine.Object>(); var parts = new List<UnityEngine.Object>(); var at = new List<UnityEngine.Object>();
        foreach (var side in new[] { -1, 1 }) { var bay = Deep(g, side < 0 ? "weaponbay_L" : "weaponbay_R"); var h = new GameObject("rack" + (side < 0 ? "_L" : "_R")).transform; h.SetParent(bay, false); h.position = new Vector3(1.95f * side, 0, 4.6f); h.rotation = Quaternion.identity; racks.Add(MakeGun(lcv, h, unit, rb, quill)); parts.Add(Need(bay.gameObject, "AeroPart")); at.Add(h); }
        var empty = StockPrefab("gun_30mmHE_750_turret"); var mSpit = Mount("gun_30mmHE_750_turret", "Quillback_Spit", "Acid spit", Load("Quillback_Spit"), 5000, empty); var mQuill = Mount("gun_30mmHE_750_turret", "Quillback_Quills", "Quill volley", Load("Quillback_Quills"), 5000, empty);
        var wm = g.GetComponentsInChildren<Component>(true).First(c => c != null && c.GetType().Name == "WeaponManager"); var so = new SerializedObject(wm); var sets = so.FindProperty("hardpointSets"); sets.arraySize = 2;
        Hardpoint(sets.GetArrayElementAtIndex(0), "Mouth", mSpit, new UnityEngine.Object[] { Deep(g, "turretMount") }, new UnityEngine.Object[] { Need(Deep(g, "turretMount").gameObject, "AeroPart") }, new UnityEngine.Object[] { gun }, new UnityEngine.Object[] { turret });
        Hardpoint(sets.GetArrayElementAtIndex(1), "Quill racks", mQuill, at.ToArray(), parts.ToArray(), racks.ToArray(), null); so.ApplyModifiedPropertiesWithoutUndo();
        var par = CloneData(f.param, M + "Definitions/Bloom_Quillback_Parameters.asset", "aircraftName", "Bloom Quillback", "minimumRadarAlt", 55f, "maxSpeed", f.maxSpeed, "cruiseThrottle", f.cruise, "takeoffMusic", null); Loadout(par, mSpit, mQuill); FlyerSave(f, g, unit, par);
    }
    static ScriptableObject Load(string id) => AssetDatabase.LoadAssetAtPath<ScriptableObject>(M + "Weapons/Bloom_" + id + ".asset") ?? throw new Exception("no weapon " + id);
    static GameObject Sac(string name)
    {
        var m = (GameObject)UnityEngine.Object.Instantiate(Fbx("AcidSac")); m.name = name; Kill(m, "Animator"); NoLod(m); foreach (var r in m.GetComponentsInChildren<Renderer>()) r.sharedMaterials = new[] { Mat("AcidSac", 3f) }; return m;
    }
    static void BuildSkate()
    {
        // the falling sac: a stock 500 kg bomb with its own body
        var b = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("bomb500")); b.name = "Bloom_AcidSac"; b.transform.position = Vector3.zero; Kill(b, "MeshRenderer", "MeshFilter"); var s = Sac("sac"); s.transform.SetParent(b.transform, false); var info = CloneData("info_blastFrag500", M + "Weapons/Bloom_AcidSac_Info.asset", "weaponName", "Acid sac", "shortName", "ACID SAC", "description", "A sac of acid that bursts where it lands.", "costPerRound", 0f, "targetRequirements.maxSpeed", 30f);
        // the 500 kg bomb's own effects carry a shockwave that wrecks every vehicle near them, whatever the yield says
        var mis = Need(b, "Missile"); Edit(mis, "blastYield", 45f, "pierceDamage", 300f, "warhead.airEffect", StockPrefab("explosion_100kg"), "warhead.armorEffect", StockPrefab("explosion_100kg"), "warhead.terrainEffect", StockPrefab("explosion_100kg_dusty"), "warhead.waterSurfaceEffect", StockPrefab("WaterSurfaceExplosion_100kg"), "warhead.underwaterEffect", StockPrefab("WaterSurfaceExplosion_100kg"), "info", info); var bd = CloneData("Bomb500", M + "Definitions/Bloom_AcidSac.asset", "jsonKey", "Bloom_AcidSac", "unitName", "Bloom Acid Sac", "code", "SAC", "description", "A sac of acid dropped by a Great Skate."); Edit(mis, "definition", bd); var bp = Save(b, "Prefabs/Units/Bloom_AcidSac.prefab"); Edit(bd, "unitPrefab", bp); Edit(info, "weaponPrefab", bp);
        // the same sac while it still hangs under the belly
        var hang = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("bomb_500_internal")); hang.name = "Bloom_AcidSac_hung"; var one = hang.transform.Find("bomb_500"); one.localPosition = Vector3.zero; one.GetComponent<MeshFilter>().sharedMesh = null; var hs = Sac("sac"); hs.transform.SetParent(one, false); var lg = one.GetComponent<LODGroup>(); if (lg != null) UnityEngine.Object.DestroyImmediate(lg); Edit(Need(one.gameObject, "MountedMissile"), "info", info, "railLength", 1f, "deploySound", AssetDatabase.LoadAssetAtPath<AudioClip>(M + "Sounds/lob.wav")); var hp = Save(hang, "Prefabs/Units/Bloom_AcidSac_hung.prefab");
        var f = skate; Component unit; var g = FlyerBody(f, out unit); var sacs = Mount("bomb_500_internal", "AcidSacs", "Acid sacs", info, 1, hp); Edit(sacs, "missileBay", false);
        var body = Need(Deep(g, "fuselage_R").gameObject, "AeroPart"); var wm = g.GetComponentsInChildren<Component>(true).First(c => c != null && c.GetType().Name == "WeaponManager"); var so = new SerializedObject(wm); var sets = so.FindProperty("hardpointSets"); sets.arraySize = 1;
        var pts = new[] { new Vector3(-.95f, -2.1f, 2.6f), new Vector3(.95f, -2.1f, 2.6f), new Vector3(-1.15f, -2.1f, .3f), new Vector3(1.15f, -2.1f, .3f), new Vector3(-1f, -2.1f, -2f), new Vector3(1f, -2.1f, -2f) }; var at = new List<UnityEngine.Object>();
        foreach (var p in pts) { var h = new GameObject("sac" + at.Count).transform; h.SetParent(((Component)body).transform, false); h.position = p; h.rotation = Quaternion.identity; at.Add(h); }
        Hardpoint(sets.GetArrayElementAtIndex(0), "Acid sacs", sacs, at.ToArray(), at.Select(x => (UnityEngine.Object)body).ToArray(), null, null); so.ApplyModifiedPropertiesWithoutUndo();
        var par = CloneData(f.param, M + "Definitions/Bloom_GreatSkate_Parameters.asset", "aircraftName", "Bloom Great Skate", "aircraftGLimit", 2.5f, "turningRadius", 2500f, "maxSpeed", f.maxSpeed, "cruiseThrottle", f.cruise, "takeoffMusic", null); Loadout(par, sacs); FlyerSave(f, g, unit, par);
    }
    [MenuItem("The Bloom/8 Build flyers")]
    public static string Flyers() { log.Clear(); BuildQuillback(); BuildSkate(); AssetDatabase.SaveAssets(); return log.ToString(); }

    // ---------- carriers: unseen units that stand for a whole pack or flock, so that radar, missiles and the map have something to hold on to. Swarm code moves them
    [MenuItem("The Bloom/A Build carriers")]
    public static string Carriers()
    {
        log.Clear();
        var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("Truck2-L")); g.name = "Bloom_PackCarrier"; g.transform.position = Vector3.zero; g.transform.rotation = Quaternion.identity;
        foreach (var x in g.GetComponentsInChildren<MeshRenderer>(true)) UnityEngine.Object.DestroyImmediate(x); foreach (var x in g.GetComponentsInChildren<MeshFilter>(true)) UnityEngine.Object.DestroyImmediate(x); foreach (var x in g.GetComponentsInChildren<LODGroup>(true)) UnityEngine.Object.DestroyImmediate(x); foreach (var x in g.GetComponentsInChildren<AudioSource>(true)) x.clip = null;
        var unit = Need(g, "GroundVehicle"); Edit(unit, "wreckage", null, "engineIdleSound", null, "engineDriveSound", null); Size(Need(g, "UnitPart"), "damageEffects", 0);
        var def = CloneData("Truck2-L", M + "Definitions/Bloom_PackCarrier.asset", "jsonKey", "Bloom_PackCarrier", "unitName", "Bloom Pack", "code", "PACK", "description", "A pack of Bloom animals.", "isEventContent", true, "ShowInEncyclopedia", false, "manpower", 0f, "captureCapacity", 0, "CanSlingLoad", false, "IsObstacle", false);
        Edit(unit, "definition", def); var pre = Save(g, "Prefabs/Units/Bloom_PackCarrier.prefab"); Edit(def, "unitPrefab", pre); log.AppendLine("pack carrier ok");

        var f = new Flyer { id = "FlockCarrier", donor = "COIN", pierceArmor = 0, pierceTol = 100, blastArmor = 0, blastTol = 100, over = 100 }; Component air; g = FlyerBody(f, out air, false);
        var wm = g.GetComponentsInChildren<Component>(true).First(c => c != null && c.GetType().Name == "WeaponManager"); Size(wm, "hardpointSets", 0);
        var par = CloneData("COINParameters", M + "Definitions/Bloom_FlockCarrier_Parameters.asset", "aircraftName", "Bloom Flock", "takeoffMusic", null); Loadout(par); Skin(par, "GreatSkate");
        var ad = CloneData("CI-22", M + "Definitions/Bloom_FlockCarrier.asset", "jsonKey", "Bloom_FlockCarrier", "WorkshopTag", "", "unitName", "Bloom Flock", "code", "FLCK", "description", "A flock of Skates.", "isEventContent", true, "ShowInEncyclopedia", false, "manpower", 0f, "captureCapacity", 0, "aircraftParameters", par, "mapIcon", Icon("IconGreatSkate"));
        Edit(air, "definition", ad); pre = Save(g, "Prefabs/Units/Bloom_FlockCarrier.prefab"); Edit(ad, "unitPrefab", pre); log.AppendLine("flock carrier ok"); AssetDatabase.SaveAssets(); return log.ToString();
    }

    // ---------- loose rocks and corals to dress a mission with; they belong to nobody
    [MenuItem("The Bloom/9 Build scenery")]
    public static string Scatter()
    {
        log.Clear(); var kinds = new Dictionary<string, string> { { "RockSlab", "Rock Slab" }, { "RockTooth", "Rock Tooth" }, { "RockPile", "Rock Pile" }, { "BrainCoral", "Brain Coral" }, { "StagCoral", "Stag Coral" }, { "TableCoral", "Table Coral" }, { "TubeSponge", "Tube Sponge" }, { "SmallFan", "Small Fan" }, { "EggNest", "Egg Nest" }, { "WormTubes", "Worm Tubes" }, { "CoralSpike", "Coral Spike" }, { "Whips", "Sea Whips" } };
        foreach (var k in kinds)
        {
            var g = (GameObject)UnityEngine.Object.Instantiate(StockPrefab("ConcreteBarrier1")); g.name = "Bloom_" + k.Key; g.transform.position = Vector3.zero; Strip(g, new Transform[0]); Kill(g, "MeshRenderer", "MeshFilter", "BoxCollider", "TerrainHeightMapBlocker");
            var m = Place(g.transform, "BloomScatter", "BloomReefB"); foreach (var r in m.GetComponentsInChildren<Renderer>().ToArray()) if (r.name != k.Key && r.name != k.Key + "_LOD1") UnityEngine.Object.DestroyImmediate(r.gameObject);
            var rr = m.GetComponentsInChildren<Renderer>(); var body = rr.First(r => r.name == k.Key); var mid = body.bounds.center; m.transform.position -= new Vector3(mid.x, 0, mid.z); var size = body.bounds.size; RootCollider(g, body, k.Key + "_collider"); Lods(g, rr, .06f, .006f);
            var part = Need(g, "UnitPart"); Size(part, "damageEffects", 0); Edit(part, "armorProperties.pierceArmor", k.Key.StartsWith("Rock") ? 300f : 20f, "armorProperties.pierceTolerance", k.Key.StartsWith("Rock") ? 400f : 60f, "armorProperties.blastTolerance", k.Key.StartsWith("Rock") ? 12f : 3f); var unit = Need(g, "Scenery"); Edit(unit, "destroyedPrefab", null);
            var def = CloneData("ConcreteBarrier1", M + "Definitions/Bloom_" + k.Key + ".asset", "jsonKey", "Bloom_" + k.Key, "unitName", "Bloom " + k.Value, "description", "Part of a Bloom reef.", "length", size.z, "width", size.x, "height", size.y); Edit(unit, "definition", def); var pre = Save(g, "Prefabs/Buildings/Bloom_" + k.Key + ".prefab"); Edit(def, "unitPrefab", pre); log.AppendLine(k.Key + " " + size.ToString("F1"));
        }
        AssetDatabase.SaveAssets(); return log.ToString();
    }
}
