using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Circular top-right RPG Minimap with GTA-style glowing golden GPS route path to the currently locked
/// mission NPC (calculated live via NavMesh + smooth fallback), pulsing target marker, NPC/Paladin radar blips,
/// rotating/north-up toggle [M], zoom [-]/[=], orbiting North badge, and live district plaque.
/// </summary>
public class CircularMinimapHUD : MonoBehaviour
{
    public static CircularMinimapHUD Instance { get; private set; }

    [Header("Camera & Zoom")]
    public float cameraHeightOffset = 95f;
    public float orthographicSize = 38f;
    public float minOrthoSize = 22f;
    public float maxOrthoSize = 78f;
    public float zoomStep = 6f;

    [Header("Orientation")]
    [Tooltip("True = minimap rotates with camera/player heading (up is forward). Press [M] to toggle North-Up.")]
    public bool rotateWithView = true;

    [Header("Layout")]
    public float minimapDiameter = 256f;
    public Vector2 topRightMargin = new Vector2(32f, 28f);

    [Header("GPS Route Path (GTA Style)")]
    public bool showGpsRoute = true;
    public float routeRecalcInterval = 0.25f;
    public float routeLineWidth = 5.5f;
    public Color routeGoldColor = new Color(0.98f, 0.82f, 0.30f, 0.96f);
    public Color routeOutlineColor = new Color(0.10f, 0.08f, 0.03f, 0.85f);

    [Header("Blips")]
    public bool showNpcBlips = true;
    public bool showPaladinBlips = true;
    public float blipRefreshInterval = 2.0f;

    private Transform _player;
    private Camera _minimapCam;
    private RenderTexture _renderTex;

    private Canvas _canvas;
    private CanvasGroup _rootGroup;
    private RectTransform _minimapRoot;
    private RectTransform _mapImageRect;
    private RectTransform _routeContainer;
    private RectTransform _blipsContainer;
    private RectTransform _playerArrowRect;
    private RectTransform _northBadgeRect;
    private RectTransform _missionBlipRect;
    private TextMeshProUGUI _districtText;

    private Sprite _npcDotSprite;
    private Sprite _guildDiamondSprite;

    private readonly List<Transform> _trackedNpcs = new List<Transform>();
    private readonly List<Image> _npcBlipPool = new List<Image>();
    private readonly List<Transform> _trackedPaladins = new List<Transform>();
    private readonly List<Image> _paladinBlipPool = new List<Image>();

    // Live GPS Route state
    private NavMeshPath _navPath;
    private readonly List<Vector3> _routeWorldPoints = new List<Vector3>();
    private readonly List<RectTransform> _routeOutlineSegments = new List<RectTransform>();
    private readonly List<RectTransform> _routeFillSegments = new List<RectTransform>();

    private float _currentYawDeg;
    private float _nextPlayerSearchTime;
    private float _nextBlipScanTime;
    private float _nextRouteCalcTime;

