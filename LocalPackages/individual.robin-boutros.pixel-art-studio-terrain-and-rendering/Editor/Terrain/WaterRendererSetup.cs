using System;
using System.Collections.Generic;
using System.Text;
using TerrainAuthoring.WaterRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TerrainAuthoring.Editor
{
    /// <summary>Read camera selection without constructing renderers; configure only the selected pipeline's renderer assets.</summary>
    public static class WaterRendererSetup
    {
        public sealed class Status
        {
            public bool Ready,CanConfigure;
            public int DefaultRendererIndex,ConfiguredRenderers,TotalRenderers;
            public string Message,SetupReason;
        }
        public static UniversalRenderPipelineAsset ActivePipeline
        {
            get
            {
                var selected=QualitySettings.renderPipeline;
                return (selected?selected:GraphicsSettings.currentRenderPipeline) as UniversalRenderPipelineAsset;
            }
        }
        public static Status ReadStatus()
        {
            var cameras=new List<Camera>();
            foreach(var camera in Camera.allCameras)
                if(camera&&camera.cameraType==CameraType.Game&&camera.gameObject.scene.IsValid()&&!EditorSceneManager.IsPreviewScene(camera.gameObject.scene))cameras.Add(camera);
            return Inspect(ActivePipeline,cameras);
        }
        public static Status Inspect(UniversalRenderPipelineAsset pipeline,IEnumerable<Camera> cameras=null)
        {
            var status=new Status();
            if(!pipeline)
            {
                status.Message="Water rendering needs a Universal Render Pipeline asset in the active Quality or Graphics settings. Select a pipeline using a Forward Universal Renderer, then enable water rendering here.";
                status.SetupReason="Select a Universal Render Pipeline asset first.";return status;
            }
            ReadRenderers(pipeline,out var renderers,out int defaultIndex);status.DefaultRendererIndex=defaultIndex;
            var message=new StringBuilder("Pipeline: ").Append(pipeline.name).AppendLine();
            bool ready=true;var seen=new HashSet<ScriptableRendererData>();
            for(int i=0;i<renderers.Length;i++)
            {
                var data=renderers[i];if(data&&!seen.Add(data))continue;
                status.TotalRenderers++;
                if(IsConfigured(data))status.ConfiguredRenderers++;else ready=false;
            }
            message.Append("Renderer coverage: ").Append(status.ConfiguredRenderers).Append('/').Append(status.TotalRenderers).AppendLine(" configured.");
            AppendView(message,"Scene View",defaultIndex,renderers,ref ready);
            if(cameras!=null)foreach(var camera in cameras)
            {
                if(!camera||!camera.isActiveAndEnabled||!camera.gameObject.activeInHierarchy||camera.cameraType!=CameraType.Game)continue;
                var extra=camera.GetComponent<UniversalAdditionalCameraData>();
                int requested=extra?new SerializedObject(extra).FindProperty("m_RendererIndex").intValue:-1;
                int resolved=requested;
                bool fallback=requested<0||requested>=renderers.Length||!renderers[requested];
                if(fallback)resolved=defaultIndex;
                string label="Game camera '"+camera.name+"'"+(fallback?(requested==-1?" (default)":" (missing selection; default fallback)"):"");
                AppendView(message,label,resolved,renderers,ref ready);
                if(extra&&extra.renderType!=CameraRenderType.Base){ready=false;message.AppendLine("  Camera stacking is outside Water V0 support. Use a base Game camera.");}
            }
            status.Ready=ready&&status.TotalRenderers>0;
            status.CanConfigure=CanConfigure(pipeline,out string reason);status.SetupReason=reason;
            if(!status.Ready&&!status.CanConfigure)message.AppendLine(reason);
            status.Message=message.ToString().TrimEnd();return status;
        }
        static void AppendView(StringBuilder text,string name,int index,ScriptableRendererData[] renderers,ref bool ready)
        {
            var data=index>=0&&index<renderers.Length?renderers[index]:null;
            text.Append(name).Append(": renderer ").Append(index);
            if(data)text.Append(" ('").Append(data.name).Append("')");
            text.Append(" — ");
            if(!data){ready=false;text.AppendLine("missing. Assign a valid default renderer in the pipeline asset.");}
            else if(!(data is UniversalRendererData universal)){ready=false;text.AppendLine("unsupported renderer type. Use a Forward Universal Renderer.");}
            else if(universal.renderingMode!=RenderingMode.Forward){ready=false;text.AppendLine("unsupported rendering mode. Water V0 requires Forward.");}
            else if(!HasActiveFeature(data)){ready=false;text.AppendLine("Water Renderer Feature is missing or disabled.");}
            else text.AppendLine("water feature enabled.");
        }
        static bool IsConfigured(ScriptableRendererData data)=>data is UniversalRendererData universal&&universal.renderingMode==RenderingMode.Forward&&HasActiveFeature(data);
        static bool HasActiveFeature(ScriptableRendererData data)
        {foreach(var feature in data.rendererFeatures)if(feature is WaterRendererFeature&&feature.isActive)return true;return false;}
        static WaterRendererFeature ExistingFeature(ScriptableRendererData data)
        {foreach(var feature in data.rendererFeatures)if(feature is WaterRendererFeature water)return water;return null;}
        static void ReadRenderers(UniversalRenderPipelineAsset pipeline,out ScriptableRendererData[] renderers,out int defaultIndex)
        {
            var serialized=new SerializedObject(pipeline);var list=serialized.FindProperty("m_RendererDataList");
            defaultIndex=serialized.FindProperty("m_DefaultRendererIndex").intValue;
            renderers=new ScriptableRendererData[list.arraySize];for(int i=0;i<renderers.Length;i++)renderers[i]=list.GetArrayElementAtIndex(i).objectReferenceValue as ScriptableRendererData;
        }
        public static bool CanConfigure(UniversalRenderPipelineAsset pipeline,out string reason)
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode){reason="Stop Play Mode before configuring renderer assets.";return false;}
            if(!pipeline){reason="Select a Universal Render Pipeline asset in the active Quality or Graphics settings.";return false;}
            ReadRenderers(pipeline,out var renderers,out int defaultIndex);
            if(defaultIndex<0||defaultIndex>=renderers.Length||!renderers[defaultIndex]){reason="Assign a valid default Universal Renderer in the pipeline asset first.";return false;}
            var seen=new HashSet<ScriptableRendererData>();
            for(int i=0;i<renderers.Length;i++)
            {
                var data=renderers[i];
                if(!data){reason="Renderer "+i+" is missing. Assign a Forward Universal Renderer in the pipeline asset first.";return false;}
                if(!seen.Add(data))continue;
                if(!(data is UniversalRendererData universal)||universal.renderingMode!=RenderingMode.Forward){reason="Renderer "+i+" ('"+data.name+"') is outside Water V0 support. Select a Forward Universal Renderer; setup does not change renderer modes.";return false;}
                if(HasActiveFeature(data))continue;
                string path=AssetDatabase.GetAssetPath(data);
                if(!path.StartsWith("Assets/",StringComparison.Ordinal)||!AssetDatabase.IsOpenForEdit(path))
                {reason="Renderer "+i+" ('"+data.name+"') must be an editable asset under Assets. Copy it into Assets or check it out, then assign that copy to this pipeline.";return false;}
                var existing=ExistingFeature(data);string featurePath=existing?AssetDatabase.GetAssetPath(existing):path;
                if(!featurePath.StartsWith("Assets/",StringComparison.Ordinal)||!AssetDatabase.IsOpenForEdit(featurePath))
                {reason="The disabled water feature on renderer "+i+" must be an editable asset under Assets before it can be enabled.";return false;}
            }
            reason="Adds or enables water on every unique renderer in this pipeline. Existing renderer settings and pipeline selections are preserved.";return true;
        }
        public static bool Configure(UniversalRenderPipelineAsset pipeline,out string message)
        {
            if(!CanConfigure(pipeline,out message))return false;
            ReadRenderers(pipeline,out var renderers,out _);
            var changed=new List<ScriptableRendererData>();var changedFeatures=new List<WaterRendererFeature>();var seen=new HashSet<ScriptableRendererData>();int added=0,activated=0;
            Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();const string label="Enable water rendering";Undo.SetCurrentGroupName(label);
            try
            {
                for(int i=0;i<renderers.Length;i++)
                {
                    var data=renderers[i];if(!seen.Add(data)||HasActiveFeature(data))continue;
                    var feature=ExistingFeature(data);
                    if(feature){Undo.RecordObject(feature,label);feature.SetActive(true);activated++;}
                    else
                    {
                        feature=ScriptableObject.CreateInstance<WaterRendererFeature>();feature.name="Water surfaces";feature.reflectionRendererIndex=i;
                        AssetDatabase.AddObjectToAsset(feature,data);Undo.RegisterCreatedObjectUndo(feature,label);added++;
                        // Record references after object creation so Redo recreates the subasset before resolving this list.
                        var serialized=new SerializedObject(data);var list=serialized.FindProperty("m_RendererFeatures");list.arraySize++;
                        list.GetArrayElementAtIndex(list.arraySize-1).objectReferenceValue=feature;
                        var map=serialized.FindProperty("m_RendererFeatureMap");map.arraySize=list.arraySize;
                        for(int j=0;j<list.arraySize;j++)
                        {
                            var item=list.GetArrayElementAtIndex(j).objectReferenceValue;
                            if(item&&AssetDatabase.TryGetGUIDAndLocalFileIdentifier(item,out string _,out long localId))map.GetArrayElementAtIndex(j).longValue=localId;
                        }
                        serialized.ApplyModifiedProperties();
                    }
                    EditorUtility.SetDirty(feature);data.SetDirty();EditorUtility.SetDirty(data);changed.Add(data);changedFeatures.Add(feature);
                }
                Undo.FlushUndoRecordObjects();
                foreach(var feature in changedFeatures)AssetDatabase.SaveAssetIfDirty(feature);
                foreach(var data in changed)AssetDatabase.SaveAssetIfDirty(data);
                Undo.CollapseUndoOperations(group);SceneView.RepaintAll();
                message=added==0&&activated==0?"Water rendering is already enabled on every renderer in this pipeline.":"Water rendering enabled: "+added+" renderer feature(s) added, "+activated+" re-enabled.";
                return true;
            }
            catch(Exception error)
            {
                Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(group);
                foreach(var feature in changedFeatures)if(feature){EditorUtility.SetDirty(feature);AssetDatabase.SaveAssetIfDirty(feature);}
                foreach(var data in changed)if(data){EditorUtility.SetDirty(data);AssetDatabase.SaveAssetIfDirty(data);}
                message="Water renderer setup could not finish: "+error.Message;return false;
            }
        }
    }
}
