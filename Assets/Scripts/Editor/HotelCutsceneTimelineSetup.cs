#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/// <summary>
/// Gamesoft Studio-style 100% Visual Unity Timeline Builder!
///
/// Builds Cutscene_HotelGuild + Assets/Timelines/TL_HotelGuildCutscene.playable with ALL 6 visual tracks:
///   1) Cinemachine Cameras  (5 draggable camera clips — overlap edges to blend!)
///   2) Player Action        (Real Walk & Idle clips + Player Movement Path Override Track!)
///   3) Waiter Meal Serving  (Anim_Meal_ServeOnTable.anim placing food & pitcher onto the table!)
///   4) Waiter Tray Active   (Activation Track turning Waiter_Tray ON/OFF!)
///   5) Cutscene Voices      (All 4 spoken voice WAV clips!)
///   6) Subtitles & Events   (Visual Signal Emitters calling HotelGuildCutsceneController!)
///
/// Auto-upgrades Cutscene_HotelGuild once on recompile, and can be re-run anytime via:
///   Tools -> The Awakened -> Rebuild Visual Hotel Cutscene Timeline
/// </summary>
[InitializeOnLoad]
public static class HotelCutsceneTimelineSetup
{
    private const string TimelineVersionKey = "TheAwakened_HotelTimeline_V5_ZeroShakeAndMealServe";

    static HotelCutsceneTimelineSetup()
    {
        EditorApplication.delayCall += AutoBuildVisualTimelineOnce;
    }

    private static void AutoBuildVisualTimelineOnce()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        var activeScene = EditorSceneManager.GetActiveScene();
        if (!activeScene.IsValid() || !activeScene.isLoaded)
            return;

        if (GameObject.Find("Bld_Tall_A_Interior_A") == null && GameObject.Find("TallA_F1_SitTalk_A") == null)
            return;

        // Run once automatically to upgrade to the full 6-track visual Timeline!
        if (SessionState.GetBool(TimelineVersionKey, false) &&
            GameObject.Find("Cutscene_HotelGuild") != null)
        {
            return;
        }

