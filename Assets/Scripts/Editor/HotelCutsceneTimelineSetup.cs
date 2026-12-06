#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/// <summary>
/// Automatically places the full persistent, editable Cutscene_HotelGuild hierarchy
/// right inside Enviroment 1.unity in Edit Mode (and provides a 1-click menu item
/// under Tools -> The Awakened -> Setup Hotel Cutscene Hierarchy in Scene).
///
/// Everything lives permanently in your Hierarchy so you can move any Camera, drag any
/// Waypoint, swap the Waiter Tray / Meal props, or edit Dialogue Lines & Voice Clips
/// visually in Edit Mode!
/// </summary>
[InitializeOnLoad]
public static class HotelCutsceneTimelineSetup
{
    static HotelCutsceneTimelineSetup()
    {
        EditorApplication.delayCall += AutoEnsureEditableHierarchyInOpenScene;
    }

    private static void AutoEnsureEditableHierarchyInOpenScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        var activeScene = EditorSceneManager.GetActiveScene();
        if (!activeScene.IsValid() || !activeScene.isLoaded)
            return;

        // Only auto-populate in the city scene containing the Hotel / Restaurant
        if (GameObject.Find("Bld_Tall_A_Interior_A") == null && GameObject.Find("TallA_F1_SitTalk_A") == null)
            return;

        // Already present in Edit Mode hierarchy -> respect user's customizations!
        var existing = Object.FindFirstObjectByType<HotelGuildCutsceneController>();
        if (existing != null)
            return;

