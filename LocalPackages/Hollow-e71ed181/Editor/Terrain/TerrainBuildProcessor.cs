using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Editor
{
    public sealed class TerrainBuildProcessor : IProcessSceneWithReport
    {
        public int callbackOrder=>0;
        public void OnProcessScene(Scene scene,BuildReport report)
        {
            if(report==null)return;
            foreach(var terrain in scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<MeshTerrain>(true)))
            {
                Validate(terrain,scene.path);
                // The build scene is a disposable copy. It carries source and only
                // requested immutable payload references, never editor working data.
                terrain.Cache=null;
                if(terrain.storage==TerrainStorage.RegenerateOnLoad)terrain.bakedData=null;
                else
                {
                    var filtered=ScriptableObject.CreateInstance<TerrainBakedData>();filtered.name=terrain.name+" Build Payload";filtered.owner=terrain.bakedData.owner;
                    foreach(var chunk in terrain.bakedData.chunks)filtered.chunks.Add(new TerrainPersistedChunk{coordinate=chunk.coordinate,sourceHash=chunk.sourceHash,grassHash=chunk.grassHash,surface=chunk.surface,
                        collision=terrain.collision&&terrain.bakeCollision?chunk.collision:null,grass=terrain.grassEnabled&&terrain.bakeGrass?chunk.grass:null});
                    terrain.bakedData=filtered;
                }
                foreach(var view in terrain.GetComponentsInChildren<TerrainChunkView>(true).Where(view=>view.transform.parent==terrain.transform).ToArray())UnityEngine.Object.DestroyImmediate(view.gameObject);
                if(terrain.GetComponentsInChildren<TerrainChunkView>(true).Any(view=>view.transform.parent==terrain.transform))throw new BuildFailedException("Generated terrain children leaked into build scene: "+scene.path);
            }
            // Includes inactive and nested prefabs, even when referenced by a
            // spawner rather than instantiated directly in this scene.
            if(string.IsNullOrEmpty(scene.path))return;
            foreach(string path in AssetDatabase.GetDependencies(scene.path,true).Where(path=>path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase)))
            {
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);if(!prefab)continue;
                // Verify prefab scattering in its own editing context, never against the open scene.
                if(prefab.GetComponentInChildren<TerrainScatterOwner>(true))
                {
                    GameObject contents=null;
                    try
                    {
                        contents=PrefabUtility.LoadPrefabContents(path);
                        foreach(var terrain in contents.GetComponentsInChildren<MeshTerrain>(true))Validate(terrain,path);
                    }
                    finally {if(contents)PrefabUtility.UnloadPrefabContents(contents);}
                }
                foreach(var terrain in prefab.GetComponentsInChildren<MeshTerrain>(true))
                {
                    Validate(terrain,path,false);
                    if(terrain.GetComponentsInChildren<TerrainChunkView>(true).Any(view=>view.transform.parent==terrain.transform))throw new BuildFailedException("Save terrain prefab to remove generated children before building: "+path);
                    if(terrain.storage==TerrainStorage.RegenerateOnLoad&&terrain.bakedData)throw new BuildFailedException("Save Regenerate terrain prefab to remove baked references: "+path);
                }
            }
        }
        static void Validate(MeshTerrain terrain,string path,bool validateScatter=true)
        {
            try {if(validateScatter)TerrainScatterIntegration.RequireCurrent(terrain,"Build "+path);}
            catch(InvalidOperationException error){throw new BuildFailedException(error.Message);}
            if(terrain.storage==TerrainStorage.RegenerateOnLoad)return;
            if(!terrain.bakedData)throw new BuildFailedException("Save terrain to create its surface payload before building: "+path+" / "+terrain.name);
            foreach(var source in terrain.chunks)
            {
                var saved=terrain.bakedData.chunks.Find(chunk=>chunk.coordinate==source.coordinate);
                if(saved==null||!saved.surface||saved.sourceHash!=terrain.SourceHash(source)||terrain.grassEnabled&&terrain.bakeGrass&&(!saved.grass||saved.grassHash!=TerrainGrass.SourceHash(terrain,source))||terrain.collision&&terrain.bakeCollision&&!saved.collision)
                    throw new BuildFailedException("Save terrain to refresh its requested payloads before building: "+path+" / "+terrain.name+" / "+source.coordinate);
            }
        }
    }
}
