using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    /// <summary>Canonical signature checks independent of generation notifications and transient scene identity.</summary>
    public static class TerrainScatterFingerprintChecks
    {
        [Serializable] public sealed class Result { public bool passed;public int assertions;public string details; }
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before fingerprint checks.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes before fingerprint checks.");
            var result=new Result();void Require(bool condition,string message){result.assertions++;if(!condition)throw new InvalidOperationException(message);}
            var scene=EditorSceneManager.NewPreviewScene();var copyScene=EditorSceneManager.NewPreviewScene();
            string folder="Assets/__TerrainScatterFingerprintChecks_"+Guid.NewGuid().ToString("N");AssetDatabase.CreateFolder("Assets",folder.Substring(7));
            GameObject contents=null;
            try
            {
                var prop=new GameObject("Fingerprint prop");SceneManager.MoveGameObjectToScene(prop,scene);prop.AddComponent<BoxCollider>();
                var prefab=PrefabUtility.SaveAsPrefabAsset(prop,folder+"/Prop.prefab");UnityEngine.Object.DestroyImmediate(prop);
                var profile=ScriptableObject.CreateInstance<TerrainScatterProfile>();profile.Entries.Add(new TerrainScatterEntry{Prefab=prefab,Id="stable-entry"});
                AssetDatabase.CreateAsset(profile,folder+"/Profile.asset");AssetDatabase.SaveAssets();
                var go=new GameObject("Fingerprint terrain");go.SetActive(false);SceneManager.MoveGameObjectToScene(go,scene);
                var terrain=go.AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=3;terrain.grassEnabled=false;terrain.runtimeAtlasEnabled=false;terrain.storage=TerrainStorage.RegenerateOnLoad;
                terrain.AddChunk(Vector2Int.zero);terrain.AddChunk(new Vector2Int(-2,3));terrain.EnsureAppearance();
                var owner=go.AddComponent<TerrainScatterOwner>();owner.ObstacleLayers=0;
                var brush=Region(owner,"brush",profile,TerrainScatterMode.Brush);brush.Mask.Paint(Vector2.zero,1,1,0,false);
                var corridor=Region(owner,"corridor",profile,TerrainScatterMode.Corridor);var spline=corridor.gameObject.AddComponent<SplineContainer>();
                spline.Spline=new Spline(new[]{new BezierKnot(Vector3.zero),new BezierKnot(new Vector3(6,0,2))});spline.Spline.SetTangentMode(TangentMode.Linear);
                string baselineGlobal=TerrainScatterFingerprint.GlobalSettings(owner),baselineProfile=TerrainScatterFingerprint.Profile(profile);
                string baseline=Signature(owner);Require(Signature(owner)==baseline,"Repeated read-only fingerprinting is stable.");
                uint revision=terrain.SourceRevision;float height=terrain.chunks[0].heights[0];terrain.chunks[0].heights[0]=height+1;
                Require(terrain.SourceRevision==revision&&Signature(owner)!=baseline,"Direct sample-array edits change the signature without a source notification.");
                Require(TerrainScatterFingerprint.GlobalSettings(owner)==baselineGlobal,"Local sample edits do not alter global settings dependencies.");
                terrain.chunks[0].heights[0]=height;Require(Signature(owner)==baseline,"Restoring direct sample contents restores the canonical signature.");
                byte ground=terrain.chunks[0].ground[0];terrain.chunks[0].ground[0]=(byte)(ground+1);
                Require(Signature(owner)!=baseline,"Direct material-array edits enter the bulk chunk hash.");terrain.chunks[0].ground[0]=ground;
                byte wall=terrain.chunks[0].walls[0];terrain.chunks[0].walls[0]=(byte)(wall+1);
                Require(Signature(owner)!=baseline,"Direct wall-array edits enter the bulk chunk hash.");terrain.chunks[0].walls[0]=wall;
                var grass=terrain.chunks[0].grass[0];terrain.chunks[0].grass[0]=GrassRule.Disabled;
                Require(Signature(owner)!=baseline,"Direct grass-rule-array edits enter the bulk chunk hash.");terrain.chunks[0].grass[0]=grass;
                terrain.chunks.Reverse();Require(Signature(owner)==baseline,"Chunk list order does not change canonical coordinate-ordered sources.");terrain.chunks.Reverse();
                float sharpness=terrain.blendSharpness;terrain.blendSharpness+=1;Require(TerrainScatterFingerprint.GlobalSettings(owner)!=baselineGlobal,"Global terrain setting edits invalidate global reuse dependencies.");Require(Signature(owner)!=baseline,"Terrain settings remain part of the signature when bulk chunks are skipped by SerializedObject.");terrain.blendSharpness=sharpness;
                byte mask=brush.Mask.Tiles[0].Samples[0];brush.Mask.Tiles[0].Samples[0]=(byte)(mask==0?255:0);
                Require(Signature(owner)!=baseline,"Direct mask-byte edits invalidate without a cache notification.");brush.Mask.Tiles[0].Samples[0]=mask;
                var knot=spline.Spline[1];var originalKnot=knot;knot.Position=new Vector3(12,0,4);spline.Spline[1]=knot;
                Require(Signature(owner)!=baseline,"Spline knot edits enter the canonical serialized source.");spline.Spline[1]=originalKnot;
                float weight=profile.Entries[0].Weight;profile.Entries[0].Weight=weight+1;
                Require(TerrainScatterFingerprint.Profile(profile)!=baselineProfile,"Profile dependency stamps include unsaved serialized entry changes.");
                Require(Signature(owner)!=baseline,"Unsaved shared profile edits invalidate on the next call.");profile.Entries[0].Weight=weight;
                Require(TerrainScatterFingerprint.GlobalSettings(owner)==baselineGlobal&&TerrainScatterFingerprint.Profile(profile)==baselineProfile,"Restored settings and profiles recover their dependency keys.");
                Require(Signature(owner)==baseline,"All restored sources agree with the original signature.");
                terrain.RenewIdentity();owner.OwnershipId=Guid.NewGuid().ToString("N");
                Require(Signature(owner)==baseline,"Ownership and persistence identities do not enter persisted source signatures.");
                var duplicate=UnityEngine.Object.Instantiate(go);SceneManager.MoveGameObjectToScene(duplicate,copyScene);duplicate.name="Disposable build scene copy";
                var duplicateOwner=duplicate.GetComponent<TerrainScatterOwner>();
                Require(duplicateOwner.Regions[0].Owner==duplicateOwner&&duplicateOwner.Regions[0]!=brush,"Whole-root cloning remaps source references.");
                Require(Signature(duplicateOwner)==baseline,"Equivalent whole-root copies agree across different scene handles, root names and object instance IDs.");
                string path=folder+"/Authoring.prefab";Require(PrefabUtility.SaveAsPrefabAsset(go,path),"The signature fixture saves as a prefab asset.");
                contents=PrefabUtility.LoadPrefabContents(path);var isolated=contents.GetComponent<TerrainScatterOwner>();
                Require(Signature(isolated)==baseline,"Isolated prefab contents agree with equivalent scene sources.");
                isolated.Terrain.chunks[0].heights[0]+=2;Require(Signature(isolated)!=baseline,"Direct edits in isolated prefab contents are still detected.");
                Require(Signature(owner)==baseline&&Signature(duplicateOwner)==baseline,"Fingerprinting and isolated-content edits do not mutate the original or disposable copy.");
                result.passed=true;result.details="Canonical coordinate ordering; direct height/material/wall/grass/mask/spline/profile edits without notifications; stable persistence identities; remapped whole-root/disposable-scene copies; isolated prefab source agreement and read-only isolation passed.";
            }
            finally
            {
                if(contents)PrefabUtility.UnloadPrefabContents(contents);
                EditorSceneManager.ClosePreviewScene(scene);EditorSceneManager.ClosePreviewScene(copyScene);AssetDatabase.DeleteAsset(folder);
            }
            return result;
        }
        static string Signature(TerrainScatterOwner owner)=>TerrainScatterFingerprint.Compute(owner,new TerrainScatterObstacles(owner));
        static TerrainScatterRegion Region(TerrainScatterOwner owner,string id,TerrainScatterProfile profile,TerrainScatterMode mode)
        {
            var go=new GameObject(id);go.transform.SetParent(owner.transform,false);var region=go.AddComponent<TerrainScatterRegion>();
            region.Owner=owner;region.Profile=profile;region.LayoutId=id;region.Mode=mode;owner.Regions.Add(region);return region;
        }
    }
}