        SessionState.SetBool(TimelineVersionKey, true);
        BuildEditableHotelTimelineInScene();
    }

    [MenuItem("Tools/The Awakened/Rebuild Visual Hotel Cutscene Timeline")]
    public static void BuildEditableHotelTimelineInScene()
    {
        const string folder = "Assets/Timelines";
        const string sigFolder = folder + "/Signals";
        const string matFolder = folder + "/Materials";
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(sigFolder);
        Directory.CreateDirectory(matFolder);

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

        // ----------------------------------------------------------------------
        // 1. MEASURE REAL HOTEL, TABLE & PLAYER COORDINATES IN ACTIVE SCENE
        // ----------------------------------------------------------------------
        GameObject hotelGo  = GameObject.Find("Bld_Tall_A_Interior_A");
        GameObject g1Go     = GameObject.Find("TallA_F1_SitTalk_A");
        GameObject g2Go     = GameObject.Find("TallA_F1_SitTalk_B");
        GameObject walkerGo = GameObject.Find("TallA_F1_IdleWalker");
        GameObject playerGo = GameObject.Find("PlayerArmature");
        if (playerGo == null)
        {
            var tpc = Object.FindFirstObjectByType<StarterAssets.ThirdPersonController>();
            if (tpc != null) playerGo = tpc.gameObject;
        }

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

        // Detect real table top & safe floor clearance radius
        float tableTopY = floorY + 0.78f;
        float clearR = 1.95f;
        float maxEdge = 0f;
        foreach (var col in Physics.OverlapSphere(tableMid, 2.2f))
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

        // Find Hotel ground-floor entrance door closest to Player spawn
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

        // Key floor-safe Player action waypoints (strictly outside table!)
        Vector3 startPos  = new Vector3(tableMid.x, floorY, tableMid.z) + openDir * (clearR + 1.45f) - tableAxis * 0.45f;
        Vector3 servePos  = new Vector3(tableMid.x, floorY, tableMid.z) + openDir * clearR + tableAxis * 0.05f;
        Vector3 listenPos = new Vector3(tableMid.x, floorY, tableMid.z) + openDir * (clearR + 0.72f) - tableAxis * 0.15f;
        Vector3 askPos    = new Vector3(tableMid.x, floorY, tableMid.z) + openDir * (clearR + 0.12f) + tableAxis * 0.05f;
        Vector3 endPos    = new Vector3(tableMid.x, floorY, tableMid.z) + openDir * (clearR + 0.48f) - tableAxis * 0.10f;
        Vector3 mealPos   = new Vector3(tableMid.x, tableTopY + 0.01f, tableMid.z) + openDir * 0.12f;

        // ----------------------------------------------------------------------
        // 2. BUILD PERSISTENT EDIT-MODE HIERARCHY: Cutscene_HotelGuild
        // ----------------------------------------------------------------------
        GameObject existingRoot = GameObject.Find("Cutscene_HotelGuild");
        if (existingRoot != null)
            Undo.DestroyObjectImmediate(existingRoot);

        GameObject root = new GameObject("Cutscene_HotelGuild");
        Undo.RegisterCreatedObjectUndo(root, "Rebuild Visual Hotel Cutscene Timeline");

        var director = root.AddComponent<PlayableDirector>();
        director.playableAsset = timeline;
        director.playOnAwake = false;

        var signalReceiver = root.AddComponent<SignalReceiver>();
        var controller = root.AddComponent<HotelGuildCutsceneController>();
        controller.playableDirector = director;

        // Waypoints (all bound to controller so Player moves strictly along YOUR editable waypoints!)
        GameObject wpFolder = new GameObject("Waypoints");
        wpFolder.transform.SetParent(root.transform, false);
        controller.hotelEntrancePoint = CreateWaypoint(wpFolder.transform, "Hotel_Entrance_Trigger", doorPos,  openDir);
        controller.heroStartPoint     = CreateWaypoint(wpFolder.transform, "Hero_StartPoint",  startPos,  tableMid - startPos);
        controller.heroServePoint     = CreateWaypoint(wpFolder.transform, "Hero_ServePoint",  servePos,  tableMid - servePos);
        controller.heroListenPoint    = CreateWaypoint(wpFolder.transform, "Hero_ListenPoint", listenPos, tableMid - listenPos);
        controller.heroAskPoint       = CreateWaypoint(wpFolder.transform, "Hero_AskPoint",    askPos,    g2Pos - askPos);
        controller.heroEndPoint       = CreateWaypoint(wpFolder.transform, "Hero_EndPoint",    endPos,    openDir);
        controller.mealTableSpot      = CreateWaypoint(wpFolder.transform, "Meal_TableSpot",   mealPos,   tableAxis);

        // Cameras (wall-safe framing; CM_Hotel_HeroAsk placed cleanly inside open room over Guild 2's shoulder looking RIGHT at Player's face!)
        GameObject camFolder = new GameObject("Cameras");
        camFolder.transform.SetParent(root.transform, false);
        Vector3 g1Face   = g1Pos + Vector3.up * 1.18f;
        Vector3 g2Face   = g2Pos + Vector3.up * 1.18f;
        Vector3 midLook  = tableMid + Vector3.up * 1.02f;
        Vector3 heroHead = askPos + Vector3.up * 1.46f;

        CinemachineCamera cm1 = CreateCam(camFolder.transform, "CM_Hotel_Wide",         tableMid + openDir * (clearR + 1.65f) - tableAxis * 1.45f + Vector3.up * 1.85f, midLook,  46f);
        CinemachineCamera cm2 = CreateCam(camFolder.transform, "CM_Hotel_OTS_Guild1",   g2Pos + openDir * 0.82f + tableAxis * 0.25f + Vector3.up * 1.36f,                 g1Face,   38f);
        CinemachineCamera cm3 = CreateCam(camFolder.transform, "CM_Hotel_OTS_Guild2",   g1Pos + openDir * 0.82f - tableAxis * 0.25f + Vector3.up * 1.36f,                 g2Face,   38f);
        CinemachineCamera cm4 = CreateCam(camFolder.transform, "CM_Hotel_HeroAsk",      g2Pos + openDir * 0.35f + tableAxis * 0.30f + Vector3.up * 1.50f,                 heroHead, 42f);
        CinemachineCamera cm5 = CreateCam(camFolder.transform, "CM_Hotel_Guild2Answer", g1Pos + openDir * 0.88f - tableAxis * 0.12f + Vector3.up * 1.44f,                 g2Face,   38f);

        // Waiter Serving Props (separate root siblings so Meal has its own clean Timeline Animation Track!)
        GameObject propsFolder = new GameObject("Waiter_ServingProps");
        propsFolder.transform.SetParent(root.transform, false);
        BuildPersistentWaiterProps(propsFolder.transform, matFolder, mealPos, out GameObject trayGo, out GameObject mealGo);
        controller.waiterTrayRoot = trayGo;
        controller.servedMealRoot = mealGo;

        // ----------------------------------------------------------------------
        // 3. POPULATE ALL 5 VISUAL TRACKS ON TL_HotelGuildCutscene.playable!
        // ----------------------------------------------------------------------

        // --- TRACK 1: CINEMACHINE CAMERAS ---
        var cmTrack = timeline.CreateTrack<CinemachineTrack>(null, "1. Cinemachine Cameras");
        if (Camera.main != null)
        {
            var brain = Camera.main.GetComponent<CinemachineBrain>();
            if (brain != null) director.SetGenericBinding(cmTrack, brain);
        }
        AddShotClip(cmTrack, director, cm1, "Shot 1 - Wide Serve",       0.0,  4.8);
        AddShotClip(cmTrack, director, cm2, "Shot 2 - Guild Member 1",   4.8,  8.0);
        AddShotClip(cmTrack, director, cm3, "Shot 3 - Guild Member 2",   12.8, 10.1);
        AddShotClip(cmTrack, director, cm4, "Shot 4 - Hero Asks",        22.9, 7.8);
        AddShotClip(cmTrack, director, cm5, "Shot 5 - Guild 2 Explains", 30.7, 15.0);

        // --- TRACK 2: WAITER TRAY ACTIVATION ---
        var trayActTrack = timeline.CreateTrack<ActivationTrack>(null, "2. Waiter Tray Active");
        director.SetGenericBinding(trayActTrack, trayGo);
        var trayClip = trayActTrack.CreateDefaultClip();
        trayClip.displayName = "Hold Waiter Tray";
        trayClip.start = 0.0;
        trayClip.duration = 45.3;

        // --- TRACK 3: SERVED MEAL ACTIVATION (Smooth world-space tray -> table arc driven by HotelGuildCutsceneController!) ---
        var mealActTrack = timeline.CreateTrack<ActivationTrack>(null, "3. Served Meal Active");
        director.SetGenericBinding(mealActTrack, mealGo);
        var mealClip = mealActTrack.CreateDefaultClip();
        mealClip.displayName = "Carry & Serve Meal On Table";
        mealClip.start = 0.0;
        mealClip.duration = 45.7;

        // --- TRACK 4: CUTSCENE VOICES (ALL 4 SPOKEN WAVS) ---
        var voiceSource = root.AddComponent<AudioSource>();
        voiceSource.playOnAwake = false;
        voiceSource.spatialBlend = 0f;
        var audioTrack = timeline.CreateTrack<AudioTrack>(null, "4. Cutscene Voices");
        director.SetGenericBinding(audioTrack, voiceSource);

        AddAudioClip(audioTrack, "Assets/Resources/Audio/Cutscenes/HotelGuild/t1_guild1.wav",        5.0);
        AddAudioClip(audioTrack, "Assets/Resources/Audio/Cutscenes/HotelGuild/t2_guild2.wav",        13.0);
        AddAudioClip(audioTrack, "Assets/Resources/Audio/Cutscenes/HotelGuild/t3_player_ask.wav",    23.8);
        AddAudioClip(audioTrack, "Assets/Resources/Audio/Cutscenes/HotelGuild/t4_guild2_answer.wav", 31.0);

        // --- TRACK 5: SUBTITLES & EVENTS (VISUAL SIGNAL EMITTERS!) ---
        var sigTrack = timeline.CreateTrack<SignalTrack>(null, "5. Subtitles & Events");
        director.SetGenericBinding(sigTrack, signalReceiver);

        BindSignal(sigTrack, signalReceiver, sigFolder, "Sig_ShowServeSubtitle",  0.15, controller.Signal_ShowServeSubtitle);
        BindSignal(sigTrack, signalReceiver, sigFolder, "Sig_MealPlacedChime",    3.05, controller.Signal_MealPlacedChime);
        BindSignal(sigTrack, signalReceiver, sigFolder, "Sig_HideSubtitles",      3.30, controller.Signal_HideSubtitles);
        BindSignal(sigTrack, signalReceiver, sigFolder, "Sig_ShowGuild1Subtitle", 4.85, controller.Signal_ShowGuild1Subtitle);
        BindSignal(sigTrack, signalReceiver, sigFolder, "Sig_ShowGuild2Subtitle", 12.85, controller.Signal_ShowGuild2Subtitle);
        BindSignal(sigTrack, signalReceiver, sigFolder, "Sig_HideSubtitles",      22.15, controller.Signal_HideSubtitles);
        BindSignal(sigTrack, signalReceiver, sigFolder, "Sig_ShowHeroAsk",        22.95, controller.Signal_ShowHeroAskSubtitle);
        BindSignal(sigTrack, signalReceiver, sigFolder, "Sig_ShowGuild2Answer",   30.75, controller.Signal_ShowGuild2AnswerSubtitle);
        BindSignal(sigTrack, signalReceiver, sigFolder, "Sig_HideSubtitles",      45.45, controller.Signal_HideSubtitles);

        EditorUtility.SetDirty(controller);
        EditorUtility.SetDirty(signalReceiver);
        EditorUtility.SetDirty(timeline);
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Selection.activeGameObject = root;

        Debug.Log("[HotelCutsceneTimelineSetup] Rebuilt full 6-track visual Timeline on Cutscene_HotelGuild (TL_HotelGuildCutscene.playable)! Open Window -> Sequencing -> Timeline and press Ctrl+S.");
    }

    // --------------------------------------------------------------------------
    // ANIMATION CLIP GENERATORS
    // --------------------------------------------------------------------------
    private static AnimationClip CreateHeroPathAnimClip(
        string assetPath, Transform playerParent,
        Vector3 startW, Vector3 serveW, Vector3 listenW, Vector3 askW, Vector3 endW,
        Vector3 tableMidW, Vector3 g1W, Vector3 g2W, Vector3 openDirW)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
        if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, assetPath); }
        clip.ClearCurves();

        Vector3 ToLocal(Vector3 worldPos) => playerParent != null ? playerParent.InverseTransformPoint(worldPos) : worldPos;
        float ToLocalYaw(Vector3 fromW, Vector3 lookW)
        {
            Vector3 d = lookW - fromW; d.y = 0f;
            if (d.sqrMagnitude < 0.001f) d = Vector3.forward;
            Quaternion wRot = Quaternion.LookRotation(d.normalized, Vector3.up);
            Quaternion lRot = playerParent != null ? Quaternion.Inverse(playerParent.rotation) * wRot : wRot;
            return lRot.eulerAngles.y;
        }

        Vector3 pStart  = ToLocal(startW);
        Vector3 pServe  = ToLocal(serveW);
        Vector3 pListen = ToLocal(listenW);
        Vector3 pAsk    = ToLocal(askW);
        Vector3 pEnd    = ToLocal(endW);

        float yToTable  = ToLocalYaw(serveW,  tableMidW);
        float yToG1     = ToLocalYaw(listenW, g1W);
        float yToG2     = ToLocalYaw(listenW, g2W);
        float yAskG2    = ToLocalYaw(askW,    g2W);
        float yEndOpen  = ToLocalYaw(endW,    endW + openDirW);

        // Smooth continuous angles so yaw never spins 360 degrees
        yToG1    = UnwrapAngle(yToTable, yToG1);
        yToG2    = UnwrapAngle(yToG1,    yToG2);
        yAskG2   = UnwrapAngle(yToG2,    yAskG2);
        yEndOpen = UnwrapAngle(yAskG2,   yEndOpen);

        var kx = new AnimationCurve();
        var ky = new AnimationCurve();
        var kz = new AnimationCurve();
        var ry = new AnimationCurve();

        void AddKey(float t, Vector3 p, float yaw)
        {
            kx.AddKey(t, p.x); ky.AddKey(t, p.y); kz.AddKey(t, p.z); ry.AddKey(t, yaw);
        }

        AddKey(0.0f,  pStart,  yToTable);
        AddKey(2.0f,  pServe,  yToTable); // Arrived to serve meal
        AddKey(3.1f,  pServe,  yToTable); // Finished placing meal on table
        AddKey(4.5f,  pListen, yToTable); // Stepped back politely to listen
        AddKey(5.2f,  pListen, yToG1);    // Listening to Guild Member 1
        AddKey(12.6f, pListen, yToG1);
        AddKey(13.2f, pListen, yToG2);    // Listening to Guild Member 2
        AddKey(22.9f, pListen, yToG2);    // Conversation stopped -> step up!
        AddKey(23.8f, pAsk,    yAskG2);   // Asking conditions at table edge (strictly on floor!)
        AddKey(44.8f, pAsk,    yAskG2);   // Listening to Guild Member 2's explanation
        AddKey(45.7f, pEnd,    yEndOpen); // Clean floor position for gameplay resume!

        clip.SetCurve("", typeof(Transform), "localPosition.x", kx);
        clip.SetCurve("", typeof(Transform), "localPosition.y", ky);
        clip.SetCurve("", typeof(Transform), "localPosition.z", kz);
        clip.SetCurve("", typeof(Transform), "localEulerAnglesRaw.x", AnimationCurve.Constant(0f, 45.7f, 0f));
        clip.SetCurve("", typeof(Transform), "localEulerAnglesRaw.y", ry);
        clip.SetCurve("", typeof(Transform), "localEulerAnglesRaw.z", AnimationCurve.Constant(0f, 45.7f, 0f));

        EditorUtility.SetDirty(clip);
        return clip;
    }

    private static AnimationClip CreateMealServeAnimClip(
        string assetPath, Transform propsParent,
        Vector3 startHeroW, Vector3 serveHeroW, Vector3 mealTableW, Vector3 tableMidW)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
        if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, assetPath); }
        clip.ClearCurves();

        Vector3 dirStart = (tableMidW - startHeroW); dirStart.y = 0f; dirStart = dirStart.sqrMagnitude > 0.01f ? dirStart.normalized : Vector3.forward;
        Vector3 dirServe = (tableMidW - serveHeroW); dirServe.y = 0f; dirServe = dirServe.sqrMagnitude > 0.01f ? dirServe.normalized : Vector3.forward;

        Vector3 m0 = propsParent.InverseTransformPoint(startHeroW + dirStart * 0.48f + Vector3.up * 1.04f);
        Vector3 m1 = propsParent.InverseTransformPoint(serveHeroW + dirServe * 0.48f + Vector3.up * 1.04f);
        Vector3 mArc = propsParent.InverseTransformPoint(Vector3.Lerp(serveHeroW + dirServe * 0.48f + Vector3.up * 1.04f, mealTableW, 0.5f) + Vector3.up * 0.16f);
        Vector3 mTable = propsParent.InverseTransformPoint(mealTableW);

        var kx = new AnimationCurve();
        var ky = new AnimationCurve();
        var kz = new AnimationCurve();
        void Add(float t, Vector3 p) { kx.AddKey(t, p.x); ky.AddKey(t, p.y); kz.AddKey(t, p.z); }

        Add(0.0f,  m0);
        Add(2.0f,  m1);
        Add(2.55f, mArc);
        Add(3.1f,  mTable);
        Add(45.7f, mTable);

        clip.SetCurve("", typeof(Transform), "localPosition.x", kx);
        clip.SetCurve("", typeof(Transform), "localPosition.y", ky);
        clip.SetCurve("", typeof(Transform), "localPosition.z", kz);

        EditorUtility.SetDirty(clip);
        return clip;
    }

    private static float UnwrapAngle(float prevDeg, float nextDeg)
    {
        return prevDeg + Mathf.DeltaAngle(prevDeg, nextDeg);
    }

    private static AnimationClip LoadFirstAnimClip(string fbxPath)
    {
        foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
        {
            if (obj is AnimationClip ac && !ac.name.StartsWith("__preview__"))
                return ac;
        }
        return null;
    }

    // --------------------------------------------------------------------------
    // TRACK & SIGNAL HELPERS
    // --------------------------------------------------------------------------
    private static void AddAnimClip(AnimationTrack track, AnimationClip clip, string displayName, double start, double duration)
    {
        if (clip == null) return;
        var tc = track.CreateClip(clip);
        tc.displayName = displayName;
        tc.start = start;
        tc.duration = duration;
    }

    private static void BindSignal(SignalTrack track, SignalReceiver receiver, string sigFolder,
                                   string signalName, double timeSec, UnityAction targetMethod)
    {
        string path = $"{sigFolder}/{signalName}.signal";
        var sigAsset = AssetDatabase.LoadAssetAtPath<SignalAsset>(path);
        if (sigAsset == null)
        {
            sigAsset = ScriptableObject.CreateInstance<SignalAsset>();
            AssetDatabase.CreateAsset(sigAsset, path);
        }

        var emitter = track.CreateMarker<SignalEmitter>(timeSec);
        emitter.asset = sigAsset;
        emitter.retroactive = false;
        emitter.emitOnce = true;

        // Avoid duplicate reactions for reused signals (like Sig_HideSubtitles)
        if (receiver.GetReaction(sigAsset) == null)
        {
            var ue = new UnityEvent();
            UnityEventTools.AddPersistentListener(ue, targetMethod);
            receiver.AddReaction(sigAsset, ue);
        }
    }

    private static Transform CreateWaypoint(Transform parent, string name, Vector3 worldPos, Vector3 forward)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = worldPos;
        forward.y = 0f;
        if (forward.sqrMagnitude > 0.001f)
            go.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        return go.transform;
    }

    private static CinemachineCamera CreateCam(Transform parent, string name, Vector3 pos, Vector3 lookTarget, float fov)
    {
        // Pull camera inside room if a building wall sits between lookTarget and desired pos
        Vector3 safePos = pos;
        Vector3 dir = pos - lookTarget;
        float dist = dir.magnitude;
        if (dist > 0.35f)
        {
            Vector3 dn = dir / dist;
            if (Physics.Raycast(lookTarget + dn * 0.45f, dn, out RaycastHit hit, dist - 0.45f))
            {
                string n = hit.collider.name.ToLowerInvariant();
                bool isIgnorable = hit.collider.GetComponentInParent<NPCController>() != null
                                || hit.collider.GetComponentInParent<StarterAssets.ThirdPersonController>() != null
                                || n.Contains("table") || n.Contains("chair") || n.Contains("prop_");
                if (!isIgnorable)
                    safePos = hit.point - dn * 0.30f;
            }
        }

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = safePos;
        go.transform.rotation = Quaternion.LookRotation((lookTarget - safePos).normalized, Vector3.up);
        var vcam = go.AddComponent<CinemachineCamera>();
        vcam.Lens.FieldOfView = fov;
        vcam.Priority.Enabled = true;
        vcam.Priority.Value = 0;
        return vcam;
    }

    private static void BuildPersistentWaiterProps(Transform parent, string matFolder, Vector3 previewTablePos, out GameObject trayGo, out GameObject mealGo)
    {
        Material woodMat  = GetOrCreateMat(matFolder + "/M_WaiterWood.mat",  new Color(0.42f, 0.25f, 0.13f, 1f));
        Material clayMat  = GetOrCreateMat(matFolder + "/M_WaiterClay.mat",  new Color(0.76f, 0.44f, 0.26f, 1f));
        Material plateMat = GetOrCreateMat(matFolder + "/M_WaiterPlate.mat", new Color(0.90f, 0.86f, 0.78f, 1f));
        Material breadMat = GetOrCreateMat(matFolder + "/M_WaiterBread.mat", new Color(0.80f, 0.56f, 0.26f, 1f));
        Material brassMat = GetOrCreateMat(matFolder + "/M_WaiterBrass.mat", new Color(0.82f, 0.64f, 0.25f, 1f));

        trayGo = new GameObject("Waiter_Tray");
        trayGo.transform.SetParent(parent, false);
        trayGo.transform.position = previewTablePos + Vector3.up * 0.02f;
        CreateProp(PrimitiveType.Cylinder, "Tray_Platter",  trayGo.transform, Vector3.zero,                new Vector3(0.42f, 0.014f, 0.42f), woodMat);
        CreateProp(PrimitiveType.Cylinder, "Tray_BrassRim", trayGo.transform, new Vector3(0f, 0.012f, 0f), new Vector3(0.44f, 0.008f, 0.44f), brassMat);

        mealGo = new GameObject("Served_GuildMeal");
        mealGo.transform.SetParent(parent, false);
        mealGo.transform.position = previewTablePos;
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

    private static void AddAudioClip(AudioTrack track, string assetPath, double startSec)
    {
        var clipAsset = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
        if (clipAsset == null) return;
        var tClip = track.CreateClip(clipAsset);
        tClip.start = startSec;
        tClip.duration = clipAsset.length;
    }
}
#endif
