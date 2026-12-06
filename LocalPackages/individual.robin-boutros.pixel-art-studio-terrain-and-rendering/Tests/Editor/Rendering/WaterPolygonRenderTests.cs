using System.Collections;
using System.IO;
using NUnit.Framework;
using TerrainAuthoring;
using TerrainAuthoring.WaterRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

namespace PixelDemo.Rendering.Tests
{
    public sealed class WaterPolygonRenderTests
    {
        [UnityTest]
        public IEnumerator FoamIgnoresGrassButPreservesSolidContacts()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False, "Save modified scenes first.");
            var previousDefault = GraphicsSettings.defaultRenderPipeline;
            var previousQuality = QualitySettings.renderPipeline;
            var scene = EditorSceneManager.NewPreviewScene();
            var owned = new System.Collections.Generic.List<Object>();
            T Own<T>(T value) where T : Object { owned.Add(value); return value; }
            var renderer = Own(ScriptableObject.CreateInstance<UniversalRendererData>());
            renderer.rendererFeatures.Add(Own(ScriptableObject.CreateInstance<WaterRendererFeature>()));
            var pixel = Own(ScriptableObject.CreateInstance<PixelRendererFeature>());
            pixel.settings.width = pixel.settings.height = 128;
            pixel.settings.outlineMaterial = Own(new Material(Shader.Find("Hidden/OutlineShader")));
            pixel.settings.compositeMaterial = Own(new Material(Shader.Find("Hidden/CompositeShader")));
            renderer.rendererFeatures.Add(pixel);
            var pipeline = Own(UniversalRenderPipelineAsset.Create(renderer));
            pipeline.msaaSampleCount = 1;
            pipeline.supportsCameraDepthTexture = pipeline.supportsCameraOpaqueTexture = true;
            var profile = Own(ScriptableObject.CreateInstance<WaterProfile>());
            profile.shallowColor = profile.deepColor = new Color(.05f, .4f, .7f);
            profile.opacity = 1;
            profile.foamColor = Color.white;
            profile.foamWidth = 0;
            profile.intersectionWidth = 1;
            profile.contactMaxDistance = .6f;
            profile.reflectionQuality = WaterReflectionQuality.Disabled;
            profile.reflectionStrength = profile.refractionStrength = profile.glintDensity = 0;
            profile.foamMotion = profile.foamSpeed = profile.waveStrength = 0;
            profile.cloudShadows = false;
            profile.ambientStrength = profile.shadowStrength = 0;
            GameObject Place(string name)
            {
                var go = new GameObject(name); SceneManager.MoveGameObjectToScene(go, scene); go.layer = 31; return go;
            }
            var land = Own(new Material(Shader.Find("Universal Render Pipeline/Unlit")));
            land.SetColor("_BaseColor", Color.red);
            GameObject Cube(string name, Vector3 position, Vector3 size)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
                SceneManager.MoveGameObjectToScene(go, scene); go.layer = 31;
                go.transform.position = position; go.transform.localScale = size;
                go.GetComponent<MeshRenderer>().sharedMaterial = land; return go;
            }
            Cube("Shallow submerged bed", Vector3.down * .2f, new Vector3(12, .2f, 12));
            var rock = Cube("Solid intersection", new Vector3(2, 0, 0), Vector3.one);
            rock.SetActive(false);
            var camera = Place("Grass foam camera").AddComponent<Camera>();
            camera.enabled = false; camera.scene = scene; camera.cullingMask = 1 << 31;
            camera.orthographic = true; camera.orthographicSize = 4; camera.aspect = 1;
            camera.nearClipPlane = .1f; camera.farClipPlane = 30;
            camera.allowHDR = camera.allowMSAA = false;
            camera.transform.SetPositionAndRotation(new Vector3(0, 8, -8), Quaternion.Euler(45, 0, 0));
            var light = Place("Grass foam sun").AddComponent<Light>();
            light.type = LightType.Directional; light.cullingMask = 1 << 31;
            light.transform.rotation = Quaternion.Euler(90, 0, 0);
            var polygon = Place("Grass foam water").AddComponent<WaterPolygon>();
            polygon.GetComponent<WaterSurface>().profile = profile;
            Assert.That(polygon.TrySetPoints(new[] { new Vector2(-4, -4), new Vector2(4, -4), new Vector2(4, 4), new Vector2(-4, 4) }, out var message), Is.True, message);
            polygon.Rebuild();
            var sprite = Own(new Texture2D(16, 16, TextureFormat.RGBA32, false, true));
            var texels = new Color[256];
            for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
                texels[y * 16 + x] = new Color(1, 1, 1, (x >= 3 && x <= 5 && y < 11) || (x >= 8 && x <= 10) || (x >= 13 && x <= 14 && y < 8) ? 1 : 0);
            sprite.SetPixels(texels); sprite.Apply(); sprite.filterMode = FilterMode.Point;
            var sprites = Own(new Texture2DArray(16, 16, 1, TextureFormat.RGBA32, false, true));
            sprites.SetPixels(texels, 0); sprites.Apply(); sprites.filterMode = FilterMode.Point;
            var mesh = Own(new Mesh { name = "Regression grass card" });
            mesh.vertices = new[] { new Vector3(-.6f, 0, 0), new Vector3(.6f, 0, 0), new Vector3(-.6f, 1.2f, 0), new Vector3(.6f, 1.2f, 0) };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1, 0, 1, 2, 2, 1, 3 }; mesh.RecalculateBounds();
            var grass = Place("Real grass shader card"); grass.transform.position = Vector3.down * .02f;
            grass.AddComponent<MeshFilter>().sharedMesh = mesh;
            var grassRenderer = grass.AddComponent<MeshRenderer>();
            bool instanced = false;
            Material instancedMaterial = null;
            MaterialPropertyBlock instancedProperties = null;
            var grassMatrices = new[] { grass.transform.localToWorldMatrix };
            void DrawGrass(ScriptableRenderContext context, Camera target)
            {
                if (target == camera && instanced)
                    Graphics.DrawMeshInstanced(mesh, 0, instancedMaterial, grassMatrices, 1, instancedProperties,
                        ShadowCastingMode.Off, true, 31, camera, LightProbeUsage.Off);
            }
            int FoamPixels(Color[] pixels)
            {
                int count = 0; foreach (var c in pixels) if (c.r > .7f && c.g > .7f && c.b > .7f) count++; return count;
            }
            try
            {
                RenderPipelineManager.beginCameraRendering += DrawGrass;
                GraphicsSettings.defaultRenderPipeline = QualitySettings.renderPipeline = pipeline;
                yield return null; yield return null;
                foreach (string shaderName in new[] { "Terrain Authoring/Grass", "Custom/GrassBlade" })
                {
                    var material = Own(new Material(Shader.Find(shaderName)));
                    material.enableInstancing = true;
                    material.SetTexture("_GrassTextures", sprites); material.SetTexture("_GrassTexture", sprite);
                    material.SetFloat("_AccentEnabled", 0); material.SetFloat("_WindSwayAngle", 0);
                    grassRenderer.sharedMaterial = material;
                    var props = new MaterialPropertyBlock();
                    props.SetVector("_GrassCameraBack", -camera.transform.forward); props.SetVector("_GrassCameraRight", camera.transform.right);
                    props.SetMatrix("_GrassWorldToTerrain", Matrix4x4.identity);
                    props.SetColor("_GrassTint1", Color.green); props.SetVector("_GrassBase0", Vector4.one);
                    props.SetColor("_InstanceColor", Color.green); props.SetVector("_InstanceNormal", new Vector4(0, 1, 0, 1));
                    props.SetVector("_InstanceStyle", Vector4.zero); props.SetFloat("_AnimateGrass", 0);
                    props.SetColor("_ToonShadowColor", Color.white); props.SetFloat("_ToonLightStrength", 1);
                    props.SetColor("_BaseColor", Color.green); props.SetColor("_Color2", Color.green); props.SetColor("_Color3", Color.green);
                    props.SetVector("_GlobalAmbientColor", Vector4.one); grassRenderer.SetPropertyBlock(props);
                    props.SetVectorArray("_InstanceColor", new[] { new Vector4(0, 1, 0, 1) });
                    props.SetVectorArray("_InstanceNormal", new[] { new Vector4(0, 1, 0, 1) });
                    props.SetVectorArray("_InstanceStyle", new[] { Vector4.zero });
                    instancedMaterial = material; instancedProperties = props;
                    foreach (bool useInstancing in new[] { false, true })
                    foreach (bool pixelMode in new[] { false, true })
                    foreach (bool perspective in new[] { false, true })
                    {
                        instanced = useInstancing; grassRenderer.enabled = !instanced;
                        pixel.SetActive(pixelMode); camera.orthographic = !perspective; camera.fieldOfView = 40;
                        foreach (bool contacts in new[] { true, false })
                        {
                            profile.foamWidth = contacts ? 0 : .6f; profile.intersectionWidth = contacts ? 1 : 0;
                            rock.SetActive(false);
                            var image = Capture(camera);
                            string context = $"{shaderName}, instanced={instanced}, pixel={pixelMode}, perspective={perspective}, contacts={contacts}";
                            Save(image, $"WaterGrass-{shaderName.Replace('/', '-')}-{instanced}-{pixelMode}-{perspective}-{contacts}.png");
                            int green = 0; foreach (var c in image) if (c.g > c.r + .15f && c.g > c.b + .15f) green++;
                            Assert.That(green, Is.GreaterThan(20), "Grass must remain visible in front of the water: " + context);
                            Assert.That(FoamPixels(image), Is.Zero, "Grass must not seed contact or shoreline foam: " + context);
                            rock.SetActive(true);
                            Assert.That(FoamPixels(Capture(camera)), Is.GreaterThan(20), "Solid intersections must still receive foam: " + context);
                        }
                    }
                }
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= DrawGrass;
                GraphicsSettings.defaultRenderPipeline = previousDefault; QualitySettings.renderPipeline = previousQuality;
                EditorSceneManager.ClosePreviewScene(scene);
                for (int i = owned.Count - 1; i >= 0; i--) if (owned[i]) Object.DestroyImmediate(owned[i]);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator PolygonUsesDepthForLandAndAllowsOverlappingMeshes()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode,Is.False);
            for(int i=0;i<SceneManager.sceneCount;i++)Assert.That(SceneManager.GetSceneAt(i).isDirty,Is.False,"Save modified scenes first.");
            var previousDefault=GraphicsSettings.defaultRenderPipeline;var previousQuality=QualitySettings.renderPipeline;
            var scene=EditorSceneManager.NewPreviewScene();var renderer=ScriptableObject.CreateInstance<UniversalRendererData>();var feature=ScriptableObject.CreateInstance<WaterRendererFeature>();renderer.rendererFeatures.Add(feature);
            var pixel=ScriptableObject.CreateInstance<PixelRendererFeature>();var outlineMaterial=new Material(Shader.Find("Hidden/OutlineShader"));var compositeMaterial=new Material(Shader.Find("Hidden/CompositeShader"));pixel.settings.width=pixel.settings.height=128;pixel.settings.outlineMaterial=outlineMaterial;pixel.settings.compositeMaterial=compositeMaterial;pixel.settings.upscaleMaterial=null;pixel.SetActive(false);renderer.rendererFeatures.Add(pixel);
            var pipeline=UniversalRenderPipelineAsset.Create(renderer);pipeline.msaaSampleCount=1;pipeline.supportsCameraDepthTexture=pipeline.supportsCameraOpaqueTexture=true;
            var profile=ScriptableObject.CreateInstance<WaterProfile>();profile.shallowColor=profile.deepColor=new Color(.05f,.6f,.85f);profile.opacity=1;profile.reflectionQuality=WaterReflectionQuality.Disabled;profile.reflectionStrength=profile.refractionStrength=profile.glintDensity=profile.foamWidth=profile.intersectionWidth=0;profile.cloudShadows=false;profile.ambientStrength=profile.shadowStrength=0;
            var landMaterial=new Material(Shader.Find("Universal Render Pipeline/Unlit"));landMaterial.SetColor("_BaseColor",new Color(.8f,.1f,.1f));
            var ground=GameObject.CreatePrimitive(PrimitiveType.Cube);SceneManager.MoveGameObjectToScene(ground,scene);ground.layer=31;ground.transform.position=Vector3.down*1.1f;ground.transform.localScale=new Vector3(16,.2f,16);ground.GetComponent<MeshRenderer>().sharedMaterial=landMaterial;
            var island=GameObject.CreatePrimitive(PrimitiveType.Cube);SceneManager.MoveGameObjectToScene(island,scene);island.layer=31;island.transform.position=new Vector3(0,.1f,0);island.transform.localScale=new Vector3(1.5f,1,1.5f);island.GetComponent<MeshRenderer>().sharedMaterial=landMaterial;
            var lightObject=new GameObject("Polygon sun");SceneManager.MoveGameObjectToScene(lightObject,scene);var light=lightObject.AddComponent<Light>();light.type=LightType.Directional;light.cullingMask=1<<31;light.transform.rotation=Quaternion.Euler(90,0,0);
            var cameraObject=new GameObject("Polygon capture");SceneManager.MoveGameObjectToScene(cameraObject,scene);var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;camera.scene=scene;camera.orthographic=true;camera.aspect=1;camera.orthographicSize=7;camera.cullingMask=1<<31;camera.transform.SetPositionAndRotation(new Vector3(0,12,0),Quaternion.Euler(90,0,0));camera.nearClipPlane=.1f;camera.farClipPlane=30;camera.allowHDR=camera.allowMSAA=false;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
            var outline=new[]{new Vector2(-4,-4),new Vector2(4,-4),new Vector2(4,1),new Vector2(1,1),new Vector2(1,4),new Vector2(-4,4)};
            WaterPolygon Polygon(string name)
            {
                var go=new GameObject(name);SceneManager.MoveGameObjectToScene(go,scene);go.layer=31;var polygon=go.AddComponent<WaterPolygon>();go.GetComponent<WaterSurface>().profile=profile;Assert.That(polygon.TrySetPoints(outline,out string message),Is.True,message);polygon.Rebuild();return polygon;
            }
            var first=Polygon("Concave water");
            try
            {
                GraphicsSettings.defaultRenderPipeline=QualitySettings.renderPipeline=pipeline;yield return null;yield return null;
                var still=Capture(camera);Assert.That(WaterRendererFeature.LastDrawnSurfaceCount(camera),Is.EqualTo(1));
                Color Sample(Color[] pixels,Vector3 world){var p=camera.WorldToViewportPoint(world);return pixels[Mathf.Clamp((int)(p.y*512),0,511)*512+Mathf.Clamp((int)(p.x*512),0,511)];}
                // Static exports need only flat geometry. Leftover mesh data
                // from an older asset must not override live depth or foam.
                var polygonMesh=first.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(polygonMesh.uv2.Length,Is.Zero,"Polygon generation must not write a legacy shoreline/depth channel.");
                profile.deepColor=Color.black;profile.foamWidth=.2f;var liveDepth=Capture(camera);
                var obsoleteFields=new Vector2[polygonMesh.vertexCount];
                for(int i=0;i<obsoleteFields.Length;i++)obsoleteFields[i]=new Vector2(0,100);
                polygonMesh.uv2=obsoleteFields;var withObsoleteFields=Capture(camera);
                CollectionAssert.AreEqual(liveDepth,withObsoleteFields,"The water shader must ignore obsolete mesh shoreline/depth data.");
                polygonMesh.uv2=System.Array.Empty<Vector2>();profile.deepColor=profile.shallowColor;profile.foamWidth=0;
                var wet=Sample(still,new Vector3(2,0,-2));Assert.That(wet.b,Is.GreaterThan(wet.r+.1f),"Flat polygon renders water over submerged ground.");
                foreach(var position in new[]{Vector3.zero,new Vector3(3,0,3),new Vector3(5,0,0)})
                {var land=Sample(still,position);Assert.That(land.r,Is.GreaterThan(land.b+.2f),"Raised land / cutout / outside at "+position+" remains land. Actual="+land);}
                Assert.That(first.TrySetSmoothing(true,6,out string smoothingMessage),Is.True,smoothingMessage);
                foreach(bool pixelMode in new[]{false,true})
                {
                    pixel.SetActive(pixelMode);var rounded=Capture(camera);
                    var corner=Sample(rounded,new Vector3(-3.9f,0,-3.9f));
                    Assert.That(corner.b,Is.GreaterThan(corner.r+.1f),"Unity Auto Smooth retains water inside the control corner (pixel renderer="+pixelMode+").");
                    var outside=Sample(rounded,new Vector3(-5.5f,0,-5.5f));Assert.That(outside.r,Is.GreaterThan(outside.b+.2f),"The native curved shoreline still excludes outside ground.");
                    var interior=Sample(rounded,new Vector3(2,0,-2));Assert.That(interior.b,Is.GreaterThan(interior.r+.1f),"Rounded interior stays water.");
                    foreach(var position in new[]{Vector3.zero,new Vector3(3,0,3)}){var land=Sample(rounded,position);Assert.That(land.r,Is.GreaterThan(land.b+.2f),"Rounded water preserves raised land and concavity.");}
                    Save(rounded,pixelMode?"PolygonWater-Rounded-Pixel.png":"PolygonWater-Rounded.png");
                }
                pixel.SetActive(false);Assert.That(first.TrySetSmoothing(false,6,out _),Is.True);
                var source=JsonUtility.ToJson(first);var mesh=first.GetComponent<MeshFilter>().sharedMesh;
                var second=Polygon("Overlapping water");var overlap=Capture(camera);Assert.That(WaterRendererFeature.LastDrawnSurfaceCount(camera),Is.EqualTo(2),"Both overlapping meshes stay registered and draw.");
                int changed=0;for(int i=0;i<still.Length;i++)if((new Vector3(still[i].r-overlap[i].r,still[i].g-overlap[i].g,still[i].b-overlap[i].b)).sqrMagnitude>.0001f)changed++;
                Assert.That(changed,Is.Zero,"Identical flat meshes with the same profile do not accumulate extra transparency.");
                pixel.SetActive(true);var pixelImage=Capture(camera);Assert.That(WaterRendererFeature.LastDrawnSurfaceCount(camera),Is.EqualTo(2));
                var pixelWater=Sample(pixelImage,new Vector3(2,0,-2));Assert.That(pixelWater.b,Is.GreaterThan(pixelWater.r+.1f),"Polygon renders through the pixel renderer.");
                foreach(var position in new[]{Vector3.zero,new Vector3(3,0,3),new Vector3(5,0,0)}){var land=Sample(pixelImage,position);Assert.That(land.r,Is.GreaterThan(land.b+.2f),"Pixel renderer preserves land/cutout/outside coverage at "+position);}
                Save(pixelImage,"PolygonWater-Pixel.png");
                second.enabled=false;island.transform.localScale=new Vector3(3,2,3);Capture(camera);
                Assert.That(JsonUtility.ToJson(first),Is.EqualTo(source));Assert.That(first.GetComponent<MeshFilter>().sharedMesh,Is.SameAs(mesh),"Land edits do not rebuild polygon geometry.");
                Save(still,"PolygonWater.png");
                // A sloping bed intersects the flat polygon inside its outline,
                // exercising scene-depth contact foam in both render paths.
                island.SetActive(false);ground.transform.position=Vector3.down*.4f;ground.transform.rotation=Quaternion.Euler(0,0,10);
                profile.foamColor=Color.white;profile.intersectionWidth=.3f;profile.foamMotion=profile.foamSpeed=profile.waveStrength=0;
                int FoamPixels(Color[] pixels){int count=0;foreach(var color in pixels)if(color.r>.7f&&color.g>.7f&&color.b>.7f)count++;return count;}
                foreach(bool pixelMode in new[]{false,true})
                {
                    pixel.SetActive(pixelMode);profile.foamMotion=0;var fullFoam=Capture(camera);
                    profile.foamMotion=1;var movingFoam=Capture(camera);
                    Assert.That(FoamPixels(fullFoam),Is.GreaterThan(FoamPixels(movingFoam)+20),"Foam motion must reach the visible contact edge (pixel renderer="+pixelMode+").");
                    Assert.That(FoamPixels(movingFoam),Is.GreaterThan(20),"Animated contact foam must retain a visible edge.");
                    Save(movingFoam,pixelMode?"WaterFoam-Pixel.png":"WaterFoam.png");
                }
                // Polygon shoreline width must work without a secondary mesh channel
                // or contact foam, on shallow banks and tilted cameras.
                profile.intersectionWidth=0;profile.foamMotion=0;
                foreach(bool pixelMode in new[]{false,true})
                foreach(float bankAngle in new[]{3f,15f})
                foreach(float viewAngle in new[]{90f,45f})
                {
                    pixel.SetActive(pixelMode);ground.transform.rotation=Quaternion.Euler(0,0,bankAngle);
                    ground.transform.position=Vector3.down*.2f;
                    camera.transform.SetPositionAndRotation(new Vector3(0,12,-12/Mathf.Tan(viewAngle*Mathf.Deg2Rad)),Quaternion.Euler(viewAngle,0,0));
                    profile.foamWidth=0;var disabled=Capture(camera);
                    profile.foamWidth=.2f;var narrow=Capture(camera);
                    profile.foamWidth=.8f;var wide=Capture(camera);
                    string context=$"pixel={pixelMode}, bank={bankAngle}, view={viewAngle}";
                    Assert.That(FoamPixels(disabled),Is.Zero,"Zero widths must disable all foam: "+context);
                    Assert.That(FoamPixels(narrow),Is.GreaterThan(20),"Polygon Foam Width must produce a visible shoreline: "+context);
                    Assert.That(FoamPixels(wide),Is.GreaterThan(FoamPixels(narrow)+100),"Increasing Foam Width must widen the polygon shoreline: "+context);
                    Save(wide,$"WaterShore-{pixelMode}-{bankAngle}-{viewAngle}.png");
                }
                // Shallow contact foam must respect an independent horizontal cap.
                profile.foamWidth=0;profile.intersectionWidth=1;
                ground.transform.rotation=Quaternion.Euler(0,0,3);ground.transform.position=Vector3.down*.2f;
                foreach(bool pixelMode in new[]{false,true})
                foreach(bool perspective in new[]{false,true})
                {
                    pixel.SetActive(pixelMode);camera.orthographic=!perspective;camera.fieldOfView=50;
                    profile.contactMaxDistance=0;var disabled=Capture(camera);
                    profile.contactMaxDistance=.2f;var narrow=Capture(camera);
                    profile.contactMaxDistance=.8f;var wide=Capture(camera);
                    profile.contactMaxDistance=2;var uncapped=Capture(camera);
                    string context=$"pixel={pixelMode}, perspective={perspective}";
                    Assert.That(FoamPixels(disabled),Is.Zero,"Zero maximum contact distance must disable contacts: "+context);
                    Assert.That(FoamPixels(narrow),Is.GreaterThan(20),"Capped contact foam must retain a visible edge: "+context);
                    Assert.That(FoamPixels(wide),Is.GreaterThan(FoamPixels(narrow)+100),"Maximum Contact Distance must control spread: "+context);
                    Assert.That(FoamPixels(uncapped),Is.GreaterThan(FoamPixels(wide)*2),"The cap must remove the broad shallow-bank sheet: "+context);
                    Save(narrow,$"WaterContact-Capped-{pixelMode}-{perspective}.png");
                    Save(uncapped,$"WaterContact-Uncapped-{pixelMode}-{perspective}.png");
                    profile.foamWidth=.8f;profile.contactMaxDistance=0;
                    Assert.That(FoamPixels(Capture(camera)),Is.GreaterThan(20),"Disabling contact foam must preserve the independent shoreline band.");
                    profile.foamWidth=0;
                }
                // Fully submerged shelves and steep facets are not shorelines,
                // even when their depth derivatives resemble a nearby contact.
                ground.transform.rotation=Quaternion.identity;ground.transform.position=Vector3.down*1.1f;
                island.SetActive(true);island.transform.localScale=new Vector3(2,1,3);
                profile.foamWidth=.8f;profile.intersectionWidth=1;profile.contactMaxDistance=.8f;
                foreach(bool pixelMode in new[]{false,true})
                foreach(bool perspective in new[]{false,true})
                foreach(float viewAngle in new[]{90f,45f})
                foreach(bool tilted in new[]{false,true})
                {
                    pixel.SetActive(pixelMode);camera.orthographic=!perspective;
                    camera.transform.SetPositionAndRotation(new Vector3(0,12,-12/Mathf.Tan(viewAngle*Mathf.Deg2Rad)),Quaternion.Euler(viewAngle,0,0));
                    island.transform.rotation=Quaternion.Euler(0,0,tilted?30:0);
                    island.transform.position=Vector3.down*(tilted?1.05f:.52f);
                    var submerged=Capture(camera);
                    Assert.That(FoamPixels(submerged),Is.Zero,$"Submerged steps/facets must never seed foam (pixel={pixelMode}, perspective={perspective}, view={viewAngle}, tilted={tilted}).");
                    Save(submerged,$"WaterSubmerged-{pixelMode}-{perspective}-{viewAngle}-{tilted}.png");
                }
                // A suspended solid occludes nearby probes without intersecting
                // the water. Neither its top nor its underside is a shoreline,
                // including gaps smaller than the requested foam width.
                island.transform.rotation=Quaternion.identity;
                island.transform.localScale=new Vector3(2,.4f,2);
                ground.transform.rotation=Quaternion.identity;
                foreach(bool pixelMode in new[]{false,true})
                foreach(bool perspective in new[]{false,true})
                foreach(float viewAngle in new[]{90f,45f})
                foreach(float gap in new[]{.03f,.4f,2f})
                foreach(bool contacts in new[]{false,true})
                {
                    pixel.SetActive(pixelMode);camera.orthographic=!perspective;
                    camera.transform.SetPositionAndRotation(new Vector3(0,12,-12/Mathf.Tan(viewAngle*Mathf.Deg2Rad)),Quaternion.Euler(viewAngle,0,0));
                    ground.transform.position=Vector3.down*(contacts?.2f:1.1f);
                    island.transform.position=Vector3.up*(gap+.2f);
                    profile.foamWidth=contacts?0:.8f;profile.intersectionWidth=contacts?1:0;profile.contactMaxDistance=.8f;
                    var hovering=Capture(camera);
                    Save(hovering,$"WaterHovering-{pixelMode}-{perspective}-{viewAngle}-{gap}-{contacts}.png");
                    Assert.That(FoamPixels(hovering),Is.Zero,$"Suspended solids must not seed foam (pixel={pixelMode}, perspective={perspective}, view={viewAngle}, gap={gap}, contacts={contacts}).");
                }
                ground.transform.position=Vector3.down*1.1f;
                island.transform.localScale=new Vector3(2,1,3);
                // A real vertical intersection needs a band, even over a flat bed.
                camera.orthographic=true;camera.transform.SetPositionAndRotation(new Vector3(0,12,0),Quaternion.Euler(90,0,0));
                island.transform.rotation=Quaternion.identity;island.transform.position=Vector3.zero;
                profile.intersectionWidth=0;
                foreach(bool pixelMode in new[]{false,true})
                {
                    pixel.SetActive(pixelMode);profile.foamWidth=.2f;var narrow=Capture(camera);
                    profile.foamWidth=.6f;var wide=Capture(camera);
                    Assert.That(FoamPixels(narrow),Is.GreaterThan(20),"Actual vertical shore must receive foam over a flat bed.");
                    Assert.That(FoamPixels(wide),Is.GreaterThan(FoamPixels(narrow)+100),"Foam Width must widen the actual vertical shore.");
                    var interior=Sample(wide,new Vector3(-3,0,-2));
                    Assert.That(interior.b,Is.GreaterThan(interior.r+.1f),"Water beyond the requested width must remain foam-free.");
                    Save(wide,$"WaterActualShore-{pixelMode}.png");
                }
                island.SetActive(false);profile.foamWidth=.8f;profile.intersectionWidth=1;
                camera.orthographic=true;profile.contactMaxDistance=.5f;
                ground.transform.rotation=Quaternion.identity;ground.transform.position=Vector3.down*.11f;
                foreach(bool pixelMode in new[]{false,true})
                {
                    pixel.SetActive(pixelMode);profile.foamWidth=.8f;
                    Assert.That(FoamPixels(Capture(camera)),Is.Zero,"Flat submerged shelves must not receive shoreline foam everywhere.");
                }
            }
            finally
            {
                GraphicsSettings.defaultRenderPipeline=previousDefault;QualitySettings.renderPipeline=previousQuality;EditorSceneManager.ClosePreviewScene(scene);Object.DestroyImmediate(profile);Object.DestroyImmediate(landMaterial);Object.DestroyImmediate(pipeline);Object.DestroyImmediate(renderer);Object.DestroyImmediate(feature);Object.DestroyImmediate(pixel);Object.DestroyImmediate(outlineMaterial);Object.DestroyImmediate(compositeMaterial);
            }
            yield return null;
        }
        static void Save(Color[] colors,string name){var image=new Texture2D(512,512,TextureFormat.RGBA32,false,true);image.SetPixels(colors);image.Apply();Directory.CreateDirectory("Temp/WaterValidation");File.WriteAllBytes("Temp/WaterValidation/"+name,image.EncodeToPNG());Object.DestroyImmediate(image);}
        static Color[] Capture(Camera camera)
        {
            var texture=RenderTexture.GetTemporary(512,512,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);var previous=RenderTexture.active;var image=new Texture2D(512,512,TextureFormat.RGBA32,false,true);
            try{RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=texture});RenderTexture.active=texture;image.ReadPixels(new Rect(0,0,512,512),0,0);image.Apply();return image.GetPixels();}
            finally{RenderTexture.active=previous;RenderTexture.ReleaseTemporary(texture);Object.DestroyImmediate(image);}
        }
    }
}
