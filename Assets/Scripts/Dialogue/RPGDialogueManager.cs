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
/// Supports both classic linear conversations (e.g. Mayor voiced council scene) and
/// interactive branching conversations with side-by-side hexagonal player choice pills ([1]/[2]/[3]).
/// </summary>
public class RPGDialogueManager : MonoBehaviour
{
    public static RPGDialogueManager Instance { get; private set; }

    public static event Action<string, Transform> OnConversationStarted;
    public static event Action<string, Transform> OnConversationCompleted;

    [Header("UI References (Auto-created or auto-upgraded if already in scene)")]
    [SerializeField] private Canvas dialogueCanvas;
    [SerializeField] private GameObject dialoguePanelRoot;
    [SerializeField] private TextMeshProUGUI speakerNameText;
    [SerializeField] private TextMeshProUGUI bodyText;
    [SerializeField] private Button nextButton;
    [SerializeField] private TextMeshProUGUI nextButtonLabel;
    [SerializeField] private RectTransform choiceListContainer;

    [Header("Hierarchy Layout")]
    [Tooltip("When true, respects whatever position/size you set on ChoiceListContainer & DialoguePanel in the Hierarchy.")]
    [SerializeField] private bool preserveHierarchyChoiceLayout = true;

    [Header("Visual Style & Typewriter")]
    [SerializeField] private float charactersPerSecond = 52f;
    [SerializeField] private string nextLabelText = "Next  >";
    [SerializeField] private string finishLabelText = "Close  >";
    [SerializeField] private bool allowKeyboardAdvance = true;
    [SerializeField] private float openInputDebounce = 0.18f;

    [Header("Player Interaction")]
    [SerializeField] private float playerFaceNpcTurnSpeed = 8f;

    public bool IsDialogueOpen { get; private set; }
    public Transform CurrentSpeakingNpc => _speakingNpcTransform;

    private readonly List<DialogueConversationLine> _activeLines = new List<DialogueConversationLine>();
    private readonly List<DialogueChoiceOption> _activeChoices = new List<DialogueChoiceOption>();
    private int _currentIndex;
    private string _defaultSpeakerName = "NPC";
    private AudioSource _activeVoiceSource;
    private AudioSource _fallbackVoiceSource;
    private AudioSource _uiSfxSource;
    private Action _onConversationComplete;

    private AudioClip _chimeClip;
    private AudioClip _selectClip;

    private Coroutine _typewriterCo;
    private bool _isTyping;
    private string _currentFullLine = string.Empty;
    private float _openedAtTime;
    private float _lastChoiceActionTime;

    // Interactive choice pills UI
    private RectTransform _choiceContainerRect;
    private readonly List<ChoicePillView> _choicePills = new List<ChoicePillView>();
    private int _highlightedChoiceIndex = 0;

    private Sprite _panelSprite;
    private Sprite _nameplateSprite;
    private Sprite _buttonSprite;
    private Sprite _choiceHoverSprite;
    private bool _styledForMockup;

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
    private const string ChoiceHoverSpriteResource = "UI/Dialogue/UI_DialogueBox_ChoiceHover";
    private const string ChimeAudioResource = "Audio/UI/UI_Dialogue_Chime";
    private const string SelectAudioResource = "Audio/UI/UI_Dialogue_Select";

    private class ChoicePillView
    {
        public GameObject root;
        public Button button;
        public Image background;
        public TextMeshProUGUI label;
        public int index;
    }

