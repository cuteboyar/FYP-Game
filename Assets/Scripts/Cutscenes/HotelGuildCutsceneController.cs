using System.Collections;
using StarterAssets;
using TMPro;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Clean, 100% Unity Timeline-driven Hotel / Restaurant Cutscene Controller (Gamesoft Studio style!).
///
/// How it works (super easy to edit directly in Unity's Timeline window!):
/// 1) On Play, locks the Hotel / Restaurant (Bld_Tall_A_Interior_A) as your active golden GPS objective.
/// 2) When the Player reaches Hotel_Entrance_Trigger (or enters Flat 1), locks player controls,
///    slides in cinema letterbox bars, and calls PlayableDirector.Play() on TL_HotelGuildCutscene.playable!
/// 3) Unity Timeline visually drives:
///      - Track 1 (Cinemachine Cameras): All 5 camera cuts & blends
///      - Track 2 (Player Action): Real Walk & Idle animations + Movement Path Override Track
///      - Track 3 (Waiter Meal Serving): Food & clay pitcher placed onto the Guild table
///      - Track 4 (Waiter Tray Active): Turns Waiter Tray ON/OFF automatically
///      - Track 5 (Cutscene Voices): All 4 spoken voice WAV clips
///      - Track 6 (Subtitles & Events): Signal Emitters calling the public methods below!
/// 4) When PlayableDirector finishes (or player presses SPACE/ESC to skip), cleanly unlocks the Player
///    on Hero_EndPoint (strictly on the Flat 1 floor) and hands off to the city mission chain!
/// </summary>
[RequireComponent(typeof(PlayableDirector))]
public class HotelGuildCutsceneController : MonoBehaviour
{
    public static HotelGuildCutsceneController Instance { get; private set; }
    public static bool IsCutscenePlaying { get; private set; }
    public static bool HasCompletedHotelCutscene { get; private set; }

    [Header("1. Timeline Director (Driven Visually in Window > Sequencing > Timeline!)")]
    public PlayableDirector playableDirector;

    [Header("2. Scene Targets & Trigger")]
    public string hotelObjectName = "Bld_Tall_A_Interior_A";
    public string guildMember1Name = "TallA_F1_SitTalk_A";
    public string guildMember2Name = "TallA_F1_SitTalk_B";
    public float entranceTriggerRadius = 4.2f;
    public float interiorTableTriggerRadius = 5.6f;

    [Header("3. Editable Waypoints & Props (Drag in Scene View!)")]
    public Transform hotelEntrancePoint;
    public Transform heroStartPoint;
    public Transform heroServePoint;
    public Transform heroListenPoint;
    public Transform heroAskPoint;
    public Transform heroEndPoint;
    public Transform mealTableSpot;
    public GameObject waiterTrayRoot;
    public GameObject servedMealRoot;

    [Header("4. Editable Cutscene Subtitles (Called by Timeline Signal Track!)")]
    public string serveBannerTitle = "SUN TEMPLE HOTEL  —  SERVING THE GUILD TABLE";
    public string serveSpeaker = "WAITER  (YOU)";
    [TextArea(2, 3)] public string serveLineText = "Here are your drinks and fresh bread, sirs. Enjoy your meal.";

    public string guild1Speaker = "GUILD MEMBER 1";
    [TextArea(2, 3)] public string guild1LineText = "Did you hear? Our Mayor at the Guild Hall is looking for a new Hunter — someone who actually has the ability to become one.";

    public string guild2Speaker = "GUILD MEMBER 2";
    [TextArea(2, 3)] public string guild2LineText = "Yeah, I heard about it! Strange Rifts are appearing near the ruins, and the Guild is opening recruitment to anyone brave enough.";

    public string askBannerTitle = "ASKING THE GUILD MEMBERS";
    public string heroSpeaker = "HUNTER  (YOU)";
    [TextArea(2, 3)] public string heroAskLineText = "Excuse me... I couldn't help overhearing. What are the conditions to become a Guild member and a Hunter?";

    [TextArea(2, 4)] public string guild2AnswerLineText = "You want to be a Hunter, waiter? Head up to the Mayor's Guild Hall at the Sun Temple! You'll have to pass a Guild aptitude trial and survive real combat training — pass that, and the Mayor will grant you your Hunter rank.";

