using System.Collections.Generic;
using Unity.Cinemachine;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Serialization;
using static FirstPersonController;

namespace Unity.MP_FPS
{
    public partial class PlayerGhost : GhostMonoBehaviour, IUpdateClient, IUpdateServer
    {
        [field: SerializeField] public AssetReferenceGameObject ProjectilePrefabAR { get; private set; }
        [SerializeField] private Vector3 m_CameraRotation;
        [SerializeField] private GameObject m_OwnerVisuals;
        [SerializeField] private GameObject m_OtherPlayerVisuals;
        [SerializeField] private SoundDef m_SpawnSFX;
        [field: SerializeField] public Transform CameraTarget { get; private set; }
        [field: SerializeField] public Transform ReticlePoint { get; private set; }
        [field: SerializeField] public Transform ShotOrigin { get; private set; }
        [field: FormerlySerializedAs("<VisualShotOrigin>k__BackingField")] [field: SerializeField] 
        public Transform VisualShotOrigin1P { get; private set; }
        [field: SerializeField] public Transform VisualShotOrigin3P { get; private set; }

        [Header("Equipped Weapon Presentation")]
        [Tooltip("Parent for owner-only VM_Weapon prefab instances. Normally the ViewPoint transform.")]
        [SerializeField] private Transform m_FirstPersonViewModelRoot;
        [SerializeField] private Transform m_ThirdPersonWeaponSocket;
        [SerializeField] private Transform m_DefaultThirdPersonWeaponVisual;

        [Header("Manual Aiming Setup")]
        [SerializeField] private Animator m_Animator3P;
        private static readonly int AimPitchHash = Animator.StringToHash("AimPitch");
        
        public int PlayerIndex { get; private set; }
        public int InputUserId { get; set; } = -1;
        public PlayerInput ServerMovementInput { get; set; }
        public ControllerConsts ControllerConsts { get; private set; }

        #region Cached Player Components
        private FirstPersonController m_Controller;
        public FirstPersonController Controller => m_Controller;

        #endregion

        [field: SerializeField] public GameObject MainCameraPrefab { get; private set; }

        private Camera m_PlayerCamera;
        private Animator _animatorCharacter;
        private Vector3 m_ReticleVector;

        private CinemachineTargetGroup m_TargetGroup;
        private CinemachinePositionComposer m_PositionComposer;
        private CinemachineCamera m_CinemachineCamera;
        private bool m_OwnedWeaponContractLogged;
        private bool m_HasLoggedEquippedWeapon;
        private uint m_LastLoggedEquippedWeaponId;
        private readonly Dictionary<uint, WeaponViewModel> m_FirstPersonViewModels = new();
        private readonly Dictionary<uint, GameObject> m_ThirdPersonWorldModels = new();
        private WeaponViewModel m_ActiveFirstPersonViewModel;
        private GameObject m_ActiveThirdPersonWorldModel;
        private Animator m_LegacyFirstPersonAnimator;
        private Transform m_LegacyVisualShotOrigin1P;
        private Transform m_LegacyVisualShotOrigin3P;
        private RendererState[] m_LegacyFirstPersonRendererStates;
        private RendererState[] m_DefaultThirdPersonRendererStates;
        private bool m_WeaponPresentationInitialized;
        private bool m_HasPresentedWeapon;
        private uint m_LastPresentedWeaponId;

