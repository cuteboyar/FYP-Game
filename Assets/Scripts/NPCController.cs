using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.AI;

[DisallowMultipleComponent]
[RequireComponent(typeof(NavMeshAgent))]
public class NPCController : MonoBehaviour
{
    #region A) Identity

    [Header("A) Identity")]
    public string npcName = "NPC";

    #endregion

    #region B) References

    [Header("B) References")]
    public Transform player;
    public string playerTag = "Player";

    public Animator animator;
    public AudioSource audioSource;

    public TextMeshProUGUI subtitleTMP;
    public string subtitleTag = "SubtitleTMP";

    #endregion

    #region C) Output

    [Header("C) Output")]
    public bool enableSubtitles = true;
    public bool enableVoice = true;

    [Tooltip("If player leaves proximity => stop audio + hide subtitle immediately.")]
    public bool stopOutputOnExitRange = true;

    #endregion

    #region D) Movement

    public enum PatrolGait { Walk, Run, Sprint }

    [Header("D) Movement")]
    public float walkSpeed = 2.2f;     // patrol uses WALK
    public float runSpeed = 4.6f;      // patrol RUN or attack flee
    public float sprintSpeed = 6.2f;   // patrol SPRINT
    public PatrolGait patrolGait = PatrolGait.Walk;

    [Tooltip("When true, NPC stays rooted at its spot playing its assigned ambient Animator (Dance, Cheer, Talk, Guard) instead of patrolling.")]
    public bool isStationaryAmbient = false;

    [Tooltip("Automatically snaps the NPC's feet onto the exact ground/floor collider on Awake so it never floats or sinks.")]
    public bool snapToGroundOnStart = true;

    public float stoppingDistance = 1.3f;
    public float motionSpeedDamp = 0.12f;

    #endregion

    #region E) Proximity

    [Header("E) Proximity")]
    public float proximityRadius = 6f;

    #endregion

    #region F) Patrol (FIXED)

    [Header("F) Patrol (Fixed)")]
    public List<Transform> patrolPoints = new List<Transform>();
    public float idleAtPointSeconds = 1.0f;

    [Tooltip("Uses agent.remainingDistance (stable).")]
    public float reachPointDistance = 0.6f;

    #endregion

    #region G) Talk / Dialogue

    [Serializable]
    public class DialogueLine
    {
        [TextArea(1, 3)] public string text;
        public AudioClip voice;
        public float duration = 2f; // fallback
    }

    public enum DialogueMode { Random, Sequential }

    [Header("G) Proximity Talk")]
    public bool talkOnEnterRange = true;
    public bool talkWhileInRange = false;

    public List<DialogueLine> proximityLines = new List<DialogueLine>();
    public DialogueMode proximityMode = DialogueMode.Random;
    public float proximityTalkInterval = 4f;

    [Header("G1) Talk Rules")]
    public bool mustFinishCurrentLine = true;

    // ✅ NEW: mutually exclusive talk movement mode
    public enum TalkMovementMode { StopToTalk, TalkWhileMoving }

    [Header("G2) Talk Movement (Choose ONE)")]
    [Tooltip("StopToTalk = NPC stops when speaking. TalkWhileMoving = NPC keeps moving while speaking.")]
    public TalkMovementMode talkMovementMode = TalkMovementMode.StopToTalk;

    // ✅ NEW: face player while talking
    [Header("G3) Face Player While Talking")]
    public bool facePlayerWhileTalking = true;
    public float faceTurnSpeed = 12f;

    [Header("G4) RPG Dialogue Box (Approach & Speak)")]
    [Tooltip("When enabled, opens the stylized bottom-screen RPG Dialogue Box with nameplate and Next button.")]
    public bool useRPGDialogueBox = true;

    [Tooltip("NPC walks to the player upon entering proximityRadius and speaks as soon as it reaches them.")]
    public bool approachPlayerBeforeSpeaking = true;

    [Tooltip("Only trigger the RPG dialogue once per visit until the player leaves proximityRadius and re-enters.")]
    public bool talkOncePerProximityVisit = true;

    [Tooltip("Lock ThirdPersonController movement/camera and unlock mouse cursor while the dialogue box is open.")]
    public bool lockPlayerWhileSpeaking = true;

    [Tooltip("Extra reach tolerance added to stoppingDistance to reliably start speaking once the NPC reaches the player.")]
    public float dialogueReachPadding = 0.45f;

