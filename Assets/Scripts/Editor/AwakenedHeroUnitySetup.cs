#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Automatically configures AwakenedHero textures (Normal/Linear) and FBX Humanoid rig on import,
/// builds the URP Lit M_AwakenedHero material, and provides a 1-click menu command to replace
/// StarterAssets PlayerArmature's robot geometry with AwakenedHero in the active scene + prefab.
/// </summary>
public class AwakenedHeroAssetPostprocessor : AssetPostprocessor
{
    private const string HeroFolder = "Assets/Models/Characters/AwakenedHero";

    private void OnPreprocessTexture()
    {
        string path = assetPath.Replace("\\", "/");
        if (!path.StartsWith(HeroFolder + "/Textures/"))
            return;

        var importer = (TextureImporter)assetImporter;
        importer.maxTextureSize = 2048;

        if (path.EndsWith("_Normal.png"))
        {
            importer.textureType = TextureImporterType.NormalMap;
        }
        else if (path.EndsWith("_MetallicSmoothness.png") || path.EndsWith("_Metallic.png") ||
                 path.EndsWith("_Roughness.png") || path.EndsWith("_AO.png"))
        {
            importer.sRGBTexture = false;
        }
    }

    private void OnPreprocessModel()
    {
        string path = assetPath.Replace("\\", "/");
        if (path != HeroFolder + "/AwakenedHero.fbx")
            return;

        var importer = (ModelImporter)assetImporter;
        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.importAnimation = false;
        importer.meshOptimizationFlags = MeshOptimizationFlags.Everything;
    }
}

public static class AwakenedHeroUnitySetup
{
    private const string HeroFolder = "Assets/Models/Characters/AwakenedHero";
    private const string HeroFbxPath = HeroFolder + "/AwakenedHero.fbx";
    private const string HeroMatPath = HeroFolder + "/M_AwakenedHero.mat";
    private const string HeroPrefabPath = HeroFolder + "/AwakenedHero_PlayerArmature.prefab";
    private const string StarterPlayerPrefabPath = "Assets/StarterAssets/ThirdPersonController/Prefabs/PlayerArmature.prefab";

