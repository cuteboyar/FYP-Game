using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Controls a Guild Hall attendant NPC who walks up beside the Mayor when the player
/// opens the Guild Hall gate/door, and politely leaves when the player reaches the Mayor's radius.
/// </summary>
public class GuildMayorAttendant : MonoBehaviour
{
    public enum AttendantState
    {
        WaitingForGate,
        ApproachingMayor,
        WaitingByMayor,
        Leaving,
        Left
    }

    [Header("References")]
    public Transform mayorTransform;
    public NPCController mayorNPC;
    public Transform playerTransform;

    [Header("Guild Gate Trigger")]
    [Tooltip("Approximate world position of the Guild Hall front door so the nearest SunTemple.Door is found automatically.")]
    public Vector3 guildDoorHintPos = new Vector3(166.18f, 40.92f, -150.91f);
    public float guildDoorSearchRadius = 6f;

    [Header("Movement & Spots")]
    public Vector3 startWaitSpot = new Vector3(195.8f, 40.98f, -144.8f);
    public Vector3 mayorMeetSpot = new Vector3(190.8f, 40.98f, -149.8f);
    public Vector3 leaveMidSpot = new Vector3(195.5f, 40.98f, -156.0f);
    public Vector3 leaveEndSpot = new Vector3(204.0f, 40.98f, -158.0f);

    public float walkSpeed = 2.4f;
    public float turnSpeed = 9f;
    public float arriveDistance = 0.35f;
    [Tooltip("Extra buffer added to Mayor's proximityRadius so the attendant starts leaving right as you reach the Mayor.")]
    public float mayorRadiusBuffer = 0.75f;
    public float fallbackLeaveRadius = 5.2f;

    [Header("Debug State")]
    public AttendantState currentState = AttendantState.WaitingForGate;

    private Animator _animator;
    private NavMeshAgent _agent;
    private SunTemple.Door _guildDoor;
    private int _leaveStep;
    private float _smoothedSpeed;
    private float _nextPlayerSearchTime;

    private static readonly int MotionSpeedHash = Animator.StringToHash("MotionSpeed");
    private static readonly int SpeedFallbackHash = Animator.StringToHash("Speed");
    private int _activeSpeedHash;
    private bool _hasSpeedParam;

    private void Awake()
    {
        _animator = GetComponent<Animator>();
        if (_animator == null) _animator = GetComponentInChildren<Animator>();
        if (_animator != null)
        {
            _animator.applyRootMotion = false;
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            CacheSpeedParam();
        }

        // Disable NavMeshAgent so movement inside Guild Hall never freezes if NavMesh isn't baked indoors
        _agent = GetComponent<NavMeshAgent>();
        if (_agent != null)
            _agent.enabled = false;

        // Disable NPCController patrol if present on the same NPC so this script owns its choreography cleanly
        var npc = GetComponent<NPCController>();
        if (npc != null)
        {
            npc.isStationaryAmbient = true;
            npc.useRPGDialogueBox = false;
            npc.talkOnEnterRange = false;
            npc.talkWhileInRange = false;
            npc.snapToGroundOnStart = false;
        }
    }

    private void Start()
    {
        if (playerTransform == null)
            playerTransform = FindActivePlayer();

        if (mayorTransform == null)
        {
            var mayorGo = GameObject.Find("NPC_01_Mayor_GuildHall");
            if (mayorGo != null) mayorTransform = mayorGo.transform;
        }

        if (mayorNPC == null && mayorTransform != null)
            mayorNPC = mayorTransform.GetComponent<NPCController>();

        _guildDoor = FindNearestGuildDoor();
        currentState = AttendantState.WaitingForGate;
        _leaveStep = 0;
    }

    private void Update()
    {
        if ((playerTransform == null || !playerTransform.gameObject.activeInHierarchy) && Time.time >= _nextPlayerSearchTime)
        {
            playerTransform = FindActivePlayer();
            _nextPlayerSearchTime = Time.time + 0.5f;
        }

        if (_guildDoor == null && Time.time >= _nextPlayerSearchTime)
            _guildDoor = FindNearestGuildDoor();

        float moveSpeedThisFrame = 0f;

        switch (currentState)
        {
            case AttendantState.WaitingForGate:
                FacePoint(mayorTransform != null ? mayorTransform.position : mayorMeetSpot);
                if (HasGateOpenedOrPlayerEntered())
                {
                    currentState = AttendantState.ApproachingMayor;
                }
                break;

            case AttendantState.ApproachingMayor:
                if (HasPlayerReachedMayorRadius())
                {
                    _leaveStep = 0;
                    currentState = AttendantState.Leaving;
                    break;
                }

                if (MoveTowardsPoint(mayorMeetSpot, out moveSpeedThisFrame))
                {
                    currentState = AttendantState.WaitingByMayor;
                }
                break;

            case AttendantState.WaitingByMayor:
                FacePoint(mayorTransform != null ? mayorTransform.position : transform.position + Vector3.right);
                if (HasPlayerReachedMayorRadius())
                {
                    _leaveStep = 0;
                    currentState = AttendantState.Leaving;
                }
                break;

            case AttendantState.Leaving:
                Vector3 target = (_leaveStep == 0) ? leaveMidSpot : leaveEndSpot;
                if (MoveTowardsPoint(target, out moveSpeedThisFrame))
                {
                    if (_leaveStep == 0)
                    {
                        _leaveStep = 1;
                    }
                    else
                    {
                        currentState = AttendantState.Left;
                    }
                }
                break;

            case AttendantState.Left:
                FacePoint(mayorTransform != null ? mayorTransform.position : startWaitSpot);
                break;
        }

        UpdateAnimatorSpeed(moveSpeedThisFrame);
    }

