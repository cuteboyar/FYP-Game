using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Manages the GTA-style 6-NPC named mission chain guiding the player through the city to the Mayor's Guild Hall,
/// plus free-roam [E] conversations with all other 60+ town NPCs, spoken male/female/Hunter voices,
/// and passive ambient street chatter.
/// </summary>
public class CityNPCInteractionSystem : MonoBehaviour
{
    public static CityNPCInteractionSystem Instance { get; private set; }

    public enum TownRole
    {
        Guard,
        Captain,
        Scholar,
        GuildCouncilor,
        Entertainer,
        Spectator,
        Artisan,
        Citizen
    }

    private struct VoicedLine
    {
        public string key;
        public string text;
        public VoicedLine(string key, string text) { this.key = key; this.text = text; }
    }

    private class StoryStepDef
    {
        public string sceneObjectName;
        public string contactName;
        public string districtName;
        public Vector3 fallbackWorldPos;
        public bool isFemale;
        public string objectivePrompt;
        public string openKey;
        public string openText;
        public string playerChoiceLabel;
        public string playerReplyKey;
        public string playerReplyText;
        public string guideKey;
        public string guideText;
        public TownNpcEntry resolvedNpc;
        public bool autoTriggeredThisVisit;
    }

    private class TownNpcEntry
    {
        public NPCController controller;
        public Transform transform;
        public TownRole role;
        public string displayName;
        public bool isFemale;
        public bool isSeated;
        public int storyStepIndex = -1; // 0..5 for the 6 named contacts, -1 for normal town NPCs
        public float lastAmbientTime = -999f;
    }

    [Header("Interaction Settings")]
    public float interactRange = 4.0f;
    public float missionAutoTriggerRange = 2.25f;
    public float maxVerticalDiff = 2.5f;
    public string playerSpeakerName = "Hunter";

    [Header("Ambient Street Chatter")]
    public bool enableAmbientChatter = true;
    public float ambientChatterRange = 9.5f;
    public float minAmbientInterval = 9.5f;
    public float maxAmbientInterval = 14.5f;
    public float ambientDisplaySeconds = 4.5f;

    private readonly List<TownNpcEntry> _npcs = new List<TownNpcEntry>();
    private readonly Dictionary<string, AudioClip> _voiceCache = new Dictionary<string, AudioClip>();
    private StoryStepDef[] _storyChain;
    private int _currentStoryIndex = 0; // 0..5 = Contacts 1..6; 6 = Cleared for Mayor!

    private Transform _player;
    private TownNpcEntry _nearestNpc;
    private TownNpcEntry _activeNpc;

    private float _nextNpcRefreshTime;
    private float _nextPlayerSearchTime;
    private float _nextAmbientCheckTime;
    private float _reinteractCooldownUntil;

    // Prompt & Ambient Chatter UI
    private Canvas _uiCanvas;
    private CanvasGroup _promptGroup;
    private TextMeshProUGUI _promptText;
    private CanvasGroup _ambientGroup;
    private TextMeshProUGUI _ambientText;
    private Coroutine _ambientCo;

    private string _lastAmbientLine = string.Empty;
    private string _lastRumorKey = string.Empty;

