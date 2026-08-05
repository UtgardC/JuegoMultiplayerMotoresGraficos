using UnityEditor;
using UnityEngine;

public class FullHierarchyPoseKeyer : EditorWindow
{
    [SerializeField] private GameObject skeletonRoot;
    [SerializeField] private AnimationClip animationClip;
    [SerializeField] private int frame;

    [SerializeField] private bool keyPosition = true;
    [SerializeField] private bool keyRotation = true;
    [SerializeField] private bool keyScale = true;

    [MenuItem("Tools/Animation/Guardar pose completa")]
    private static void OpenWindow()
    {
        GetWindow<FullHierarchyPoseKeyer>("Pose completa");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField(
            "Guardar todos los Transforms en un AnimationClip",
            EditorStyles.boldLabel
        );

        EditorGUILayout.Space();

        skeletonRoot = (GameObject)EditorGUILayout.ObjectField(
            "Primer hueso a guardar",
            skeletonRoot,
            typeof(GameObject),
            true
        );

        /*
         * Busca automáticamente el Animator más cercano
         * en el propio objeto o en alguno de sus padres.
         */
        Animator detectedAnimator = null;

        if (skeletonRoot != null)
        {
            detectedAnimator =
                skeletonRoot.GetComponentInParent<Animator>(true);

            if (detectedAnimator != null)
            {
                EditorGUILayout.HelpBox(
                    $"Animator detectado: {detectedAnimator.name}\n" +
                    $"Se guardará desde: {skeletonRoot.name}",
                    MessageType.Info
                );
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "No se encontró ningún Animator en este objeto " +
                    "ni en sus padres.",
                    MessageType.Error
                );
            }
        }

        animationClip = (AnimationClip)EditorGUILayout.ObjectField(
            "Animation Clip",
            animationClip,
            typeof(AnimationClip),
            false
        );

        frame = Mathf.Max(
            0,
            EditorGUILayout.IntField("Frame", frame)
        );

        EditorGUILayout.Space();

        keyPosition = EditorGUILayout.Toggle(
            "Local Position",
            keyPosition
        );

        keyRotation = EditorGUILayout.Toggle(
            "Local Rotation",
            keyRotation
        );

        keyScale = EditorGUILayout.Toggle(
            "Local Scale",
            keyScale
        );

        EditorGUILayout.Space();

        bool invalidConfiguration =
            skeletonRoot == null ||
            detectedAnimator == null ||
            animationClip == null ||
            (!keyPosition && !keyRotation && !keyScale);

