using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Antique-gold & slate-navy Objective Tracker (top-left), live 3D Gold Diamond Waypoint,
/// and GTA-style glowing golden ground halo ring guiding the player step-by-step across the
/// 6 named city contacts all the way to the Guild Hall Gate Guard and the Mayor.
/// </summary>
public class MayorGuidanceHUD : MonoBehaviour
{
    public static MayorGuidanceHUD Instance { get; private set; }

    public enum GuidanceStage
    {
        MissionChainActive,
        HeadToMayor,
        MetMayor
    }

    [Header("World Targets")]
    public Vector3 guildHallDoorWorldPos = new Vector3(166.18f, 43.2f, -150.91f);
    public Vector3 mayorFallbackWorldPos = new Vector3(193.75f, 41.0f, -151.5f);

    [Header("Behavior")]
    public bool fadeOutAfterMayorComplete = true;
    public float hideDelayAfterComplete = 7.5f;

    public GuidanceStage CurrentStage { get; private set; } = GuidanceStage.MissionChainActive;
    public bool HasActiveMissionTarget => CurrentStage != GuidanceStage.MetMayor && (_hasExplicitTarget || CurrentStage == GuidanceStage.HeadToMayor);
    public bool HasUnlockedGuildWaypoint => HasActiveMissionTarget;

    public Transform ActiveTargetTransform { get; private set; }
    public string ActiveTargetMarkerLabel { get; private set; } = "Marcus";
    public int CurrentStepNumber { get; private set; } = 1;
    public int TotalChainSteps { get; private set; } = 6;

    public Vector3 ActiveTargetWorldPos
    {
        get
        {
            if (ActiveTargetTransform != null)
                return ActiveTargetTransform.position;
            return _activeFallbackPos;
        }
    }

    private Vector3 _activeFallbackPos = new Vector3(-1.82f, 11.53f, -201.94f);
    private string _currentObjectiveLine = "Meet Marcus at Lower Town Plaza (1/6)";
    private bool _hasExplicitTarget;

    private Canvas _hudCanvas;
    private CanvasGroup _objectiveGroup;
    private TextMeshProUGUI _objectiveHeaderText;
    private TextMeshProUGUI _objectiveBodyText;
    private Image _bulletIcon;

    private RectTransform _waypointRoot;
    private CanvasGroup _waypointGroup;
    private RectTransform _waypointDiamondRect;
    private TextMeshProUGUI _waypointLabelText;

    // 3D GTA-style pulsing golden mission ring around the locked NPC's feet
    private GameObject _haloRoot;
    private LineRenderer _haloRingOuter;
    private LineRenderer _haloRingInner;

    private Transform _player;
    private Transform _mayorTransform;
    private float _nextSearchTime;
    private Coroutine _pulseNoticeCo;

    private const string ObjectivePanelResource = "UI/Dialogue/UI_Objective_Panel";
    private const string WaypointDiamondResource = "UI/Dialogue/UI_Waypoint_Diamond";
    private const string BulletDiamondResource = "UI/Dialogue/UI_Diamond_Bullet";

    public static MayorGuidanceHUD EnsureInstance()
    {
        if (Instance != null) return Instance;
#if UNITY_2023_1_OR_NEWER
        var existing = FindFirstObjectByType<MayorGuidanceHUD>();
#else
        var existing = FindObjectOfType<MayorGuidanceHUD>();
#endif
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }

        var go = new GameObject("MayorGuidanceHUD");
        return go.AddComponent<MayorGuidanceHUD>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        BuildHUD();
        Build3DMissionHalo();
    }

    private void OnEnable()
    {
        RPGDialogueManager.OnConversationStarted += HandleDialogueStarted;
        RPGDialogueManager.OnConversationCompleted += HandleDialogueCompleted;
    }

    private void OnDisable()
    {
        RPGDialogueManager.OnConversationStarted -= HandleDialogueStarted;
        RPGDialogueManager.OnConversationCompleted -= HandleDialogueCompleted;
    }

    private void Start()
    {
        FindTargets();
        ApplyStageVisuals(animateBanner: false);
    }

    /// <summary>
    /// Locks a named mission NPC as the active GTA-style objective target on the HUD, 3D world halo, and circular minimap GPS route.
    /// </summary>
    public void SetMissionTarget(string objectiveText, string markerLabel, Transform targetTransform, Vector3 fallbackPos, int stepNumber, int totalSteps)
    {
        if (CurrentStage == GuidanceStage.MetMayor) return;

        CurrentStage = GuidanceStage.MissionChainActive;
        _currentObjectiveLine = objectiveText;
        ActiveTargetMarkerLabel = markerLabel;
        ActiveTargetTransform = targetTransform;
        _activeFallbackPos = fallbackPos;
        CurrentStepNumber = stepNumber;
        TotalChainSteps = totalSteps;
        _hasExplicitTarget = true;

        ApplyStageVisuals(animateBanner: true);
    }

    /// <summary>
    /// Called once the Guild Hall Gate Guard (Contact 6) clears the Hunter to enter and meet the Mayor.
    /// </summary>
    public void UnlockFinalMayorObjective()
    {
        if (CurrentStage == GuidanceStage.MetMayor) return;

        FindTargets();
        CurrentStage = GuidanceStage.HeadToMayor;
        _currentObjectiveLine = "Enter the Guild Hall and meet the Mayor";
        ActiveTargetMarkerLabel = "Mayor";
        ActiveTargetTransform = _mayorTransform;
        _activeFallbackPos = mayorFallbackWorldPos;
        _hasExplicitTarget = true;

        ApplyStageVisuals(animateBanner: true);
    }

    public void UnlockGuildHallWaypoint() => UnlockFinalMayorObjective();

    public void MarkMayorMet()
    {
        if (CurrentStage == GuidanceStage.MetMayor) return;
        CurrentStage = GuidanceStage.MetMayor;
        _hasExplicitTarget = false;
        ActiveTargetTransform = null;
        ApplyStageVisuals(animateBanner: true);

        if (_haloRoot != null) _haloRoot.SetActive(false);

        if (fadeOutAfterMayorComplete)
            StartCoroutine(FadeOutObjectiveAfterDelay());
    }

    private void HandleDialogueStarted(string speakerName, Transform npcTransform)
    {
        if (IsMayorTransformOrName(speakerName, npcTransform))
        {
            if (_waypointRoot != null) _waypointRoot.gameObject.SetActive(false);
            if (_haloRoot != null) _haloRoot.SetActive(false);
        }
    }

    private void HandleDialogueCompleted(string speakerName, Transform npcTransform)
    {
        if (IsMayorTransformOrName(speakerName, npcTransform))
        {
            MarkMayorMet();
        }
    }

    private bool IsMayorTransformOrName(string speakerName, Transform npcTransform)
    {
        if (npcTransform != null && npcTransform.name.Contains("Mayor_GuildHall"))
            return true;
        if (!string.IsNullOrEmpty(speakerName) && speakerName.Trim().Equals("Mayor", System.StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private void Update()
    {
        if ((_player == null || !_player.gameObject.activeInHierarchy || _mayorTransform == null) && Time.time >= _nextSearchTime)
        {
            FindTargets();
            _nextSearchTime = Time.time + 0.75f;
        }

        bool cutscenePlaying = HotelGuildCutsceneController.IsCutscenePlaying;
        if (_objectiveGroup != null)
        {
            float targetObjAlpha = cutscenePlaying ? 0f : (CurrentStage == GuidanceStage.MetMayor && fadeOutAfterMayorComplete ? _objectiveGroup.alpha : 1f);
            if (cutscenePlaying || CurrentStage != GuidanceStage.MetMayor)
                _objectiveGroup.alpha = Mathf.Lerp(_objectiveGroup.alpha, targetObjAlpha, Time.unscaledDeltaTime * 10f);
        }

        Update3DMissionHalo();
        UpdateWaypointMarker();
    }

    private void Update3DMissionHalo()
    {
        if (_haloRoot == null) return;

        bool dialogueOpen = RPGDialogueManager.Instance != null && RPGDialogueManager.Instance.IsDialogueOpen;
        bool cutscenePlaying = HotelGuildCutsceneController.IsCutscenePlaying;
        bool show = HasActiveMissionTarget && !dialogueOpen && !cutscenePlaying;

        if (_haloRoot.activeSelf != show)
            _haloRoot.SetActive(show);

        if (!show) return;

        Vector3 feetPos = ActiveTargetWorldPos;
        _haloRoot.transform.position = new Vector3(feetPos.x, feetPos.y + 0.14f, feetPos.z);

        float pulse = 1f + Mathf.Sin(Time.time * 3.4f) * 0.09f;
        if (_haloRingOuter != null)
            _haloRingOuter.transform.localScale = new Vector3(pulse, 1f, pulse);

        if (_haloRingInner != null)
            _haloRingInner.transform.Rotate(0f, 38f * Time.deltaTime, 0f, Space.Self);
    }

    private void UpdateWaypointMarker()
    {
        if (_waypointRoot == null) return;

        bool shouldShow = HasActiveMissionTarget && !HotelGuildCutsceneController.IsCutscenePlaying && _player != null && Camera.main != null;
        if (!shouldShow)
        {
            if (_waypointRoot.gameObject.activeSelf)
                _waypointRoot.gameObject.SetActive(false);
            return;
        }

        if (!_waypointRoot.gameObject.activeSelf)
            _waypointRoot.gameObject.SetActive(true);

        Vector3 targetWorld;
        string title;
        if (CurrentStage == GuidanceStage.HeadToMayor)
        {
            bool playerInsideGuild = IsPlayerInsideGuildHall(_player.position);
            targetWorld = playerInsideGuild
                ? ((_mayorTransform != null ? _mayorTransform.position : mayorFallbackWorldPos) + Vector3.up * 2.25f)
                : guildHallDoorWorldPos;
            title = playerInsideGuild ? "Mayor" : "Mayor's Guild";
        }
        else
        {
            targetWorld = ActiveTargetWorldPos + Vector3.up * 2.25f;
            title = string.IsNullOrEmpty(ActiveTargetMarkerLabel) ? "Mission Contact" : ActiveTargetMarkerLabel;
        }

        float distMeters = Vector3.Distance(_player.position, targetWorld);
        if (_waypointLabelText != null)
            _waypointLabelText.text = $"{title}\n<color=#E6C97A>{Mathf.RoundToInt(distMeters)}m</color>";

        Camera cam = Camera.main;
        Vector3 screenPos = cam.WorldToScreenPoint(targetWorld);
        bool isBehind = screenPos.z < 0f;

        if (isBehind)
        {
            screenPos.x = Screen.width - screenPos.x;
            screenPos.y = Screen.height - screenPos.y;
        }

        float padX = 95f;
        float padTop = 95f;
        float padBottom = 165f;

        bool clamped = isBehind
            || screenPos.x < padX || screenPos.x > Screen.width - padX
            || screenPos.y < padBottom || screenPos.y > Screen.height - padTop;

        if (isBehind)
        {
            Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            Vector2 dir = (new Vector2(screenPos.x, screenPos.y) - center).normalized;
            if (dir.sqrMagnitude < 0.001f) dir = Vector2.right;
            screenPos.x = center.x + dir.x * (Screen.width * 0.45f);
            screenPos.y = center.y + dir.y * (Screen.height * 0.35f);
        }

        screenPos.x = Mathf.Clamp(screenPos.x, padX, Screen.width - padX);
        screenPos.y = Mathf.Clamp(screenPos.y, padBottom, Screen.height - padTop);

        RectTransform canvasRect = _hudCanvas.GetComponent<RectTransform>();
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPos, null, out Vector2 localPt))
        {
            _waypointRoot.anchoredPosition = localPt;
        }

        if (_waypointDiamondRect != null)
        {
            float pulse = 1f + Mathf.Sin(Time.unscaledTime * 3.0f) * 0.06f;
            _waypointDiamondRect.localScale = Vector3.one * pulse;
        }

        if (_waypointGroup != null)
        {
            bool dialogueOpen = RPGDialogueManager.Instance != null && RPGDialogueManager.Instance.IsDialogueOpen;
            float targetAlpha = dialogueOpen ? 0.35f : (clamped ? 0.88f : 1f);
            _waypointGroup.alpha = Mathf.Lerp(_waypointGroup.alpha, targetAlpha, Time.unscaledDeltaTime * 8f);
        }
    }

    private bool IsPlayerInsideGuildHall(Vector3 p)
    {
        return p.x >= 166.5f && p.x <= 216.0f && Mathf.Abs(p.z - (-151.5f)) <= 18.0f && Mathf.Abs(p.y - 40.98f) <= 4.5f;
    }

    private void ApplyStageVisuals(bool animateBanner)
    {
        if (_objectiveBodyText == null) return;

        switch (CurrentStage)
        {
            case GuidanceStage.MissionChainActive:
                if (_objectiveHeaderText != null)
                    _objectiveHeaderText.text = $"CURRENT OBJECTIVE   <color=#C9A959>({CurrentStepNumber}/{TotalChainSteps})</color>";
                _objectiveBodyText.text = _currentObjectiveLine;
                if (_bulletIcon != null) _bulletIcon.color = new Color(1f, 0.92f, 0.65f, 1f);
                if (_waypointRoot != null) _waypointRoot.gameObject.SetActive(true);
                break;

            case GuidanceStage.HeadToMayor:
                if (_objectiveHeaderText != null)
                    _objectiveHeaderText.text = "CURRENT OBJECTIVE   <color=#F0D17B>(GUILD)</color>";
                _objectiveBodyText.text = _currentObjectiveLine;
                if (_bulletIcon != null) _bulletIcon.color = new Color(1f, 0.94f, 0.68f, 1f);
                if (_waypointRoot != null) _waypointRoot.gameObject.SetActive(true);
                break;

            case GuidanceStage.MetMayor:
                if (_objectiveHeaderText != null)
                    _objectiveHeaderText.text = "OBJECTIVE COMPLETE";
                _objectiveBodyText.text = "Mayor's Guild Reached — Council Briefed";
                if (_bulletIcon != null) _bulletIcon.color = new Color(0.65f, 0.96f, 0.72f, 1f);
                if (_waypointRoot != null) _waypointRoot.gameObject.SetActive(false);
                break;
        }

        if (animateBanner && _objectiveGroup != null)
        {
            if (_pulseNoticeCo != null) StopCoroutine(_pulseNoticeCo);
            _pulseNoticeCo = StartCoroutine(HighlightBannerRoutine());
        }
    }

    private IEnumerator HighlightBannerRoutine()
    {
        _objectiveGroup.alpha = 1f;
        var rect = _objectiveGroup.GetComponent<RectTransform>();
        float t = 0f;
        while (t < 0.4f)
        {
            t += Time.unscaledDeltaTime;
            float s = 1f + Mathf.Sin((t / 0.4f) * Mathf.PI) * 0.055f;
            if (rect != null) rect.localScale = Vector3.one * s;
            yield return null;
        }
        if (rect != null) rect.localScale = Vector3.one;
        _pulseNoticeCo = null;
    }

    private IEnumerator FadeOutObjectiveAfterDelay()
    {
        yield return new WaitForSecondsRealtime(Mathf.Max(2f, hideDelayAfterComplete));
        if (_objectiveGroup == null) yield break;

        float t = 0f;
        while (t < 1.2f)
        {
            t += Time.unscaledDeltaTime;
            _objectiveGroup.alpha = Mathf.Lerp(1f, 0f, t / 1.2f);
            yield return null;
        }
        _objectiveGroup.gameObject.SetActive(false);
    }

    private void FindTargets()
    {
        if (_player == null || !_player.gameObject.activeInHierarchy)
        {
#if UNITY_2023_1_OR_NEWER
            var tpc = FindFirstObjectByType<StarterAssets.ThirdPersonController>();
#else
            var tpc = FindObjectOfType<StarterAssets.ThirdPersonController>();
#endif
            if (tpc != null && tpc.gameObject.activeInHierarchy)
                _player = tpc.transform;
            else
            {
                var arm = GameObject.Find("PlayerArmature");
                if (arm != null && arm.activeInHierarchy) _player = arm.transform;
            }
        }

        if (_mayorTransform == null)
        {
            var mayorGo = GameObject.Find("NPC_01_Mayor_GuildHall");
            if (mayorGo != null) _mayorTransform = mayorGo.transform;
        }
    }

    private void Build3DMissionHalo()
    {
        _haloRoot = new GameObject("MissionTargetHalo3D");
        _haloRoot.transform.SetParent(transform, false);

        Material mat = new Material(Shader.Find("Sprites/Default"));
        mat.color = Color.white;

        _haloRingOuter = CreateHaloRing("OuterRing", 1.55f, 0.085f, new Color(1.0f, 0.84f, 0.34f, 0.92f), mat);
        _haloRingInner = CreateHaloRing("InnerRing", 1.15f, 0.055f, new Color(1.0f, 0.94f, 0.68f, 0.72f), mat);

        _haloRoot.SetActive(false);
    }

    private LineRenderer CreateHaloRing(string name, float radius, float width, Color color, Material mat)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(_haloRoot.transform, false);
        var lr = obj.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.startWidth = width;
        lr.endWidth = width;
        lr.material = mat;
        lr.startColor = color;
        lr.endColor = color;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;

        int segs = 36;
        lr.positionCount = segs;
        for (int i = 0; i < segs; i++)
        {
            float a = (i / (float)segs) * Mathf.PI * 2f;
            lr.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
        }
        return lr;
    }

    private void BuildHUD()
    {
        Sprite objSprite = Resources.Load<Sprite>(ObjectivePanelResource);
        Sprite diamondSprite = Resources.Load<Sprite>(WaypointDiamondResource);
        Sprite bulletSprite = Resources.Load<Sprite>(BulletDiamondResource);

        var canvasObj = new GameObject("MayorGuidanceCanvas");
        canvasObj.transform.SetParent(transform, false);
        _hudCanvas = canvasObj.AddComponent<Canvas>();
        _hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _hudCanvas.sortingOrder = 85;

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        // 1) Top-Left Objective Tracker Card
        var cardObj = new GameObject("ObjectiveCard", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
        cardObj.transform.SetParent(canvasObj.transform, false);
        _objectiveGroup = cardObj.GetComponent<CanvasGroup>();

        var cardRect = cardObj.GetComponent<RectTransform>();
        cardRect.anchorMin = new Vector2(0f, 1f);
        cardRect.anchorMax = new Vector2(0f, 1f);
        cardRect.pivot = new Vector2(0f, 1f);
        cardRect.sizeDelta = new Vector2(490f, 152f);
        cardRect.anchoredPosition = new Vector2(36f, -30f);

        var cardImg = cardObj.GetComponent<Image>();
        if (objSprite != null)
        {
            cardImg.sprite = objSprite;
            cardImg.type = Image.Type.Sliced;
            cardImg.color = Color.white;
        }
        else
        {
            cardImg.color = new Color(0.08f, 0.12f, 0.17f, 0.90f);
        }
        cardImg.raycastTarget = false;

        var headerObj = new GameObject("ObjectiveHeader", typeof(RectTransform), typeof(TextMeshProUGUI));
        headerObj.transform.SetParent(cardObj.transform, false);
        var hr = headerObj.GetComponent<RectTransform>();
        hr.anchorMin = new Vector2(0f, 1f);
        hr.anchorMax = new Vector2(1f, 1f);
        hr.pivot = new Vector2(0.5f, 1f);
        hr.offsetMin = new Vector2(28f, -52f);
        hr.offsetMax = new Vector2(-28f, -18f);

        _objectiveHeaderText = headerObj.GetComponent<TextMeshProUGUI>();
        _objectiveHeaderText.text = "CURRENT OBJECTIVE";
        _objectiveHeaderText.fontSize = 20f;
        _objectiveHeaderText.characterSpacing = 2.8f;
        _objectiveHeaderText.alignment = TextAlignmentOptions.Left;
        _objectiveHeaderText.color = new Color(0.87f, 0.74f, 0.44f, 1f);
        _objectiveHeaderText.raycastTarget = false;

        var divObj = new GameObject("Divider", typeof(RectTransform), typeof(Image));
        divObj.transform.SetParent(cardObj.transform, false);
        var dr = divObj.GetComponent<RectTransform>();
        dr.anchorMin = new Vector2(0f, 1f);
        dr.anchorMax = new Vector2(1f, 1f);
        dr.pivot = new Vector2(0.5f, 1f);
        dr.offsetMin = new Vector2(28f, -58f);
        dr.offsetMax = new Vector2(-28f, -56.5f);
        var dImg = divObj.GetComponent<Image>();
        dImg.color = new Color(0.76f, 0.63f, 0.36f, 0.42f);
        dImg.raycastTarget = false;

        var bulletObj = new GameObject("DiamondBullet", typeof(RectTransform), typeof(Image));
        bulletObj.transform.SetParent(cardObj.transform, false);
        var br = bulletObj.GetComponent<RectTransform>();
        br.anchorMin = new Vector2(0f, 1f);
        br.anchorMax = new Vector2(0f, 1f);
        br.pivot = new Vector2(0f, 1f);
        br.sizeDelta = new Vector2(18f, 18f);
        br.anchoredPosition = new Vector2(28f, -77f);
        _bulletIcon = bulletObj.GetComponent<Image>();
        if (bulletSprite != null) _bulletIcon.sprite = bulletSprite;
        else _bulletIcon.color = new Color(0.92f, 0.79f, 0.46f, 1f);
        _bulletIcon.raycastTarget = false;

        var bodyObj = new GameObject("ObjectiveBody", typeof(RectTransform), typeof(TextMeshProUGUI));
        bodyObj.transform.SetParent(cardObj.transform, false);
        var obr = bodyObj.GetComponent<RectTransform>();
        obr.anchorMin = Vector2.zero;
        obr.anchorMax = Vector2.one;
        obr.offsetMin = new Vector2(56f, 16f);
        obr.offsetMax = new Vector2(-24f, -68f);

        _objectiveBodyText = bodyObj.GetComponent<TextMeshProUGUI>();
        _objectiveBodyText.text = _currentObjectiveLine;
        _objectiveBodyText.fontSize = 23f;
        _objectiveBodyText.lineSpacing = 4f;
        _objectiveBodyText.alignment = TextAlignmentOptions.TopLeft;
        _objectiveBodyText.color = new Color(0.95f, 0.96f, 0.97f, 1f);
        _objectiveBodyText.raycastTarget = false;
#if UNITY_6000_0_OR_NEWER
        _objectiveBodyText.textWrappingMode = TextWrappingModes.Normal;
#else
        _objectiveBodyText.enableWordWrapping = true;
#endif

        // 2) 3D Screen-Space Gold Diamond Waypoint Marker
        var wpObj = new GameObject("MissionWaypointMarker", typeof(RectTransform), typeof(CanvasGroup));
        wpObj.transform.SetParent(canvasObj.transform, false);
        _waypointRoot = wpObj.GetComponent<RectTransform>();
        _waypointRoot.anchorMin = new Vector2(0.5f, 0.5f);
        _waypointRoot.anchorMax = new Vector2(0.5f, 0.5f);
        _waypointRoot.pivot = new Vector2(0.5f, 0.5f);
        _waypointRoot.sizeDelta = new Vector2(270f, 74f);
        _waypointGroup = wpObj.GetComponent<CanvasGroup>();

        var iconObj = new GameObject("DiamondIcon", typeof(RectTransform), typeof(Image));
        iconObj.transform.SetParent(wpObj.transform, false);
        _waypointDiamondRect = iconObj.GetComponent<RectTransform>();
        _waypointDiamondRect.anchorMin = new Vector2(0f, 0.5f);
        _waypointDiamondRect.anchorMax = new Vector2(0f, 0.5f);
        _waypointDiamondRect.pivot = new Vector2(0.5f, 0.5f);
        _waypointDiamondRect.sizeDelta = new Vector2(64f, 64f);
        _waypointDiamondRect.anchoredPosition = new Vector2(32f, 0f);

        var iconImg = iconObj.GetComponent<Image>();
        if (diamondSprite != null) iconImg.sprite = diamondSprite;
        else iconImg.color = new Color(0.95f, 0.80f, 0.42f, 1f);
        iconImg.raycastTarget = false;

        var lblObj = new GameObject("WaypointLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
        lblObj.transform.SetParent(wpObj.transform, false);
        var lr = lblObj.GetComponent<RectTransform>();
        lr.anchorMin = new Vector2(0f, 0f);
        lr.anchorMax = new Vector2(1f, 1f);
        lr.offsetMin = new Vector2(72f, 2f);
        lr.offsetMax = new Vector2(0f, -2f);

        _waypointLabelText = lblObj.GetComponent<TextMeshProUGUI>();
        _waypointLabelText.text = "Marcus\n<color=#E6C97A>42m</color>";
        _waypointLabelText.fontSize = 22f;
        _waypointLabelText.fontStyle = FontStyles.Bold;
        _waypointLabelText.alignment = TextAlignmentOptions.MidlineLeft;
        _waypointLabelText.color = new Color(0.98f, 0.97f, 0.93f, 1f);
        _waypointLabelText.outlineWidth = 0.24f;
        _waypointLabelText.outlineColor = new Color32(14, 18, 26, 230);
        _waypointLabelText.raycastTarget = false;

        wpObj.SetActive(false);
    }
}
