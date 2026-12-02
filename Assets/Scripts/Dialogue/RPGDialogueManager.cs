using System;
using System.Collections;
using System.Collections.Generic;
using StarterAssets;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

/// <summary>
/// Industry-style RPG Dialogue Manager matching The Awakened's antique-gold & slate-navy UI.
/// Automatically builds its Canvas & EventSystem at runtime if not already placed in the scene,
/// or binds cleanly to a pre-built Canvas created via 'The Awakened/UI/Create RPG Dialogue Canvas'.
/// </summary>
public class RPGDialogueManager : MonoBehaviour
{
    public static RPGDialogueManager Instance { get; private set; }

    [Header("UI References (Auto-created if left empty)")]
    [SerializeField] private Canvas dialogueCanvas;
    [SerializeField] private GameObject dialoguePanelRoot;
    [SerializeField] private TextMeshProUGUI speakerNameText;
    [SerializeField] private TextMeshProUGUI bodyText;
    [SerializeField] private Button nextButton;
    [SerializeField] private TextMeshProUGUI nextButtonLabel;

    [Header("Visual Style & Typewriter")]
    [SerializeField] private float charactersPerSecond = 45f;
    [SerializeField] private string nextLabelText = "Next  >";
    [SerializeField] private string finishLabelText = "Next  >";
    [SerializeField] private bool allowKeyboardAdvance = true;
    [SerializeField] private float openInputDebounce = 0.18f;

    [Header("Player Interaction")]
    [SerializeField] private float playerFaceNpcTurnSpeed = 8f;

    public bool IsDialogueOpen { get; private set; }

    private readonly List<DialogueConversationLine> _activeLines = new List<DialogueConversationLine>();
    private int _currentIndex;
    private string _defaultSpeakerName = "NPC";
    private AudioSource _activeVoiceSource;
    private AudioSource _fallbackVoiceSource;
    private Action _onConversationComplete;

    private Coroutine _typewriterCo;
    private bool _isTyping;
    private string _currentFullLine = string.Empty;
    private float _openedAtTime;

    // Player lock state restoration
    private Transform _lockedPlayerTransform;
    private Transform _speakingNpcTransform;
    private ThirdPersonController _lockedThirdPersonController;
    private StarterAssetsInputs _lockedStarterInputs;
    private bool _didLockPlayer;
    private bool _prevCursorLocked;
    private bool _prevCursorInputForLook;
    private CursorLockMode _prevCursorLockMode;
    private bool _prevCursorVisible;

    private const string PanelSpriteResource = "UI/Dialogue/UI_DialogueBox_Panel";
    private const string NameplateSpriteResource = "UI/Dialogue/UI_DialogueBox_Nameplate";
    private const string ButtonSpriteResource = "UI/Dialogue/UI_DialogueBox_Button";

    public static RPGDialogueManager EnsureInstance()
    {
        if (Instance != null)
            return Instance;

#if UNITY_2023_1_OR_NEWER
        var existing = FindFirstObjectByType<RPGDialogueManager>();
#else
        var existing = FindObjectOfType<RPGDialogueManager>();
#endif
        if (existing != null)
        {
            Instance = existing;
            existing.EnsureUIReady();
            return existing;
        }

        var go = new GameObject("RPGDialogueManager");
        var mgr = go.AddComponent<RPGDialogueManager>();
        mgr.EnsureUIReady();
        return mgr;
    }

    private AudioSource EnsureFallbackVoiceSource()
    {
        if (_fallbackVoiceSource == null)
        {
            _fallbackVoiceSource = GetComponent<AudioSource>();
            if (_fallbackVoiceSource == null)
                _fallbackVoiceSource = gameObject.AddComponent<AudioSource>();
            _fallbackVoiceSource.playOnAwake = false;
            _fallbackVoiceSource.loop = false;
            _fallbackVoiceSource.spatialBlend = 0f; // Clear 2D dialogue audio
            _fallbackVoiceSource.volume = 1f;
        }
        return _fallbackVoiceSource;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        EnsureUIReady();

        if (dialoguePanelRoot != null)
            dialoguePanelRoot.SetActive(false);
    }

