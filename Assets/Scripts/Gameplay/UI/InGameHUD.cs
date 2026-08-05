using UnityEngine;
using UnityEngine.UIElements;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine.InputSystem.Users;
using Gameplay.Leaderboard;

namespace Unity.MP_FPS
{
    [RequireComponent(typeof(UIDocument))]
    public class InGameHUD : MonoBehaviour
    {
        private sealed class WeaponSlotHudEntry
        {
            public uint WeaponId;
            public bool HasDefinition;
            public int Slot;
            public VisualElement Frame;
            public VisualElement Icon;
            public Label Number;
        }

        [Header("Reticle Configuration")] [SerializeField]
        private float reticleBaseSize = 80f;

        // UI Element references
        private VisualElement m_RootElement;
        private ProgressBar m_HealthBar;
        private VisualElement m_PlayerHealthBarFill;
        private VisualElement m_AmmoContainer;
        private VisualElement m_AmmoDigitsContainer;
        private readonly List<Label> m_AmmoDigitLabels = new();
        private VisualElement m_Reticle;
        private VisualElement m_WeaponInfoContainer;
        private VisualElement m_HealthInfoContainer;
        private VisualElement m_ReticleContainer;
        private Label m_MatchTimerLabel;
        private Label m_MatchPointsLabel;
        private Label m_MatchTopLabel;
        private VisualElement m_MatchInfoContainer;
        private VisualElement m_MatchResultOverlay;
        private Label m_MatchResultLabel;
        private Label m_MatchResultPointsLabel;
        private VisualElement m_WeaponSlotBar;
        private readonly List<WeaponSlotHudEntry> m_WeaponSlotEntries = new();
        private WeaponRegistry m_WeaponSlotRegistry;
        private float m_WeaponSlotLayoutPadding = -1f;
        private int m_LocalNetworkId = -1;
        private UIDocument m_UiDocument;
        private float m_DefaultSortingOrder;
        private bool m_MatchResultShown;
        private bool m_GameplayInputPaused;
        private bool m_PlayerInputWasEnabled;
        private bool m_FpsInputWasEnabled;
        private InputSystem_Actions m_PausedControls;

        // UI-side timer to ensure shot feedback is visible for a minimum duration.
        private float m_shotFeedbackTimer = 0f;

        // The reticle will stay white for at least 100ms after a shot.
        private const float k_ShotFeedbackDuration = 0.1f;
        private const int k_WeaponSlotCount = 5;
        private const float k_WeaponSlotIconHeight = 52f;
        private static readonly Color k_HealthBarColor = new Color(0.29f, 0.83f, 0.43f, 0.75f);
        private const string k_CrossReticleClass = "kits-reticle-cross";
        private const string k_TCrossReticleClass = "kits-reticle-tcross";
        private const string k_CircularCrossClass = "kits-reticle-circularcross";
        private const string k_OpenCircularReticleClass = "kits-reticle-opencircular";

        // ECS query fields
        private World m_ClientWorld;
        private EntityManager m_EntityManager;
        private EntityQuery m_LocalPlayerQuery;
        private EntityQuery m_LocalNetworkIdQuery;

