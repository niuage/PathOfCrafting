using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    public static class TerrainScatterIntegrationChecks
    {
        [Serializable] public sealed class Result {public bool passed;public int assertions;public string details;}
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before scatter integration checks.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save open scenes before scatter integration checks.");
            var result=new Result();void Require(bool condition,string message){result.assertions++;if(!condition)throw new InvalidOperationException(message);}
            string folder="Assets/__ScatterIntegration_"+Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets",folder.Substring(7));
            var original=SceneManager.GetActiveScene();var selected=Selection.objects;Scene scene=default;GameObject contents=null;
            Undo.IncrementCurrentGroup();int undo=Undo.GetCurrentGroup();
            try
            {
                scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
                var source=GameObject.CreatePrimitive(PrimitiveType.Cube);source.name="Scatter prop";
                var prefab=PrefabUtility.SaveAsPrefabAsset(source,folder+"/Prop.prefab");UnityEngine.Object.DestroyImmediate(source);
                var profile=ScriptableObject.CreateInstance<TerrainScatterProfile>();profile.Density=.5f;
                profile.Entries.Add(new TerrainScatterEntry{Prefab=prefab,Radius=.2f});AssetDatabase.CreateAsset(profile,folder+"/Profile.asset");AssetDatabase.SaveAssets();
                var terrain=new GameObject("Scatter persistence terrain").AddComponent<MeshTerrain>();
                terrain.samplesX=9;terrain.samplesZ=9;terrain.cellSize=Vector2.one;terrain.storage=TerrainStorage.RegenerateOnLoad;terrain.grassEnabled=false;terrain.runtimeAtlasEnabled=false;
                terrain.AddChunk(Vector2Int.zero);for(int z=0;z<9;z++)for(int x=0;x<9;x++)terrain.SetSample(x,z,0,ground:0,grass:GrassRule.Disabled);
                TerrainPersistence.Reconcile(terrain);
                var owner=TerrainScatterAuthoring.GetOrCreateOwner(terrain);owner.ObstacleLayers=0;
                var region=TerrainScatterAuthoring.CreateRegion(owner,TerrainScatterMode.Brush,profile);region.Mask.Paint(new Vector2(4,4),8,1,0,false);
                Require(TerrainScatterAuthoring.Regenerate(owner)&&owner.PlacementCount>0,"Actual generated terrain supports a completed population: "+owner.StatusMessage);
                var instance=owner.PropsRoot.GetComponentInChildren<TerrainScatterInstance>();
                var collider=instance.GetComponent<BoxCollider>();collider.enabled=false;PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
                string layout=region.LayoutId;int seed=region.Seed;int count=owner.PlacementCount;
                var duplicate=GameObjectUtility.DuplicateGameObject(terrain.gameObject);var duplicateOwner=duplicate.GetComponent<TerrainScatterOwner>();
                Require(duplicateOwner.Regions[0]!=region&&duplicateOwner.Regions[0].Owner==duplicateOwner,"Whole terrain duplication remaps region ownership.");
                Require(duplicateOwner.Regions[0].LayoutId==layout&&duplicateOwner.Regions[0].Seed==seed,"Whole terrain duplication preserves layout identity and seed.");
                Require(duplicateOwner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().All(i=>i.Owner==duplicateOwner),"Whole terrain duplication remaps managed instance ownership.");
                Require(TerrainScatterAuthoring.ValidateFreshness(duplicateOwner,out var duplicateError),"Duplicated layout verifies without relying on ownership identity: "+duplicateError);
                UnityEngine.Object.DestroyImmediate(duplicate);
                Require(EditorSceneManager.SaveScene(scene,folder+"/Scene.unity"),"Scene saves without a dialog.");
                Require(TerrainScatterAuthoring.ValidateFreshness(owner,out var saveError),"Native save retains current scatter: "+saveError);
                Require(EditorSceneManager.SaveScene(scene,folder+"/Scene Copy.unity"),"Save As succeeds without a dialog.");
                Require(TerrainScatterAuthoring.ValidateFreshness(owner,out var copyError),"Save As preserves completion signatures: "+copyError);
                EditorSceneManager.CloseScene(scene,true);scene=default;
                scene=EditorSceneManager.OpenScene(folder+"/Scene Copy.unity",OpenSceneMode.Additive);
                terrain=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<MeshTerrain>()).Single();owner=terrain.GetComponent<TerrainScatterOwner>();
                Require(owner.PlacementCount==count&&owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().Length==count,"Scene reload retains ordinary saved props without regeneration.");
                Require(TerrainScatterAuthoring.ValidateFreshness(owner,out var reloadError),"Scene reload retains freshness: "+reloadError);
                Require(owner.PropsRoot.GetComponentsInChildren<TerrainScatterInstance>().Any(i=>!i.GetComponent<BoxCollider>().enabled),"Scene save and reload retain prefab component overrides.");
                TerrainPersistence.Reconcile(terrain);
                var exported=new GameObject("Baked scatter");SceneManager.MoveGameObjectToScene(exported,scene);
                typeof(TerrainExporter).GetMethod("ExportScatter",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{terrain,exported});
                Require(exported.transform.childCount==1,"Prefab export copies Props exactly once.");
                Require(exported.GetComponentsInChildren<TerrainScatterInstance>(true).Length==0&&exported.GetComponentsInChildren<TerrainScatterRegion>(true).Length==0,"Export strips scatter bookkeeping.");
                var exportedColliders=exported.GetComponentsInChildren<BoxCollider>(true);
                Require(exportedColliders.Length==count&&exportedColliders.All(c=>PrefabUtility.IsPartOfPrefabInstance(c.gameObject)),"Export retains ordinary nested prefab connections.");
                Require(exportedColliders.Any(c=>!c.enabled),"Export retains component overrides.");
                var baked=PrefabUtility.SaveAsPrefabAsset(exported,folder+"/Baked.prefab");Require(baked,"Exported props save as a Unity prefab.");UnityEngine.Object.DestroyImmediate(exported);
                Require(TerrainScatterAuthoring.ValidateFreshness(owner,out var exportError),"Export duplication leaves authored output current: "+exportError);
                TerrainPersistence.Persist(terrain);var authoringPrefab=PrefabUtility.SaveAsPrefabAsset(terrain.gameObject,folder+"/Authoring.prefab");Require(authoringPrefab,"Authoring terrain saves as a prefab.");
                contents=PrefabUtility.LoadPrefabContents(folder+"/Authoring.prefab");var isolated=contents.GetComponent<MeshTerrain>();
                TerrainScatterIntegration.RequireCurrent(isolated,"Isolated prefab validation");Require(true,"Isolated prefab content signature agrees with saved source.");
                typeof(TerrainBuildProcessor).GetMethod("Validate",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{isolated,folder+"/Authoring.prefab",true});Require(true,"Build freshness validation supports RegenerateOnLoad terrain prefabs.");
                PrefabUtility.UnloadPrefabContents(contents);contents=null;
                owner.ExclusionMask.Paint(new Vector2(4,4),1,1,0,false);
                Require(!TerrainScatterAuthoring.ValidateFreshness(owner,out _),"Missed notifications cannot hide edited source.");TerrainScatterIntegration.VerifyScene(scene);
                Require(owner.Status==TerrainScatterStatus.Stale,"Native save verification marks a changed completed result stale.");
                bool refused=false;try{TerrainExporter.ExportPrefab(terrain,folder+"/Should Not Exist");}catch(InvalidOperationException){refused=true;}
                Require(refused&&!System.IO.Directory.Exists(folder+"/Should Not Exist"),"Stale export refuses before creating assets.");
                result.passed=true;result.details="Actual terrain grounding, whole-owner duplication, native scene save, Save As, scene reload, prefab overrides, Props export, nested prefab links, isolated authoring prefab/build validation and stale export refusal passed.";
            }
            finally
            {
                if(contents)PrefabUtility.UnloadPrefabContents(contents);
                if(scene.IsValid()&&scene.isLoaded)EditorSceneManager.CloseScene(scene,true);
                if(original.IsValid()&&original.isLoaded)SceneManager.SetActiveScene(original);
                Selection.objects=selected;Undo.RevertAllDownToGroup(undo);AssetDatabase.DeleteAsset(folder);
            }
            return result;
        }
    }
}