    [Tooltip("Multi-line conversation shown in the RPG Dialogue Box. Leave speakerName empty to use npcName.")]
    public List<DialogueConversationLine> rpgConversation = new List<DialogueConversationLine>
    {
        new DialogueConversationLine { speakerName = "", text = "Whats going on?" },
        new DialogueConversationLine { speakerName = "Player", text = "Hi Mayor, how are you doing?" },
        new DialogueConversationLine { speakerName = "", text = "Not great, Hunter... strange Rifts have started appearing near the ruins." }
    };

    #endregion

    #region H) In-Range Movement (Choose ONE)

    public enum InRangeMoveMode
    {
        None,           // do nothing special
        ApproachPlayer, // go near player (walk)
        FollowPlayer    // keep following player (run)
    }

    [Header("H) In-Range Move Mode (Choose ONE)")]
    [Tooltip("Choose ONE: None / ApproachPlayer / FollowPlayer")]
    public InRangeMoveMode inRangeMoveMode = InRangeMoveMode.None;

    #endregion

    #region I) On Attacked (Run Options)

    public enum AttackReactionMode
    {
        None,
        JustRun,
        SpeakThenRun,
        RunWhileSpeaking
    }

    [Header("I) On Attacked")]
    public AttackReactionMode attackReaction = AttackReactionMode.None;

    public List<DialogueLine> attackedLines = new List<DialogueLine>();
    public DialogueMode attackedMode = DialogueMode.Random;
    public float attackedTalkInterval = 2f;

    [Tooltip("Run destination (must be on NavMesh).")]
    public Transform safePoint;

    public float stayAtSafePointSeconds = 3f;

    #endregion

    #region TESTING

#if UNITY_EDITOR
    [Header("TESTING")]
    [Tooltip("Tick to simulate attacked ONCE (auto resets). Play mode only.")]
    public bool TEST_IsAttacked;

    private void OnValidate()
    {
        // keep values sane
        proximityRadius = Mathf.Max(0.1f, proximityRadius);
        stoppingDistance = Mathf.Max(0.05f, stoppingDistance);
        walkSpeed = Mathf.Max(0.1f, walkSpeed);
        runSpeed = Mathf.Max(walkSpeed, runSpeed);

        if (!Application.isPlaying) return;

        if (TEST_IsAttacked)
        {
            TEST_IsAttacked = false;
            OnAttacked();
        }
    }
#endif

    #endregion

    #region Internal

    private NavMeshAgent _agent;

    private Vector3 _homePos;
    private Quaternion _homeRot;

    private bool _inRange;
    private bool _wasInRange;

    private bool _isTalking;
    private bool _isRunning;
    private bool _isRpgDialogueActive;
    private bool _isExternallyInteracting;
    private bool _externalAllowFacing = true;
    private bool _hasCompletedVisitDialogue;

    private float _nextProxTalkTime = -999f;
    private float _nextAtkTalkTime = -999f;

    private int _seqProxIndex;
    private int _seqAtkIndex;

    private Coroutine _talkCo;

    private float _motionVelRef;
    private static readonly int MotionSpeedHash = Animator.StringToHash("MotionSpeed");
    private static readonly int SpeedFallbackHash = Animator.StringToHash("Speed");
    private RuntimeAnimatorController _cachedAnimController;
    private int _activeSpeedParamHash;
    private bool _hasSpeedParam;

    // patrol state
    private int _patrolIndex;
    private bool _patrolWaiting;
    private bool _hasPatrolDest;
    private Vector3 _currentPatrolDest;

    private Vector3 _lastFramePos;
    private float _fallbackMoveSpeed;

    #endregion

    #region Unity

    private void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();
        if (snapToGroundOnStart)
        {
            EnsureClearOfWallsOnStart();
            SnapToGroundSurface();
        }

        _homePos = transform.position;
        _homeRot = transform.rotation;
        _lastFramePos = transform.position;

        if (!audioSource) audioSource = GetComponent<AudioSource>();
        if (!animator) animator = GetComponent<Animator>();

        if (animator != null)
        {
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }

        if (!subtitleTMP && !string.IsNullOrEmpty(subtitleTag))
        {
            var go = GameObject.FindGameObjectWithTag(subtitleTag);
            if (go) subtitleTMP = go.GetComponent<TextMeshProUGUI>();
        }

        FindPlayerIfNeeded();

