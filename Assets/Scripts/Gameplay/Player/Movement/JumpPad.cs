using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class JumpPad : MonoBehaviour
{
    [SerializeField, Tooltip("Rotate this transform to aim the launch. Its green Y axis is the direction.")]
    private Transform m_LaunchDirection;

    [SerializeField, Min(0.1f), Tooltip("Launch speed in metres per second.")]
    private float m_LaunchSpeed = 12f;

    public Vector3 LaunchDirection =>
        (m_LaunchDirection != null ? m_LaunchDirection.up : transform.up).normalized;
    public Vector3 LaunchVelocity => LaunchDirection * m_LaunchSpeed;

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

    private void OnDrawGizmosSelected()
    {
        Vector3 origin = m_LaunchDirection != null ? m_LaunchDirection.position : transform.position;
        Vector3 direction = LaunchDirection;
        Vector3 tip = origin + direction * 2f;

        Vector3 side = Vector3.Cross(direction, Vector3.up);
        if (side.sqrMagnitude < 0.001f)
        {
            side = Vector3.Cross(direction, Vector3.right);
        }

        side.Normalize();
        Vector3 arrowBack = -direction * 0.35f;

        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(origin, tip);
        Gizmos.DrawLine(tip, tip + arrowBack + side * 0.2f);
        Gizmos.DrawLine(tip, tip + arrowBack - side * 0.2f);
    }
}
