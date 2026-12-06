using System.Collections;
using StarterAssets;
using TMPro;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Editable, scene-hierarchy-driven Hotel / Restaurant Cutscene Controller for THE AWAKENED.
///
/// All Cameras, Waypoints, Serving Props, Dialogue Lines, and Voice Clips live directly inside
/// the Unity Hierarchy under Cutscene_HotelGuild so you can freely move cameras, adjust player
/// standing spots, swap food props, or edit lines in Edit Mode — and press Play immediately!
/// </summary>
public class HotelGuildCutsceneController : MonoBehaviour
{
    public static HotelGuildCutsceneController Instance { get; private set; }
    public static bool IsCutscenePlaying { get; private set; }
    public static bool HasCompletedHotelCutscene { get; private set; }

    [Header("1. Scene Targets")]
    public string hotelObjectName = "Bld_Tall_A_Interior_A";
    public string guildMember1Name = "TallA_F1_SitTalk_A";
    public string guildMember2Name = "TallA_F1_SitTalk_B";
    public float entranceTriggerRadius = 4.2f;
    public float interiorTableTriggerRadius = 5.6f;

    [Header("2. Editable Cutscene Cameras (Move/Rotate in Scene View!)")]
    [Tooltip("When true, uses the exact Transform position & rotation you set on each CM_Hotel_* camera in the Hierarchy.")]
    public bool useSceneCamerasAsPlaced = true;
    public CinemachineCamera camWide;
    public CinemachineCamera camOtsGuild1;
    public CinemachineCamera camOtsGuild2;
    public CinemachineCamera camHeroAsk;
    public CinemachineCamera camGuild2Answer;

    [Header("3. Editable Waypoints (Drag in Scene View!)")]
    public Transform hotelEntrancePoint;
    public Transform heroStartPoint;
    public Transform heroServePoint;
    public Transform heroListenPoint;
    public Transform heroAskPoint;
    public Transform heroEndPoint;
    public Transform mealTableSpot;

    [Header("4. Editable Waiter Serving Props")]
    public GameObject waiterTrayRoot;
    public GameObject servedMealRoot;

    [Header("5. Editable Dialogue Text & Voice Clips")]
    public string serveBannerTitle = "SUN TEMPLE HOTEL  —  SERVING THE GUILD TABLE";
    public string serveSpeaker = "WAITER  (YOU)";
    [TextArea(2, 3)] public string serveLineText = "Here are your drinks and fresh bread, sirs. Enjoy your meal.";

    public string guild1Speaker = "GUILD MEMBER 1";
    [TextArea(2, 3)] public string guild1LineText = "Did you hear? Our Mayor at the Guild Hall is looking for a new Hunter — someone who actually has the ability to become one.";
    public AudioClip clipGuild1;

    public string guild2Speaker = "GUILD MEMBER 2";
    [TextArea(2, 3)] public string guild2LineText = "Yeah, I heard about it! Strange Rifts are appearing near the ruins, and the Guild is opening recruitment to anyone brave enough.";
    public AudioClip clipGuild2;

    public string askBannerTitle = "ASKING THE GUILD MEMBERS";
    public string heroSpeaker = "HUNTER  (YOU)";
    [TextArea(2, 3)] public string heroAskLineText = "Excuse me... I couldn't help overhearing. What are the conditions to become a Guild member and a Hunter?";
    public AudioClip clipHeroAsk;

    [TextArea(2, 4)] public string guild2AnswerLineText = "You want to be a Hunter, waiter? Head up to the Mayor's Guild Hall at the Sun Temple! You'll have to pass a Guild aptitude trial and survive real combat training — pass that, and the Mayor will grant you your Hunter rank.";
    public AudioClip clipGuild2Answer;

    [Header("6. Cinematic Tuning")]
    public float cutsceneCameraPriority = 60f;
    public float letterboxHeightFraction = 0.115f;
    public float heroWalkSpeed = 1.65f;
    public float subtleCameraDollyMeters = 0.25f;
    public float pauseAfterGuildTalkSeconds = 0.75f;
    public bool allowSkipCutscene = true;

    [Header("Fallback World Positions (Used only if Waypoints are unassigned)")]
    public Vector3 fallbackHotelCenter = new Vector3(2.72f, 19.52f, -187.44f);
    public Vector3 fallbackGuild1Pos = new Vector3(-1.832f, 20.32f, -183.922f);
    public Vector3 fallbackGuild2Pos = new Vector3(-1.132f, 20.487f, -181.800f);

    private Transform _player;
    private ThirdPersonController _tpc;
    private CharacterController _charController;
    private Animator _playerAnimator;
    private StarterAssetsInputs _starterInputs;

    private Transform _hotelRoot;
    private Transform _guild1;
    private Transform _guild2;
    private NPCController _guild1Npc;
    private NPCController _guild2Npc;

    private Quaternion _guild1OrigRot;
    private Quaternion _guild2OrigRot;
    private bool _guild1WasStationary;
    private bool _guild2WasStationary;

    private Vector3 _tableCenter;
    private Vector3 _flat1FloorPoint;
    private Vector3 _roomOpenDir;
    private Vector3 _hotelDoorWorldPos;
    private float _detectedTableTopY;
    private float _detectedTableClearanceRadius = 1.85f;

    // Runtime cached start transforms of editable scene cameras (so we never mutate your saved poses)
    private Vector3 _wideOrigPos, _ots1OrigPos, _ots2OrigPos, _askOrigPos, _ansOrigPos;
    private Quaternion _wideOrigRot, _ots1OrigRot, _ots2OrigRot, _askOrigRot, _ansOrigRot;

    private CinemachineBrain _brain;
    private CinemachineBlendDefinition _origBlend;
    private bool _cachedOrigBlend;

    // Audio
    private AudioSource _voiceSource;
    private AudioSource _sfxSource;
    private AudioClip _clipUiSelect;

    // Cinematic Letterbox + Subtitle UI
    private Canvas _cineCanvas;
    private RectTransform _topBar;
    private RectTransform _bottomBar;
    private Image _fadeOverlay;
    private CanvasGroup _subtitleGroup;
    private TextMeshProUGUI _speakerText;
    private TextMeshProUGUI _subtitleText;
    private TextMeshProUGUI _bannerStageText;
    private CanvasGroup _bannerGroup;
    private TextMeshProUGUI _skipHintText;

    private GameObject _doorBeaconRoot;

    private bool _cutsceneStarted;
    private bool _skipRequested;
    private bool _objectiveLocked;
    private float _nextResolveTime;

    private static readonly int AnimIDSpeed = Animator.StringToHash("Speed");
    private static readonly int AnimIDMotionSpeed = Animator.StringToHash("MotionSpeed");
    private static readonly int AnimIDGrounded = Animator.StringToHash("Grounded");

