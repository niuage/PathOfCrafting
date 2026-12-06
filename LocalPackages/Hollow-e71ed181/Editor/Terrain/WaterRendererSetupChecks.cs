using System;
using System.IO;
using System.Linq;
using TerrainAuthoring.WaterRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    public static class WaterRendererSetupChecks
    {
        [Serializable] public sealed class Result {public bool passed;public int assertions;public string details;}
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Renderer setup checks require Edit Mode.");
            var result=new Result();var quality=QualitySettings.renderPipeline;var graphics=GraphicsSettings.defaultRenderPipeline;
            string folder="Assets/__WaterRendererSetupChecks_"+Guid.NewGuid().ToString("N");
            var scene=EditorSceneManager.NewPreviewScene();UniversalRenderPipelineAsset blocked=null;UniversalRendererData transient=null;
            Undo.IncrementCurrentGroup();int initialGroup=Undo.GetCurrentGroup();
            void Require(bool valid,string message){result.assertions++;if(!valid)throw new InvalidOperationException(message);}
            try
            {
                AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
                var first=ScriptableObject.CreateInstance<UniversalRendererData>();first.name="Fixture default";first.opaqueLayerMask=1<<7;first.transparentLayerMask=1<<9;
                var second=ScriptableObject.CreateInstance<UniversalRendererData>();second.name="Fixture game";
                AssetDatabase.CreateAsset(first,folder+"/Default.asset");AssetDatabase.CreateAsset(second,folder+"/Game.asset");
                var sentinel=ScriptableObject.CreateInstance<RenderObjects>();sentinel.name="Existing renderer feature";sentinel.settings.passTag="Preserve customer settings";
                AssetDatabase.AddObjectToAsset(sentinel,first);first.rendererFeatures.Add(sentinel);
                var existing=ScriptableObject.CreateInstance<WaterRendererFeature>();existing.name="Existing water";existing.reflectionPlaneBudget=3;existing.reflectionRendererIndex=1;
                AssetDatabase.AddObjectToAsset(existing,second);second.rendererFeatures.Add(existing);
                EditorUtility.SetDirty(first);EditorUtility.SetDirty(second);AssetDatabase.SaveAssetIfDirty(first);AssetDatabase.SaveAssetIfDirty(second);
                var pipeline=UniversalRenderPipelineAsset.Create(first);pipeline.name="Fixture pipeline";pipeline.msaaSampleCount=4;
                AssetDatabase.CreateAsset(pipeline,folder+"/Pipeline.asset");SetRenderers(pipeline,new ScriptableRendererData[]{first,second,second},0);
                string pipelineBefore=EditorJsonUtility.ToJson(pipeline),sentinelBefore=EditorJsonUtility.ToJson(sentinel);
                var cameraObject=new GameObject("Fixture camera");SceneManager.MoveGameObjectToScene(cameraObject,scene);var camera=cameraObject.AddComponent<Camera>();
                var status=WaterRendererSetup.Inspect(pipeline,new[]{camera});
                Require(!status.Ready&&status.ConfiguredRenderers==1&&status.TotalRenderers==2,"A feature on renderer 1 must not mark default renderer 0 ready; duplicate renderer references count once.");
                Require(status.Message.Contains("Scene View: renderer 0")&&status.Message.Contains("Game camera 'Fixture camera' (default): renderer 0"),"Read-only diagnostics must identify Scene and Game default renderer indices.");
                Require(!camera.GetComponent<UniversalAdditionalCameraData>(),"Inspecting a camera must not add camera data or construct a renderer.");
                var cameraData=cameraObject.AddComponent<UniversalAdditionalCameraData>();cameraData.SetRenderer(1);
                status=WaterRendererSetup.Inspect(pipeline,new[]{camera});
                Require(!status.Ready&&status.Message.Contains("Game camera 'Fixture camera': renderer 1"),"Explicit camera renderer selection is reported independently from Scene View coverage.");
                SetRenderers(pipeline,new ScriptableRendererData[]{first,second,second},1);cameraData.SetRenderer(0);
                status=WaterRendererSetup.Inspect(pipeline,new[]{camera});
                Require(!status.Ready&&status.Message.Contains("Scene View: renderer 1")&&status.Message.Contains("Game camera 'Fixture camera': renderer 0"),"A configured Scene default must not hide an unconfigured Game camera renderer.");
                cameraData.SetRenderer(99);status=WaterRendererSetup.Inspect(pipeline,new[]{camera});
                Require(status.Message.Contains("missing selection; default fallback): renderer 1"),"Missing camera renderer selections must resolve to the pipeline default without creating renderers.");
                SetRenderers(pipeline,new ScriptableRendererData[]{first,second,second},0);cameraData.SetRenderer(1);

                transient=ScriptableObject.CreateInstance<UniversalRendererData>();blocked=UniversalRenderPipelineAsset.Create(first);SetRenderers(blocked,new ScriptableRendererData[]{first,transient},0);
                Require(!WaterRendererSetup.Configure(blocked,out var blockedReason)&&blockedReason.Contains("Assets")&&!first.rendererFeatures.OfType<WaterRendererFeature>().Any(),"An uneditable later renderer must fail preflight before modifying an earlier editable renderer.");
                Require(WaterRendererSetup.Configure(pipeline,out var configured),configured);
                var created=first.rendererFeatures.OfType<WaterRendererFeature>().Single();
                Require(created.isActive&&created.reflectionRendererIndex==0&&existing.reflectionRendererIndex==1&&existing.reflectionPlaneBudget==3,"Setup adds the default renderer feature with matching reflection index and preserves an existing feature's settings.");
                Require(first.rendererFeatures[0]==sentinel&&EditorJsonUtility.ToJson(sentinel)==sentinelBefore&&first.opaqueLayerMask.value==(1<<7)&&first.transparentLayerMask.value==(1<<9),"Existing feature order, feature settings and renderer masks must stay intact.");
                Require(EditorJsonUtility.ToJson(pipeline)==pipelineBefore&&QualitySettings.renderPipeline==quality&&GraphicsSettings.defaultRenderPipeline==graphics,"Setup must not change pipeline fields, MSAA, Graphics or Quality pipeline selection.");
                CheckMap(first,Require);
                created.Dispose(); // The fixture pipeline is never selected, so no renderer owns its temporary capture service.
                Undo.FlushUndoRecordObjects();Undo.PerformUndo();
                Require(!first.rendererFeatures.OfType<WaterRendererFeature>().Any()&&first.rendererFeatures[0]==sentinel&&existing.isActive,"One Undo must remove the created feature and preserve prior renderer content.");
                Undo.PerformRedo();created=first.rendererFeatures.OfType<WaterRendererFeature>().Single();
                Require(created&&created.isActive&&created.reflectionRendererIndex==0,"Redo must restore the feature subasset and serialized renderer reference.");CheckMap(first,Require);
                EditorUtility.SetDirty(first);AssetDatabase.SaveAssetIfDirty(first);
                string firstPath=AssetDatabase.GetAssetPath(first),beforeSecondCall=File.ReadAllText(firstPath);
                Require(WaterRendererSetup.Configure(pipeline,out var repeated)&&File.ReadAllText(firstPath)==beforeSecondCall&&first.rendererFeatures.OfType<WaterRendererFeature>().Count()==1,repeated+" Repeated setup must be idempotent.");
                Undo.RecordObject(existing,"Disable fixture water");existing.SetActive(false);EditorUtility.SetDirty(existing);AssetDatabase.SaveAssetIfDirty(second);
                Require(!WaterRendererSetup.Inspect(pipeline,new[]{camera}).Ready,"A disabled feature on the Game camera renderer must be reported.");
                Require(WaterRendererSetup.Configure(pipeline,out var activated)&&existing.isActive&&second.rendererFeatures.OfType<WaterRendererFeature>().Count()==1&&existing.reflectionPlaneBudget==3,activated+" Disabled features must be re-enabled in place.");
                Undo.FlushUndoRecordObjects();Undo.PerformUndo();Require(!existing.isActive,"One Undo must restore the existing feature's inactive state.");
                Undo.PerformRedo();Require(existing.isActive,"Redo must re-enable the existing feature.");
                var complete=WaterRendererSetup.Inspect(pipeline,new[]{camera});Require(complete.Ready&&complete.ConfiguredRenderers==2,"Setup must cover both active camera choices and every unique renderer.");
                var external=ScriptableObject.CreateInstance<WaterRendererFeature>();external.name="External fixture water";external.SetActive(false);external.reflectionPlaneBudget=2;
                string externalPath=folder+"/External Water.asset";AssetDatabase.CreateAsset(external,externalPath);
                var externalRenderer=ScriptableObject.CreateInstance<UniversalRendererData>();externalRenderer.name="External feature fixture renderer";
                AssetDatabase.CreateAsset(externalRenderer,folder+"/External Renderer.asset");externalRenderer.rendererFeatures.Add(external);EditorUtility.SetDirty(externalRenderer);AssetDatabase.SaveAssetIfDirty(externalRenderer);
                SetRenderers(pipeline,new ScriptableRendererData[]{first,second,second,externalRenderer},0);
                Require(WaterRendererSetup.Configure(pipeline,out var externalResult)&&external.isActive,externalResult+" Setup must enable an editable external water feature.");
                Require(File.ReadAllText(externalPath).Contains("m_Active: 1"),"The external feature activation must be saved to its own asset file.");
                external.Dispose();AssetDatabase.ImportAsset(externalPath,ImportAssetOptions.ForceUpdate);
                var reloadedExternal=AssetDatabase.LoadAssetAtPath<WaterRendererFeature>(externalPath);
                Require(reloadedExternal.isActive&&reloadedExternal.reflectionPlaneBudget==2,"External feature activation and settings must survive reload.");
                first.renderingMode=RenderingMode.Deferred;
                Require(!WaterRendererSetup.CanConfigure(pipeline,out var unsupported)&&unsupported.Contains("Forward")&&first.renderingMode==RenderingMode.Deferred,"Unsupported renderer modes need clear feedback and must never be silently changed.");
                first.renderingMode=RenderingMode.Forward;
                Require(!WaterRendererSetup.CanConfigure(null,out _),"An unsupported or missing active pipeline must not be configured.");
                EditorUtility.SetDirty(first);AssetDatabase.SaveAssetIfDirty(first);AssetDatabase.ImportAsset(firstPath,ImportAssetOptions.ForceUpdate);
                var reloaded=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(firstPath);CheckMap(reloaded,Require);
                Require(reloaded.rendererFeatures.OfType<WaterRendererFeature>().Count()==1,"Saved renderer reload must retain exactly one water subasset.");
                Require(QualitySettings.renderPipeline==quality&&GraphicsSettings.defaultRenderPipeline==graphics,"All isolated checks leave the actual project pipeline selections unchanged.");
                result.passed=true;result.details="Renderer-index/default fallback diagnostics, read-only camera inspection, all-asset preflight, setup idempotence, feature activation, settings preservation, feature-map save/reload and grouped Undo/Redo passed without changing Graphics or Quality settings.";
                Directory.CreateDirectory("Temp/WaterValidation");File.WriteAllText("Temp/WaterValidation/RendererSetup.txt",JsonUtility.ToJson(result,true));return result;
            }
            finally
            {
                foreach(string guid in AssetDatabase.FindAssets("t:WaterRendererFeature",new[]{folder}))
                {
                    string path=AssetDatabase.GUIDToAssetPath(guid);
                    foreach(var feature in AssetDatabase.LoadAllAssetsAtPath(path).OfType<WaterRendererFeature>())if(feature)feature.Dispose();
                }
                Undo.RevertAllDownToGroup(initialGroup);EditorSceneManager.ClosePreviewScene(scene);
                if(blocked)UnityEngine.Object.DestroyImmediate(blocked);if(transient)UnityEngine.Object.DestroyImmediate(transient);
                AssetDatabase.DeleteAsset(folder);
            }
        }
        static void SetRenderers(UniversalRenderPipelineAsset pipeline,ScriptableRendererData[] renderers,int defaultIndex)
        {
            var serialized=new SerializedObject(pipeline);var list=serialized.FindProperty("m_RendererDataList");list.arraySize=renderers.Length;
            for(int i=0;i<renderers.Length;i++)list.GetArrayElementAtIndex(i).objectReferenceValue=renderers[i];
            serialized.FindProperty("m_DefaultRendererIndex").intValue=defaultIndex;serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        static void CheckMap(UniversalRendererData renderer,Action<bool,string> require)
        {
            var map=new SerializedObject(renderer).FindProperty("m_RendererFeatureMap");require(map.arraySize==renderer.rendererFeatures.Count,"Renderer feature-map length must match serialized feature references.");
            for(int i=0;i<renderer.rendererFeatures.Count;i++)
            {AssetDatabase.TryGetGUIDAndLocalFileIdentifier(renderer.rendererFeatures[i],out string _,out long id);require(map.GetArrayElementAtIndex(i).longValue==id,"Renderer feature-map IDs must survive setup, Undo/Redo and asset reload.");}
        }
    }
}
