using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Validation
{
    public sealed class TerrainAtlasProbe : MonoBehaviour
    {
        public TerrainPalette palette;
        public Material litOverride,unsupportedOverride;
        public string reportPath;
        int assertions;
        Action<MeshTerrain,Vector2Int> deferredCallback;
        IEnumerator Start()
        {
            var checks=Checks();bool passed=true;
            while(true)
            {
                bool next=false;
                try{next=checks.MoveNext();}
                catch(Exception error){File.WriteAllText(reportPath,"FAIL "+error);Debug.LogException(error);passed=false;break;}
                if(!next)break;yield return checks.Current;
            }
            TerrainRuntimeAtlas.BeforeCommit-=Stale;if(deferredCallback!=null)TerrainRuntimeAtlas.BeforeCommit-=deferredCallback;
            if(passed)File.WriteAllText(reportPath,"PASS "+DateTime.UtcNow.ToString("O")+"; "+assertions+" runtime render preparation assertions; GPU "+SystemInfo.graphicsDeviceName+"; global one chunk/frame; stale completions; current source fallback; source/appearance/options edits; private materials; empty/failed; memory/platform limits; disable/re-enable/destroy cleanup; shader inclusion");
            if(!Application.isEditor)Application.Quit(passed?0:1);
        }
        MeshTerrain Create(string label,int chunks=1)
        {
            var go=new GameObject(label);go.SetActive(false);var terrain=go.AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=3;terrain.cellSize=Vector2.one;terrain.grassEnabled=false;terrain.collision=false;terrain.storage=TerrainStorage.RegenerateOnLoad;terrain.palette=palette;terrain.atlasPolygonResolution=4;
            for(int i=0;i<chunks;i++)terrain.AddChunk(new Vector2Int(i,0));go.SetActive(true);return terrain;
        }
        TerrainChunkView View(MeshTerrain terrain)=>terrain.GetComponentsInChildren<TerrainChunkView>().First(v=>v.coordinate==Vector2Int.zero);
        IEnumerator Ready(MeshTerrain terrain,TerrainAtlasStatus wanted=TerrainAtlasStatus.Ready)
        {
            for(int frame=0;frame<180;frame++){if(terrain.GetComponentsInChildren<TerrainChunkView>().All(v=>v.atlasStatus==wanted))yield break;yield return null;}
            throw new InvalidOperationException(terrain.name+" timed out: "+string.Join(",",terrain.GetComponentsInChildren<TerrainChunkView>().Select(v=>v.atlasStatus+" "+v.atlasError)));
        }
        bool staleOnce;
        void Stale(MeshTerrain terrain,Vector2Int coordinate)
        {if(terrain.name!="Stale"||staleOnce)return;staleOnce=true;terrain.SetSample(1,1,3);}
        float Coverage(Material material,bool reverse)
        {
            var mesh=new Mesh();var command=new CommandBuffer();var previous=RenderTexture.active;RenderTexture target=null;Texture2D image=null;
            try
            {
                mesh.vertices=new[]{new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(-1,1,0),new Vector3(1,1,0)};mesh.normals=Enumerable.Repeat(Vector3.back,4).ToArray();mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.one};mesh.triangles=reverse?new[]{0,2,1,1,2,3}:new[]{0,1,2,1,3,2};
                target=RenderTexture.GetTemporary(16,16,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);command.SetRenderTarget(target);command.ClearRenderTarget(false,true,Color.white);command.SetViewProjectionMatrices(Matrix4x4.identity,Matrix4x4.identity);command.DrawMesh(mesh,Matrix4x4.identity,material,0,material.FindPass("DepthOnly"));Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active=target;image=new Texture2D(16,16,TextureFormat.RGBA32,false,true);image.ReadPixels(new Rect(0,0,16,16),0,0);image.Apply();return image.GetPixel(4,4).r;
            }
            finally{RenderTexture.active=previous;command.Dispose();if(target)RenderTexture.ReleaseTemporary(target);Destroy(mesh);if(image)Destroy(image);}
        }
        static Color32[] Pixels(Texture texture)
        {
            var previous=RenderTexture.active;Texture2D image=null;
            try
            {
                RenderTexture.active=(RenderTexture)texture;
                image=new Texture2D(texture.width,texture.height,TextureFormat.RGBA32,false,false);
                image.ReadPixels(new Rect(0,0,texture.width,texture.height),0,0);image.Apply();return image.GetPixels32();
            }
            finally{RenderTexture.active=previous;if(image)Destroy(image);}
        }
        IEnumerator Checks()
        {
            Require(TerrainRenderingResources.Load().atlasShader.isSupported&&TerrainRenderingResources.Load().bakedShader.isSupported,"Bundled shader references survived player stripping");
            var cutout=new Texture2D(1,1,TextureFormat.RGBA32,false);cutout.SetPixel(0,0,Color.white);cutout.Apply();var sample=Create("Coverage");var cutoutMaterial=TerrainBakedMaterial.Create(sample,cutout);
            float front=Coverage(cutoutMaterial,false),back=Coverage(cutoutMaterial,true);Require((front<.01f&&back>.99f)||(back<.01f&&front>.99f),"Baked surface draws one winding and culls the other on GPU");bool visibleReverse=front>.99f;
            cutout.SetPixel(0,0,new Color(1,1,1,.49f));cutout.Apply();Require(Coverage(cutoutMaterial,false)>.99f&&Coverage(cutoutMaterial,true)>.99f,"Baked alpha below .5 clips in depth pass");
            cutout.SetPixel(0,0,new Color(1,1,1,.51f));cutout.Apply();Require(Coverage(cutoutMaterial,visibleReverse)<.01f&&Coverage(cutoutMaterial,!visibleReverse)>.99f,"Baked alpha above .5 survives only on the visible side");Destroy(sample.gameObject);Destroy(cutoutMaterial);Destroy(cutout);
            var a=Create("Queue A",3);var b=Create("Queue B",2);
            Require(View(a).atlasStatus==TerrainAtlasStatus.Queued&&View(a).GetComponent<MeshFilter>().sharedMesh==a.Cache.chunks[0].mesh,"Latest source visible before bake");
            yield return Ready(a);yield return Ready(b);
            Require(TerrainRuntimeAtlas.MaximumCompletedPerFrame==1&&TerrainAtlasGpu.MaximumActiveBakes==1,"One bake globally per frame with one transient active");
            var view=View(a);var mesh=view.GetComponent<MeshFilter>().sharedMesh;var material=view.GetComponent<MeshRenderer>().sharedMaterial;var texture=material.mainTexture;
            Require(mesh!=a.Cache.chunks[0].mesh&&mesh.GetUVsCount()==mesh.vertexCount,"Independent atlas mesh with UVs");
            Require(material.shader.name=="Terrain Authoring/Baked"&&texture&&texture is RenderTexture target&&!target.useMipMap&&target.IsCreated(),"Toolkit baked material and one mip");
            Require(View(b).GetComponent<MeshRenderer>().sharedMaterial!=material,"Private materials between roots");
            ((RenderTexture)texture).Release();yield return null;yield return null;yield return Ready(a);
            Require(view.GetComponent<MeshRenderer>().sharedMaterial.mainTexture!=texture&&((RenderTexture)view.GetComponent<MeshRenderer>().sharedMaterial.mainTexture).IsCreated(),"Lost GPU target restores source and rebakes");
            yield return null;Require(!mesh&&!material&&!texture,"Lost GPU output is released");
            mesh=view.GetComponent<MeshFilter>().sharedMesh;material=view.GetComponent<MeshRenderer>().sharedMaterial;texture=material.mainTexture;
            a.SetSample(1,1,2);yield return null;yield return null;yield return Ready(a);
            Require(a.Cache.chunks[0].sourceHash==a.SourceHash(a.chunks[0])&&a.Cache.chunks[0].mesh.vertices.Any(v=>v.y==2),"Runtime edits rebuilt authoritative geometry");
            yield return null;Require(!mesh&&!material&&!texture,"Replaced outputs disposed");
            mesh=view.GetComponent<MeshFilter>().sharedMesh;a.SetSurfaceTint(0,Color.red);yield return null;yield return null;yield return Ready(a);yield return null;Require(!mesh,"Appearance invalidates atlas");
            var noiseAtlas=view.GetComponent<MeshRenderer>().sharedMaterial.mainTexture;var noisePixels=Pixels(noiseAtlas);
            a.colorNoise.layer1.texture=Texture2D.whiteTexture;a.colorNoise.layer1.strength=1;a.colorNoise.layer1.gain=new Color(.5f,.5f,.5f);
            yield return null;yield return null;yield return Ready(a);yield return null;
            Require(!noiseAtlas&&!noisePixels.SequenceEqual(Pixels(view.GetComponent<MeshRenderer>().sharedMaterial.mainTexture)),"Color noise settings regenerate visible atlas color");
            var noiseTexture=new Texture2D(1,1,TextureFormat.RGBA32,false,true);noiseTexture.SetPixel(0,0,Color.black);noiseTexture.Apply();a.colorNoise.layer1.texture=noiseTexture;
            yield return null;yield return null;yield return Ready(a);
            noiseAtlas=view.GetComponent<MeshRenderer>().sharedMaterial.mainTexture;noisePixels=Pixels(noiseAtlas);noiseTexture.SetPixel(0,0,Color.white);noiseTexture.Apply();
            yield return null;yield return null;yield return Ready(a);yield return null;
            Require(!noiseAtlas&&!noisePixels.SequenceEqual(Pixels(view.GetComponent<MeshRenderer>().sharedMaterial.mainTexture)),"Updating assigned noise texture regenerates visible atlas color");
            a.colorNoise.layer1.strength=0;a.colorNoise.layer1.texture=null;yield return null;yield return null;yield return Ready(a);Destroy(noiseTexture);
            a.atlasPolygonResolution=8;yield return null;yield return null;yield return Ready(a);Require(view.GetComponent<MeshRenderer>().sharedMaterial.mainTexture.width==TerrainAtlasGpu.Estimate(a.Cache.chunks[0].mesh,8).size,"Resolution changes without silent reduction");
            int originalCrc=litOverride.ComputeCRC();a.atlasMaterialOverride=litOverride;yield return null;yield return null;yield return Ready(a);
            var lit=view.GetComponent<MeshRenderer>().sharedMaterial;Require(lit!=litOverride&&lit.shader==litOverride.shader&&lit.GetFloat("_AlphaClip")==1&&lit.GetFloat("_Cull")==(float)CullMode.Back&&lit.GetFloat("_Cutoff")==.5f&&litOverride.ComputeCRC()==originalCrc,"URP Lit override clone with cutout/culling, asset unchanged");
            a.atlasMaterialOverride=unsupportedOverride;yield return null;yield return null;yield return Ready(a,TerrainAtlasStatus.Failed);
            Require(view.atlasError.Contains("Baked material")&&view.GetComponent<MeshFilter>().sharedMesh==a.Cache.chunks[0].mesh,"Unsupported override gives actionable source fallback");
            a.atlasMaterialOverride=null;a.atlasMemoryBudgetMB=1;a.atlasPolygonResolution=128;yield return null;yield return null;yield return Ready(a,TerrainAtlasStatus.Failed);Require(view.atlasError.Contains("budget"),"Peak CPU/GPU budget enforced");
            a.atlasMemoryBudgetMB=0;a.atlasPolygonResolution=SystemInfo.maxTextureSize;yield return null;yield return null;yield return Ready(a,TerrainAtlasStatus.Failed);Require(view.atlasError.Contains("device"),"Platform texture limit enforced");
            a.atlasPolygonResolution=4;yield return null;yield return null;yield return Ready(a);
            mesh=view.GetComponent<MeshFilter>().sharedMesh;a.runtimeAtlasEnabled=false;yield return null;yield return null;
            Require(view.atlasStatus==TerrainAtlasStatus.Disabled&&!mesh&&view.GetComponent<MeshFilter>().sharedMesh==a.Cache.chunks[0].mesh,"Disable restores latest source and disposes atlas");
            a.runtimeAtlasEnabled=true;yield return null;yield return null;yield return Ready(a);
            a.enabled=false;yield return null;yield return null;Require(view.atlasStatus==TerrainAtlasStatus.Disabled,"Disabled terrain releases outputs");a.enabled=true;yield return null;yield return null;yield return Ready(a);
            var stale=Create("Stale");TerrainRuntimeAtlas.BeforeCommit+=Stale;yield return Ready(stale);TerrainRuntimeAtlas.BeforeCommit-=Stale;
            Require(staleOnce&&stale.Cache.chunks[0].mesh.vertices.Any(v=>v.y==3)&&View(stale).GetComponent<MeshFilter>().sharedMesh.vertices.Any(v=>v.y==3),"Stale completion discarded and latest source requeued");
            var empty=Create("Empty");empty.Cache.chunks[0].mesh.Clear();empty.ApplyChunk(empty.chunks[0],empty.Cache.chunks[0]);yield return Ready(empty,TerrainAtlasStatus.Empty);Require(View(empty).atlasError=="","Empty mesh succeeds without allocation");
            mesh=View(stale).GetComponent<MeshFilter>().sharedMesh;material=View(stale).GetComponent<MeshRenderer>().sharedMaterial;texture=material.mainTexture;Destroy(stale.gameObject);yield return null;yield return null;Require(!mesh&&!material&&!texture,"Destroy disposes private outputs");
            var unload=Create("Scene unload");var scene=SceneManager.CreateScene("Atlas unload fixture");SceneManager.MoveGameObjectToScene(unload.gameObject,scene);yield return Ready(unload);var unloadView=View(unload);mesh=unloadView.GetComponent<MeshFilter>().sharedMesh;material=unloadView.GetComponent<MeshRenderer>().sharedMaterial;texture=material.mainTexture;yield return SceneManager.UnloadSceneAsync(scene);yield return null;Require(!mesh&&!material&&!texture,"Scene unload releases private output");
            a.gameObject.SetActive(false);yield return null;yield return null;Require(a.GetComponent<TerrainRuntimeAtlas>().ResidentBytes==0,"Inactive root releases resident atlases");a.gameObject.SetActive(true);yield return null;yield return null;yield return Ready(a);
            var deferred=DeferredQueue();while(deferred.MoveNext())yield return deferred.Current;
            var grass=DeferredGrass();while(grass.MoveNext())yield return grass.Current;
            Destroy(a.gameObject);Destroy(b.gameObject);Destroy(empty.gameObject);yield return null;yield return null;Require(TerrainAtlasGpu.ActiveBakes==0&&TerrainRuntimeAtlas.PendingCount==0,"No active bake or orphan queue request");
        }
        MeshTerrain CreateGrass(string label,Vector3 position,int samples=17)
        {
            var go=new GameObject(label);go.SetActive(false);go.transform.position=position;
            var terrain=go.AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=samples;terrain.cellSize=Vector2.one;terrain.grassSubdivisions=8;terrain.grassAnimate=false;terrain.collision=true;terrain.runtimeAtlasEnabled=false;terrain.storage=TerrainStorage.RegenerateOnLoad;terrain.terrainLayer=31;terrain.palette=palette;
            terrain.runtimePreparationBuffer=4;terrain.AddChunk(Vector2Int.zero);go.SetActive(true);return terrain;
        }
        IEnumerator GrassReady(MeshTerrain terrain)
        {
            for(int frame=0;frame<600;frame++)
            {
                var renderer=terrain.GetComponent<TerrainGrassRenderer>();
                if(renderer.PreparedChunkCount==terrain.Cache.chunks.Count&&renderer.PendingChunkCount==0)yield break;
                if(renderer.RuntimeError!=null)throw new InvalidOperationException(renderer.RuntimeError);
                yield return null;
            }
            throw new InvalidOperationException(terrain.name+" grass preparation timed out");
        }
        IEnumerator DeferredGrass()
        {
            var terrain=CreateGrass("Buffered grass",new Vector3(8000,0,8000));var grass=terrain.GetComponent<TerrainGrassRenderer>();
            int authored=terrain.Cache.chunks.Sum(c=>c.grass.Count);var view=View(terrain);var collider=view.GetComponent<MeshCollider>();var collisionMesh=collider.sharedMesh;int collisionRevision=view.colliderRevision;
            var gameplay=new GameObject("Active grass-area gameplay");gameplay.transform.SetParent(terrain.transform,false);gameplay.AddComponent<BoxCollider>();
            for(int i=0;i<5;i++)yield return null;
            Require(authored>10000&&grass.AttributePreparationCount==0&&grass.PreparedChunkCount==0&&grass.CachedAttributeBytes==0,"Distant dense grass keeps authored data without preparing render attributes");
            Require(collider.enabled&&gameplay.activeInHierarchy&&collider.Raycast(new Ray(new Vector3(8001,20,8001),Vector3.down),out _,30),"Offscreen grass waiting leaves collision and gameplay active");
            var cameraObject=new GameObject("Grass prefetch camera");var camera=cameraObject.AddComponent<Camera>();camera.orthographic=true;camera.orthographicSize=1;camera.aspect=1;camera.nearClipPlane=.1f;camera.farClipPlane=100;
            camera.transform.SetPositionAndRotation(new Vector3(8023,40,8008),Quaternion.Euler(90,0,0));camera.cullingMask=0;
            for(int i=0;i<4;i++)yield return null;Require(grass.AttributePreparationCount==0,"Excluded camera layers leave grass preparation deferred");
            var visible=CreateGrass("Visible grass",new Vector3(8023,0,8000));var visibleGrass=visible.GetComponent<TerrainGrassRenderer>();camera.cullingMask=1<<31;
            Require(!GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera),view.GetComponent<MeshRenderer>().bounds),"Grass buffer fixture is outside the actual frustum");
            for(int i=0;i<600;i++)
            {
                if(grass.AttributePreparationCount>0)Require(visibleGrass.PreparedChunkCount==1,"Visible grass finishes before buffered preparation starts");
                if(grass.PreparedChunkCount==1&&visibleGrass.PreparedChunkCount==1&&grass.PendingChunkCount==0&&visibleGrass.PendingChunkCount==0)break;
                yield return null;
            }
            Require(grass.InstanceCount==authored&&grass.PendingChunkCount==0,"Buffered dense grass is ready before reaching the visible image");
            Require(collider.sharedMesh==collisionMesh&&view.colliderRevision==collisionRevision&&gameplay.activeInHierarchy,"Grass preparation does not replace colliders or deactivate gameplay");
            int prepared=grass.AttributePreparationCount,rebuilt=grass.BatchRebuildCount;
            camera.enabled=false;for(int i=0;i<4;i++)yield return null;
            var waterObject=new GameObject("Deferred grass water");waterObject.SetActive(false);waterObject.transform.position=terrain.transform.position+Vector3.up;
            var polygon=waterObject.AddComponent<WaterPolygon>();var water=waterObject.GetComponent<WaterSurface>();water.ownerTerrain=terrain;
            var profile=ScriptableObject.CreateInstance<WaterProfile>();profile.grassSubmergenceDepth=0;water.profile=profile;
            polygon.TrySetPoints(new[]{new Vector2(0,0),new Vector2(8,0),new Vector2(8,16),new Vector2(0,16)},out _);waterObject.SetActive(true);
            for(int i=0;i<5;i++)yield return null;
            Require(grass.AttributePreparationCount==prepared&&grass.BatchRebuildCount==rebuilt&&grass.PendingChunkCount==1,"Offscreen visibility changes queue without rebuilding grass draw data");
            camera.enabled=true;yield return GrassReady(terrain);
            int wanted=terrain.Cache.chunks.Sum(c=>c.grass.Count(g=>!TerrainWaterOccupancy.IsSubmerged(terrain,terrain.transform.TransformPoint(g.position))));
            Require(wanted<authored&&grass.InstanceCount==wanted&&grass.AttributePreparationCount==prepared,"Returning camera filters current water with cached blade attributes");
            rebuilt=grass.BatchRebuildCount;
            for(int i=0;i<20;i++)
            {
                camera.transform.position=new Vector3(8023-i*.75f,40,8008);yield return null;
                Require(grass.AttributePreparationCount==prepared&&grass.BatchRebuildCount==rebuilt,"Moving from the buffer into view reuses prepared grass");
            }
            // Cancel a genuinely large in-flight request and retry while collision stays live.
            var interrupted=CreateGrass("Interrupted grass",new Vector3(8000,0,8000),33);var pending=interrupted.GetComponent<TerrainGrassRenderer>();
            yield return null;pending.enabled=false;yield return null;
            Require(pending.PendingChunkCount==0&&pending.CachedAttributeBytes==0&&interrupted.GetComponentInChildren<MeshCollider>().enabled,"Disabling the renderer cancels partial preparation without disabling physics");
            pending.enabled=true;interrupted.SetSample(1,1,2);interrupted.RebuildChunk(interrupted.chunks[0]);yield return GrassReady(interrupted);
            int current=interrupted.Cache.chunks[0].grass.Count(g=>!TerrainWaterOccupancy.IsSubmerged(interrupted,interrupted.transform.TransformPoint(g.position)));
            Require(pending.InstanceCount==current&&pending.PreparedChunkCount==1,"Re-enabled preparation commits current regenerated source and water visibility");
            Require(TerrainPerformance.NativeBytes==0,"Deferred preparation retains no native TempJob buffers across frames");
            Destroy(interrupted.gameObject);Destroy(terrain.gameObject);Destroy(visible.gameObject);Destroy(waterObject);Destroy(profile);Destroy(cameraObject);yield return null;yield return null;
        }
        IEnumerator DeferredQueue()
        {
            var buffered=Create("Buffered atlas");buffered.runtimePreparationBuffer=4;buffered.terrainLayer=31;
            buffered.transform.position=new Vector3(5000,0,5000);buffered.collision=true;
            foreach(var chunk in buffered.Cache.chunks)buffered.ApplyChunk(buffered.Find(chunk.coordinate),chunk,true);
            var gameplay=new GameObject("Offscreen gameplay object");gameplay.transform.SetParent(buffered.transform,false);
            var body=gameplay.AddComponent<Rigidbody>();body.isKinematic=true;
            for(int i=0;i<5;i++)yield return null;
            var view=View(buffered);var collider=view.GetComponent<MeshCollider>();var collisionMesh=collider.sharedMesh;int collisionRevision=view.colliderRevision;
            Require(view.atlasStatus==TerrainAtlasStatus.Queued&&buffered.GetComponent<TerrainRuntimeAtlas>().ResidentBytes==0,"Distant atlases wait without allocating output");
            Require(gameplay.activeInHierarchy&&body.gameObject.activeInHierarchy&&collider.enabled&&collider.Raycast(new Ray(new Vector3(5001,10,5001),Vector3.down),out _,20),"Offscreen waiting keeps gameplay objects and collision active");
            var cameraObject=new GameObject("Buffered preparation camera");var camera=cameraObject.AddComponent<Camera>();camera.orthographic=true;camera.orthographicSize=1;camera.aspect=1;camera.nearClipPlane=.1f;camera.farClipPlane=50;
            camera.transform.SetPositionAndRotation(new Vector3(5005,20,5001),Quaternion.Euler(90,0,0));camera.cullingMask=0;
            for(int i=0;i<4;i++)yield return null;
            Require(view.atlasStatus==TerrainAtlasStatus.Queued,"A camera that excludes the terrain layer cannot trigger preparation");
            var visible=Create("Visible atlas");visible.runtimePreparationBuffer=4;visible.terrainLayer=31;visible.transform.position=new Vector3(5005,0,5000);
            foreach(var chunk in visible.Cache.chunks)visible.ApplyChunk(visible.Find(chunk.coordinate),chunk);
            var commits=new System.Collections.Generic.List<string>();Action<MeshTerrain,Vector2Int> record=(terrain,coordinate)=>{if(terrain==buffered||terrain==visible)commits.Add(terrain.name);};deferredCallback=record;Before(record,true);
            camera.cullingMask=1<<31;
            Require(!GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera),view.GetComponent<MeshRenderer>().bounds),"Buffered fixture is genuinely outside the camera frustum");
            yield return Ready(visible);yield return Ready(buffered);Before(record,false);deferredCallback=null;
            Require(commits.Count>=2&&commits[0]=="Visible atlas","Visible work outranks earlier enqueued buffered work");
            Require(view.atlasStatus==TerrainAtlasStatus.Ready,"Camera margin prepares an atlas before it enters the visible image");
            var prepared=view.GetComponent<MeshFilter>().sharedMesh;camera.enabled=false;
            for(int i=0;i<4;i++)yield return null;
            buffered.SetSurfaceTint(0,Color.blue);for(int i=0;i<5;i++)yield return null;
            Require(view.atlasStatus==TerrainAtlasStatus.Queued&&!prepared&&view.GetComponent<MeshFilter>().sharedMesh==buffered.Cache.chunks[0].mesh,"Offscreen invalidation waits with current source rendering");
            Require(collider.sharedMesh==collisionMesh&&view.colliderRevision==collisionRevision&&gameplay.activeInHierarchy,"Preparing and invalidating visuals does not recook collision or deactivate gameplay");
            camera.enabled=true;yield return Ready(buffered);
            Require(view.GetComponent<MeshRenderer>().sharedMaterial.mainTexture is RenderTexture,"Returning camera prepares the latest visual revision");
            Destroy(buffered.gameObject);Destroy(visible.gameObject);Destroy(cameraObject);yield return null;yield return null;
        }
        static void Before(Action<MeshTerrain,Vector2Int> callback,bool add)
        {if(add)TerrainRuntimeAtlas.BeforeCommit+=callback;else TerrainRuntimeAtlas.BeforeCommit-=callback;}
        void Require(bool condition,string message){assertions++;if(!condition)throw new InvalidOperationException(message);}
    }
    internal static class AtlasProbeExtensions
    {public static int GetUVsCount(this Mesh mesh)=>mesh.uv.Length;}
}