    [MenuItem("The Awakened/Characters/1. Build Awakened Hero URP Material & Prefab")]
    public static void BuildMaterialAndPrefab()
    {
        Material mat = CreateOrUpdateURPMaterial();
        if (mat == null) return;

        GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(HeroFbxPath);
        if (fbxAsset == null)
        {
            EditorUtility.DisplayDialog("Awakened Hero Missing", $"Could not find {HeroFbxPath}. Wait for Unity to finish importing.", "OK");
            return;
        }

        // Ensure FBX is imported as Humanoid and remap material cleanly
        var importer = AssetImporter.GetAtPath(HeroFbxPath) as ModelImporter;
        if (importer != null)
        {
            bool changed = false;
            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                changed = true;
            }
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "M_AwakenedHero"), mat);
            if (changed)
                importer.SaveAndReimport();
            else
                importer.SaveAndReimport();
        }

        Avatar heroAvatar = LoadAvatarFromFbx(HeroFbxPath);

        // Build ready-to-drop AwakenedHero_PlayerArmature.prefab cloned from StarterAssets PlayerArmature
        GameObject starterPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(StarterPlayerPrefabPath);
        if (starterPrefab != null)
        {
            GameObject tempRoot = (GameObject)PrefabUtility.InstantiatePrefab(starterPrefab);
            PrefabUtility.UnpackPrefabInstance(tempRoot, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            tempRoot.name = "AwakenedHero_PlayerArmature";

            ReplaceGeometryOnPlayerArmature(tempRoot, fbxAsset, mat, heroAvatar);

            PrefabUtility.SaveAsPrefabAsset(tempRoot, HeroPrefabPath);
            Object.DestroyImmediate(tempRoot);
            Debug.Log($"[The Awakened] Created ready-to-play prefab: {HeroPrefabPath}");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<GameObject>(HeroPrefabPath));
    }

    [MenuItem("The Awakened/Characters/2. Replace PlayerArmature In Current Scene")]
    public static void ReplacePlayerArmatureInScene()
    {
        Material mat = CreateOrUpdateURPMaterial();
        GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(HeroFbxPath);
        if (mat == null || fbxAsset == null)
        {
            Debug.LogError("[The Awakened] AwakenedHero.fbx or textures not found yet. Reimport Assets first.");
            return;
        }

        // Ensure FBX Humanoid import + material remap
        BuildMaterialAndPrefab();
        Avatar heroAvatar = LoadAvatarFromFbx(HeroFbxPath);

        // Find PlayerArmature / ThirdPersonController in current scene
        StarterAssets.ThirdPersonController tpc = null;
#if UNITY_2023_1_OR_NEWER
        tpc = Object.FindFirstObjectByType<StarterAssets.ThirdPersonController>();
#else
        tpc = Object.FindObjectOfType<StarterAssets.ThirdPersonController>();
#endif

        if (tpc == null)
        {
            // Spawn our prebuilt AwakenedHero_PlayerArmature prefab directly into the scene!
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HeroPrefabPath);
            if (prefab != null)
            {
                GameObject spawned = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                Undo.RegisterCreatedObjectUndo(spawned, "Spawn Awakened Hero PlayerArmature");
                Selection.activeGameObject = spawned;
                Debug.Log("[The Awakened] No PlayerArmature found in scene — spawned AwakenedHero_PlayerArmature!");
            }
            return;
        }

        GameObject playerRoot = tpc.gameObject;
        if (PrefabUtility.IsPartOfPrefabInstance(playerRoot))
        {
            PrefabUtility.UnpackPrefabInstance(playerRoot, PrefabUnpackMode.Completely, InteractionMode.UserAction);
        }

        Undo.RegisterFullObjectHierarchyUndo(playerRoot, "Replace PlayerArmature Geometry With Awakened Hero");
        ReplaceGeometryOnPlayerArmature(playerRoot, fbxAsset, mat, heroAvatar);
        Selection.activeGameObject = playerRoot;
        EditorUtility.SetDirty(playerRoot);

        Debug.Log("[The Awakened] Replaced PlayerArmature robot geometry with Awakened Hero! Press Play to test.");
    }

    private static void ReplaceGeometryOnPlayerArmature(GameObject playerRoot, GameObject heroFbx, Material heroMat, Avatar heroAvatar)
    {
        // Remove old robot Geometry and Skeleton children while preserving PlayerCameraRoot & all components!
        for (int i = playerRoot.transform.childCount - 1; i >= 0; i--)
        {
            Transform child = playerRoot.transform.GetChild(i);
            string n = child.name;
            if (n == "Geometry" || n == "Skeleton" || n == "AwakenedHero_Model" || n.Contains("Armature_Mesh"))
            {
                Object.DestroyImmediate(child.gameObject);
            }
        }

        // Instantiate AwakenedHero.fbx cleanly as child of playerRoot (unpack its children so Animator drives Skeleton directly!)
        GameObject heroInst = (GameObject)PrefabUtility.InstantiatePrefab(heroFbx);
        PrefabUtility.UnpackPrefabInstance(heroInst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

        // Move Skeleton and AwakenedHero_Mesh directly under playerRoot (exact StarterAssets hierarchy!)
        for (int i = heroInst.transform.childCount - 1; i >= 0; i--)
        {
            Transform c = heroInst.transform.GetChild(i);
            c.SetParent(playerRoot.transform, false);
            c.localPosition = Vector3.zero;
            c.localRotation = Quaternion.identity;
            c.localScale = Vector3.one;
        }
        Object.DestroyImmediate(heroInst);

        // Assign M_AwakenedHero to all SkinnedMeshRenderers
        foreach (var smr in playerRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            smr.sharedMaterial = heroMat;
            smr.updateWhenOffscreen = false;
        }

        // Bind Humanoid Avatar on root Animator (preserves StarterAssetsThirdPerson AnimatorController!)
        var animator = playerRoot.GetComponent<Animator>();
        if (animator != null && heroAvatar != null)
        {
            animator.avatar = heroAvatar;
            animator.Rebind();
        }
    }

    private static Avatar LoadAvatarFromFbx(string fbxPath)
    {
        foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
        {
            if (obj is Avatar av)
                return av;
        }
        return null;
    }

    private static Material CreateOrUpdateURPMaterial()
    {
        Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(HeroFolder + "/Textures/AwakenedHero_BaseColor.png");
        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(HeroFolder + "/Textures/AwakenedHero_Normal.png");
        Texture2D metSmooth = AssetDatabase.LoadAssetAtPath<Texture2D>(HeroFolder + "/Textures/AwakenedHero_MetallicSmoothness.png");
        Texture2D ao = AssetDatabase.LoadAssetAtPath<Texture2D>(HeroFolder + "/Textures/AwakenedHero_AO.png");

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(HeroMatPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, HeroMatPath);
        }
        else
        {
            mat.shader = shader;
        }

        mat.SetColor("_BaseColor", Color.white);
        if (albedo != null)
        {
            mat.SetTexture("_BaseMap", albedo);
            mat.SetTexture("_MainTex", albedo);
        }
        if (metSmooth != null)
        {
            mat.SetTexture("_MetallicGlossMap", metSmooth);
            mat.SetFloat("_Metallic", 1.0f);
            mat.SetFloat("_Smoothness", 1.0f);
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
        }
        if (normal != null)
        {
            mat.SetTexture("_BumpMap", normal);
            mat.SetFloat("_BumpScale", 1.0f);
            mat.EnableKeyword("_NORMALMAP");
        }
        if (ao != null)
        {
            mat.SetTexture("_OcclusionMap", ao);
            mat.SetFloat("_OcclusionStrength", 0.85f);
        }

        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
        return mat;
    }
}
#endif