    private const string VoiceFolder = "Audio/Cutscenes/HotelGuild/";
    private const string SelectSfxPath = "Audio/UI/UI_Dialogue_Select";
    private const string PanelSpritePath = "UI/Dialogue/UI_DialogueBox_Panel";
    private const string NameplateSpritePath = "UI/Dialogue/UI_DialogueBox_Nameplate";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoBootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        EnsureExistsInScene();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        IsCutscenePlaying = false;
        HasCompletedHotelCutscene = false;
        EnsureExistsInScene();
    }

    public static void EnsureExistsInScene()
    {
#if UNITY_2023_1_OR_NEWER
        var existing = FindFirstObjectByType<HotelGuildCutsceneController>();
#else
        var existing = FindObjectOfType<HotelGuildCutsceneController>();
#endif
        // If Cutscene_HotelGuild is already placed in your Edit Mode Hierarchy, ALWAYS use it directly!
        if (existing != null)
        {
            Instance = existing;
            return;
        }

#if UNITY_2023_1_OR_NEWER
        var tpc = FindFirstObjectByType<ThirdPersonController>();
#else
        var tpc = FindObjectOfType<ThirdPersonController>();
#endif
        if (tpc == null) return;
        if (GameObject.Find("Bld_Tall_A_Interior_A") == null && GameObject.Find("TallA_F1_SitTalk_A") == null)
            return;

        var go = new GameObject("Cutscene_HotelGuild");
        go.AddComponent<HotelGuildCutsceneController>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        IsCutscenePlaying = false;
        HasCompletedHotelCutscene = false;

        SetupAudioSources();
        LoadMissingVoiceClips();
        BuildCinematicUI();

        // Keep cutscene cameras & serving props cleanly hidden until cutscene begins
        DisableSceneCamerasAtStart();
        if (waiterTrayRoot != null) waiterTrayRoot.SetActive(false);
        if (servedMealRoot != null) servedMealRoot.SetActive(false);
    }

    private void Start()
    {
        ResolveSceneReferences();
        StartCoroutine(LockHotelObjectiveDelayed());
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            IsCutscenePlaying = false;
            Instance = null;
        }
    }

    private void DisableSceneCamerasAtStart()
    {
        CinemachineCamera[] cams = { camWide, camOtsGuild1, camOtsGuild2, camHeroAsk, camGuild2Answer };
        foreach (var c in cams)
        {
            if (c == null) continue;
            c.Priority.Enabled = true;
            c.Priority.Value = 0;
            c.gameObject.SetActive(false);
        }
    }

    private IEnumerator LockHotelObjectiveDelayed()
    {
        yield return null;
        yield return null;

        ResolveSceneReferences();
        LockHotelObjectiveOnHUD();
    }

    private void LockHotelObjectiveOnHUD()
    {
        if (_cutsceneStarted || HasCompletedHotelCutscene) return;

        var hud = MayorGuidanceHUD.EnsureInstance();
        if (hud != null)
        {
            hud.SetMissionTarget(
                "Go to the Hotel / Restaurant for your shift",
                "Hotel / Restaurant",
                hotelEntrancePoint,
                _hotelDoorWorldPos,
                0,
                6
            );
            _objectiveLocked = true;
        }

        if (CircularMinimapHUD.Instance != null)
            CircularMinimapHUD.Instance.ForceRefreshRouteNow();
    }

    private void Update()
    {
        if (IsCutscenePlaying)
        {
            if (allowSkipCutscene && WasSkipPressedThisFrame())
                _skipRequested = true;
            return;
        }

        if (_cutsceneStarted || HasCompletedHotelCutscene) return;

        if ((_player == null || _hotelRoot == null) && Time.time >= _nextResolveTime)
        {
            ResolveSceneReferences();
            _nextResolveTime = Time.time + 0.6f;
        }

        if (!_objectiveLocked && MayorGuidanceHUD.Instance != null)
            LockHotelObjectiveOnHUD();

        AnimateDoorBeacon();

        if (_player == null) return;
        if (RPGDialogueManager.Instance != null && RPGDialogueManager.Instance.IsDialogueOpen)
            return;

        Vector3 doorTarget = hotelEntrancePoint != null ? hotelEntrancePoint.position : _hotelDoorWorldPos;
        Vector3 toDoor = _player.position - doorTarget;
        float dyDoor = Mathf.Abs(toDoor.y);
        toDoor.y = 0f;
        bool reachedDoor = (toDoor.magnitude <= entranceTriggerRadius && dyDoor <= 3.5f);

        Vector3 toTable = _player.position - _tableCenter;
        float dyTable = Mathf.Abs(toTable.y);
        toTable.y = 0f;
        bool reachedTable = (toTable.magnitude <= interiorTableTriggerRadius && dyTable <= 3.0f);

        if (reachedDoor || reachedTable)
        {
            StartHotelCutscene();
        }
    }

    public void StartHotelCutscene()
    {
        if (_cutsceneStarted || IsCutscenePlaying) return;
        ResolveSceneReferences();
        if (_player == null) return;

        _cutsceneStarted = true;
        _skipRequested = false;
        StartCoroutine(RunHotelCutsceneSequence());
    }

    // --------------------------------------------------------------------------
    // SCENE DISCOVERY, TABLE BOUNDS DETECTION & FLOOR SAFETY
    // --------------------------------------------------------------------------
    private void ResolveSceneReferences()
    {
        if (_player == null || !_player.gameObject.activeInHierarchy)
        {
#if UNITY_2023_1_OR_NEWER
            _tpc = FindFirstObjectByType<ThirdPersonController>();
#else
            _tpc = FindObjectOfType<ThirdPersonController>();
#endif
            if (_tpc != null)
            {
                _player = _tpc.transform;
                _charController = _tpc.GetComponent<CharacterController>();
                _playerAnimator = _tpc.GetComponentInChildren<Animator>();
                _starterInputs = _tpc.GetComponent<StarterAssetsInputs>();
            }
            else
            {
                var tagged = GameObject.FindGameObjectWithTag("Player");
                if (tagged != null)
                {
                    _player = tagged.transform;
                    _charController = _player.GetComponent<CharacterController>();
                    _playerAnimator = _player.GetComponentInChildren<Animator>();
                }
            }
        }

        if (_hotelRoot == null)
        {
            var hgo = GameObject.Find(hotelObjectName);
            if (hgo != null) _hotelRoot = hgo.transform;
        }

        if (_guild1 == null)
        {
            var g1 = GameObject.Find(guildMember1Name);
            if (g1 != null)
            {
                _guild1 = g1.transform;
                _guild1Npc = g1.GetComponent<NPCController>();
            }
        }

        if (_guild2 == null)
        {
            var g2 = GameObject.Find(guildMember2Name);
            if (g2 != null)
            {
                _guild2 = g2.transform;
                _guild2Npc = g2.GetComponent<NPCController>();
            }
        }

        Vector3 g1Pos = _guild1 != null ? _guild1.position : fallbackGuild1Pos;
        Vector3 g2Pos = _guild2 != null ? _guild2.position : fallbackGuild2Pos;
        _tableCenter = (g1Pos + g2Pos) * 0.5f;

        var walkerGo = GameObject.Find("TallA_F1_IdleWalker");
        Vector3 openRoomHint = walkerGo != null
            ? walkerGo.transform.position
            : new Vector3(-4.42f, 20.19f, -185.10f);
        float floorY = walkerGo != null ? walkerGo.transform.position.y : (Mathf.Min(g1Pos.y, g2Pos.y) - 0.14f);

        Vector3 tableAxis = g2Pos - g1Pos;
        tableAxis.y = 0f;
        if (tableAxis.sqrMagnitude < 0.01f) tableAxis = Vector3.forward;
        tableAxis.Normalize();

        Vector3 perpA = Vector3.Cross(Vector3.up, tableAxis).normalized;
        Vector3 perpB = -perpA;
        Vector3 toOpenRoom = openRoomHint - _tableCenter;
        toOpenRoom.y = 0f;
        _roomOpenDir = (Vector3.Dot(perpA, toOpenRoom) >= 0f) ? perpA : perpB;

        _flat1FloorPoint = new Vector3(_tableCenter.x, floorY, _tableCenter.z);
        DetectRealTableBounds(floorY);

        _hotelDoorWorldPos = hotelEntrancePoint != null ? hotelEntrancePoint.position : FindBestHotelEntrancePosition();

        if (hotelEntrancePoint == null)
        {
            var anchorGo = new GameObject("Hotel_Entrance_Trigger");
            anchorGo.transform.SetParent(transform, false);
            anchorGo.transform.position = _hotelDoorWorldPos;
            hotelEntrancePoint = anchorGo.transform;
        }

        if (_doorBeaconRoot == null)
            BuildDoorBeacon(_hotelDoorWorldPos);

        if (_brain == null && Camera.main != null)
            _brain = Camera.main.GetComponent<CinemachineBrain>();
    }

    private void DetectRealTableBounds(float floorY)
    {
        _detectedTableTopY = floorY + 0.78f;
        _detectedTableClearanceRadius = 1.85f;

        Collider[] hits = Physics.OverlapSphere(_tableCenter, 2.2f);
        float maxTableRadius = 0f;
        float bestTopY = _detectedTableTopY;
        bool foundTable = false;

        foreach (var col in hits)
        {
            if (col == null) continue;
            string n = col.name.ToLowerInvariant();
            string pn = col.transform.parent != null ? col.transform.parent.name.ToLowerInvariant() : "";
            if (n.Contains("table") || pn.Contains("table"))
            {
                Bounds b = col.bounds;
                float topY = b.max.y;
                if (topY > floorY + 0.45f && topY < floorY + 1.35f)
                {
                    bestTopY = topY;
                    float extentAlongOpen = Mathf.Abs(b.extents.x * _roomOpenDir.x) + Mathf.Abs(b.extents.z * _roomOpenDir.z);
                    Vector3 offsetFromCenter = b.center - _tableCenter;
                    offsetFromCenter.y = 0f;
                    float edgeDist = Vector3.Dot(offsetFromCenter, _roomOpenDir) + extentAlongOpen;
                    if (edgeDist > maxTableRadius) maxTableRadius = edgeDist;
                    foundTable = true;
                }
            }
        }

        if (foundTable)
        {
            _detectedTableTopY = bestTopY;
            _detectedTableClearanceRadius = Mathf.Clamp(maxTableRadius + 0.65f, 1.80f, 2.40f);
        }
    }

    private static bool IsFurnitureOrCharacterCollider(Collider col)
    {
        if (col == null) return true;
        if (col.GetComponentInParent<NPCController>() != null) return true;
        if (col.GetComponentInParent<ThirdPersonController>() != null) return true;

        Transform t = col.transform;
        for (int i = 0; i < 3 && t != null; i++, t = t.parent)
        {
            string n = t.name.ToLowerInvariant();
            if (n.Contains("table") || n.Contains("chair") || n.Contains("sofa") || n.Contains("prop_")
                || n.Contains("plate") || n.Contains("pot") || n.Contains("candle") || n.Contains("bread")
                || n.Contains("barrel") || n.Contains("cabinet") || n.Contains("bench") || n.Contains("stool")
                || n.Contains("waiter") || n.Contains("served"))
            {
                return true;
            }
        }
        return false;
    }

    private Vector3 SnapToFlat1Floor(Vector3 pos)
    {
        Vector3 origin = new Vector3(pos.x, _flat1FloorPoint.y + 1.5f, pos.z);
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 3.2f);
        float bestY = _flat1FloorPoint.y;
        float bestDiff = float.MaxValue;

        foreach (var hit in hits)
        {
            if (IsFurnitureOrCharacterCollider(hit.collider)) continue;
            float diff = Mathf.Abs(hit.point.y - _flat1FloorPoint.y);
            if (diff <= 0.35f && diff < bestDiff)
            {
                bestDiff = diff;
                bestY = hit.point.y;
            }
        }

        return new Vector3(pos.x, bestY, pos.z);
    }

    private Vector3 FindBestHotelEntrancePosition()
    {
        if (_hotelRoot != null)
        {
            Transform bestDoor = null;
            float bestScore = float.MaxValue;
            Vector3 refPos = _player != null ? _player.position : new Vector3(-45.34f, 8.5f, -212.6f);

            foreach (var tr in _hotelRoot.GetComponentsInChildren<Transform>(true))
            {
                if (tr.name.Contains("Door_A") || tr.name.Contains("Door_B"))
                {
                    float yPenalty = Mathf.Abs(tr.position.y - 20.0f) * 8f;
                    float dist = Vector3.Distance(tr.position, refPos) + yPenalty;
                    if (dist < bestScore)
                    {
                        bestScore = dist;
                        bestDoor = tr;
                    }
                }
            }

            if (bestDoor != null)
            {
                Vector3 p = bestDoor.position;
                if (Physics.Raycast(p + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 5f))
                    p.y = hit.point.y;
                return p;
            }
        }

        return new Vector3(-4.1f, 19.7f, -186.8f);
    }

    private void BuildDoorBeacon(Vector3 doorPos)
    {
        _doorBeaconRoot = new GameObject("Hotel_Entrance_GoldenRing");
        _doorBeaconRoot.transform.SetParent(transform, false);
        _doorBeaconRoot.transform.position = doorPos + Vector3.up * 0.14f;

        var lr = _doorBeaconRoot.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.positionCount = 40;
        lr.startWidth = 0.14f;
        lr.endWidth = 0.14f;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
        lr.material = new Material(sh);
        lr.startColor = new Color(0.98f, 0.80f, 0.28f, 0.92f);
        lr.endColor = new Color(0.98f, 0.80f, 0.28f, 0.92f);

        float r = 1.65f;
        for (int i = 0; i < 40; i++)
        {
            float ang = (i / 40f) * Mathf.PI * 2f;
            lr.SetPosition(i, new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r));
        }
    }

    private void AnimateDoorBeacon()
    {
        if (_doorBeaconRoot == null) return;
        bool visible = !_cutsceneStarted && !HasCompletedHotelCutscene;
        if (_doorBeaconRoot.activeSelf != visible)
            _doorBeaconRoot.SetActive(visible);
        if (!visible) return;

        Vector3 doorPos = hotelEntrancePoint != null ? hotelEntrancePoint.position : _hotelDoorWorldPos;
        _doorBeaconRoot.transform.position = doorPos + Vector3.up * 0.14f;
        float pulse = 1f + Mathf.Sin(Time.time * 3.5f) * 0.08f;
        _doorBeaconRoot.transform.localScale = new Vector3(pulse, 1f, pulse);
    }

    // --------------------------------------------------------------------------
    // ENSURE CAMERAS & WAITER PROPS EXIST (RESPECTS EDIT-MODE HIERARCHY!)
    // --------------------------------------------------------------------------
    private void EnsureCamerasReady()
    {
        Transform camFolder = transform.Find("Cameras");
        if (camFolder == null)
        {
            var go = new GameObject("Cameras");
            go.transform.SetParent(transform, false);
            camFolder = go.transform;
        }

        if (camWide == null)         camWide         = CreateRuntimeCamera(camFolder, "CM_Hotel_Wide", 46f);
        if (camOtsGuild1 == null)    camOtsGuild1    = CreateRuntimeCamera(camFolder, "CM_Hotel_OTS_Guild1", 38f);
        if (camOtsGuild2 == null)    camOtsGuild2    = CreateRuntimeCamera(camFolder, "CM_Hotel_OTS_Guild2", 38f);
        if (camHeroAsk == null)      camHeroAsk      = CreateRuntimeCamera(camFolder, "CM_Hotel_HeroAsk", 40f);
        if (camGuild2Answer == null) camGuild2Answer = CreateRuntimeCamera(camFolder, "CM_Hotel_Guild2Answer", 38f);

        // Cache exact user-placed transforms from Edit Mode so we can dolly subtly from YOUR placement!
        _wideOrigPos = camWide.transform.position;         _wideOrigRot = camWide.transform.rotation;
        _ots1OrigPos = camOtsGuild1.transform.position;    _ots1OrigRot = camOtsGuild1.transform.rotation;
        _ots2OrigPos = camOtsGuild2.transform.position;    _ots2OrigRot = camOtsGuild2.transform.rotation;
        _askOrigPos  = camHeroAsk.transform.position;      _askOrigRot  = camHeroAsk.transform.rotation;
        _ansOrigPos  = camGuild2Answer.transform.position; _ansOrigRot  = camGuild2Answer.transform.rotation;
    }

    private CinemachineCamera CreateRuntimeCamera(Transform parent, string camName, float fov)
    {
        var go = new GameObject(camName);
        go.transform.SetParent(parent, false);
        var vcam = go.AddComponent<CinemachineCamera>();
        vcam.Lens.FieldOfView = fov;
        vcam.Lens.NearClipPlane = 0.08f;
        vcam.Lens.FarClipPlane = 400f;
        vcam.Priority.Enabled = true;
        vcam.Priority.Value = 0;
        go.SetActive(false);
        return vcam;
    }

    private void EnsureWaiterPropsReady()
    {
        if (waiterTrayRoot != null && servedMealRoot != null)
        {
            waiterTrayRoot.SetActive(true);
            servedMealRoot.SetActive(true);
            servedMealRoot.transform.SetParent(waiterTrayRoot.transform, false);
            servedMealRoot.transform.localPosition = new Vector3(0f, 0.018f, 0f);
            servedMealRoot.transform.localRotation = Quaternion.identity;
            return;
        }

        Transform propsFolder = transform.Find("Waiter_ServingProps");
        if (propsFolder == null)
        {
            var go = new GameObject("Waiter_ServingProps");
            go.transform.SetParent(transform, false);
            propsFolder = go.transform;
        }

        Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        Material woodMat  = new Material(litShader) { color = new Color(0.42f, 0.25f, 0.13f, 1f) };
        Material clayMat  = new Material(litShader) { color = new Color(0.76f, 0.44f, 0.26f, 1f) };
        Material plateMat = new Material(litShader) { color = new Color(0.90f, 0.86f, 0.78f, 1f) };
        Material breadMat = new Material(litShader) { color = new Color(0.80f, 0.56f, 0.26f, 1f) };
        Material brassMat = new Material(litShader) { color = new Color(0.82f, 0.64f, 0.25f, 1f) };

        if (waiterTrayRoot == null)
        {
            waiterTrayRoot = new GameObject("Waiter_Tray");
            waiterTrayRoot.transform.SetParent(propsFolder, false);
            CreatePropPrimitive(PrimitiveType.Cylinder, "Tray_Platter", waiterTrayRoot.transform, Vector3.zero, new Vector3(0.42f, 0.014f, 0.42f), woodMat);
            CreatePropPrimitive(PrimitiveType.Cylinder, "Tray_BrassRim", waiterTrayRoot.transform, new Vector3(0f, 0.012f, 0f), new Vector3(0.44f, 0.008f, 0.44f), brassMat);
        }

        if (servedMealRoot == null)
        {
            servedMealRoot = new GameObject("Served_GuildMeal");
            servedMealRoot.transform.SetParent(waiterTrayRoot.transform, false);
            servedMealRoot.transform.localPosition = new Vector3(0f, 0.018f, 0f);
            CreatePropPrimitive(PrimitiveType.Sphere,   "Clay_PitcherBody", servedMealRoot.transform, new Vector3(-0.08f, 0.085f,  0.02f), new Vector3(0.11f,  0.15f,  0.11f),  clayMat);
            CreatePropPrimitive(PrimitiveType.Cylinder, "Clay_PitcherNeck", servedMealRoot.transform, new Vector3(-0.08f, 0.165f,  0.02f), new Vector3(0.055f, 0.045f, 0.055f), clayMat);
            CreatePropPrimitive(PrimitiveType.Cylinder, "Goblet_A",         servedMealRoot.transform, new Vector3( 0.07f, 0.055f,  0.08f), new Vector3(0.055f, 0.055f, 0.055f), brassMat);
            CreatePropPrimitive(PrimitiveType.Cylinder, "Goblet_B",         servedMealRoot.transform, new Vector3( 0.01f, 0.055f, -0.09f), new Vector3(0.055f, 0.055f, 0.055f), brassMat);
            CreatePropPrimitive(PrimitiveType.Cylinder, "Meal_Plate",       servedMealRoot.transform, new Vector3( 0.08f, 0.012f, -0.02f), new Vector3(0.18f,  0.012f, 0.18f),  plateMat);
            CreatePropPrimitive(PrimitiveType.Sphere,   "Meal_Bread",       servedMealRoot.transform, new Vector3( 0.08f, 0.042f, -0.02f), new Vector3(0.11f,  0.055f, 0.085f), breadMat);
        }

        waiterTrayRoot.SetActive(true);
        servedMealRoot.SetActive(true);
    }

    private static GameObject CreatePropPrimitive(PrimitiveType type, string name, Transform parent,
                                                  Vector3 localPos, Vector3 localScale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        var col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        var rend = go.GetComponent<Renderer>();
        if (rend != null && mat != null)
            rend.sharedMaterial = mat;
        return go;
    }

    private void AttachTrayInFrontOfHero(float forwardDist, float heightY)
    {
        if (waiterTrayRoot == null || _player == null) return;
        waiterTrayRoot.transform.position = _player.position + _player.forward * forwardDist + Vector3.up * heightY;
        waiterTrayRoot.transform.rotation = _player.rotation;
    }

    private void ActivateCutsceneCamera(CinemachineCamera activeCam, float blendSeconds)
    {
        if (_brain != null)
        {
            _brain.DefaultBlend = blendSeconds <= 0.01f
                ? new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f)
                : new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, blendSeconds);
        }

        CinemachineCamera[] all = { camWide, camOtsGuild1, camOtsGuild2, camHeroAsk, camGuild2Answer };
        foreach (var c in all)
        {
            if (c == null) continue;
            bool isTarget = (c == activeCam);
            c.Priority.Enabled = true;
            c.Priority.Value = isTarget ? Mathf.RoundToInt(cutsceneCameraPriority) : 0;
            c.gameObject.SetActive(isTarget);
        }
    }

    private void DeactivateAllCutsceneCameras(float blendBackSeconds)
    {
        if (_brain != null)
        {
            _brain.DefaultBlend = new CinemachineBlendDefinition(
                CinemachineBlendDefinition.Styles.EaseInOut,
                blendBackSeconds
            );
        }

        CinemachineCamera[] all = { camWide, camOtsGuild1, camOtsGuild2, camHeroAsk, camGuild2Answer };
        foreach (var c in all)
        {
            if (c == null) continue;
            c.Priority.Value = 0;
            c.gameObject.SetActive(false);
        }
    }

    private void PlaceCameraSafe(CinemachineCamera cam, Vector3 desiredPos, Vector3 lookTarget)
    {
        if (cam == null) return;

        Vector3 safePos = desiredPos;
        Vector3 dir = desiredPos - lookTarget;
        float dist = dir.magnitude;
        if (dist > 0.25f)
        {
            Vector3 dirNorm = dir / dist;
            Vector3 rayOrigin = lookTarget + dirNorm * 0.45f;
            float rayLen = dist - 0.45f;
            if (rayLen > 0.1f && Physics.Raycast(rayOrigin, dirNorm, out RaycastHit hit, rayLen))
            {
                if (!IsFurnitureOrCharacterCollider(hit.collider))
                    safePos = hit.point - dirNorm * 0.28f;
            }
        }

        cam.transform.position = safePos;
        Vector3 lookDir = lookTarget - safePos;
        if (lookDir.sqrMagnitude > 0.001f)
            cam.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
    }

    // --------------------------------------------------------------------------
    // MAIN 6-SHOT CUTSCENE COROUTINE (SERVE -> OVERHEAR -> PAUSE -> ASK -> ANSWER)
    // --------------------------------------------------------------------------
    private IEnumerator RunHotelCutsceneSequence()
    {
        IsCutscenePlaying = true;
        if (_doorBeaconRoot != null) _doorBeaconRoot.SetActive(false);

        if (_brain != null)
        {
            _origBlend = _brain.DefaultBlend;
            _cachedOrigBlend = true;
        }

        LockPlayerForCutscene(true);
        PauseGuildNpcsForCutscene(true);
        EnsureCamerasReady();
        EnsureWaiterPropsReady();

        if (_cineCanvas != null)
            _cineCanvas.gameObject.SetActive(true);

        yield return StartCoroutine(FadeScreen(0f, 1f, 0.35f));

        Vector3 g1Pos = _guild1 != null ? _guild1.position : fallbackGuild1Pos;
        Vector3 g2Pos = _guild2 != null ? _guild2.position : fallbackGuild2Pos;
        Vector3 g1Face = g1Pos + Vector3.up * 1.18f;
        Vector3 g2Face = g2Pos + Vector3.up * 1.18f;
        Vector3 tableMidLook = _tableCenter + Vector3.up * 1.02f;

        Vector3 tableAxis = g2Pos - g1Pos;
        tableAxis.y = 0f;
        if (tableAxis.sqrMagnitude < 0.01f) tableAxis = Vector3.forward;
        tableAxis.Normalize();

        float clearR = Mathf.Max(1.85f, _detectedTableClearanceRadius);

        // Use YOUR Edit-Mode Waypoints if assigned in the Hierarchy, otherwise safe auto-computed floor spots!
        Vector3 heroStart  = heroStartPoint  != null ? SnapToFlat1Floor(heroStartPoint.position)  : SnapToFlat1Floor(_tableCenter + _roomOpenDir * (clearR + 1.45f) - tableAxis * 0.45f);
        Vector3 heroServe  = heroServePoint  != null ? SnapToFlat1Floor(heroServePoint.position)  : SnapToFlat1Floor(_tableCenter + _roomOpenDir * clearR + tableAxis * 0.05f);
        Vector3 heroListen = heroListenPoint != null ? SnapToFlat1Floor(heroListenPoint.position) : SnapToFlat1Floor(_tableCenter + _roomOpenDir * (clearR + 0.70f) - tableAxis * 0.15f);
        Vector3 heroAsk    = heroAskPoint    != null ? SnapToFlat1Floor(heroAskPoint.position)    : SnapToFlat1Floor(_tableCenter + _roomOpenDir * (clearR + 0.10f) + tableAxis * 0.05f);
        Vector3 heroEnd    = heroEndPoint    != null ? SnapToFlat1Floor(heroEndPoint.position)    : SnapToFlat1Floor(_tableCenter + _roomOpenDir * (clearR + 0.45f) - tableAxis * 0.10f);

        Vector3 mealTarget = mealTableSpot != null
            ? mealTableSpot.position
            : new Vector3(_tableCenter.x, _detectedTableTopY + 0.01f, _tableCenter.z) + _roomOpenDir * 0.12f;

        bool usingPlacedCams = useSceneCamerasAsPlaced && _wideOrigPos.sqrMagnitude > 1f;

        // Place Player at Start spot carrying tray
        _player.position = heroStart;
        FaceFlat(_player, _tableCenter);
        AttachTrayInFrontOfHero(0.48f, 1.05f);

        Vector3 wideStart = usingPlacedCams ? _wideOrigPos : (_tableCenter + _roomOpenDir * (clearR + 1.95f) - tableAxis * 1.65f + Vector3.up * 1.95f);
        Vector3 wideEnd   = usingPlacedCams ? (_wideOrigPos + (_wideOrigRot * Vector3.forward) * subtleCameraDollyMeters) : (_tableCenter + _roomOpenDir * (clearR + 1.25f) - tableAxis * 1.15f + Vector3.up * 1.68f);
        if (usingPlacedCams) { camWide.transform.position = wideStart; camWide.transform.rotation = _wideOrigRot; }
        else PlaceCameraSafe(camWide, wideStart, tableMidLook);

        ActivateCutsceneCamera(camWide, 0f);

        SetLetterboxProgress(0f);
        StartCoroutine(AnimateLetterbox(0f, 1f, 0.55f));
        yield return StartCoroutine(FadeScreen(1f, 0f, 0.45f));

        // ======================================================================
        // SHOT 1: PLAYER SERVES FOOD & DRINK TO THE HUNTERS AT THE TABLE
        // ======================================================================
        ShowTopBanner(serveBannerTitle);
        ShowSubtitle(serveSpeaker, serveLineText);

        yield return StartCoroutine(RunServeWalkPhase(usingPlacedCams, _wideOrigRot, wideStart,
            Vector3.Lerp(wideStart, wideEnd, 0.55f), tableMidLook, heroStart, heroServe, 2.0f, carryingMeal: true));

        if (!_skipRequested && servedMealRoot != null)
        {
            Transform propsParent = transform.Find("Waiter_ServingProps") ?? transform;
            servedMealRoot.transform.SetParent(propsParent, true);
            Vector3 mealFrom = servedMealRoot.transform.position;
            Quaternion mealRotFrom = servedMealRoot.transform.rotation;
            Quaternion mealRotTo = Quaternion.LookRotation(tableAxis, Vector3.up);

            float tServe = 0f;
            float serveDur = 1.05f;
            while (tServe < serveDur && !_skipRequested)
            {
                tServe += Time.deltaTime;
                float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(tServe / serveDur));
                Vector3 arcPos = Vector3.Lerp(mealFrom, mealTarget, u);
                arcPos.y += Mathf.Sin(u * Mathf.PI) * 0.14f;
                servedMealRoot.transform.position = arcPos;
                servedMealRoot.transform.rotation = Quaternion.Slerp(mealRotFrom, mealRotTo, u);

                AttachTrayInFrontOfHero(0.48f + 0.10f * Mathf.Sin(u * Mathf.PI), 1.05f - 0.10f * Mathf.Sin(u * Mathf.PI));
                Vector3 cPos = Vector3.Lerp(Vector3.Lerp(wideStart, wideEnd, 0.55f), Vector3.Lerp(wideStart, wideEnd, 0.80f), u);
                if (usingPlacedCams) camWide.transform.position = cPos;
                else PlaceCameraSafe(camWide, cPos, tableMidLook);
                yield return null;
            }
            servedMealRoot.transform.position = mealTarget;
            servedMealRoot.transform.rotation = mealRotTo;
            PlayUiSfx(_clipUiSelect, 0.50f);
        }

        if (!_skipRequested)
        {
            HideSubtitle();
            yield return StartCoroutine(RunServeWalkPhase(usingPlacedCams, _wideOrigRot,
                Vector3.Lerp(wideStart, wideEnd, 0.80f), wideEnd, tableMidLook, heroServe, heroListen, 1.4f, carryingMeal: false));
        }

        // ======================================================================
        // SHOT 2: OTS GUILD MEMBER 1 SPEAKS — PLAYER OVERHEARS
        // ======================================================================
        if (!_skipRequested)
        {
            HideTopBanner();
            Vector3 ots1Start = usingPlacedCams ? _ots1OrigPos : (g2Pos + _roomOpenDir * 0.90f + tableAxis * 0.35f + Vector3.up * 1.38f);
            Vector3 ots1End   = usingPlacedCams ? (_ots1OrigPos + (_ots1OrigRot * Vector3.forward) * subtleCameraDollyMeters) : (g2Pos + _roomOpenDir * 0.68f + tableAxis * 0.15f + Vector3.up * 1.34f);
            if (usingPlacedCams) { camOtsGuild1.transform.position = ots1Start; camOtsGuild1.transform.rotation = _ots1OrigRot; }
            else PlaceCameraSafe(camOtsGuild1, ots1Start, g1Face);
            ActivateCutsceneCamera(camOtsGuild1, 0f);

            ShowSubtitle(guild1Speaker, guild1LineText);
            float dur1 = PlayVoiceClip(clipGuild1, 7.65f) + 0.35f;

            yield return StartCoroutine(DollyCameraAndAnimate(camOtsGuild1, usingPlacedCams, ots1Start, ots1End, g1Face, dur1, () =>
            {
                FaceFlatSmooth(_player, g1Pos, 3.5f);
                AttachTrayInFrontOfHero(0.42f, 0.96f);
            }));
        }

        // ======================================================================
        // SHOT 3: OTS GUILD MEMBER 2 SPEAKS — CONVERSATION FINISHES
        // ======================================================================
        if (!_skipRequested)
        {
            Vector3 ots2Start = usingPlacedCams ? _ots2OrigPos : (g1Pos + _roomOpenDir * 0.90f - tableAxis * 0.35f + Vector3.up * 1.38f);
            Vector3 ots2End   = usingPlacedCams ? (_ots2OrigPos + (_ots2OrigRot * Vector3.forward) * subtleCameraDollyMeters) : (g1Pos + _roomOpenDir * 0.68f - tableAxis * 0.15f + Vector3.up * 1.34f);
            if (usingPlacedCams) { camOtsGuild2.transform.position = ots2Start; camOtsGuild2.transform.rotation = _ots2OrigRot; }
            else PlaceCameraSafe(camOtsGuild2, ots2Start, g2Face);
            ActivateCutsceneCamera(camOtsGuild2, 0f);

            ShowSubtitle(guild2Speaker, guild2LineText);
            float dur2 = PlayVoiceClip(clipGuild2, 9.00f) + 0.40f;

            yield return StartCoroutine(DollyCameraAndAnimate(camOtsGuild2, usingPlacedCams, ots2Start, ots2End, g2Face, dur2, () =>
            {
                FaceFlatSmooth(_player, g2Pos, 3.5f);
                AttachTrayInFrontOfHero(0.42f, 0.96f);
            }));

            HideSubtitle();
            yield return StartCoroutine(WaitUninterrupted(pauseAfterGuildTalkSeconds));
        }

        // ======================================================================
        // SHOT 4: AFTER CONVERSATION STOPS -> PLAYER STEPS UP & ASKS CONDITIONS
        // ======================================================================
        if (!_skipRequested)
        {
            PlayUiSfx(_clipUiSelect, 0.72f);

            Vector3 heroHeadLook = heroAsk + Vector3.up * 1.48f;
            Vector3 cam4Start = usingPlacedCams ? _askOrigPos : (_tableCenter - _roomOpenDir * 0.75f - tableAxis * 0.55f + Vector3.up * 1.48f);
            Vector3 cam4End   = usingPlacedCams ? (_askOrigPos + (_askOrigRot * Vector3.forward) * subtleCameraDollyMeters) : (_tableCenter - _roomOpenDir * 0.55f - tableAxis * 0.35f + Vector3.up * 1.44f);
            if (usingPlacedCams) { camHeroAsk.transform.position = cam4Start; camHeroAsk.transform.rotation = _askOrigRot; }
            else PlaceCameraSafe(camHeroAsk, cam4Start, heroHeadLook);
            ActivateCutsceneCamera(camHeroAsk, 0.25f);

            ShowTopBanner(askBannerTitle);
            ShowSubtitle(heroSpeaker, heroAskLineText);

            yield return StartCoroutine(WalkPlayerSmooth(_player.position, heroAsk, 0.85f, _tableCenter, withTray: true));
            float dur3 = PlayVoiceClip(clipHeroAsk, 6.59f) + 0.35f;

            yield return StartCoroutine(DollyCameraAndAnimate(camHeroAsk, usingPlacedCams, cam4Start, cam4End, heroHeadLook, dur3, () =>
            {
                FaceFlatSmooth(_player, g2Pos, 4f);
                AttachTrayInFrontOfHero(0.42f, 0.95f);
                if (_guild1 != null) FaceFlatSmooth(_guild1, _player.position, 4.5f);
                if (_guild2 != null) FaceFlatSmooth(_guild2, _player.position, 4.5f);
            }));
        }

        // ======================================================================
        // SHOT 5: GUILD MEMBER 2 ANSWERS & EXPLAINS CONDITIONS
        // ======================================================================
        if (!_skipRequested)
        {
            HideTopBanner();
            Vector3 look5 = Vector3.Lerp(g2Face, _tableCenter + Vector3.up * 1.15f, 0.22f);
            Vector3 cam5Start = usingPlacedCams ? _ansOrigPos : (g1Pos + _roomOpenDir * 0.98f - tableAxis * 0.25f + Vector3.up * 1.48f);
            Vector3 cam5End   = usingPlacedCams ? (_ansOrigPos + (_ansOrigRot * Vector3.forward) * subtleCameraDollyMeters) : (g1Pos + _roomOpenDir * 0.68f + tableAxis * 0.08f + Vector3.up * 1.40f);
            if (usingPlacedCams) { camGuild2Answer.transform.position = cam5Start; camGuild2Answer.transform.rotation = _ansOrigRot; }
            else PlaceCameraSafe(camGuild2Answer, cam5Start, look5);
            ActivateCutsceneCamera(camGuild2Answer, 0.20f);

            ShowSubtitle(guild2Speaker, guild2AnswerLineText);
            float dur4 = PlayVoiceClip(clipGuild2Answer, 14.48f) + 0.45f;

            yield return StartCoroutine(DollyCameraAndAnimate(camGuild2Answer, usingPlacedCams, cam5Start, cam5End, look5, dur4, () =>
            {
                FaceFlatSmooth(_player, g2Pos, 3.5f);
                AttachTrayInFrontOfHero(0.42f, 0.95f);
                if (_guild2 != null) FaceFlatSmooth(_guild2, _player.position, 4.0f);
                if (_guild1 != null) FaceFlatSmooth(_guild1, Vector3.Lerp(g2Pos, _player.position, 0.5f), 2.5f);
            }));
        }

        // ======================================================================
        // SHOT 6: CLEAN BLEND BACK TO GAMEPLAY ON VERIFIED FLAT 1 FLOOR
        // ======================================================================
        StopVoices();
        HideSubtitle();
        HideTopBanner();

        if (waiterTrayRoot != null)
            waiterTrayRoot.SetActive(false);

        _player.position = heroEnd;
        FaceFlat(_player, heroEnd + _roomOpenDir);
        SetPlayerWalkAnim(0f);

        float blendDuration = _skipRequested ? 0.45f : 1.35f;
        DeactivateAllCutsceneCameras(blendDuration);
        PlayUiSfx(_clipUiSelect, 0.65f);
        yield return StartCoroutine(AnimateLetterbox(1f, 0f, Mathf.Min(0.65f, blendDuration)));

        if (!_skipRequested && blendDuration > 0.65f)
            yield return new WaitForSeconds(blendDuration - 0.65f);

        if (_cineCanvas != null)
            _cineCanvas.gameObject.SetActive(false);

        if (_brain != null && _cachedOrigBlend)
            _brain.DefaultBlend = _origBlend;

        PauseGuildNpcsForCutscene(false);
        LockPlayerForCutscene(false);

        IsCutscenePlaying = false;
        HasCompletedHotelCutscene = true;

        if (CityNPCInteractionSystem.Instance != null)
            CityNPCInteractionSystem.Instance.ResumeStoryChainAfterHotelCutscene();
    }

    private IEnumerator RunServeWalkPhase(bool usingPlacedCams, Quaternion placedRot, Vector3 camStart, Vector3 camEnd,
                                          Vector3 lookTarget, Vector3 walkFrom, Vector3 walkTo, float duration, bool carryingMeal)
    {
        float t = 0f;
        while (t < duration && !_skipRequested)
        {
            t += Time.deltaTime;
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(0.01f, duration)));

            Vector3 cPos = Vector3.Lerp(camStart, camEnd, u);
            if (usingPlacedCams) { camWide.transform.position = cPos; camWide.transform.rotation = placedRot; }
            else PlaceCameraSafe(camWide, cPos, lookTarget);

            _player.position = SnapToFlat1Floor(Vector3.Lerp(walkFrom, walkTo, u));
            FaceFlatSmooth(_player, carryingMeal ? _tableCenter : (walkTo + (walkTo - walkFrom) * 0.25f), 6.5f);
            SetPlayerWalkAnim(heroWalkSpeed);
            AttachTrayInFrontOfHero(carryingMeal ? 0.48f : 0.42f, carryingMeal ? 1.05f : 0.96f);
            yield return null;
        }
        if (!_skipRequested)
        {
            _player.position = SnapToFlat1Floor(walkTo);
            FaceFlat(_player, _tableCenter);
            AttachTrayInFrontOfHero(carryingMeal ? 0.48f : 0.42f, carryingMeal ? 1.05f : 0.96f);
        }
        SetPlayerWalkAnim(0f);
    }

    private IEnumerator WalkPlayerSmooth(Vector3 fromPos, Vector3 toPos, float duration, Vector3 lookAtAfter, bool withTray)
    {
        float t = 0f;
        while (t < duration && !_skipRequested)
        {
            t += Time.deltaTime;
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(0.01f, duration)));
            _player.position = SnapToFlat1Floor(Vector3.Lerp(fromPos, toPos, u));
            FaceFlatSmooth(_player, lookAtAfter, 7f);
            SetPlayerWalkAnim(heroWalkSpeed);
            if (withTray) AttachTrayInFrontOfHero(0.42f, 0.96f);
            yield return null;
        }
        if (!_skipRequested)
            _player.position = SnapToFlat1Floor(toPos);
        SetPlayerWalkAnim(0f);
    }

    private IEnumerator WaitUninterrupted(float seconds)
    {
        float t = 0f;
        while (t < seconds && !_skipRequested)
        {
            t += Time.deltaTime;
            yield return null;
        }
    }

    private IEnumerator DollyCameraAndAnimate(CinemachineCamera cam, bool usingPlacedCams,
                                              Vector3 camStart, Vector3 camEnd, Vector3 lookTarget,
                                              float duration, System.Action perFrameTick)
    {
        float t = 0f;
        while (t < duration && !_skipRequested)
        {
            t += Time.deltaTime;
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(0.01f, duration)));
            Vector3 cPos = Vector3.Lerp(camStart, camEnd, u);
            if (usingPlacedCams) cam.transform.position = cPos;
            else PlaceCameraSafe(cam, cPos, lookTarget);
            perFrameTick?.Invoke();
            yield return null;
        }
    }

    // --------------------------------------------------------------------------
    // PLAYER & NPC STATE
    // --------------------------------------------------------------------------
    private void LockPlayerForCutscene(bool locked)
    {
        if (_tpc != null) _tpc.SetDialogueLocked(locked);
        if (_charController != null) _charController.enabled = !locked;
        if (_starterInputs != null && locked)
        {
            _starterInputs.move = Vector2.zero;
            _starterInputs.look = Vector2.zero;
            _starterInputs.jump = false;
            _starterInputs.sprint = false;
        }
        if (!locked) SetPlayerWalkAnim(0f);
    }

    private void SetPlayerWalkAnim(float speed)
    {
        if (_playerAnimator == null) return;
        _playerAnimator.SetFloat(AnimIDSpeed, speed);
        _playerAnimator.SetFloat(AnimIDMotionSpeed, speed > 0.05f ? 1f : 0f);
        _playerAnimator.SetBool(AnimIDGrounded, true);
    }

    private void PauseGuildNpcsForCutscene(bool pause)
    {
        if (pause)
        {
            if (_guild1 != null) _guild1OrigRot = _guild1.rotation;
            if (_guild2 != null) _guild2OrigRot = _guild2.rotation;
            if (_guild1Npc != null) { _guild1WasStationary = _guild1Npc.isStationaryAmbient; _guild1Npc.isStationaryAmbient = true; _guild1Npc.enabled = false; }
            if (_guild2Npc != null) { _guild2WasStationary = _guild2Npc.isStationaryAmbient; _guild2Npc.isStationaryAmbient = true; _guild2Npc.enabled = false; }
        }
        else
        {
            if (_guild1 != null) _guild1.rotation = _guild1OrigRot;
            if (_guild2 != null) _guild2.rotation = _guild2OrigRot;
            if (_guild1Npc != null) { _guild1Npc.isStationaryAmbient = _guild1WasStationary; _guild1Npc.enabled = true; }
            if (_guild2Npc != null) { _guild2Npc.isStationaryAmbient = _guild2WasStationary; _guild2Npc.enabled = true; }
        }
    }

    private void FaceFlat(Transform who, Vector3 targetPos)
    {
        if (who == null) return;
        Vector3 d = targetPos - who.position;
        d.y = 0f;
        if (d.sqrMagnitude > 0.001f)
            who.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
    }

    private void FaceFlatSmooth(Transform who, Vector3 targetPos, float speed)
    {
        if (who == null) return;
        Vector3 d = targetPos - who.position;
        d.y = 0f;
        if (d.sqrMagnitude > 0.001f)
            who.rotation = Quaternion.Slerp(who.rotation, Quaternion.LookRotation(d.normalized, Vector3.up), Time.deltaTime * speed);
    }

    // --------------------------------------------------------------------------
    // AUDIO
    // --------------------------------------------------------------------------
    private void SetupAudioSources()
    {
        _voiceSource = gameObject.AddComponent<AudioSource>();
        _voiceSource.playOnAwake = false;
        _voiceSource.spatialBlend = 0f;
        _voiceSource.volume = 1.0f;

        _sfxSource = gameObject.AddComponent<AudioSource>();
        _sfxSource.playOnAwake = false;
        _sfxSource.spatialBlend = 0f;
        _sfxSource.volume = 0.75f;
    }

    private void LoadMissingVoiceClips()
    {
        if (clipGuild1 == null)       clipGuild1       = Resources.Load<AudioClip>(VoiceFolder + "t1_guild1");
        if (clipGuild2 == null)       clipGuild2       = Resources.Load<AudioClip>(VoiceFolder + "t2_guild2");
        if (clipHeroAsk == null)      clipHeroAsk      = Resources.Load<AudioClip>(VoiceFolder + "t3_player_ask");
        if (clipGuild2Answer == null) clipGuild2Answer = Resources.Load<AudioClip>(VoiceFolder + "t4_guild2_answer");
        _clipUiSelect = Resources.Load<AudioClip>(SelectSfxPath);
    }

    private float PlayVoiceClip(AudioClip clip, float fallbackSeconds)
    {
        if (_voiceSource == null) return fallbackSeconds;
        _voiceSource.Stop();
        if (clip != null)
        {
            _voiceSource.clip = clip;
            _voiceSource.Play();
            return Mathf.Max(1.5f, clip.length);
        }
        return fallbackSeconds;
    }

    private void StopVoices() { if (_voiceSource != null) _voiceSource.Stop(); }
    private void PlayUiSfx(AudioClip clip, float volume) { if (_sfxSource != null && clip != null) _sfxSource.PlayOneShot(clip, volume); }

    // --------------------------------------------------------------------------
    // CINEMATIC LETTERBOX + RPG SUBTITLE UI
    // --------------------------------------------------------------------------
    private void BuildCinematicUI()
    {
        var canvasGo = new GameObject("HotelCutscene_Canvas");
        canvasGo.transform.SetParent(transform, false);
        _cineCanvas = canvasGo.AddComponent<Canvas>();
        _cineCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _cineCanvas.sortingOrder = 160;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        _topBar = CreateLetterboxBar(canvasGo.transform, "Letterbox_Top", true);
        _bottomBar = CreateLetterboxBar(canvasGo.transform, "Letterbox_Bottom", false);

        var bannerGo = new GameObject("Cutscene_Banner");
        bannerGo.transform.SetParent(canvasGo.transform, false);
        var bannerRt = bannerGo.AddComponent<RectTransform>();
        bannerRt.anchorMin = new Vector2(0.5f, 1f);
        bannerRt.anchorMax = new Vector2(0.5f, 1f);
        bannerRt.pivot = new Vector2(0.5f, 1f);
        bannerRt.anchoredPosition = new Vector2(0f, -34f);
        bannerRt.sizeDelta = new Vector2(860f, 52f);
        _bannerGroup = bannerGo.AddComponent<CanvasGroup>();
        _bannerGroup.alpha = 0f;

        _bannerStageText = CreateTMP(bannerGo.transform, "BannerText", "", 22, TextAlignmentOptions.Center,
            new Color(0.95f, 0.82f, 0.44f, 1f), FontStyles.Bold);
        StretchFull(_bannerStageText.rectTransform);

        var subRoot = new GameObject("Cutscene_SubtitleRoot");
        subRoot.transform.SetParent(canvasGo.transform, false);
        var subRt = subRoot.AddComponent<RectTransform>();
        subRt.anchorMin = new Vector2(0.5f, 0f);
        subRt.anchorMax = new Vector2(0.5f, 0f);
        subRt.pivot = new Vector2(0.5f, 0f);
        subRt.anchoredPosition = new Vector2(0f, 18f);
        subRt.sizeDelta = new Vector2(1380f, 118f);
        _subtitleGroup = subRoot.AddComponent<CanvasGroup>();
        _subtitleGroup.alpha = 0f;

        var panelImg = subRoot.AddComponent<Image>();
        var panelSprite = Resources.Load<Sprite>(PanelSpritePath);
        if (panelSprite != null) { panelImg.sprite = panelSprite; panelImg.type = Image.Type.Sliced; panelImg.color = new Color(0.96f, 0.96f, 0.98f, 0.94f); }
        else panelImg.color = new Color(0.06f, 0.08f, 0.14f, 0.88f);

        var nameGo = new GameObject("SpeakerNameplate");
        nameGo.transform.SetParent(subRoot.transform, false);
        var nameRt = nameGo.AddComponent<RectTransform>();
        nameRt.anchorMin = new Vector2(0f, 1f);
        nameRt.anchorMax = new Vector2(0f, 1f);
        nameRt.pivot = new Vector2(0f, 0.5f);
        nameRt.anchoredPosition = new Vector2(36f, 2f);
        nameRt.sizeDelta = new Vector2(330f, 44f);
        var nameImg = nameGo.AddComponent<Image>();
        var nameSprite = Resources.Load<Sprite>(NameplateSpritePath);
        if (nameSprite != null) { nameImg.sprite = nameSprite; nameImg.type = Image.Type.Sliced; }
        else nameImg.color = new Color(0.11f, 0.15f, 0.25f, 0.96f);

        _speakerText = CreateTMP(nameGo.transform, "SpeakerLabel", "GUILD MEMBER 1", 21,
            TextAlignmentOptions.Center, new Color(0.96f, 0.83f, 0.45f, 1f), FontStyles.Bold);
        StretchFull(_speakerText.rectTransform);

        _subtitleText = CreateTMP(subRoot.transform, "SubtitleBody", "", 27,
            TextAlignmentOptions.MidlineLeft, new Color(0.96f, 0.95f, 0.92f, 1f), FontStyles.Normal);
        var bodyRt = _subtitleText.rectTransform;
        bodyRt.anchorMin = Vector2.zero;
        bodyRt.anchorMax = Vector2.one;
        bodyRt.offsetMin = new Vector2(44f, 12f);
        bodyRt.offsetMax = new Vector2(-44f, -20f);

        var skipGo = new GameObject("SkipHint");
        skipGo.transform.SetParent(canvasGo.transform, false);
        var skipRt = skipGo.AddComponent<RectTransform>();
        skipRt.anchorMin = new Vector2(1f, 0f);
        skipRt.anchorMax = new Vector2(1f, 0f);
        skipRt.pivot = new Vector2(1f, 0f);
        skipRt.anchoredPosition = new Vector2(-30f, 14f);
        skipRt.sizeDelta = new Vector2(320f, 34f);
        _skipHintText = CreateTMP(skipGo.transform, "SkipText", "[SPACE / ESC]  Skip Cutscene", 18,
            TextAlignmentOptions.Right, new Color(0.84f, 0.78f, 0.62f, 0.78f), FontStyles.Normal);
        StretchFull(_skipHintText.rectTransform);

        var fadeGo = new GameObject("FadeOverlay");
        fadeGo.transform.SetParent(canvasGo.transform, false);
        _fadeOverlay = fadeGo.AddComponent<Image>();
        _fadeOverlay.color = new Color(0f, 0f, 0f, 0f);
        _fadeOverlay.raycastTarget = false;
        StretchFull(_fadeOverlay.rectTransform);

        canvasGo.SetActive(false);
    }

    private RectTransform CreateLetterboxBar(Transform parent, string name, bool isTop)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = new Color(0.02f, 0.02f, 0.03f, 0.96f);
        img.raycastTarget = false;

        var rt = img.rectTransform;
        rt.anchorMin = isTop ? new Vector2(0f, 1f) : new Vector2(0f, 0f);
        rt.anchorMax = isTop ? new Vector2(1f, 1f) : new Vector2(1f, 0f);
        rt.pivot = isTop ? new Vector2(0.5f, 1f) : new Vector2(0.5f, 0f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(0f, 0f);
        return rt;
    }

    private void SetLetterboxProgress(float progress01)
    {
        float h = 1080f * letterboxHeightFraction * Mathf.Clamp01(progress01);
        if (_topBar != null) _topBar.sizeDelta = new Vector2(0f, h);
        if (_bottomBar != null) _bottomBar.sizeDelta = new Vector2(0f, h);
    }

    private IEnumerator AnimateLetterbox(float from, float to, float duration)
    {
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(0.01f, duration)));
            SetLetterboxProgress(Mathf.Lerp(from, to, u));
            yield return null;
        }
        SetLetterboxProgress(to);
    }

    private IEnumerator FadeScreen(float fromAlpha, float toAlpha, float duration)
    {
        if (_fadeOverlay == null) yield break;
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            float a = Mathf.Lerp(fromAlpha, toAlpha, Mathf.Clamp01(t / Mathf.Max(0.01f, duration)));
            _fadeOverlay.color = new Color(0f, 0f, 0f, a);
            yield return null;
        }
        _fadeOverlay.color = new Color(0f, 0f, 0f, toAlpha);
    }

    private void ShowSubtitle(string speaker, string body)
    {
        if (_speakerText != null) _speakerText.text = speaker;
        if (_subtitleText != null) _subtitleText.text = body;
        if (_subtitleGroup != null) _subtitleGroup.alpha = 1f;
    }

    private void HideSubtitle() { if (_subtitleGroup != null) _subtitleGroup.alpha = 0f; }
    private void ShowTopBanner(string title) { if (_bannerStageText != null) _bannerStageText.text = title; if (_bannerGroup != null) _bannerGroup.alpha = 1f; }
    private void HideTopBanner() { if (_bannerGroup != null) _bannerGroup.alpha = 0f; }

    private static TextMeshProUGUI CreateTMP(Transform parent, string name, string text, int fontSize,
                                             TextAlignmentOptions align, Color color, FontStyles style)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.alignment = align;
        tmp.color = color;
        tmp.fontStyle = style;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private static bool WasSkipPressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame))
            return true;
        return false;
