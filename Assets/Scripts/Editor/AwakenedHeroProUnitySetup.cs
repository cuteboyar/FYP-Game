#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// Auto-configures AwakenedHero_Pro.fbx as Unity Humanoid Avatar (Mixamo-compatible) and its 2K PBR textures,
/// builds URP Lit materials (M_Hero_Skin, M_Hero_Eyes, M_Hero_Hair, M_Hero_Outfit), and adds 1-click menu
/// commands to build a ready-to-play ThirdPersonController prefab or swap PlayerArmature in the active scene!
/// </summary>
public class AwakenedHeroProPostprocessor : AssetPostprocessor
{
    private const string RootFolder = "Assets/Models/Characters/AwakenedHero_Pro";

    private void OnPreprocessTexture()
    {
        string path = assetPath.Replace("\\", "/");
        if (!path.StartsWith(RootFolder + "/Textures/"))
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
        if (path != RootFolder + "/AwakenedHero_Pro.fbx")
            return;

        var importer = (ModelImporter)assetImporter;
        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.importAnimation = false;
        importer.meshOptimizationFlags = MeshOptimizationFlags.Everything;
    }
}

public static class AwakenedHeroProUnitySetup
{
    private const string RootFolder = "Assets/Models/Characters/AwakenedHero_Pro";
    private const string FbxPath = RootFolder + "/AwakenedHero_Pro.fbx";
    private const string PrefabPath = RootFolder + "/AwakenedHero_Pro_PlayerArmature.prefab";
    private const string StarterPlayerPrefabPath = "Assets/StarterAssets/ThirdPersonController/Prefabs/PlayerArmature.prefab";
    private const string StarterAnimControllerPath = "Assets/StarterAssets/ThirdPersonController/Character/Animations/StarterAssetsThirdPerson.controller";