    private void Update()
    {
        if (!IsDialogueOpen) return;

        // Smoothly rotate player toward the speaking NPC while talking
        if (_didLockPlayer && _lockedPlayerTransform != null && _speakingNpcTransform != null)
        {
            Vector3 dir = _speakingNpcTransform.position - _lockedPlayerTransform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.001f)
            {
                Quaternion target = Quaternion.LookRotation(dir);
                _lockedPlayerTransform.rotation = Quaternion.Slerp(
                    _lockedPlayerTransform.rotation,
                    target,
                    Time.deltaTime * playerFaceNpcTurnSpeed
                );
            }
        }

        if (allowKeyboardAdvance && Time.unscaledTime - _openedAtTime >= openInputDebounce)
        {
            if (WasAdvanceKeyPressed())
            {
                OnNextClicked();
            }
        }
    }

    private bool WasAdvanceKeyPressed()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null)
        {
            return kb.spaceKey.wasPressedThisFrame
                || kb.enterKey.wasPressedThisFrame
                || kb.numpadEnterKey.wasPressedThisFrame
                || kb.eKey.wasPressedThisFrame;
        }
        return false;
#else
        return Input.GetKeyDown(KeyCode.Space)
            || Input.GetKeyDown(KeyCode.Return)
            || Input.GetKeyDown(KeyCode.E);
