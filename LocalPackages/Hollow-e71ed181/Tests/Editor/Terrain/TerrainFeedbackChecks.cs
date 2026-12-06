using System;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
namespace TerrainAuthoring.Editor
{
    internal static class TerrainFeedbackChecks
    {
        public static void Run()
        {
            var previousSettings=JsonUtility.ToJson(TerrainSceneTool.Settings);var previousTerrain=TerrainSceneTool.Current;var previousAction=TerrainSceneTool.Action;
            var terrain=new GameObject("Wall feedback fixture").AddComponent<MeshTerrain>();TerrainWindow window=null;
            try
            {
                terrain.samplesX=terrain.samplesZ=3;terrain.cellSize=Vector2.one;terrain.grassEnabled=false;terrain.AddChunk(Vector2Int.zero);terrain.CreateWorkingCache("Feedback fixture");
                var mesh=new Mesh();mesh.vertices=new[]{Vector3.zero,new Vector3(0,2,0),new Vector3(0,0,2)};mesh.triangles=new[]{0,1,2};mesh.RecalculateBounds();terrain.Cache.chunks.Add(new TerrainCachedChunk{coordinate=Vector2Int.zero,mesh=mesh,ownsMesh=true});
                terrain.transform.SetPositionAndRotation(new Vector3(7,-3,2),Quaternion.Euler(20,50,10));terrain.transform.localScale=Vector3.one*2;
                var ray=new Ray(terrain.transform.TransformPoint(new Vector3(3,.5f,.5f)),terrain.transform.TransformDirection(Vector3.left));TerrainValidation.Require(TerrainSurfacePicker.RaycastSurface(terrain,ray,out var hit)&&Vector3.Distance(hit.point,new Vector3(0,.5f,.5f))<.0001f&&Vector3.Distance(hit.normal,Vector3.right)<.0001f,"Collider-independent wall point and geometric normal");
                TerrainValidation.Require(Vector3.Distance(TerrainBrushPreview.WorldNormal(terrain,hit.normal),terrain.transform.right)<.0001f,"Debug normals are in world space under rotation/scale");
                TerrainValidation.Require(TerrainBrushPreview.Describe(terrain,hit).Contains(terrain.transform.TransformPoint(hit.point).ToString("F3")),"Debug position is world-space physical point");
                var normals=new[]{Vector3.up,Vector3.forward,Vector3.left,Vector3.one.normalized};var tangents=new[]{Vector3.forward,Vector3.right,Vector3.forward,new Vector3(.70710677f,0,-.70710677f)};var bitangents=new[]{Vector3.right,Vector3.up,Vector3.up,new Vector3(-.4082483f,.8164966f,-.4082483f)};
                for(int i=0;i<normals.Length;i++){TerrainBrushPreview.Basis(normals[i],out var a,out var b);TerrainValidation.Require(Vector3.Distance(a,tangents[i])<.0001f&&Vector3.Distance(b,bitangents[i])<.0001f,"Original native wall preview basis "+i);}
                TerrainValidation.Require(Mathf.Abs(TerrainBrush.HeightPreview(0,1,10,0,false)-9.99f)<.0001f,"Corrected preview equals native committed hard-edge height");
                terrain.palette=AssetDatabase.LoadAssetAtPath<TerrainPalette>(TerrainPaletteBuilder.PaletteFolder+"/Biomes - Icey.asset");TerrainSceneTool.Settings.mode=TerrainBrushMode.Smooth;TerrainSceneTool.Settings.strength=.2f;TerrainSceneTool.Settings.level=7;
                window=ScriptableObject.CreateInstance<TerrainWindow>();window.ShowUtility();window.SetTerrain(terrain);window.CreateGUI();var root=window.rootVisualElement;
                var strength=root.Q<Slider>("brush-strength");TerrainValidation.Require(strength!=null&&Mathf.Abs(strength.value-.2f)<.0001f,"Strength UI displays backend strength independently of Level height");strength.value=.25f;TerrainValidation.Require(Mathf.Abs(TerrainSceneTool.Settings.strength-.25f)<.0001f,"Strength UI edits actual backend value");
                var field=root.Q<ObjectField>("quick-paint");var buttons=root.Q("quick-paint-card").Query<Button>().ToList();TerrainValidation.Require(buttons.Any(b=>b.text=="No Grass")&&buttons.Any(b=>b.text=="Full Void")&&buttons.Any(b=>b.text=="Full Snow"),"Global and palette Quick Paints discovered together");
                var selected=AssetDatabase.LoadAssetAtPath<TerrainQuickPaint>(TerrainPaletteBuilder.PaletteFolder+"/No Grass.asset");field.value=selected;TerrainValidation.Require(TerrainSceneTool.Settings.quickPaint==selected&&buttons.Single(b=>b.text=="No Grass").ClassListContains("selected"),"Quick Paint selected state reflects field changes");field.value=null;TerrainValidation.Require(root.Q<Button>("clear-quick-paint").ClassListContains("selected"),"Clear Quick Paint has explicit active state");
                TerrainValidation.Require(window.minSize.x<=320&&root.Q<ScrollView>("authoring-scroll")!=null,"Narrow layout retains scrollable settings");
            }
            finally{try{if(window)window.Close();}finally{UnityEngine.Object.DestroyImmediate(terrain.gameObject);JsonUtility.FromJsonOverwrite(previousSettings,TerrainSceneTool.Settings);TerrainSceneTool.Current=previousTerrain;TerrainSceneTool.SetAction(previousAction);}}
        }
    }
}
