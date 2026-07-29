using System.Collections.Generic;
using Gameplay.Leaderboard;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Unity.MP_FPS.UI
{
    public class LeaderboardUi : MonoBehaviour
    {
        private const float k_FinalScoreboardSortingOrder = 2001f;

        public VisualTreeAsset ScoreItemTemplate;

        EntityManager _entityManager;

        World _currentClientWorld;

        EntityQuery _inGameQuery;
        EntityQuery _localNetworkIdQuery;

        VisualElement _rootElement;

        ListView _listView;
        Button _rematchButton;
        Button _exitToMenuButton;
        Label _rematchStatusLabel;
        Label _rematchCountdownLabel;
        readonly List<ScoreUiPlayerInfo> _items = new();

        private UIDocument _uiDocument;
        private float _defaultSortingOrder;
        private float _timer;
        private bool _matchFinished;
        private bool _returningToMenu;
        private bool _clientQueriesInitialized;
        private bool _rematchRequestPending;
        private bool _requestedRematchValue;

        void Awake()
        {
            _uiDocument = GetComponent<UIDocument>();
            _defaultSortingOrder = _uiDocument.sortingOrder;
            // UIDocument adds its own container above the VisualTreeAsset hierarchy.
            // Presentation classes must live on the UXML root so selectors such as
            // ".leaderboard-root.match-finished" can match.
            _rootElement = _uiDocument.rootVisualElement.Q<VisualElement>("root")
                ?? _uiDocument.rootVisualElement;
            _rootElement.style.display = DisplayStyle.None;

            _listView = _rootElement.Q<ListView>("score-items");
            _rematchButton = _rootElement.Q<Button>("rematch-button");
            _exitToMenuButton = _rootElement.Q<Button>("exit-to-menu-button");
            _rematchStatusLabel = _rootElement.Q<Label>("rematch-status");
            _rematchCountdownLabel = _rootElement.Q<Label>("rematch-countdown");

            _listView.itemsSource = _items;
            _listView.makeItem = () => ScoreItemTemplate.Instantiate();
            _listView.bindItem = (element, i) =>
            {
                var player = _items[i];
                var nameLabel = element.Q<Label>("name");
                var pointsLabel = element.Q<Label>("points");
                var killsLabel = element.Q<Label>("kills");
                var accidentsLabel = element.Q<Label>("accidents");
                nameLabel.text = player.PlayerName;
                pointsLabel.text = player.Points.ToString();
                killsLabel.text = player.Kills.ToString();
                accidentsLabel.text = player.Accidents.ToString();
            };
            _listView.fixedItemHeight = 20;
            _listView.selectionType = SelectionType.None;

            _listView.RefreshItems();
        }

        void OnEnable()
        {
            GameInput.Actions.UI.ShowLeaderboard.started += OnShowLeaderboard;
            GameInput.Actions.UI.ShowLeaderboard.canceled += OnHideLeaderboard;
            if (_rematchButton != null)
            {
                _rematchButton.clicked += OnRematchPressed;
            }

            if (_exitToMenuButton != null)
            {
                _exitToMenuButton.clicked += OnExitToMenuPressed;
            }
        }
        
        void OnDisable()
        {
            GameInput.Actions.UI.ShowLeaderboard.started -= OnShowLeaderboard;
            GameInput.Actions.UI.ShowLeaderboard.canceled -= OnHideLeaderboard;
            if (_rematchButton != null)
            {
                _rematchButton.clicked -= OnRematchPressed;
            }

            if (_exitToMenuButton != null)
            {
                _exitToMenuButton.clicked -= OnExitToMenuPressed;
            }

            ResetLeaderboardPresentation();
        }
        
        private void OnShowLeaderboard(InputAction.CallbackContext context)
        {
            if (_currentClientWorld == null || !_currentClientWorld.IsCreated)
            {
                return;
            }

            _rootElement.style.display = DisplayStyle.Flex;
            UpdateLeaderboardUI();
        }
        
        private void OnHideLeaderboard(InputAction.CallbackContext context)
        {
            if (_matchFinished)
            {
                return;
            }

            _rootElement.style.display = DisplayStyle.None;
        }
        
        void InitializeClientWorld(World clientWorld)
        {
            ResetLeaderboardPresentation();

            if (clientWorld != null)
            {
                _entityManager = clientWorld.EntityManager;
                
                _inGameQuery = _entityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<NetworkStreamInGame>(),
                    ComponentType.ReadOnly<NetworkStreamConnection>()
                );
                _localNetworkIdQuery = _entityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<NetworkId>());
                _clientQueriesInitialized = true;
            }
            else
            {
                _entityManager = default;
                _localNetworkIdQuery = default;
                _clientQueriesInitialized = false;
            }

            _currentClientWorld = clientWorld;
        }

        static World GetClientWorld()
        {
            const string clientWorldName = "ClientWorld";
            for (var i = 0; i < World.All.Count; i++)
            {
                if (World.All[i].Name == clientWorldName && World.All[i].IsCreated)
                {
                    var clientWorld = World.All[i];
                    return clientWorld;
                }
            }

            return null;
        }

        void Update()
        {
            // Find the current ClientWorld, if any
            var clientWorld = GetClientWorld();
            // If the client world changed (new, destroyed, or swapped), (re)initialize
            if (clientWorld != _currentClientWorld)
            {
                InitializeClientWorld(clientWorld);
            }

            var worldIsInitialized = _currentClientWorld != null && _currentClientWorld.IsCreated;
            if (!worldIsInitialized)
            {
                ResetLeaderboardPresentation();
                return;
            }
            
            var isInGame = _inGameQuery.CalculateEntityCount() != 0;
            if (!isInGame)
            {
                ResetLeaderboardPresentation();
                return;
            }

            if (!LeaderboardManager.TryGetInstanceFromWorld(_currentClientWorld, out var leaderboard))
            {
                return;
            }

            bool matchFinished = leaderboard.IsMatchFinished;
            if (matchFinished != _matchFinished)
            {
                SetMatchFinishedPresentation(matchFinished);
                if (matchFinished)
                {
                    UpdateLeaderboardUI(leaderboard);
                }
            }

            if (_matchFinished)
            {
                UpdateRematchPresentation(leaderboard);
            }

            if (!_matchFinished && _rootElement.style.display == DisplayStyle.None)
            {
                return;
            }
            
            _timer += Time.deltaTime;
            if (_timer < 0.5f) return;
            _timer = 0.0f;
            
            UpdateLeaderboardUI(leaderboard);
        }
        
        private void UpdateLeaderboardUI()
        {
            if (_currentClientWorld == null || !_currentClientWorld.IsCreated) return;
            if (!LeaderboardManager.TryGetInstanceFromWorld(_currentClientWorld, out var leaderboard)) return;

            UpdateLeaderboardUI(leaderboard);
        }

        private void UpdateLeaderboardUI(LeaderboardManager leaderboard)
        {
            var scores = leaderboard.GetScores();

            // Primary ranking is Points. The remaining comparisons only make
            // equal-score rows stable and do not alter match-result ties.
            scores.Sort((a, b) =>
            {
                int pointsComparison = b.Points.CompareTo(a.Points);
                if (pointsComparison != 0)
                {
                    return pointsComparison;
                }

                int killsComparison = b.Kills.CompareTo(a.Kills);
                if (killsComparison != 0)
                {
                    return killsComparison;
                }

                int accidentsComparison = a.Accidents.CompareTo(b.Accidents);
                return accidentsComparison != 0
                    ? accidentsComparison
                    : a.NetworkId.CompareTo(b.NetworkId);
            });

            // Clear previous entries
            _items.Clear();

            // Add new entries
            foreach (var score in scores)
            {
                _items.Add(new ScoreUiPlayerInfo(
                    score.NetworkId,
                    score.PlayerName.ToString(),
                    score.Points,
                    score.Kills,
                    score.Accidents));
            }
            
            _listView.RefreshItems();
        }

        private void UpdateRematchPresentation(LeaderboardManager leaderboard)
        {
            if (!_clientQueriesInitialized ||
                !_localNetworkIdQuery.TryGetSingleton(out NetworkId localNetworkId) ||
                !leaderboard.TryGetRematchVoteSummary(
                    localNetworkId.Value,
                    out bool localWantsRematch,
                    out _,
                    out _) ||
                !leaderboard.TryGetRematchState(out LeaderboardManager.RematchState state))
            {
                SetRematchSynchronizingPresentation();
                return;
            }

            if (_rematchRequestPending && localWantsRematch == _requestedRematchValue)
            {
                _rematchRequestPending = false;
            }

            var phase = (LeaderboardManager.RematchPhase)state.Phase;
            if (_rematchButton != null)
            {
                _rematchButton.EnableInClassList("selected", localWantsRematch);
                _rematchButton.text = _rematchRequestPending
                    ? (_requestedRematchValue ? "ENVIANDO VOTO..." : "CANCELANDO...")
                    : (localWantsRematch ? "CANCELAR REMATCH" : "REMATCH");
                _rematchButton.SetEnabled(
                    _matchFinished &&
                    !_returningToMenu &&
                    !_rematchRequestPending &&
                    phase != LeaderboardManager.RematchPhase.Ready);
            }

            if (_rematchStatusLabel != null)
            {
                _rematchStatusLabel.text = state.EligiblePlayers < LeaderboardManager.MinimumRematchVotes
                    ? $"{state.ActiveVotes}/{state.RequiredVotes} votos · se necesitan al menos 2 jugadores"
                    : $"{state.ActiveVotes}/{state.RequiredVotes} votos · {state.EligiblePlayers} jugadores";
            }

            if (_rematchCountdownLabel == null)
            {
                return;
            }

            _rematchCountdownLabel.text = phase switch
            {
                LeaderboardManager.RematchPhase.CountingDown =>
                    $"NUEVA PARTIDA EN {state.CountdownSeconds}",
                LeaderboardManager.RematchPhase.Ready => "REMATCH LISTO",
                _ => localWantsRematch ? "Esperando más votos..." : "Pulsa REMATCH para votar"
            };
        }

        private void SetRematchSynchronizingPresentation()
        {
            if (_rematchButton != null)
            {
                _rematchButton.text = "REMATCH";
                _rematchButton.EnableInClassList("selected", false);
                _rematchButton.SetEnabled(false);
            }

            if (_rematchStatusLabel != null)
            {
                _rematchStatusLabel.text = "Sincronizando votación...";
            }

            if (_rematchCountdownLabel != null)
            {
                _rematchCountdownLabel.text = string.Empty;
            }
        }

        private void SetMatchFinishedPresentation(bool matchFinished)
        {
            _matchFinished = matchFinished;
            _timer = 0f;
            _rootElement.EnableInClassList("match-finished", matchFinished);
            _rootElement.style.display = matchFinished ? DisplayStyle.Flex : DisplayStyle.None;

            if (!matchFinished)
            {
                ResetRematchPresentation();
                if (!_returningToMenu)
                {
                    Utils.SetCursorVisible(false);
                }
            }

            if (_exitToMenuButton != null)
            {
                _exitToMenuButton.SetEnabled(
                    matchFinished && GameManager.CanUseMainMenu && !_returningToMenu);
            }

            if (_uiDocument != null)
            {
                _uiDocument.sortingOrder = matchFinished
                    ? k_FinalScoreboardSortingOrder
                    : _defaultSortingOrder;
            }

            if (matchFinished)
            {
                Utils.SetCursorVisible(true);
            }
        }

        private void OnRematchPressed()
        {
            if (!_matchFinished ||
                _returningToMenu ||
                _rematchRequestPending ||
                !_clientQueriesInitialized ||
                !_localNetworkIdQuery.TryGetSingleton(out NetworkId localNetworkId) ||
                !LeaderboardManager.TryGetInstanceFromWorld(_currentClientWorld, out var leaderboard) ||
                !leaderboard.TryGetRematchVoteSummary(
                    localNetworkId.Value,
                    out bool localWantsRematch,
                    out _,
                    out _))
            {
                return;
            }

            bool requestedValue = !localWantsRematch;
            if (!leaderboard.RequestLocalRematchVote(requestedValue))
            {
                return;
            }

            _requestedRematchValue = requestedValue;
            _rematchRequestPending = true;
            UpdateRematchPresentation(leaderboard);
        }

        private void OnExitToMenuPressed()
        {
            if (!_matchFinished || _returningToMenu)
            {
                return;
            }

            _returningToMenu = true;
            _rematchButton?.SetEnabled(false);
            _exitToMenuButton?.SetEnabled(false);
            Utils.SetCursorVisible(true);
            GameManager.Instance.ReturnToMainMenuAsync();
        }

        private void ResetRematchPresentation()
        {
            _rematchRequestPending = false;
            _requestedRematchValue = false;
            SetRematchSynchronizingPresentation();
        }

        private void ResetLeaderboardPresentation()
        {
            _matchFinished = false;
            _returningToMenu = false;
            _timer = 0f;

            if (_rootElement != null)
            {
                _rootElement.EnableInClassList("match-finished", false);
                _rootElement.style.display = DisplayStyle.None;
            }

            if (_uiDocument != null)
            {
                _uiDocument.sortingOrder = _defaultSortingOrder;
            }

            ResetRematchPresentation();
            _exitToMenuButton?.SetEnabled(false);
        }
    }
    
    public class ScoreUiPlayerInfo
    {
        public int PlayerId;
        public string PlayerName;
        public int Points;
        public int Kills;
        public int Accidents;

        public ScoreUiPlayerInfo(int id, string name, int points, int kills, int accidents)
        {
            PlayerId = id;
            PlayerName = name;
            Points = points;
            Kills = kills;
            Accidents = accidents;
        }
    }
}
