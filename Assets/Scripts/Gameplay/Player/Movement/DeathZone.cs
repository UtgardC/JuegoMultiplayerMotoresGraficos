using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class DeathZone : MonoBehaviour
{
    private static readonly List<DeathZone> s_ActiveZones = new List<DeathZone>();

    [SerializeField]
    private Color m_GizmoColor = new Color(1f, 0.1f, 0.1f, 0.2f);

    private BoxCollider m_Trigger;

    public static bool HasActiveZones => s_ActiveZones.Count > 0;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        s_ActiveZones.Clear();
    }

    private void Awake()
    {
        ConfigureTrigger();
    }

    private void OnEnable()
    {
        ConfigureTrigger();
        if (!s_ActiveZones.Contains(this))
        {
            s_ActiveZones.Add(this);
        }
    }

    private void OnDisable()
    {
        s_ActiveZones.Remove(this);
    }

    private void OnValidate()
    {
        ConfigureTrigger();
    }

    public static bool Contains(Vector3 worldPosition)
    {
        for (int i = s_ActiveZones.Count - 1; i >= 0; i--)
        {
            DeathZone zone = s_ActiveZones[i];
            if (zone == null)
            {
                s_ActiveZones.RemoveAt(i);
                continue;
            }

            if (zone.ContainsPoint(worldPosition))
            {
                return true;
            }
        }

        return false;
    }

    private bool ContainsPoint(Vector3 worldPosition)
    {
        ConfigureTrigger();
        if (m_Trigger == null || !m_Trigger.enabled)
        {
            return false;
        }

        Vector3 localPosition = transform.InverseTransformPoint(worldPosition) - m_Trigger.center;
        Vector3 halfSize = m_Trigger.size * 0.5f;

        return Mathf.Abs(localPosition.x) <= halfSize.x &&
               Mathf.Abs(localPosition.y) <= halfSize.y &&
               Mathf.Abs(localPosition.z) <= halfSize.z;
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
        Gizmos.color = m_GizmoColor;
        Gizmos.DrawCube(m_Trigger.center, m_Trigger.size);
        Gizmos.color = new Color(m_GizmoColor.r, m_GizmoColor.g, m_GizmoColor.b, 1f);
        Gizmos.DrawWireCube(m_Trigger.center, m_Trigger.size);
        Gizmos.matrix = previousMatrix;
    }
}
