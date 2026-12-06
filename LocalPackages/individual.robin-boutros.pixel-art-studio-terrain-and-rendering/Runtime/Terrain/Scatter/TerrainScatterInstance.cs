using UnityEngine;

namespace TerrainAuthoring
{
    [DisallowMultipleComponent, AddComponentMenu("")]
    public sealed class TerrainScatterInstance : MonoBehaviour
    {
        [HideInInspector] public TerrainScatterOwner Owner;
        [HideInInspector] public TerrainScatterRegion Region;
        [HideInInspector] public string CandidateKey, EntryId;
        [HideInInspector] public float Radius;
        [HideInInspector] public Bounds ClearanceBounds;
        [HideInInspector] public GameObject GeneratedRoot;
        [HideInInspector] public Vector3 GeneratedLocalPosition, GeneratedLocalScale;
        [HideInInspector] public Quaternion GeneratedLocalRotation;
    }
}