    private const string ButtonSpriteResource = "UI/Dialogue/UI_DialogueBox_Button";
    private const string ObjectivePanelResource = "UI/Dialogue/UI_Objective_Panel";
    private const string TownVoicePrefix = "Audio/Voice/TownNPCs/";
    private const string StoryVoicePrefix = "Audio/Voice/StoryChain/";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoBootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        EnsureSystemsExist();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        EnsureSystemsExist();
    }

    public static void EnsureSystemsExist()
    {
#if UNITY_2023_1_OR_NEWER
        var anyNpc = FindFirstObjectByType<NPCController>();
#else
        var anyNpc = FindObjectOfType<NPCController>();
#endif
        if (anyNpc == null) return;

        MayorGuidanceHUD.EnsureInstance();

        if (Instance != null) return;
#if UNITY_2023_1_OR_NEWER
        var existing = FindFirstObjectByType<CityNPCInteractionSystem>();
#else
        var existing = FindObjectOfType<CityNPCInteractionSystem>();
#endif
        if (existing != null)
        {
            Instance = existing;
            return;
        }

        var go = new GameObject("CityNPCInteractionSystem");
        go.AddComponent<CityNPCInteractionSystem>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        InitializeStoryChain();
        BuildPromptAndChatterUI();
    }

    private void Start()
    {
        MayorGuidanceHUD.EnsureInstance();
        FindActivePlayer();
        RefreshTownNpcRegistry();
        LockCurrentStoryTargetOnMap();
        _nextAmbientCheckTime = Time.time + 6.0f;
    }

    private void InitializeStoryChain()
    {
        _storyChain = new[]
        {
            new StoryStepDef
            {
                sceneObjectName = "SM_Chr_Soldier_Male_01",
                contactName = "Marcus",
                districtName = "Lower Town Plaza",
                fallbackWorldPos = new Vector3(-1.82f, 11.53f, -201.94f),
                isFemale = false,
                objectivePrompt = "Meet Marcus at Lower Town Plaza",
                openKey = "s1_marcus_open",
                openText = "Hold up, traveler! You look new to Sun Temple City. What brings a warrior down to Lower Town Plaza?",
                playerChoiceLabel = "Ask about the Hunter & Guild rumors",
                playerReplyKey = "s1_player_reply",
                playerReplyText = "I heard rumors the city is looking for a Hunter. Do you know where the Guild is?",
                guideKey = "s1_marcus_guide",
                guideText = "A Hunter? Honestly friend, I don't know what kind of Hunter they want — I just guard the lower plaza. Go speak with Elena up on the Furnished Terrace. She knows everyone's business. I've locked her location on your map."
            },
            new StoryStepDef
            {
                sceneObjectName = "Exp_13_Houses_NeighborTalkA",
                contactName = "Elena",
                districtName = "Furnished Terrace",
                fallbackWorldPos = new Vector3(-35.70f, 16.01f, -160.63f),
                isFemale = true,
                objectivePrompt = "Meet Elena at Furnished Terrace",
                openKey = "s2_elena_open",
                openText = "Oh, hello there! Did Marcus send you up from the lower plaza? You definitely don't look like a regular merchant.",
                playerChoiceLabel = "Ask Elena about the Guild Council",
                playerReplyKey = "s2_player_reply",
                playerReplyText = "Marcus said you might know about the Guild Council and who I should talk to.",
                guideKey = "s2_elena_guide",
                guideText = "The Guild Council? Folks like me never get invited near them! I only heard whispers about strange Rifts outside the walls. Head over to Mid-Town Avenue and find Darius the scholar. Follow the route on your map and he'll point you right."
            },
            new StoryStepDef
            {
                sceneObjectName = "Exp_05_Academy_ScholarTalkA",
                contactName = "Darius",
                districtName = "Mid-Town Avenue",
                fallbackWorldPos = new Vector3(3.08f, 19.52f, -156.02f),
                isFemale = false,
                objectivePrompt = "Meet Darius at Mid-Town Avenue",
                openKey = "s3_darius_open",
                openText = "Ah, greetings traveler! Elena mentioned she might send someone my way. Are you investigating the strange rumors around the city?",
                playerChoiceLabel = "Ask Darius how to reach the Guild",
                playerReplyKey = "s3_player_reply",
                playerReplyText = "Yes, Darius. I'm trying to reach whoever is calling for a Hunter. Do you know how to reach the Guild?",
                guideKey = "s3_darius_guide",
                guideText = "My records confirm the council convened an emergency session this morning, though scholars aren't given the exact pass. Go meet Lyra at the eastern Mid-Town stairs. She commands the watch patrol there. I've marked Lyra on your map."
            },
            new StoryStepDef
            {
                sceneObjectName = "Exp_07_Academy_Guard",
                contactName = "Lyra",
                districtName = "East Mid-Town Stairs",
                fallbackWorldPos = new Vector3(27.08f, 19.52f, -154.04f),
                isFemale = true,
                objectivePrompt = "Meet Lyra at East Mid-Town Stairs",
                openKey = "s4_lyra_open",
                openText = "Halt and state your business, stranger. Wait — did Darius send you from the central avenue?",
                playerChoiceLabel = "Ask Lyra for passage uphill",
                playerReplyKey = "s4_player_reply",
                playerReplyText = "He did, Lyra. I'm a Hunter looking for the Mayor's Guild. Can you clear me to head uphill?",
                guideKey = "s4_lyra_guide",
                guideText = "A real Hunter! That explains the commotion since dawn. Climb the stone steps east to the Upper Promenade and report to Gideon. He controls access to the Sun Temple terrace. I've locked Gideon on your route."
            },
            new StoryStepDef
            {
                sceneObjectName = "Exp_01_OuterPlaza_Guard",
                contactName = "Gideon",
                districtName = "Upper Promenade",
                fallbackWorldPos = new Vector3(78.30f, 37.12f, -163.96f),
                isFemale = false,
                objectivePrompt = "Meet Gideon at Upper Promenade",
                openKey = "s5_gideon_open",
                openText = "Good climb, traveler. Not many outsiders make it all the way up to the Upper Promenade. Lyra sent word up?",
                playerChoiceLabel = "Ask Gideon where the Guild Hall is",
                playerReplyKey = "s5_player_reply",
                playerReplyText = "Lyra told me to report to you, Gideon. Where is the Mayor's Guild Hall from here?",
                guideKey = "s5_gideon_guide",
                guideText = "You're almost there! Continue east through the grand stone arch onto the Sun Temple Forecourt. Speak with Captain Thorne right outside the Guild Hall doors. He'll challenge you at the gate, so tell him who you are. I've marked Captain Thorne on your map."
            },
            new StoryStepDef
            {
                sceneObjectName = "NPC_02_GuildGuard_DoorLeft",
                contactName = "Captain Thorne",
                districtName = "Guild Hall Gate",
                fallbackWorldPos = new Vector3(163.50f, 40.55f, -156.66f),
                isFemale = false,
                objectivePrompt = "Speak with Captain Thorne at the Guild Hall Gate",
                openKey = "s6_thorne_open",
                openText = "Halt! This is the Mayor's Guild Hall, restricted to council business. Who are you, and what brings you to these doors?",
                playerChoiceLabel = "I have come here as a Hunter, and I want to meet the Mayor.",
                playerReplyKey = "s6_player_reply",
                playerReplyText = "I have come here as a Hunter, and I want to meet the Mayor.",
                guideKey = "s6_thorne_grant",
                guideText = "A Hunter! We've been waiting for someone of your skill all morning. Stand down, men — let the Hunter through! Step straight inside the Guild Hall. The Mayor is waiting for you at the council table."
            }
        };
    }

    private void Update()
    {
        if ((_player == null || !_player.gameObject.activeInHierarchy) && Time.time >= _nextPlayerSearchTime)
        {
            FindActivePlayer();
            _nextPlayerSearchTime = Time.time + 0.5f;
        }

        if (_npcs.Count == 0 && Time.time >= _nextNpcRefreshTime)
        {
            RefreshTownNpcRegistry();
            LockCurrentStoryTargetOnMap();
            _nextNpcRefreshTime = Time.time + 1.5f;
        }

        bool dialogueOpen = RPGDialogueManager.Instance != null && RPGDialogueManager.Instance.IsDialogueOpen;
        bool cutscenePlaying = HotelGuildCutsceneController.IsCutscenePlaying;
        if (dialogueOpen || cutscenePlaying || _player == null)
        {
            SetPromptVisible(false);
            if (dialogueOpen || cutscenePlaying) HideAmbientChatterImmediate();
            return;
        }

        bool waitingForHotelPrologue = HotelGuildCutsceneController.Instance != null && !HotelGuildCutsceneController.HasCompletedHotelCutscene;

        // GTA-style automatic trigger when player walks right into the active mission contact's golden halo!
        if (!waitingForHotelPrologue && _currentStoryIndex < _storyChain.Length && Time.time >= _reinteractCooldownUntil)
        {
            var curStep = _storyChain[_currentStoryIndex];
            if (curStep.resolvedNpc != null && curStep.resolvedNpc.transform != null)
            {
                Vector3 diff = curStep.resolvedNpc.transform.position - _player.position;
                float dy = Mathf.Abs(diff.y);
                diff.y = 0f;
                float planarDist = diff.magnitude;

                if (dy <= maxVerticalDiff && planarDist <= missionAutoTriggerRange)
                {
                    if (!curStep.autoTriggeredThisVisit)
                    {
                        curStep.autoTriggeredThisVisit = true;
                        BeginStoryStepDialogue(curStep);
                        return;
                    }
                }
                else if (planarDist > missionAutoTriggerRange + 1.8f)
                {
                    curStep.autoTriggeredThisVisit = false;
                }
            }
        }

        // Standard [E] interaction for closest NPC (prioritizing active mission contact!)
        _nearestNpc = FindClosestInteractableNpc();

        if (_nearestNpc != null && Time.time >= _reinteractCooldownUntil)
        {
            bool isActiveMissionTarget = (_nearestNpc.storyStepIndex == _currentStoryIndex);
            if (_promptText != null)
            {
                _promptText.text = isActiveMissionTarget
                    ? $"<color=#F2CF73><b>[E]</b></color>   Meet <b>{_nearestNpc.displayName}</b>  <color=#E6C97A>(Objective)</color>"
                    : $"<color=#F2CF73><b>[E]</b></color>   Talk to {_nearestNpc.displayName}";
            }
            SetPromptVisible(true);

            if (WasInteractKeyPressed())
            {
                if (isActiveMissionTarget)
                    BeginStoryStepDialogue(_storyChain[_currentStoryIndex]);
                else
                    BeginFreeRoamDialogue(_nearestNpc);
                return;
            }
        }
        else
        {
            SetPromptVisible(false);
        }

        if (enableAmbientChatter && Time.time >= _nextAmbientCheckTime)
        {
            TryTriggerAmbientChatter();
            _nextAmbientCheckTime = Time.time + UnityEngine.Random.Range(minAmbientInterval, maxAmbientInterval);
        }
    }

    public void ResumeStoryChainAfterHotelCutscene()
    {
        LockCurrentStoryTargetOnMap();
    }

    private void LockCurrentStoryTargetOnMap()
    {
        if (HotelGuildCutsceneController.Instance != null && !HotelGuildCutsceneController.HasCompletedHotelCutscene)
            return;

        var hud = MayorGuidanceHUD.EnsureInstance();
        if (hud.CurrentStage == MayorGuidanceHUD.GuidanceStage.MetMayor) return;

        if (_currentStoryIndex < _storyChain.Length)
        {
            var step = _storyChain[_currentStoryIndex];
            Transform tf = step.resolvedNpc != null ? step.resolvedNpc.transform : null;
            hud.SetMissionTarget(
                objectiveText: step.objectivePrompt,
                markerLabel: step.contactName,
                targetTransform: tf,
                fallbackPos: step.fallbackWorldPos,
                stepNumber: _currentStoryIndex + 1,
                totalSteps: _storyChain.Length
            );
        }
        else
        {
            hud.UnlockFinalMayorObjective();
        }

        if (CircularMinimapHUD.Instance != null)
            CircularMinimapHUD.Instance.ForceRefreshRouteNow();
    }

    private void RefreshTownNpcRegistry()
    {
        _npcs.Clear();
        for (int s = 0; s < _storyChain.Length; s++)
            _storyChain[s].resolvedNpc = null;

#if UNITY_2023_1_OR_NEWER
        var allNpcs = FindObjectsByType<NPCController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#else
        var allNpcs = FindObjectsOfType<NPCController>();
#endif

        for (int i = 0; i < allNpcs.Length; i++)
        {
            var npc = allNpcs[i];
            if (npc == null || !npc.gameObject.activeInHierarchy) continue;

            if (npc.IsMayorNPC) continue;
            if (npc.GetComponent<GuildMayorAttendant>() != null) continue;
            if (npc.gameObject.name.Contains("MayorAttendant")) continue;

            npc.useRPGDialogueBox = false;
            npc.talkOnEnterRange = false;
            npc.talkWhileInRange = false;

            ClassifyNpc(npc, out TownRole role, out string displayName, out bool isFemale, out bool isSeated);

            int matchedStoryIdx = -1;
            for (int s = 0; s < _storyChain.Length; s++)
            {
                if (_storyChain[s].resolvedNpc != null) continue;
                if (npc.gameObject.name == _storyChain[s].sceneObjectName)
                {
                    // Guard against duplicate object names by verifying proximity to expected spot
                    if (Vector3.Distance(npc.transform.position, _storyChain[s].fallbackWorldPos) <= 18f)
                    {
                        matchedStoryIdx = s;
                        break;
                    }
                }
            }

            var entry = new TownNpcEntry
            {
                controller = npc,
                transform = npc.transform,
                role = role,
                displayName = matchedStoryIdx >= 0 ? _storyChain[matchedStoryIdx].contactName : displayName,
                isFemale = matchedStoryIdx >= 0 ? _storyChain[matchedStoryIdx].isFemale : isFemale,
                isSeated = isSeated,
                storyStepIndex = matchedStoryIdx
            };

            if (matchedStoryIdx >= 0)
            {
                _storyChain[matchedStoryIdx].resolvedNpc = entry;
            }

            _npcs.Add(entry);
        }

        // Fallback safety: if any of the 6 story contacts wasn't matched by distance, resolve directly by GameObject name
        for (int s = 0; s < _storyChain.Length; s++)
        {
            if (_storyChain[s].resolvedNpc != null) continue;
            var go = GameObject.Find(_storyChain[s].sceneObjectName);
            if (go == null) continue;
            var ctrl = go.GetComponent<NPCController>();
            if (ctrl == null) ctrl = go.AddComponent<NPCController>();
            ctrl.useRPGDialogueBox = false;
            ctrl.talkOnEnterRange = false;
            ctrl.talkWhileInRange = false;
            var fallbackEntry = new TownNpcEntry
            {
                controller = ctrl,
                transform = go.transform,
                role = TownRole.Guard,
                displayName = _storyChain[s].contactName,
                isFemale = _storyChain[s].isFemale,
                isSeated = false,
                storyStepIndex = s
            };
            _storyChain[s].resolvedNpc = fallbackEntry;
            _npcs.Add(fallbackEntry);
        }
    }

    private void ClassifyNpc(NPCController npc, out TownRole role, out string displayName, out bool isFemale, out bool isSeated)
    {
        string objName = npc.gameObject.name;
        string lower = objName.ToLowerInvariant();

        isFemale = lower.Contains("female") || lower.Contains("woman") || lower.Contains("dancer") || lower.Contains("talking_pair");
        if (!isFemale && !lower.Contains("male") && !lower.Contains("captain") && !lower.Contains("christian"))
        {
            var renderers = npc.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                string rn = renderers[r].name.ToLowerInvariant();
                if (rn.Contains("female") || rn.Contains("woman") || rn.Contains("girl"))
                {
                    isFemale = true;
                    break;
                }
            }
        }

        isSeated = lower.Contains("guild_bench") || lower.Contains("seated") || lower.Contains("sitting");
        if (!isSeated && npc.animator != null && npc.animator.runtimeAnimatorController != null)
        {
            string ctrlName = npc.animator.runtimeAnimatorController.name.ToLowerInvariant();
            if (ctrlName.Contains("sit")) isSeated = true;
        }

        if (lower.Contains("captain")) { role = TownRole.Captain; displayName = "City Captain"; }
        else if (lower.Contains("guild_bench") || lower.Contains("guild_") || lower.Contains("politician") || lower.Contains("leader")) { role = TownRole.GuildCouncilor; displayName = "Guild Councilor"; }
        else if (lower.Contains("guard") || lower.Contains("soldier")) { role = TownRole.Guard; displayName = "City Guard"; }
        else if (lower.Contains("scholar") || lower.Contains("academy") || lower.Contains("scribe") || lower.Contains("upperclass")) { role = TownRole.Scholar; displayName = "City Scholar"; }
        else if (lower.Contains("dancer") || lower.Contains("cheerer") || lower.Contains("rumba") || lower.Contains("salsa")) { role = TownRole.Entertainer; displayName = "Street Reveler"; }
        else if (lower.Contains("arena") || lower.Contains("spectator")) { role = TownRole.Spectator; displayName = "Arena Spectator"; }
        else if (lower.Contains("worker") || lower.Contains("farmer") || lower.Contains("merchant") || lower.Contains("market") || lower.Contains("craft")) { role = TownRole.Artisan; displayName = "Town Artisan"; }
        else { role = TownRole.Citizen; displayName = "City Citizen"; }
    }

    // =========================================================================
    // STORY CHAIN DIALOGUE (6 NAMED CONTACTS -> CAPTAIN THORNE -> MAYOR)
    // =========================================================================
    private void BeginStoryStepDialogue(StoryStepDef step)
    {
        if (step == null || step.resolvedNpc == null || step.resolvedNpc.controller == null) return;

        var entry = step.resolvedNpc;
        _activeNpc = entry;
        SetPromptVisible(false);
        HideAmbientChatterImmediate();

        entry.controller.BeginExternalInteraction(_player, allowFacePlayer: !entry.isSeated);

        var mgr = RPGDialogueManager.EnsureInstance();
        var openingLines = new List<DialogueConversationLine>
        {
            new DialogueConversationLine
            {
                speakerName = step.contactName,
                text = step.openText,
                voiceClip = LoadStoryVoice(step.openKey)
            }
        };

        var choices = new List<DialogueChoiceOption>
        {
            new DialogueChoiceOption(step.playerChoiceLabel, () => HandleStoryStepAdvance(step)),
            new DialogueChoiceOption("What's happening around the city?", () => HandleStorySideRumor(step)),
            new DialogueChoiceOption("I'll be right back.", () => HandleFarewellChoice(entry))
        };

        mgr.StartConversationWithChoices(
            defaultSpeaker: step.contactName,
            lines: openingLines,
            choicesAtEnd: choices,
            playerTransform: _player,
            npcTransform: entry.transform,
            lockPlayer: true,
            npcVoiceSource: null,
            onComplete: OnInteractiveDialogueClosed
        );
    }

    private void HandleStoryStepAdvance(StoryStepDef step)
    {
        var mgr = RPGDialogueManager.EnsureInstance();

        var lines = new List<DialogueConversationLine>
        {
            new DialogueConversationLine
            {
                speakerName = playerSpeakerName,
                text = step.playerReplyText,
                voiceClip = LoadStoryVoice(step.playerReplyKey)
            },
            new DialogueConversationLine
            {
                speakerName = step.contactName,
                text = step.guideText,
                voiceClip = LoadStoryVoice(step.guideKey)
            }
        };

        // Advance the GTA mission chain and immediately lock the NEXT named NPC (or Mayor!) on the minimap + GPS route!
        if (_currentStoryIndex < _storyChain.Length && _storyChain[_currentStoryIndex] == step)
        {
            _currentStoryIndex++;
            LockCurrentStoryTargetOnMap();
        }

        // After the NPC names & locks the next contact on the map, offer clean finish or optional city rumor
        string nextBtnLabel = (_currentStoryIndex < _storyChain.Length)
            ? $"Thanks, I'll go find {_storyChain[_currentStoryIndex].contactName}."
            : "Thank you, Captain — I'll enter the Guild Hall.";

        var followUpChoices = new List<DialogueChoiceOption>
        {
            new DialogueChoiceOption(nextBtnLabel, () => mgr.CloseActiveConversation()),
            new DialogueChoiceOption("What's happening in the city?", () => HandleRumorChoice(step.resolvedNpc, alreadyFinishedStory: true))
        };

        mgr.ContinueConversation(lines, followUpChoices);
    }

    private void HandleStorySideRumor(StoryStepDef step)
    {
        var mgr = RPGDialogueManager.EnsureInstance();
        var entry = step.resolvedNpc;
        VoicedLine playerAsk = PickRandom(PlayerAskRumorLines);
        VoicedLine npcRumor = PickRumor();

        var lines = new List<DialogueConversationLine>
        {
            new DialogueConversationLine
            {
                speakerName = playerSpeakerName,
                text = playerAsk.text,
                voiceClip = LoadTownVoice(playerAsk.key)
            },
            new DialogueConversationLine
            {
                speakerName = step.contactName,
                text = npcRumor.text,
                voiceClip = LoadNpcVoice(npcRumor.key, entry.isFemale)
            }
        };

        var choices = new List<DialogueChoiceOption>
        {
            new DialogueChoiceOption(step.playerChoiceLabel, () => HandleStoryStepAdvance(step)),
            new DialogueChoiceOption("Thanks, I'll be on my way.", () => HandleFarewellChoice(entry))
        };

        mgr.ContinueConversation(lines, choices);
    }

    // =========================================================================
    // FREE-ROAM INTERACTION FOR ALL OTHER 60+ TOWN NPCS
    // =========================================================================
    private void BeginFreeRoamDialogue(TownNpcEntry entry)
    {
        if (entry == null || entry.controller == null) return;

        _activeNpc = entry;
        SetPromptVisible(false);
        HideAmbientChatterImmediate();

        entry.controller.BeginExternalInteraction(_player, allowFacePlayer: !entry.isSeated);

        var mgr = RPGDialogueManager.EnsureInstance();
        VoicedLine greeting = PickGreeting(entry.role);
        var openingLines = new List<DialogueConversationLine>
        {
            new DialogueConversationLine
            {
                speakerName = entry.displayName,
                text = greeting.text,
                voiceClip = LoadNpcVoice(greeting.key, entry.isFemale)
            }
        };

        var choices = BuildFreeRoamChoices(entry, askedHelp: false, askedRumor: false);

        mgr.StartConversationWithChoices(
            defaultSpeaker: entry.displayName,
            lines: openingLines,
            choicesAtEnd: choices,
            playerTransform: _player,
            npcTransform: entry.transform,
            lockPlayer: true,
            npcVoiceSource: null,
            onComplete: OnInteractiveDialogueClosed
        );
    }

    private List<DialogueChoiceOption> BuildFreeRoamChoices(TownNpcEntry entry, bool askedHelp, bool askedRumor)
    {
        var choices = new List<DialogueChoiceOption>();

        if (!askedHelp && _currentStoryIndex < _storyChain.Length)
        {
            string targetName = _storyChain[_currentStoryIndex].contactName;
            choices.Add(new DialogueChoiceOption($"Do you know where I can find {targetName}?", () => HandleFreeRoamHint(entry, askedRumor)));
        }

        string rumorLabel = askedRumor ? "Anything else happening around town?" : "What's happening in the city?";
        choices.Add(new DialogueChoiceOption(rumorLabel, () => HandleRumorChoice(entry, alreadyFinishedStory: false)));
        choices.Add(new DialogueChoiceOption("Thanks, I'll be on my way.", () => HandleFarewellChoice(entry)));
        return choices;
    }

    private void HandleFreeRoamHint(TownNpcEntry entry, bool askedRumor)
    {
        var mgr = RPGDialogueManager.EnsureInstance();
        VoicedLine playerAsk = PickRandom(PlayerAskLeadLines);
        VoicedLine unsure = PickRandom(UnsureLines);

        string extraHint = "";
        if (_currentStoryIndex < _storyChain.Length)
        {
            var cur = _storyChain[_currentStoryIndex];
            extraHint = $" Try following the golden route on your map to {cur.contactName} over at {cur.districtName}.";
        }

        var lines = new List<DialogueConversationLine>
        {
            new DialogueConversationLine
            {
                speakerName = playerSpeakerName,
                text = playerAsk.text,
                voiceClip = LoadTownVoice(playerAsk.key)
            },
            new DialogueConversationLine
            {
                speakerName = entry.displayName,
                text = unsure.text + extraHint,
                voiceClip = LoadNpcVoice(unsure.key, entry.isFemale)
            }
        };

        mgr.ContinueConversation(lines, BuildFreeRoamChoices(entry, askedHelp: true, askedRumor: askedRumor));
    }

    private void HandleRumorChoice(TownNpcEntry entry, bool alreadyFinishedStory)
    {
        var mgr = RPGDialogueManager.EnsureInstance();
        VoicedLine playerAsk = PickRandom(PlayerAskRumorLines);
        VoicedLine npcRumor = PickRumor();

        var lines = new List<DialogueConversationLine>
        {
            new DialogueConversationLine
            {
                speakerName = playerSpeakerName,
                text = playerAsk.text,
                voiceClip = LoadTownVoice(playerAsk.key)
            },
            new DialogueConversationLine
            {
                speakerName = entry.displayName,
                text = npcRumor.text,
                voiceClip = LoadNpcVoice(npcRumor.key, entry.isFemale)
            }
        };

        var nextChoices = alreadyFinishedStory
            ? new List<DialogueChoiceOption>
              {
                  new DialogueChoiceOption("Thanks, I'll head out now.", () => mgr.CloseActiveConversation())
              }
            : BuildFreeRoamChoices(entry, askedHelp: false, askedRumor: true);

        mgr.ContinueConversation(lines, nextChoices);
    }

    private void HandleFarewellChoice(TownNpcEntry entry)
    {
        var mgr = RPGDialogueManager.EnsureInstance();
        VoicedLine farewell = PickRandom(FarewellLines);

        var lines = new List<DialogueConversationLine>
        {
            new DialogueConversationLine
            {
                speakerName = entry.displayName,
                text = farewell.text,
                voiceClip = LoadNpcVoice(farewell.key, entry.isFemale)
            }
        };

        mgr.ContinueConversation(lines, null);
    }

    private void OnInteractiveDialogueClosed()
    {
        if (_activeNpc != null && _activeNpc.controller != null)
            _activeNpc.controller.EndExternalInteraction();
        _activeNpc = null;
        _reinteractCooldownUntil = Time.time + 0.4f;
    }

    // =========================================================================
    // VOICE LOADING
    // =========================================================================
    private AudioClip LoadStoryVoice(string key)
    {
        return LoadVoiceByPath(StoryVoicePrefix + key);
    }

    private AudioClip LoadNpcVoice(string lineKey, bool isFemale)
    {
        if (string.IsNullOrEmpty(lineKey)) return null;
        return LoadVoiceByPath(TownVoicePrefix + (isFemale ? "f_" : "m_") + lineKey);
    }

    private AudioClip LoadTownVoice(string key)
    {
        return LoadVoiceByPath(TownVoicePrefix + key);
    }

    private AudioClip LoadVoiceByPath(string fullPath)
    {
        if (_voiceCache.TryGetValue(fullPath, out AudioClip cached))
            return cached;
        AudioClip loaded = Resources.Load<AudioClip>(fullPath);
        _voiceCache[fullPath] = loaded;
        return loaded;
    }

    // =========================================================================
    // PROXIMITY LOOKUP
    // =========================================================================
    private TownNpcEntry FindClosestInteractableNpc()
    {
        if (_player == null) return null;

        TownNpcEntry best = null;
        float bestDist = interactRange;
        Vector3 pPos = _player.position;

        for (int i = 0; i < _npcs.Count; i++)
        {
            var entry = _npcs[i];
            if (entry == null || entry.transform == null || !entry.transform.gameObject.activeInHierarchy)
                continue;

            Vector3 nPos = entry.transform.position;
            if (Mathf.Abs(nPos.y - pPos.y) > maxVerticalDiff)
                continue;

            Vector3 diff = nPos - pPos;
            diff.y = 0f;
            float dist = diff.magnitude;

            // Give slight priority bonus to the currently active mission contact when standing near multiple NPCs
            float effectiveDist = (entry.storyStepIndex == _currentStoryIndex) ? dist - 0.8f : dist;
            if (dist <= interactRange && effectiveDist <= bestDist)
            {
                bestDist = effectiveDist;
                best = entry;
            }
        }

        return best;
    }

    // =========================================================================
    // VOICED POOLS FOR FREE-ROAM CITIZENS & RUMORS
    // =========================================================================
    private VoicedLine PickGreeting(TownRole role)
    {
        switch (role)
        {
            case TownRole.Guard:
            case TownRole.Captain:
                return PickRandom(GuardGreetings);
            case TownRole.Scholar:
                return ScholarGreeting;
            case TownRole.GuildCouncilor:
                return CouncilorGreeting;
            case TownRole.Entertainer:
                return RevelerGreeting;
            case TownRole.Spectator:
                return SpectatorGreeting;
            default:
                return PickRandom(CitizenGreetings);
        }
    }

    private VoicedLine PickRumor()
    {
        VoicedLine picked = PickRandom(RumorLines);
        if (picked.key == _lastRumorKey && RumorLines.Length > 1)
        {
            for (int i = 0; i < RumorLines.Length; i++)
                if (RumorLines[i].key != _lastRumorKey) { picked = RumorLines[i]; break; }
        }
        _lastRumorKey = picked.key;
        return picked;
    }

    private T PickRandom<T>(T[] arr) => arr[UnityEngine.Random.Range(0, arr.Length)];

    private static readonly VoicedLine[] GuardGreetings =
    {
        new VoicedLine("greet_guard_1", "Easy there, traveler. You've got the look of an outsider — what brings you into the city?"),
        new VoicedLine("greet_guard_2", "Stay on the main stone avenues, friend. Word is something's stirring beyond the walls.")
    };

    private static readonly VoicedLine[] CitizenGreetings =
    {
        new VoicedLine("greet_citizen_1", "Hello there! Haven't seen you around these plazas before. Enjoying the city?"),
        new VoicedLine("greet_citizen_2", "Good day, stranger. Everyone's a bit on edge this morning — did you need something?")
    };

    private static readonly VoicedLine ScholarGreeting =
        new VoicedLine("greet_scholar_1", "Ah, a newcomer! You carry yourself like a seasoned fighter. What can I do for you?");

    private static readonly VoicedLine RevelerGreeting =
        new VoicedLine("greet_reveler_1", "Hey there! Take a breather and enjoy the sunlit plaza — what's on your mind?");

    private static readonly VoicedLine SpectatorGreeting =
        new VoicedLine("greet_spectator_1", "Did you hear steel ringing from the arena? Folks can't stop talking about those Paladins!");

    private static readonly VoicedLine CouncilorGreeting =
        new VoicedLine("greet_council_1", "Welcome to the Guild Hall chamber. The Mayor is presiding right at the head of the council table.");

    private static readonly VoicedLine[] PlayerAskLeadLines =
    {
        new VoicedLine("player_ask_lead_1", "People keep mentioning a Hunter and the Mayor. Do you know what they're looking for?"),
        new VoicedLine("player_ask_lead_2", "I've heard rumors about a Guild Council here. Can you point me to the Mayor?")
    };

    private static readonly VoicedLine[] PlayerAskRumorLines =
    {
        new VoicedLine("player_ask_rumor_1", "What's been happening around the city lately?"),
        new VoicedLine("player_ask_rumor_2", "Have you heard any news or rumors I should know about?")
    };

    private static readonly VoicedLine[] UnsureLines =
    {
        new VoicedLine("clue1_a", "A Hunter? Look friend, I honestly don't know what kind of Hunter they're looking for."),
        new VoicedLine("clue1_b", "The Mayor? Ha, regular folks like me never get near council business!"),
        new VoicedLine("clue1_c", "Wait, you're asking me about the Guild? Beats me, traveler.")
    };

    private static readonly VoicedLine[] RumorLines =
    {
        new VoicedLine("rumor_1", "Scouts saw strange blue Rifts shimmering beyond the outer cliffs last night. Folks are uneasy, even behind these stone walls."),
        new VoicedLine("rumor_2", "Down in the lower stone arena, four Paladins have been sparring sword-and-shield nonstop. Their steel rings across half the district!"),
        new VoicedLine("rumor_3", "The city rises in stone terraces from the courtyard all the way to the Sun Temple dome. Take your time exploring — every plaza has its own stories."),
        new VoicedLine("rumor_4", "Merchants say travel outside the walls has gotten dangerous lately. Whatever is happening out there, the council is taking it seriously.")
    };

    private static readonly VoicedLine[] FarewellLines =
    {
        new VoicedLine("farewell_1", "Safe travels through the city, friend."),
        new VoicedLine("farewell_2", "Take care out on the terraces. Farewell!"),
        new VoicedLine("farewell_3", "Good luck finding what you're looking for, traveler.")
    };

    private static readonly string[] AmbientChatterLines =
    {
        "Heard someone's looking for a Hunter... wonder what kind of trouble is coming.",
        "Have you seen the Paladins dueling in the lower stone arena? Amazing swordplay!",
        "Strange lights beyond the outer cliffs... folks say the council is meeting somewhere uphill.",
        "Follow the golden route on your minimap to find your next contact!",
        "Everyone's whispering about Rifts near the ruins this morning..."
    };

    // =========================================================================
    // AMBIENT STREET CHATTER
    // =========================================================================
    private void TryTriggerAmbientChatter()
    {
        if (_player == null || _npcs.Count == 0) return;
        if (RPGDialogueManager.Instance != null && RPGDialogueManager.Instance.IsDialogueOpen) return;

        List<TownNpcEntry> candidates = null;
        Vector3 pPos = _player.position;

        for (int i = 0; i < _npcs.Count; i++)
        {
            var e = _npcs[i];
            if (e == null || e.transform == null || !e.transform.gameObject.activeInHierarchy) continue;
            if (Time.time - e.lastAmbientTime < 22f) continue;

            float d = Vector3.Distance(pPos, e.transform.position);
            if (d <= ambientChatterRange && Mathf.Abs(pPos.y - e.transform.position.y) <= 3.0f)
            {
                if (candidates == null) candidates = new List<TownNpcEntry>();
                candidates.Add(e);
            }
        }

        if (candidates == null || candidates.Count == 0) return;

        var chosen = candidates[UnityEngine.Random.Range(0, candidates.Count)];
        chosen.lastAmbientTime = Time.time;

        string line = PickRandom(AmbientChatterLines);
        if (line == _lastAmbientLine && AmbientChatterLines.Length > 1)
            line = AmbientChatterLines[(Array.IndexOf(AmbientChatterLines, line) + 1) % AmbientChatterLines.Length];
        _lastAmbientLine = line;

        if (_ambientCo != null) StopCoroutine(_ambientCo);
        _ambientCo = StartCoroutine(ShowAmbientChatterRoutine(chosen.displayName, line));
    }

    private IEnumerator ShowAmbientChatterRoutine(string speaker, string text)
    {
        if (_ambientGroup == null || _ambientText == null) yield break;

        _ambientText.text = $"<color=#E6C56E><b>{speaker}:</b></color>  \"{text}\"";
        _ambientGroup.gameObject.SetActive(true);

        float t = 0f;
        while (t < 0.3f) { t += Time.deltaTime; _ambientGroup.alpha = Mathf.Lerp(0f, 0.94f, t / 0.3f); yield return null; }
        _ambientGroup.alpha = 0.94f;

        yield return new WaitForSeconds(ambientDisplaySeconds);

        t = 0f;
        while (t < 0.45f) { t += Time.deltaTime; _ambientGroup.alpha = Mathf.Lerp(0.94f, 0f, t / 0.45f); yield return null; }
        _ambientGroup.alpha = 0f;
        _ambientGroup.gameObject.SetActive(false);
        _ambientCo = null;
    }

    private void HideAmbientChatterImmediate()
    {
        if (_ambientCo != null) { StopCoroutine(_ambientCo); _ambientCo = null; }
        if (_ambientGroup != null) { _ambientGroup.alpha = 0f; _ambientGroup.gameObject.SetActive(false); }
    }

    // =========================================================================
    // INPUT, PLAYER & PROMPT UI
    // =========================================================================
    private bool WasInteractKeyPressed()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        return kb != null && kb.eKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.E);
