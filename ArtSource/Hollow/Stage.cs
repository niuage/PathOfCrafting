using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Eloise.Grass;
using Hollow;
using PixelDemo.Atmosphere;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

public static class OctoberStage
{
    const string Art = "Assets/Hollow/";
    const string Fbx = Art + "Models/The Hollow.fbx";
    const string SceneFile = "Assets/Scenes/The Hollow.unity";
    const string Palette = Art + "Materials/October paints.asset";
    static Color Ink(string hex)
    {
        if (!ColorUtility.TryParseHtmlString("#" + hex, out var color)) throw new ArgumentException(hex);
        return color;
    }
    static T Asset<T>(string path, Func<T> create) where T : UnityEngine.Object
    {
        T result = AssetDatabase.LoadAssetAtPath<T>(path);
        if (!result) { result = create(); AssetDatabase.CreateAsset(result, path); }
        return result;
    }
    static Material Effect(string name, string shader)
    {
        return Asset(Art+"Materials/"+name+".mat", () => new Material(Shader.Find(shader)));
    }
    static readonly Dictionary<string, string> SurfacePaints = new Dictionary<string, string>();
    static OctoberStage()
    {
        void Group(string texture, string inks)
        {
            foreach (string ink in inks.Split(' ')) SurfacePaints.Add(ink, texture);
        }
        Group("Slate", "343047 3c374f 302d44 403b51 353047 2d293e 443e55 39344b");
        Group("Weatherboard", "726878 807383 695e70 796b78 655f72 887984 897076 9a8c95 8d8391 4f4848 4c3944");
        Group("Door", "685950 79695e 6a5a55 75655c a096a2 463340");
        Group("Glass", "ffb952E ffc761E ffae48E 34344b");
        Group("Birch", "aeb0b8 bdafad aaa1ae c4b6b0 5d4850");
        Group("Needles", "954d43 a25444 89434a ad5b48 783c43 914a40");
        Group("Masonry", "885c61 98676b 825763 795563 895b60 976568 7d5661 a57272");
        Group("Earth", "796057 805e52 765956 725655 805f57");
    }