    private class ChoiceHoverHandler : MonoBehaviour, IPointerEnterHandler
    {
        public RPGDialogueManager manager;
        public int choiceIndex;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (manager != null)
                manager.SetHighlightedChoice(choiceIndex);
        }
    }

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
            _fallbackVoiceSource.spatialBlend = 0f;
            _fallbackVoiceSource.volume = 1f;
        }
        return _fallbackVoiceSource;
    }

    private AudioSource EnsureUISfxSource()
    {
        if (_uiSfxSource == null)
        {
            var sfxObj = new GameObject("DialogueUISfxSource");
            sfxObj.transform.SetParent(transform, false);
            _uiSfxSource = sfxObj.AddComponent<AudioSource>();
            _uiSfxSource.playOnAwake = false;
            _uiSfxSource.loop = false;
            _uiSfxSource.spatialBlend = 0f;
            _uiSfxSource.volume = 0.65f;
        }
        return _uiSfxSource;
    }

    private void LoadResourcesIfNeeded()
    {
        if (_panelSprite == null) _panelSprite = Resources.Load<Sprite>(PanelSpriteResource);
        if (_nameplateSprite == null) _nameplateSprite = Resources.Load<Sprite>(NameplateSpriteResource);
        if (_buttonSprite == null) _buttonSprite = Resources.Load<Sprite>(ButtonSpriteResource);
        if (_choiceHoverSprite == null) _choiceHoverSprite = Resources.Load<Sprite>(ChoiceHoverSpriteResource);
        if (_chimeClip == null) _chimeClip = Resources.Load<AudioClip>(ChimeAudioResource);
        if (_selectClip == null) _selectClip = Resources.Load<AudioClip>(SelectAudioResource);
    }

    private void PlayUISfx(AudioClip clip)
    {
        if (clip == null) return;
        var src = EnsureUISfxSource();
        src.PlayOneShot(clip, 0.72f);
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
        if (_choiceContainerRect != null)
            _choiceContainerRect.gameObject.SetActive(false);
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

        if (!allowKeyboardAdvance) return;
        if (Time.unscaledTime - _openedAtTime < openInputDebounce) return;
        if (Time.unscaledTime - _lastChoiceActionTime < 0.14f) return;

        bool showingChoicesNow = ShouldShowChoicesForCurrentLine();

        if (showingChoicesNow)
        {
            int numKey = GetChoiceNumberKeyPressed();
            if (numKey >= 0 && numKey < _activeChoices.Count)
            {
                SelectChoice(numKey);
                return;
            }

            if (WasUpPressed())
            {
                int nextIdx = (_highlightedChoiceIndex - 1 + _activeChoices.Count) % _activeChoices.Count;
                SetHighlightedChoice(nextIdx);
                return;
            }
            if (WasDownPressed())
            {
                int nextIdx = (_highlightedChoiceIndex + 1) % _activeChoices.Count;
                SetHighlightedChoice(nextIdx);
                return;
            }
            if (WasEscapePressed())
            {
                CancelConversation();
                return;
            }
            if (WasAdvanceKeyPressed())
            {
                if (_isTyping)
                {
                    FinishTypingImmediately();
                }
                else
                {
                    SelectChoice(Mathf.Clamp(_highlightedChoiceIndex, 0, _activeChoices.Count - 1));
                }
                return;
            }
        }
        else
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

    private bool WasUpPressed()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        return kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame);
#else
        return Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W);
#endif
    }

    private bool WasDownPressed()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        return kb != null && (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame);
#else
        return Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S);
#endif
    }

    private bool WasEscapePressed()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        return kb != null && kb.escapeKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.Escape);
#endif
    }

    private int GetChoiceNumberKeyPressed()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return -1;
        if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) return 0;
        if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) return 1;
        if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) return 2;
        if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) return 3;
        return -1;
#else
        if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1)) return 0;
        if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) return 1;
        if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)) return 2;
        if (Input.GetKeyDown(KeyCode.Alpha4) || Input.GetKeyDown(KeyCode.Keypad4)) return 3;
        return -1;
