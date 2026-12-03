using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace UnityEngine.XR.Templates.MR
{
    /// <summary>
    /// Switches an <see cref="ARPlane"/> to alternate depth-only and shadow materials when it has a classification whose
    /// surface can coincide with an AR Bounding Box face, such as a table top or couch seat, so the two visuals do not z-fight.
    /// </summary>
    /// <remarks>
    /// Each overlap material replaces the <see cref="MeshRenderer"/> material that uses the same shader, so the overlap
    /// materials are expected to be Material Variants of the plane's default depth-only and shadow materials.
    /// </remarks>
    [RequireComponent(typeof(ARPlane), typeof(MeshRenderer))]
    public class ARPlaneOverlapMaterialSelector : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("Planes with any of these classifications use the overlap materials.")]
        PlaneClassifications m_OverlapClassifications = PlaneClassifications.Table | PlaneClassifications.Couch;

        [SerializeField]
        [Tooltip("Replaces the Mesh Renderer material that uses the same shader (the depth-only material) for planes that match the Overlap Classifications.")]
        Material m_OverlapDepthOnlyMaterial;

        [SerializeField]
        [Tooltip("Replaces the Mesh Renderer material that uses the same shader (the shadow material) for planes that match the Overlap Classifications.")]
        Material m_OverlapShadowMaterial;

        void Awake()
        {
            // ARPlaneManager sets the plane's data, including its classifications, before activating the plane,
            // so the classifications are already known here.
            var plane = GetComponent<ARPlane>();
            if ((plane.classifications & m_OverlapClassifications) == 0)
                return;

            var meshRenderer = GetComponent<MeshRenderer>();
            var materials = meshRenderer.sharedMaterials;
            ReplaceMaterialWithSameShader(materials, m_OverlapDepthOnlyMaterial);
            ReplaceMaterialWithSameShader(materials, m_OverlapShadowMaterial);
            meshRenderer.sharedMaterials = materials;
        }

        static void ReplaceMaterialWithSameShader(Material[] materials, Material replacement)
        {
            if (replacement == null)
                return;

            for (var i = 0; i < materials.Length; ++i)
            {
                if (materials[i] != null && materials[i].shader == replacement.shader)
                    materials[i] = replacement;
            }
        }
    }
}