        void OnEnable()
        {
            m_UiDocument = GetComponent<UIDocument>();
            m_DefaultSortingOrder = m_UiDocument.sortingOrder;
            m_RootElement = m_UiDocument.rootVisualElement;

            // Find the UI elements by name
            m_HealthBar = m_RootElement.Q<ProgressBar>("player-health-bar");
            if (m_HealthBar != null)
            {
                m_PlayerHealthBarFill = m_HealthBar.Q<VisualElement>(null, "unity-progress-bar__progress");
            }

            m_AmmoContainer = m_RootElement.Q<VisualElement>("ammo-container");
            m_AmmoDigitsContainer = m_RootElement.Q<VisualElement>("ammo-digits-container");
            if (m_AmmoDigitsContainer != null)
            {
                m_AmmoDigitsContainer.Clear();
                m_AmmoDigitLabels.Clear();
                UpdateAmmoCounter(0);
            }
            m_Reticle = m_RootElement.Q<VisualElement>("player-reticle");
            m_WeaponInfoContainer = m_RootElement.Q<VisualElement>("weapon-info-container");
            m_HealthInfoContainer = m_RootElement.Q<VisualElement>("health-info-container");
            m_ReticleContainer = m_RootElement.Q<VisualElement>("reticle-container");
            m_MatchTimerLabel = m_RootElement.Q<Label>("match-timer-label");
            m_MatchPointsLabel = m_RootElement.Q<Label>("match-points-label");
            m_MatchTopLabel = m_RootElement.Q<Label>("match-top-label");
            m_MatchInfoContainer = m_RootElement.Q<VisualElement>("match-info-container");
            m_MatchResultOverlay = m_RootElement.Q<VisualElement>("match-result-overlay");
            m_MatchResultLabel = m_RootElement.Q<Label>("match-result-label");
            m_MatchResultPointsLabel = m_RootElement.Q<Label>("match-result-points-label");
            m_WeaponSlotBar = m_RootElement.Q<VisualElement>("weapon-slot-bar");
            m_WeaponSlotRegistry = null;
            m_WeaponSlotLayoutPadding = -1f;
            m_WeaponSlotEntries.Clear();

            if (m_MatchResultOverlay != null)
            {
                m_MatchResultOverlay.style.display = DisplayStyle.None;
            }
        }

        private void OnDisable()
        {
            ResetMatchResultPresentation();
        }

        private void InitializeEcs()
        {
            // Find the active client world
            foreach (var world in World.All)
            {
                if (world.IsClient())
                {
                    m_ClientWorld = world;
                    m_EntityManager = world.EntityManager;
                    break;
                }
            }

            if (m_EntityManager != null)
            {
                // This query finds the single entity that is both a predicted player ghost
                // and is owned by the local client.
                m_LocalPlayerQuery = m_EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<PredictedPlayerGhost>(),
                    ComponentType.ReadOnly<GhostOwnerIsLocal>(),
                    ComponentType.ReadOnly<GhostOwner>(),
                    ComponentType.ReadOnly<PlayerGhost.OwnedWeaponState>()
                );
                m_LocalNetworkIdQuery = m_EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<NetworkId>()
                );

