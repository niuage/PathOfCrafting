using UnityEngine;

namespace TerrainAuthoring
{
    /// <summary>An explicit conservative placement volume that follows the object's transform.</summary>
    [DisallowMultipleComponent, AddComponentMenu("Terrain Authoring/Scatter Obstacle")]
    public sealed class ScatterObstacle : MonoBehaviour
    {
        public bool Active = true;
        public Bounds LocalBounds = new Bounds(Vector3.up, new Vector3(2,2,2));
        void OnDrawGizmosSelected()
        {
            if (!Active) return;
            var previous = Gizmos.matrix; Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1,.65f,.15f,.8f); Gizmos.DrawWireCube(LocalBounds.center,LocalBounds.size);
            Gizmos.matrix = previous;
        }
    }
}