    private const string MaskSpritePath = "UI/Minimap/UI_Minimap_Mask";
    private const string FrameSpritePath = "UI/Minimap/UI_Minimap_Frame";
    private const string ArrowSpritePath = "UI/Minimap/UI_Minimap_PlayerArrow";
    private const string NpcDotSpritePath = "UI/Minimap/UI_Minimap_NpcDot";
    private const string NorthBadgeSpritePath = "UI/Minimap/UI_Minimap_NorthBadge";
    private const string NameplateSpritePath = "UI/Dialogue/UI_DialogueBox_Nameplate";
    private const string GuildDiamondSpritePath = "UI/Dialogue/UI_Waypoint_Diamond";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoBootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        EnsureExistsInGameplayScene();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        EnsureExistsInGameplayScene();
    }

    public static void EnsureExistsInGameplayScene()
    {
#if UNITY_2023_1_OR_NEWER
        var tpc = FindFirstObjectByType<StarterAssets.ThirdPersonController>();
        var npc = tpc == null ? FindFirstObjectByType<NPCController>() : null;
#else
        var tpc = FindObjectOfType<StarterAssets.ThirdPersonController>();
        var npc = tpc == null ? FindObjectOfType<NPCController>() : null;
#endif
        if (tpc == null && npc == null) return;

        if (Instance != null) return;
#if UNITY_2023_1_OR_NEWER
        var existing = FindFirstObjectByType<CircularMinimapHUD>();
#else
        var existing = FindObjectOfType<CircularMinimapHUD>();
#endif
        if (existing != null)
        {
            Instance = existing;
            return;
        }

        var go = new GameObject("CircularMinimapHUD");
        go.AddComponent<CircularMinimapHUD>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        _navPath = new NavMeshPath();
        SetupMinimapCamera();
        BuildMinimapUI();
    }

    private void Start()
    {
        FindPlayer();
        RefreshTrackedEntities();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_minimapCam != null) _minimapCam.targetTexture = null;
        if (_renderTex != null)
        {
            _renderTex.Release();
            Destroy(_renderTex);
            _renderTex = null;
        }
    }

    /// <summary>
    /// Forces an immediate GPS route recalculation (e.g., the moment a new mission NPC is locked).
    /// </summary>
    public void ForceRefreshRouteNow()
    {
        _nextRouteCalcTime = 0f;
    }

    private void Update()
    {
        if ((_player == null || !_player.gameObject.activeInHierarchy) && Time.time >= _nextPlayerSearchTime)
        {
            FindPlayer();
            _nextPlayerSearchTime = Time.time + 0.5f;
        }

        if (Time.time >= _nextBlipScanTime)
        {
            RefreshTrackedEntities();
            _nextBlipScanTime = Time.time + blipRefreshInterval;
        }

        HandleControls();
    }

    private void LateUpdate()
    {
        if (_player == null || _minimapCam == null) return;

        bool dialogueOpen = RPGDialogueManager.Instance != null && RPGDialogueManager.Instance.IsDialogueOpen;
        bool cutscenePlaying = HotelGuildCutsceneController.IsCutscenePlaying;
        if (_rootGroup != null)
        {
            float targetAlpha = cutscenePlaying ? 0f : (dialogueOpen ? 0.65f : 1f);
            _rootGroup.alpha = Mathf.Lerp(_rootGroup.alpha, targetAlpha, Time.unscaledDeltaTime * 8f);
        }

        float targetYaw = _player.eulerAngles.y;
        if (Camera.main != null)
            targetYaw = Camera.main.transform.eulerAngles.y;

        _currentYawDeg = Mathf.LerpAngle(_currentYawDeg, targetYaw, Time.deltaTime * 12f);

        Vector3 camPos = _player.position;
        camPos.y += cameraHeightOffset;
        _minimapCam.transform.position = camPos;
        _minimapCam.orthographicSize = Mathf.Lerp(_minimapCam.orthographicSize, orthographicSize, Time.deltaTime * 10f);

        if (rotateWithView)
        {
            _minimapCam.transform.rotation = Quaternion.Euler(90f, _currentYawDeg, 0f);
            float relPlayerYaw = Mathf.DeltaAngle(_currentYawDeg, _player.eulerAngles.y);
            if (_playerArrowRect != null)
                _playerArrowRect.localRotation = Quaternion.Euler(0f, 0f, -relPlayerYaw);
            UpdateNorthBadgePosition(_currentYawDeg);
        }
        else
        {
            _minimapCam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            if (_playerArrowRect != null)
                _playerArrowRect.localRotation = Quaternion.Euler(0f, 0f, -_player.eulerAngles.y);
            UpdateNorthBadgePosition(0f);
        }

        UpdateGpsRoutePath();
        UpdateRadarBlips();
        UpdateDistrictLabel();
    }

    private void HandleControls()
    {
        if (HotelGuildCutsceneController.IsCutscenePlaying || (RPGDialogueManager.Instance != null && RPGDialogueManager.Instance.IsDialogueOpen))
            return;

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.mKey.wasPressedThisFrame)
            rotateWithView = !rotateWithView;
        if (kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame || kb.rightBracketKey.wasPressedThisFrame)
            orthographicSize = Mathf.Clamp(orthographicSize - zoomStep, minOrthoSize, maxOrthoSize);
        if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame || kb.leftBracketKey.wasPressedThisFrame)
            orthographicSize = Mathf.Clamp(orthographicSize + zoomStep, minOrthoSize, maxOrthoSize);
#else
        if (Input.GetKeyDown(KeyCode.M))
            rotateWithView = !rotateWithView;
        if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus) || Input.GetKeyDown(KeyCode.RightBracket))
            orthographicSize = Mathf.Clamp(orthographicSize - zoomStep, minOrthoSize, maxOrthoSize);
        if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus) || Input.GetKeyDown(KeyCode.LeftBracket))
            orthographicSize = Mathf.Clamp(orthographicSize + zoomStep, minOrthoSize, maxOrthoSize);
