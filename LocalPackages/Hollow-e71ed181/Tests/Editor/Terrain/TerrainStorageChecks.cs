using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Editor
{
    public static class TerrainStorageChecks
    {
        public static void Run()
        {
            string root="Assets/TerrainAuthoring/Editor/Storage-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(root);AssetDatabase.Refresh();
            var scene=SceneManager.GetActiveScene();var t=new GameObject("Storage fixture").AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=3;t.cellSize=Vector2.one;t.palette=TerrainPaletteBuilder.DefaultPalette();t.AddChunk(Vector2Int.zero);TerrainPersistence.Reconcile(t);
            try
            {
                string path=root+"/Source.unity";EditorSceneManager.SaveScene(scene,path);
                TerrainValidation.Require(t.bakedData&&!EditorUtility.IsPersistent(t.Cache)&&!EditorUtility.IsPersistent(t.Cache.chunks[0].mesh),"Working meshes must stay private after save");
                var saved=t.bakedData.chunks[0].surface;var before=saved.vertices;
                t.SetSample(0,0,4);TerrainPersistence.Reconcile(t);AssetDatabase.SaveAssets();
                TerrainValidation.Require(before.SequenceEqual(saved.vertices),"Unrelated asset save flushed an unsaved terrain edit");
                EditorSceneManager.SaveScene(scene);TerrainValidation.Require(saved==t.bakedData.chunks[0].surface&&!before.SequenceEqual(saved.vertices),"Normal save updates only owned saved surface with stable asset identity");
                foreach(bool regenerate in new[]{false,true})foreach(bool grass in new[]{false,true})foreach(bool collision in new[]{false,true})foreach(bool bakeGrass in new[]{false,true})foreach(bool bakeCollision in new[]{false,true})
                {
                    Array.Fill(t.chunks[0].heights,0);
                    t.storage=regenerate?TerrainStorage.RegenerateOnLoad:TerrainStorage.Baked;t.grassEnabled=grass;t.collision=collision;t.bakeGrass=bakeGrass;t.bakeCollision=bakeCollision;TerrainPersistence.Persist(t,path);
                    TerrainValidation.Require(regenerate?!t.bakedData:t.bakedData&&t.bakedData.chunks[0].surface&&((bool)t.bakedData.chunks[0].grass==(grass&&bakeGrass)),"Storage payload selection");
                    if(!regenerate)TerrainValidation.Require((bool)t.bakedData.chunks[0].collision==(collision&&bakeCollision),"Independent collision payload");
                    t.InitializeRuntime();var working=t.Cache.chunks[0];
                    TerrainValidation.Require(working.mesh&&working.grass.Count>0==grass,"Enabled unbaked grass regenerates; disabled stays off");
                    TerrainValidation.Require((bool)t.GetComponentInChildren<MeshCollider>()==collision,"Enabled unbaked collision regenerates; disabled stays off");
                    if(!regenerate)TerrainValidation.Require(working.mesh==t.bakedData.chunks[0].surface&&!working.ownsMesh,"Saved runtime geometry starts read-only");
                    var asset=t.bakedData?t.bakedData.chunks[0].surface:null;var vertices=asset?asset.vertices:null;
                    t.SetSample(1,1,t.chunks[0].heights[4]+.1f);t.RebuildChunk(t.chunks[0]);TerrainValidation.Require(working.ownsMesh&&(!asset||asset!=working.mesh&&vertices.SequenceEqual(asset.vertices)),"Runtime edit copies shared saved geometry before mutation");
                    TerrainPersistence.Reconcile(t,true);
                }
                t.storage=TerrainStorage.Baked;t.grassEnabled=true;t.bakeGrass=false;t.collision=true;t.bakeCollision=false;TerrainPersistence.Persist(t,path);
                t.Cache.Release();t.Cache=null;TerrainPersistence.Reconcile(t);
                TerrainValidation.Require(t.Cache.chunks[0].grass.Count>0&&t.GetComponentInChildren<MeshCollider>()&&!t.bakedData.chunks[0].grass&&!t.bakedData.chunks[0].collision,"Cold editor load regenerates enabled unbaked features without adding payload references");
                t.storage=TerrainStorage.Baked;t.dataDirectory=root+"/Custom";TerrainPersistence.Persist(t,path);TerrainValidation.Require(AssetDatabase.GetAssetPath(t.bakedData).StartsWith(t.dataDirectory+"/",StringComparison.Ordinal),"Custom data location");
                var previous=t.bakedData;t.dataDirectory="../Outside";bool rejected=false;try{TerrainPersistence.Persist(t,path);}catch(InvalidOperationException){rejected=true;}
                TerrainValidation.Require(rejected&&t.bakedData==previous,"Invalid location must fail without relocation");t.dataDirectory="";
                var clone=UnityEngine.Object.Instantiate(t.gameObject).GetComponent<MeshTerrain>();
                try{TerrainPersistence.Reconcile(clone);TerrainPersistence.Persist(clone,path);TerrainValidation.Require(clone.bakedData!=t.bakedData&&clone.Identity!=t.Identity,"Duplicated roots own separate saved payloads");}
                finally{UnityEngine.Object.DestroyImmediate(clone.gameObject);}
                Array.Fill(t.chunks[0].heights,0);Array.Fill(t.chunks[0].ground,(byte)12);Array.Fill(t.chunks[0].grass,GrassRule.Forced);t.grassEnabled=t.bakeGrass=true;TerrainPersistence.Persist(t,path);
                var indices=t.Cache.chunks[0].grass.Select(g=>g.index).ToArray();t.InitializeRuntime();
                TerrainValidation.Require(t.Cache.chunks[0].grass.Count==36&&t.Cache.chunks[0].grass.All(g=>g.forced&&g.style==5&&g.normal==Vector3.up)&&indices.SequenceEqual(t.Cache.chunks[0].grass.Select(g=>g.index)),"Compact saved grass preserves Forced, fallback style, normals and stable instance indices");TerrainPersistence.Reconcile(t);
                CheckPrefabs(t,root);
                foreach(var view in t.GetComponentsInChildren<TerrainChunkView>(true))TerrainValidation.Require((view.gameObject.hideFlags&(HideFlags.DontSaveInEditor|HideFlags.DontSaveInBuild))==(HideFlags.DontSaveInEditor|HideFlags.DontSaveInBuild),"Generated children cannot serialize");
            }
            finally{UnityEngine.Object.DestroyImmediate(t.gameObject);AssetDatabase.DeleteAsset(root);}
        }
        static void CheckPrefabs(MeshTerrain source,string root)
        {
            string basePath=root+"/Inactive.prefab",variantPath=root+"/Variant.prefab",nestedPath=root+"/Nested.prefab";
            source.gameObject.SetActive(false);PrefabUtility.SaveAsPrefabAsset(source.gameObject,basePath);source.gameObject.SetActive(true);TerrainPrefabIntegration.Prepare(basePath);
            var saved=AssetDatabase.LoadAssetAtPath<GameObject>(basePath).GetComponent<MeshTerrain>();
            TerrainValidation.Require(saved.bakedData&&saved.bakedData.owner==basePath+"|"+saved.Identity&&saved.GetComponentsInChildren<TerrainChunkView>(true).Length==0,"Inactive prefab owns payload and excludes generated children");
            var instance=(GameObject)PrefabUtility.InstantiatePrefab(saved.gameObject);var nested=new GameObject("Nested terrain prefabs");
            try
            {
                var terrain=instance.GetComponent<MeshTerrain>();terrain.SetSample(1,1,7);TerrainPersistence.Reconcile(terrain);PrefabUtility.SaveAsPrefabAsset(instance,variantPath);TerrainPrefabIntegration.Prepare(variantPath);
                var variant=AssetDatabase.LoadAssetAtPath<GameObject>(variantPath).GetComponent<MeshTerrain>();TerrainValidation.Require(variant.bakedData&&variant.bakedData!=saved.bakedData&&variant.bakedData.owner==variantPath+"|"+variant.Identity,"Variant owns independent payload");
                instance.transform.SetParent(nested.transform,false);var second=(GameObject)PrefabUtility.InstantiatePrefab(variant.gameObject);second.transform.SetParent(nested.transform,false);
                PrefabUtility.SaveAsPrefabAsset(nested,nestedPath);TerrainPrefabIntegration.Prepare(nestedPath);
                var children=AssetDatabase.LoadAssetAtPath<GameObject>(nestedPath).GetComponentsInChildren<MeshTerrain>(true);
                TerrainValidation.Require(children.Length==2&&children[0].Identity!=children[1].Identity&&children[0].bakedData!=children[1].bakedData&&children.All(t=>t.bakedData.owner==nestedPath+"|"+t.Identity),"Nested inactive prefab terrains isolate copied identities and payloads");
            }
            finally{UnityEngine.Object.DestroyImmediate(nested);if(instance)UnityEngine.Object.DestroyImmediate(instance);}
        }
    }
}