#endif
    }

    /// <summary>
    /// Opens the RPG dialogue box with a sequence of lines.
    /// </summary>
    public void StartConversation(
        string defaultSpeaker,
        IList<DialogueConversationLine> lines,
        Transform playerTransform = null,
        Transform npcTransform = null,
        bool lockPlayer = true,
        AudioSource npcVoiceSource = null,
        Action onComplete = null)
    {
        if (lines == null || lines.Count == 0)
        {
            onComplete?.Invoke();
            return;
        }

        EnsureUIReady();

        // If another dialogue was open, close cleanly first
        if (IsDialogueOpen)
            CancelConversation();

        _defaultSpeakerName = string.IsNullOrWhiteSpace(defaultSpeaker) ? "NPC" : defaultSpeaker;
        _activeLines.Clear();
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i] != null && !string.IsNullOrWhiteSpace(lines[i].text))
                _activeLines.Add(lines[i]);
        }

        if (_activeLines.Count == 0)
        {
            onComplete?.Invoke();
            return;
        }

        _currentIndex = 0;
        _activeVoiceSource = npcVoiceSource != null ? npcVoiceSource : EnsureFallbackVoiceSource();
        _onConversationComplete = onComplete;
        _speakingNpcTransform = npcTransform;
        _openedAtTime = Time.unscaledTime;
        IsDialogueOpen = true;

        if (lockPlayer && playerTransform != null)
            LockPlayerControls(playerTransform);

        if (dialoguePanelRoot != null)
            dialoguePanelRoot.SetActive(true);

        ShowLine(_currentIndex);
    }

    public void OnNextClicked()
    {
        if (!IsDialogueOpen) return;

        // If currently revealing text, instantly complete the line first
        if (_isTyping)
        {
            FinishTypingImmediately();
            return;
        }

        _currentIndex++;
        if (_currentIndex < _activeLines.Count)
        {
            ShowLine(_currentIndex);
        }
        else
        {
            CompleteConversation();
        }
    }

    public void CancelConversation()
    {
        if (!IsDialogueOpen) return;

        StopTypewriter();
        if (_activeVoiceSource != null)
            _activeVoiceSource.Stop();

        if (dialoguePanelRoot != null)
            dialoguePanelRoot.SetActive(false);

        UnlockPlayerControls();
        IsDialogueOpen = false;
        _activeLines.Clear();

        var callback = _onConversationComplete;
        _onConversationComplete = null;
        callback?.Invoke();
    }

    private void CompleteConversation()
    {
        StopTypewriter();
        if (_activeVoiceSource != null)
            _activeVoiceSource.Stop();

        if (dialoguePanelRoot != null)
            dialoguePanelRoot.SetActive(false);

        UnlockPlayerControls();
        IsDialogueOpen = false;
        _activeLines.Clear();

        var callback = _onConversationComplete;
        _onConversationComplete = null;
        callback?.Invoke();
    }

    private void ShowLine(int index)
    {
        var line = _activeLines[index];
        string speaker = string.IsNullOrWhiteSpace(line.speakerName) ? _defaultSpeakerName : line.speakerName;

        if (speakerNameText != null)
            speakerNameText.text = speaker;

        if (nextButtonLabel != null)
            nextButtonLabel.text = (index == _activeLines.Count - 1) ? finishLabelText : nextLabelText;

        if (_activeVoiceSource != null)
        {
            _activeVoiceSource.Stop();
            if (line.voiceClip != null)
            {
                _activeVoiceSource.clip = line.voiceClip;
                _activeVoiceSource.Play();
            }
        }
        else if (line.voiceClip != null)
        {
            var src = EnsureFallbackVoiceSource();
            src.Stop();
            src.clip = line.voiceClip;
            src.Play();
        }

        _currentFullLine = line.text;
        StopTypewriter();

        if (charactersPerSecond <= 0f)
        {
            if (bodyText != null) bodyText.text = _currentFullLine;
            _isTyping = false;
        }
        else
        {
            _typewriterCo = StartCoroutine(TypewriterRoutine(_currentFullLine));
        }
    }

    private IEnumerator TypewriterRoutine(string fullText)
    {
        _isTyping = true;
        if (bodyText != null)
        {
            bodyText.text = fullText;
            bodyText.maxVisibleCharacters = 0;
        }

        int total = fullText.Length;
        float visible = 0f;

        while (visible < total)
        {
            visible += Time.unscaledDeltaTime * charactersPerSecond;
            if (bodyText != null)
                bodyText.maxVisibleCharacters = Mathf.Min(total, Mathf.FloorToInt(visible));
            yield return null;
        }

        if (bodyText != null)
            bodyText.maxVisibleCharacters = total;

        _isTyping = false;
        _typewriterCo = null;
    }

    private void FinishTypingImmediately()
    {
        StopTypewriter();
        if (bodyText != null)
        {
            bodyText.text = _currentFullLine;
            bodyText.maxVisibleCharacters = int.MaxValue;
        }
        _isTyping = false;
    }

    private void StopTypewriter()
    {
        if (_typewriterCo != null)
        {
            StopCoroutine(_typewriterCo);
            _typewriterCo = null;
        }
    }

    private void LockPlayerControls(Transform playerTransform)
    {
        _lockedPlayerTransform = playerTransform;
        _lockedThirdPersonController = playerTransform.GetComponentInParent<ThirdPersonController>();
        if (_lockedThirdPersonController == null)
            _lockedThirdPersonController = playerTransform.GetComponentInChildren<ThirdPersonController>();

        _lockedStarterInputs = playerTransform.GetComponentInParent<StarterAssetsInputs>();
        if (_lockedStarterInputs == null)
            _lockedStarterInputs = playerTransform.GetComponentInChildren<StarterAssetsInputs>();

        _prevCursorLockMode = Cursor.lockState;
        _prevCursorVisible = Cursor.visible;

        if (_lockedStarterInputs != null)
        {
            _prevCursorLocked = _lockedStarterInputs.cursorLocked;
            _prevCursorInputForLook = _lockedStarterInputs.cursorInputForLook;

            _lockedStarterInputs.move = Vector2.zero;
            _lockedStarterInputs.look = Vector2.zero;
            _lockedStarterInputs.jump = false;
            _lockedStarterInputs.sprint = false;
            _lockedStarterInputs.cursorLocked = false;
            _lockedStarterInputs.cursorInputForLook = false;
        }

        if (_lockedThirdPersonController != null)
            _lockedThirdPersonController.SetDialogueLocked(true);

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        _didLockPlayer = true;
    }

    private void UnlockPlayerControls()
    {
        if (!_didLockPlayer) return;

        if (_lockedThirdPersonController != null)
            _lockedThirdPersonController.SetDialogueLocked(false);

        if (_lockedStarterInputs != null)
        {
            _lockedStarterInputs.cursorLocked = _prevCursorLocked;
            _lockedStarterInputs.cursorInputForLook = _prevCursorInputForLook;
            _lockedStarterInputs.move = Vector2.zero;
            _lockedStarterInputs.look = Vector2.zero;
            _lockedStarterInputs.jump = false;
        }

        Cursor.lockState = _prevCursorLockMode;
        Cursor.visible = _prevCursorVisible;

        _didLockPlayer = false;
        _lockedPlayerTransform = null;
        _speakingNpcTransform = null;
        _lockedThirdPersonController = null;
        _lockedStarterInputs = null;
    }

    public void EnsureUIReady()
    {
        EnsureEventSystem();

        if (dialoguePanelRoot != null && speakerNameText != null && bodyText != null && nextButton != null)
        {
            nextButton.onClick.RemoveListener(OnNextClicked);
            nextButton.onClick.AddListener(OnNextClicked);
            return;
        }

        BuildDefaultDialogueUI();
    }

    private void EnsureEventSystem()
    {
#if UNITY_2023_1_OR_NEWER
        var es = FindFirstObjectByType<EventSystem>();
#else
        var es = FindObjectOfType<EventSystem>();
#endif
        if (es != null) return;

        var esObj = new GameObject("EventSystem");
        esObj.AddComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM
        esObj.AddComponent<InputSystemUIInputModule>();
#else
        esObj.AddComponent<StandaloneInputModule>();
#endif
    }

    /// <summary>
    /// Builds the exact antique-gold & slate-navy RPG dialogue box Canvas programmatically.
    /// Can also be invoked from Editor menu 'The Awakened/UI/Create RPG Dialogue Canvas'.
    /// </summary>
    public void BuildDefaultDialogueUI()
    {
        Sprite panelSprite = Resources.Load<Sprite>(PanelSpriteResource);
        Sprite nameplateSprite = Resources.Load<Sprite>(NameplateSpriteResource);
        Sprite buttonSprite = Resources.Load<Sprite>(ButtonSpriteResource);

        // 1) Root Canvas
        if (dialogueCanvas == null)
        {
            var canvasObj = new GameObject("RPGDialogueCanvas");
            canvasObj.transform.SetParent(transform, false);
            dialogueCanvas = canvasObj.AddComponent<Canvas>();
            dialogueCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            dialogueCanvas.sortingOrder = 100;

            var scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            canvasObj.AddComponent<GraphicRaycaster>();
        }

        // 2) Main Dialogue Panel (Bottom-Center, exact proportions of reference)
        var panelObj = new GameObject("DialoguePanel", typeof(RectTransform), typeof(Image));
        panelObj.transform.SetParent(dialogueCanvas.transform, false);
        dialoguePanelRoot = panelObj;

        var panelRect = panelObj.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.5f, 0f);
        panelRect.anchorMax = new Vector2(0.5f, 0f);
        panelRect.pivot = new Vector2(0.5f, 0f);
        panelRect.sizeDelta = new Vector2(1000f, 220f);
        panelRect.anchoredPosition = new Vector2(0f, 28f);

        var panelImg = panelObj.GetComponent<Image>();
        if (panelSprite != null)
        {
            panelImg.sprite = panelSprite;
            panelImg.type = Image.Type.Sliced;
            panelImg.color = Color.white;
        }
        else
        {
            panelImg.color = new Color(0.16f, 0.24f, 0.34f, 0.88f);
        }

        // 3) Overlapping Nameplate Tab (Top-Left perched over the top gold border)
        var namePlateObj = new GameObject("SpeakerNameplate", typeof(RectTransform), typeof(Image));
        namePlateObj.transform.SetParent(panelObj.transform, false);

        var nameRect = namePlateObj.GetComponent<RectTransform>();
        nameRect.anchorMin = new Vector2(0f, 1f);
        nameRect.anchorMax = new Vector2(0f, 1f);
        nameRect.pivot = new Vector2(0f, 0.5f);
        nameRect.sizeDelta = new Vector2(245f, 48f);
        nameRect.anchoredPosition = new Vector2(28f, -2f);

        var nameImg = namePlateObj.GetComponent<Image>();
        if (nameplateSprite != null)
        {
            nameImg.sprite = nameplateSprite;
            nameImg.type = Image.Type.Sliced;
            nameImg.color = Color.white;
        }
        else
        {
            nameImg.color = new Color(0.14f, 0.22f, 0.32f, 0.96f);
        }

        var nameTextObj = new GameObject("SpeakerNameText", typeof(RectTransform), typeof(TextMeshProUGUI));
        nameTextObj.transform.SetParent(namePlateObj.transform, false);
        var nameTextRect = nameTextObj.GetComponent<RectTransform>();
        nameTextRect.anchorMin = Vector2.zero;
        nameTextRect.anchorMax = Vector2.one;
        nameTextRect.offsetMin = new Vector2(12f, 4f);
        nameTextRect.offsetMax = new Vector2(-12f, -4f);

        speakerNameText = nameTextObj.GetComponent<TextMeshProUGUI>();
        speakerNameText.text = "Mayor";
        speakerNameText.fontSize = 27f;
        speakerNameText.fontStyle = FontStyles.Normal;
        speakerNameText.alignment = TextAlignmentOptions.Center;
        speakerNameText.color = new Color(0.95f, 0.96f, 0.98f, 1f);
        speakerNameText.raycastTarget = false;

        // 4) Dialogue Body Text
        var bodyObj = new GameObject("DialogueBodyText", typeof(RectTransform), typeof(TextMeshProUGUI));
        bodyObj.transform.SetParent(panelObj.transform, false);
        var bodyRect = bodyObj.GetComponent<RectTransform>();
        bodyRect.anchorMin = Vector2.zero;
        bodyRect.anchorMax = Vector2.one;
        bodyRect.offsetMin = new Vector2(38f, 64f);
        bodyRect.offsetMax = new Vector2(-38f, -38f);

        bodyText = bodyObj.GetComponent<TextMeshProUGUI>();
        bodyText.text = "Whats going on?";
        bodyText.fontSize = 29f;
        bodyText.alignment = TextAlignmentOptions.TopLeft;
