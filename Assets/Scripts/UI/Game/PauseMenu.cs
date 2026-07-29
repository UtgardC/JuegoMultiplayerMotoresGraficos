using Unity.Properties;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Gameplay.Leaderboard;

namespace Unity.MP_FPS
{
    [RequireComponent(typeof(UIDocument))]
    public class PauseMenu : MonoBehaviour
    {
        static class UIElementNames
        {
            public const string ResumeButton = "ResumeButton";
            public const string MainMenuButton = "MainMenuButton";
        }

        Button m_ResumeButton;
        Button m_MainMenuButton;

        void OnEnable()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            GameInput.Actions.UI.TogglePauseMenu.performed += TogglePauseMenuVisibility;

            root.SetBinding("style.display", new DataBinding
            {
                dataSource = GameSettings.Instance,
                dataSourcePath = new PropertyPath(GameSettings.PauseMenuStylePropertyName),
                bindingMode = BindingMode.ToTarget,
            });
          
            m_ResumeButton = root.Q<Button>(UIElementNames.ResumeButton);
            m_ResumeButton.clicked += OnResumePressed;

            m_MainMenuButton = root.Q<Button>(UIElementNames.MainMenuButton);
            m_MainMenuButton.clicked += OnMainMenuPressed;
            m_MainMenuButton.SetEnabled(GameManager.CanUseMainMenu);
        }

        void OnDisable()
        {
            GameInput.Actions.UI.TogglePauseMenu.performed -= TogglePauseMenuVisibility;
            m_ResumeButton.clicked -= OnResumePressed;
            m_MainMenuButton.clicked -= OnMainMenuPressed;
        }

        void LateUpdate()
        {
            if (GameSettings.Instance.IsPauseMenuOpen &&
                IsPauseBlocked(out bool keepCursorVisible))
            {
                ClosePauseForMatchTransition(keepCursorVisible);
            }
        }

        void TogglePauseMenuVisibility(InputAction.CallbackContext obj)
        {
            if (IsPauseBlocked(out bool keepCursorVisible))
            {
                ClosePauseForMatchTransition(keepCursorVisible);
                return;
            }

            EventSystem.current.SetSelectedGameObject(transform.parent.GetComponentInChildren<PanelRaycaster>().gameObject);
            GameSettings.Instance.IsPauseMenuOpen = !GameSettings.Instance.IsPauseMenuOpen;
        }

        static void OnResumePressed() => GameSettings.Instance.IsPauseMenuOpen = false;

        static void OnMainMenuPressed()
        {
            GameManager.Instance.ReturnToMainMenuAsync();
            Utils.SetCursorVisible(true);            
        }

        static bool IsPauseBlocked(out bool keepCursorVisible)
        {
            keepCursorVisible = false;
            LeaderboardManager leaderboard = LeaderboardManager.ClientInstance;
            if (leaderboard == null)
            {
                return false;
            }

            if (leaderboard.IsMatchFinished)
            {
                keepCursorVisible = true;
                return true;
            }

            return leaderboard.IsMatchRestarting;
        }

        static void ClosePauseForMatchTransition(bool keepCursorVisible)
        {
            GameSettings.Instance.IsPauseMenuOpen = false;
            Utils.SetCursorVisible(keepCursorVisible);
        }
    }
}
