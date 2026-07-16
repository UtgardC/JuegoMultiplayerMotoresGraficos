using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class JumpPad : MonoBehaviour
{
    [SerializeField, Min(0.1f), Tooltip("Upward launch speed in metres per second.")]
    private float m_LaunchSpeed = 12f;

    public float LaunchSpeed => m_LaunchSpeed;

    private void Awake()
    {
        ConfigureTrigger();
    }

    private void OnValidate()
    {
        m_LaunchSpeed = Mathf.Max(0.1f, m_LaunchSpeed);
        ConfigureTrigger();
    }

    private void ConfigureTrigger()
    {
        if (TryGetComponent(out BoxCollider trigger))
        {
            trigger.isTrigger = true;
        }
    }
}