    public static void BindLanternBeam()
    {
        var glow = Effect("Porch lantern glow", "Hollow/Foxfire beam");
        var importer = (ModelImporter)AssetImporter.GetAtPath(Fbx);
        var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), "Foxfire shaft");
        if (importer.GetExternalObjectMap().TryGetValue(id,out var previous) && previous==glow) return;
        importer.AddRemap(id,glow);
        importer.SaveAndReimport();
    }

    public static void PaintModel()
    {
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
        var inks = source.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials)
            .Select(m => m.name).Distinct().Where(n => n.StartsWith("Paint_")).ToArray();
        if (inks.Length < 30) throw new Exception("Missing named Blender paint slots.");
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        var main = Asset(Palette, () => new Material(shader));
        var stored = AssetDatabase.LoadAllAssetsAtPath(Palette).OfType<Material>().ToDictionary(m => m.name);
        var importer = (ModelImporter)AssetImporter.GetAtPath(Fbx);
        var remaps = importer.GetExternalObjectMap();
        bool changed = false;
        foreach (string ink in inks)
        {
            if (!stored.TryGetValue(ink, out var mat))
            {
                mat = new Material(shader) { name = ink };
                AssetDatabase.AddObjectToAsset(mat, main);
            }
            string code = ink.Substring(6);
            Color colour = Ink(code.Substring(0,6));
            mat.SetColor("_BaseColor",colour);
            mat.SetFloat("_Smoothness",.10f);
            mat.SetFloat("_SpecularHighlights",0);
            mat.SetFloat("_EnvironmentReflections",0);
            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            if (code.Length>6)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor",colour.linear*(code.EndsWith("M") ? 5.0f : 3.1f));
                mat.globalIlluminationFlags=MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            if (SurfacePaints.TryGetValue(code, out string surface))
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"Textures/"+surface+".png");
                if (!tex) throw new FileNotFoundException("Missing Hollow surface texture",surface);
                mat.SetTexture("_BaseMap",tex);
                mat.SetTexture("_MainTex",tex);
                // Compensate for the albedo map's midtone, leaving room for painted highlights.
                float lift = surface=="Earth" ? 1.08f : surface=="Birch" ? 1.27f : surface=="Slate" ? 1.9f : 1.55f;
                Color tint = new Color(Mathf.Min(1,colour.r*lift), Mathf.Min(1,colour.g*lift), Mathf.Min(1,colour.b*lift));
                mat.SetColor("_BaseColor",tint);
                mat.SetColor("_Color",tint);
                if (code.EndsWith("E")) mat.SetTexture("_EmissionMap",tex);
            }
            EditorUtility.SetDirty(mat);
            var id = new AssetImporter.SourceAssetIdentifier(typeof(Material),ink);
            if (!remaps.TryGetValue(id,out var previous) || previous!=mat)
            {
                importer.AddRemap(id,mat); changed=true;
            }
        }
        AssetDatabase.SaveAssets();
        if (changed) importer.SaveAndReimport();
    }
    static float Height(float x,float z) => .12f*Mathf.Sin(x*.51f+z*.28f)+.085f*Mathf.Cos(z*.87f-x*.24f)+.052f*Mathf.Sin(1.34f*x+.68f*z);
    static float PathX(float z) => .10f-1.5f*Mathf.Sin((z+2.5f)*.76f)-.22f*(z+2.5f);
    static GrassGradientEntry GrassTint(string name,string bottom,string top,float weight)
    {
        var g = new Gradient();
        g.SetKeys(new[]{new GradientColorKey(Ink(bottom),0),new GradientColorKey(Ink(top),1)},
            new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(1,1)});
        return new GrassGradientEntry {name=name,gradient=g,weight=weight};
    }
    static void Meadow(Collider surface)
    {
        var style=Asset(Art+"Grass/October sedge.asset",ScriptableObject.CreateInstance<GrassStyle>);
        style.shader=Shader.Find("Eloise/Instanced Grass");
        style.sprite=AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"Grass/GrassTuft.png");
        style.width=new Vector2(.095f,.23f); style.height=new Vector2(.15f,.43f);
        style.gradients=new List<GrassGradientEntry> {GrassTint("Russet","49373c","916452",4),
            GrassTint("Straw","52413c","a38a64",2),GrassTint("Heather","493b49","836674",1)};
        style.tintVariation=.22f;style.windAmplitude=.045f;style.windSpeed=.83f;
        style.lightingStrength=.71f;style.thinningStart=49;style.thinningEnd=85;style.drawDistance=115;
        style.Invalidate();EditorUtility.SetDirty(style);
        var paint=Asset(Art+"Grass/Clearing roots.asset",ScriptableObject.CreateInstance<GrassPaintData>);
        var roots=new List<GrassRoot>(); var rng=new System.Random(313);
        for(int i=0;i<14300;i++)
        {
            float x=(float)(rng.NextDouble()-.5)*17.25f,z=(float)(rng.NextDouble()-.5)*14.43f;
            if (Mathf.Abs(x)<2.5f && Mathf.Abs(z)<2.63f) continue;
            if (z < -2.47f && Mathf.Abs(x-PathX(z)) < .72f+.18f*Mathf.PerlinNoise(x,z)) continue;
            float noise=Mathf.PerlinNoise(x*.60f,z*.60f);
            if(rng.NextDouble()>Mathf.Clamp01((noise-.23f)*1.86f))continue;
            roots.Add(new GrassRoot {position=new Vector3(x,Height(x,z)+.015f,z),normal=Vector3.up,seed=(uint)rng.Next()});
        }
        paint.Replace(roots);EditorUtility.SetDirty(paint);
        var layer=new GameObject("October sedge - Eloise grass").AddComponent<GrassLayer>();
        layer.style=style;layer.paintData=paint;layer.surfaces=new[]{surface};layer.Invalidate();
    }
    public static void PlacePixelAtmosphere()
    {
        var scene=SceneManager.GetActiveScene();
        var provider=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<PixelAtmosphere>(true)).SingleOrDefault();
        if(!provider) provider=new GameObject("October pixel atmosphere").AddComponent<PixelAtmosphere>();
        var rays=Asset(Art+"Atmosphere/October moon rays.asset",()=>{
            var settings=ScriptableObject.CreateInstance<AtmosphereRaySettings>();
            settings.projectedPattern=AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Runtime/Rendering/Textures/CloudNoise.png");
            // The Hollow uses fixed moonlight, including when no day/night cycle is present.
            settings.projectedDayColor=Ink("a8b9e5");
            settings.projectedNightColor=settings.projectedDayColor;
            settings.projectedSliceOpacity=.075f;settings.projectedMaxOpacity=.16f;
            settings.projectedEdgeWidth=.08f;
            return settings;
        });
        provider.atmosphereRaySettings=rays;
        EditorUtility.SetDirty(provider);
        EditorSceneManager.MarkSceneDirty(scene);
    }
    static Light Lamp(string name,LightType type,Vector3 pos,Color colour,float intensity,float range=10)
    {
        var l=new GameObject(name).AddComponent<Light>();l.type=type;l.transform.position=pos;
        l.color=colour;l.intensity=intensity;l.range=range;l.shadows=LightShadows.None;
        return l;
    }
    static GameObject Shape(string name,PrimitiveType type,Vector3 position,Vector3 scale,Material mat)
    {
        var g=GameObject.CreatePrimitive(type);g.name=name;g.transform.position=position;g.transform.localScale=scale;
        UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());
        var r=g.GetComponent<Renderer>();r.sharedMaterial=mat;r.shadowCastingMode=ShadowCastingMode.Off;
        r.receiveShadows=false;r.allowOcclusionWhenDynamic=false;return g;
    }
    struct CloudLobe
    {
        public Vector3 centre, inverseRadii;
        public CloudLobe(float x,float y,float z,float rx,float ry,float rz)
        {
            centre=new Vector3(x,y,z);
            inverseRadii=new Vector3(1/rx,1/ry,1/rz);
        }
    }
    static Texture3D BakeCloud(string name,CloudLobe[] lobes,float seed)
    {
        const int width=96,height=48,depth=48;
        var texture=Asset(Art+"Atmosphere/"+name+".asset",
            ()=>new Texture3D(width,height,depth,TextureFormat.R8,false));
        texture.wrapMode=TextureWrapMode.Clamp;texture.filterMode=FilterMode.Bilinear;
        var voxels=new byte[width*height*depth];
        for(int z=1;z<depth-1;z++)
        for(int y=1;y<height-1;y++)
        for(int x=1;x<width-1;x++)
        {
            var p=new Vector3(2*(x+.5f)/width-1,2*(y+.5f)/height-1,2*(z+.5f)/depth-1);
            float d=10;
            foreach(var lobe in lobes)
            {
                float next=Vector3.Scale(p-lobe.centre,lobe.inverseRadii).magnitude-1;
                float blend=Mathf.Max(.29f-Mathf.Abs(d-next),0);
                d=Mathf.Min(d,next)-blend*blend/(4*.29f);
            }
            if(d>.42f)continue;
            float softNoise=Mathf.PerlinNoise(seed+3.2f*p.x+1.3f*p.z,12+2.7f*p.y-.61f*p.z);
            float detail=Mathf.PerlinNoise(41+7.2f*p.x-3.1f*p.z,seed+5.6f*p.y+2.3f*p.z);
            d+=(softNoise-.5f)*.46f+(detail-.5f)*.15f;
            float density=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.19f,-.67f,d));
            float edge=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.87f,.99f,
                Mathf.Max(Mathf.Abs(p.x),Mathf.Max(Mathf.Abs(p.y),Mathf.Abs(p.z)))));
            voxels[x+width*(y+height*z)]=(byte)Mathf.RoundToInt(255*density*edge*(.79f+.21f*softNoise));
        }
        texture.SetPixelData(voxels,0);texture.Apply(false,false);EditorUtility.SetDirty(texture);
        return texture;
    }
    static void PlaceClouds(Camera cam,GameObject sky)
    {
        // Place these once in the opening composition. The cloud transforms have no camera parent.
        var view=cam.transform;
        Vector3 aim=view.position+view.forward*32;
        Vector3 InOpeningView(float x,float y,float depth) => aim+view.right*x+view.up*y+view.forward*depth;
        Vector3 moon=InOpeningView(5,5.82f,37);
        var moonWorld=new Vector4(moon.x,moon.y,moon.z,.70f);
        sky.name="October night sky";
        var skyMaterial=sky.GetComponent<Renderer>().sharedMaterial;
        var group=cam.gameObject.scene.GetRootGameObjects().FirstOrDefault(g=>g.name=="Cloud banks");
        if(!group)group=new GameObject("Cloud banks");
        void Bank(string name,Vector3 position,Vector3 size,float yaw,CloudLobe[] lobes,float seed)
        {
            var paint=Effect(name,"Hollow/Moonlit cloud volume");
            paint.SetTexture("_CloudDensity",BakeCloud(name,lobes,seed));
            paint.SetVector("_MoonWorld",moonWorld);EditorUtility.SetDirty(paint);
            var existing=group.transform.Find(name);
            var bank=existing ? existing.gameObject : Shape(name,PrimitiveType.Cube,position,size,paint);
            bank.transform.SetParent(group.transform,false);
            bank.transform.SetPositionAndRotation(position,Quaternion.Euler(0,view.eulerAngles.y+yaw,0));
            bank.transform.localScale=size;
        }
        Bank("West cloud",InOpeningView(-4.72f,5.20f,2.3f),new Vector3(8.2f,3.55f,3.4f),-8,new[]{
            new CloudLobe(-.66f,-.23f,-.06f,.27f,.47f,.45f),new CloudLobe(-.37f,-.12f,.17f,.36f,.53f,.59f),
            new CloudLobe(-.16f,.02f,-.26f,.30f,.50f,.57f),new CloudLobe(.11f,.04f,.08f,.43f,.59f,.70f),
            new CloudLobe(.42f,.27f,-.05f,.33f,.62f,.66f),new CloudLobe(.68f,.15f,.10f,.24f,.40f,.50f),
            new CloudLobe(-.48f,-.17f,-.38f,.27f,.39f,.45f),new CloudLobe(-.06f,.18f,-.38f,.23f,.38f,.44f)},10.4f);
        Bank("Crescent cloud",InOpeningView(3.10f,5.25f,3.6f),new Vector3(7.75f,3.30f,3.55f),6,new[]{
            new CloudLobe(-.63f,-.03f,.12f,.30f,.50f,.48f),new CloudLobe(-.39f,.22f,-.10f,.32f,.61f,.61f),
            new CloudLobe(-.12f,.07f,.25f,.40f,.51f,.58f),new CloudLobe(.12f,-.10f,-.16f,.45f,.52f,.69f),
            new CloudLobe(.43f,-.04f,.07f,.34f,.56f,.62f),new CloudLobe(.67f,-.29f,-.09f,.23f,.38f,.46f),
            new CloudLobe(.80f,-.46f,.04f,.14f,.26f,.30f),
            new CloudLobe(-.39f,.03f,-.39f,.26f,.40f,.37f)},27.2f);
        skyMaterial.SetVector("_MoonWorld",moonWorld);EditorUtility.SetDirty(skyMaterial);
    }
    public static string InstallClouds()
    {
        var scene=SceneManager.GetActiveScene();
        if(EditorApplication.isPlaying || scene.path!=SceneFile)throw new InvalidOperationException("Open The Hollow in Edit Mode.");
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var cam=Camera.main;
        var sky=cam.transform.Find("October night sky") ?? cam.transform.Find("Moon, stars and banks of cloud");
        PlaceClouds(cam,sky.gameObject);
        EditorSceneManager.MarkSceneDirty(scene);AssetDatabase.SaveAssets();
        if(!EditorSceneManager.SaveScene(scene))throw new IOException("Could not save cloud placement");
        return scene.path;
    }
    public static string Build()
    {
        if(EditorApplication.isPlaying)throw new InvalidOperationException("Build the stage in Edit Mode.");
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        BindLanternBeam();
        PaintModel();
        var previous=SceneManager.GetActiveScene();
        if(previous.path==SceneFile && previous.isDirty)throw new InvalidOperationException("Save the open Hollow scene before rebuilding.");
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        var model=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Fbx),scene);
        model.name="The Hollow - Blender set";model.transform.rotation=Quaternion.Euler(0,180,0);
        var all=model.GetComponentsInChildren<Transform>();
        var smoke=model.AddComponent<ChimneySmoke>();
        smoke.puffs=all.Where(t=>t.name.StartsWith("Chimney wisp ")).OrderBy(t=>t.name,StringComparer.Ordinal).ToArray();
        foreach(var puff in smoke.puffs)puff.GetComponent<MeshRenderer>().shadowCastingMode=ShadowCastingMode.Off;
        var terrain=all.First(t=>t.name.StartsWith("Clearing -")).gameObject;
        var collider=terrain.AddComponent<MeshCollider>();
        collider.sharedMesh=terrain.GetComponent<MeshFilter>().sharedMesh;
        foreach(var t in all.Where(t=>t.name.StartsWith("Wisp ") || t.name.StartsWith("Bat ")))
        {
            bool bat=t.name.StartsWith("Bat ");var drift=t.gameObject.AddComponent<HollowDrift>();
            drift.lift=bat?.075f:.105f;drift.frequency=bat?2.4f:1.08f;drift.sway=bat?8:3;drift.phase=t.position.x;
        }
        Meadow(collider);
        var cam=new GameObject("Main Camera").AddComponent<Camera>();
        cam.tag="MainCamera";cam.gameObject.AddComponent<AudioListener>();
        Vector3 aim=new Vector3(0,4.58f,0);
        Vector3 backward=new Vector3(-.68f,.275f,-.733f).normalized;
        cam.transform.position=aim+backward*32;cam.transform.rotation=Quaternion.LookRotation(-backward);
        cam.orthographic=true;cam.orthographicSize=9.60f;cam.nearClipPlane=.05f;cam.farClipPlane=125;
        var orbitCamera=cam.gameObject.AddComponent<HollowOrbitCamera>();
        cam.allowHDR=true;cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=Ink("202b50");
        var data=cam.GetUniversalAdditionalCameraData();data.renderPostProcessing=true;data.requiresDepthTexture=true;data.requiresColorTexture=true;
        data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;data.antialiasingQuality=AntialiasingQuality.High;
        var sky=Shape("October night sky",PrimitiveType.Quad,aim-backward*41,new Vector3(144,96,1),Effect("October sky","Hollow/October sky"));
        sky.transform.rotation=cam.transform.rotation;
        sky.transform.SetParent(cam.transform,true);
        PlaceClouds(cam,sky);
        var mist=Shape("Ground mist - moonlit hollow",PrimitiveType.Cube,new Vector3(0,4.2f,0),new Vector3(25,13,22),
            Effect("Low drifting mist","Hollow/Low drifting mist"));
        mist.AddComponent<GroundMistFollow>().orbitCamera=orbitCamera;
        var shadow=Shape("Soft shadow below the clearing",PrimitiveType.Quad,new Vector3(0,-1.13f,0),new Vector3(35,32,1),
            Effect("Earth shadow","Hollow/Earth shadow"));
        shadow.transform.rotation=Quaternion.Euler(90,0,0);
        RenderSettings.skybox=null;RenderSettings.fog=true;RenderSettings.fogMode=FogMode.Linear;
        RenderSettings.fogColor=Ink("414b70");RenderSettings.fogStartDistance=31;RenderSettings.fogEndDistance=59;
        RenderSettings.ambientMode=AmbientMode.Trilight;RenderSettings.ambientSkyColor=Ink("707cab");
        RenderSettings.ambientEquatorColor=Ink("5c526e");RenderSettings.ambientGroundColor=Ink("46394d");
        RenderSettings.ambientIntensity=1;RenderSettings.reflectionIntensity=.16f;
        var moon=Lamp("Moonlight - cool rim",LightType.Directional,new Vector3(6,12,-5),Ink("aec1ff"),.96f);
        moon.transform.rotation=Quaternion.LookRotation(new Vector3(-.29f,-.87f,.42f));
        moon.shadows=LightShadows.Soft;moon.shadowStrength=.65f;moon.shadowBias=.055f;RenderSettings.sun=moon;
        Lamp("Amber through the dormer",LightType.Point,new Vector3(-2.77f,3.77f,-.13f),Ink("ff9148"),1.9f,2.7f);
        Lamp("Porch lantern - foxfire",LightType.Point,new Vector3(-.46f,1.62f,-3.18f),Ink("a5ffae"),2.1f,2.4f);
        Lamp("Pumpkin light by the fence",LightType.Point,new Vector3(-4.81f,.42f,-3.60f),Ink("ff973a"),.50f,1.37f);
        Lamp("Pumpkin light by the path",LightType.Point,new Vector3(3.66f,.43f,-5.12f),Ink("ff9a42"),.72f,1.53f);
        Lamp("Cool light through the birches",LightType.Point,new Vector3(-6.35f,2.24f,.7f),Ink("90b7fa"),2.3f,4.7f);
        Lamp("Last light in the copper firs",LightType.Point,new Vector3(3.8f,2.20f,3.95f),Ink("ff9a76"),4.6f,5.5f);
        var profile=Asset(Art+"Atmosphere/October light.asset",ScriptableObject.CreateInstance<VolumeProfile>);
        PlacePixelAtmosphere();
        if (!profile.TryGet<Bloom>(out var bloom)) {bloom=profile.Add<Bloom>();AssetDatabase.AddObjectToAsset(bloom,profile);}
        bloom.threshold.Override(.86f);bloom.intensity.Override(.42f);bloom.scatter.Override(.72f);
        if (!profile.TryGet<DepthOfField>(out var dof)) {dof=profile.Add<DepthOfField>();AssetDatabase.AddObjectToAsset(dof,profile);}
        dof.mode.Override(DepthOfFieldMode.Off);EditorUtility.SetDirty(dof);
        EditorUtility.SetDirty(bloom);EditorUtility.SetDirty(profile);
        var volume=new GameObject("October bloom").AddComponent<Volume>();volume.isGlobal=true;volume.sharedProfile=profile;
        // A previous scene with unsaved user edits stays loaded, with its contents intact.
        if(previous.IsValid() && previous.isLoaded && !previous.isDirty)EditorSceneManager.CloseScene(previous,true);
        AssetDatabase.SaveAssets();
        if(!EditorSceneManager.SaveScene(scene,SceneFile))throw new IOException("Scene save failed");
        if(SceneView.lastActiveSceneView) SceneView.lastActiveSceneView.LookAt(aim,cam.transform.rotation,12,true,true);
        return scene.path+" | meshes "+model.GetComponentsInChildren<MeshRenderer>().Length+" | grass roots "+UnityEngine.Object.FindAnyObjectByType<GrassLayer>().TotalCount;
    }
    public static string Photograph()
    {
        var cam=Camera.main;
        var prev=cam.targetTexture;var active=RenderTexture.active;
        var target=new RenderTexture(1400,1050,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
        var output=new RenderTexture(1400,1050,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var tex=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        try {
            cam.targetTexture=target;cam.Render();Graphics.Blit(target,output);RenderTexture.active=output;
            tex.ReadPixels(new Rect(0,0,target.width,target.height),0,0);tex.Apply();
            string file=Path.GetFullPath("ArtSource/Hollow/The Hollow.png");
            File.WriteAllBytes(file,tex.EncodeToPNG());return file;
        }
        finally {cam.targetTexture=prev;RenderTexture.active=active;UnityEngine.Object.DestroyImmediate(tex);target.Release();output.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(output);}
    }
}
