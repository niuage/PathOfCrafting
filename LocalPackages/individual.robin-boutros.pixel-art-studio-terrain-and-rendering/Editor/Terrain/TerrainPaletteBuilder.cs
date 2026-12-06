using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    public static class TerrainPaletteBuilder
    {
        public const string PaletteFolder="Assets/TerrainAuthoring/Presets";
        public const string GrassSpriteGuid="08160b54db92741f3ae8920a739d5785";
        static bool building;
        [Serializable] sealed class BuildInputs {public int version=2,resolution;public string defaultSprite;public SlotInputs[] slots;}
        [Serializable] sealed class SlotInputs {public string name,texture,sprite;public Color tint;public float scale;public bool grass;}
        static string TextureStamp(Texture texture)=>texture?GlobalObjectId.GetGlobalObjectIdSlow(texture)+"|"+texture.imageContentsHash:"";
        static string InputHash(TerrainPalette palette)
        {
            var input=new BuildInputs{resolution=palette.resolution,defaultSprite=TextureStamp(palette.defaultGrassSprite),slots=palette.slots.Select(slot=>new SlotInputs{name=slot.name,texture=TextureStamp(slot.texture),sprite=TextureStamp(slot.grassSprite),tint=slot.tint,scale=slot.scale,grass=slot.grass}).ToArray()};
            return Hash128.Compute(JsonUtility.ToJson(input)).ToString();
        }
        public static Texture2D ReadTexture(Texture texture,int size,int height=0)
        {
            if(height==0)height=size;
            if(!texture)throw new ArgumentNullException(nameof(texture),"A source texture is required.");
            var rt=RenderTexture.GetTemporary(size,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            var previous=RenderTexture.active;var oldFilter=texture.filterMode;
            var result=new Texture2D(size,height,TextureFormat.RGBA32,false,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Repeat};
            try {texture.filterMode=FilterMode.Point;Graphics.Blit(texture,rt);RenderTexture.active=rt;result.ReadPixels(new Rect(0,0,size,height),0,0);result.Apply();return result;}
            catch {UnityEngine.Object.DestroyImmediate(result);throw;}
            finally {texture.filterMode=oldFilter;RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);}
        }
        public static void Build(TerrainPalette p)
        {
            if(!p||building)return;building=true;
            try
            {
                if(p.slots==null || p.slots.Length!=15) throw new InvalidOperationException("A terrain palette requires exactly 15 editable slots.");
                var grassSprite=ResolveDefaultGrassSprite(p);
                int size=Mathf.Clamp(Mathf.NextPowerOfTwo(p.resolution),32,1024);
                p.albedoArray=Array(p,p.albedoArray,"Terrain texture array",size,16);
                for(int i=0;i<16;i++)
                {
                    var colors=new Color[size*size];
                    if(i<15)
                    {
                        var slot=p.slots[i];Texture2D read=null;
                        try
                        {
                            if(slot.texture)read=ReadTexture(slot.texture,size);
                            if(read)
                            {
                                colors=read.GetPixels();
                                // Godot terrain UV2 starts at the source image's top row.
                                // Unity imported textures/ReadPixels expose bottom-first rows.
                                // Keep grass sprites in their own Unity billboard convention.
                                for(int y=0;y<size/2;y++)for(int x=0;x<size;x++)
                                {int a=y*size+x,b=(size-1-y)*size+x;var pixel=colors[a];colors[a]=colors[b];colors[b]=pixel;}
                            }
                            else System.Array.Fill(colors,Color.white);
                        }
                        finally {if(read)UnityEngine.Object.DestroyImmediate(read);}
                    }
                    p.albedoArray.SetPixels(colors,i);
                }
                p.albedoArray.Apply(false,false);
                var shader=Shader.Find("Terrain Authoring/Terrain");
                if(!shader)throw new InvalidOperationException("Terrain shader unavailable.");
                if(!p.terrainMaterial){p.terrainMaterial=new Material(shader){name=p.name+" Terrain"};AssetDatabase.AddObjectToAsset(p.terrainMaterial,p);}
                p.terrainMaterial.SetTexture("_TerrainTextures",p.albedoArray);
                for(int group=0;group<4;group++){var v=Vector4.one;for(int j=0;j<4;j++){int i=group*4+j;if(i<15)v[j]=Mathf.Max(.01f,p.slots[i].scale);}p.terrainMaterial.SetVector("_Scales"+group,v);}
                string inputHash=InputHash(p);if(inputHash!=p.buildInputHash)p.revision++;p.buildInputHash=inputHash;
                p.grassColorImages=new TerrainTextureReadback[15];
                for(int i=0;i<15;i++)if(p.slots[i].texture)
                {
                    var source=p.slots[i].texture;var read=ReadTexture(source,source.width,source.height);
                    try
                    {
                        var pixels=read.GetPixels();var raw=new byte[pixels.Length*4];
                        for(int y=0;y<read.height;y++)for(int x=0;x<read.width;x++){Color32 color=pixels[(read.height-1-y)*read.width+x];int start=(y*read.width+x)*4;raw[start]=color.r;raw[start+1]=color.g;raw[start+2]=color.b;raw[start+3]=color.a;}
                        p.grassColorImages[i]=new TerrainTextureReadback{width=read.width,height=read.height,srgbPixels=raw};
                    }
                    finally{UnityEngine.Object.DestroyImmediate(read);}
                }
                BuildGrass(p,size,grassSprite);
                EditorUtility.SetDirty(p);EditorUtility.SetDirty(p.albedoArray);EditorUtility.SetDirty(p.terrainMaterial);AssetDatabase.SaveAssetIfDirty(p);
                foreach(var t in TerrainPersistence.All().Where(t=>t.palette==p))TerrainPersistence.Queue(t);
                SceneView.RepaintAll();
            }
            finally{building=false;}
        }
        static Texture2DArray Array(TerrainPalette owner,Texture2DArray existing,string name,int size,int layers)
        {
            if(existing && existing.width==size && existing.depth==layers)return existing;
            var a=new Texture2DArray(size,size,layers,TextureFormat.RGBA32,false,false){name=name,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Repeat};AssetDatabase.AddObjectToAsset(a,owner);
            if(existing)UnityEngine.Object.DestroyImmediate(existing,true);return a;
        }
        static Texture2D ResolveDefaultGrassSprite(TerrainPalette p)
        {
            if(!p.defaultGrassSprite)
            {
                p.defaultGrassSprite=AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(GrassSpriteGuid));
            }
            if(!p.defaultGrassSprite && p.slots.Any(slot=>slot.grass&&!slot.grassSprite))
                throw new InvalidOperationException("Assign a Default Grass Sprite or a sprite override for each enabled grass slot before rebuilding.");
            return p.defaultGrassSprite;
        }
        static void BuildGrass(TerrainPalette p,int size,Texture2D fallback)
        {
            var shader=Shader.Find("Terrain Authoring/Grass");if(!shader)return;
            p.grassArray=Array(p,p.grassArray,"Grass sprite array",size,15);
            for(int i=0;i<15;i++)
            {
                var read=ReadTexture(p.slots[i].grassSprite?p.slots[i].grassSprite:fallback?fallback:Texture2D.whiteTexture,size);
                p.grassArray.SetPixels(read.GetPixels(),i);UnityEngine.Object.DestroyImmediate(read);
            }
            p.grassArray.Apply(false,false);
            if(!p.grassMaterial){p.grassMaterial=new Material(shader){name=p.name+" Grass",enableInstancing=true};AssetDatabase.AddObjectToAsset(p.grassMaterial,p);}
            p.grassMaterial.SetTexture("_GrassTextures",p.grassArray);p.grassMaterial.enableInstancing=true;
            EditorUtility.SetDirty(p.grassArray);EditorUtility.SetDirty(p.grassMaterial);
        }
        [MenuItem("Tools/Terrain Authoring/Create Example Palettes")]
        public static void EnsureDefaults()
        {
            if(!Directory.Exists(PaletteFolder)){Directory.CreateDirectory(PaletteFolder);AssetDatabase.Refresh();}
            CreateDefault("Flat Toon",false);CreateDefault("Biomes - Icey",true);
            CreatePaint("No Grass",0,0,GrassRule.Disabled);CreatePaint("Full Void",15,15,GrassRule.Disabled);
        }
        public static TerrainPalette DefaultPalette()
        {
            EnsureDefaults();return AssetDatabase.LoadAssetAtPath<TerrainPalette>(PaletteFolder+"/Flat Toon.asset");
        }
        static void CreateDefault(string name,bool icy)
        {
            string path=PaletteFolder+"/"+name+".asset";if(AssetDatabase.LoadAssetAtPath<TerrainPalette>(path))return;
            var p=ScriptableObject.CreateInstance<TerrainPalette>();p.name=name;AssetDatabase.CreateAsset(p,path);
            var source=TerrainPaletteRecipes.Read().palettes.First(value=>value.name==name);
            if(icy)p.quickPaints.Add(CreatePaint("Full Snow",5,5,GrassRule.Forced));
            TerrainPaletteRecipes.Configure(p,source);
        }

        static TerrainQuickPaint CreatePaint(string name,int ground,int wall,GrassRule grass)
        {
            string path=PaletteFolder+"/"+name+".asset";var p=AssetDatabase.LoadAssetAtPath<TerrainQuickPaint>(path);if(p)return p;
            p=ScriptableObject.CreateInstance<TerrainQuickPaint>();p.name=name;p.ground=ground;p.wall=wall;p.grass=grass;p.globalPreset=name=="No Grass"||name=="Full Void";AssetDatabase.CreateAsset(p,path);return p;
        }
    }
    [CustomEditor(typeof(TerrainPalette))]
    public sealed class TerrainPaletteEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if(DrawDefaultInspector()){TerrainPaletteUndo.Track((TerrainPalette)target);TerrainPaletteBuilder.Build((TerrainPalette)target);}
            var palette=(TerrainPalette)target;
            int size=Mathf.Clamp(Mathf.NextPowerOfTwo(palette.resolution),32,1024);
            EditorGUILayout.HelpBox("Texture scale is the number of repeats across one terrain chunk. Increase scale for smaller tiles. Palette edits update inherited terrain settings; terrain overrides stay independent.",MessageType.Info);
            var reduced=palette.slots.Where(slot=>slot.texture&&Mathf.Max(slot.texture.width,slot.texture.height)>size*4).ToArray();
            if(reduced.Length>0)
                EditorGUILayout.HelpBox("Texture detail is reduced: "+string.Join(", ",reduced.Select(slot=>slot.name+" ("+slot.texture.width+" × "+slot.texture.height+")"))+" is baked at "+size+" × "+size+". Increase Resolution to retain source detail; increase Scale to reduce tile size.",MessageType.Warning);
            if(GUILayout.Button("Rebuild Palette Textures and Materials"))TerrainPaletteBuilder.Build((TerrainPalette)target);
            if(GUILayout.Button("Duplicate Palette"))
            {
                string path=EditorUtility.SaveFilePanelInProject("Duplicate Palette",target.name+" Copy","asset","Choose palette destination.");
                if(!string.IsNullOrEmpty(path)){AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(target),path);Selection.activeObject=AssetDatabase.LoadMainAssetAtPath(path);}
            }
            if(GUILayout.Button("Export Portable Palette Package"))
            {
                string path=EditorUtility.SaveFilePanel("Export Palette","",target.name,"unitypackage");
                if(!string.IsNullOrEmpty(path))
                {
                    TerrainPaletteBuilder.Build((TerrainPalette)target);
                    AssetDatabase.ExportPackage(AssetDatabase.GetAssetPath(target),path,ExportPackageOptions.IncludeDependencies);
                }
            }
        }
    }
    public sealed class TerrainPaletteImports : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported,string[] deleted,string[] moved,string[] old)
        {
            if(!imported.Any(p=>p.EndsWith(".png")||p.EndsWith(".jpg")||p.EndsWith(".tga")))return;
            EditorApplication.delayCall+=()=>
            {
                foreach(var guid in AssetDatabase.FindAssets("t:TerrainPalette"))
                {
                    var p=AssetDatabase.LoadAssetAtPath<TerrainPalette>(AssetDatabase.GUIDToAssetPath(guid));
                    if(imported.Contains(AssetDatabase.GetAssetPath(p.defaultGrassSprite)) || p.slots.Any(s=>imported.Contains(AssetDatabase.GetAssetPath(s.texture))||imported.Contains(AssetDatabase.GetAssetPath(s.grassSprite))))TerrainPaletteBuilder.Build(p);
                }
            };
        }
    }
}