#endif
    }

    /// <summary>
    /// Opens a classic linear RPG dialogue sequence (used by Mayor voiced cutscene & standard NPCs).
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
        StartConversationWithChoices(
            defaultSpeaker: defaultSpeaker,
            lines: lines,
            choicesAtEnd: null,
            playerTransform: playerTransform,
            npcTransform: npcTransform,
            lockPlayer: lockPlayer,
            npcVoiceSource: npcVoiceSource,
            onComplete: onComplete
        );
    }

    /// <summary>
    /// Opens an interactive conversation that plays 1 or more lines and presents
    /// side-by-side hexagonal player reply choice pills ([1]/[2]/[3]) on the final line.
    /// </summary>
    public void StartConversationWithChoices(
        string defaultSpeaker,
        IList<DialogueConversationLine> lines,
        IList<DialogueChoiceOption> choicesAtEnd,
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

        SetChoiceList(choicesAtEnd);

        _currentIndex = 0;
        _activeVoiceSource = npcVoiceSource != null ? npcVoiceSource : EnsureFallbackVoiceSource();
        _onConversationComplete = onComplete;
        _speakingNpcTransform = npcTransform;
        _openedAtTime = Time.unscaledTime;
        _lastChoiceActionTime = Time.unscaledTime;
        IsDialogueOpen = true;

        if (lockPlayer && playerTransform != null)
            LockPlayerControls(playerTransform);

        if (dialoguePanelRoot != null)
            dialoguePanelRoot.SetActive(true);

        OnConversationStarted?.Invoke(_defaultSpeakerName, _speakingNpcTransform);
        ShowLine(_currentIndex);
    }

    /// <summary>
    /// Seamlessly transitions the already-open dialogue box to a new beat (lines + optional follow-up choices)
    /// without unlocking controls or flickering the box.
    /// </summary>
    public void ContinueConversation(IList<DialogueConversationLine> lines, IList<DialogueChoiceOption> choicesAtEnd = null)
    {
        if (!IsDialogueOpen) return;

        if (lines == null || lines.Count == 0)
        {
            CompleteConversation();
            return;
        }

        _activeLines.Clear();
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i] != null && !string.IsNullOrWhiteSpace(lines[i].text))
                _activeLines.Add(lines[i]);
        }

        if (_activeLines.Count == 0)
        {
            CompleteConversation();
            return;
        }

        SetChoiceList(choicesAtEnd);
        _currentIndex = 0;
        _lastChoiceActionTime = Time.unscaledTime;
        ShowLine(0);
    }

    public void CloseActiveConversation()
    {
        if (!IsDialogueOpen) return;
        CompleteConversation();
    }

    private void SetChoiceList(IList<DialogueChoiceOption> choices)
    {
        _activeChoices.Clear();
        if (choices != null)
        {
            for (int i = 0; i < choices.Count && i < 4; i++)
            {
                if (choices[i] != null && !string.IsNullOrWhiteSpace(choices[i].label))
                    _activeChoices.Add(choices[i]);
            }
        }
        _highlightedChoiceIndex = 0;
    }

    private bool ShouldShowChoicesForCurrentLine()
    {
        return _activeChoices.Count > 0 && _currentIndex == _activeLines.Count - 1;
    }

    public void OnNextClicked()
    {
        if (!IsDialogueOpen) return;

        if (_isTyping)
        {
            FinishTypingImmediately();
            return;
        }

        if (ShouldShowChoicesForCurrentLine())
            return;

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

    private void SelectChoice(int idx)
    {
        if (!IsDialogueOpen) return;
        if (idx < 0 || idx >= _activeChoices.Count) return;

        _lastChoiceActionTime = Time.unscaledTime;
        PlayUISfx(_selectClip);

        var chosen = _activeChoices[idx];
        var action = chosen.onSelected;

        if (action != null)
        {
            action.Invoke();
        }
        else
        {
            CompleteConversation();
        }
    }

    public void CancelConversation()
    {
        if (!IsDialogueOpen) return;

        string speaker = _defaultSpeakerName;
        Transform npcRef = _speakingNpcTransform;

        StopTypewriter();
        if (_activeVoiceSource != null)
            _activeVoiceSource.Stop();

        if (dialoguePanelRoot != null)
            dialoguePanelRoot.SetActive(false);
        if (_choiceContainerRect != null)
            _choiceContainerRect.gameObject.SetActive(false);

        UnlockPlayerControls();
        IsDialogueOpen = false;
        _activeLines.Clear();
        _activeChoices.Clear();

        var callback = _onConversationComplete;
        _onConversationComplete = null;
        callback?.Invoke();
        OnConversationCompleted?.Invoke(speaker, npcRef);
    }

    private void CompleteConversation()
    {
        string speaker = _defaultSpeakerName;
        Transform npcRef = _speakingNpcTransform;

        StopTypewriter();
        if (_activeVoiceSource != null)
            _activeVoiceSource.Stop();

        if (dialoguePanelRoot != null)
            dialoguePanelRoot.SetActive(false);
        if (_choiceContainerRect != null)
            _choiceContainerRect.gameObject.SetActive(false);

        UnlockPlayerControls();
        IsDialogueOpen = false;
        _activeLines.Clear();
        _activeChoices.Clear();

        var callback = _onConversationComplete;
        _onConversationComplete = null;
        callback?.Invoke();
        OnConversationCompleted?.Invoke(speaker, npcRef);
    }

    private void ShowLine(int index)
    {
        var line = _activeLines[index];
        string speaker = string.IsNullOrWhiteSpace(line.speakerName) ? _defaultSpeakerName : line.speakerName;

        if (speakerNameText != null)
            speakerNameText.text = speaker;

        bool showChoices = ShouldShowChoicesForCurrentLine();
        UpdatePanelAndChoiceLayout(showChoices);

        if (nextButton != null)
            nextButton.gameObject.SetActive(!showChoices);

        if (nextButtonLabel != null)
            nextButtonLabel.text = (index == _activeLines.Count - 1) ? finishLabelText : nextLabelText;

        // Play voice clip if provided (e.g. Mayor); otherwise play subtle antique UI chime
        if (line.voiceClip != null)
        {
            var src = _activeVoiceSource != null ? _activeVoiceSource : EnsureFallbackVoiceSource();
            src.Stop();
            src.clip = line.voiceClip;
            src.Play();
        }
        else
        {
            if (_activeVoiceSource != null) _activeVoiceSource.Stop();
            PlayUISfx(_chimeClip);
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

    private void UpdatePanelAndChoiceLayout(bool showChoices)
    {
        if (dialoguePanelRoot != null && !preserveHierarchyChoiceLayout)
        {
            var panelRect = dialoguePanelRoot.GetComponent<RectTransform>();
            if (panelRect != null)
            {
                panelRect.anchorMin = new Vector2(0.5f, 0f);
                panelRect.anchorMax = new Vector2(0.5f, 0f);
                panelRect.pivot = new Vector2(0.5f, 0f);
                if (showChoices)
                {
                    panelRect.sizeDelta = new Vector2(880f, 224f);
                    panelRect.anchoredPosition = new Vector2(-280f, 34f);
                }
                else
                {
                    panelRect.sizeDelta = new Vector2(1020f, 224f);
                    panelRect.anchoredPosition = new Vector2(0f, 34f);
                }
            }
        }
        else if (dialoguePanelRoot != null && preserveHierarchyChoiceLayout)
        {
            // Gently shift panel left only if it sits right over ChoiceListContainer when choices open
            var panelRect = dialoguePanelRoot.GetComponent<RectTransform>();
            if (panelRect != null && showChoices && Mathf.Abs(panelRect.anchoredPosition.x) < 10f && panelRect.sizeDelta.x > 900f)
            {
                panelRect.sizeDelta = new Vector2(880f, panelRect.sizeDelta.y);
                panelRect.anchoredPosition = new Vector2(-280f, panelRect.anchoredPosition.y);
            }
        }

        if (_choiceContainerRect == null) return;

        _choiceContainerRect.gameObject.SetActive(showChoices);
        if (!showChoices) return;

        // Populate choice pills
        EnsureChoicePillCount(_activeChoices.Count);
        for (int i = 0; i < _choicePills.Count; i++)
        {
            bool active = i < _activeChoices.Count;
            _choicePills[i].root.SetActive(active);
            if (active)
            {
                _choicePills[i].label.text = $"[{i + 1}]  {_activeChoices[i].label}";
            }
        }

        SetHighlightedChoice(0);
    }

    private void SetHighlightedChoice(int index)
    {
        if (_activeChoices.Count == 0) return;
        _highlightedChoiceIndex = Mathf.Clamp(index, 0, _activeChoices.Count - 1);

        for (int i = 0; i < _choicePills.Count; i++)
        {
            if (!_choicePills[i].root.activeSelf) continue;
            bool isFocused = (i == _highlightedChoiceIndex);

            if (_choicePills[i].background != null)
            {
                if (isFocused && _choiceHoverSprite != null)
                {
                    _choicePills[i].background.sprite = _choiceHoverSprite;
                    _choicePills[i].background.type = Image.Type.Sliced;
                    _choicePills[i].background.color = Color.white;
                }
                else if (_buttonSprite != null)
                {
                    _choicePills[i].background.sprite = _buttonSprite;
                    _choicePills[i].background.type = Image.Type.Sliced;
                    _choicePills[i].background.color = isFocused
                        ? new Color(1.18f, 1.12f, 0.95f, 1f)
                        : Color.white;
                }
                else
                {
                    _choicePills[i].background.color = isFocused
                        ? new Color(0.28f, 0.27f, 0.20f, 0.96f)
                        : new Color(0.11f, 0.16f, 0.23f, 0.94f);
                }
            }

            if (_choicePills[i].label != null)
            {
                _choicePills[i].label.color = isFocused
                    ? new Color(1f, 0.96f, 0.84f, 1f)
                    : new Color(0.92f, 0.93f, 0.95f, 1f);
            }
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
        LoadResourcesIfNeeded();
        EnsureEventSystem();

        if (dialoguePanelRoot != null && speakerNameText != null && bodyText != null && nextButton != null)
        {
            nextButton.onClick.RemoveListener(OnNextClicked);
            nextButton.onClick.AddListener(OnNextClicked);
            ApplyMockupStylingAndEnsureChoices();
            return;
        }

        BuildDefaultDialogueUI();
        ApplyMockupStylingAndEnsureChoices();
    }

    private void ApplyMockupStylingAndEnsureChoices()
    {
        if (!_styledForMockup)
        {
            _styledForMockup = true;

            if (dialoguePanelRoot != null)
            {
                var panelImg = dialoguePanelRoot.GetComponent<Image>();
                if (panelImg != null && _panelSprite != null)
                {
                    panelImg.sprite = _panelSprite;
                    panelImg.type = Image.Type.Sliced;
                    panelImg.color = Color.white;
                }

                // Upgrade overlapping pointed hexagonal speaker nameplate
                var nameplateTf = dialoguePanelRoot.transform.Find("SpeakerNameplate");
                if (nameplateTf != null)
                {
                    var nr = nameplateTf.GetComponent<RectTransform>();
                    if (nr != null)
                    {
                        nr.anchorMin = new Vector2(0f, 1f);
                        nr.anchorMax = new Vector2(0f, 1f);
                        nr.pivot = new Vector2(0f, 0.5f);
                        nr.sizeDelta = new Vector2(290f, 56f);
                        nr.anchoredPosition = new Vector2(18f, 2f);
                    }
                    var ni = nameplateTf.GetComponent<Image>();
                    if (ni != null && _nameplateSprite != null)
                    {
                        ni.sprite = _nameplateSprite;
                        ni.type = Image.Type.Sliced;
                        ni.color = Color.white;
                    }
                }
            }

            if (speakerNameText != null)
            {
                var str = speakerNameText.GetComponent<RectTransform>();
                if (str != null)
                {
                    str.offsetMin = new Vector2(28f, 4f);
                    str.offsetMax = new Vector2(-28f, -4f);
                }
                speakerNameText.fontSize = 26f;
                speakerNameText.enableAutoSizing = true;
                speakerNameText.fontSizeMin = 19f;
                speakerNameText.fontSizeMax = 26f;
                speakerNameText.color = new Color(0.97f, 0.95f, 0.89f, 1f);
            }

            if (bodyText != null)
            {
                var br = bodyText.GetComponent<RectTransform>();
                if (br != null)
                {
                    br.offsetMin = new Vector2(44f, 44f);
                    br.offsetMax = new Vector2(-44f, -44f);
                }
                bodyText.fontSize = 28f;
                bodyText.lineSpacing = 8f;
                bodyText.color = new Color(0.95f, 0.95f, 0.96f, 1f);
            }

            if (nextButton != null)
            {
                var br = nextButton.GetComponent<RectTransform>();
                if (br != null)
                {
                    br.sizeDelta = new Vector2(168f, 46f);
                    br.anchoredPosition = new Vector2(-30f, 20f);
                }
                var bi = nextButton.GetComponent<Image>();
                if (bi != null && _buttonSprite != null)
                {
                    bi.sprite = _buttonSprite;
                    bi.type = Image.Type.Sliced;
                    bi.color = Color.white;
                }
            }
        }

        EnsureChoiceContainer();
    }

    private void EnsureChoiceContainer()
    {
        if (_choiceContainerRect == null && choiceListContainer != null)
            _choiceContainerRect = choiceListContainer;

        if (_choiceContainerRect == null && dialogueCanvas != null)
        {
            var existing = dialogueCanvas.transform.Find("ChoiceListContainer");
            if (existing != null)
                _choiceContainerRect = existing.GetComponent<RectTransform>();
        }

        if (_choiceContainerRect != null)
        {
            choiceListContainer = _choiceContainerRect;
            BindExistingChoicePills();
            return;
        }

        if (dialogueCanvas == null) return;

        var containerObj = new GameObject("ChoiceListContainer", typeof(RectTransform), typeof(VerticalLayoutGroup));
        containerObj.transform.SetParent(dialogueCanvas.transform, false);

        _choiceContainerRect = containerObj.GetComponent<RectTransform>();
        choiceListContainer = _choiceContainerRect;
        _choiceContainerRect.anchorMin = new Vector2(0.5f, 0f);
        _choiceContainerRect.anchorMax = new Vector2(0.5f, 0f);
        _choiceContainerRect.pivot = new Vector2(0.5f, 0f);
        _choiceContainerRect.sizeDelta = new Vector2(540f, 224f);
        _choiceContainerRect.anchoredPosition = new Vector2(450f, 34f);

        var vlg = containerObj.GetComponent<VerticalLayoutGroup>();
        vlg.spacing = 10f;
        vlg.padding = new RectOffset(0, 0, 8, 8);
        vlg.childAlignment = TextAnchor.MiddleCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        containerObj.SetActive(false);
        EnsureChoicePillCount(3);
    }

    private void BindExistingChoicePills()
    {
        if (_choiceContainerRect == null) return;
        if (_choicePills.Count > 0) return;

        for (int i = 0; i < _choiceContainerRect.childCount; i++)
        {
            Transform child = _choiceContainerRect.GetChild(i);
            if (child == null) continue;
            var btn = child.GetComponent<Button>();
            var img = child.GetComponent<Image>();
            var tmp = child.GetComponentInChildren<TextMeshProUGUI>(true);
            if (btn == null || tmp == null) continue;

            int capturedIdx = _choicePills.Count;
            btn.transition = Selectable.Transition.None;
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() => SelectChoice(capturedIdx));

            var hover = child.GetComponent<ChoiceHoverHandler>();
            if (hover == null) hover = child.gameObject.AddComponent<ChoiceHoverHandler>();
            hover.manager = this;
            hover.choiceIndex = capturedIdx;

            _choicePills.Add(new ChoicePillView
            {
                root = child.gameObject,
                button = btn,
                background = img,
                label = tmp,
                index = capturedIdx
            });
        }

        EnsureChoicePillCount(3);
    }

    private void EnsureChoicePillCount(int needed)
    {
        if (_choiceContainerRect == null) return;

        while (_choicePills.Count < needed)
        {
            int idx = _choicePills.Count;
            var pillObj = new GameObject($"ChoicePill_{idx + 1}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            pillObj.transform.SetParent(_choiceContainerRect, false);

            var le = pillObj.GetComponent<LayoutElement>();
            le.preferredHeight = 62f;
            le.minHeight = 58f;

            var img = pillObj.GetComponent<Image>();
            if (_buttonSprite != null)
            {
                img.sprite = _buttonSprite;
                img.type = Image.Type.Sliced;
                img.color = Color.white;
            }
            else
            {
                img.color = new Color(0.11f, 0.16f, 0.23f, 0.94f);
            }

            var btn = pillObj.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            int capturedIdx = idx;
            btn.onClick.AddListener(() => SelectChoice(capturedIdx));

            var hover = pillObj.AddComponent<ChoiceHoverHandler>();
            hover.manager = this;
            hover.choiceIndex = capturedIdx;

            var txtObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtObj.transform.SetParent(pillObj.transform, false);
            var tr = txtObj.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(36f, 6f);
            tr.offsetMax = new Vector2(-36f, -6f);

            var tmp = txtObj.GetComponent<TextMeshProUGUI>();
            tmp.fontSize = 22f;
            tmp.alignment = TextAlignmentOptions.MidlineLeft;
            tmp.color = new Color(0.95f, 0.95f, 0.96f, 1f);
            tmp.raycastTarget = false;
#if UNITY_6000_0_OR_NEWER
            tmp.textWrappingMode = TextWrappingModes.Normal;
#else
            tmp.enableWordWrapping = true;
#endif
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 17f;
            tmp.fontSizeMax = 22f;

            _choicePills.Add(new ChoicePillView
            {
                root = pillObj,
                button = btn,
                background = img,
                label = tmp,
                index = capturedIdx
            });
        }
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
    /// Builds the antique-gold & slate-navy RPG dialogue box Canvas programmatically.
    /// </summary>
    public void BuildDefaultDialogueUI()
    {
        LoadResourcesIfNeeded();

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

        var panelObj = new GameObject("DialoguePanel", typeof(RectTransform), typeof(Image));
        panelObj.transform.SetParent(dialogueCanvas.transform, false);
        dialoguePanelRoot = panelObj;

        var panelRect = panelObj.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.5f, 0f);
        panelRect.anchorMax = new Vector2(0.5f, 0f);
        panelRect.pivot = new Vector2(0.5f, 0f);
        panelRect.sizeDelta = new Vector2(1020f, 224f);
        panelRect.anchoredPosition = new Vector2(0f, 34f);

        var panelImg = panelObj.GetComponent<Image>();
        if (_panelSprite != null)
        {
            panelImg.sprite = _panelSprite;
            panelImg.type = Image.Type.Sliced;
            panelImg.color = Color.white;
        }
        else
        {
            panelImg.color = new Color(0.09f, 0.13f, 0.19f, 0.92f);
        }

        var namePlateObj = new GameObject("SpeakerNameplate", typeof(RectTransform), typeof(Image));
        namePlateObj.transform.SetParent(panelObj.transform, false);

        var nameRect = namePlateObj.GetComponent<RectTransform>();
        nameRect.anchorMin = new Vector2(0f, 1f);
        nameRect.anchorMax = new Vector2(0f, 1f);
        nameRect.pivot = new Vector2(0f, 0.5f);
        nameRect.sizeDelta = new Vector2(290f, 56f);
        nameRect.anchoredPosition = new Vector2(18f, 2f);

        var nameImg = namePlateObj.GetComponent<Image>();
        if (_nameplateSprite != null)
        {
            nameImg.sprite = _nameplateSprite;
            nameImg.type = Image.Type.Sliced;
            nameImg.color = Color.white;
        }
        else
        {
            nameImg.color = new Color(0.11f, 0.16f, 0.24f, 0.96f);
        }

        var nameTextObj = new GameObject("SpeakerNameText", typeof(RectTransform), typeof(TextMeshProUGUI));
        nameTextObj.transform.SetParent(namePlateObj.transform, false);
        var nameTextRect = nameTextObj.GetComponent<RectTransform>();
        nameTextRect.anchorMin = Vector2.zero;
        nameTextRect.anchorMax = Vector2.one;
        nameTextRect.offsetMin = new Vector2(28f, 4f);
        nameTextRect.offsetMax = new Vector2(-28f, -4f);

        speakerNameText = nameTextObj.GetComponent<TextMeshProUGUI>();
        speakerNameText.text = "City Guard";
        speakerNameText.fontSize = 26f;
        speakerNameText.alignment = TextAlignmentOptions.Center;
        speakerNameText.color = new Color(0.97f, 0.95f, 0.89f, 1f);
        speakerNameText.raycastTarget = false;

        var bodyObj = new GameObject("DialogueBodyText", typeof(RectTransform), typeof(TextMeshProUGUI));
        bodyObj.transform.SetParent(panelObj.transform, false);
        var bodyRect = bodyObj.GetComponent<RectTransform>();
        bodyRect.anchorMin = Vector2.zero;
        bodyRect.anchorMax = Vector2.one;
        bodyRect.offsetMin = new Vector2(44f, 44f);
        bodyRect.offsetMax = new Vector2(-44f, -44f);

        bodyText = bodyObj.GetComponent<TextMeshProUGUI>();
        bodyText.text = "";
        bodyText.fontSize = 28f;
        bodyText.lineSpacing = 8f;
        bodyText.alignment = TextAlignmentOptions.TopLeft;
#if UNITY_6000_0_OR_NEWER
        bodyText.textWrappingMode = TextWrappingModes.Normal;
#else
        bodyText.enableWordWrapping = true;
#endif
        bodyText.color = new Color(0.95f, 0.95f, 0.96f, 1f);
        bodyText.raycastTarget = false;

        var btnObj = new GameObject("NextButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnObj.transform.SetParent(panelObj.transform, false);
        var btnRect = btnObj.GetComponent<RectTransform>();
        btnRect.anchorMin = new Vector2(1f, 0f);
        btnRect.anchorMax = new Vector2(1f, 0f);
        btnRect.pivot = new Vector2(1f, 0f);
        btnRect.sizeDelta = new Vector2(168f, 46f);
        btnRect.anchoredPosition = new Vector2(-30f, 20f);

        var btnImg = btnObj.GetComponent<Image>();
        if (_buttonSprite != null)
        {
            btnImg.sprite = _buttonSprite;
            btnImg.type = Image.Type.Sliced;
            btnImg.color = Color.white;
        }
        else
        {
            btnImg.color = new Color(0.14f, 0.20f, 0.30f, 0.94f);
        }

        nextButton = btnObj.GetComponent<Button>();
        nextButton.targetGraphic = btnImg;
        var colors = nextButton.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.16f, 1.12f, 0.95f, 1f);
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
        btnTextRect.offsetMin = new Vector2(16f, 2f);
        btnTextRect.offsetMax = new Vector2(-16f, -2f);

        nextButtonLabel = btnTextObj.GetComponent<TextMeshProUGUI>();
        nextButtonLabel.text = nextLabelText;
        nextButtonLabel.fontSize = 21f;
        nextButtonLabel.alignment = TextAlignmentOptions.Center;
        nextButtonLabel.color = new Color(0.97f, 0.95f, 0.89f, 1f);
        nextButtonLabel.raycastTarget = false;
    }
}