    [Header("5. Cinematic Settings")]
    public float letterboxHeightFraction = 0.115f;
    public bool allowSkipCutscene = true;

    private Transform _player;
    private ThirdPersonController _tpc;
    private CharacterController _charController;
    private Animator _playerAnimator;
    private StarterAssetsInputs _starterInputs;
    private bool _prevApplyRootMotion;

    private static readonly int AnimIDSpeed = Animator.StringToHash("Speed");
    private static readonly int AnimIDMotionSpeed = Animator.StringToHash("MotionSpeed");
    private static readonly int AnimIDGrounded = Animator.StringToHash("Grounded");

    private Transform _guild1;
    private Transform _guild2;
    private NPCController _guild1Npc;
    private NPCController _guild2Npc;
    private Quaternion _guild1OrigRot;
    private Quaternion _guild2OrigRot;
    private bool _guild1WasStationary;
    private bool _guild2WasStationary;
    private bool _guildLookingAtHero;

    private Vector3 _tableCenter;
    private Vector3 _hotelDoorWorldPos;
    private float _flat1FloorY = 20.19f;

    // UI
    private Canvas _cineCanvas;
    private RectTransform _topBar;
    private RectTransform _bottomBar;
    private Image _fadeOverlay;
    private CanvasGroup _subtitleGroup;
    private TextMeshProUGUI _speakerText;
    private TextMeshProUGUI _subtitleText;
    private CanvasGroup _bannerGroup;
    private TextMeshProUGUI _bannerStageText;
    private GameObject _doorBeaconRoot;
    private AudioSource _sfxSource;
    private AudioClip _clipUiSelect;

    private bool _cutsceneStarted;
    private bool _objectiveLocked;
    private float _nextResolveTime;