        private readonly struct RendererState
        {
            public readonly Renderer Renderer;
            public readonly bool WasEnabled;

            public RendererState(Renderer renderer)
            {
                Renderer = renderer;
                WasEnabled = renderer.enabled;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Init()
        {
            s_NextPredictionId = 1;
        }
        
        private static uint s_NextPredictionId = 1;

        public static uint GetNextPredictionID()
        {
            return s_NextPredictionId++;
        }

        public Camera GetPlayerCamera()
        {
            return m_PlayerCamera;
        }

        public CinemachineCamera GetPlayerCinemachineCamera()
        {
            return m_CinemachineCamera;
        }

        public CinemachinePositionComposer GetPositionComposer()
        {
            return m_PositionComposer;
        }

        public struct PlayerData : IComponentData
        {
            [GhostField] public FixedString128Bytes Name;
            public Entity ViewEntity;
            public Entity ControlledEntity;
        }

        [InternalBufferCapacity(8)]
        public struct OwnedWeaponState : IBufferElementData
        {
            [GhostField] public uint WeaponId;
            [GhostField] public int Slot;
            [GhostField] public int Ammo;
        }

        public struct EquippedWeaponState : IComponentData
        {
            [GhostField] public uint EquippedWeaponId;
        }

        public void Awake()
        {
            GetRequiredComponent(out m_Controller);
            m_ReticleVector = ReticlePoint.localPosition;
            m_LegacyFirstPersonAnimator = m_Controller.FirstPersonAnimator;
            m_LegacyVisualShotOrigin1P = VisualShotOrigin1P;
            m_LegacyVisualShotOrigin3P = VisualShotOrigin3P;
            m_LegacyFirstPersonRendererStates = CaptureRendererStates(m_OwnerVisuals.transform);
            m_DefaultThirdPersonRendererStates =
                CaptureRendererStates(m_DefaultThirdPersonWeaponVisual);
        }
        
        private void LateUpdate()
        {
            // This logic is for visual clients only
            if ((Role != MultiplayerRole.ClientProxy && Role != MultiplayerRole.ClientOwned) || m_Animator3P == null)
            {
                return;
            }

            var predictedPlayerGhost = ReadGhostComponentData<PredictedPlayerGhost>();
            var controllerState = predictedPlayerGhost.ControllerState;
            
            // matches vertical angle value in ClientInputReaderSystem
            float normalizedPitch = controllerState.PitchDegrees / 85f;
            
            m_Animator3P.SetFloat(AimPitchHash, normalizedPitch);
        }

        public override void OnGhostLinked()
        {
            bool isClientOwned = (Role == MultiplayerRole.ClientOwned);
            m_OwnerVisuals.SetActive(isClientOwned);
            m_OtherPlayerVisuals.SetActive(!isClientOwned);

            if (Role != MultiplayerRole.Server)
            {
                _animatorCharacter = GetComponent<Animator>();
                // spawn SFX
                if (m_SpawnSFX != null)
                {
                    GameManager.Instance.SoundSystem.CreateEmitter(m_SpawnSFX, transform.position);
                }
            }

            if (isClientOwned)
            {
                var predictedPlayer = ReadGhostComponentData<PredictedPlayerGhost>();
                PlayerIndex = predictedPlayer.InputIndex;
                // create camera
                CreateClientCamera();

                // Add AudioListener to client position and ensure all other AudioListeners are disabled
                var audioListeners = Resources.FindObjectsOfTypeAll<AudioListener>();
                foreach (var a in audioListeners)
                {
                    a.enabled = false;
                }
                m_OwnerVisuals.AddComponent<AudioListener>();
                
                // Attach the listener to the player model rather than the camera
                GameManager.Instance.SoundSystem.SetListenerTransform(m_OwnerVisuals.transform);    
            }
            else if (Role == MultiplayerRole.ClientProxy)
            {
                // no physics required
                Controller.CharacterController.enabled = false;
            }

            gameObject.layer = (Role == MultiplayerRole.Server)
                ? (int)LayerIndex.ServerPlayer
                : (int)LayerIndex.ClientPlayer;

            // Server and client prediction GameObjects coexist in the same Unity physics scene.
            // They represent different simulations and must not physically block each other.
            int oppositeSimulationLayer = Role == MultiplayerRole.Server
                ? (int)LayerIndex.ClientPlayer
                : (int)LayerIndex.ServerPlayer;
            LayerMask excludedLayers = Controller.CharacterController.excludeLayers;
            excludedLayers |= 1 << oppositeSimulationLayer;
            Controller.SetExcludeLayers(excludedLayers);

            PlayerGhostManager.TryGetInstanceByRole(Role, out var playerManager);
            playerManager.Register(this);
        }

        public override void OnGhostPreDestroy()
        {
            ResetWeaponPresentation();

            if (PlayerGhostManager.TryGetInstanceByRole(Role, out var playerManager))
            {
                playerManager.Unregister(this);
            }
        }

        void AttachPlayerViewCamera()
        {
            var playerCamera = GameObject.FindFirstObjectByType<Camera>();
            if (playerCamera != null)
            {
                playerCamera.transform.parent = transform.Find("ViewPoint");
                playerCamera.transform.localPosition = Vector3.zero;
                playerCamera.transform.localRotation = Quaternion.identity;
            }
        }

        private void CreateClientCamera()
        {
            //Disable current camera
            var existingCamera = FindFirstObjectByType<Camera>();
            if (existingCamera != null)
            {
                existingCamera.enabled = false;
            }

            // spawn the camera
            var mainCameraInstance = Instantiate(MainCameraPrefab, CameraTarget.transform);
            mainCameraInstance.transform.localPosition = Vector3.zero;
            mainCameraInstance.name = $"MainCamera_{PlayerIndex}";

            m_PlayerCamera = mainCameraInstance.GetComponent<Camera>();

            var audioListener = mainCameraInstance.GetComponent<AudioListener>();
            if (audioListener != null)
            {
                GameManager.Instance.SoundSystem.SetListenerTransform(audioListener.transform);
            }

            Utils.SetCursorVisible(false);
        }

        public void UpdateServer(float deltaTime)
        {
            // Server does not need to do anything for now regarding PlayerGhost
        }

        public void UpdateClient(float deltaTime)
        {
            LogOwnedWeaponContractOnce();
            LogEquippedWeaponChange();
            UpdateEquippedWeaponPresentation();

            var predictedPlayerGhost = ReadGhostComponentData<PredictedPlayerGhost>();
            var controllerState = predictedPlayerGhost.ControllerState;
            if (Role == MultiplayerRole.ClientOwned)
            {
                CameraTarget.transform.rotation = Quaternion.Euler(controllerState.PitchDegrees,
                    Camera.main.transform.rotation.eulerAngles.y,
                    Camera.main.transform.rotation.eulerAngles.z);
            }

            var rot = Quaternion.Euler(controllerState.PitchDegrees, 0.0f, 0.0f);
            ReticlePoint.localPosition = rot * m_ReticleVector;

            //TODO: The following is a temporary fix for animation root moves (Robot Jump for example)
            m_OtherPlayerVisuals.transform.localPosition = Vector3.zero;
            m_OtherPlayerVisuals.transform.localRotation = Quaternion.identity;
        }

        private void LogOwnedWeaponContractOnce()
        {
            if (m_OwnedWeaponContractLogged || Role != MultiplayerRole.ClientOwned)
            {
                return;
            }

            DynamicBuffer<OwnedWeaponState> ownedWeapons =
                GetGhostDynamicBuffer<OwnedWeaponState>();
            if (ownedWeapons.Length == 0 ||
                !TryReadGhostComponentData(out EquippedWeaponState equippedWeapon))
            {
                return;
            }

            OwnedWeaponState equippedEntry = default;
            bool foundEquippedEntry = false;
            for (int i = 0; i < ownedWeapons.Length; i++)
            {
                if (ownedWeapons[i].WeaponId != equippedWeapon.EquippedWeaponId)
                {
                    continue;
                }

                equippedEntry = ownedWeapons[i];
                foundEquippedEntry = true;
                break;
            }

            if (!foundEquippedEntry)
            {
                return;
            }

            m_OwnedWeaponContractLogged = true;
            m_HasLoggedEquippedWeapon = true;
            m_LastLoggedEquippedWeaponId = equippedEntry.WeaponId;
            Debug.Log(
                $"[Client][OwnedWeapons] count={ownedWeapons.Length}, " +
                $"equipped={equippedEntry.WeaponId}, slot={equippedEntry.Slot}, " +
                $"ammo={equippedEntry.Ammo}.");
        }

        private void LogEquippedWeaponChange()
        {
            if (Role != MultiplayerRole.ClientOwned ||
                !TryReadGhostComponentData(out EquippedWeaponState equippedWeapon))
            {
                return;
            }

            if (!m_HasLoggedEquippedWeapon)
            {
                m_HasLoggedEquippedWeapon = true;
                m_LastLoggedEquippedWeaponId = equippedWeapon.EquippedWeaponId;
                return;
            }

            if (m_LastLoggedEquippedWeaponId == equippedWeapon.EquippedWeaponId)
            {
                return;
            }

            DynamicBuffer<OwnedWeaponState> ownedWeapons =
                GetGhostDynamicBuffer<OwnedWeaponState>();
            for (int i = 0; i < ownedWeapons.Length; i++)
            {
                OwnedWeaponState entry = ownedWeapons[i];
                if (entry.WeaponId != equippedWeapon.EquippedWeaponId)
                {
                    continue;
                }

                m_LastLoggedEquippedWeaponId = entry.WeaponId;
                Debug.Log(
                    $"[Client][WeaponSlotEquip] equipped={entry.WeaponId}, " +
                    $"slot={entry.Slot}, ammo={entry.Ammo}.");
                return;
            }
        }

        private void UpdateEquippedWeaponPresentation()
        {
            if ((Role != MultiplayerRole.ClientOwned && Role != MultiplayerRole.ClientProxy) ||
                !TryReadGhostComponentData(out EquippedWeaponState equippedWeapon))
            {
                return;
            }

            if (m_HasPresentedWeapon &&
                m_LastPresentedWeaponId == equippedWeapon.EquippedWeaponId)
            {
                return;
            }

            WeaponManager weaponManager = WeaponManager.Instance;
            if (weaponManager == null || weaponManager.WeaponRegistry == null ||
                !weaponManager.WeaponRegistry.TryGetWeaponData(
                    equippedWeapon.EquippedWeaponId,
                    out WeaponData weaponData))
            {
                return;
            }

            if (!TryInitializeWeaponPresentation())
            {
                return;
            }

            if (Role == MultiplayerRole.ClientOwned)
            {
                bool created = PresentFirstPersonWeapon(weaponData);

                string viewModelName = m_ActiveFirstPersonViewModel != null
                    ? m_ActiveFirstPersonViewModel.name
                    : "legacy-rifle fallback";
                string cacheResult = m_ActiveFirstPersonViewModel == null
                    ? "fallback"
                    : created ? "created" : "reused";
                string fireSound = weaponData.WeaponFireSfx != null
                    ? weaponData.WeaponFireSfx.name
                    : "none";

                Debug.Log(
                    $"[Client][WeaponPresentation] equipped={weaponData.WeaponId}, " +
                    $"slot={weaponData.Slot}, viewModel={viewModelName}, " +
                    $"cache={cacheResult}, reticle={weaponData.ReticleType}, " +
                    $"fireSfx={fireSound}.");
            }
            else
            {
                PresentThirdPersonWeapon(weaponData);
            }

            m_HasPresentedWeapon = true;
            m_LastPresentedWeaponId = equippedWeapon.EquippedWeaponId;
        }

        private bool TryInitializeWeaponPresentation()
        {
            if (m_WeaponPresentationInitialized)
            {
                return true;
            }

            if (m_FirstPersonViewModelRoot == null && m_OwnerVisuals != null)
            {
                m_FirstPersonViewModelRoot = m_OwnerVisuals.transform.parent;
            }

            if (m_DefaultThirdPersonWeaponVisual == null)
            {
                m_DefaultThirdPersonWeaponVisual =
                    FindDescendantByName(m_OtherPlayerVisuals.transform, "Pfb_assaultRifle");
            }

            if (m_ThirdPersonWeaponSocket == null && m_DefaultThirdPersonWeaponVisual != null)
            {
                m_ThirdPersonWeaponSocket = m_DefaultThirdPersonWeaponVisual.parent;
            }

            if (m_LegacyFirstPersonRendererStates == null && m_OwnerVisuals != null)
            {
                m_LegacyFirstPersonRendererStates =
                    CaptureRendererStates(m_OwnerVisuals.transform);
            }

            if (m_DefaultThirdPersonRendererStates == null)
            {
                m_DefaultThirdPersonRendererStates =
                    CaptureRendererStates(m_DefaultThirdPersonWeaponVisual);
            }

            bool hasRequiredReferences = Role == MultiplayerRole.ClientOwned
                ? m_FirstPersonViewModelRoot != null && m_OwnerVisuals != null
                : m_ThirdPersonWeaponSocket != null && m_DefaultThirdPersonWeaponVisual != null;

            if (!hasRequiredReferences)
            {
                Debug.LogError(
                    $"[Client][WeaponPresentation] Missing {(Role == MultiplayerRole.ClientOwned ? "first-person viewmodel root" : "third-person weapon socket/default visual")}.",
                    this);
                return false;
            }

            m_WeaponPresentationInitialized = true;
            return true;
        }

        private bool PresentFirstPersonWeapon(WeaponData weaponData)
        {
            if (m_ActiveFirstPersonViewModel != null)
            {
                m_ActiveFirstPersonViewModel.gameObject.SetActive(false);
                m_ActiveFirstPersonViewModel = null;
            }

            WeaponViewModel viewModelPrefab = weaponData.FirstPersonViewModelPrefab;
            if (viewModelPrefab == null)
            {
                RestoreLegacyFirstPersonPresentation();
                return false;
            }

            bool created = false;
            if (!m_FirstPersonViewModels.TryGetValue(weaponData.WeaponId, out WeaponViewModel viewModel) ||
                viewModel == null)
            {
                viewModel = Instantiate(viewModelPrefab, m_FirstPersonViewModelRoot, false);
                viewModel.name = $"VM_{weaponData.WeaponName}";

                if (!viewModel.TryValidateContract(out string validationError))
                {
                    Debug.LogError(
                        $"[Client][WeaponPresentation] {viewModelPrefab.name} is invalid: " +
                        validationError,
                        viewModelPrefab);
                    viewModel.gameObject.SetActive(false);
                    Destroy(viewModel.gameObject);
                    RestoreLegacyFirstPersonPresentation();
                    return false;
                }

                SetLayerRecursively(viewModel.transform, (int)LayerIndex.FirstPersonOverlay);
                DisableShadows(viewModel.transform);
                viewModel.gameObject.SetActive(false);
                m_FirstPersonViewModels[weaponData.WeaponId] = viewModel;
                created = true;
            }

            SetRendererStatesVisible(m_LegacyFirstPersonRendererStates, false);
            viewModel.gameObject.SetActive(true);
            m_ActiveFirstPersonViewModel = viewModel;
            Controller.SetFirstPersonAnimator(viewModel.Animator);
            VisualShotOrigin1P = viewModel.MuzzlePoint;
            viewModel.PlayEquip();
            return created;
        }

        private void RestoreLegacyFirstPersonPresentation()
        {
            SetRendererStatesVisible(m_LegacyFirstPersonRendererStates, true);
            Controller.SetFirstPersonAnimator(m_LegacyFirstPersonAnimator);
            VisualShotOrigin1P = m_LegacyVisualShotOrigin1P;
        }

        private void PresentThirdPersonWeapon(WeaponData weaponData)
        {
            if (m_ActiveThirdPersonWorldModel != null)
            {
                m_ActiveThirdPersonWorldModel.SetActive(false);
                m_ActiveThirdPersonWorldModel = null;
            }

            GameObject worldModelPrefab = weaponData.ThirdPersonWorldModelPrefab;
            if (worldModelPrefab == null)
            {
                SetRendererStatesVisible(m_DefaultThirdPersonRendererStates, true);
                VisualShotOrigin3P = m_LegacyVisualShotOrigin3P;
                return;
            }

            if (!m_ThirdPersonWorldModels.TryGetValue(
                    weaponData.WeaponId,
                    out GameObject worldModel) ||
                worldModel == null)
            {
                worldModel = Instantiate(worldModelPrefab, m_ThirdPersonWeaponSocket, false);
                worldModel.name = $"WM_{weaponData.WeaponName}";
                SetLayerRecursively(
                    worldModel.transform,
                    m_DefaultThirdPersonWeaponVisual.gameObject.layer);
                worldModel.SetActive(false);
                m_ThirdPersonWorldModels[weaponData.WeaponId] = worldModel;
            }

            SetRendererStatesVisible(m_DefaultThirdPersonRendererStates, false);
            worldModel.SetActive(true);
            m_ActiveThirdPersonWorldModel = worldModel;
            VisualShotOrigin3P =
                FindDescendantByName(worldModel.transform, "MuzzlePoint") ??
                m_LegacyVisualShotOrigin3P;
        }

        private static Transform FindDescendantByName(Transform root, string descendantName)
        {
            if (root == null)
            {
                return null;
            }

            if (root.name == descendantName)
            {
                return root;
            }

            for (int childIndex = 0; childIndex < root.childCount; childIndex++)
            {
                Transform match = FindDescendantByName(root.GetChild(childIndex), descendantName);
                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }

        private static RendererState[] CaptureRendererStates(Transform visualRoot)
        {
            if (visualRoot == null)
            {
                return null;
            }

            Renderer[] renderers = visualRoot.GetComponentsInChildren<Renderer>(true);
            var states = new RendererState[renderers.Length];
            for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
            {
                states[rendererIndex] = new RendererState(renderers[rendererIndex]);
            }

            return states;
        }

        private static void SetRendererStatesVisible(RendererState[] states, bool visible)
        {
            if (states == null)
            {
                return;
            }

            for (int stateIndex = 0; stateIndex < states.Length; stateIndex++)
            {
                RendererState state = states[stateIndex];
                if (state.Renderer != null)
                {
                    state.Renderer.enabled = visible && state.WasEnabled;
                }
            }
        }

        private static void DisableShadows(Transform visualRoot)
        {
            if (visualRoot == null)
            {
                return;
            }

            Renderer[] renderers = visualRoot.GetComponentsInChildren<Renderer>(true);
            for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
            {
                renderers[rendererIndex].shadowCastingMode =
                    UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (int childIndex = 0; childIndex < root.childCount; childIndex++)
            {
                SetLayerRecursively(root.GetChild(childIndex), layer);
            }
        }

        private void ResetWeaponPresentation()
        {
            foreach (WeaponViewModel viewModel in m_FirstPersonViewModels.Values)
            {
                if (viewModel != null)
                {
                    viewModel.gameObject.SetActive(false);
                    Destroy(viewModel.gameObject);
                }
            }

            foreach (GameObject worldModel in m_ThirdPersonWorldModels.Values)
            {
                if (worldModel != null)
                {
                    worldModel.SetActive(false);
                    Destroy(worldModel);
                }
            }

            m_FirstPersonViewModels.Clear();
            m_ThirdPersonWorldModels.Clear();
            m_ActiveFirstPersonViewModel = null;
            m_ActiveThirdPersonWorldModel = null;
            RestoreLegacyFirstPersonPresentation();
            SetRendererStatesVisible(m_DefaultThirdPersonRendererStates, true);
            VisualShotOrigin3P = m_LegacyVisualShotOrigin3P;
            m_WeaponPresentationInitialized = false;
            m_HasPresentedWeapon = false;
        }

        public bool SetPlayerPositionFromRPC(float3 rpcPosition, float positionErrorSq)
        {
            var predictedPlayerGhost = ReadGhostComponentData<PredictedPlayerGhost>();
            var controllerState = predictedPlayerGhost.ControllerState;

            float positionError = math.distancesq(controllerState.CurrentPosition, rpcPosition);

            //allow the current player position to be altered by the client but only within a certain tolerance
            //(this is to avoid sliding during some position locked animations caused by the player predicting ahead of the server)
            if (positionError <= (positionErrorSq))
            {
                controllerState.CurrentPosition = rpcPosition;
                predictedPlayerGhost.ControllerState = controllerState;
                WriteGhostComponentData(predictedPlayerGhost);

                return true;
            }

            return false;
        }
    }
}
