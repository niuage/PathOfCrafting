using System;
using System.IO;
using System.Linq;
using TerrainAuthoring;
using TerrainAuthoring.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
namespace PixelDemo
{
    [InitializeOnLoad]
    public static class TerrainDemoSetup
    {
        public static readonly string Root=TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainDemos";
        public static readonly string TerrainScene=Root+"/TerrainShowcase.unity", PaletteScene=Root+"/PaletteShowcase.unity";
        static TerrainDemoSetup(){EditorApplication.update+=Poll;}
        static void Poll()
        {
            const string request="Temp/TerrainDemos.request";if(!File.Exists(request)||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
            File.Delete(request);try{Build(false);File.WriteAllText("Temp/TerrainDemos.txt","PASS: scenes generated; Play Mode stopped: "+!EditorApplication.isPlaying);}catch(Exception e){File.WriteAllText("Temp/TerrainDemos.txt","FAIL "+e);Debug.LogException(e);}
        }
        [MenuItem("Tools/Terrain Authoring/Create Demo Scenes")]
        public static void BuildMenu()=>Build(true);
        public static void Build(bool interactive)
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode first.");
            if(File.Exists(TerrainScene)||File.Exists(PaletteScene))
            {
                if(!interactive)throw new InvalidOperationException("Demo scenes exist; use the menu to explicitly regenerate.");
                if(!EditorUtility.DisplayDialog("Regenerate terrain demos?","This replaces the two terrain demo scenes. Save customized copies first.","Regenerate","Cancel"))return;
            }
            Directory.CreateDirectory(Root);AssetDatabase.Refresh();TerrainPaletteBuilder.EnsureDefaults();
            var original=SceneManager.GetActiveScene();
            foreach(bool palettes in new[]{false,true})
            {
                var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
                try
                {
                    var flat=AssetDatabase.LoadAssetAtPath<TerrainPalette>(TerrainPaletteBuilder.PaletteFolder+"/Flat Toon.asset");
                    var icy=AssetDatabase.LoadAssetAtPath<TerrainPalette>(TerrainPaletteBuilder.PaletteFolder+"/Biomes - Icey.asset");
                    MeshTerrain[] terrains;
                    if(palettes)
                    {
                        var left=CreateTerrain("Flat Toon",flat,1);left.transform.position=new Vector3(-19,0,-8);
                        var right=CreateTerrain("Biomes - Icey",icy,1);right.transform.position=new Vector3(3,0,-8);
                        terrains=new[]{left,right};
                    }
                    else
                    {
                        var terrain=CreateTerrain("Editable Terraced Valley",flat,2);terrains=new[]{terrain};
                        var water=new GameObject("Water plane",typeof(MeshFilter),typeof(MeshRenderer));
                        var mesh=new Mesh {name="Valley water"};mesh.vertices=new[]{new Vector3(-17,-1.1f,-17),new Vector3(-17,-1.1f,17),new Vector3(17,-1.1f,-17),new Vector3(17,-1.1f,17)};mesh.triangles=new[]{0,1,2,2,1,3};mesh.RecalculateNormals();
                        var old=AssetDatabase.LoadAssetAtPath<Mesh>(Root+"/Water.asset");if(old){EditorUtility.CopySerialized(mesh,old);UnityEngine.Object.DestroyImmediate(mesh);mesh=old;}else AssetDatabase.CreateAsset(mesh,Root+"/Water.asset");water.GetComponent<MeshFilter>().sharedMesh=mesh;
                        var material=AssetDatabase.LoadAssetAtPath<Material>(Root+"/Water.mat");if(!material){material=new Material(Shader.Find("Custom/ToonLit"));material.SetColor("_BaseColor",new Color(.12f,.38f,.48f));AssetDatabase.CreateAsset(material,Root+"/Water.mat");}water.GetComponent<MeshRenderer>().sharedMaterial=material;
                    }
                    SetupCameraAndLight(terrains,palettes);
                    EditorSceneManager.SaveScene(scene,palettes?PaletteScene:TerrainScene);
                }
                finally{EditorSceneManager.CloseScene(scene,true);}
            }
            SceneManager.SetActiveScene(original);AssetDatabase.SaveAssets();
            Debug.Log("Terrain authoring demos created without changing existing scenes.");
        }
        static MeshTerrain CreateTerrain(string name,TerrainPalette palette,int across)
        {
            var t=new GameObject(name).AddComponent<MeshTerrain>();
            PopulateTerrain(t,palette,across);return t;
        }
        // Terrain-only recipe: callers preserve the surrounding scene and presentation.
        public static void PopulateTerrain(MeshTerrain t,TerrainPalette palette,int across)
        {
            t.samplesX=t.samplesZ=17;t.cellSize=Vector2.one;t.palette=palette;t.defaultShape=TerrainShape.Polyhedron;t.grassSize=new Vector2(.45f,.65f);
            for(int z=0;z<across;z++)for(int x=0;x<across;x++)t.AddChunk(new Vector2Int(across==1?0:x-1,across==1?0:z-1));
            foreach(var c in t.chunks)for(int z=0;z<t.samplesZ;z++)for(int x=0;x<t.samplesX;x++)
            {
                int gx=c.coordinate.x*16+x,gz=c.coordinate.y*16+z;float px=across==1?gx-8:gx,pz=across==1?gz-8:gz;
                float radius=Mathf.Sqrt(px*px+pz*pz);float hill=across==1?Mathf.Max(0,4-radius*.55f):Mathf.Max(0,5-radius*.35f);
                float height=Mathf.Floor(hill/.9f)*.9f;
                bool path=Mathf.Abs(px+Mathf.Sin(pz*.35f)*2)<(across==1?.7f:1.3f);
                if(across>1 && (path||radius>15))height=-1.5f;
                int slot=height>2.5f?1:0;if(across==1&&palette.name.Contains("Icey"))slot=height>2.5f?5:height<.1f?4:0;
                t.SetSample(gx,gz,height,slot,across==1&&palette.name.Contains("Icey")?4:5,path?GrassRule.Disabled:GrassRule.Automatic);
            }
            if(across>1)
            {
                var pattern=new System.Collections.Generic.Dictionary<Vector2Int,float>();
                for(int x=-4;x<=4;x++)for(int z=-3;z<=-1;z++)pattern[new Vector2Int(x,z)]=1;
                TerrainBrush.Bridge(t,pattern,new Vector3(-4,1.8f,-2),new Vector3(4,1.8f,-2),new TerrainBrushSettings());
            }
            TerrainPersistence.Reconcile(t);
        }
        static void SetupCameraAndLight(MeshTerrain[] terrains,bool palettes)
        {
            RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(.25f,.3f,.38f);
            var sun=new GameObject("Sun",typeof(Light)).GetComponent<Light>();sun.type=LightType.Directional;sun.intensity=1.1f;sun.color=new Color(1,.94f,.82f);sun.shadows=LightShadows.Soft;sun.transform.rotation=Quaternion.Euler(50,-35,0);RenderSettings.sun=sun;
            var cloud=new GameObject("Cloud shadows").AddComponent<CloudShadowManager>();cloud.directionalLight=sun;cloud.cloudScale=35;cloud.cloudShadowMin=.72f;cloud.ambientColor=new Color(.22f,.27f,.34f);cloud.cloudNoise=AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Runtime/Rendering/Textures/CloudNoise_v5.png");
            var focus=new GameObject("Camera focus");focus.transform.position=palettes?new Vector3(0,1,0):new Vector3(0,1,0);var controls=focus.AddComponent<TerrainDemoControls>();controls.home=focus.transform.position;controls.terrains=terrains;controls.title=palettes?"TERRAIN PALETTES / FLAT TOON + ICEY":"TERRAIN / TERRACED VALLEY";
            var pivot=new GameObject("Camera Pivot");pivot.transform.position=focus.transform.position;pivot.transform.rotation=Quaternion.Euler(35,45,0);
            var camera=new GameObject("Main Camera",typeof(Camera),typeof(AudioListener)).GetComponent<Camera>();camera.tag="MainCamera";camera.transform.SetParent(pivot.transform,false);camera.transform.localPosition=new Vector3(0,0,-75);camera.orthographic=true;camera.orthographicSize=palettes?21:19;camera.nearClipPlane=.1f;camera.farClipPlane=160;camera.backgroundColor=new Color(.105f,.15f,.19f);camera.clearFlags=CameraClearFlags.SolidColor;camera.allowMSAA=false;camera.GetUniversalAdditionalCameraData().SetRenderer(0);
            var controller=pivot.AddComponent<IsometricCameraController>();controller.fixedRotation=new Vector3(35,45,0);controller.target=focus.transform;controller.defaultZoom=camera.orthographicSize;controller.maxZoom=60;controller.minZoom=5;
            var renderer=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/RenderSettings/PC_Renderer.asset");controller.pixelRendererFeature=renderer.rendererFeatures.OfType<PixelRendererFeature>().FirstOrDefault();
        }
        [MenuItem("Tools/Terrain Authoring/Open Terrain Showcase")]
        public static void OpenTerrain()
        {
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            EditorSceneManager.OpenScene(TerrainScene);var t=UnityEngine.Object.FindFirstObjectByType<MeshTerrain>();
            Selection.activeGameObject=t.gameObject;TerrainWindow.Open(t);
            if(SceneView.lastActiveSceneView)SceneView.lastActiveSceneView.LookAt(new Vector3(0,1,0),Quaternion.Euler(35,45,0),24);
        }
        [MenuItem("Tools/Terrain Authoring/Open Palette Showcase")]
        public static void OpenPalettes(){if(EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())EditorSceneManager.OpenScene(PaletteScene);}
    }
}