    private const string SelectSfxPath = "Audio/UI/UI_Dialogue_Select";
    private const string PanelSpritePath = "UI/Dialogue/UI_DialogueBox_Panel";
    private const string NameplateSpritePath = "UI/Dialogue/UI_DialogueBox_Nameplate";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void OnAfterSceneLoad()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        IsCutscenePlaying = false;
        HasCompletedHotelCutscene = false;
    }

    private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        IsCutscenePlaying = false;
        HasCompletedHotelCutscene = false;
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

        if (playableDirector == null)
            playableDirector = GetComponent<PlayableDirector>();

        if (playableDirector != null)
        {
            playableDirector.playOnAwake = false;
            playableDirector.stopped += OnTimelineStopped;
        }

        _sfxSource = gameObject.AddComponent<AudioSource>();
        _sfxSource.playOnAwake = false;
        _sfxSource.spatialBlend = 0f;
        _clipUiSelect = Resources.Load<AudioClip>(SelectSfxPath);

        BuildCinematicUI();

        // Hide tray & meal until Timeline activates them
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
        if (playableDirector != null)
            playableDirector.stopped -= OnTimelineStopped;
        if (Instance == this)
        {
            IsCutscenePlaying = false;
            Instance = null;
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
                SkipCutscene();
            return;
        }

        if (_cutsceneStarted || HasCompletedHotelCutscene) return;

        if (_player == null && Time.time >= _nextResolveTime)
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

        Vector3 doorPos = hotelEntrancePoint != null ? hotelEntrancePoint.position : _hotelDoorWorldPos;
        Vector3 toDoor = _player.position - doorPos;
        float dyDoor = Mathf.Abs(toDoor.y);
        toDoor.y = 0f;

        Vector3 toTable = _player.position - _tableCenter;
        float dyTable = Mathf.Abs(toTable.y);
        toTable.y = 0f;

        if ((toDoor.magnitude <= entranceTriggerRadius && dyDoor <= 3.5f) ||
            (toTable.magnitude <= interiorTableTriggerRadius && dyTable <= 3.0f))
        {
            StartHotelCutscene();
        }
    }

    private void LateUpdate()
    {
        if (!IsCutscenePlaying || _player == null) return;

        // Sync Player position & facing cleanly to Timeline time along YOUR editable Waypoints!
        // (Avoids Humanoid RootT teleporting Player back to spawn while Timeline plays Walk & Idle clips!)
        if (playableDirector != null && playableDirector.state == PlayState.Playing)
        {
            UpdatePlayerAlongWaypoints((float)playableDirector.time);
        }

        // Keep Waiter Tray held cleanly in front of the Player while Timeline's Activation Track has it ON!
        if (waiterTrayRoot != null && waiterTrayRoot.activeInHierarchy)
        {
            float t = playableDirector != null ? (float)playableDirector.time : 0f;
            float reach = (t >= 2.0f && t <= 3.1f) ? Mathf.Sin(Mathf.Clamp01((t - 2.0f) / 1.1f) * Mathf.PI) * 0.14f : 0f;
            waiterTrayRoot.transform.position = _player.position + _player.forward * (0.48f + reach) + Vector3.up * (1.02f - reach * 0.45f);
            waiterTrayRoot.transform.rotation = _player.rotation;
        }

        // Smooth, exact world-space Meal Serving Animation synced to Timeline time!
        // 0.0-2.0s: Rides right on top of Waiter_Tray as Player walks in
        // 2.0-3.1s: Smoothly arcs from Waiter_Tray down onto Meal_TableSpot!
        // 3.1s+:    Rests solidly on the Guild table in front of the Hunters!
        if (servedMealRoot != null && playableDirector != null && playableDirector.state == PlayState.Playing)
        {
            if (!servedMealRoot.activeSelf) servedMealRoot.SetActive(true);
            UpdateServedMealPosition((float)playableDirector.time);
        }

        // Smoothly turn seated Guild Members toward Player once Signal_HeroAsk fires!
        if (_guildLookingAtHero)
        {
            FaceFlatSmooth(_guild1, _player.position, 4.5f);
            FaceFlatSmooth(_guild2, _player.position, 4.5f);
        }
    }

    private void UpdateServedMealPosition(float t)
    {
        Vector3 trayTop = (waiterTrayRoot != null)
            ? (waiterTrayRoot.transform.position + Vector3.up * 0.022f)
            : (_player.position + _player.forward * 0.48f + Vector3.up * 1.04f);

        Vector3 tableTarget = (mealTableSpot != null)
            ? mealTableSpot.position
            : new Vector3(_tableCenter.x, _flat1FloorY + 0.80f, _tableCenter.z);

        if (t < 2.0f)
        {
            servedMealRoot.transform.position = trayTop;
            servedMealRoot.transform.rotation = _player.rotation;
        }
        else if (t < 3.1f)
        {
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 2.0f) / 1.1f));
            Vector3 pos = Vector3.Lerp(trayTop, tableTarget, u);
            pos.y += Mathf.Sin(u * Mathf.PI) * 0.18f;
            servedMealRoot.transform.position = pos;
            servedMealRoot.transform.rotation = Quaternion.Slerp(_player.rotation, mealTableSpot != null ? mealTableSpot.rotation : Quaternion.identity, u);
        }
        else
        {
            servedMealRoot.transform.position = tableTarget;
            if (mealTableSpot != null)
                servedMealRoot.transform.rotation = mealTableSpot.rotation;
        }
    }

    private void UpdatePlayerAlongWaypoints(float t)
    {
        if (heroStartPoint == null || heroServePoint == null || heroListenPoint == null || heroAskPoint == null || heroEndPoint == null)
            return;

        Vector3 g1Pos = _guild1 != null ? _guild1.position : new Vector3(-1.832f, 20.32f, -183.922f);
        Vector3 g2Pos = _guild2 != null ? _guild2.position : new Vector3(-1.132f, 20.487f, -181.800f);

        Vector3 targetPos;
        Vector3 lookTarget;
        bool isWalking = false;

        if (t < 2.0f)
        {
            // Walking in carrying tray -> table
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 2.0f));
            targetPos = Vector3.Lerp(heroStartPoint.position, heroServePoint.position, u);
            lookTarget = _tableCenter;
            isWalking = true;
        }
        else if (t < 3.1f)
        {
            // Serving food & clay pitcher onto table
            targetPos = heroServePoint.position;
            lookTarget = _tableCenter;
        }
        else if (t < 4.5f)
        {
            // Stepping back politely to listen
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 3.1f) / 1.4f));
            targetPos = Vector3.Lerp(heroServePoint.position, heroListenPoint.position, u);
            lookTarget = _tableCenter;
            isWalking = true;
        }
        else if (t < 12.8f)
        {
            // Listening to Guild Member 1
            targetPos = heroListenPoint.position;
            lookTarget = g1Pos;
        }
        else if (t < 22.9f)
        {
            // Listening to Guild Member 2 until their conversation stops
            targetPos = heroListenPoint.position;
            lookTarget = g2Pos;
        }
        else if (t < 23.8f)
        {
            // Stepping forward to ask Guild Members about Hunter conditions!
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 22.9f) / 0.9f));
            targetPos = Vector3.Lerp(heroListenPoint.position, heroAskPoint.position, u);
            lookTarget = g2Pos;
            isWalking = true;
        }
        else if (t < 44.8f)
        {
            // Standing cleanly beside table asking & listening to Guild Member 2's explanation
            targetPos = heroAskPoint.position;
            lookTarget = g2Pos;
        }
        else
        {
            // Stepping cleanly onto Hero_EndPoint (open floor!) before gameplay resumes
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 44.8f) / 0.9f));
            targetPos = Vector3.Lerp(heroAskPoint.position, heroEndPoint.position, u);
            lookTarget = heroEndPoint.position + heroEndPoint.forward * 2f;
            isWalking = true;
        }

        _player.position = SnapToFlat1Floor(targetPos);
        FaceFlatSmooth(_player, lookTarget, 7f);
        SetPlayerLocomotionAnim(isWalking ? 1.85f : 0f);
    }

    private void SetPlayerLocomotionAnim(float targetSpeed)
    {
        if (_playerAnimator == null) return;
        float cur = _playerAnimator.GetFloat(AnimIDSpeed);
        float next = Mathf.MoveTowards(cur, targetSpeed, Time.deltaTime * 8f);
        _playerAnimator.SetFloat(AnimIDSpeed, next);
        _playerAnimator.SetFloat(AnimIDMotionSpeed, next > 0.05f ? 1f : 0f);
        _playerAnimator.SetBool(AnimIDGrounded, true);
    }

    // --------------------------------------------------------------------------
    // START / SKIP / STOP TIMELINE
    // --------------------------------------------------------------------------
    public void StartHotelCutscene()
    {
        if (_cutsceneStarted || IsCutscenePlaying) return;
        ResolveSceneReferences();
        if (_player == null || playableDirector == null || playableDirector.playableAsset == null) return;

        _cutsceneStarted = true;
        StartCoroutine(BeginTimelineRoutine());
    }

    private IEnumerator BeginTimelineRoutine()
    {
        IsCutscenePlaying = true;
        _guildLookingAtHero = false;
        if (_doorBeaconRoot != null) _doorBeaconRoot.SetActive(false);

        LockPlayerForCutscene(true);
        PauseGuildNpcsForCutscene(true);

        if (_cineCanvas != null)
            _cineCanvas.gameObject.SetActive(true);

        // Quick smooth fade into the Hotel interior, snap Player onto Hero_StartPoint, then hand control to Timeline!
        yield return StartCoroutine(FadeScreen(0f, 1f, 0.30f));

        if (heroStartPoint != null)
        {
            _player.position = SnapToFlat1Floor(heroStartPoint.position);
            Vector3 d = _tableCenter - _player.position; d.y = 0f;
            if (d.sqrMagnitude > 0.001f) _player.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
        }

        if (servedMealRoot != null) servedMealRoot.SetActive(true);
        playableDirector.time = 0.0;
        playableDirector.Play();

        SetLetterboxProgress(0f);
        StartCoroutine(AnimateLetterbox(0f, 1f, 0.50f));
        yield return StartCoroutine(FadeScreen(1f, 0f, 0.40f));
    }

    public void SkipCutscene()
    {
        if (!IsCutscenePlaying || playableDirector == null) return;
        playableDirector.Stop();
    }

    private void OnTimelineStopped(PlayableDirector dir)
    {
        if (!IsCutscenePlaying) return;
        StartCoroutine(FinishCutsceneRoutine());
    }

    private IEnumerator FinishCutsceneRoutine()
    {
        _guildLookingAtHero = false;
        HideSubtitles();
        HideTopBanner();

        if (waiterTrayRoot != null) waiterTrayRoot.SetActive(false);

        // Ensure Player finishes strictly on the open Flat 1 floor (NEVER on the table!)
        if (_player != null && heroEndPoint != null)
        {
            _player.position = SnapToFlat1Floor(heroEndPoint.position);
            _player.rotation = heroEndPoint.rotation;
        }

        PlayUiSfx(0.65f);
        yield return StartCoroutine(AnimateLetterbox(1f, 0f, 0.55f));

        if (_cineCanvas != null)
            _cineCanvas.gameObject.SetActive(false);

        PauseGuildNpcsForCutscene(false);
        LockPlayerForCutscene(false);

        IsCutscenePlaying = false;
        HasCompletedHotelCutscene = true;

        if (CityNPCInteractionSystem.Instance != null)
            CityNPCInteractionSystem.Instance.ResumeStoryChainAfterHotelCutscene();
    }

    // --------------------------------------------------------------------------
    // TIMELINE SIGNAL RECEIVER CALLBACKS (TRIGGERED BY SIGNAL MARKERS ON TIMELINE!)
    // --------------------------------------------------------------------------
    public void Signal_ShowServeSubtitle()
    {
        ShowTopBanner(serveBannerTitle);
        ShowSubtitle(serveSpeaker, serveLineText);
    }

    public void Signal_MealPlacedChime()
    {
        PlayUiSfx(0.55f);
    }

    public void Signal_ShowGuild1Subtitle()
    {
        HideTopBanner();
        ShowSubtitle(guild1Speaker, guild1LineText);
    }

    public void Signal_ShowGuild2Subtitle()
    {
        HideTopBanner();
        ShowSubtitle(guild2Speaker, guild2LineText);
    }

    public void Signal_ShowHeroAskSubtitle()
    {
        PlayUiSfx(0.70f);
        _guildLookingAtHero = true;
        ShowTopBanner(askBannerTitle);
        ShowSubtitle(heroSpeaker, heroAskLineText);
    }

    public void Signal_ShowGuild2AnswerSubtitle()
    {
        HideTopBanner();
        _guildLookingAtHero = true;
        ShowSubtitle(guild2Speaker, guild2AnswerLineText);
    }

    public void Signal_HideSubtitles()
    {
        HideSubtitles();
        HideTopBanner();
    }

    // --------------------------------------------------------------------------
    // HELPERS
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
        }

        if (_guild1 == null)
        {
            var g1 = GameObject.Find(guildMember1Name);
            if (g1 != null) { _guild1 = g1.transform; _guild1Npc = g1.GetComponent<NPCController>(); }
        }
        if (_guild2 == null)
        {
            var g2 = GameObject.Find(guildMember2Name);
            if (g2 != null) { _guild2 = g2.transform; _guild2Npc = g2.GetComponent<NPCController>(); }
        }

        Vector3 g1Pos = _guild1 != null ? _guild1.position : new Vector3(-1.832f, 20.32f, -183.922f);
        Vector3 g2Pos = _guild2 != null ? _guild2.position : new Vector3(-1.132f, 20.487f, -181.800f);
        _tableCenter = (g1Pos + g2Pos) * 0.5f;

        var walkerGo = GameObject.Find("TallA_F1_IdleWalker");
        if (walkerGo != null) _flat1FloorY = walkerGo.transform.position.y;

        _hotelDoorWorldPos = hotelEntrancePoint != null ? hotelEntrancePoint.position : new Vector3(-4.1f, 19.7f, -186.8f);

        if (_doorBeaconRoot == null)
            BuildDoorBeacon(_hotelDoorWorldPos);
    }

    private Vector3 SnapToFlat1Floor(Vector3 pos)
    {
        RaycastHit[] hits = Physics.RaycastAll(new Vector3(pos.x, _flat1FloorY + 1.5f, pos.z), Vector3.down, 3.2f);
        float bestY = _flat1FloorY;
        float bestDiff = float.MaxValue;
        foreach (var hit in hits)
        {
            if (hit.collider == null) continue;
            string n = hit.collider.name.ToLowerInvariant();
            if (n.Contains("table") || n.Contains("chair") || n.Contains("sofa") || n.Contains("prop_")
                || hit.collider.GetComponentInParent<NPCController>() != null
                || hit.collider.GetComponentInParent<ThirdPersonController>() != null)
                continue;

            float diff = Mathf.Abs(hit.point.y - _flat1FloorY);
            if (diff <= 0.35f && diff < bestDiff) { bestDiff = diff; bestY = hit.point.y; }
        }
        return new Vector3(pos.x, bestY, pos.z);
    }

    private void LockPlayerForCutscene(bool locked)
    {
        if (_tpc != null)
        {
            _tpc.SetDialogueLocked(locked);
            _tpc.enabled = !locked; // Completely prevents ThirdPersonController from fighting Animator/position!
        }
        if (_charController != null) _charController.enabled = !locked;
        if (_playerAnimator != null)
        {
            if (locked)
            {
                _prevApplyRootMotion = _playerAnimator.applyRootMotion;
                _playerAnimator.applyRootMotion = false;
                _playerAnimator.SetFloat(AnimIDSpeed, 0f);
                _playerAnimator.SetFloat(AnimIDMotionSpeed, 0f);
                _playerAnimator.SetBool(AnimIDGrounded, true);
            }
            else
            {
                _playerAnimator.applyRootMotion = _prevApplyRootMotion;
                _playerAnimator.SetFloat(AnimIDSpeed, 0f);
                _playerAnimator.SetFloat(AnimIDMotionSpeed, 0f);
            }
        }
        if (_starterInputs != null && locked)
        {
            _starterInputs.move = Vector2.zero;
            _starterInputs.look = Vector2.zero;
            _starterInputs.jump = false;
            _starterInputs.sprint = false;
        }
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

    private static void FaceFlatSmooth(Transform who, Vector3 targetPos, float speed)
    {
        if (who == null) return;
        Vector3 d = targetPos - who.position;
        d.y = 0f;
        if (d.sqrMagnitude > 0.001f)
            who.rotation = Quaternion.Slerp(who.rotation, Quaternion.LookRotation(d.normalized, Vector3.up), Time.deltaTime * speed);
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
        lr.material = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));
        lr.startColor = new Color(0.98f, 0.80f, 0.28f, 0.92f);
        lr.endColor = new Color(0.98f, 0.80f, 0.28f, 0.92f);
        for (int i = 0; i < 40; i++)
        {
            float ang = (i / 40f) * Mathf.PI * 2f;
            lr.SetPosition(i, new Vector3(Mathf.Cos(ang) * 1.65f, 0f, Mathf.Sin(ang) * 1.65f));
        }
    }

    private void AnimateDoorBeacon()
    {
        if (_doorBeaconRoot == null) return;
        bool visible = !_cutsceneStarted && !HasCompletedHotelCutscene;
        if (_doorBeaconRoot.activeSelf != visible) _doorBeaconRoot.SetActive(visible);
        if (!visible) return;
        if (hotelEntrancePoint != null)
            _doorBeaconRoot.transform.position = hotelEntrancePoint.position + Vector3.up * 0.14f;
        float pulse = 1f + Mathf.Sin(Time.time * 3.5f) * 0.08f;
        _doorBeaconRoot.transform.localScale = new Vector3(pulse, 1f, pulse);
    }

    private void PlayUiSfx(float vol) { if (_sfxSource != null && _clipUiSelect != null) _sfxSource.PlayOneShot(_clipUiSelect, vol); }

    // --------------------------------------------------------------------------
    // LETTERBOX + SUBTITLE UI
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

        _topBar = CreateBar(canvasGo.transform, "Letterbox_Top", true);
        _bottomBar = CreateBar(canvasGo.transform, "Letterbox_Bottom", false);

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
        _bannerStageText = CreateTMP(bannerGo.transform, "BannerText", "", 22, TextAlignmentOptions.Center, new Color(0.95f, 0.82f, 0.44f, 1f), FontStyles.Bold);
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

        _speakerText = CreateTMP(nameGo.transform, "SpeakerLabel", "", 21, TextAlignmentOptions.Center, new Color(0.96f, 0.83f, 0.45f, 1f), FontStyles.Bold);
        StretchFull(_speakerText.rectTransform);

        _subtitleText = CreateTMP(subRoot.transform, "SubtitleBody", "", 27, TextAlignmentOptions.MidlineLeft, new Color(0.96f, 0.95f, 0.92f, 1f), FontStyles.Normal);
        var bodyRt = _subtitleText.rectTransform;
        bodyRt.anchorMin = Vector2.zero; bodyRt.anchorMax = Vector2.one;
        bodyRt.offsetMin = new Vector2(44f, 12f); bodyRt.offsetMax = new Vector2(-44f, -20f);

        var skipGo = new GameObject("SkipHint");
        skipGo.transform.SetParent(canvasGo.transform, false);
        var skipRt = skipGo.AddComponent<RectTransform>();
        skipRt.anchorMin = new Vector2(1f, 0f); skipRt.anchorMax = new Vector2(1f, 0f);
        skipRt.pivot = new Vector2(1f, 0f); skipRt.anchoredPosition = new Vector2(-30f, 14f); skipRt.sizeDelta = new Vector2(320f, 34f);
        var skipTmp = CreateTMP(skipGo.transform, "SkipText", "[SPACE / ESC]  Skip Cutscene", 18, TextAlignmentOptions.Right, new Color(0.84f, 0.78f, 0.62f, 0.78f), FontStyles.Normal);
        StretchFull(skipTmp.rectTransform);

        var fadeGo = new GameObject("FadeOverlay");
        fadeGo.transform.SetParent(canvasGo.transform, false);
        _fadeOverlay = fadeGo.AddComponent<Image>();
        _fadeOverlay.color = new Color(0f, 0f, 0f, 0f);
        _fadeOverlay.raycastTarget = false;
        StretchFull(_fadeOverlay.rectTransform);

        canvasGo.SetActive(false);
    }

    private RectTransform CreateBar(Transform parent, string name, bool isTop)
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
        rt.anchoredPosition = Vector2.zero; rt.sizeDelta = Vector2.zero;
        return rt;
    }

    private void SetLetterboxProgress(float p)
    {
        float h = 1080f * letterboxHeightFraction * Mathf.Clamp01(p);
        if (_topBar != null) _topBar.sizeDelta = new Vector2(0f, h);
        if (_bottomBar != null) _bottomBar.sizeDelta = new Vector2(0f, h);
    }

    private IEnumerator AnimateLetterbox(float from, float to, float dur)
    {
        float t = 0f;
        while (t < dur) { t += Time.unscaledDeltaTime; SetLetterboxProgress(Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / dur)))); yield return null; }
        SetLetterboxProgress(to);
    }

    private IEnumerator FadeScreen(float fromA, float toA, float dur)
    {
        if (_fadeOverlay == null) yield break;
        float t = 0f;
        while (t < dur) { t += Time.unscaledDeltaTime; _fadeOverlay.color = new Color(0f, 0f, 0f, Mathf.Lerp(fromA, toA, Mathf.Clamp01(t / dur))); yield return null; }
        _fadeOverlay.color = new Color(0f, 0f, 0f, toA);
    }

    private void ShowSubtitle(string speaker, string body)
    {
        if (_speakerText != null) _speakerText.text = speaker;
        if (_subtitleText != null) _subtitleText.text = body;
        if (_subtitleGroup != null) _subtitleGroup.alpha = 1f;
    }

    private void HideSubtitles() { if (_subtitleGroup != null) _subtitleGroup.alpha = 0f; }
    private void ShowTopBanner(string title) { if (_bannerStageText != null) _bannerStageText.text = title; if (_bannerGroup != null) _bannerGroup.alpha = 1f; }
    private void HideTopBanner() { if (_bannerGroup != null) _bannerGroup.alpha = 0f; }

    private static TextMeshProUGUI CreateTMP(Transform parent, string name, string text, int size, TextAlignmentOptions align, Color col, FontStyles style)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = text; tmp.fontSize = size; tmp.alignment = align; tmp.color = col; tmp.fontStyle = style;
        tmp.textWrappingMode = TextWrappingModes.Normal; tmp.raycastTarget = false;
        return tmp;
    }

    private static void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
    }

    private static bool WasSkipPressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        return kb != null && (kb.spaceKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame);
#else
        return Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Escape);
#endif
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (hotelEntrancePoint != null)
        {
            Gizmos.color = new Color(1f, 0.82f, 0.25f, 0.85f);
            Gizmos.DrawWireSphere(hotelEntrancePoint.position, entranceTriggerRadius);
        }
        if (heroEndPoint != null)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawSphere(heroEndPoint.position + Vector3.up * 0.2f, 0.2f);
        }
    }
#endif
}
