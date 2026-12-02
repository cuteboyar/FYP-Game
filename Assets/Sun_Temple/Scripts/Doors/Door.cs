using UnityEngine;
using UnityEngine.SceneManagement;

namespace SunTemple
{
    public class Door : MonoBehaviour
    {
        [Header("Sun Temple Serialized Door Settings")]
        public bool IsLocked = false;
        public bool DoorClosed = true;
        public float OpenRotationAmount = 90f;
        public float RotationSpeed = 1f;
        public float MaxDistance = 3f;
        public string playerTag = "Player";

        [Header("Auto Proximity Behavior")]
        [Tooltip("Minimum trigger distance from the closest point on the door surface.")]
        public float minOpenRadius = 3.2f;
        [Tooltip("Seconds to wait after the player walks away before smoothly closing the door.")]
        public float closeDelayAfterLeave = 2.5f;

        private Transform _player;
        private Collider _doorCollider;
        private Renderer _doorRenderer;
        private Quaternion _closedLocalRot;
        private Quaternion _openLocalRot;
        private Vector3 _doorwayCenterWorld;
        private float _leaveTimer;
        private float _nextPlayerSearchTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureAllSceneDoorsHaveComponent()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            AttachMissingDoorsInScene();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            AttachMissingDoorsInScene();
        }

        private static void AttachMissingDoorsInScene()
        {
#if UNITY_2023_1_OR_NEWER
            var transforms = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
#else
            var transforms = Object.FindObjectsOfType<Transform>(true);
#endif
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform t = transforms[i];
                if (t == null) continue;
                string n = t.name;
                if (string.IsNullOrEmpty(n)) continue;
                if (n.IndexOf("Disabled", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;

                if (n.StartsWith("Bld_Common_Door_A") || n.StartsWith("Bld_Common_Door_B"))
                {
                    if (t.GetComponent<Door>() == null)
                    {
                        var added = t.gameObject.AddComponent<Door>();
                        added.IsLocked = false;
                        added.DoorClosed = true;
                        added.OpenRotationAmount = 90f;
                        added.RotationSpeed = 1.2f;
                        added.MaxDistance = 3.2f;
                    }
                }
            }
        }

        private void Awake()
        {
            _doorCollider = GetComponent<Collider>();
            if (_doorCollider == null) _doorCollider = GetComponentInChildren<Collider>();
            _doorRenderer = GetComponent<Renderer>();
            if (_doorRenderer == null) _doorRenderer = GetComponentInChildren<Renderer>();

            float angle = Mathf.Abs(OpenRotationAmount) > 1f ? OpenRotationAmount : 90f;
            _closedLocalRot = transform.localRotation;
            _openLocalRot = _closedLocalRot * Quaternion.Euler(0f, angle, 0f);

            if (_doorCollider != null)
                _doorwayCenterWorld = _doorCollider.bounds.center;
            else if (_doorRenderer != null)
                _doorwayCenterWorld = _doorRenderer.bounds.center;
            else
                _doorwayCenterWorld = transform.position;
        }

        private void Start()
        {
            _player = FindActivePlayer();
        }

        private void Update()
        {
            if (IsLocked) return;

            if ((_player == null || !_player.gameObject.activeInHierarchy) && Time.time >= _nextPlayerSearchTime)
            {
                _player = FindActivePlayer();
                _nextPlayerSearchTime = Time.time + 0.5f;
            }

            if (_player == null) return;

            float openDist = Mathf.Max(minOpenRadius, MaxDistance);
            float closeDist = openDist + 1.0f;
            float dist = GetDistanceToDoor(_player.position + Vector3.up * 1.0f);

            if (dist <= openDist)
            {
                DoorClosed = false;
                _leaveTimer = 0f;
            }
            else if (!DoorClosed && dist > closeDist)
            {
                _leaveTimer += Time.deltaTime;
                if (_leaveTimer >= closeDelayAfterLeave)
                {
                    DoorClosed = true;
                    _leaveTimer = 0f;
                }
            }

            Quaternion targetRot = DoorClosed ? _closedLocalRot : _openLocalRot;
            if (Quaternion.Angle(transform.localRotation, targetRot) > 0.1f)
            {
                float speed = Mathf.Max(3.5f, Mathf.Abs(RotationSpeed) * 3.5f);
                transform.localRotation = Quaternion.Slerp(transform.localRotation, targetRot, Time.deltaTime * speed);
            }
            else if (transform.localRotation != targetRot)
            {
                transform.localRotation = targetRot;
            }
        }

        private float GetDistanceToDoor(Vector3 point)
        {
            float best = Vector3.Distance(point, _doorwayCenterWorld);

            if (_doorCollider != null && _doorCollider.enabled)
            {
                Vector3 closest = _doorCollider.bounds.ClosestPoint(point);
                best = Mathf.Min(best, Vector3.Distance(point, closest));
            }
            else if (_doorRenderer != null)
            {
                Vector3 closest = _doorRenderer.bounds.ClosestPoint(point);
                best = Mathf.Min(best, Vector3.Distance(point, closest));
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

            GameObject armature = GameObject.Find("PlayerArmature");
            if (armature != null && armature.activeInHierarchy)
                return armature.transform;

            if (!string.IsNullOrEmpty(playerTag))
            {
                GameObject[] tagged = GameObject.FindGameObjectsWithTag(playerTag);
                Transform fallback = null;
                for (int i = 0; i < tagged.Length; i++)
                {
                    if (tagged[i] == null || !tagged[i].activeInHierarchy) continue;
                    if (!tagged[i].name.Contains("FpsController"))
                        return tagged[i].transform;
                    fallback = tagged[i].transform;
                }
                if (fallback != null) return fallback;
            }

            return null;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            float r = Mathf.Max(minOpenRadius, MaxDistance);
            Vector3 center = transform.position;
            Collider col = GetComponent<Collider>();
            if (col != null) center = col.bounds.center;
            Gizmos.DrawWireSphere(center, r);
        }
    }
}
