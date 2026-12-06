using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    public sealed class TerrainPrefabIntegration : AssetPostprocessor
    {
        static readonly HashSet<string> pending=new HashSet<string>();
        static bool preparing;
        static TerrainPrefabIntegration()
        {
            PrefabUtility.prefabInstanceUpdated+=go=>{foreach(var t in go.GetComponentsInChildren<MeshTerrain>(true))TerrainPersistence.Queue(t);};
            EditorApplication.update+=Tick;
        }
        static void OnPostprocessAllAssets(string[] imported,string[] deleted,string[] moved,string[] old)
        {foreach(var path in imported.Concat(moved))if(path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))pending.Add(path);}
        static void Tick()
        {
            if(preparing||EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode||BuildPipeline.isBuildingPlayer)return;
            var paths=pending.ToArray();pending.Clear();foreach(var path in paths)try{Prepare(path);}catch(Exception error){Debug.LogException(error);}
        }
        public static void Prepare(string path)
        {
            if(preparing || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath==path)return;
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);if(!prefab)return;
            var terrains=prefab.GetComponentsInChildren<MeshTerrain>(true);if(terrains.Length==0)return;
            bool stale=terrains.Any(t=>t.storage==TerrainStorage.RegenerateOnLoad?t.bakedData!=null:!t.bakedData||t.bakedData.owner!=path+"|"+t.Identity||t.chunks.Any(c=>!t.bakedData.chunks.Any(b=>b.coordinate==c.coordinate&&b.surface&&b.sourceHash==t.SourceHash(c)&&((t.grassEnabled&&t.bakeGrass)==(bool)b.grass)&&(!(t.grassEnabled&&t.bakeGrass)||b.grassHash==TerrainGrass.SourceHash(t,c))&&((t.collision&&t.bakeCollision)==(bool)b.collision))));
            if(!stale)return;
            preparing=true;GameObject contents=null;
            try
            {
                contents=PrefabUtility.LoadPrefabContents(path);
                foreach(var t in contents.GetComponentsInChildren<MeshTerrain>(true))TerrainPersistence.Persist(t,path);
                PrefabUtility.SaveAsPrefabAsset(contents,path);
            }
            finally{if(contents)PrefabUtility.UnloadPrefabContents(contents);preparing=false;}
        }
    }
}