        if (_agent != null)
        {
            _agent.stoppingDistance = stoppingDistance;
            _agent.speed = GetPatrolMoveSpeed();
            _agent.autoBraking = true;
            if (isStationaryAmbient)
            {
                if (_agent.enabled && _agent.isOnNavMesh)
                    _agent.isStopped = true;
                _agent.enabled = false;
            }
            else if (_agent.enabled && _agent.isOnNavMesh)
            {
                _agent.isStopped = false;
            }
        }

        HideSubtitle();
        if (!isStationaryAmbient)
            SetNextPatrolDestination(force: true);
    }

    /// <summary>
    /// Ensures a town NPC never spawns clipped inside a wall, column, or solid building collider.
    /// Probes outward in concentric rings and snaps onto the nearest clear walkable spot (preferring NavMesh).
    /// </summary>
    private void EnsureClearOfWallsOnStart()
    {
        if (IsMayorNPC) return;
        string n = gameObject.name;
        if (n.Contains("Guild_Bench") || n.Contains("MayorAttendant")) return;

        if (!IsClippedInSolidGeometry(transform.position))
            return;

        // First try nearest valid NavMesh position that is also clear of wall geometry
        if (NavMesh.SamplePosition(transform.position, out NavMeshHit navHit, 4.5f, NavMesh.AllAreas))
        {
            if (Mathf.Abs(navHit.position.y - transform.position.y) <= 2.2f && !IsClippedInSolidGeometry(navHit.position))
            {
                transform.position = navHit.position;
                return;
            }
        }

        // Fallback radial clearance probe
        float[] radii = { 0.85f, 1.6f, 2.5f, 3.6f };
        for (int r = 0; r < radii.Length; r++)
        {
            float rad = radii[r];
            for (int a = 0; a < 12; a++)
            {
                float ang = (a / 12f) * Mathf.PI * 2f;
                Vector3 candidate = transform.position + new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);
                if (!IsClippedInSolidGeometry(candidate))
                {
                    if (Physics.Raycast(candidate + Vector3.up * 1.4f, Vector3.down, out RaycastHit floorHit, 3.5f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        candidate.y = floorHit.point.y;
                        transform.position = candidate;
                        return;
                    }
                }
            }
        }
    }

    private bool IsClippedInSolidGeometry(Vector3 feetPos)
    {
        Vector3 p1 = feetPos + Vector3.up * 0.55f;
        Vector3 p2 = feetPos + Vector3.up * 1.55f;
        var cols = Physics.OverlapCapsule(p1, p2, 0.36f, ~0, QueryTriggerInteraction.Ignore);
        if (cols == null || cols.Length == 0) return false;

        for (int i = 0; i < cols.Length; i++)
        {
            var c = cols[i];
            if (c == null) continue;
            if (c.transform == transform || c.transform.IsChildOf(transform)) continue;
            if (c.GetComponentInParent<NPCController>() != null) continue;
            if (c.GetComponentInParent<StarterAssets.ThirdPersonController>() != null) continue;
            return true;
        }
        return false;
    }

    private void SnapToGroundSurface()
    {
        // Cast from chest height down so we hit the exact floor inside buildings (never the roof!)
        Vector3 probe = transform.position + Vector3.up * 1.4f;
        var hits = Physics.RaycastAll(probe, Vector3.down, 4.5f, ~0, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0) return;

        float bestDist = float.MaxValue;
        float bestY = transform.position.y;
        bool found = false;

        for (int i = 0; i < hits.Length; i++)
        {
            var h = hits[i];
            if (h.transform == null) continue;
            if (h.transform == transform || h.transform.IsChildOf(transform)) continue;
            if (h.collider != null && h.collider.GetComponentInParent<NPCController>() != null) continue;
            if (h.distance < bestDist)
            {
                bestDist = h.distance;
                bestY = h.point.y;
                found = true;
            }
        }

        if (found)
        {
            Vector3 pos = transform.position;
            pos.y = bestY;
            transform.position = pos;
        }
    }

    private float GetPatrolMoveSpeed()
    {
        switch (patrolGait)
        {
            case PatrolGait.Run: return Mathf.Max(walkSpeed, runSpeed);
            case PatrolGait.Sprint: return Mathf.Max(runSpeed, sprintSpeed);
            default: return Mathf.Max(0.2f, walkSpeed);
        }
    }

    private void Update()
    {
        FindPlayerIfNeeded();

        if (_agent != null && _agent.enabled)
            _agent.stoppingDistance = stoppingDistance;

        // Track actual planar displacement for non-NavMesh smooth fallback animation
        Vector3 frameDelta = transform.position - _lastFramePos;
        frameDelta.y = 0f;
        _fallbackMoveSpeed = Time.deltaTime > 0.0001f ? frameDelta.magnitude / Time.deltaTime : 0f;
        _lastFramePos = transform.position;

        UpdateMotionSpeed();

        // ✅ Face player while talking
        if ((_isTalking && facePlayerWhileTalking) || (_isExternallyInteracting && _externalAllowFacing))
            FacePlayerSmooth();

        if (_isExternallyInteracting)
        {
            if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
                _agent.isStopped = true;
            return;
        }

        _inRange = IsPlayerInRange();

        if (_wasInRange && !_inRange)
        {
            _hasCompletedVisitDialogue = false;
            if (stopOutputOnExitRange)
                ForceStopOutput();
        }

        if (!_wasInRange && _inRange)
        {
            _hasCompletedVisitDialogue = false;
            if (!useRPGDialogueBox && talkOnEnterRange)
                TryTalkProximity();
        }

        _wasInRange = _inRange;

        if (_isRunning) return;

        // If RPG Dialogue Box is active, stay stopped and face the player until conversation finishes
        if (_isRpgDialogueActive)
        {
            if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
                _agent.isStopped = true;
            return;
        }

        // RPG Dialogue Box approach-and-speak flow
        bool needsApproachForDialogue = useRPGDialogueBox
            && talkOnEnterRange
            && !_hasCompletedVisitDialogue
            && !isStationaryAmbient
            && (approachPlayerBeforeSpeaking || inRangeMoveMode == InRangeMoveMode.ApproachPlayer);

        if (_inRange && useRPGDialogueBox && talkOnEnterRange && !_hasCompletedVisitDialogue && HasRPGDialogueLines())
        {
            if (needsApproachForDialogue)
            {
                float planarDist = GetPlanarDistanceToPlayer();
                if (planarDist <= stoppingDistance + Mathf.Max(0.1f, dialogueReachPadding))
                {
                    StartRPGDialogue();
                    return;
                }

                // Walk up to the player first; speak the moment we reach them
                ApproachPlayer();
                return;
            }
            else
            {
                StartRPGDialogue();
                return;
            }
        }

        if (isStationaryAmbient)
        {
            if (!useRPGDialogueBox && _inRange && talkWhileInRange)
                TryTalkProximity();
            return;
        }

        // Movement priority:
        // 1) In-range move mode
        // 2) Patrol (walk / run / sprint)
        if (_inRange)
        {
            if (inRangeMoveMode == InRangeMoveMode.FollowPlayer)
                FollowPlayer();
            else if (inRangeMoveMode == InRangeMoveMode.ApproachPlayer)
                ApproachPlayer();
            else
                PatrolTickFixed();
        }
        else
        {
            PatrolTickFixed();
        }

        if (!useRPGDialogueBox && _inRange && talkWhileInRange)
            TryTalkProximity();
    }

    private void FindPlayerIfNeeded()
    {
        if (player != null && player.gameObject.activeInHierarchy && !player.name.Contains("FpsController"))
            return;

        // Always prefer active StarterAssets ThirdPersonController (PlayerArmature) over old FpsController
#if UNITY_2023_1_OR_NEWER
        var tpc = FindFirstObjectByType<StarterAssets.ThirdPersonController>();
#else
        var tpc = FindObjectOfType<StarterAssets.ThirdPersonController>();
#endif
        if (tpc != null && tpc.gameObject.activeInHierarchy)
        {
            player = tpc.transform;
            return;
        }

        var armature = GameObject.Find("PlayerArmature");
        if (armature != null && armature.activeInHierarchy)
        {
            player = armature.transform;
            return;
        }

        if (!string.IsNullOrEmpty(playerTag))
        {
            var allTagged = GameObject.FindGameObjectsWithTag(playerTag);
            for (int i = 0; i < allTagged.Length; i++)
            {
                if (allTagged[i] != null && allTagged[i].activeInHierarchy && !allTagged[i].name.Contains("FpsController"))
                {
                    player = allTagged[i].transform;
                    return;
                }
            }
        }
    }

    #endregion

    #region Patrol (Fixed)

    private void PatrolTickFixed()
    {
        if (_isTalking && talkMovementMode == TalkMovementMode.StopToTalk) return;
        if (patrolPoints == null || patrolPoints.Count == 0) return;
        if (_patrolWaiting) return;

        float targetSpeed = GetPatrolMoveSpeed();

        // Fallback smooth waypoint movement when NavMesh is not baked at this terrace/interior
        if (_agent == null || !_agent.enabled || !_agent.isOnNavMesh)
        {
            PatrolFallbackTransform(targetSpeed);
            return;
        }

        if (!Mathf.Approximately(_agent.speed, targetSpeed)) _agent.speed = targetSpeed;

        if (!_hasPatrolDest)
        {
            SetNextPatrolDestination(force: true);
            return;
        }

        if (_agent.pathPending) return;

        if (_agent.pathStatus == NavMeshPathStatus.PathInvalid)
        {
            PatrolFallbackTransform(targetSpeed);
            return;
        }

        if (_agent.hasPath && _agent.remainingDistance <= Mathf.Max(reachPointDistance, _agent.stoppingDistance + 0.05f))
        {
            if (_agent.velocity.sqrMagnitude < 0.04f)
                StartCoroutine(PatrolWaitThenNext());
        }
    }

    private void PatrolFallbackTransform(float moveSpeed)
    {
        var wp = patrolPoints[_patrolIndex];
        if (!wp)
        {
            _patrolIndex = (_patrolIndex + 1) % patrolPoints.Count;
            return;
        }

        Vector3 targetPos = wp.position;
        Vector3 toTarget = targetPos - transform.position;
        Vector3 flatDir = new Vector3(toTarget.x, 0f, toTarget.z);
        float dist = flatDir.magnitude;

        if (dist <= Mathf.Max(0.45f, reachPointDistance))
        {
            StartCoroutine(PatrolWaitThenNext());
            return;
        }

        Vector3 dir = flatDir / dist;
        Quaternion desiredRot = Quaternion.LookRotation(dir);
        transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, Time.deltaTime * 7f);

        Vector3 nextPos = transform.position + dir * (moveSpeed * Time.deltaTime);
        // Keep NPC smoothly grounded onto stairs, plazas, and slopes
        if (Physics.Raycast(nextPos + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 4.0f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!hit.transform.IsChildOf(transform) && hit.transform != transform)
                nextPos.y = Mathf.Lerp(transform.position.y, hit.point.y, Time.deltaTime * 12f);
        }
        else
        {
            nextPos.y = Mathf.Lerp(transform.position.y, targetPos.y, Time.deltaTime * 4f);
        }

        transform.position = nextPos;
    }

    private IEnumerator PatrolWaitThenNext()
    {
        _patrolWaiting = true;
        if (idleAtPointSeconds > 0.01f)
            yield return new WaitForSeconds(idleAtPointSeconds);
        _patrolWaiting = false;

        _patrolIndex = (_patrolIndex + 1) % patrolPoints.Count;
        SetNextPatrolDestination(force: true);
    }

    private void SetNextPatrolDestination(bool force)
    {
        if (patrolPoints == null || patrolPoints.Count == 0) return;

        var t = patrolPoints[_patrolIndex];
        if (!t)
        {
            _patrolIndex = (_patrolIndex + 1) % patrolPoints.Count;
            return;
        }

        Vector3 dest = t.position;

        if (!force && _hasPatrolDest && Vector3.SqrMagnitude(dest - _currentPatrolDest) < 0.01f)
            return;

        _currentPatrolDest = dest;
        _hasPatrolDest = true;

        if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
        {
            _agent.isStopped = false;
            _agent.SetDestination(dest);
        }
    }

    #endregion

    #region In-Range Movement

    private void FollowPlayer()
    {
        if (!player) return;
        if (_isTalking && talkMovementMode == TalkMovementMode.StopToTalk) return;
        if (_agent == null || !_agent.enabled || !_agent.isOnNavMesh) return;

        _agent.speed = walkSpeed;
        _agent.isStopped = false;
        _agent.SetDestination(player.position);
    }

    private void ApproachPlayer()
    {
        if (!player) return;
        if (_isTalking && talkMovementMode == TalkMovementMode.StopToTalk) return;
        if (_agent == null || !_agent.enabled || !_agent.isOnNavMesh) return;

        _agent.speed = walkSpeed;
        _agent.isStopped = false;
        _agent.SetDestination(player.position);
    }

    #endregion

    #region Talking

    private void TryTalkProximity()
    {
        if (proximityLines == null || proximityLines.Count == 0) return;
        if (mustFinishCurrentLine && _isTalking) return;
        if (Time.time < _nextProxTalkTime) return;

        // If ApproachPlayer is selected, wait until close enough
        if (inRangeMoveMode == InRangeMoveMode.ApproachPlayer && player)
        {
            if (Vector3.Distance(transform.position, player.position) > stoppingDistance + 0.2f)
                return;
        }

        var line = PickLine(proximityLines, proximityMode, ref _seqProxIndex);

        bool stopMovementWhileTalking = (talkMovementMode == TalkMovementMode.StopToTalk);
        StartTalk(line, stopMovementWhileTalking);

        _nextProxTalkTime = Time.time + Mathf.Max(0.2f, proximityTalkInterval);
    }

    private void StartTalk(DialogueLine line, bool stopMovementWhileTalking)
    {
        if (line == null) return;

        if (!mustFinishCurrentLine && _talkCo != null)
        {
            StopCoroutine(_talkCo);
            _talkCo = null;
            _isTalking = false;
        }
        else
        {
            if (_isTalking) return;
        }

        _talkCo = StartCoroutine(TalkRoutine(line, stopMovementWhileTalking));
    }

    private IEnumerator TalkRoutine(DialogueLine line, bool stopMovementWhileTalking)
    {
        _isTalking = true;

        if (stopMovementWhileTalking)
            _agent.isStopped = true;

        if (enableSubtitles && subtitleTMP)
        {
            subtitleTMP.gameObject.SetActive(true);
            subtitleTMP.text = $"{npcName}: {line.text}";
        }

        float waitTime = Mathf.Max(0.2f, line.duration);

        if (enableVoice && audioSource && line.voice)
        {
            audioSource.Stop();
            audioSource.clip = line.voice;
            audioSource.Play();
            waitTime = Mathf.Max(waitTime, line.voice.length);
        }

        yield return new WaitForSeconds(waitTime);

        HideSubtitle();

        if (stopMovementWhileTalking)
            _agent.isStopped = false;

        _isTalking = false;
    }

    private bool HasRPGDialogueLines()
    {
        if (rpgConversation != null && rpgConversation.Count > 0)
            return true;
        return proximityLines != null && proximityLines.Count > 0;
    }

    private float GetPlanarDistanceToPlayer()
    {
        if (!player) return float.MaxValue;
        Vector3 a = transform.position;
        Vector3 b = player.position;
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private void StartRPGDialogue()
    {
        if (_isTalking || _isRpgDialogueActive) return;

        List<DialogueConversationLine> linesToPlay;
        if (rpgConversation != null && rpgConversation.Count > 0)
        {
            linesToPlay = rpgConversation;
        }
        else if (proximityLines != null && proximityLines.Count > 0)
        {
            // Fallback cleanly to legacy proximityLines if rpgConversation was emptied
            linesToPlay = new List<DialogueConversationLine>(proximityLines.Count);
            foreach (var pl in proximityLines)
            {
                if (pl != null && !string.IsNullOrWhiteSpace(pl.text))
                {
                    linesToPlay.Add(new DialogueConversationLine
                    {
                        speakerName = npcName,
                        text = pl.text,
                        voiceClip = enableVoice ? pl.voice : null
                    });
                }
            }
        }
        else
        {
            return;
        }

        if (linesToPlay.Count == 0) return;

        _isTalking = true;
        _isRpgDialogueActive = true;

        if (_agent.enabled && _agent.isOnNavMesh)
        {
            _agent.isStopped = true;
            _agent.ResetPath();
        }

        var mgr = RPGDialogueManager.EnsureInstance();
        mgr.StartConversation(
            defaultSpeaker: npcName,
            lines: linesToPlay,
            playerTransform: player,
            npcTransform: transform,
            lockPlayer: lockPlayerWhileSpeaking,
            npcVoiceSource: enableVoice ? audioSource : null,
            onComplete: OnRPGDialogueFinished
        );
    }

    private void OnRPGDialogueFinished()
    {
        _isRpgDialogueActive = false;
        _isTalking = false;

        if (talkOncePerProximityVisit)
            _hasCompletedVisitDialogue = true;

        if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
            _agent.isStopped = false;
    }

    /// <summary>
    /// Called by CityNPCInteractionSystem when the player presses [E] to speak with this NPC.
    /// Pauses patrol/movement and turns the NPC smoothly toward the player (unless seated).
    /// </summary>
    public void BeginExternalInteraction(Transform targetPlayer, bool allowFacePlayer = true)
    {
        if (targetPlayer != null)
            player = targetPlayer;

        _isExternallyInteracting = true;
        _externalAllowFacing = allowFacePlayer;
        _isTalking = true;

        if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
        {
            _agent.isStopped = true;
            _agent.ResetPath();
        }
    }

    /// <summary>
    /// Ends an external [E] conversation and lets the NPC resume patrolling or idling.
    /// </summary>
    public void EndExternalInteraction()
    {
        _isExternallyInteracting = false;
        _isTalking = false;

        if (!isStationaryAmbient && _agent != null && _agent.enabled && _agent.isOnNavMesh)
        {
            _agent.isStopped = false;
            SetNextPatrolDestination(force: true);
        }
    }

    public bool IsMayorNPC => gameObject.name.Contains("Mayor_GuildHall")
        || (!string.IsNullOrEmpty(npcName) && npcName.Trim().Equals("Mayor", StringComparison.OrdinalIgnoreCase));

    private void ForceStopOutput()
    {
        HideSubtitle();
        if (audioSource) audioSource.Stop();

        if (_isRpgDialogueActive && RPGDialogueManager.Instance != null)
        {
            RPGDialogueManager.Instance.CancelConversation();
        }

        if (!mustFinishCurrentLine)
        {
            if (_talkCo != null) StopCoroutine(_talkCo);
            _talkCo = null;
            _isTalking = false;
        }
    }

    private void HideSubtitle()
    {
        if (!subtitleTMP) return;
        subtitleTMP.text = "";
        subtitleTMP.gameObject.SetActive(false);
    }

    private DialogueLine PickLine(List<DialogueLine> list, DialogueMode mode, ref int seqIndex)
    {
        if (list == null || list.Count == 0) return null;

        if (mode == DialogueMode.Random)
            return list[UnityEngine.Random.Range(0, list.Count)];

        if (seqIndex < 0) seqIndex = 0;
        if (seqIndex >= list.Count) seqIndex = 0;

        var line = list[seqIndex];
        seqIndex = (seqIndex + 1) % list.Count;
        return line;
    }

    #endregion

    #region On Attacked

    public void OnAttacked()
    {
         if (attackInterruptsAnyTalk)
        ForceStopAllTalkingNow(); 

        if (attackReaction == AttackReactionMode.None) return;

        if (attackReaction == AttackReactionMode.JustRun)
        {
            ForceStopAllTalkingNow();
            StartCoroutine(RunAwayRoutine());
            return;
        }

        if (attackReaction == AttackReactionMode.SpeakThenRun)
        {
            StartCoroutine(SpeakThenRunRoutine());
            return;
        }

        if (attackReaction == AttackReactionMode.RunWhileSpeaking)
        {
            StartCoroutine(RunWhileSpeakingRoutine());
            return;
        }
    }

    private IEnumerator SpeakThenRunRoutine()
    {
        if (attackedLines != null && attackedLines.Count > 0 && Time.time >= _nextAtkTalkTime)
        {
            var line = PickLine(attackedLines, attackedMode, ref _seqAtkIndex);
            _nextAtkTalkTime = Time.time + Mathf.Max(0.2f, attackedTalkInterval);
            yield return TalkRoutine(line, stopMovementWhileTalking: true);
        }

        ForceStopAllTalkingNow();
        yield return RunAwayRoutine();
    }

    private IEnumerator RunWhileSpeakingRoutine()
    {
        var runCo = StartCoroutine(RunAwayRoutine());

        if (attackedLines != null && attackedLines.Count > 0 && Time.time >= _nextAtkTalkTime)
        {
            if (!mustFinishCurrentLine || !_isTalking)
            {
                var line = PickLine(attackedLines, attackedMode, ref _seqAtkIndex);
                _nextAtkTalkTime = Time.time + Mathf.Max(0.2f, attackedTalkInterval);

                // talk while moving
                StartTalk(line, stopMovementWhileTalking: false);
            }
        }

        yield return runCo;
    }

    private IEnumerator RunAwayRoutine()
    {
        _isRunning = true;

        _agent.speed = runSpeed;
        _agent.isStopped = false;

        if (!safePoint)
            _agent.SetDestination(_homePos);
        else
            _agent.SetDestination(safePoint.position);

        float t = 0f;
        while (t < 8f)
        {
            t += Time.deltaTime;
            if (!_agent.pathPending && _agent.hasPath &&
                _agent.remainingDistance <= Mathf.Max(reachPointDistance, _agent.stoppingDistance + 0.05f))
            {
                if (_agent.velocity.sqrMagnitude < 0.02f)
                    break;
            }
            yield return null;
        }

        yield return new WaitForSeconds(Mathf.Max(0f, stayAtSafePointSeconds));

        _agent.speed = walkSpeed;
        _agent.isStopped = false;
        _agent.SetDestination(_homePos);

        float t2 = 0f;
        while (t2 < 10f)
        {
            t2 += Time.deltaTime;
            if (!_agent.pathPending && _agent.hasPath &&
                _agent.remainingDistance <= Mathf.Max(reachPointDistance, _agent.stoppingDistance + 0.05f))
            {
                if (_agent.velocity.sqrMagnitude < 0.02f)
                    break;
            }
            yield return null;
        }

        transform.rotation = _homeRot;
        SetNextPatrolDestination(force: true);

        _isRunning = false;
    }

    private void ForceStopAllTalkingNow()
    {
        HideSubtitle();
        if (audioSource) audioSource.Stop();

        if (_isRpgDialogueActive && RPGDialogueManager.Instance != null)
            RPGDialogueManager.Instance.CancelConversation();

        if (_talkCo != null)
        {
            StopCoroutine(_talkCo);
            _talkCo = null;
        }

        _isRpgDialogueActive = false;
        _isTalking = false;
        if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
            _agent.isStopped = false;
    }
    [Tooltip("If attacked, instantly cancel any current NPC talk and switch to attack reaction.")]
public bool attackInterruptsAnyTalk = true;


    #endregion

    #region Face Player While Talking

    private void FacePlayerSmooth()
    {
        if (!player) return;

        Vector3 dir = player.position - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) return;

        Quaternion targetRot = Quaternion.LookRotation(dir);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * Mathf.Max(1f, faceTurnSpeed));
    }

    #endregion

    #region Helpers

    private bool IsPlayerInRange()
    {
        if (!player) return false;
        return Vector3.Distance(transform.position, player.position) <= proximityRadius;
    }

    private void RefreshAnimatorSpeedParam()
    {
        if (!animator || animator.runtimeAnimatorController == null || !animator.isInitialized)
        {
            _cachedAnimController = null;
            _hasSpeedParam = false;
            _activeSpeedParamHash = 0;
            return;
        }

        if (_cachedAnimController == animator.runtimeAnimatorController)
            return;

        _cachedAnimController = animator.runtimeAnimatorController;
        _hasSpeedParam = false;
        _activeSpeedParamHash = 0;

        bool hasFallbackSpeed = false;
        foreach (var param in animator.parameters)
        {
            if (param.type != AnimatorControllerParameterType.Float) continue;
            if (param.nameHash == MotionSpeedHash)
            {
                _activeSpeedParamHash = MotionSpeedHash;
                _hasSpeedParam = true;
                return;
            }
            if (param.nameHash == SpeedFallbackHash)
            {
                hasFallbackSpeed = true;
            }
        }

        if (hasFallbackSpeed)
        {
            _activeSpeedParamHash = SpeedFallbackHash;
            _hasSpeedParam = true;
        }
    }

    private void UpdateMotionSpeed()
    {
        if (!animator) return;

        RefreshAnimatorSpeedParam();
        if (!_hasSpeedParam) return;

        float actualSpeed = (_agent != null && _agent.enabled && _agent.isOnNavMesh)
            ? _agent.velocity.magnitude
            : _fallbackMoveSpeed;

        float max = Mathf.Max(0.01f, runSpeed);
        float normalized = Mathf.Clamp01(actualSpeed / max);

        float cur = animator.GetFloat(_activeSpeedParamHash);
        float vel = _motionVelRef;
        float smoothed = Mathf.SmoothDamp(cur, normalized, ref vel, motionSpeedDamp);
        _motionVelRef = vel;

        animator.SetFloat(_activeSpeedParamHash, smoothed);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, proximityRadius);

        if (safePoint)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(safePoint.position, 0.3f);
        }
    }
#endif

    #endregion
}
