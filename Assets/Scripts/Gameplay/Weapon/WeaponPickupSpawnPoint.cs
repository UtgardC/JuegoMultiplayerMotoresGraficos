using System;
using System.Collections.Generic;
using Gameplay.Leaderboard;
using UnityEngine;

namespace Unity.MP_FPS
{
    /// <summary>
    /// Hybrid fixed weapon pickup placed as a regular GameObject in GameScene.
    /// The server owns gameplay state; every client keeps the manually authored
    /// visual child synchronized through the replicated pickup-state buffer.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SphereCollider))]
    public sealed class WeaponPickupSpawnPoint : MonoBehaviour
    {
        public const uint InvalidWeaponId = uint.MaxValue;

        private static readonly List<WeaponPickupSpawnPoint> s_ActiveSpawnPoints = new();
        private static readonly Dictionary<int, WeaponPickupSpawnPoint> s_PickupsById = new();

        [SerializeField]
        [Tooltip("Weapon granted by this pickup.")]
        private WeaponData m_Weapon;

        [SerializeField, Min(0f)]
        [Tooltip("Server delay before the pickup can become available again.")]
        private float m_RespawnDelaySeconds = 15f;

        [SerializeField]
        [Tooltip("Child containing the manually positioned weapon model. Only this object is hidden while unavailable.")]
        private GameObject m_VisualRoot;

        private SphereCollider m_Trigger;
        private WeaponPickupVisualPulse m_VisualPulse;
        private float m_RespawnRemainingSeconds;
        private bool m_Available = true;
        private bool m_HasPublishedState;
        [NonSerialized] private int m_AutomaticPickupId;

        public static IReadOnlyList<WeaponPickupSpawnPoint> ActiveSpawnPoints =>
            s_ActiveSpawnPoints;

        public int PickupId
        {
            get
            {
                if (m_AutomaticPickupId == 0)
                {
                    m_AutomaticPickupId = CalculateAutomaticPickupId();
                }

                return m_AutomaticPickupId;
            }
        }
        public WeaponData Weapon => m_Weapon;
        public uint WeaponId => m_Weapon != null ? m_Weapon.WeaponId : InvalidWeaponId;
        public float RespawnDelaySeconds => Mathf.Max(0f, m_RespawnDelaySeconds);
        public float RespawnRemainingSeconds => m_RespawnRemainingSeconds;
        public bool Available => m_Available;
        public bool HasPublishedState => m_HasPublishedState;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            s_ActiveSpawnPoints.Clear();
            s_PickupsById.Clear();
        }

        private void Awake()
        {
            ConfigureTrigger();
            ResetRuntimeState();
        }

        private void OnEnable()
        {
            ConfigureTrigger();
            ResetRuntimeState();
            if (!s_ActiveSpawnPoints.Contains(this))
            {
                s_ActiveSpawnPoints.Add(this);
            }

            RegisterAutomaticId();
        }

        private void OnDisable()
        {
            s_ActiveSpawnPoints.Remove(this);
            if (m_AutomaticPickupId != 0 &&
                s_PickupsById.TryGetValue(m_AutomaticPickupId, out WeaponPickupSpawnPoint registeredPickup) &&
                registeredPickup == this)
            {
                s_PickupsById.Remove(m_AutomaticPickupId);
            }
        }

        private void OnValidate()
        {
            m_RespawnDelaySeconds = Mathf.Max(0f, m_RespawnDelaySeconds);
            ConfigureTrigger();

            if (m_VisualRoot == gameObject)
            {
                Debug.LogError(
                    "[WeaponPickup] Visual Root must be a child, not the pickup root GameObject.",
                    this);
                m_VisualRoot = null;
            }
        }

        private void RegisterAutomaticId()
        {
            m_AutomaticPickupId = CalculateAutomaticPickupId();
            if (s_PickupsById.TryGetValue(
                    m_AutomaticPickupId,
                    out WeaponPickupSpawnPoint registeredPickup) &&
                registeredPickup != null &&
                registeredPickup != this)
            {
                Debug.LogError(
                    $"[WeaponPickup] Automatic ID collision ({m_AutomaticPickupId}) between " +
                    $"'{GetStableHierarchyPath(registeredPickup.transform)}' and " +
                    $"'{GetStableHierarchyPath(transform)}'. Move one pickup to a different " +
                    "hierarchy position before playing.",
                    this);
                return;
            }

            s_PickupsById[m_AutomaticPickupId] = this;
        }

        private int CalculateAutomaticPickupId()
        {
            // string.GetHashCode and GetInstanceID are intentionally avoided:
            // neither is guaranteed to match between the host and remote clients.
            // The authored scene path plus the full hierarchy/sibling path is stable
            // for every peer loading the same map.
            unchecked
            {
                uint hash = 2166136261u;
                AddToStableHash(ref hash, gameObject.scene.path);

                Transform current = transform;
                while (current != null)
                {
                    AddToStableHash(ref hash, current.name);
                    AddToStableHash(ref hash, current.GetSiblingIndex());
                    current = current.parent;
                }

                int result = (int)(hash & 0x7fffffffu);
                return result == 0 ? 1 : result;
            }
        }