#else
        return Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Escape);
#endif
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        // Visualize the editable Hotel entrance trigger + Player serving path in Scene View!
        if (hotelEntrancePoint != null)
        {
            Gizmos.color = new Color(1f, 0.82f, 0.25f, 0.85f);
            Gizmos.DrawWireSphere(hotelEntrancePoint.position, entranceTriggerRadius);
        }

        Transform[] path = { heroStartPoint, heroServePoint, heroListenPoint, heroAskPoint, heroEndPoint };
        Color[] cols = { Color.cyan, Color.green, Color.yellow, new Color(1f, 0.55f, 0.1f), Color.magenta };
        for (int i = 0; i < path.Length; i++)
        {
            if (path[i] == null) continue;
            Gizmos.color = cols[i];
            Gizmos.DrawSphere(path[i].position + Vector3.up * 0.2f, 0.18f);
            if (i > 0 && path[i - 1] != null)
                Gizmos.DrawLine(path[i - 1].position + Vector3.up * 0.2f, path[i].position + Vector3.up * 0.2f);
        }

        if (mealTableSpot != null)
        {
            Gizmos.color = new Color(1f, 0.4f, 0.2f, 0.9f);
            Gizmos.DrawWireCube(mealTableSpot.position + Vector3.up * 0.08f, new Vector3(0.35f, 0.16f, 0.35f));
        }
    }
#endif
}