                m_LocalNetworkId = -1;
            }
        }

        void LateUpdate()
        {
            // Toggle HUD visibility based on the overall game state
            bool isInGame = GameSettings.Instance.GameState == GlobalGameState.InGame;
            if (m_RootElement.style.display != (isInGame ? DisplayStyle.Flex : DisplayStyle.None))
            {
                m_RootElement.style.display = isInGame ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (!isInGame)
            {
                ResetMatchResultPresentation();
                return;
            }

            // If the world was destroyed (e.g., returned to main menu), try to re-initialize
            if (m_ClientWorld == null || !m_ClientWorld.IsCreated)
            {
                InitializeEcs();
            }

            EnsureWeaponSlotBarLayout();

            PredictedPlayerGhost playerData = default;
            bool hasLocalPlayer = m_EntityManager != null &&
                                  m_LocalPlayerQuery.TryGetSingleton(out playerData);
            Entity localPlayerEntity = Entity.Null;
            if (hasLocalPlayer)
            {
                NativeArray<Entity> localPlayerEntities =
                    m_LocalPlayerQuery.ToEntityArray(Allocator.Temp);
                if (localPlayerEntities.Length > 0)
                {
                    localPlayerEntity = localPlayerEntities[0];
                }
                localPlayerEntities.Dispose();
            }

            if (m_EntityManager != null &&
                m_LocalNetworkIdQuery.TryGetSingleton(out NetworkId localNetworkId))
            {
                m_LocalNetworkId = localNetworkId.Value;
            }
            else if (hasLocalPlayer && m_LocalPlayerQuery.TryGetSingleton(out GhostOwner ghostOwner))
            {
                m_LocalNetworkId = ghostOwner.NetworkId;
            }

            bool matchFinished = UpdateMatchHud();
            SetCombatHudVisible(hasLocalPlayer && !matchFinished);
            SetWeaponSlotBarVisible(!matchFinished);
            UpdateWeaponSlotBar(
                localPlayerEntity,
                hasLocalPlayer ? playerData.EquippedWeaponID : uint.MaxValue);

            // Keep the match clock and score visible while the character is waiting
            // to respawn, but do not show stale health, ammo or reticle values.
            if (matchFinished || !hasLocalPlayer)
            {
                return;
            }

            // Update Health Bar
            if (m_HealthBar != null)
            {
                m_HealthBar.highValue = playerData.MaxHealth > 0 ? playerData.MaxHealth : 100;
                m_HealthBar.value = playerData.CurrentHealth;

                float healthPercent = playerData.CurrentHealth / 100f;
                Color healthColor = Color.Lerp(Color.red, k_HealthBarColor, healthPercent);

                // Apply the calculated color to the fill element's background
                m_PlayerHealthBarFill.style.backgroundColor = healthColor;
            }

            // Update Ammo Label
            if (m_AmmoDigitsContainer != null)
            {
                UpdateAmmoCounter(playerData.CurrentAmmo);
                UpdateAmmoCounterVisual();
            }

            // Update Reticle
            UpdateReticleVisual(playerData);
        }

        private bool UpdateMatchHud()
        {
            if (m_ClientWorld == null ||
                !LeaderboardManager.TryGetInstanceFromWorld(m_ClientWorld, out var leaderboard))
            {
                if (m_MatchTimerLabel != null) m_MatchTimerLabel.text = "--:--";
                if (m_MatchPointsLabel != null) m_MatchPointsLabel.text = "POINTS: 0";
                if (m_MatchTopLabel != null) m_MatchTopLabel.text = "TOP: 0";
                return false;
            }

            if (m_MatchResultShown)
            {
                if (leaderboard.IsMatchFinished)
                {
                    return true;
                }

                ResetMatchResultPresentation();
            }

            int totalSeconds = Mathf.CeilToInt(leaderboard.GetDisplayedRemainingTime());
            totalSeconds = Mathf.Max(0, totalSeconds);

            if (m_MatchTimerLabel != null)
            {
                m_MatchTimerLabel.text = $"{totalSeconds / 60:00}:{totalSeconds % 60:00}";
            }

            leaderboard.TryGetPointsSummary(m_LocalNetworkId, out int localPoints, out int topPoints);
            if (m_MatchPointsLabel != null) m_MatchPointsLabel.text = $"POINTS: {localPoints}";
            if (m_MatchTopLabel != null) m_MatchTopLabel.text = $"TOP: {topPoints}";

            if (leaderboard.TryGetLocalMatchResult(
                    m_LocalNetworkId,
                    out int points,
                    out LeaderboardManager.MatchOutcome outcome))
            {
                ShowMatchResult(points, outcome);
                return true;
            }

            return false;
        }

        private void ShowMatchResult(int points, LeaderboardManager.MatchOutcome outcome)
        {
            if (m_MatchResultShown)
            {
                return;
            }

            m_MatchResultShown = true;

            if (m_MatchResultLabel != null)
            {
                switch (outcome)
                {
                    case LeaderboardManager.MatchOutcome.Victory:
                        m_MatchResultLabel.text = "VICTORIA";
                        m_MatchResultLabel.style.color = new Color(0.25f, 1f, 0.35f);
                        break;
                    case LeaderboardManager.MatchOutcome.Draw:
                        m_MatchResultLabel.text = "EMPATE";
                        m_MatchResultLabel.style.color = new Color(1f, 0.78f, 0.2f);
                        break;
                    default:
                        m_MatchResultLabel.text = "DERROTA";
                        m_MatchResultLabel.style.color = new Color(1f, 0.25f, 0.2f);
                        break;
                }
            }

            if (m_MatchResultPointsLabel != null)
            {
                m_MatchResultPointsLabel.text = $"PUNTOS: {points}";
            }

            if (m_MatchInfoContainer != null)
            {
                m_MatchInfoContainer.style.display = DisplayStyle.None;
            }

            if (m_MatchResultOverlay != null)
            {
                m_MatchResultOverlay.style.display = DisplayStyle.Flex;
            }

            // Keep the result above respawn and leaderboard documents.
            if (m_UiDocument != null)
            {
                m_UiDocument.sortingOrder = 2000f;
            }

            PauseGameplayInput();
        }

        private void PauseGameplayInput()
        {
            if (m_GameplayInputPaused || InputUser.all.Count == 0)
            {
                return;
            }

            InputUser user = InputSystemManager.GetFirstInputUser();
            if (!user.valid || user.actions is not InputSystem_Actions controls)
            {
                return;
            }

            m_PausedControls = controls;
            m_PlayerInputWasEnabled = controls.Player.enabled;
            m_FpsInputWasEnabled = controls.FPS.enabled;

            controls.Player.Disable();
            controls.FPS.Disable();
            m_GameplayInputPaused = true;
        }

        private void ResetMatchResultPresentation()
        {
            if (!m_MatchResultShown && !m_GameplayInputPaused)
            {
                return;
            }

            if (m_MatchResultOverlay != null)
            {
                m_MatchResultOverlay.style.display = DisplayStyle.None;
            }

            if (m_MatchInfoContainer != null)
            {
                m_MatchInfoContainer.style.display = DisplayStyle.Flex;
            }

            if (m_UiDocument != null)
            {
                m_UiDocument.sortingOrder = m_DefaultSortingOrder;
            }

            if (m_PausedControls != null)
            {
                if (m_PlayerInputWasEnabled)
                {
                    m_PausedControls.Player.Enable();
                }

                if (m_FpsInputWasEnabled)
                {
                    m_PausedControls.FPS.Enable();
                }
            }

            m_PausedControls = null;
            m_PlayerInputWasEnabled = false;
            m_FpsInputWasEnabled = false;
            m_GameplayInputPaused = false;
            m_MatchResultShown = false;
        }

        private void SetCombatHudVisible(bool visible)
        {
            DisplayStyle display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (m_WeaponInfoContainer != null) m_WeaponInfoContainer.style.display = display;
            if (m_HealthInfoContainer != null) m_HealthInfoContainer.style.display = display;
            if (m_ReticleContainer != null) m_ReticleContainer.style.display = display;
        }

        private void SetWeaponSlotBarVisible(bool visible)
        {
            if (m_WeaponSlotBar != null)
            {
                m_WeaponSlotBar.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void UpdateAmmoCounterVisual()
        {
            if (m_AmmoContainer == null ||
                m_AmmoDigitsContainer == null ||
                WeaponManager.Instance == null ||
                WeaponManager.Instance.WeaponRegistry == null)
            {
                return;
            }

            WeaponRegistry registry = WeaponManager.Instance.WeaponRegistry;
            Color availableColor = registry.AvailableWeaponSlotColor;
            m_AmmoContainer.style.opacity = registry.ResolvedAvailableWeaponSlotOpacity;
            m_AmmoContainer.style.borderLeftColor = availableColor;
            m_AmmoContainer.style.borderRightColor = availableColor;
            m_AmmoContainer.style.borderTopColor = availableColor;
            m_AmmoContainer.style.borderBottomColor = availableColor;
            for (int i = 0; i < m_AmmoDigitLabels.Count; i++)
            {
                m_AmmoDigitLabels[i].style.color = availableColor;
            }
        }

        private void UpdateAmmoCounter(int ammo)
        {
            if (m_AmmoDigitsContainer == null)
            {
                return;
            }

            string displayedAmmo = Mathf.Max(0, ammo).ToString("D3");
            while (m_AmmoDigitLabels.Count < displayedAmmo.Length)
            {
                var digit = new Label
                {
                    pickingMode = PickingMode.Ignore
                };
                digit.AddToClassList("ammo-digit");
                m_AmmoDigitsContainer.Add(digit);
                m_AmmoDigitLabels.Add(digit);
            }

            while (m_AmmoDigitLabels.Count > displayedAmmo.Length)
            {
                int lastIndex = m_AmmoDigitLabels.Count - 1;
                m_AmmoDigitLabels[lastIndex].RemoveFromHierarchy();
                m_AmmoDigitLabels.RemoveAt(lastIndex);
            }

            for (int i = 0; i < displayedAmmo.Length; i++)
            {
                m_AmmoDigitLabels[i].text = displayedAmmo[i].ToString();
            }
        }

        private void EnsureWeaponSlotBarLayout()
        {
            if (m_WeaponSlotBar == null ||
                WeaponManager.Instance == null ||
                WeaponManager.Instance.WeaponRegistry == null)
            {
                return;
            }

            WeaponRegistry registry = WeaponManager.Instance.WeaponRegistry;
            float horizontalPadding = registry.ResolvedWeaponSlotHorizontalPadding;
            if (m_WeaponSlotRegistry == registry &&
                Mathf.Approximately(m_WeaponSlotLayoutPadding, horizontalPadding) &&
                m_WeaponSlotEntries.Count == k_WeaponSlotCount)
            {
                return;
            }

            m_WeaponSlotBar.Clear();
            m_WeaponSlotEntries.Clear();
            m_WeaponSlotRegistry = registry;
            m_WeaponSlotLayoutPadding = horizontalPadding;

            for (int slot = 1; slot <= k_WeaponSlotCount; slot++)
            {
                bool hasDefinition = registry.TryGetWeaponDataBySlot(slot, out WeaponData weaponData);

                var frame = new VisualElement
                {
                    name = $"weapon-slot-{slot}",
                    pickingMode = PickingMode.Ignore,
                    tooltip = hasDefinition ? weaponData.WeaponName : $"Slot {slot:D2}"
                };
                frame.AddToClassList("weapon-slot-frame");
                frame.AddToClassList("weapon-slot-unowned");
                frame.style.paddingLeft = horizontalPadding;
                frame.style.paddingRight = horizontalPadding;

                var icon = new VisualElement
                {
                    name = $"weapon-slot-{slot}-icon",
                    pickingMode = PickingMode.Ignore
                };
                icon.AddToClassList("weapon-slot-icon");
                float iconWidth = k_WeaponSlotIconHeight;
                if (hasDefinition && weaponData.HudIcon != null)
                {
                    Rect spriteRect = weaponData.HudIcon.rect;
                    if (spriteRect.height > 0f)
                    {
                        iconWidth = k_WeaponSlotIconHeight * spriteRect.width / spriteRect.height;
                    }

                    icon.style.backgroundImage =
                        new StyleBackground(Background.FromSprite(weaponData.HudIcon));
                }
                icon.style.width = iconWidth;
                icon.style.height = k_WeaponSlotIconHeight;
                icon.style.marginRight = horizontalPadding;

                var number = new Label(slot.ToString("D2"))
                {
                    name = $"weapon-slot-{slot}-number",
                    pickingMode = PickingMode.Ignore
                };
                number.AddToClassList("weapon-slot-number");

                frame.Add(icon);
                frame.Add(number);
                m_WeaponSlotBar.Add(frame);
                m_WeaponSlotEntries.Add(new WeaponSlotHudEntry
                {
                    WeaponId = hasDefinition ? weaponData.WeaponId : uint.MaxValue,
                    HasDefinition = hasDefinition,
                    Slot = slot,
                    Frame = frame,
                    Icon = icon,
                    Number = number
                });
            }
        }

        private void UpdateWeaponSlotBar(Entity localPlayerEntity, uint equippedWeaponId)
        {
            bool hasOwnedWeaponBuffer =
                localPlayerEntity != Entity.Null &&
                m_EntityManager != null &&
                m_EntityManager.Exists(localPlayerEntity);
            DynamicBuffer<PlayerGhost.OwnedWeaponState> ownedWeapons = default;
            if (hasOwnedWeaponBuffer)
            {
                ownedWeapons =
                    m_EntityManager.GetBuffer<PlayerGhost.OwnedWeaponState>(localPlayerEntity, true);
            }

            for (int entryIndex = 0; entryIndex < m_WeaponSlotEntries.Count; entryIndex++)
            {
                WeaponSlotHudEntry entry = m_WeaponSlotEntries[entryIndex];
                bool isOwned = false;
                if (hasOwnedWeaponBuffer && entry.HasDefinition)
                {
                    for (int ownedIndex = 0; ownedIndex < ownedWeapons.Length; ownedIndex++)
                    {
                        if (ownedWeapons[ownedIndex].WeaponId == entry.WeaponId)
                        {
                            isOwned = true;
                            break;
                        }
                    }
                }

                bool isEquipped =
                    isOwned && entry.HasDefinition && entry.WeaponId == equippedWeaponId;
                entry.Frame.EnableInClassList("weapon-slot-unowned", !isOwned);
                entry.Frame.EnableInClassList("weapon-slot-owned", isOwned);
                entry.Frame.EnableInClassList("weapon-slot-equipped", isEquipped);

                WeaponRegistry registry = m_WeaponSlotRegistry;
                float slotOpacity = isOwned
                    ? registry.ResolvedAvailableWeaponSlotOpacity
                    : registry.ResolvedUnavailableWeaponSlotOpacity;
                Color slotColor = isOwned
                    ? registry.AvailableWeaponSlotColor
                    : registry.UnavailableWeaponSlotColor;

                entry.Frame.style.opacity = slotOpacity;
                entry.Frame.style.borderLeftColor = slotColor;
                entry.Frame.style.borderRightColor = slotColor;
                entry.Frame.style.borderTopColor = slotColor;
                entry.Frame.style.borderBottomColor = isEquipped
                    ? registry.AvailableWeaponSlotColor
                    : slotColor;
                entry.Frame.style.borderBottomWidth = isEquipped ? 5f : 1f;
                entry.Icon.style.unityBackgroundImageTintColor = slotColor;
                entry.Number.style.color = slotColor;
            }
        }

        private void UpdateReticleVisual(PredictedPlayerGhost playerData)
        {
            if (m_Reticle == null)
                return;

            if (m_shotFeedbackTimer > 0)
            {
                m_shotFeedbackTimer -= Time.deltaTime;
            }

            var weaponData = WeaponManager.Instance.WeaponRegistry.GetWeaponData(playerData.EquippedWeaponID);

            if (weaponData == null)
            {
                m_Reticle.style.display = DisplayStyle.None;
                return;
            }

            // Update Reticle Type
            string desiredClass = GetReticleClassName(weaponData.ReticleType);

            // Remove all reticle classes that are NOT the desired one.
            if (desiredClass != k_CrossReticleClass) m_Reticle.RemoveFromClassList(k_CrossReticleClass);
            if (desiredClass != k_TCrossReticleClass) m_Reticle.RemoveFromClassList(k_TCrossReticleClass);
            if (desiredClass != k_OpenCircularReticleClass) m_Reticle.RemoveFromClassList(k_OpenCircularReticleClass);
            if (desiredClass != k_CircularCrossClass) m_Reticle.RemoveFromClassList(k_CircularCrossClass);

            // Now, add the correct class if it's not already present.
            if (!m_Reticle.ClassListContains(desiredClass))
            {
                m_Reticle.AddToClassList(desiredClass);
            }

            // Update Reticle Visibility
            if (m_Reticle.style.display == DisplayStyle.None)
            {
                if (m_Reticle.style.position != StyleKeyword.Initial)
                {
                    m_Reticle.style.position = StyleKeyword.Initial;
                    m_Reticle.style.left = StyleKeyword.Initial;
                    m_Reticle.style.top = StyleKeyword.Initial;
                }

                m_Reticle.style.display = DisplayStyle.Flex;
            }

            m_Reticle.style.width = reticleBaseSize;
            m_Reticle.style.height = reticleBaseSize;

            // Determine if the player can shoot
            bool justFired = playerData.ControllerState.Shoot;
            bool isWeaponOnCooldown =
                playerData.WeaponCooldown < weaponData.FireIntervalSeconds ||
                playerData.WeaponSwitchLockoutRemaining > 0f;

            if (justFired)
            {
                m_shotFeedbackTimer = k_ShotFeedbackDuration;
            }

            bool greyReticleVisual = false;

            // Weapon is on cooldown AND we are not in the shot feedback window.
            if (isWeaponOnCooldown && m_shotFeedbackTimer <= 0)
            {
                greyReticleVisual = true;
            }

            // Update Reticle Color
            m_Reticle.style.unityBackgroundImageTintColor = greyReticleVisual
                ? new StyleColor(Color.grey)
                : new StyleColor(Color.white);
        }

        private string GetReticleClassName(ReticleType reticleType)
        {
            switch (reticleType)
            {
                case ReticleType.Cross: return k_CrossReticleClass;
                case ReticleType.TCross: return k_TCrossReticleClass;
                case ReticleType.OpenCircular: return k_OpenCircularReticleClass;
                case ReticleType.CircularCross: return k_CircularCrossClass;
                default: return "";
            }
        }
    }
}
