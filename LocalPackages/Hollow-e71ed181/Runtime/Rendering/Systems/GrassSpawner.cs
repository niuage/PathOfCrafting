using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;

[UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public class GrassSpawner : MonoBehaviour
{
    [Header("Grass Settings")]
    [Min(0)] public int grassCount = 10000;
    public Mesh grassMesh;
    public Material grassMaterial;
    public int seed = 12345;
    public bool accentsEnabled = true;

    [Header("Spawn Area (World Space)")]
    public Bounds spawnArea = new Bounds(Vector3.zero, new Vector3(50, 20, 50));
    public LayerMask terrainLayer = ~0;

    [Header("Scale Variation")]
    [Min(0.01f)] public float minHeight = 0.8f;
    [Min(0.01f)] public float maxHeight = 1.2f;

    const int MaxInstancesPerBatch = 1023;
    const int AttemptsPerInstance = 8;
    static readonly int AccentEnabledId = Shader.PropertyToID("_AccentEnabled");
    static readonly int TerrainNormalId = Shader.PropertyToID("_TerrainNormal");
    readonly List<Matrix4x4[]> _matrixBatches = new List<Matrix4x4[]>();
    readonly List<Vector4[]> _terrainNormalBatches = new List<Vector4[]>();
    MaterialPropertyBlock _mpb;
    public int SpawnedCount { get; private set; }

    void Start() => Rebuild();

    [ContextMenu("Rebuild Grass")]
    public void Rebuild()
    {
        _matrixBatches.Clear();
        _terrainNormalBatches.Clear();
        SpawnedCount = 0;
        if (grassMesh == null || grassMaterial == null || !grassMaterial.enableInstancing)
        {
            Debug.LogWarning("GrassSpawner requires a mesh and a material with GPU instancing enabled.", this);
            return;
        }
        if (grassCount <= 0) return;
        // Unity fixes vector-array capacity on first assignment; a rebuild may need larger batches.
        _mpb = new MaterialPropertyBlock();
        var previousRandom = Random.state;
        try
        {
            Random.InitState(seed);
            long attemptsRemaining = (long)grassCount * AttemptsPerInstance;
            while (SpawnedCount < grassCount && attemptsRemaining > 0)
            {
                int batchSize = Mathf.Min(grassCount - SpawnedCount, MaxInstancesPerBatch);
                var matrices = new Matrix4x4[batchSize];
                var normals = new Vector4[batchSize];
                int valid = 0;
                // A global attempt budget bounds sparse/empty terrain without submitting empty slots.
                while (valid < batchSize && attemptsRemaining-- > 0)
                {
                    var origin = new Vector3(Random.Range(spawnArea.min.x, spawnArea.max.x),
                        spawnArea.max.y, Random.Range(spawnArea.min.z, spawnArea.max.z));
                    if (!Physics.Raycast(origin, Vector3.down, out var hit, spawnArea.size.y,
                        terrainLayer, QueryTriggerInteraction.Ignore)) continue;
                    var rotation = Quaternion.Euler(0, Random.Range(0f, 360f), 0);
                    float height = Random.Range(Mathf.Max(.01f, minHeight), Mathf.Max(.01f, Mathf.Max(minHeight, maxHeight)));
                    matrices[valid] = Matrix4x4.TRS(hit.point, rotation, new Vector3(.35f, height, 1));
                    normals[valid] = new Vector4(hit.normal.x, hit.normal.y, hit.normal.z, 0);
                    valid++;
                }
                if (valid == 0) break;
                Array.Resize(ref matrices, valid);
                Array.Resize(ref normals, valid);
                _matrixBatches.Add(matrices);
                _terrainNormalBatches.Add(normals);
                SpawnedCount += valid;
            }
        }
        finally { Random.state = previousRandom; }
        if (SpawnedCount < grassCount)
            Debug.LogWarning($"GrassSpawner placed {SpawnedCount}/{grassCount} blades within its attempt budget. Check the spawn bounds and terrain mask.", this);
    }

    void Update()
    {
        if (grassMesh == null || grassMaterial == null || !grassMaterial.enableInstancing) return;
        for (int i = 0; i < _matrixBatches.Count; i++)
        {
            _mpb.SetFloat(AccentEnabledId, accentsEnabled ? 1 : 0);
            _mpb.SetVectorArray(TerrainNormalId, _terrainNormalBatches[i]);
            Graphics.DrawMeshInstanced(grassMesh, 0, grassMaterial, _matrixBatches[i],
                _matrixBatches[i].Length, _mpb, ShadowCastingMode.Off, false);
        }
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0, 1, 0, 0.2f);
        Gizmos.DrawCube(spawnArea.center, spawnArea.size);
    }
}
