using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PixelDemo.Atmosphere.Editor
{
    public static class PixelTreeBaker
    {
        public struct Sample { public Vector3 point, normal; public float variation; }
        // Independent area-weighted sampler with a spatial hash; editor-only, sequential and bounded.
        public static List<Sample> SampleSurface(Mesh surface, int target, float spacing, int seed)
        {
            if (surface == null || target < 1 || spacing <= 0 || float.IsNaN(spacing)) throw new ArgumentException("A readable triangle mesh, target count and positive spacing are required.");
            target = Mathf.Min(target, 16000);
            var vertices = surface.vertices; var triangles = surface.triangles; var normals = surface.normals;
            var cumulative = new double[triangles.Length / 3]; double area = 0;
            for (int t = 0; t < cumulative.Length; t++)
            {
                int i = t * 3;
                area += Vector3.Cross(vertices[triangles[i+1]] - vertices[triangles[i]], vertices[triangles[i+2]] - vertices[triangles[i]]).magnitude * .5;
                cumulative[t] = area;
            }
            if (area < .000001) throw new ArgumentException("Canopy has no nondegenerate triangles.");
            var random = new System.Random(seed);
            var accepted = new List<Sample>(target);
            var cells = new Dictionary<Vector3Int, List<int>>();
            float distance2 = spacing * spacing;
            for (int attempt = 0; attempt < target * 80 && accepted.Count < target; attempt++)
            {
                double selection = random.NextDouble() * area;
                int triangle = Array.BinarySearch(cumulative, selection); if (triangle < 0) triangle = ~triangle;
                triangle = Mathf.Min(triangle, cumulative.Length - 1) * 3;
                int a = triangles[triangle], b = triangles[triangle+1], c = triangles[triangle+2];
                float root = Mathf.Sqrt((float)random.NextDouble()), v = (float)random.NextDouble();
                var bary = new Vector3(1 - root, root * (1 - v), root * v);
                var point = vertices[a]*bary.x + vertices[b]*bary.y + vertices[c]*bary.z;
                var cell = Vector3Int.FloorToInt(point / spacing);
                bool allowed = true;
                for (int x = -1; x <= 1 && allowed; x++) for (int y = -1; y <= 1 && allowed; y++) for (int z = -1; z <= 1 && allowed; z++)
                    if (cells.TryGetValue(cell + new Vector3Int(x,y,z), out var nearby))
                        foreach (int index in nearby) if ((accepted[index].point - point).sqrMagnitude < distance2) { allowed = false; break; }
                if (!allowed) continue;
                Vector3 normal = normals.Length == vertices.Length ? normals[a]*bary.x + normals[b]*bary.y + normals[c]*bary.z
                    : Vector3.Cross(vertices[b]-vertices[a], vertices[c]-vertices[a]);
                if (!cells.TryGetValue(cell, out var list)) { list = new List<int>(); cells.Add(cell, list); }
                list.Add(accepted.Count);
                accepted.Add(new Sample { point = point, normal = normal.normalized, variation = (float)random.NextDouble() });
            }
            return accepted;
        }
        public static Mesh MakeLeafMesh(IReadOnlyList<Sample> samples) => MakeLeafMesh(samples, null);

        static Mesh MakeLeafMesh(IReadOnlyList<Sample> samples, Mesh mesh)
        {
            var vertices = new Vector3[samples.Count*4]; var normals = new Vector3[vertices.Length];
            var uv = new Vector2[vertices.Length]; var corners = new Vector2[vertices.Length]; var colors = new Color[vertices.Length];
            var indices = new int[samples.Count*6];
            Vector2[] quad = { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            for (int i = 0; i < samples.Count; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    int k = i*4+j; vertices[k] = samples[i].point; normals[k] = samples[i].normal;
                    uv[k] = quad[j]; corners[k] = quad[j] - Vector2.one*.5f;
                    colors[k] = new Color(samples[i].variation, 0, 0, 1);
                }
                int a = i*4, t = i*6;
                indices[t]=a; indices[t+1]=a+1; indices[t+2]=a+2; indices[t+3]=a; indices[t+4]=a+2; indices[t+5]=a+3;
            }
            // Updating through Mesh's setters invalidates its live graphics buffers. CopySerialized
            // updates native asset data without reliably refreshing geometry already bound to a renderer.
            if (mesh == null) mesh = new Mesh();
            else mesh.Clear();
            mesh.name = "Baked surface leaf cards";
            mesh.indexFormat = IndexFormat.UInt16;
            mesh.vertices=vertices; mesh.normals=normals; mesh.uv=uv; mesh.uv2=corners; mesh.colors=colors; mesh.triangles=indices;
            mesh.RecalculateBounds(); return mesh;
        }
        public static void Bake(PixelTreeBake settings)
        {
            var samples = SampleSurface(settings.canopySurface, settings.targetCount, settings.minimumSpacing, settings.seed);
            var mesh = MakeLeafMesh(samples, settings.bakedLeaves);
            if (settings.bakedLeaves == null)
            {
                string path = AssetDatabase.GenerateUniqueAssetPath(System.IO.Path.ChangeExtension(AssetDatabase.GetAssetPath(settings), null) + " Leaves.asset");
                AssetDatabase.CreateAsset(mesh, path); settings.bakedLeaves = mesh;
            }
            else EditorUtility.SetDirty(settings.bakedLeaves);
            if (settings.leafMaterial != null)
            {
                settings.leafMaterial.SetFloat("_CardSize", settings.cardSize);
                settings.leafMaterial.SetFloat("_WindStrength", settings.maximumWind);
                EditorUtility.SetDirty(settings.leafMaterial);
            }
            settings.achievedCount = samples.Count; EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings.bakedLeaves);
            if (settings.leafMaterial != null) AssetDatabase.SaveAssetIfDirty(settings.leafMaterial);
            AssetDatabase.SaveAssetIfDirty(settings);
            Debug.Log($"Foliage bake placed {samples.Count}/{settings.targetCount} cards (seed {settings.seed}, spacing {settings.minimumSpacing}).", settings);
        }
        public static void CheckSampler()
        {
            var surface = new Mesh();
            surface.vertices = new[] { Vector3.zero, Vector3.right*3, Vector3.forward*3, Vector3.right*12, Vector3.right*12+Vector3.right, Vector3.right*12+Vector3.forward };
            surface.triangles = new[] { 0,1,2,3,4,5 }; surface.RecalculateNormals();
            try
            {
                var a = SampleSurface(surface, 400, .04f, 17); var b = SampleSurface(surface, 400, .04f, 17);
                if (a.Count != 400 || !a.Select(p => p.point).SequenceEqual(b.Select(p => p.point))) throw new Exception("Tree bake must be deterministic.");
                for (int i = 0; i < a.Count; i++) for (int j = 0; j < i; j++)
                    if (Vector3.Distance(a[i].point, a[j].point) < .03999f) throw new Exception("Minimum spacing failed.");
                int large = a.Count(p => p.point.x < 10);
                if (large < 310 || large > 390) throw new Exception("Area weighting should favor the 9x larger triangle.");
                if (SampleSurface(surface, 400, 100, 17).Count > 2) throw new Exception("Infeasible bake must return a partial result.");
            }
            finally { UnityEngine.Object.DestroyImmediate(surface); }
        }
    }
    [CustomEditor(typeof(PixelTreeBake))]
    public sealed class PixelTreeBakeInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.LabelField("Foliage Surface Bake", EditorStyles.boldLabel);
            DrawPropertiesExcluding(serializedObject, "m_Script");
            serializedObject.ApplyModifiedProperties();
            var settings = (PixelTreeBake)target;
            EditorGUILayout.LabelField("Baked cards", settings.achievedCount.ToString());
            EditorGUILayout.HelpBox("For bushes, shrubs and trees. Use uniform prefab scale. Minimum spacing is measured in canopy-local units.", MessageType.Info);
            if (GUILayout.Button("Bake leaf cards") && (settings.bakedLeaves == null || EditorUtility.DisplayDialog("Replace baked leaves?", "Replaces the leaf mesh and applies card size and wind to its material.", "Bake", "Cancel")))
                PixelTreeBaker.Bake(settings);
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Prefab creation", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Copy a source hierarchy and bake its selected canopy into an independent foliage prefab. Source assets remain unchanged.", MessageType.None);
            if (GUILayout.Button("Create Foliage Prefab…")) FoliagePrefabWindow.Open(settings);
        }
    }
}
