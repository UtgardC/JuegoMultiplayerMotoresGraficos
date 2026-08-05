using UnityEngine;

namespace Unity.MP_FPS
{
    /// <summary>
    /// Presentation-only contract for an owner viewmodel prefab.
    /// Gameplay and network authority continue to live in WeaponData and the player ghost.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WeaponViewModel : MonoBehaviour
    {
        public const string EquipParameter = "Equip";
        public const string ShootParameter = "Shoot";
        public const string IsShootingParameter = "IsShooting";

        private static readonly int s_EquipHash = Animator.StringToHash(EquipParameter);

        [SerializeField]
        [Tooltip("Animator that owns the arms and weapon animation state machine.")]
        private Animator m_Animator;

        [SerializeField]
        [Tooltip("Origin used by first-person muzzle flash and fire audio.")]
        private Transform m_MuzzlePoint;

        public Animator Animator => m_Animator;
        public Transform MuzzlePoint => m_MuzzlePoint;

        public bool TryValidateContract(out string validationError)
        {
            if (m_Animator == null)
            {
                validationError = "Animator is not assigned.";
                return false;
            }

            if (m_MuzzlePoint == null)
            {
                validationError = "Muzzle Point is not assigned.";
                return false;
            }

            if (m_Animator.GetComponentInParent<EventHandler>(true) == null)
            {
                validationError =
                    "The viewmodel hierarchy needs the shared EventHandler component.";
                return false;
            }

            if (!HasParameter(ShootParameter, AnimatorControllerParameterType.Trigger) ||
                !HasParameter(IsShootingParameter, AnimatorControllerParameterType.Bool) ||
                !HasParameter(EquipParameter, AnimatorControllerParameterType.Trigger))
            {
                validationError =
                    "Animator does not implement the shared Shoot/IsShooting/Equip contract.";
                return false;
            }

            validationError = string.Empty;
            return true;
        }

        public void PlayEquip()
        {
            if (m_Animator != null)
            {
                m_Animator.SetTrigger(s_EquipHash);
            }
        }

        private bool HasParameter(string parameterName, AnimatorControllerParameterType expectedType)
        {
            if (m_Animator == null || m_Animator.runtimeAnimatorController == null)
            {
                return false;
            }

            AnimatorControllerParameter[] parameters = m_Animator.parameters;
            for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
            {
                AnimatorControllerParameter parameter = parameters[parameterIndex];
                if (parameter.name == parameterName && parameter.type == expectedType)
                {
                    return true;
                }
            }

            return false;
        }

        private void Reset()
        {
            m_Animator = GetComponentInChildren<Animator>(true);
            m_MuzzlePoint = FindDescendantByName(transform, "MuzzlePoint");
        }

        private static Transform FindDescendantByName(Transform root, string descendantName)
        {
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
    }
}