        BuildEditableHotelTimelineInScene();
    }

    [MenuItem("Tools/The Awakened/Setup or Reset Hotel Cutscene Hierarchy in Scene")]
    public static void BuildEditableHotelTimelineInScene()
    {
        const string folder = "Assets/Timelines";
        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);

        const string assetPath = folder + "/TL_HotelGuildCutscene.playable";
        var timeline = AssetDatabase.LoadAssetAtPath<TimelineAsset>(assetPath);
        if (timeline == null)
        {
            timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, assetPath);
        }

        var existingTracks = new List<TrackAsset>(timeline.GetRootTracks());
        foreach (var track in existingTracks)
            timeline.DeleteTrack(track);

        // Locate real Hotel & Flat 1 NPCs in active scene
        GameObject hotelGo  = GameObject.Find("Bld_Tall_A_Interior_A");
        GameObject g1Go     = GameObject.Find("TallA_F1_SitTalk_A");
        GameObject g2Go     = GameObject.Find("TallA_F1_SitTalk_B");
        GameObject walkerGo = GameObject.Find("TallA_F1_IdleWalker");

        Vector3 g1Pos = g1Go != null ? g1Go.transform.position : new Vector3(-1.832f, 20.32f, -183.922f);
        Vector3 g2Pos = g2Go != null ? g2Go.transform.position : new Vector3(-1.132f, 20.487f, -181.800f);
        Vector3 tableMid = (g1Pos + g2Pos) * 0.5f;
        float floorY = walkerGo != null ? walkerGo.transform.position.y : (Mathf.Min(g1Pos.y, g2Pos.y) - 0.14f);

        Vector3 tableAxis = g2Pos - g1Pos;
        tableAxis.y = 0f;
        tableAxis = tableAxis.sqrMagnitude > 0.01f ? tableAxis.normalized : Vector3.forward;

        Vector3 openHint = walkerGo != null ? walkerGo.transform.position : new Vector3(-4.42f, 20.19f, -185.10f);
        Vector3 perpA = Vector3.Cross(Vector3.up, tableAxis).normalized;
        Vector3 openDir = Vector3.Dot(perpA, openHint - tableMid) >= 0f ? perpA : -perpA;

        // Detect real table clearance & top surface height
        float tableTopY = floorY + 0.78f;
        float clearR = 1.95f;
        Collider[] cols = Physics.OverlapSphere(tableMid, 2.2f);
        float maxEdge = 0f;
        foreach (var col in cols)
        {
            if (col == null) continue;
            string n = col.name.ToLowerInvariant();
            string pn = col.transform.parent != null ? col.transform.parent.name.ToLowerInvariant() : "";
            if (n.Contains("table") || pn.Contains("table"))
            {
                Bounds b = col.bounds;
                if (b.max.y > floorY + 0.45f && b.max.y < floorY + 1.35f)
                {
                    tableTopY = b.max.y;
                    float ext = Mathf.Abs(b.extents.x * openDir.x) + Mathf.Abs(b.extents.z * openDir.z);
                    Vector3 off = b.center - tableMid; off.y = 0f;
                    float edge = Vector3.Dot(off, openDir) + ext;
                    if (edge > maxEdge) maxEdge = edge;
                }
            }
        }
        if (maxEdge > 0.1f)
            clearR = Mathf.Clamp(maxEdge + 0.65f, 1.85f, 2.40f);

        // Find Hotel entrance door closest to Player spawn
        Vector3 doorPos = new Vector3(-4.1f, 19.7f, -186.8f);
        if (hotelGo != null)
        {
            Transform bestDoor = null;
            float bestScore = float.MaxValue;
            Vector3 refSpawn = new Vector3(-45.34f, 8.5f, -212.6f);
            foreach (var tr in hotelGo.GetComponentsInChildren<Transform>(true))
            {
                if (tr.name.Contains("Door_A") || tr.name.Contains("Door_B"))
                {
                    float score = Vector3.Distance(tr.position, refSpawn) + Mathf.Abs(tr.position.y - 20.0f) * 8f;
                    if (score < bestScore) { bestScore = score; bestDoor = tr; }
                }
            }
            if (bestDoor != null)
            {
                doorPos = bestDoor.position;
                if (Physics.Raycast(doorPos + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 5f))
                    doorPos.y = hit.point.y;
            }
        }

        // Remove any previous Cutscene_HotelGuild so rebuild is clean
        GameObject existingRoot = GameObject.Find("Cutscene_HotelGuild");
        if (existingRoot != null)
            Undo.DestroyObjectImmediate(existingRoot);

        GameObject root = new GameObject("Cutscene_HotelGuild");
        Undo.RegisterCreatedObjectUndo(root, "Create Editable Hotel Cutscene Hierarchy");

        var director = root.AddComponent<PlayableDirector>();
        director.playableAsset = timeline;
        director.playOnAwake = false;

        var controller = root.AddComponent<HotelGuildCutsceneController>();
        controller.hotelObjectName = "Bld_Tall_A_Interior_A";
        controller.guildMember1Name = "TallA_F1_SitTalk_A";
        controller.guildMember2Name = "TallA_F1_SitTalk_B";
        controller.useSceneCamerasAsPlaced = true;

        // ----------------------------------------------------------------------
        // 1. WAYPOINTS FOLDER (ALL DRAGGABLE IN SCENE VIEW!)
        // ----------------------------------------------------------------------
        GameObject wpFolder = new GameObject("Waypoints");
        wpFolder.transform.SetParent(root.transform, false);

        Vector3 startPos  = new Vector3(tableMid.x, floorY, tableMid.z) + openDir * (clearR + 1.45f) - tableAxis * 0.45f;
        Vector3 servePos  = new Vector3(tableMid.x, floorY, tableMid.z) + openDir * clearR + tableAxis * 0.05f;
        Vector3 listenPos = new Vector3(tableMid.x, floorY, tableMid.z) + openDir * (clearR + 0.70f) - tableAxis * 0.15f;
        Vector3 askPos    = new Vector3(tableMid.x, floorY, tableMid.z) + openDir * (clearR + 0.10f) + tableAxis * 0.05f;
        Vector3 endPos    = new Vector3(tableMid.x, floorY, tableMid.z) + openDir * (clearR + 0.45f) - tableAxis * 0.10f;
        Vector3 mealPos   = new Vector3(tableMid.x, tableTopY + 0.01f, tableMid.z) + openDir * 0.12f;

        controller.hotelEntrancePoint = CreateWaypoint(wpFolder.transform, "Hotel_Entrance_Trigger", doorPos);
        controller.heroStartPoint     = CreateWaypoint(wpFolder.transform, "Hero_StartPoint",        startPos);
        controller.heroServePoint     = CreateWaypoint(wpFolder.transform, "Hero_ServePoint",        servePos);
        controller.heroListenPoint    = CreateWaypoint(wpFolder.transform, "Hero_ListenPoint",       listenPos);
        controller.heroAskPoint       = CreateWaypoint(wpFolder.transform, "Hero_AskPoint",          askPos);
        controller.heroEndPoint       = CreateWaypoint(wpFolder.transform, "Hero_EndPoint",          endPos);
        controller.mealTableSpot      = CreateWaypoint(wpFolder.transform, "Meal_TableSpot",         mealPos);

        // ----------------------------------------------------------------------
        // 2. CAMERAS FOLDER (ALL 5 CINEMACHINE 3 CAMERAS EDITABLE IN SCENE VIEW!)
        // ----------------------------------------------------------------------
        GameObject camFolder = new GameObject("Cameras");
        camFolder.transform.SetParent(root.transform, false);

        Vector3 g1Face     = g1Pos + Vector3.up * 1.18f;
        Vector3 g2Face     = g2Pos + Vector3.up * 1.18f;
        Vector3 midLook    = tableMid + Vector3.up * 1.02f;
        Vector3 heroHead   = askPos + Vector3.up * 1.48f;

        CinemachineCamera cm1 = CreateCam(camFolder.transform, "CM_Hotel_Wide",         tableMid + openDir * (clearR + 1.65f) - tableAxis * 1.45f + Vector3.up * 1.85f, midLook,  46f);
        CinemachineCamera cm2 = CreateCam(camFolder.transform, "CM_Hotel_OTS_Guild1",   g2Pos + openDir * 0.82f + tableAxis * 0.25f + Vector3.up * 1.36f,                 g1Face,   38f);
        CinemachineCamera cm3 = CreateCam(camFolder.transform, "CM_Hotel_OTS_Guild2",   g1Pos + openDir * 0.82f - tableAxis * 0.25f + Vector3.up * 1.36f,                 g2Face,   38f);
        CinemachineCamera cm4 = CreateCam(camFolder.transform, "CM_Hotel_HeroAsk",      tableMid - openDir * 0.65f - tableAxis * 0.45f + Vector3.up * 1.46f,              heroHead, 40f);
        CinemachineCamera cm5 = CreateCam(camFolder.transform, "CM_Hotel_Guild2Answer", g1Pos + openDir * 0.88f - tableAxis * 0.12f + Vector3.up * 1.44f,                 g2Face,   38f);

        controller.camWide         = cm1;
        controller.camOtsGuild1    = cm2;
        controller.camOtsGuild2    = cm3;
        controller.camHeroAsk      = cm4;
        controller.camGuild2Answer = cm5;

        // ----------------------------------------------------------------------
        // 3. WAITER SERVING PROPS FOLDER (SWAPPABLE WITH ANY MESH IN EDIT MODE!)
        // ----------------------------------------------------------------------
        GameObject propsFolder = new GameObject("Waiter_ServingProps");
        propsFolder.transform.SetParent(root.transform, false);

        BuildPersistentWaiterProps(propsFolder.transform, mealPos, out GameObject trayGo, out GameObject mealGo);
        controller.waiterTrayRoot = trayGo;
        controller.servedMealRoot = mealGo;

        // ----------------------------------------------------------------------
        // 4. WIRE VOICE CLIPS TO INSPECTOR & TIMELINE ASSET
        // ----------------------------------------------------------------------
        controller.clipGuild1       = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Cutscenes/HotelGuild/t1_guild1.wav");
        controller.clipGuild2       = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Cutscenes/HotelGuild/t2_guild2.wav");
        controller.clipHeroAsk      = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Cutscenes/HotelGuild/t3_player_ask.wav");
        controller.clipGuild2Answer = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Cutscenes/HotelGuild/t4_guild2_answer.wav");

        var cmTrack = timeline.CreateTrack<CinemachineTrack>(null, "Cinemachine Cameras");
        if (Camera.main != null)
        {
            var brain = Camera.main.GetComponent<CinemachineBrain>();
            if (brain != null)
                director.SetGenericBinding(cmTrack, brain);
        }

        AddShotClip(cmTrack, director, cm1, "Shot 1 - Wide Serve",       0.0,  4.8);
        AddShotClip(cmTrack, director, cm2, "Shot 2 - Guild Member 1",   4.8,  8.0);
        AddShotClip(cmTrack, director, cm3, "Shot 3 - Guild Member 2",   12.8, 10.1);
        AddShotClip(cmTrack, director, cm4, "Shot 4 - Hero Asks",        22.9, 7.8);
        AddShotClip(cmTrack, director, cm5, "Shot 5 - Guild 2 Explains", 30.7, 15.0);

        var voiceSource = root.AddComponent<AudioSource>();
        voiceSource.playOnAwake = false;
        var audioTrack = timeline.CreateTrack<AudioTrack>(null, "Cutscene Voices");
        director.SetGenericBinding(audioTrack, voiceSource);

        AddAudioClip(audioTrack, controller.clipGuild1,       5.0);
        AddAudioClip(audioTrack, controller.clipGuild2,       13.0);
        AddAudioClip(audioTrack, controller.clipHeroAsk,      23.8);
        AddAudioClip(audioTrack, controller.clipGuild2Answer, 31.0);

        EditorUtility.SetDirty(controller);
        EditorUtility.SetDirty(timeline);
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Selection.activeGameObject = root;

        Debug.Log("[HotelCutsceneTimelineSetup] Built persistent editable Cutscene_HotelGuild hierarchy in Enviroment 1! Press Ctrl+S to save your scene.");
    }

    private static Transform CreateWaypoint(Transform parent, string name, Vector3 worldPos)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = worldPos;
        return go.transform;
    }

    private static CinemachineCamera CreateCam(Transform parent, string name, Vector3 pos, Vector3 lookTarget, float fov)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = pos;
        go.transform.rotation = Quaternion.LookRotation((lookTarget - pos).normalized, Vector3.up);
        var vcam = go.AddComponent<CinemachineCamera>();
        vcam.Lens.FieldOfView = fov;
        vcam.Priority.Enabled = true;
        vcam.Priority.Value = 0;
        return vcam;
    }

    private static void BuildPersistentWaiterProps(Transform parent, Vector3 previewTablePos, out GameObject trayGo, out GameObject mealGo)
    {
        const string matFolder = "Assets/Timelines/Materials";
        if (!Directory.Exists(matFolder))
            Directory.CreateDirectory(matFolder);

        Material woodMat  = GetOrCreateMat(matFolder + "/M_WaiterWood.mat",  new Color(0.42f, 0.25f, 0.13f, 1f));
        Material clayMat  = GetOrCreateMat(matFolder + "/M_WaiterClay.mat",  new Color(0.76f, 0.44f, 0.26f, 1f));
        Material plateMat = GetOrCreateMat(matFolder + "/M_WaiterPlate.mat", new Color(0.90f, 0.86f, 0.78f, 1f));
        Material breadMat = GetOrCreateMat(matFolder + "/M_WaiterBread.mat", new Color(0.80f, 0.56f, 0.26f, 1f));
        Material brassMat = GetOrCreateMat(matFolder + "/M_WaiterBrass.mat", new Color(0.82f, 0.64f, 0.25f, 1f));

        trayGo = new GameObject("Waiter_Tray");
        trayGo.transform.SetParent(parent, false);
        trayGo.transform.position = previewTablePos + Vector3.up * 0.02f;
        CreateProp(PrimitiveType.Cylinder, "Tray_Platter",  trayGo.transform, Vector3.zero,                 new Vector3(0.42f, 0.014f, 0.42f), woodMat);
        CreateProp(PrimitiveType.Cylinder, "Tray_BrassRim", trayGo.transform, new Vector3(0f, 0.012f, 0f),  new Vector3(0.44f, 0.008f, 0.44f), brassMat);

        mealGo = new GameObject("Served_GuildMeal");
        mealGo.transform.SetParent(trayGo.transform, false);
        mealGo.transform.localPosition = new Vector3(0f, 0.018f, 0f);
        CreateProp(PrimitiveType.Sphere,   "Clay_PitcherBody", mealGo.transform, new Vector3(-0.08f, 0.085f,  0.02f), new Vector3(0.11f,  0.15f,  0.11f),  clayMat);
        CreateProp(PrimitiveType.Cylinder, "Clay_PitcherNeck", mealGo.transform, new Vector3(-0.08f, 0.165f,  0.02f), new Vector3(0.055f, 0.045f, 0.055f), clayMat);
        CreateProp(PrimitiveType.Cylinder, "Goblet_A",         mealGo.transform, new Vector3( 0.07f, 0.055f,  0.08f), new Vector3(0.055f, 0.055f, 0.055f), brassMat);
        CreateProp(PrimitiveType.Cylinder, "Goblet_B",         mealGo.transform, new Vector3( 0.01f, 0.055f, -0.09f), new Vector3(0.055f, 0.055f, 0.055f), brassMat);
        CreateProp(PrimitiveType.Cylinder, "Meal_Plate",       mealGo.transform, new Vector3( 0.08f, 0.012f, -0.02f), new Vector3(0.18f,  0.012f, 0.18f),  plateMat);
        CreateProp(PrimitiveType.Sphere,   "Meal_Bread",       mealGo.transform, new Vector3( 0.08f, 0.042f, -0.02f), new Vector3(0.11f,  0.055f, 0.085f), breadMat);
    }

    private static Material GetOrCreateMat(string path, Color col)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        m = new Material(sh) { color = col };
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    private static void CreateProp(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        var col = go.GetComponent<Collider>();
        if (col != null) Object.DestroyImmediate(col);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        var rend = go.GetComponent<Renderer>();
        if (rend != null && mat != null) rend.sharedMaterial = mat;
    }

    private static void AddShotClip(CinemachineTrack track, PlayableDirector director, CinemachineCamera cam,
                                    string displayName, double startSec, double durSec)
    {
        var clip = track.CreateClip<CinemachineShot>();
        clip.displayName = displayName;
        clip.start = startSec;
        clip.duration = durSec;
        var shot = clip.asset as CinemachineShot;
        if (shot != null)
        {
            var exposed = new ExposedReference<CinemachineVirtualCameraBase> { exposedName = System.Guid.NewGuid().ToString() };
            director.SetReferenceValue(exposed.exposedName, cam);
            shot.VirtualCamera = exposed;
        }
    }

    private static void AddAudioClip(AudioTrack track, AudioClip clipAsset, double startSec)
    {
        if (clipAsset == null) return;
        var tClip = track.CreateClip(clipAsset);
        tClip.start = startSec;
        tClip.duration = clipAsset.length;
    }
}
#endif
