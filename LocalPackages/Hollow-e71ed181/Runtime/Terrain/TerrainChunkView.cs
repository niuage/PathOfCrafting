using UnityEngine;
namespace TerrainAuthoring
{
    [DisallowMultipleComponent,AddComponentMenu("")]
    public sealed class TerrainChunkView : MonoBehaviour
    {
        [HideInInspector] public Vector2Int coordinate;
        [System.NonSerialized] public int colliderRevision;
        [System.NonSerialized] public TerrainAtlasStatus atlasStatus;
        [System.NonSerialized] public string atlasError;
    }
}
