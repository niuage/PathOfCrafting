using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    /// <summary>Make runtime-only instancing visible to Unity's built-in shader stripping analysis.</summary>
    public sealed class TerrainPlantBuildProcessor : IProcessSceneWithReport
    {
        public int callbackOrder => 1;
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || !UsesPlants(scene)) return;
            var shader = Resources.Load<Shader>("TerrainAuthoring/TerrainPlants");
            if (!shader) throw new BuildFailedException("Painted Plants shader is missing from the package Resources folder.");
            // Unity strips INSTANCING_ON when no serialized Renderer uses an instanced material,
            // even for shaders/SVCs in Resources. This disabled, single support renderer exists only
            // in the disposable build scene, never in the customer's authored scene or prefab.
            var support = new GameObject("Painted plant rendering support") { hideFlags = HideFlags.HideInHierarchy };
            SceneManager.MoveGameObjectToScene(support, scene);
            var mesh = new Mesh { name = "Plant instancing support" };
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }; mesh.triangles = new[] { 0, 1, 2 };
            mesh.RecalculateBounds(); support.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = support.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(shader) { name = "Plant instancing support", enableInstancing = true };
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false; renderer.enabled = false;
        }
        static bool UsesPlants(Scene scene)
        {
            if (scene.GetRootGameObjects().Any(root => root.GetComponentsInChildren<TerrainPlants>(true).Length > 0)) return true;
            var dependencies = string.IsNullOrEmpty(scene.path) ? new string[0] : AssetDatabase.GetDependencies(scene.path, true);
            // Include prefabs referenced by spawners and prefabs loaded from Resources at runtime.
            return dependencies.Concat(AssetDatabase.GetAllAssetPaths().Where(path => path.Contains("/Resources/")))
                .Where(path => path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase)).Distinct()
                .Any(path => { var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path); return prefab && prefab.GetComponentInChildren<TerrainPlants>(true); });
        }
    }
}