#endif
    }

    private void FindActivePlayer()
    {
#if UNITY_2023_1_OR_NEWER
        var tpc = FindFirstObjectByType<StarterAssets.ThirdPersonController>();
#else
        var tpc = FindObjectOfType<StarterAssets.ThirdPersonController>();
#endif
        if (tpc != null && tpc.gameObject.activeInHierarchy) { _player = tpc.transform; return; }

        var armature = GameObject.Find("PlayerArmature");
        if (armature != null && armature.activeInHierarchy) _player = armature.transform;
    }

    private void SetPromptVisible(bool visible)
    {
        if (_promptGroup == null) return;
        float target = visible ? 1f : 0f;
        if (visible && !_promptGroup.gameObject.activeSelf) _promptGroup.gameObject.SetActive(true);
        _promptGroup.alpha = Mathf.MoveTowards(_promptGroup.alpha, target, Time.unscaledDeltaTime * 9f);
        if (!visible && _promptGroup.alpha <= 0.01f && _promptGroup.gameObject.activeSelf)
            _promptGroup.gameObject.SetActive(false);
    }

    private void BuildPromptAndChatterUI()
    {
        Sprite pillSprite = Resources.Load<Sprite>(ButtonSpriteResource);
        Sprite panelSprite = Resources.Load<Sprite>(ObjectivePanelResource);

        var canvasObj = new GameObject("CityNPCInteractionCanvas");
        canvasObj.transform.SetParent(transform, false);
        _uiCanvas = canvasObj.AddComponent<Canvas>();
        _uiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _uiCanvas.sortingOrder = 90;

        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        var promptObj = new GameObject("InteractPromptPill", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
        promptObj.transform.SetParent(canvasObj.transform, false);
        _promptGroup = promptObj.GetComponent<CanvasGroup>();
        _promptGroup.alpha = 0f;

        var pr = promptObj.GetComponent<RectTransform>();
        pr.anchorMin = new Vector2(0.5f, 0f);
        pr.anchorMax = new Vector2(0.5f, 0f);
        pr.pivot = new Vector2(0.5f, 0f);
        pr.sizeDelta = new Vector2(470f, 58f);
        pr.anchoredPosition = new Vector2(0f, 96f);

        var pImg = promptObj.GetComponent<Image>();
        if (pillSprite != null) { pImg.sprite = pillSprite; pImg.type = Image.Type.Sliced; pImg.color = Color.white; }
        else pImg.color = new Color(0.09f, 0.14f, 0.20f, 0.92f);
        pImg.raycastTarget = false;

        var ptObj = new GameObject("PromptText", typeof(RectTransform), typeof(TextMeshProUGUI));
        ptObj.transform.SetParent(promptObj.transform, false);
        var ptr = ptObj.GetComponent<RectTransform>();
        ptr.anchorMin = Vector2.zero;
        ptr.anchorMax = Vector2.one;
        ptr.offsetMin = new Vector2(28f, 4f);
        ptr.offsetMax = new Vector2(-28f, -4f);

        _promptText = ptObj.GetComponent<TextMeshProUGUI>();
        _promptText.text = "<color=#F2CF73><b>[E]</b></color>   Meet Marcus";
        _promptText.fontSize = 22f;
        _promptText.alignment = TextAlignmentOptions.Center;
        _promptText.color = new Color(0.96f, 0.96f, 0.96f, 1f);
        _promptText.raycastTarget = false;
        promptObj.SetActive(false);

        var ambObj = new GameObject("AmbientChatterBar", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
        ambObj.transform.SetParent(canvasObj.transform, false);
        _ambientGroup = ambObj.GetComponent<CanvasGroup>();
        _ambientGroup.alpha = 0f;

        var ar = ambObj.GetComponent<RectTransform>();
        ar.anchorMin = new Vector2(0.5f, 0f);
        ar.anchorMax = new Vector2(0.5f, 0f);
        ar.pivot = new Vector2(0.5f, 0f);
        ar.sizeDelta = new Vector2(920f, 60f);
        ar.anchoredPosition = new Vector2(0f, 174f);

        var aImg = ambObj.GetComponent<Image>();
        if (panelSprite != null) { aImg.sprite = panelSprite; aImg.type = Image.Type.Sliced; aImg.color = new Color(1f, 1f, 1f, 0.92f); }
        else aImg.color = new Color(0.08f, 0.12f, 0.18f, 0.85f);
        aImg.raycastTarget = false;

        var atObj = new GameObject("ChatterText", typeof(RectTransform), typeof(TextMeshProUGUI));
        atObj.transform.SetParent(ambObj.transform, false);
        var atr = atObj.GetComponent<RectTransform>();
        atr.anchorMin = Vector2.zero;
        atr.anchorMax = Vector2.one;
        atr.offsetMin = new Vector2(28f, 6f);
        atr.offsetMax = new Vector2(-28f, -6f);

        _ambientText = atObj.GetComponent<TextMeshProUGUI>();
        _ambientText.text = "";
        _ambientText.fontSize = 21f;
        _ambientText.alignment = TextAlignmentOptions.Center;
        _ambientText.color = new Color(0.94f, 0.95f, 0.96f, 1f);
        _ambientText.raycastTarget = false;
        _ambientText.enableAutoSizing = true;
        _ambientText.fontSizeMin = 16f;
        _ambientText.fontSizeMax = 21f;
        ambObj.SetActive(false);
    }
}
