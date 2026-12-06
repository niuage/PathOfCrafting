using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    public static class UpmMigrationChecks
    {
        [MenuItem("Tools/Terrain Authoring/Validate UPM Package and Imported Scenes")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play Mode before package validation.");
            TerrainPackageChecks.Run();
            var failures = new List<string>();
            var scenePaths = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path).ToArray();
            foreach (string path in scenePaths)
            {
                var scene = EditorSceneManager.OpenPreviewScene(path);
                try
                {
                    foreach (var root in scene.GetRootGameObjects())
                        foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                        {
                            int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject);
                            if (missing > 0) failures.Add(path + ": " + transform.name + " has " + missing + " missing scripts");
                        }
                }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
            int shaders = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Runtime" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                shaders++;
                if (!shader || ShaderUtil.ShaderHasError(shader)) failures.Add("Shader import error: " + path);
            }
            if (failures.Count > 0) throw new InvalidOperationException(string.Join("\n", failures));
            string report = "PASS; " + scenePaths.Length + " scenes loaded without missing scripts; " + shaders +
                " runtime shaders imported without errors; core has no Assets dependencies; Play Mode stopped: True";
            Directory.CreateDirectory("Temp");
            File.WriteAllText("Temp/UpmMigration.txt", report);
            Debug.Log(report);
        }
    }
}
