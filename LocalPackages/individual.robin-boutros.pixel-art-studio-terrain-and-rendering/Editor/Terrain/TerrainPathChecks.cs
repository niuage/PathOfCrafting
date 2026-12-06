using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    public static class TerrainPathChecks
    {
        [Serializable] public sealed class Result { public bool passed; public int assertions; public string details; }
        public static Result Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before checks.");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Save modified scenes before checks.");
            var result=new Result();void Require(bool value,string message){result.assertions++;if(!value)throw new InvalidOperationException(message);}
            var scene=EditorSceneManager.NewPreviewScene();var foreign=EditorSceneManager.NewPreviewScene();
            var palette=ScriptableObject.CreateInstance<TerrainPalette>();var array=new Texture2DArray(1,1,16,TextureFormat.RGBA32,false,true);
            var selection=Selection.objects;bool async=ShaderUtil.allowAsyncCompilation;ShaderUtil.allowAsyncCompilation=false;
            Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
            try
            {
                for(int i=0;i<16;i++)array.SetPixels(new[]{i==1?Color.red:Color.green},i);array.Apply();palette.albedoArray=array;
                palette.terrainMaterial=new Material(Shader.Find("Terrain Authoring/Terrain"));palette.terrainMaterial.SetTexture("_TerrainTextures",array);
                var go=new GameObject("Path checks terrain");SceneManager.MoveGameObjectToScene(go,scene);var terrain=go.AddComponent<MeshTerrain>();
                terrain.samplesX=9;terrain.samplesZ=9;terrain.cellSize=Vector2.one;terrain.palette=palette;terrain.runtimeAtlasEnabled=false;terrain.useRidgeTexture=terrain.useLedgeTexture=false;
                terrain.AddChunk(Vector2Int.zero);terrain.AddChunk(Vector2Int.right);terrain.RebuildAll();
                var pathObject=new GameObject("Path checks");SceneManager.MoveGameObjectToScene(pathObject,scene);
                var container=pathObject.AddComponent<SplineContainer>();var spline=new Spline();
                spline.Add(new BezierKnot(new Vector3(2,0,4)),TangentMode.Linear);spline.Add(new BezierKnot(new Vector3(14,0,4)),TangentMode.Linear);container.Spline=spline;
                var path=pathObject.AddComponent<TerrainPath>();path.terrain=terrain;path.surface=1;path.width=2;path.edgeSoftness=1;path.grassBorder=.25f;path.Invalidate();
                Require(path.Coverage(new Vector2(4,4))==1,"Path center is fully covered.");
                Require(path.Coverage(new Vector2(4,5))==1,"Solid width includes both boundaries.");
                Require(Mathf.Abs(path.Coverage(new Vector2(4,5.5f))-.5f)<.0001f,"Soft edge uses distance from the solid path boundary.");
                Require(path.Coverage(new Vector2(4,6))==0&&path.Coverage(new Vector2(4,0))==0,"Outside influence stays untouched.");
                Require(path.Coverage(new Vector2(1.5f,4))==1&&path.Coverage(new Vector2(0,4))==0,"Open paths have bounded round end caps.");
                Require(path.Coverage(new Vector2(4,6.1f),true)>0,"Grass clearance and edge softness both contribute to bounds.");
                Require(TerrainPath.ClearsGrass(terrain,new Vector3(4,0,4)),"Center grass is cleared.");
                var otherObject=new GameObject("Other terrain");SceneManager.MoveGameObjectToScene(otherObject,foreign);var other=otherObject.AddComponent<MeshTerrain>();
                Require(!TerrainPath.ClearsGrass(other,new Vector3(4,0,4)),"Terrain ownership and preview scene isolation are respected.");
                var renderer=terrain.GetComponent<TerrainPathRenderer>();var block=new MaterialPropertyBlock();renderer.Apply(Vector2Int.zero,block);
                Require(block.GetFloat("_TerrainPathEnabled")==1&&renderer.MaskCount==1,"The affected chunk receives a path mask.");
                var mask=(Texture2DArray)block.GetTexture("_TerrainPathDistances");var mapping=block.GetVector("_TerrainPathMapping");
                var pixel=mask.GetPixels(0)[(mask.height/2)*mask.width+mask.width/2];
                Require(pixel.r<0&&block.GetVectorArray("_TerrainPathData")[0].y==1,"The field carries signed distance and the selected palette surface.");
                var cameraObject=new GameObject("Path callback check camera");SceneManager.MoveGameObjectToScene(cameraObject,scene);var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;
                typeof(TerrainPathRenderer).GetMethod("Draw",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(renderer,new object[]{default(UnityEngine.Rendering.ScriptableRenderContext),camera});
                var callbackBlock=new MaterialPropertyBlock();terrain.GetComponentInChildren<TerrainChunkView>().GetComponent<MeshRenderer>().GetPropertyBlock(callbackBlock);
                Require(callbackBlock.GetFloat("_TerrainPathEnabled")==1,"The camera rendering callback initializes and binds its property block.");
                int builds=renderer.MaskBuildCount;renderer.Apply(Vector2Int.zero,block);Require(renderer.MaskBuildCount==builds,"Unchanged masks are reused.");
                renderer.Apply(new Vector2Int(20,20),block);Require(block.GetFloat("_TerrainPathEnabled")==0&&renderer.MaskBuildCount==builds,"Distant chunks allocate no path mask.");
                var right=new MaterialPropertyBlock();renderer.Apply(Vector2Int.right,right);var rightMask=(Texture2DArray)right.GetTexture("_TerrainPathDistances");
                var leftPixels=mask.GetPixels(0);var rightPixels=rightMask.GetPixels(0);
                for(int z=0;z<mask.height;z++)Require(leftPixels[z*mask.width+mask.width-1]==rightPixels[z*rightMask.width],"Chunk boundaries use identical path coverage and slots.");
                string authored=JsonUtility.ToJson(terrain.chunks[0]);var cache=terrain.Cache.chunks.Find(c=>c.coordinate==Vector2Int.zero);var roots=cache.grass.ToArray();
                var grass=terrain.GetComponent<TerrainGrassRenderer>();var rebuild=typeof(TerrainGrassRenderer).GetMethod("Rebuild",BindingFlags.NonPublic|BindingFlags.Instance);
                path.clearGrass=false;rebuild.Invoke(grass,null);int full=grass.InstanceCount;path.clearGrass=true;rebuild.Invoke(grass,null);int cleared=grass.InstanceCount;
                Require(full>0&&cleared<full,"Actual packed grass batches omit path roots.");
                int batches=grass.BatchRebuildCount;rebuild.Invoke(grass,null);Require(grass.BatchRebuildCount==batches,"Stable paths do not rebuild grass batches.");
                Require(authored==JsonUtility.ToJson(terrain.chunks[0])&&roots.SequenceEqual(cache.grass),"Paths never modify authored samples or baked grass placements.");
                var oldBounds=new Rect(0,0,8,8);int before=TerrainPath.Signature(terrain,oldBounds,true);
                path.transform.position=new Vector3(0,0,40);Require(TerrainPath.Signature(terrain,oldBounds,true)!=before,"Moving a path invalidates its former region.");
                rebuild.Invoke(grass,null);Require(grass.InstanceCount==full,"Moving a path restores all grass in its former footprint.");
                renderer.Apply(Vector2Int.zero,block);Require(block.GetFloat("_TerrainPathEnabled")==0,"Moving a path restores the ground shader.");
                path.transform.position=Vector3.zero;path.enabled=false;rebuild.Invoke(grass,null);Require(grass.InstanceCount==full,"Disabling a path restores grass.");
                path.enabled=true;rebuild.Invoke(grass,null);Require(grass.InstanceCount==cleared,"Re-enabling a path restores identical grass filtering.");
                Undo.RecordObject(container,"Move path knot");var knot=spline[0];knot.Position=new Vector3(2,0,1);spline[0]=knot;Undo.FlushUndoRecordObjects();path.Refresh();
                Require(path.Coverage(new Vector2(2,1))==1,"Spline edits update the footprint.");
                Undo.PerformUndo();path.Invalidate();Require(path.Coverage(new Vector2(2,1))==0,"Undo restores the previous footprint.");
                Undo.PerformRedo();path.Invalidate();Require(path.Coverage(new Vector2(2,1))==1,"Redo restores the changed footprint.");
                container.Spline=new Spline(new[]{new BezierKnot(new Vector3(2,0,4)),new BezierKnot(new Vector3(14,0,4))});container.Spline.SetTangentMode(TangentMode.Linear);path.Invalidate();
                Require(path.Coverage(new Vector2(8,4))==1,"Replacing the spline is supported after invalidation.");
                path.width=float.NaN;path.Invalidate();Require(path.Coverage(new Vector2(8,4))==0&&path.ValidationMessage!=null,"Invalid settings safely remove influence and report feedback.");path.width=2;
                terrain.transform.rotation=Quaternion.Euler(20,0,0);path.Invalidate();path.Refresh();Require(path.ValidationMessage!=null,"Unsupported tilted terrain reports a clear limitation.");terrain.transform.rotation=Quaternion.identity;
                path.Invalidate();path.Refresh();Require(path.ValidationMessage==null,"Returning to upright terrain restores the path.");
                using(var baseline=TerrainAtlasGpu.Bake(terrain,cache,4))
                using(var painted=TerrainAtlasGpu.Bake(terrain,cache,4,includePaths:true))
                {
                    int Red(Texture2D texture)=>texture.GetPixels().Count(c=>c.a>.9f&&c.r>c.g+.2f);
                    Require(Red(baseline.texture)==0,"Runtime atlas base excludes transient paths.");
                    Require(Red(painted.texture)>10,"Static export baking includes actual projected path color.");
                    System.IO.Directory.CreateDirectory("Temp/PathValidation");System.IO.File.WriteAllBytes("Temp/PathValidation/path-atlas.png",painted.texture.EncodeToPNG());
                }
                CheckRasterJobs(terrain,path,cache,Require);
                CheckOverlaps(terrain,path,cache,Require);
                CheckIdleRendering(terrain,path,camera,Require);
                foreach(string shader in new[]{"Terrain Authoring/Terrain","Terrain Authoring/Baked","Hidden/Terrain Authoring/Atlas"})
                    Require(!ShaderUtil.ShaderHasError(Shader.Find(shader)),shader+" compiles without shader errors.");
                container.Spline.Closed=true;path.Invalidate();Require(path.Centerline.Count>2&&path.ValidationMessage==null,"Closed spline loops are accepted.");
                pathObject.transform.position=new Vector3(30,0,0);pathObject.transform.rotation=Quaternion.Euler(0,90,0);path.Invalidate();
                Require(path.Coverage(new Vector2(34,-8))==1,"Translated and rotated spline transforms affect projection in world units.");
                pathObject.SetActive(false);Require(!TerrainPath.ClearsGrass(terrain,new Vector3(34,0,-8)),"Inactive GameObjects unregister path influence.");
                result.passed=true;result.details="Coverage, crisp noisy GPU edges, Burst/parallel/managed parity, native buffer cleanup, soft edges, caps, clearance, ownership, chunk seams, mask reuse, grass restoration, cache preservation, spline edits, Undo/Redo, invalid input, transforms and GPU export rendering passed.";
            }
            finally
            {
                Undo.RevertAllDownToGroup(group);Selection.objects=selection;ShaderUtil.allowAsyncCompilation=async;
                EditorSceneManager.ClosePreviewScene(scene);EditorSceneManager.ClosePreviewScene(foreign);
                UnityEngine.Object.DestroyImmediate(palette.terrainMaterial);UnityEngine.Object.DestroyImmediate(array);UnityEngine.Object.DestroyImmediate(palette);
            }
            return result;
        }
        static void CheckRasterJobs(MeshTerrain terrain,TerrainPath path,TerrainCachedChunk cache,Action<bool,string> require)
        {
            var mode=TerrainPathRasterizer.ExecutionMode;long native=TerrainPerformance.NativeBytes;
            float softness=path.edgeSoftness;var block=new MaterialPropertyBlock();
            var roots=Enumerable.Range(0,4096).Select(i=>new Vector3((i%64)*.25f,0,(i/64)*.125f)).ToArray();
            try
            {
                path.edgeSoftness=0;path.edgeNoise=.4f;path.edgeNoiseSize=.8f;path.Invalidate();path.Refresh();
                var boundary=Enumerable.Range(0,97).Select(i=>path.Coverage(new Vector2(2+i*.125f,5))).ToArray();
                require(boundary.Any(v=>v==0)&&boundary.Any(v=>v==1),"Edge noise displaces both inward and outward while keeping a binary boundary.");
                require(boundary.SequenceEqual(Enumerable.Range(0,97).Select(i=>path.Coverage(new Vector2(2+i*.125f,5)))),"World-space edge noise remains deterministic.");
                foreach(float edge in new[]{0f,.65f})
                {
                    path.edgeSoftness=edge;path.Invalidate();path.Refresh();
                    var expected=Enumerable.Range(0,roots.Length).Where(i=>!TerrainPath.ClearsGrass(terrain,roots[i])).ToArray();
                    Color[] reference=null;
                    foreach(var execution in new[]{TerrainExecutionMode.Managed,TerrainExecutionMode.Burst,TerrainExecutionMode.Parallel,TerrainExecutionMode.Automatic})
                    {
                        TerrainPathRasterizer.ExecutionMode=execution;path.Invalidate();
                        TerrainPathRenderer.Apply(terrain,Vector2Int.zero,block);
                        var texture=(Texture2DArray)block.GetTexture("_TerrainPathDistances");var pixels=texture.GetPixels(0);
                        require(texture.filterMode==FilterMode.Bilinear&&texture.format==TextureFormat.RHalf,"Scalar distance fields interpolate the boundary between cache texels.");
                        for(int z=0;z<texture.height;z++)for(int x=0;x<texture.width;x++)
                        {
                            float distance=Mathf.Clamp(path.SignedDistancePrepared(new Vector2(8f*x/(texture.width-1),8f*z/(texture.height-1)),.5f),-.5f,edge+.5f);
                            require(Mathf.Abs(pixels[z*texture.width+x].r-distance)<.001f,"Managed signed distance matches "+execution+" rasterization including noisy edges.");
                        }
                        if(reference!=null)require(reference.Zip(pixels,(a,b)=>Mathf.Abs(a.r-b.r)<.001f).All(v=>v),"All execution modes preserve mask contributions.");
                        else reference=pixels;
                        var visible=Enumerable.Range(0,roots.Length).ToList();
                        TerrainPathRasterizer.FilterGrass(new System.Collections.Generic.List<TerrainPath>{path},roots,visible);
                        require(visible.SequenceEqual(expected),"Path grass filtering exactly matches stable managed decisions in "+execution+" mode.");
                    }
                }
                path.edgeSoftness=0;path.Invalidate();
                CheckReconstructedEdges(terrain,path,cache,require);
                // Adjacent chunks evaluate the same world-space noise at their shared edge.
                TerrainPathRenderer.Apply(terrain,Vector2Int.zero,block);var left=(Texture2DArray)block.GetTexture("_TerrainPathDistances");var a=left.GetPixels(0);
                TerrainPathRenderer.Apply(terrain,Vector2Int.right,block);var right=(Texture2DArray)block.GetTexture("_TerrainPathDistances");var b=right.GetPixels(0);
                for(int z=0;z<left.height;z++)require(a[z*left.width+left.width-1]==b[z*right.width],"Noisy path masks match across chunk seams.");
                path.edgeNoise=float.NaN;path.Invalidate();require(path.Coverage(Vector2.zero)==0&&path.ValidationMessage!=null,"Nonfinite noise safely removes influence.");
            }
            finally{path.edgeNoise=0;path.edgeNoiseSize=1.5f;path.edgeSoftness=softness;path.Invalidate();TerrainPathRasterizer.ExecutionMode=mode;}
            require(TerrainPerformance.NativeBytes==native,"Mask and grass jobs release all temporary native buffers.");
        }
        static void CheckReconstructedEdges(MeshTerrain terrain,TerrainPath path,TerrainCachedChunk cache,Action<bool,string> require)
        {
            var saved=path.Container.Spline;float width=path.width,softness=path.edgeSoftness,noise=path.edgeNoise;
            const int resolution=512;float pixelSize=8f/resolution;
            var a=new Vector2(1.13f,1.73f);var b=new Vector2(6.61f,5.39f);var direction=b-a;
            var go=new GameObject("Sharp path camera");SceneManager.MoveGameObjectToScene(go,terrain.gameObject.scene);var camera=go.AddComponent<Camera>();camera.enabled=false;
            camera.transform.position=new Vector3(4,20,4);camera.transform.rotation=Quaternion.Euler(90,0,0);camera.orthographic=true;camera.orthographicSize=4;camera.aspect=1;camera.nearClipPlane=.1f;camera.farClipPlane=40;
            var target=RenderTexture.GetTemporary(resolution,resolution,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var readback=new Texture2D(resolution,resolution,TextureFormat.RGBA32,false,true);var previous=RenderTexture.active;
            var additionalLights=Shader.GetGlobalVector("_AdditionalLightsCount");
            var command=new UnityEngine.Rendering.CommandBuffer();var extras=new System.Collections.Generic.List<GameObject>();
            var textures=terrain.palette.albedoArray;var savedTexture=textures.GetPixels(2);
            Color[] Render(string name)
            {
                var block=new MaterialPropertyBlock();terrain.ApplySurfaceProperties(block);TerrainPathRenderer.Apply(terrain,Vector2Int.zero,block);
                block.SetVector("_ChunkOffset",Vector4.zero);block.SetVector("_CellSize",new Vector4(1,1,0,0));
                block.SetFloat("_ToonLightStrength",0);block.SetFloat("_ToonAmbientStrength",0);block.SetVector("_ToonShadowColor",Vector4.one);
                command.Clear();command.SetRenderTarget(target);command.ClearRenderTarget(true,true,Color.black);
                command.SetViewProjectionMatrices(camera.worldToCameraMatrix,GL.GetGPUProjectionMatrix(camera.projectionMatrix,true));
                command.SetGlobalVector("_AdditionalLightsCount",Vector4.zero);
                command.DrawMesh(cache.mesh,Matrix4x4.identity,terrain.palette.terrainMaterial,0,0,block);
                command.SetGlobalVector("_AdditionalLightsCount",additionalLights);Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active=target;readback.ReadPixels(new Rect(0,0,resolution,resolution),0,0);readback.Apply();
                System.IO.Directory.CreateDirectory("Temp/PathValidation");System.IO.File.WriteAllBytes("Temp/PathValidation/"+name+".png",readback.EncodeToPNG());return readback.GetPixels();
            }
            float Distance(Vector2 p){float t=Mathf.Clamp01(Vector2.Dot(p-a,direction)/direction.sqrMagnitude);return (p-a-direction*t).magnitude-.8f;}
            float Blend(Color c)=>c.r/Mathf.Max(.0001f,c.r+c.g);
            try
            {
                path.Container.Spline=new Spline(new[]{new BezierKnot(new Vector3(a.x,0,a.y)),new BezierKnot(new Vector3(b.x,0,b.y))});path.Container.Spline.SetTangentMode(TangentMode.Linear);
                path.width=1.6f;path.edgeSoftness=0;path.edgeNoise=0;path.Invalidate();
                var pixels=Render("smooth-sharp-path");
                // Resolve render-target Y orientation, then compare against independent
                // analytic segment/cap geometry, not against the field or its texel values.
                int normalErrors=0,flippedErrors=0;
                for(int y=0;y<resolution;y+=8)for(int x=0;x<resolution;x+=8)
                {
                    bool painted=Blend(pixels[y*resolution+x])>.5f;
                    if(painted!=(Distance(new Vector2((x+.5f)*pixelSize,(y+.5f)*pixelSize))<0))normalErrors++;
                    if(painted!=(Distance(new Vector2((x+.5f)*pixelSize,8-(y+.5f)*pixelSize))<0))flippedErrors++;
                }
                bool flip=flippedErrors<normalErrors;float maximumContourError=0,maximumBlendDistance=0;int paintedCount=0,compared=0;
                for(int y=0;y<resolution;y++)for(int x=0;x<resolution;x++)
                {
                    var c=pixels[y*resolution+x];if(c.a<.9f||c.r+c.g<.1f)continue;
                    float z=(y+.5f)*pixelSize;if(flip)z=8-z;
                    float distance=Distance(new Vector2((x+.5f)*pixelSize,z)),blend=Blend(c);
                    if(blend>.5f)paintedCount++;
                    if((blend>.5f)!=(distance<=0))maximumContourError=Mathf.Max(maximumContourError,Mathf.Abs(distance));
                    if(blend>.02f&&blend<.98f)maximumBlendDistance=Mathf.Max(maximumBlendDistance,Mathf.Abs(distance));compared++;
                }
                require(compared>200000&&paintedCount>20000,"The sharp-edge regression renders the actual terrain shader at screen resolution.");
                require(maximumContourError<pixelSize*1.5f,"Diagonal boundaries and round caps stay within 1.5 screen pixels of the analytic path; old mask stairs failed by many pixels. Error="+maximumContourError/pixelSize);
                require(maximumBlendDistance<pixelSize*1.75f,"Antialiasing stays at the screen-pixel boundary instead of feathering across mask texels. Width="+maximumBlendDistance/pixelSize);
                path.transform.position+=new Vector3(.037f,0,.021f);path.Invalidate();var moved=Render("smooth-sharp-path-subtexel-move");path.transform.position-=new Vector3(.037f,0,.021f);path.Invalidate();
                int changed=pixels.Zip(moved,(p,q)=>Mathf.Abs(p.r-q.r)>.05f).Count(v=>v);require(changed>500,"Subtexel path movement updates screen-pixel edges rather than snapping to the cache grid.");
                path.edgeNoise=.25f;path.Invalidate();Render("smooth-sharp-noisy-path");path.edgeNoise=0;
                textures.SetPixels(new[]{Color.white},2);textures.Apply();
                var crossing=new GameObject("Feathered crossing");SceneManager.MoveGameObjectToScene(crossing,terrain.gameObject.scene);extras.Add(crossing);
                crossing.AddComponent<SplineContainer>().Spline=new Spline(path.Container.Spline);crossing.transform.position=Vector3.forward*1.2f;
                var top=crossing.AddComponent<TerrainPath>();top.terrain=terrain;top.width=1.6f;top.edgeSoftness=.6f;top.priority=path.priority+1;top.surface=2;top.tint=Color.blue;
                int sampleX=Mathf.FloorToInt((a.x+b.x)*.5f/pixelSize),sampleY=Mathf.FloorToInt((a.y+b.y)*.5f/pixelSize);
                int imageY=flip?resolution-1-sampleY:sampleY;
                var point=new Vector2((sampleX+.5f)*pixelSize,(sampleY+.5f)*pixelSize);
                float amount=top.Coverage(point);var overlap=Render("smooth-sharp-overlap")[imageY*resolution+sampleX];
                require(amount>.1f&&amount<.9f&&Mathf.Abs(overlap.r-(1-amount))<.025f&&Mathf.Abs(overlap.b-amount)<.025f&&overlap.g<.025f,"Reconstructed feathered crossings preserve priority, tint and the lower path without revealing terrain. Expected="+amount+" actual="+overlap);
                top.priority=path.priority;top.Invalidate();var tied=Render("smooth-sharp-equal-priority")[imageY*resolution+sampleX];
                require(tied.r>.97f&&tied.b<.025f&&tied.g<.025f,"Equal-priority crossings retain stronger local coverage above weaker coverage.");top.enabled=false;
                // More than 32 paths exercises metadata texture fallback, including
                // counts beyond the old per-surface layer count, with no shader cap.
                textures.SetPixels(new[]{Color.white},2);textures.Apply();
                for(int i=0;i<32;i++)
                {
                    var extra=new GameObject("Path metadata fallback "+i);SceneManager.MoveGameObjectToScene(extra,terrain.gameObject.scene);extras.Add(extra);
                    extra.AddComponent<SplineContainer>().Spline=new Spline(path.Container.Spline);var p=extra.AddComponent<TerrainPath>();p.terrain=terrain;p.width=1.6f;p.edgeSoftness=0;p.priority=i+10;p.surface=2;p.tint=Color.blue;
                }
                var fallback=Render("smooth-sharp-many-paths");require(fallback.Any(c=>c.b>c.r+.3f&&c.b>c.g+.3f),"Metadata texture fallback renders the highest-priority tint beyond 32 paths.");
                System.IO.File.WriteAllText("Temp/PathValidation/sharp-edge-metrics.json",Newtonsoft.Json.JsonConvert.SerializeObject(new{resolution,maskResolution=33,maximumContourErrorPixels=maximumContourError/pixelSize,maximumBlendDistancePixels=maximumBlendDistance/pixelSize,subtexelMovementChangedPixels=changed}));
            }
            finally
            {
                foreach(var extra in extras)UnityEngine.Object.DestroyImmediate(extra);textures.SetPixels(savedTexture,2);textures.Apply();
                path.Container.Spline=saved;path.width=width;path.edgeSoftness=softness;path.edgeNoise=noise;path.Invalidate();
                RenderTexture.active=previous;command.Dispose();RenderTexture.ReleaseTemporary(target);UnityEngine.Object.DestroyImmediate(readback);UnityEngine.Object.DestroyImmediate(go);
            }
        }
        static void CheckIdleRendering(MeshTerrain terrain,TerrainPath path,Camera camera,Action<bool,string> require)
        {
            var renderer=terrain.GetComponent<TerrainPathRenderer>();
            var method=typeof(TerrainPathRenderer).GetMethod("Draw",BindingFlags.NonPublic|BindingFlags.Instance);
            var draw=(Action<UnityEngine.Rendering.ScriptableRenderContext,Camera>)Delegate.CreateDelegate(typeof(Action<UnityEngine.Rendering.ScriptableRenderContext,Camera>),renderer,method);
            var block=new MaterialPropertyBlock();var first=terrain.GetComponentsInChildren<TerrainChunkView>().First(v=>v.coordinate==Vector2Int.zero).GetComponent<MeshRenderer>();
            var second=terrain.GetComponentsInChildren<TerrainChunkView>().First(v=>v.coordinate==Vector2Int.right).GetComponent<MeshRenderer>();
            path.enabled=false;draw(default,camera);
            int visits=renderer.ChunkVisitCount,writes=renderer.PropertyBlockWriteCount,builds=renderer.MaskBuildCount;
            for(int i=0;i<100;i++)draw(default,camera);
            require(renderer.ChunkVisitCount==visits&&renderer.PropertyBlockWriteCount==writes&&renderer.MaskBuildCount==builds,"One hundred idle cameras cause zero chunk visits, property writes or mask builds.");
            require(renderer.MaskCount==0,"Removing the last surface path releases its masks.");
            path.enabled=true;path.paintSurface=false;draw(default,camera);
            require(renderer.ChunkVisitCount==visits&&renderer.PropertyBlockWriteCount==writes,"Grass-only paths skip the surface renderer.");
            path.paintSurface=true;path.transform.position=new Vector3(0,0,100);draw(default,camera);
            require(renderer.PropertyBlockWriteCount==writes&&renderer.MaskCount==0,"Surface paths outside existing chunks cause no property writes or mask allocation.");
            path.transform.position=Vector3.zero;draw(default,camera);first.GetPropertyBlock(block);
            require(block.GetFloat("_TerrainPathEnabled")==1,"The first path binds correctly after idle cameras.");
            block.SetFloat("_UnrelatedReviewValue",.75f);first.SetPropertyBlock(block);path.enabled=false;
            visits=renderer.ChunkVisitCount;writes=renderer.PropertyBlockWriteCount;draw(default,camera);first.GetPropertyBlock(block);
            require(renderer.ChunkVisitCount==visits&&renderer.PropertyBlockWriteCount>writes&&renderer.MaskCount==0,"Last-path removal clears bound renderers without traversing chunks.");
            require(block.GetFloat("_TerrainPathEnabled")==0&&block.GetFloat("_UnrelatedReviewValue")==.75f,"Cleanup removes path state while preserving other renderer properties.");
            writes=renderer.PropertyBlockWriteCount;draw(default,camera);require(renderer.PropertyBlockWriteCount==writes,"The idle cleanup occurs only once.");
            // Narrow the spline so only the first chunk is affected; the second must be untouched.
            var saved=new Spline(path.Container.Spline);path.Container.Spline=new Spline(new[]{new BezierKnot(new Vector3(2,0,4)),new BezierKnot(new Vector3(4,0,4))});
            path.Container.Spline.SetTangentMode(TangentMode.Linear);path.enabled=true;draw(default,camera);
            writes=renderer.PropertyBlockWriteCount;draw(default,camera);
            require(renderer.PropertyBlockWriteCount==writes+1,"An active path writes only its affected chunk, leaving distant chunk property blocks alone.");
            path.transform.position=new Vector3(9,0,0);writes=renderer.PropertyBlockWriteCount;draw(default,camera);
            first.GetPropertyBlock(block);require(block.GetFloat("_TerrainPathEnabled")==0,"Moving the path clears its former chunk.");
            second.GetPropertyBlock(block);require(block.GetFloat("_TerrainPathEnabled")==1&&renderer.PropertyBlockWriteCount==writes+2,"Moving the path clears the old binding once and binds the new chunk.");
            path.enabled=false;draw(default,camera);path.Container.Spline=saved;path.transform.position=Vector3.zero;path.enabled=true;
        }
        static void CheckOverlaps(MeshTerrain terrain,TerrainPath lower,TerrainCachedChunk cache,Action<bool,string> require)
        {
            var go=new GameObject("Overlap check");SceneManager.MoveGameObjectToScene(go,terrain.gameObject.scene);
            var container=go.AddComponent<SplineContainer>();var spline=new Spline();
            spline.Add(new BezierKnot(new Vector3(2,0,5.95f)),TangentMode.Linear);
            spline.Add(new BezierKnot(new Vector3(14,0,5.95f)),TangentMode.Linear);container.Spline=spline;
            var upper=go.AddComponent<TerrainPath>();upper.terrain=terrain;upper.surface=1;upper.priority=1;upper.width=2;upper.edgeSoftness=1;
            upper.enabled=false;var block=new MaterialPropertyBlock();
            using(var before=TerrainAtlasGpu.Bake(terrain,cache,4,includePaths:true))
            {
                upper.enabled=true;
                TerrainPathRenderer.Apply(terrain,Vector2Int.zero,block);var layers=(Texture2DArray)block.GetTexture("_TerrainPathDistances");
                require(layers.depth==2,"Overlapping paths retain separate fields to reconstruct both boundaries.");
                var center=layers.GetPixels(0)[layers.width*(layers.height/2)+layers.width/2];
                require(layers.GetPixels(1)[layers.width*(layers.height/2)+layers.width/2].r<0,"A feathered upper path retains the fully covering lower distance field.");
                using(var after=TerrainAtlasGpu.Bake(terrain,cache,4,includePaths:true))
                {
                    var old=before.texture.GetPixels();var current=after.texture.GetPixels();int compared=0;
                    for(int i=0;i<old.Length;i++)if(old[i].a>.9f&&old[i].r>.1f)
                    {require(current[i].r>=old[i].r-.012f,"Same-texture crossings never expose the original green ground on the GPU.");compared++;}
                    require(compared>10,"Overlap regression compares actual GPU-rendered path pixels.");
                }
            }
            upper.surface=2;upper.tint=new Color(.5f,.75f,1);upper.Invalidate();
            TerrainPathRenderer.Apply(terrain,Vector2Int.zero,block);var distinct=(Texture2DArray)block.GetTexture("_TerrainPathDistances");
            require(distinct.depth==2,"Different overlapping surfaces receive separate cached contributions.");
            var data=block.GetVectorArray("_TerrainPathData");
            require(data[0].y==2&&data[0].z==0&&data[0].w==1&&data[2].y==1,"GPU metadata preserves high-to-low priority groups and palette slots.");
            require(Mathf.Abs(data[1].x-upper.tint.linear.r)<.001f,"Path tints remain independent of reconstructed edge coverage.");
            int builds=terrain.GetComponent<TerrainPathRenderer>().MaskBuildCount;TerrainPathRenderer.Apply(terrain,Vector2Int.zero,block);
            require(terrain.GetComponent<TerrainPathRenderer>().MaskBuildCount==builds,"Overlapping paths reuse unchanged contribution textures.");
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