    [MenuItem("The Awakened/Characters/Setup Awakened Hero Pro (URP Materials & Prefab)")]
    public static void SetupMaterialsAndPrefab()
    {
        var mSkin = BuildURPMaterial("M_Hero_Skin", "Hero_Skin_BaseColor.png", "Hero_Skin_Normal.png", null, null, 0.0f, 0.45f, 0.65f);
        var mEyes = BuildURPMaterial("M_Hero_Eyes", "Hero_Eye_BaseColor.png", "Hero_Eye_Normal.png", null, null, 0.0f, 0.92f, 0.5f, new Color(0.62f, 0.58f, 0.56f, 1f));
        var mHair = BuildURPMaterial("M_Hero_Hair", null, "Hero_Hair_Normal.png", null, null, 0.05f, 0.62f, 0.72f, new Color(0.05f, 0.055f, 0.068f, 1f));
        var mOutfit = BuildURPMaterial("M_Hero_Outfit", "Hero_Outfit_BaseColor.png", "Hero_Outfit_Normal.png", "Hero_Outfit_MetallicSmoothness.png", "Hero_Outfit_AO.png", 1.0f, 1.0f, 1.0f);

        var importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
        if (importer != null)
        {
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "M_Hero_Skin"), mSkin);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "M_Hero_Eyes"), mEyes);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "M_Hero_Hair"), mHair);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "M_Hero_Outfit"), mOutfit);
            importer.SaveAndReimport();
        }

        GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        GameObject starterPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(StarterPlayerPrefabPath);
        if (fbxAsset != null && starterPrefab != null)
        {
            Avatar av = LoadAvatarFromFbx(FbxPath);
            GameObject temp = (GameObject)PrefabUtility.InstantiatePrefab(starterPrefab);
            PrefabUtility.UnpackPrefabInstance(temp, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            temp.name = "AwakenedHero_Pro_PlayerArmature";
            ReplacePlayerGeometry(temp, fbxAsset, av, mSkin, mEyes, mHair, mOutfit);
            PrefabUtility.SaveAsPrefabAsset(temp, PrefabPath);
            Object.DestroyImmediate(temp);
            Debug.Log($"[The Awakened] Ready-to-play Mixamo/Humanoid prefab created: {PrefabPath}");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    [MenuItem("The Awakened/Characters/Load Awakened Hero Pro Into Scene PlayerArmature")]
    public static void LoadIntoCurrentScene()
    {
        SetupMaterialsAndPrefab();

        // Prefer extracted materials inside Textures/ if present, else root folder
        Material FindMat(string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>($"{RootFolder}/Textures/{name}.mat");
            if (m == null) m = AssetDatabase.LoadAssetAtPath<Material>($"{RootFolder}/{name}.mat");
            return m;
        }
        var mSkin = FindMat("M_Hero_Skin");
        var mEyes = FindMat("M_Hero_Eyes");
        var mHair = FindMat("M_Hero_Hair");
        var mOutfit = FindMat("M_Hero_Outfit");
        GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        Avatar av = LoadAvatarFromFbx(FbxPath);

#if UNITY_2023_1_OR_NEWER
        var tpc = Object.FindFirstObjectByType<StarterAssets.ThirdPersonController>();
#else
        var tpc = Object.FindObjectOfType<StarterAssets.ThirdPersonController>();
#endif
        if (tpc == null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab != null)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                Undo.RegisterCreatedObjectUndo(inst, "Spawn Awakened Hero Pro");
                Selection.activeGameObject = inst;
            }
            return;
        }

        GameObject root = tpc.gameObject;
        if (PrefabUtility.IsPartOfPrefabInstance(root))
        {
            GameObject outermostRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(root);
            if (outermostRoot != null)
                PrefabUtility.UnpackPrefabInstance(outermostRoot, PrefabUnpackMode.Completely, InteractionMode.UserAction);
        }

        Undo.RegisterFullObjectHierarchyUndo(root, "Load Awakened Hero Pro Into PlayerArmature");
        ReplacePlayerGeometry(root, fbxAsset, av, mSkin, mEyes, mHair, mOutfit);
        Selection.activeGameObject = root;
        EditorUtility.SetDirty(root);
        Debug.Log("[The Awakened] Loaded AwakenedHero_Pro into scene PlayerArmature! Press Play to test.");
    }

    private static void ReplacePlayerGeometry(GameObject playerRoot, GameObject fbxAsset, Avatar avatar,
        Material mSkin, Material mEyes, Material mHair, Material mOutfit)
    {
        for (int i = playerRoot.transform.childCount - 1; i >= 0; i--)
        {
            Transform child = playerRoot.transform.GetChild(i);
            if (child.name == "PlayerCameraRoot") continue;
            Object.DestroyImmediate(child.gameObject);
        }

        GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
        if (PrefabUtility.IsPartOfPrefabInstance(inst))
        {
            GameObject instRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(inst);
            if (instRoot != null)
                PrefabUtility.UnpackPrefabInstance(instRoot, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        }

        // Preserve each FBX child's exact localPosition/localRotation/localScale (e.g., -90 deg X & 100 scale)
        // because AwakenedHero_ProAvatar stores these exact local transforms in its skeleton definition!
        // Resetting localRotation or localScale breaks Unity Humanoid Avatar bone binding and shrinks the rig 100x.
        for (int i = inst.transform.childCount - 1; i >= 0; i--)
        {
            Transform c = inst.transform.GetChild(i);
            c.SetParent(playerRoot.transform, false);
        }
        Object.DestroyImmediate(inst);

        int smrCount = 0;
        int validBoneSmrCount = 0;
        foreach (var smr in playerRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            smrCount++;
            if (smr.rootBone != null && smr.bones != null && smr.bones.Length > 0)
                validBoneSmrCount++;

            string n = smr.gameObject.name;
            if (n.Contains("Body")) smr.sharedMaterial = mSkin;
            else if (n.Contains("Eyes")) smr.sharedMaterial = mEyes;
            else if (n.Contains("Hair") || n.Contains("Eyebrow")) smr.sharedMaterial = mHair;
            else smr.sharedMaterial = mOutfit;
        }

        // Remove any stray child Animator components so ONLY the root PlayerArmature Animator drives the rig!
        foreach (var childAnim in playerRoot.GetComponentsInChildren<Animator>(true))
        {
            if (childAnim.gameObject != playerRoot)
                Object.DestroyImmediate(childAnim);
        }

        var animator = playerRoot.GetComponent<Animator>();
        if (animator == null)
            animator = playerRoot.AddComponent<Animator>();

        var starterController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(StarterAnimControllerPath);
        if (starterController != null)
            animator.runtimeAnimatorController = starterController;

        if (avatar != null)
            animator.avatar = avatar;

        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.Rebind();
        animator.Update(0f);

        Transform rig = playerRoot.transform.Find("AwakenedHero_Rig");
        Debug.Log(
            $"[The Awakened] Bound '{playerRoot.name}': " +
            $"Avatar={(animator.avatar != null ? animator.avatar.name : "NULL")} " +
            $"(valid={animator.avatar != null && animator.avatar.isValid}, human={animator.avatar != null && animator.avatar.isHuman}), " +
            $"Controller={(animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.name : "NULL")}, " +
            $"RigDirectChild={(rig != null)}, RigLocalScale={(rig != null ? rig.localScale.ToString() : "N/A")}, " +
            $"SkinnedMeshes={validBoneSmrCount}/{smrCount} bound."
        );
    }

    private static Avatar LoadAvatarFromFbx(string fbxPath)
    {
        foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            if (obj is Avatar av) return av;
        return null;
    }

    private static Material BuildURPMaterial(string matName, string albedoFile, string normalFile, string metSmoothFile,
        string aoFile, float metallic, float smoothness, float bumpScale, Color? tint = null)
    {
        string matPath = $"{RootFolder}/{matName}.mat";
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, matPath);
        }
        else
        {
            mat.shader = shader;
        }

        mat.SetColor("_BaseColor", tint ?? Color.white);
        mat.SetFloat("_Metallic", metallic);
        mat.SetFloat("_Smoothness", smoothness);

        if (!string.IsNullOrEmpty(albedoFile))
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{RootFolder}/Textures/{albedoFile}");
            if (tex != null) { mat.SetTexture("_BaseMap", tex); mat.SetTexture("_MainTex", tex); }
        }
        if (!string.IsNullOrEmpty(metSmoothFile))
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{RootFolder}/Textures/{metSmoothFile}");
            if (tex != null) { mat.SetTexture("_MetallicGlossMap", tex); mat.EnableKeyword("_METALLICSPECGLOSSMAP"); }
        }
        if (!string.IsNullOrEmpty(normalFile))
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{RootFolder}/Textures/{normalFile}");
            if (tex != null) { mat.SetTexture("_BumpMap", tex); mat.SetFloat("_BumpScale", bumpScale); mat.EnableKeyword("_NORMALMAP"); }
        }
        if (!string.IsNullOrEmpty(aoFile))
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{RootFolder}/Textures/{aoFile}");
            if (tex != null) { mat.SetTexture("_OcclusionMap", tex); mat.SetFloat("_OcclusionStrength", 0.85f); }
        }

        EditorUtility.SetDirty(mat);
        return mat;
    }
}
#endif
