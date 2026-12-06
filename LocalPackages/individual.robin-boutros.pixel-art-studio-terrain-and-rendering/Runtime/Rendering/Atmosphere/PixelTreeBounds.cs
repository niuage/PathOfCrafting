using UnityEngine;

namespace PixelDemo.Atmosphere
{
    [AddComponentMenu("Pixel Demo/Foliage Bounds")]
    [ExecuteAlways, RequireComponent(typeof(MeshRenderer), typeof(MeshFilter))]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
    public sealed class PixelTreeBounds : MonoBehaviour
    {
        public PixelTreeBake bake;
        MeshRenderer leaves;
        MeshFilter filter;
        void OnEnable() { leaves = GetComponent<MeshRenderer>(); filter = GetComponent<MeshFilter>(); UpdateBounds(); }
        void LateUpdate() => UpdateBounds();
        void UpdateBounds()
        {
            if (leaves == null || filter == null || filter.sharedMesh == null || leaves.sharedMaterial == null) return;
            var material = leaves.sharedMaterial;
            // The diagonal covers every in-plane card rotation, including maximum size variation.
            float sizeVariation = material.HasProperty("_SizeVariation") ? Mathf.Clamp01(material.GetFloat("_SizeVariation")) : .2f;
            float expansion = material.GetFloat("_CardSize") * (1 + sizeVariation) * .707107f + material.GetFloat("_WindStrength") * 1.08f;
            var bounds = filter.sharedMesh.bounds;
            bounds.Expand(2 * expansion);
            // Rain moves in world up, even for a rotated canopy. Reserve its
            // full supported strength independently of the current camera/rain state.
            float dip = material.HasProperty("_RainBobbing") ? Mathf.Max(0, material.GetFloat("_RainBobbing")) : 0;
            dip *= AtmosphereRainSettings.MaximumLeafResponseStrength;
            float scale = transform.localToWorldMatrix.GetColumn(0).magnitude;
            var rain = transform.InverseTransformVector(Vector3.up * (dip * scale));
            bounds.extents += new Vector3(Mathf.Abs(rain.x), Mathf.Abs(rain.y), Mathf.Abs(rain.z));
            leaves.localBounds = bounds;
        }
    }
}
