using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PixelDemo
{
    public static class UpstreamDemoSetup
    {
        static readonly string Root = TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/Upstream/";

        [MenuItem("Tools/Pixel Pipeline/Open Upstream Grass Demo")]
        public static void OpenGrassDemo() => Open(Root + "Scenes/Test/ShaderTest.unity");

        [MenuItem("Tools/Pixel Pipeline/Open Upstream Recovery Scene")]
        public static void OpenRecovery() => Open(Root + "_Recovery/0.unity");

        static void Open(string path)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Stop Play Mode before opening an upstream scene.");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.OpenScene(path);
            var objects = scene.GetRootGameObjects();
            var spawner = objects.SelectMany(o => o.GetComponentsInChildren<GrassSpawner>(true)).FirstOrDefault();
            if (spawner != null)
            {
                Selection.activeGameObject = spawner.gameObject;
                Debug.Log($"Upstream grass demo ready: {spawner.grassCount} requested instances; material: {spawner.grassMaterial.name}; terrain mask: {spawner.terrainLayer.value}. Press Play to generate grass.");
            }
            var camera = objects.SelectMany(o => o.GetComponentsInChildren<Camera>(true)).FirstOrDefault(c => c.CompareTag("MainCamera"));
            if (camera != null && SceneView.lastActiveSceneView != null)
                SceneView.lastActiveSceneView.LookAt(camera.transform.position + camera.transform.forward * 15f, camera.transform.rotation, 12f);
        }
    }
}
