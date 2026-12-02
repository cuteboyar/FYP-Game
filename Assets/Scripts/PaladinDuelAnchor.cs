using UnityEngine;

/// <summary>
/// Keeps a sparring Paladin cleanly grounded with boots flush on the exact terrain/floor surface,
/// steadily facing its dueling partner with root motion disabled, and plays 3D spatial sword & shield
/// combat SFX synchronized to every attack, slash, kick, block, and impact animation state.
/// </summary>
public class PaladinDuelAnchor : MonoBehaviour
{
    public Transform duelPartner;
    public bool snapToGroundOnStart = true;

    [Tooltip("Height from ankle/toe bone center down to the bottom of the boot sole.")]
    public float bootSoleOffset = 0.05f;

    [Header("3D Sword & Shield Combat Audio")]
    public bool enableCombatAudio = true;
    public AudioSource audioSource;
    public AudioClip[] swordWhooshClips;
    public AudioClip[] metallicClashClips;
    public AudioClip[] shieldBlockClips;
    public AudioClip shieldKickClip;
    [Range(0f, 1f)] public float sfxVolume = 0.85f;
    public float audioMinDistance = 3f;
    public float audioMaxDistance = 24f;

    private Animator _animator;
    private Transform _leftFoot;
    private Transform _rightFoot;
    private Transform _leftToes;
    private Transform _rightToes;
    private float _groundY;
    private bool _hasGroundY;

    // Combat SFX sync tracking
    private int _lastStateHash;
    private int _lastLoopIndex = -1;
    private bool _playedSwingInLoop;
    private bool _playedImpactInLoop;
    private float _lastSfxTime = -10f;

    // Precomputed Animator state hashes matching ArenaPaladin_01..04 controllers
    private static readonly int H_Attack1      = Animator.StringToHash("Attack_1");
    private static readonly int H_Attack2      = Animator.StringToHash("Attack_2");
    private static readonly int H_Attack3      = Animator.StringToHash("Attack_3");
    private static readonly int H_Attack4      = Animator.StringToHash("Attack_4");
    private static readonly int H_Slash1       = Animator.StringToHash("Slash_1");
    private static readonly int H_Slash2       = Animator.StringToHash("Slash_2");
    private static readonly int H_Slash3       = Animator.StringToHash("Slash_3");
    private static readonly int H_Slash4       = Animator.StringToHash("Slash_4");
    private static readonly int H_Slash5       = Animator.StringToHash("Slash_5");
    private static readonly int H_ShieldKick   = Animator.StringToHash("Shield_Kick");
    private static readonly int H_PowerUp      = Animator.StringToHash("Power_Up");
    private static readonly int H_BlockGuard1  = Animator.StringToHash("Block_Guard_1");
    private static readonly int H_BlockGuard2  = Animator.StringToHash("Block_Guard_2");
    private static readonly int H_BlockImpact  = Animator.StringToHash("Block_Impact");
    private static readonly int H_Impact2      = Animator.StringToHash("Impact_2");
    private static readonly int H_Impact3      = Animator.StringToHash("Impact_3");

    private void Awake()
    {
        _animator = GetComponent<Animator>();
        if (_animator == null) _animator = GetComponentInChildren<Animator>();
        if (_animator != null)
        {
            _animator.applyRootMotion = false;
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            CacheFootBones();
        }

        EnsureAudioSource();
    }

    private void Start()
    {
        if (snapToGroundOnStart)
            SampleGroundHeight();
        else
        {
            _groundY = transform.position.y;
            _hasGroundY = true;
        }

        FacePartnerImmediate();
        AlignBootsToGround(instant: true);
    }

    private void Update()
    {
        if (enableCombatAudio)
            UpdateCombatSfx();
    }

    private void LateUpdate()
    {
        if (_leftFoot == null && _animator != null)
            CacheFootBones();

        if (!_hasGroundY && snapToGroundOnStart)
            SampleGroundHeight();

        if (duelPartner != null)
        {
            Vector3 dir = duelPartner.position - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.01f)
            {
                Quaternion target = Quaternion.LookRotation(dir);
                transform.rotation = Quaternion.Slerp(transform.rotation, target, Time.deltaTime * 6f);
            }
        }