    private bool HasGateOpenedOrPlayerEntered()
    {
        if (_guildDoor != null && !_guildDoor.DoorClosed)
            return true;

        if (playerTransform != null)
        {
            Vector3 p = playerTransform.position;
            // Player stepped through or right up to the Guild Hall doorway
            if (p.x >= 165.0f && p.x <= 215.0f && Mathf.Abs(p.z - (-151.5f)) <= 16.0f && Mathf.Abs(p.y - 40.98f) <= 3.5f)
                return true;
        }

        return false;
    }

    private bool HasPlayerReachedMayorRadius()
    {
        if (RPGDialogueManager.Instance != null && RPGDialogueManager.Instance.IsDialogueOpen)
            return true;

        if (playerTransform == null || mayorTransform == null)
            return false;

        float radius = fallbackLeaveRadius;
        if (mayorNPC != null)
            radius = Mathf.Max(3.5f, mayorNPC.proximityRadius + mayorRadiusBuffer);

        Vector3 a = playerTransform.position;
        Vector3 b = mayorTransform.position;
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b) <= radius;
    }

    private bool MoveTowardsPoint(Vector3 target, out float actualSpeed)
    {
        Vector3 pos = transform.position;
        Vector3 delta = target - pos;
        delta.y = 0f;
        float dist = delta.magnitude;

        if (dist <= arriveDistance)
        {
            actualSpeed = 0f;
            return true;
        }

        Vector3 dir = delta / dist;
        float step = Mathf.Min(dist, walkSpeed * Time.deltaTime);
        pos += dir * step;
        pos.y = target.y;
        transform.position = pos;

        Quaternion targetRot = Quaternion.LookRotation(dir);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * turnSpeed);

        actualSpeed = walkSpeed;
        return false;
    }

    private void FacePoint(Vector3 worldPoint)
    {
        Vector3 dir = worldPoint - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0004f) return;
        Quaternion targetRot = Quaternion.LookRotation(dir);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * turnSpeed);
    }

    private void UpdateAnimatorSpeed(float rawSpeed)
    {
        if (_animator == null || !_hasSpeedParam) return;
        float norm = (rawSpeed > 0.05f) ? 0.55f : 0f;
        _smoothedSpeed = Mathf.MoveTowards(_smoothedSpeed, norm, Time.deltaTime * 4.5f);
        _animator.SetFloat(_activeSpeedHash, _smoothedSpeed);
    }

    private void CacheSpeedParam()
    {
        _hasSpeedParam = false;
        if (_animator == null || _animator.runtimeAnimatorController == null) return;
        foreach (var p in _animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Float && p.nameHash == MotionSpeedHash)
            {
                _activeSpeedHash = MotionSpeedHash;
                _hasSpeedParam = true;
                return;
            }
        }
        foreach (var p in _animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Float && p.nameHash == SpeedFallbackHash)
            {
                _activeSpeedHash = SpeedFallbackHash;
                _hasSpeedParam = true;
                return;
            }
        }
    }

    private SunTemple.Door FindNearestGuildDoor()
    {
#if UNITY_2023_1_OR_NEWER
        var doors = Object.FindObjectsByType<SunTemple.Door>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#else
        var doors = Object.FindObjectsOfType<SunTemple.Door>();
#endif
        SunTemple.Door best = null;
        float bestDist = guildDoorSearchRadius;
        for (int i = 0; i < doors.Length; i++)
        {
            if (doors[i] == null) continue;
            float d = Vector3.Distance(doors[i].transform.position, guildDoorHintPos);
            if (d < bestDist)
            {
                bestDist = d;
                best = doors[i];
            }
        }
        return best;
    }

    private Transform FindActivePlayer()
    {
#if UNITY_2023_1_OR_NEWER
        var tpc = Object.FindFirstObjectByType<StarterAssets.ThirdPersonController>();
#else
        var tpc = Object.FindObjectOfType<StarterAssets.ThirdPersonController>();
#endif
        if (tpc != null && tpc.gameObject.activeInHierarchy)
            return tpc.transform;

        var armature = GameObject.Find("PlayerArmature");
        if (armature != null && armature.activeInHierarchy)
            return armature.transform;

        return null;
    }
}
