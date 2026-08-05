using UnityEngine;

namespace Unity.MP_FPS
{
    /// <summary>
    /// Local-only presentation effect. It changes renderer property blocks and
    /// never participates in simulation or network state.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WeaponPickupVisualPulse : MonoBehaviour
    {
        private static readonly int s_BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int s_ColorId = Shader.PropertyToID("_Color");

        private Renderer[] m_Renderers;
        private MaterialPropertyBlock[] m_PropertyBlocks;
        private Color[] m_BaseColors;
        private int[] m_ColorPropertyIds;
        private Vector3 m_BaseScale;
        private float m_CyclesPerSecond = 0.75f;
        private float m_MinBrightness = 0.7f;
        private float m_MaxBrightness = 1f;
        private bool m_HasColorTarget;

        public void Configure(float cyclesPerSecond, float minBrightness, float maxBrightness)
        {
            m_CyclesPerSecond = Mathf.Max(0f, cyclesPerSecond);
            m_MinBrightness = Mathf.Clamp(minBrightness, 0f, 2f);
            m_MaxBrightness = Mathf.Max(
                m_MinBrightness,
                Mathf.Clamp(maxBrightness, 0f, 2f));

            if (m_Renderers == null)
            {
                CaptureTargets();
            }
        }

        private void Awake()
        {
            CaptureTargets();
        }

        private void CaptureTargets()
        {
            m_BaseScale = transform.localScale;
            m_Renderers = GetComponentsInChildren<Renderer>(true);
            m_PropertyBlocks = new MaterialPropertyBlock[m_Renderers.Length];
            m_BaseColors = new Color[m_Renderers.Length];
            m_ColorPropertyIds = new int[m_Renderers.Length];
            m_HasColorTarget = false;

            for (int i = 0; i < m_Renderers.Length; i++)
            {
                Renderer targetRenderer = m_Renderers[i];
                Material material = targetRenderer != null ? targetRenderer.sharedMaterial : null;
                m_PropertyBlocks[i] = new MaterialPropertyBlock();

                if (material == null)
                {
                    m_ColorPropertyIds[i] = -1;
                    continue;
                }

                int colorPropertyId = material.HasProperty(s_BaseColorId)
                    ? s_BaseColorId
                    : material.HasProperty(s_ColorId)
                        ? s_ColorId
                        : -1;
                m_ColorPropertyIds[i] = colorPropertyId;
                if (colorPropertyId < 0)
                {
                    continue;
                }

                m_BaseColors[i] = material.GetColor(colorPropertyId);
                m_HasColorTarget = true;
            }
        }

        private void Update()
        {
            float wave = m_CyclesPerSecond <= 0f
                ? 1f
                : 0.5f + 0.5f * Mathf.Sin(
                    Time.unscaledTime * m_CyclesPerSecond * Mathf.PI * 2f);
            float brightness = Mathf.Lerp(m_MinBrightness, m_MaxBrightness, wave);

            if (!m_HasColorTarget)
            {
                // Shader Graph materials may not expose either common color
                // property. A tiny scale pulse keeps the feedback visible.
                transform.localScale = m_BaseScale * Mathf.Lerp(0.97f, 1.03f, wave);
                return;
            }

            transform.localScale = m_BaseScale;
            for (int i = 0; i < m_Renderers.Length; i++)
            {
                Renderer targetRenderer = m_Renderers[i];
                int colorPropertyId = m_ColorPropertyIds[i];
                if (targetRenderer == null || colorPropertyId < 0)
                {
                    continue;
                }

                Color baseColor = m_BaseColors[i];
                Color pulsedColor = new Color(
                    baseColor.r * brightness,
                    baseColor.g * brightness,
                    baseColor.b * brightness,
                    baseColor.a);
                MaterialPropertyBlock propertyBlock = m_PropertyBlocks[i];
                targetRenderer.GetPropertyBlock(propertyBlock);
                propertyBlock.SetColor(colorPropertyId, pulsedColor);
                targetRenderer.SetPropertyBlock(propertyBlock);
            }
        }

        private void OnDisable()
        {
            RestorePresentation();
        }

        private void RestorePresentation()
        {
            transform.localScale = m_BaseScale;
            if (m_Renderers == null)
            {
                return;
            }

            for (int i = 0; i < m_Renderers.Length; i++)
            {
                Renderer targetRenderer = m_Renderers[i];
                int colorPropertyId = m_ColorPropertyIds[i];
                if (targetRenderer == null || colorPropertyId < 0)
                {
                    continue;
                }

                MaterialPropertyBlock propertyBlock = m_PropertyBlocks[i];
                targetRenderer.GetPropertyBlock(propertyBlock);
                propertyBlock.SetColor(colorPropertyId, m_BaseColors[i]);
                targetRenderer.SetPropertyBlock(propertyBlock);
            }
        }
    }
}