#endif
    }

    private void UpdateNorthBadgePosition(float mapYawDeg)
    {
        if (_northBadgeRect == null) return;
        float angleRad = (90f + mapYawDeg) * Mathf.Deg2Rad;
        float rimRadius = minimapDiameter * 0.485f;
        _northBadgeRect.anchoredPosition = new Vector2(
            Mathf.Cos(angleRad) * rimRadius,
            Mathf.Sin(angleRad) * rimRadius
        );
    }

    private Vector2 WorldToMinimapLocalUnclamped(Vector3 worldPos)
    {
        Vector3 delta = worldPos - _player.position;
        float dx = delta.x;
        float dz = delta.z;

        float mapYaw = rotateWithView ? _currentYawDeg : 0f;
        float rad = mapYaw * Mathf.Deg2Rad;
        float cos = Mathf.Cos(rad);
        float sin = Mathf.Sin(rad);

        float rx = dx * cos - dz * sin;
        float ry = dx * sin + dz * cos;

        float ortho = Mathf.Max(1f, _minimapCam.orthographicSize);
        float innerRadiusPx = minimapDiameter * 0.44f;
        return new Vector2((rx / ortho) * innerRadiusPx, (ry / ortho) * innerRadiusPx);
    }

    private Vector2 WorldToMinimapLocal(Vector3 worldPos, float maxPixelRadius, bool clampToRim, out bool isInsideCircle)
    {
        Vector2 v = WorldToMinimapLocalUnclamped(worldPos);
        float mag = v.magnitude;
        isInsideCircle = mag <= maxPixelRadius;

        if (clampToRim && mag > maxPixelRadius && mag > 0.001f)
            v = (v / mag) * maxPixelRadius;

        return v;
    }

    // =========================================================================
    // GTA-STYLE GOLDEN GPS ROUTE LINE INSIDE THE CIRCULAR MINIMAP
    // =========================================================================
    private void UpdateGpsRoutePath()
    {
        var hud = MayorGuidanceHUD.Instance;
        bool shouldDraw = showGpsRoute && hud != null && hud.HasActiveMissionTarget && _player != null && _routeContainer != null;

        if (!shouldDraw)
        {
            HideAllRouteSegments();
            return;
        }

        Vector3 targetWorld = GetActiveTargetPosition(hud);

        if (Time.time >= _nextRouteCalcTime)
        {
            _nextRouteCalcTime = Time.time + routeRecalcInterval;
            ComputeWorldRoutePoints(_player.position, targetWorld);
        }

        if (_routeWorldPoints.Count < 2)
        {
            HideAllRouteSegments();
            return;
        }

        // Always anchor start of route directly to the live player position for 60fps silky motion
        _routeWorldPoints[0] = _player.position;
        _routeWorldPoints[_routeWorldPoints.Count - 1] = targetWorld;

        int segCount = _routeWorldPoints.Count - 1;
        EnsureRouteSegmentPool(segCount);

        for (int i = 0; i < _routeFillSegments.Count; i++)
        {
            if (i >= segCount)
            {
                _routeOutlineSegments[i].gameObject.SetActive(false);
                _routeFillSegments[i].gameObject.SetActive(false);
                continue;
            }

            Vector2 pA = WorldToMinimapLocalUnclamped(_routeWorldPoints[i]);
            Vector2 pB = WorldToMinimapLocalUnclamped(_routeWorldPoints[i + 1]);
            Vector2 diff = pB - pA;
            float len = diff.magnitude;

            // Skip completely off-map distant segments for crisp performance
            float cullR = minimapDiameter * 1.4f;
            if (len < 0.5f || (pA.magnitude > cullR && pB.magnitude > cullR))
            {
                _routeOutlineSegments[i].gameObject.SetActive(false);
                _routeFillSegments[i].gameObject.SetActive(false);
                continue;
            }

            Vector2 mid = (pA + pB) * 0.5f;
            float angle = Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg;

            PositionSegment(_routeOutlineSegments[i], mid, len + routeLineWidth * 0.6f, routeLineWidth + 3.2f, angle);
            PositionSegment(_routeFillSegments[i], mid, len + routeLineWidth * 0.35f, routeLineWidth, angle);
        }
    }

    private void PositionSegment(RectTransform rect, Vector2 center, float length, float thickness, float angleDeg)
    {
        if (!rect.gameObject.activeSelf) rect.gameObject.SetActive(true);
        rect.anchoredPosition = center;
        rect.sizeDelta = new Vector2(length, thickness);
        rect.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
    }

    private void ComputeWorldRoutePoints(Vector3 startWorld, Vector3 targetWorld)
    {
        _routeWorldPoints.Clear();
        _routeWorldPoints.Add(startWorld);

        bool gotNav = false;
        if (NavMesh.SamplePosition(startWorld, out NavMeshHit startHit, 6f, NavMesh.AllAreas)
            && NavMesh.SamplePosition(targetWorld, out NavMeshHit endHit, 8f, NavMesh.AllAreas))
        {
            if (NavMesh.CalculatePath(startHit.position, endHit.position, NavMesh.AllAreas, _navPath)
                && _navPath.corners != null && _navPath.corners.Length >= 2)
            {
                gotNav = true;
                for (int i = 1; i < _navPath.corners.Length; i++)
                {
                    Vector3 c = _navPath.corners[i];
                    if (Vector3.Distance(_routeWorldPoints[_routeWorldPoints.Count - 1], c) > 1.2f)
                        _routeWorldPoints.Add(c);
                }
            }
        }

        // Always finish cleanly at the exact target position
        if (!gotNav || Vector3.Distance(_routeWorldPoints[_routeWorldPoints.Count - 1], targetWorld) > 1.5f)
        {
            _routeWorldPoints.Add(targetWorld);
        }
    }

    private void EnsureRouteSegmentPool(int needed)
    {
        while (_routeFillSegments.Count < needed)
        {
            var outObj = new GameObject("RouteOut", typeof(RectTransform), typeof(Image));
            outObj.transform.SetParent(_routeContainer, false);
            var outImg = outObj.GetComponent<Image>();
            outImg.color = routeOutlineColor;
            outImg.raycastTarget = false;
            var outR = outObj.GetComponent<RectTransform>();
            outR.anchorMin = new Vector2(0.5f, 0.5f);
            outR.anchorMax = new Vector2(0.5f, 0.5f);
            outR.pivot = new Vector2(0.5f, 0.5f);
            outObj.SetActive(false);
            _routeOutlineSegments.Add(outR);

            var fillObj = new GameObject("RouteFill", typeof(RectTransform), typeof(Image));
            fillObj.transform.SetParent(_routeContainer, false);
            var fillImg = fillObj.GetComponent<Image>();
            fillImg.color = routeGoldColor;
            fillImg.raycastTarget = false;
            var fillR = fillObj.GetComponent<RectTransform>();
            fillR.anchorMin = new Vector2(0.5f, 0.5f);
            fillR.anchorMax = new Vector2(0.5f, 0.5f);
            fillR.pivot = new Vector2(0.5f, 0.5f);
            fillObj.SetActive(false);
            _routeFillSegments.Add(fillR);
        }

        // Keep all outlines behind all gold fills so joints blend seamlessly
        for (int i = 0; i < _routeOutlineSegments.Count; i++)
            _routeOutlineSegments[i].SetSiblingIndex(i);
        for (int i = 0; i < _routeFillSegments.Count; i++)
            _routeFillSegments[i].SetSiblingIndex(_routeOutlineSegments.Count + i);
    }

    private void HideAllRouteSegments()
    {
        for (int i = 0; i < _routeOutlineSegments.Count; i++)
            if (_routeOutlineSegments[i].gameObject.activeSelf) _routeOutlineSegments[i].gameObject.SetActive(false);
        for (int i = 0; i < _routeFillSegments.Count; i++)
            if (_routeFillSegments[i].gameObject.activeSelf) _routeFillSegments[i].gameObject.SetActive(false);
    }

    private Vector3 GetActiveTargetPosition(MayorGuidanceHUD hud)
    {
        if (hud.CurrentStage == MayorGuidanceHUD.GuidanceStage.HeadToMayor)
        {
            Vector3 p = _player.position;
            bool insideGuild = p.x >= 166.5f && p.x <= 216.0f && Mathf.Abs(p.z - (-151.5f)) <= 18.0f && Mathf.Abs(p.y - 40.98f) <= 4.5f;
            return insideGuild ? hud.ActiveTargetWorldPos : hud.guildHallDoorWorldPos;
        }
        return hud.ActiveTargetWorldPos;
    }

    // =========================================================================
    // RADAR BLIPS (TOWN NPCS, PALADINS, AND LOCKED MISSION CONTACT DIAMOND)
    // =========================================================================
    private void UpdateRadarBlips()
    {
        if (_blipsContainer == null || _player == null) return;

        float maxDotRadius = minimapDiameter * 0.415f;
        var hud = MayorGuidanceHUD.Instance;
        Transform lockedMissionTf = hud != null ? hud.ActiveTargetTransform : null;

        if (showNpcBlips)
        {
            EnsureBlipPool(_npcBlipPool, _trackedNpcs.Count, 9.5f, new Color(0.76f, 0.90f, 1.0f, 0.85f));
            for (int i = 0; i < _npcBlipPool.Count; i++)
            {
                bool active = i < _trackedNpcs.Count && _trackedNpcs[i] != null && _trackedNpcs[i].gameObject.activeInHierarchy;
                if (!active || _trackedNpcs[i] == lockedMissionTf)
                {
                    if (_npcBlipPool[i].gameObject.activeSelf) _npcBlipPool[i].gameObject.SetActive(false);
                    continue;
                }

                Transform t = _trackedNpcs[i];
                if (Mathf.Abs(t.position.y - _player.position.y) > 28f)
                {
                    if (_npcBlipPool[i].gameObject.activeSelf) _npcBlipPool[i].gameObject.SetActive(false);
                    continue;
                }

                Vector2 pt = WorldToMinimapLocal(t.position, maxDotRadius, clampToRim: false, out bool inside);
                _npcBlipPool[i].gameObject.SetActive(inside);
                if (inside)
                    _npcBlipPool[i].rectTransform.anchoredPosition = pt;
            }
        }

        if (showPaladinBlips)
        {
            EnsureBlipPool(_paladinBlipPool, _trackedPaladins.Count, 11.5f, new Color(1.0f, 0.56f, 0.34f, 0.96f));
            for (int i = 0; i < _paladinBlipPool.Count; i++)
            {
                bool active = i < _trackedPaladins.Count && _trackedPaladins[i] != null && _trackedPaladins[i].gameObject.activeInHierarchy;
                if (!active)
                {
                    if (_paladinBlipPool[i].gameObject.activeSelf) _paladinBlipPool[i].gameObject.SetActive(false);
                    continue;
                }

                Vector2 pt = WorldToMinimapLocal(_trackedPaladins[i].position, maxDotRadius, clampToRim: false, out bool inside);
                _paladinBlipPool[i].gameObject.SetActive(inside);
                if (inside)
                    _paladinBlipPool[i].rectTransform.anchoredPosition = pt;
            }
        }

        // Pulsing Gold Diamond Blip locked to the active mission NPC (or Guild/Mayor)
        if (_missionBlipRect != null)
        {
            bool showMission = hud != null && hud.HasActiveMissionTarget;
            _missionBlipRect.gameObject.SetActive(showMission);

            if (showMission)
            {
                Vector3 targetPos = GetActiveTargetPosition(hud);
                Vector2 pt = WorldToMinimapLocal(targetPos, minimapDiameter * 0.43f, clampToRim: true, out _);
                _missionBlipRect.anchoredPosition = pt;
                float pulse = 1f + Mathf.Sin(Time.unscaledTime * 4.0f) * 0.13f;
                _missionBlipRect.localScale = Vector3.one * pulse;
            }
        }
    }

    private void UpdateDistrictLabel()
    {
        if (_districtText == null || _player == null) return;
        Vector3 p = _player.position;

        string district;
        if (p.x >= 166.5f && p.x <= 216.0f && Mathf.Abs(p.z - (-151.5f)) <= 18.0f && Mathf.Abs(p.y - 40.98f) <= 4.5f)
            district = "Mayor's Guild Hall";
        else if (p.y >= 39.0f && p.x >= 95.0f)
            district = "Sun Temple Forecourt";
        else if (p.y >= 28.5f)
            district = "Upper Promenade";
        else if (p.y >= 18.0f)
            district = "Mid-Town Avenue";
        else if (p.y >= 14.0f)
            district = "Furnished Terrace";
        else if (p.x >= -44f && p.x <= -18f && p.z >= -38f && p.z <= -12f)
            district = "Paladin Arena";
        else if (p.y >= 10.0f)
            district = "Lower Town Plaza";
        else
            district = "South Courtyard";

        if (_districtText.text != district)
            _districtText.text = district;
    }

    private void EnsureBlipPool(List<Image> pool, int needed, float sizePx, Color tint)
    {
        while (pool.Count < needed)
        {
            var obj = new GameObject("RadarBlip", typeof(RectTransform), typeof(Image));
            obj.transform.SetParent(_blipsContainer, false);
            var r = obj.GetComponent<RectTransform>();
            r.anchorMin = new Vector2(0.5f, 0.5f);
            r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(sizePx, sizePx);

            var img = obj.GetComponent<Image>();
            if (_npcDotSprite != null) img.sprite = _npcDotSprite;
            img.color = tint;
            img.raycastTarget = false;
            obj.SetActive(false);
            pool.Add(img);
        }
    }

    private void RefreshTrackedEntities()
    {
        _trackedNpcs.Clear();
        _trackedPaladins.Clear();

#if UNITY_2023_1_OR_NEWER
        var npcs = FindObjectsByType<NPCController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var paladins = FindObjectsByType<PaladinDuelAnchor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#else
        var npcs = FindObjectsOfType<NPCController>();
        var paladins = FindObjectsOfType<PaladinDuelAnchor>();
#endif

        for (int i = 0; i < npcs.Length; i++)
        {
            if (npcs[i] == null || npcs[i].IsMayorNPC) continue;
            _trackedNpcs.Add(npcs[i].transform);
        }

        for (int i = 0; i < paladins.Length; i++)
        {
            if (paladins[i] == null) continue;
            _trackedPaladins.Add(paladins[i].transform);
        }
    }

    private void FindPlayer()
    {
#if UNITY_2023_1_OR_NEWER
        var tpc = FindFirstObjectByType<StarterAssets.ThirdPersonController>();
#else
        var tpc = FindObjectOfType<StarterAssets.ThirdPersonController>();
#endif
        if (tpc != null && tpc.gameObject.activeInHierarchy)
        {
            _player = tpc.transform;
            return;
        }

        var arm = GameObject.Find("PlayerArmature");
        if (arm != null && arm.activeInHierarchy)
            _player = arm.transform;
    }

    private void SetupMinimapCamera()
    {
        _renderTex = new RenderTexture(512, 512, 16, RenderTextureFormat.ARGB32)
        {
            name = "MinimapRenderTexture",
            antiAliasing = 2,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        _renderTex.Create();

        var camObj = new GameObject("MinimapCamera");
        camObj.transform.SetParent(transform, false);
        camObj.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

        _minimapCam = camObj.AddComponent<Camera>();
        _minimapCam.orthographic = true;
        _minimapCam.orthographicSize = orthographicSize;
        _minimapCam.nearClipPlane = 1f;
        _minimapCam.farClipPlane = 260f;
        _minimapCam.depth = -10f;
        _minimapCam.clearFlags = CameraClearFlags.SolidColor;
        _minimapCam.backgroundColor = new Color(0.08f, 0.13f, 0.19f, 1f);
        _minimapCam.allowHDR = false;
        _minimapCam.allowMSAA = true;
        _minimapCam.useOcclusionCulling = false;
        _minimapCam.cullingMask = ~(1 << LayerMask.NameToLayer("UI"));
        _minimapCam.targetTexture = _renderTex;
    }

    private void BuildMinimapUI()
    {
        Sprite maskSprite = Resources.Load<Sprite>(MaskSpritePath);
        Sprite frameSprite = Resources.Load<Sprite>(FrameSpritePath);
        Sprite arrowSprite = Resources.Load<Sprite>(ArrowSpritePath);
        Sprite northSprite = Resources.Load<Sprite>(NorthBadgeSpritePath);
        Sprite plaqueSprite = Resources.Load<Sprite>(NameplateSpritePath);
        _npcDotSprite = Resources.Load<Sprite>(NpcDotSpritePath);
        _guildDiamondSprite = Resources.Load<Sprite>(GuildDiamondSpritePath);

        var canvasObj = new GameObject("CircularMinimapCanvas");
        canvasObj.transform.SetParent(transform, false);
        _canvas = canvasObj.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 86;

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        var rootObj = new GameObject("MinimapRoot", typeof(RectTransform), typeof(CanvasGroup));
        rootObj.transform.SetParent(canvasObj.transform, false);
        _rootGroup = rootObj.GetComponent<CanvasGroup>();
        _minimapRoot = rootObj.GetComponent<RectTransform>();
        _minimapRoot.anchorMin = new Vector2(1f, 1f);
        _minimapRoot.anchorMax = new Vector2(1f, 1f);
        _minimapRoot.pivot = new Vector2(1f, 1f);
        _minimapRoot.sizeDelta = new Vector2(minimapDiameter, minimapDiameter);
        _minimapRoot.anchoredPosition = new Vector2(-topRightMargin.x, -topRightMargin.y);

        // 1) Circular Mask
        var maskObj = new GameObject("CircularMask", typeof(RectTransform), typeof(Image), typeof(Mask));
        maskObj.transform.SetParent(rootObj.transform, false);
        var maskRect = maskObj.GetComponent<RectTransform>();
        maskRect.anchorMin = Vector2.zero;
        maskRect.anchorMax = Vector2.one;
        maskRect.offsetMin = new Vector2(10f, 10f);
        maskRect.offsetMax = new Vector2(-10f, -10f);

        var maskImg = maskObj.GetComponent<Image>();
        if (maskSprite != null) maskImg.sprite = maskSprite;
        maskImg.color = Color.white;
        maskImg.raycastTarget = false;

        var mask = maskObj.GetComponent<Mask>();
        mask.showMaskGraphic = false;

        // 2) Live Minimap Camera Feed
        var rawObj = new GameObject("MinimapFeed", typeof(RectTransform), typeof(RawImage));
        rawObj.transform.SetParent(maskObj.transform, false);
        _mapImageRect = rawObj.GetComponent<RectTransform>();
        _mapImageRect.anchorMin = Vector2.zero;
        _mapImageRect.anchorMax = Vector2.one;
        _mapImageRect.offsetMin = Vector2.zero;
        _mapImageRect.offsetMax = Vector2.zero;

        var rawImg = rawObj.GetComponent<RawImage>();
        rawImg.texture = _renderTex;
        rawImg.color = new Color(0.96f, 0.96f, 0.96f, 1f);
        rawImg.raycastTarget = false;

        // 3) GTA-Style Glowing Golden GPS Route Layer (clipped neatly inside circular mask!)
        var routeObj = new GameObject("GpsRouteLayer", typeof(RectTransform));
        routeObj.transform.SetParent(maskObj.transform, false);
        _routeContainer = routeObj.GetComponent<RectTransform>();
        _routeContainer.anchorMin = Vector2.zero;
        _routeContainer.anchorMax = Vector2.one;
        _routeContainer.offsetMin = Vector2.zero;
        _routeContainer.offsetMax = Vector2.zero;

        // 4) Radar Blips Container
        var blipsObj = new GameObject("RadarBlips", typeof(RectTransform));
        blipsObj.transform.SetParent(maskObj.transform, false);
        _blipsContainer = blipsObj.GetComponent<RectTransform>();
        _blipsContainer.anchorMin = Vector2.zero;
        _blipsContainer.anchorMax = Vector2.one;
        _blipsContainer.offsetMin = Vector2.zero;
        _blipsContainer.offsetMax = Vector2.zero;

        // 5) Central Player Directional Chevron
        var arrowObj = new GameObject("PlayerArrow", typeof(RectTransform), typeof(Image));
        arrowObj.transform.SetParent(maskObj.transform, false);
        _playerArrowRect = arrowObj.GetComponent<RectTransform>();
        _playerArrowRect.anchorMin = new Vector2(0.5f, 0.5f);
        _playerArrowRect.anchorMax = new Vector2(0.5f, 0.5f);
        _playerArrowRect.pivot = new Vector2(0.5f, 0.5f);
        _playerArrowRect.sizeDelta = new Vector2(26f, 26f);

        var arrowImg = arrowObj.GetComponent<Image>();
        if (arrowSprite != null) arrowImg.sprite = arrowSprite;
        else arrowImg.color = new Color(1f, 0.92f, 0.55f, 1f);
        arrowImg.raycastTarget = false;

        // 6) Ornate Double Antique-Gold Circular Compass Frame
        var frameObj = new GameObject("CircularGoldFrame", typeof(RectTransform), typeof(Image));
        frameObj.transform.SetParent(rootObj.transform, false);
        var frameRect = frameObj.GetComponent<RectTransform>();
        frameRect.anchorMin = Vector2.zero;
        frameRect.anchorMax = Vector2.one;
        frameRect.offsetMin = Vector2.zero;
        frameRect.offsetMax = Vector2.zero;

        var frameImg = frameObj.GetComponent<Image>();
        if (frameSprite != null) frameImg.sprite = frameSprite;
        else frameImg.color = new Color(0.84f, 0.70f, 0.36f, 0.85f);
        frameImg.raycastTarget = false;

        // 7) Locked Mission Target Gold Diamond Blip (clamped cleanly to circular rim!)
        var missionObj = new GameObject("LockedMissionBlip", typeof(RectTransform), typeof(Image));
        missionObj.transform.SetParent(rootObj.transform, false);
        _missionBlipRect = missionObj.GetComponent<RectTransform>();
        _missionBlipRect.anchorMin = new Vector2(0.5f, 0.5f);
        _missionBlipRect.anchorMax = new Vector2(0.5f, 0.5f);
        _missionBlipRect.pivot = new Vector2(0.5f, 0.5f);
        _missionBlipRect.sizeDelta = new Vector2(30f, 30f);

        var mImg = missionObj.GetComponent<Image>();
        if (_guildDiamondSprite != null) mImg.sprite = _guildDiamondSprite;
        else mImg.color = new Color(1f, 0.86f, 0.36f, 1f);
        mImg.raycastTarget = false;
        missionObj.SetActive(false);

        // 8) Orbiting North 'N' Compass Badge
        var northObj = new GameObject("NorthBadge", typeof(RectTransform), typeof(Image));
        northObj.transform.SetParent(rootObj.transform, false);
        _northBadgeRect = northObj.GetComponent<RectTransform>();
        _northBadgeRect.anchorMin = new Vector2(0.5f, 0.5f);
        _northBadgeRect.anchorMax = new Vector2(0.5f, 0.5f);
        _northBadgeRect.pivot = new Vector2(0.5f, 0.5f);
        _northBadgeRect.sizeDelta = new Vector2(30f, 30f);

        var nImg = northObj.GetComponent<Image>();
        if (northSprite != null) nImg.sprite = northSprite;
        else nImg.color = new Color(0.10f, 0.14f, 0.21f, 0.96f);
        nImg.raycastTarget = false;

        var nTxtObj = new GameObject("NLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
        nTxtObj.transform.SetParent(northObj.transform, false);
        var ntr = nTxtObj.GetComponent<RectTransform>();
        ntr.anchorMin = Vector2.zero;
        ntr.anchorMax = Vector2.one;
        ntr.offsetMin = Vector2.zero;
        ntr.offsetMax = Vector2.zero;

        var nTmp = nTxtObj.GetComponent<TextMeshProUGUI>();
        nTmp.text = "N";
        nTmp.fontSize = 16f;
        nTmp.fontStyle = FontStyles.Bold;
        nTmp.alignment = TextAlignmentOptions.Center;
        nTmp.color = new Color(0.96f, 0.84f, 0.48f, 1f);
        nTmp.raycastTarget = false;

        // 9) District Name Plaque directly beneath the circular minimap
        var plaqueObj = new GameObject("DistrictPlaque", typeof(RectTransform), typeof(Image));
        plaqueObj.transform.SetParent(rootObj.transform, false);
        var pr = plaqueObj.GetComponent<RectTransform>();
        pr.anchorMin = new Vector2(0.5f, 0f);
        pr.anchorMax = new Vector2(0.5f, 0f);
        pr.pivot = new Vector2(0.5f, 1f);
        pr.sizeDelta = new Vector2(236f, 38f);
        pr.anchoredPosition = new Vector2(0f, -8f);

        var pImg = plaqueObj.GetComponent<Image>();
        if (plaqueSprite != null)
        {
            pImg.sprite = plaqueSprite;
            pImg.type = Image.Type.Sliced;
            pImg.color = Color.white;
        }
        else
        {
            pImg.color = new Color(0.09f, 0.13f, 0.19f, 0.92f);
        }
        pImg.raycastTarget = false;

        var dtObj = new GameObject("DistrictLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
        dtObj.transform.SetParent(plaqueObj.transform, false);
        var dtr = dtObj.GetComponent<RectTransform>();
        dtr.anchorMin = Vector2.zero;
        dtr.anchorMax = Vector2.one;
        dtr.offsetMin = new Vector2(22f, 2f);
        dtr.offsetMax = new Vector2(-22f, -2f);

        _districtText = dtObj.GetComponent<TextMeshProUGUI>();
        _districtText.text = "South Courtyard";
        _districtText.fontSize = 17f;
        _districtText.alignment = TextAlignmentOptions.Center;
        _districtText.color = new Color(0.95f, 0.93f, 0.84f, 1f);
        _districtText.raycastTarget = false;
        _districtText.enableAutoSizing = true;
        _districtText.fontSizeMin = 13f;
        _districtText.fontSizeMax = 17f;
    }
}