        private static void AddToStableHash(ref uint hash, string value)
        {
            if (value == null)
            {
                AddToStableHash(ref hash, -1);
                return;
            }

            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
                hash = (hash ^ (byte)character) * 16777619u;
                hash = (hash ^ (byte)(character >> 8)) * 16777619u;
            }

            // Delimit strings so ["ab", "c"] cannot hash as ["a", "bc"].
            hash = (hash ^ 0xffu) * 16777619u;
        }

        private static void AddToStableHash(ref uint hash, int value)
        {
            unchecked
            {
                hash = (hash ^ (byte)value) * 16777619u;
                hash = (hash ^ (byte)(value >> 8)) * 16777619u;
                hash = (hash ^ (byte)(value >> 16)) * 16777619u;
                hash = (hash ^ (byte)(value >> 24)) * 16777619u;
            }
        }

        private static string GetStableHierarchyPath(Transform target)
        {
            if (target == null)
            {
                return "<missing>";
            }

            var segments = new List<string>();
            Transform current = target;
            while (current != null)
            {
                segments.Add($"{current.name}[{current.GetSiblingIndex()}]");
                current = current.parent;
            }

            segments.Reverse();
            return $"{target.gameObject.scene.path}:{string.Join("/", segments)}";
        }

        private void Update()
        {
            UpdateClientPresentation();
        }

        public bool ContainsWorldPoint(Vector3 worldPosition)
        {
            ConfigureTrigger();
            if (m_Trigger == null || !m_Trigger.enabled)
            {
                return false;
            }

            Vector3 localPosition = transform.InverseTransformPoint(worldPosition) - m_Trigger.center;
            return localPosition.sqrMagnitude <= m_Trigger.radius * m_Trigger.radius;
        }

        public void TickRespawn(float deltaTime)
        {
            m_RespawnRemainingSeconds = Mathf.Max(
                0f,
                m_RespawnRemainingSeconds - Mathf.Max(0f, deltaTime));
        }

        public void ConsumeFromServer()
        {
            m_Available = false;
            m_RespawnRemainingSeconds = RespawnDelaySeconds;
            m_HasPublishedState = false;
        }

        public void MakeAvailableFromServer()
        {
            m_Available = true;
            m_RespawnRemainingSeconds = 0f;
            m_HasPublishedState = false;
        }

        public void MarkStatePublished()
        {
            m_HasPublishedState = true;
        }

        private void ResetRuntimeState()
        {
            m_Available = m_Weapon != null;
            m_RespawnRemainingSeconds = 0f;
            m_HasPublishedState = false;
        }

        private void UpdateClientPresentation()
        {
            if (m_VisualRoot == null)
            {
                return;
            }

            bool shouldBeVisible = m_Available;
            LeaderboardManager leaderboard = LeaderboardManager.ClientInstance;
            if (leaderboard != null &&
                leaderboard.TryGetWeaponPickupState(
                    PickupId,
                    out LeaderboardManager.WeaponPickupStateEntry replicatedState) &&
                replicatedState.WeaponId == WeaponId)
            {
                shouldBeVisible = replicatedState.Available != 0;
            }

            if (m_VisualRoot.activeSelf != shouldBeVisible)
            {
                m_VisualRoot.SetActive(shouldBeVisible);
            }

            if (!shouldBeVisible ||
                WeaponManager.Instance == null ||
                WeaponManager.Instance.WeaponRegistry == null)
            {
                return;
            }

            if (m_VisualPulse == null)
            {
                m_VisualPulse = m_VisualRoot.GetComponent<WeaponPickupVisualPulse>();
                if (m_VisualPulse == null)
                {
                    m_VisualPulse = m_VisualRoot.AddComponent<WeaponPickupVisualPulse>();
                }
            }

            WeaponRegistry registry = WeaponManager.Instance.WeaponRegistry;
            m_VisualPulse.Configure(
                registry.ResolvedWeaponPickupPulseCyclesPerSecond,
                registry.ResolvedWeaponPickupPulseMinBrightness,
                registry.ResolvedWeaponPickupPulseMaxBrightness);
        }

        private void ConfigureTrigger()
        {
            if (m_Trigger == null)
            {
                TryGetComponent(out m_Trigger);
            }

            if (m_Trigger != null)
            {
                m_Trigger.isTrigger = true;
            }
        }

        private void OnDrawGizmosSelected()
        {
            ConfigureTrigger();
            if (m_Trigger == null)
            {
                return;
            }

            Matrix4x4 previousMatrix = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = m_Weapon == null
                ? new Color(1f, 0.2f, 0.2f, 0.25f)
                : new Color(0.2f, 0.8f, 1f, 0.25f);
            Gizmos.DrawSphere(m_Trigger.center, m_Trigger.radius);
            Gizmos.color = new Color(Gizmos.color.r, Gizmos.color.g, Gizmos.color.b, 0.9f);
            Gizmos.DrawWireSphere(m_Trigger.center, m_Trigger.radius);
            Gizmos.matrix = previousMatrix;
        }
    }
}