        AlignBootsToGround(instant: false);
    }

    private void EnsureAudioSource()
    {
        if (audioSource == null)
            audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
            audioSource = gameObject.AddComponent<AudioSource>();

        audioSource.playOnAwake = false;
        audioSource.loop = false;
        audioSource.spatialBlend = 1f; // Full 3D spatial sound in the arena
        audioSource.rolloffMode = AudioRolloffMode.Logarithmic;
        audioSource.minDistance = audioMinDistance;
        audioSource.maxDistance = audioMaxDistance;
        audioSource.dopplerLevel = 0f;
    }

    private void UpdateCombatSfx()
    {
        if (_animator == null || audioSource == null) return;

        AnimatorStateInfo st = _animator.GetCurrentAnimatorStateInfo(0);
        int hash = st.shortNameHash;
        int loopIdx = Mathf.FloorToInt(st.normalizedTime);
        float frac = st.normalizedTime - loopIdx;

        if (hash != _lastStateHash || loopIdx != _lastLoopIndex)
        {
            _lastStateHash = hash;
            _lastLoopIndex = loopIdx;
            _playedSwingInLoop = false;
            _playedImpactInLoop = false;
        }

        bool isAttackOrSlash =
            hash == H_Attack1 || hash == H_Attack2 || hash == H_Attack3 || hash == H_Attack4 ||
            hash == H_Slash1  || hash == H_Slash2  || hash == H_Slash3  || hash == H_Slash4  || hash == H_Slash5;

        if (isAttackOrSlash)
        {
            if (!_playedSwingInLoop && frac >= 0.22f)
            {
                _playedSwingInLoop = true;
                PlayRandomClip(swordWhooshClips, sfxVolume * 0.75f, 0.92f, 1.09f);
            }
            if (!_playedImpactInLoop && frac >= 0.48f)
            {
                _playedImpactInLoop = true;
                PlayRandomClip(metallicClashClips, sfxVolume, 0.90f, 1.10f);
            }
            return;
        }

        if (hash == H_ShieldKick)
        {
            if (!_playedImpactInLoop && frac >= 0.40f)
            {
                _playedImpactInLoop = true;
                PlayClip(shieldKickClip, sfxVolume, 0.93f, 1.06f);
            }
            return;
        }

        if (hash == H_PowerUp)
        {
            if (!_playedSwingInLoop && frac >= 0.35f)
            {
                _playedSwingInLoop = true;
                PlayRandomClip(metallicClashClips, sfxVolume * 0.55f, 1.05f, 1.15f);
            }
            return;
        }

        bool isDefenseBlock = hash == H_BlockGuard1 || hash == H_BlockGuard2;
        bool isDefenseImpact = hash == H_BlockImpact || hash == H_Impact2 || hash == H_Impact3;

        if (isDefenseBlock)
        {
            if (!_playedImpactInLoop && frac >= 0.32f)
            {
                _playedImpactInLoop = true;
                PlayRandomClip(shieldBlockClips, sfxVolume * 0.85f, 0.92f, 1.08f);
            }
        }
        else if (isDefenseImpact)
        {
            if (!_playedImpactInLoop && frac >= 0.25f)
            {
                _playedImpactInLoop = true;
                PlayRandomClip(shieldBlockClips, sfxVolume * 0.95f, 0.88f, 1.04f);
            }
        }
    }

    private void PlayRandomClip(AudioClip[] pool, float volume, float minPitch, float maxPitch)
    {
        if (pool == null || pool.Length == 0) return;
        AudioClip clip = pool[Random.Range(0, pool.Length)];
        PlayClip(clip, volume, minPitch, maxPitch);
    }

    private void PlayClip(AudioClip clip, float volume, float minPitch, float maxPitch)
    {
        if (clip == null || audioSource == null) return;
        if (Time.time - _lastSfxTime < 0.14f) return;
        _lastSfxTime = Time.time;
        audioSource.pitch = Random.Range(minPitch, maxPitch);
        audioSource.PlayOneShot(clip, volume);
    }

    private void CacheFootBones()
    {
        if (_animator == null || !_animator.isHuman) return;
        _leftFoot = _animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        _rightFoot = _animator.GetBoneTransform(HumanBodyBones.RightFoot);
        _leftToes = _animator.GetBoneTransform(HumanBodyBones.LeftToes);
        _rightToes = _animator.GetBoneTransform(HumanBodyBones.RightToes);
    }

    private void AlignBootsToGround(bool instant)
    {
        if (!_hasGroundY) return;

        float lowestBoneY = float.MaxValue;
        if (_leftFoot != null)  lowestBoneY = Mathf.Min(lowestBoneY, _leftFoot.position.y);
        if (_rightFoot != null) lowestBoneY = Mathf.Min(lowestBoneY, _rightFoot.position.y);
        if (_leftToes != null)  lowestBoneY = Mathf.Min(lowestBoneY, _leftToes.position.y);
        if (_rightToes != null) lowestBoneY = Mathf.Min(lowestBoneY, _rightToes.position.y);

        if (lowestBoneY == float.MaxValue)
        {
            Vector3 pFallback = transform.position;
            pFallback.y = _groundY;
            transform.position = pFallback;
            return;
        }

        float currentSoleY = lowestBoneY - bootSoleOffset;
        float deltaY = _groundY - currentSoleY;

        Vector3 p = transform.position;
        if (instant || Mathf.Abs(deltaY) > 0.35f)
            p.y += deltaY;
        else
            p.y += deltaY * Mathf.Clamp01(Time.deltaTime * 20f);
        transform.position = p;
    }

    private void FacePartnerImmediate()
    {
        if (duelPartner == null) return;
        Vector3 dir = duelPartner.position - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.LookRotation(dir);
    }

    private void SampleGroundHeight()
    {
        float bestY = transform.position.y;
        bool found = false;

        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null && terrain.terrainData != null)
        {
            Vector3 tPos = terrain.transform.position;
            Vector3 tSize = terrain.terrainData.size;
            if (transform.position.x >= tPos.x && transform.position.x <= tPos.x + tSize.x &&
                transform.position.z >= tPos.z && transform.position.z <= tPos.z + tSize.z)
            {
                bestY = terrain.SampleHeight(transform.position) + tPos.y;
                found = true;
            }
        }

        Vector3 probe = new Vector3(transform.position.x, (found ? bestY : transform.position.y) + 4.0f, transform.position.z);
        var hits = Physics.RaycastAll(probe, Vector3.down, 10.0f, ~0, QueryTriggerInteraction.Ignore);
        if (hits != null && hits.Length > 0)
        {
            float highestSurfaceY = found ? bestY : float.MinValue;
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.transform == null) continue;
                if (h.transform == transform || h.transform.IsChildOf(transform)) continue;
                if (h.collider != null && h.collider.GetComponentInParent<PaladinDuelAnchor>() != null) continue;
                if (h.point.y > highestSurfaceY && h.point.y < probe.y - 1.0f)
                {
                    highestSurfaceY = h.point.y;
                    found = true;
                }
            }
            if (found && highestSurfaceY > float.MinValue)
                bestY = highestSurfaceY;
        }

        _groundY = bestY;
        _hasGroundY = true;
    }
}
