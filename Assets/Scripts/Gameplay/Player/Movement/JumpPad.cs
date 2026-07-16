using UnityEngine;

[DisallowMultipleComponent]
public sealed class JumpPad : MonoBehaviour
{
    [SerializeField, Min(0.1f), Tooltip("Upward launch speed in metres per second.")]
    private float m_LaunchSpeed = 12f;

    public float LaunchSpeed => m_LaunchSpeed;

    private void OnValidate()
    {
        m_LaunchSpeed = Mathf.Max(0.1f, m_LaunchSpeed);
    }
}