        using (new EditorGUI.DisabledScope(invalidConfiguration))
        {
            if (GUILayout.Button("Guardar pose completa"))
            {
                SaveFullPose();
            }
        }
    }

    private void SaveFullPose()
    {
        if (skeletonRoot == null || animationClip == null)
        {
            return;
        }

        /*
         * Este será el objeto desde el cual se calculan
         * las rutas almacenadas dentro del AnimationClip.
         */
        Animator animator =
            skeletonRoot.GetComponentInParent<Animator>(true);

        if (animator == null)
        {
            EditorUtility.DisplayDialog(
                "Animator no encontrado",
                "No se encontró ningún componente Animator " +
                "en el objeto seleccionado ni en sus padres.",
                "Aceptar"
            );

            return;
        }

        if (AssetDatabase.IsSubAsset(animationClip))
        {
            EditorUtility.DisplayDialog(
                "Clip no editable",
                "Este AnimationClip parece estar embebido en un " +
                "archivo importado, como un FBX.\n\n" +
                "Duplicalo como un archivo .anim independiente.",
                "Aceptar"
            );

            return;
        }

        float frameRate = animationClip.frameRate > 0f
            ? animationClip.frameRate
            : 60f;

        float time = frame / frameRate;

        /*
         * animatorRoot:
         * Se usa solamente para calcular las rutas correctas.
         *
         * bonesRoot:
         * Determina qué huesos serán procesados.
         */
        Transform animatorRoot = animator.transform;
        Transform bonesRoot = skeletonRoot.transform;

        if (bonesRoot != animatorRoot &&
            !bonesRoot.IsChildOf(animatorRoot))
        {
            EditorUtility.DisplayDialog(
                "Jerarquía inválida",
                "El primer hueso debe ser hijo del objeto " +
                "que contiene el Animator.",
                "Aceptar"
            );

            return;
        }

        /*
         * Incluye el propio bonesRoot y todos sus descendientes,
         * incluso si están desactivados.
         */
        Transform[] transforms =
            bonesRoot.GetComponentsInChildren<Transform>(true);

        Undo.RecordObject(
            animationClip,
            "Guardar pose completa"
        );

        foreach (Transform currentTransform in transforms)
        {
            /*
             * La ruta siempre se calcula desde el Animator,
             * no desde el primer hueso seleccionado.
             *
             * Ejemplo:
             * Skeleton/Hips/Spine/Chest
             */
            string path = AnimationUtility.CalculateTransformPath(
                currentTransform,
                animatorRoot
            );

            if (keyPosition)
            {
                Vector3 position =
                    currentTransform.localPosition;

                SetKey(
                    path,
                    "m_LocalPosition.x",
                    position.x,
                    time
                );

                SetKey(
                    path,
                    "m_LocalPosition.y",
                    position.y,
                    time
                );

                SetKey(
                    path,
                    "m_LocalPosition.z",
                    position.z,
                    time
                );
            }

            if (keyRotation)
            {
                Quaternion rotation =
                    currentTransform.localRotation;

                SetKey(
                    path,
                    "m_LocalRotation.x",
                    rotation.x,
                    time
                );

                SetKey(
                    path,
                    "m_LocalRotation.y",
                    rotation.y,
                    time
                );

                SetKey(
                    path,
                    "m_LocalRotation.z",
                    rotation.z,
                    time
                );

                SetKey(
                    path,
                    "m_LocalRotation.w",
                    rotation.w,
                    time
                );
            }

            if (keyScale)
            {
                Vector3 scale =
                    currentTransform.localScale;

                SetKey(
                    path,
                    "m_LocalScale.x",
                    scale.x,
                    time
                );

                SetKey(
                    path,
                    "m_LocalScale.y",
                    scale.y,
                    time
                );

                SetKey(
                    path,
                    "m_LocalScale.z",
                    scale.z,
                    time
                );
            }
        }

        animationClip.EnsureQuaternionContinuity();

        EditorUtility.SetDirty(animationClip);
        AssetDatabase.SaveAssets();

        Debug.Log(
            $"Pose completa guardada en '{animationClip.name}'.\n" +
            $"Frame: {frame}\n" +
            $"Animator: {animator.name}\n" +
            $"Primer hueso: {bonesRoot.name}\n" +
            $"Transforms procesados: {transforms.Length}",
            animationClip
        );
    }

    private void SetKey(
        string path,
        string propertyName,
        float value,
        float time)
    {
        EditorCurveBinding binding =
            EditorCurveBinding.FloatCurve(
                path,
                typeof(Transform),
                propertyName
            );

        AnimationCurve curve =
            AnimationUtility.GetEditorCurve(
                animationClip,
                binding
            ) ?? new AnimationCurve();

        Keyframe[] keys = curve.keys;
        int existingKey = -1;

        for (int i = 0; i < keys.Length; i++)
        {
            if (Mathf.Abs(keys[i].time - time) < 0.00001f)
            {
                existingKey = i;
                break;
            }
        }

        if (existingKey >= 0)
        {
            Keyframe key = keys[existingKey];
            key.value = value;

            curve.MoveKey(existingKey, key);
        }
        else
        {
            curve.AddKey(
                new Keyframe(time, value)
            );
        }

        AnimationUtility.SetEditorCurve(
            animationClip,
            binding,
            curve
        );
    }
}