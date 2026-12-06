using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    public static class TerrainExporter
    {
        static string F(float n)=>n.ToString("R",CultureInfo.InvariantCulture);
        static string Quote(string s)=>"\""+s.Replace("\\","\\\\").Replace("\"","\\\"").Replace("\n","\\n")+"\"";
        public static void ExportGlb(MeshTerrain t,string path,int resolution=32,bool progress=true)
        {
            if(!t || t.chunks.Count==0)throw new InvalidOperationException("Create terrain chunks before exporting.");
            if(!t.SupportedTransform)throw new InvalidOperationException("Export requires positive uniform terrain scale.");
            TerrainScatterIntegration.RequireCurrent(t,"Export");
            if(HasWater(t))Debug.Log("GLB export contains terrain only. Use Unity prefab export to include water, animated materials and planar reflections.",t);
            if(HasScatter(t))Debug.Log("GLB export contains terrain only. Use Unity prefab export to include scattered and detached props.",t);
            TerrainPersistence.Reconcile(t);
            var views=new List<string>();var accessors=new List<string>();var meshes=new List<string>();var materials=new List<string>();var textures=new List<string>();var images=new List<string>();
            using(var binary=new MemoryStream())using(var writer=new BinaryWriter(binary))
            {
                int Buffer(Action action,int target=0)
                {
                    while(binary.Position%4!=0)writer.Write((byte)0);long start=binary.Position;action();int view=views.Count;
                    views.Add("{\"buffer\":0,\"byteOffset\":"+start+",\"byteLength\":"+(binary.Position-start)+(target==0?"":",\"target\":"+target)+"}");return view;
                }
                int Accessor(int view,int count,string type,int component=5126,string extra="")
                {int index=accessors.Count;accessors.Add("{\"bufferView\":"+view+",\"componentType\":"+component+",\"count\":"+count+",\"type\":"+Quote(type)+extra+"}");return index;}
                foreach(var c in t.Cache.chunks)
                {
                    if(t.Find(c.coordinate)==null||!c.mesh||c.mesh.subMeshCount==0||c.mesh.GetIndexCount(0)==0)continue;
                    using(var baked=TerrainAtlasBaker.Bake(t,c,resolution,progress))
                    {
                        var mesh=baked.mesh;var p=mesh.vertices;var n=mesh.normals;var uv=mesh.uv;var tris=mesh.triangles;
                        Vector3 offset=new Vector3(c.coordinate.x*t.Stride.x*t.cellSize.x,0,c.coordinate.y*t.Stride.y*t.cellSize.y),min=Vector3.positiveInfinity,max=Vector3.negativeInfinity;
                        int pv=Buffer(()=>{foreach(var v in p){var q=v+offset;q.x=-q.x;min=Vector3.Min(min,q);max=Vector3.Max(max,q);writer.Write(q.x);writer.Write(q.y);writer.Write(q.z);}},34962);
                        string Bounds(Vector3 v)=>"["+F(v.x)+","+F(v.y)+","+F(v.z)+"]";
                        int pa=Accessor(pv,p.Length,"VEC3",5126,",\"min\":"+Bounds(min)+",\"max\":"+Bounds(max));
                        int na=Accessor(Buffer(()=>{foreach(var v in n){writer.Write(-v.x);writer.Write(v.y);writer.Write(v.z);}},34962),n.Length,"VEC3");
                        int ua=Accessor(Buffer(()=>{foreach(var v in uv){writer.Write(v.x);writer.Write(1-v.y);}},34962),uv.Length,"VEC2");
                        int ia=Accessor(Buffer(()=>{for(int i=0;i<tris.Length;i+=3){writer.Write((uint)tris[i]);writer.Write((uint)tris[i+2]);writer.Write((uint)tris[i+1]);}},34963),tris.Length,"SCALAR",5125);
                        byte[] png=baked.texture.EncodeToPNG();int imageView=Buffer(()=>writer.Write(png));int index=meshes.Count;
                        images.Add("{\"bufferView\":"+imageView+",\"mimeType\":\"image/png\"}");textures.Add("{\"sampler\":0,\"source\":"+index+"}");
                        materials.Add("{\"name\":\"Terrain surface\",\"alphaMode\":\"MASK\",\"alphaCutoff\":0.5,\"doubleSided\":false,\"pbrMetallicRoughness\":{\"metallicFactor\":0,\"roughnessFactor\":1,\"baseColorTexture\":{\"index\":"+index+"}}}");
                        meshes.Add("{\"primitives\":[{\"attributes\":{\"POSITION\":"+pa+",\"NORMAL\":"+na+",\"TEXCOORD_0\":"+ua+"},\"indices\":"+ia+",\"material\":"+index+"}]}");
                    }
                }
                var children=new List<string>();var nodes=new List<string>();
                for(int i=0;i<meshes.Count;i++){children.Add((i+1).ToString());nodes.Add("{\"mesh\":"+i+"}");}
                var position=t.transform.position;var rotation=t.transform.rotation;var scale=t.transform.lossyScale;
                string root="{\"name\":"+Quote(t.name)+",\"children\":["+string.Join(",",children)+"],\"translation\":["+F(-position.x)+","+F(position.y)+","+F(position.z)+"],\"rotation\":["+F(rotation.x)+","+F(-rotation.y)+","+F(-rotation.z)+","+F(rotation.w)+"],\"scale\":["+F(scale.x)+","+F(scale.y)+","+F(scale.z)+"]}";nodes.Insert(0,root);
                while(binary.Position%4!=0)writer.Write((byte)0);
                string json="{\"asset\":{\"version\":\"2.0\",\"generator\":\"Terrain Authoring\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],\"nodes\":["+string.Join(",",nodes)+"],\"meshes\":["+string.Join(",",meshes)+"],\"materials\":["+string.Join(",",materials)+"],\"textures\":["+string.Join(",",textures)+"],\"images\":["+string.Join(",",images)+"],\"samplers\":[{\"magFilter\":9728,\"minFilter\":9728,\"wrapS\":33071,\"wrapT\":33071}],\"buffers\":[{\"byteLength\":"+binary.Length+"}],\"bufferViews\":["+string.Join(",",views)+"],\"accessors\":["+string.Join(",",accessors)+"]}";
                while(Encoding.UTF8.GetByteCount(json)%4!=0)json+=" ";byte[] jsonBytes=Encoding.UTF8.GetBytes(json);
                string temporary=path+".tmp";
                using(var file=new BinaryWriter(File.Create(temporary))) {file.Write(0x46546c67u);file.Write(2u);file.Write((uint)(12+8+jsonBytes.Length+8+binary.Length));file.Write(jsonBytes.Length);file.Write(0x4e4f534au);file.Write(jsonBytes);file.Write((int)binary.Length);file.Write(0x004e4942u);file.Write(binary.ToArray());}
                File.Copy(temporary,path,true);File.Delete(temporary);
            }
        }
        public static void ExportPrefab(MeshTerrain t,string folder,int resolution=32,Material materialOverride=null)
        {
            if(!t || t.chunks.Count==0)throw new InvalidOperationException("Create terrain chunks before exporting.");
            if(!t.SupportedTransform)throw new InvalidOperationException("Export requires positive uniform terrain scale.");
            TerrainScatterIntegration.RequireCurrent(t,"Export");
            TerrainPersistence.Reconcile(t);Directory.CreateDirectory(folder);AssetDatabase.Refresh();var root=new GameObject(t.name+" Baked");root.transform.SetPositionAndRotation(t.transform.position,t.transform.rotation);root.transform.localScale=t.transform.lossyScale;
            try
            {
                foreach(var c in t.Cache.chunks)
                {
                    if(t.Find(c.coordinate)==null||!c.mesh||c.mesh.subMeshCount==0||c.mesh.GetIndexCount(0)==0)continue;
                    using(var bake=TerrainAtlasBaker.Bake(t,c,resolution))
                    {
                        string stem=folder+"/Chunk "+c.coordinate.x+" "+c.coordinate.y;
                        File.WriteAllBytes(stem+".png",bake.texture.EncodeToPNG());AssetDatabase.ImportAsset(stem+".png");
                        var importer=(TextureImporter)AssetImporter.GetAtPath(stem+".png");importer.filterMode=FilterMode.Point;importer.textureCompression=TextureImporterCompression.Uncompressed;importer.sRGBTexture=true;importer.maxTextureSize=bake.texture.width;importer.npotScale=TextureImporterNPOTScale.None;importer.mipmapEnabled=false;importer.alphaIsTransparency=true;importer.wrapMode=TextureWrapMode.Clamp;importer.SaveAndReimport();
                        var mesh=UnityEngine.Object.Instantiate(bake.mesh);mesh.hideFlags=HideFlags.None;AssetDatabase.CreateAsset(mesh,AssetDatabase.GenerateUniqueAssetPath(stem+".asset"));
                        var mat=TerrainBakedMaterial.Create(t,AssetDatabase.LoadAssetAtPath<Texture2D>(stem+".png"),materialOverride);mat.hideFlags=HideFlags.None;AssetDatabase.CreateAsset(mat,AssetDatabase.GenerateUniqueAssetPath(stem+".mat"));
                        var go=new GameObject("Chunk "+c.coordinate,typeof(MeshFilter),typeof(MeshRenderer));go.transform.SetParent(root.transform,false);go.transform.localPosition=new Vector3(c.coordinate.x*t.Stride.x*t.cellSize.x,0,c.coordinate.y*t.Stride.y*t.cellSize.y);go.GetComponent<MeshFilter>().sharedMesh=mesh;go.GetComponent<MeshRenderer>().sharedMaterial=mat;if(t.collision)go.AddComponent<MeshCollider>().sharedMesh=mesh;
                    }
                }
                ExportWater(t,root,folder);
                ExportScatter(t,root);
                PrefabUtility.SaveAsPrefabAsset(root,AssetDatabase.GenerateUniqueAssetPath(folder+"/"+t.name+" Baked.prefab"));AssetDatabase.SaveAssets();
            }
            finally {UnityEngine.Object.DestroyImmediate(root);EditorUtility.ClearProgressBar();}
        }
        public static bool HasWater(MeshTerrain terrain)
        {
            foreach(var body in WaterSurface.ActiveSurfaces)if(body&&(body.ownerTerrain==terrain||body.transform.IsChildOf(terrain.transform)))return true;
            return false;
        }
        public static bool HasScatter(MeshTerrain terrain)
        {
            var owner=terrain?terrain.GetComponent<TerrainScatterOwner>():null;
            return owner&&owner.PropsRoot&&owner.PropsRoot.IsChildOf(terrain.transform)&&owner.PropsRoot.childCount>0;
        }
        static void ExportScatter(MeshTerrain terrain,GameObject root)
        {
            var owner=terrain.GetComponent<TerrainScatterOwner>();
            if(!owner||!owner.PropsRoot||!owner.PropsRoot.IsChildOf(terrain.transform))return;
            // The Editor duplication API preserves nested prefab connections and instance overrides.
            var copy=GameObjectUtility.DuplicateGameObject(owner.PropsRoot.gameObject);
            try
            {
                copy.name=owner.PropsRoot.name;
                copy.transform.SetParent(root.transform,true);
                foreach(var marker in copy.GetComponentsInChildren<TerrainScatterInstance>(true))UnityEngine.Object.DestroyImmediate(marker);
                foreach(var region in copy.GetComponentsInChildren<TerrainScatterRegion>(true))UnityEngine.Object.DestroyImmediate(region);
                foreach(var scatterOwner in copy.GetComponentsInChildren<TerrainScatterOwner>(true))UnityEngine.Object.DestroyImmediate(scatterOwner);
            }
            catch {UnityEngine.Object.DestroyImmediate(copy);throw;}
        }
        static void ExportWater(MeshTerrain terrain,GameObject root,string folder)
        {
            var bodies=new List<WaterSurface>();
            foreach(var body in WaterSurface.ActiveSurfaces)if(body&&(body.ownerTerrain==terrain||body.transform.IsChildOf(terrain.transform)))bodies.Add(body);
            int bodyIndex=0;
            foreach(var body in bodies)
            {
                body.EnsureGeometry();
                if(!body.IsValid)throw new InvalidOperationException(body.ValidationMessage);
                if(body.surfaceRenderers.Length==0)continue;
                string stem=folder+"/Water "+bodyIndex++;
                var water=new GameObject(body.name);water.layer=body.gameObject.layer;water.transform.SetParent(root.transform,false);
                water.transform.SetPositionAndRotation(body.transform.position,Quaternion.identity);
                // Source terrain scale already belongs to the baked root. Keep a unit world scale here.
                water.transform.localScale=Vector3.one/root.transform.lossyScale.x;
                var surface=water.AddComponent<WaterSurface>();
                if(body.profile)
                {
                    var profile=UnityEngine.Object.Instantiate(body.profile);profile.name=body.profile.name;
                    AssetDatabase.CreateAsset(profile,AssetDatabase.GenerateUniqueAssetPath(stem+" Profile.asset"));surface.profile=profile;
                }
                var exported=new List<MeshRenderer>();int section=0;
                var materials=new Dictionary<Material,Material>();
                foreach(var sourceRenderer in body.surfaceRenderers)
                {
                    if(!sourceRenderer)continue;
                    var source=sourceRenderer.GetComponent<MeshFilter>().sharedMesh;if(!source)continue;
                    var mesh=UnityEngine.Object.Instantiate(source);mesh.name=body.name+" surface";mesh.hideFlags=HideFlags.None;
                    var matrix=water.transform.worldToLocalMatrix*sourceRenderer.transform.localToWorldMatrix;
                    var vertices=mesh.vertices;for(int i=0;i<vertices.Length;i++)vertices[i]=matrix.MultiplyPoint3x4(vertices[i]);mesh.vertices=vertices;
                    var normals=mesh.normals;var normalMatrix=matrix.inverse.transpose;
                    for(int i=0;i<normals.Length;i++)normals[i]=normalMatrix.MultiplyVector(normals[i]).normalized;
                    mesh.normals=normals;mesh.RecalculateBounds();
                    AssetDatabase.CreateAsset(mesh,AssetDatabase.GenerateUniqueAssetPath(stem+" Section "+(section++)+".asset"));
                    var go=new GameObject("Water section "+exported.Count,typeof(MeshFilter),typeof(MeshRenderer));go.transform.SetParent(water.transform,false);
                    go.layer=sourceRenderer.gameObject.layer;
                    go.GetComponent<MeshFilter>().sharedMesh=mesh;var renderer=go.GetComponent<MeshRenderer>();
                    var sourceMaterial=sourceRenderer.sharedMaterial;
                    if(sourceMaterial)
                    {
                        if(!materials.TryGetValue(sourceMaterial,out var material))
                        {
                            material=UnityEngine.Object.Instantiate(sourceMaterial);material.hideFlags=HideFlags.None;
                            AssetDatabase.CreateAsset(material,AssetDatabase.GenerateUniqueAssetPath(stem+" Surface.mat"));materials.Add(sourceMaterial,material);
                        }
                        renderer.sharedMaterial=material;
                    }
                    renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;exported.Add(renderer);
                }
                surface.surfaceRenderers=exported.ToArray();
            }
        }
    }
}