#if UNITY_6000_0_OR_NEWER
        bodyText.textWrappingMode = TextWrappingModes.Normal;
#else
        bodyText.enableWordWrapping = true;
#endif
        bodyText.color = new Color(0.94f, 0.95f, 0.97f, 1f);
        bodyText.raycastTarget = false;

        // 5) 'Next >' Button (Bottom-Right corner inside main box)
        var btnObj = new GameObject("NextButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnObj.transform.SetParent(panelObj.transform, false);
        var btnRect = btnObj.GetComponent<RectTransform>();
        btnRect.anchorMin = new Vector2(1f, 0f);
        btnRect.anchorMax = new Vector2(1f, 0f);
        btnRect.pivot = new Vector2(1f, 0f);
        btnRect.sizeDelta = new Vector2(132f, 42f);
        btnRect.anchoredPosition = new Vector2(-28f, 22f);

        var btnImg = btnObj.GetComponent<Image>();
        if (buttonSprite != null)
        {
            btnImg.sprite = buttonSprite;
            btnImg.type = Image.Type.Sliced;
            btnImg.color = Color.white;
        }
        else
        {
            btnImg.color = new Color(0.18f, 0.27f, 0.39f, 0.94f);
        }

        nextButton = btnObj.GetComponent<Button>();
        nextButton.targetGraphic = btnImg;
        var colors = nextButton.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
        colors.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
        colors.selectedColor = Color.white;
        nextButton.colors = colors;
        nextButton.onClick.RemoveListener(OnNextClicked);
        nextButton.onClick.AddListener(OnNextClicked);

        var btnTextObj = new GameObject("NextButtonText", typeof(RectTransform), typeof(TextMeshProUGUI));
        btnTextObj.transform.SetParent(btnObj.transform, false);
        var btnTextRect = btnTextObj.GetComponent<RectTransform>();
        btnTextRect.anchorMin = Vector2.zero;
        btnTextRect.anchorMax = Vector2.one;
        btnTextRect.offsetMin = new Vector2(8f, 2f);
        btnTextRect.offsetMax = new Vector2(-8f, -2f);

        nextButtonLabel = btnTextObj.GetComponent<TextMeshProUGUI>();
        nextButtonLabel.text = nextLabelText;
        nextButtonLabel.fontSize = 21f;
        nextButtonLabel.alignment = TextAlignmentOptions.Center;
        nextButtonLabel.color = new Color(0.95f, 0.96f, 0.98f, 1f);
        nextButtonLabel.raycastTarget = false;
    }
}
