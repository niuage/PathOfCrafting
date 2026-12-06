using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    public static class WaterIntegrationChecks
    {
        [MenuItem("Tools/Terrain Authoring/Water/Run Integration Checks")]
        public static string Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Water checks require Edit Mode.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes first.");
            var previous=SceneManager.GetActiveScene();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            string folder="Assets/__WaterIntegrationChecks_"+Guid.NewGuid().ToString("N");
            var passed=new List<string>();
            try
            {
                SceneManager.SetActiveScene(scene);
                var terrain=new GameObject("Water grass fixture").AddComponent<MeshTerrain>();
                terrain.samplesX=terrain.samplesZ=3;terrain.cellSize=Vector2.one;terrain.runtimeAtlasEnabled=false;
                terrain.palette=TerrainPaletteBuilder.DefaultPalette();terrain.storage=TerrainStorage.RegenerateOnLoad;
                var chunk=terrain.AddChunk(Vector2Int.zero);
                for(int i=0;i<chunk.heights.Length;i++)chunk.heights[i]=0;
                terrain.NotifyChanged();TerrainPersistence.Reconcile(terrain,true);
                var cached=terrain.Cache.chunks[0];int authoredCount=cached.grass.Count;
                Require(authoredCount>0,"Fixture must generate grass.");
                string grassHash=TerrainGrass.SourceHash(terrain,chunk),surfaceHash=terrain.SourceHash(chunk);
                var rules=chunk.grass.ToArray();
                var waterObject=new GameObject("Polygon water");waterObject.transform.position=Vector3.up;
                var polygon=waterObject.AddComponent<WaterPolygon>();var water=waterObject.GetComponent<WaterSurface>();water.ownerTerrain=terrain;
                Require(polygon.TrySetPoints(new[]{Vector2.zero,new Vector2(2,0),new Vector2(2,2),new Vector2(0,2)},out _),"Set rectangular outline.");
                Require(TerrainWaterOccupancy.IsSubmerged(terrain,new Vector3(1,0,1)),"A root below the water is submerged.");
                Require(!TerrainWaterOccupancy.IsSubmerged(terrain,new Vector3(1,1,1)),"A root exactly on the surface remains visible.");
                Require(!TerrainWaterOccupancy.IsSubmerged(terrain,new Vector3(3,0,1)),"Outside roots remain visible.");
                var renderer=terrain.GetComponent<TerrainGrassRenderer>();
                var rebuild=typeof(TerrainGrassRenderer).GetMethod("Rebuild",BindingFlags.Instance|BindingFlags.NonPublic);
                rebuild.Invoke(renderer,null);
                Require(renderer.InstanceCount==0,"Submerged grass is filtered from visible batches.");
                Require(cached.grass.Count==authoredCount&&chunk.grass.SequenceEqual(rules),"Filtering preserves authored rules and cached placements.");
                Require(grassHash==TerrainGrass.SourceHash(terrain,chunk)&&surfaceHash==terrain.SourceHash(chunk),"Water never invalidates the terrain atlas or source grass payload.");
                passed.Add("Grass visibility, boundary tolerance, retained authored/baked placements and atlas isolation");
                int submergedSignature=TerrainWaterOccupancy.Signature(terrain);
                water.enabled=false;rebuild.Invoke(renderer,null);
                Require(renderer.InstanceCount==authoredCount,"Disabling water restores every authored grass placement.");
                Require(submergedSignature!=TerrainWaterOccupancy.Signature(terrain),"Disabling water invalidates visible batch signature.");
                water.enabled=true;water.RefreshGeometry();rebuild.Invoke(renderer,null);
                Require(renderer.InstanceCount==0,"Re-enabled water suppresses roots again.");
                passed.Add("Disable/enable restoration and derived batch invalidation");

                TerrainExporter.ExportPrefab(terrain,folder,4);
                string prefabPath=Directory.GetFiles(folder,"*.prefab").Single().Replace('\\','/');
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Require(prefab&&prefab.GetComponentsInChildren<WaterSurface>(true).Length==1,"Unity prefab retains standalone water registration.");
                Require(prefab.GetComponentsInChildren<WaterPolygon>(true).Length==0,"Static export does not retain terrain-authoring dependencies.");
                var exported=prefab.GetComponentInChildren<WaterSurface>(true);
                Require(exported.surfaceRenderers.Length>0,"Unity prefab retains water sections.");
                foreach(var section in exported.surfaceRenderers)
                {
                    Require(section.sharedMaterial&&AssetDatabase.Contains(section.sharedMaterial),"Exported water material is persistent.");
                    Require(section.GetComponent<MeshFilter>().sharedMesh&&AssetDatabase.Contains(section.GetComponent<MeshFilter>().sharedMesh),"Exported water mesh is persistent.");
                    Require(!section.GetComponent<Collider>(),"Water exports do not create a blocking collider.");
                    Require(section.GetComponent<MeshFilter>().sharedMesh.uv2.Length==0,"Polygon prefab exports require no baked shoreline/depth channel.");
                }
                var instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab,scene);
                var second=(GameObject)PrefabUtility.InstantiatePrefab(prefab,scene);second.transform.position=Vector3.right*10;
                Require(instance.GetComponentInChildren<WaterSurface>()!=second.GetComponentInChildren<WaterSurface>(),"Exported prefab instances have independent registrations.");
                var firstSurface=instance.GetComponentInChildren<WaterSurface>();var secondSurface=second.GetComponentInChildren<WaterSurface>();
                Require(firstSurface.IsValid&&secondSurface.IsValid,"Translated export instances remain valid.");
                Require(firstSurface.GetRenderMesh(firstSurface.surfaceRenderers[0])==secondSurface.GetRenderMesh(secondSurface.surfaceRenderers[0]),"Flat exported instances safely reuse immutable mesh assets.");
                instance.transform.rotation=Quaternion.Euler(20,35,12);Require(!firstSurface.IsValid,"Unsupported rotation is explained rather than rewriting meshes.");instance.transform.rotation=Quaternion.identity;
                EditorSceneManager.SaveScene(scene,folder+"/RoundTrip.unity");
                AssetDatabase.CopyAsset(folder+"/RoundTrip.unity",folder+"/RoundTripReopen.unity");
                var reopened=EditorSceneManager.OpenScene(folder+"/RoundTripReopen.unity",OpenSceneMode.Additive);
                try
                {
                    var restored=reopened.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<WaterSurface>(true)).ToArray();
                    Require(restored.Length==3&&restored.Count(s=>s.GetComponent<WaterPolygon>())==1,"Editable polygon and both exported instances survive scene save and reopen.");
                    foreach(var surface in restored)foreach(var section in surface.surfaceRenderers)
                    {
                        Require(section.GetComponent<MeshFilter>().sharedMesh&&(surface.GetComponent<WaterPolygon>()||AssetDatabase.Contains(section.GetComponent<MeshFilter>().sharedMesh)),"Scene reopen retains exported mesh assets and regenerates editable polygon meshes.");
                        Require(surface.GetRenderMesh(section),"Scene reopen draws the persistent flat mesh.");
                    }
                }
                finally{EditorSceneManager.CloseScene(reopened,true);SceneManager.SetActiveScene(scene);}
                passed.Add("Static Unity export, persistent mesh/material dependencies, collider policy and multiple instances");
                string source=JsonUtility.ToJson(polygon);var originalPoints=polygon.Points.ToArray();var originalMesh=waterObject.GetComponent<MeshFilter>().sharedMesh;
                terrain.SetSample(1,1,3);TerrainPersistence.Reconcile(terrain,true);
                Require(JsonUtility.ToJson(polygon)==source&&polygon.Points.SequenceEqual(originalPoints)&&waterObject.GetComponent<MeshFilter>().sharedMesh==originalMesh,"Raising terrain never changes water points, height or mesh.");
                Require(!water.IsSubmerged(new Vector3(1,3,1)),"Above-water terrain roots remain visible without changing the polygon.");
                passed.Add("Independent polygon source survives terrain edits; raised roots stay visible");
                var result="PASS: "+string.Join("; ",passed)+". Play Mode stopped: "+!EditorApplication.isPlaying;
                Directory.CreateDirectory("Temp/WaterValidation");File.WriteAllText("Temp/WaterValidation/Integration.txt",result);return result;
            }
            finally
            {
                EditorSceneManager.CloseScene(scene,true);
                if(previous.IsValid()&&previous.isLoaded)SceneManager.SetActiveScene(previous);
                if(AssetDatabase.IsValidFolder(folder))AssetDatabase.DeleteAsset(folder);
            }
        }
        static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    }
}
