using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    public static class TerrainValidation
    {
        const string Request="Temp/TerrainValidation.request", Report="Temp/TerrainValidation.txt";
        static TerrainValidation() { EditorApplication.update+=Poll; }
        static void Poll() { if(File.Exists(Request)&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating&&!TerrainGestureChecks.IsRunning) {File.Delete(Request);Run();} }
        public static void Require(bool condition,string message) {if(!condition) throw new InvalidOperationException(message);}
        [MenuItem("Tools/Terrain Authoring/Run Validation")]
        public static void Run()
        {
            var original=SceneManager.GetActiveScene(); Scene fixture=default;
            try
            {
                Require(!EditorApplication.isPlayingOrWillChangePlaymode,"Play Mode must be stopped.");
                var cases=CheckCells();
                fixture=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive); SceneManager.SetActiveScene(fixture);
                CheckSourceAndMesh();
                CheckSeamNormals();
                CheckSurfacePicking();
                CheckBrushes();
                CheckPalettes();
                CheckGrass();
                CheckAtlasAndExport();
                CheckPersistence(fixture);
                File.WriteAllText(Report,"PASS "+DateTime.UtcNow.ToString("O")+"\n572 upstream geometry fixtures; cases "+string.Join(",",cases.OrderBy(x=>x))+"; winding; shared samples; independent chunk thresholds; cache reconciliation; save/reopen; scene copy ownership; stable subassets; brush seams; smoothing; bridge; cancellation; untouched chunk hash; palette array/void/filtering; URP shader compilation; grass density/determinism/mask/override/void; GPU atlas color/orientation/void; GLB header.\nPlay Mode stopped: "+!EditorApplication.isPlaying+"\n");
                Debug.Log("Terrain validation passed.");
            }
            catch(Exception e) {File.WriteAllText(Report,"FAIL "+e+"\n");Debug.LogException(e);}
            finally {if(fixture.IsValid()) EditorSceneManager.CloseScene(fixture,true); if(original.IsValid()) SceneManager.SetActiveScene(original);}
        }
        static HashSet<int> CheckCells()
        {
            Require(Mathf.Abs(TerrainMesher.ScaleThreshold(.6f,65,33,new Vector2(2,2))-.6f)<1e-6f,"Godot integer dimension scaling parity.");
            Require(Mathf.Abs(TerrainMesher.ScaleThreshold(.6f,17,17,new Vector2(1,3))-.3f)<1e-6f,"Small/non-square cell scaling parity.");
            var seen=new HashSet<int>();
            using(var r=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/Cells.bytes")))
            {
                int count=r.ReadInt32();
                for(int j=0;j<count;j++)
                {
                    var c=new TerrainCell(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle()); c.Generate();
                    int n=r.ReadInt32(); Require(c.points.Count==n,"Fixture "+j+" vertex count: "+c.points.Count+" != "+n); seen.Add(c.Case);
                    for(int i=0;i<n;i++)
                    {
                        var p=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()); var uv=new Vector2(r.ReadSingle(),r.ReadSingle()); bool floor=r.ReadBoolean();
                        Require(Vector3.Distance(p,c.points[i])<.0001f && Vector2.Distance(uv,c.edges[i])<.0001f && floor==c.floors[i],"Fixture "+j+" vertex "+i+" differs from upstream.");
                    }
                }
            }
            Require(seen.Count==19,"Reference suite must cover every case; covered "+string.Join(",",seen)); return seen;
        }
        static void CheckSurfacePicking()
        {
            var go=new GameObject("Collider-free picking fixture");var t=go.AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=3;t.cellSize=Vector2.one;t.collision=false;t.AddChunk(new Vector2Int(-1,0));
            foreach(var c in t.chunks)System.Array.Fill(c.heights,2);TerrainPersistence.Reconcile(t);go.transform.SetPositionAndRotation(new Vector3(3,2,-1),Quaternion.Euler(10,40,0));go.transform.localScale=Vector3.one*2;
            var ray=new Ray(go.transform.TransformPoint(new Vector3(-1,10,1)),-go.transform.up);
            Require(TerrainSurfacePicker.Raycast(t,ray,out var hit)&&Vector3.Distance(hit,new Vector3(-1,2,1))<.001f,"Collider-free transformed surface picking failed.");
            Require(t.GetComponentsInChildren<MeshCollider>().Length==0,"Picking should not create gameplay colliders.");UnityEngine.Object.DestroyImmediate(go);
        }
        static void CheckSeamNormals()
        {
            var go=new GameObject("Per-chunk normals fixture");var t=go.AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=5;t.cellSize=Vector2.one;t.defaultShape=TerrainShape.Spherical;t.AddChunk(Vector2Int.zero);t.AddChunk(Vector2Int.right);
            for(int z=0;z<5;z++)for(int x=0;x<=8;x++)t.SetSample(x,z,(x<4?x*.05f:(x-4)*.2f+.2f)+z*.02f);
            TerrainPersistence.Reconcile(t);
            foreach(var c in t.chunks)
            {
                var reference=new Mesh();TerrainMesher.Build(t,c,reference);var cached=t.Cache.chunks.Find(b=>b.coordinate==c.coordinate).mesh;
                Require(reference.vertices.SequenceEqual(cached.vertices)&&reference.normals.SequenceEqual(cached.normals),"Neighbor processing changed native per-chunk normals.");
                UnityEngine.Object.DestroyImmediate(reference);
            }
            var before=t.Cache.chunks[0].mesh.normals;TerrainPersistence.Reconcile(t);Require(before.SequenceEqual(t.Cache.chunks[0].mesh.normals),"Repeated reconciliation changes per-chunk normals.");UnityEngine.Object.DestroyImmediate(go);
        }
        static void CheckAtlasAndExport()
        {
            var go=new GameObject("Atlas fixture");var t=go.AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=3;t.cellSize=Vector2.one;t.palette=TerrainPaletteBuilder.DefaultPalette();t.grassEnabled=false;t.useRidgeTexture=t.useLedgeTexture=false;var c=t.AddChunk(Vector2Int.zero);
            System.Array.Fill(c.ground,(byte)4);TerrainPersistence.Reconcile(t);
            using(var bake=TerrainAtlasBaker.Bake(t,t.Cache.chunks[0],8,false))
            {
                File.WriteAllBytes("Temp/TerrainAtlasCheck.png",bake.texture.EncodeToPNG());
                var mesh=t.Cache.chunks[0].mesh;var triangles=mesh.triangles;var uv=bake.mesh.uv;
                for(int i=0;i<triangles.Length;i+=3)
                {
                    int a=triangles[i],b=triangles[i+1],d=triangles[i+2];
                    Color expected=t.palette.albedoArray.GetPixels(4)[0]*t.appearance.surfaceTints[4];var point=uv[a]*.6f+uv[b]*.2f+uv[d]*.2f;Color actual=bake.texture.GetPixelBilinear(point.x,point.y);
                    Require(Mathf.Abs(expected.r-actual.r)<.06f && Mathf.Abs(expected.g-actual.g)<.06f && Mathf.Abs(expected.b-actual.b)<.06f && actual.a>.9f,"Atlas constant-color/orientation mismatch at polygon "+i/3+": "+expected+" vs "+actual);
                }
                File.WriteAllBytes("Temp/TerrainAtlasCheck.png",bake.texture.EncodeToPNG());
            }
            go.transform.SetPositionAndRotation(new Vector3(3,2,-4),Quaternion.Euler(0,35,0));go.transform.localScale=Vector3.one*1.5f;
            TerrainExporter.ExportGlb(t,"Temp/TerrainExportCheck.glb",8,false);
            using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Temp/TerrainExportCheck.glb")))
            {Require(reader.ReadUInt32()==0x46546c67 && reader.ReadUInt32()==2 && reader.ReadUInt32()==reader.BaseStream.Length,"GLB header/length invalid.");int length=reader.ReadInt32();Require(reader.ReadUInt32()==0x4e4f534a,"GLB JSON chunk");string json=System.Text.Encoding.UTF8.GetString(reader.ReadBytes(length));Require(json.Contains("\"doubleSided\":false")&&!json.Contains("\"doubleSided\":true"),"GLB uses backface culling");}
            string folder="Assets/TerrainAuthoring/Editor/Export-"+Guid.NewGuid().ToString("N");
            try
            {
                TerrainExporter.ExportPrefab(t,folder,8);
                string[] prefabs=AssetDatabase.FindAssets("t:Prefab",new[]{folder});Require(prefabs.Length==1,"Prefab export missing.");
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(prefabs[0]));Require(prefab.GetComponentsInChildren<MeshFilter>().Length==1 && prefab.GetComponentsInChildren<MeshTerrain>().Length==0,"Prefab must be static and independent.");
            }
            finally {AssetDatabase.DeleteAsset(folder);}
            System.Array.Fill(c.ground,(byte)15);TerrainPersistence.Reconcile(t);
            using(var bake=TerrainAtlasBaker.Bake(t,t.Cache.chunks[0],8,false))Require(bake.texture.GetPixels().All(p=>p.a==0),"Baked void must be transparent.");
            UnityEngine.Object.DestroyImmediate(go);
        }
        static void CheckGrass()
        {
            var go=new GameObject("Grass fixture");var t=go.AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=5;t.cellSize=Vector2.one;t.palette=TerrainPaletteBuilder.DefaultPalette();var c=t.AddChunk(Vector2Int.zero);TerrainPersistence.Reconcile(t);
            var b=t.Cache.chunks[0];int count=b.grass.Count;Require(count==16*9,"Flat grass density must be nine per cell.");
            var expected=b.grass.Select(g=>g.position).ToArray();TerrainGrass.Generate(t,c,b);Require(expected.SequenceEqual(b.grass.Select(g=>g.position)),"Grass regeneration is not deterministic.");
            for(int i=0;i<c.grass.Length;i++)c.grass[i]=GrassRule.Disabled;TerrainGrass.Generate(t,c,b);Require(b.grass.Count==0,"Disabled grass mask.");
            for(int i=0;i<c.grass.Length;i++){c.grass[i]=GrassRule.Forced;c.ground[i]=12;}
            TerrainGrass.Generate(t,c,b);Require(b.grass.Count==count && b.grass.All(g=>g.style==12),"Forced grass retains the authored ground slot across all fifteen appearance styles.");
            System.Array.Fill(c.ground,(byte)15);TerrainGrass.Generate(t,c,b);Require(b.grass.Count==count&&b.grass.All(g=>g.style==5),"Forced void uses source style six; Full Void explicitly disables.");
            // Camera prepasses feed the pixel outline effect. Grass should match the
            // demo's forward-only camera rendering, while retaining alpha-clipped shadows.
            var material=t.palette.grassMaterial;
            Require(material.FindPass("ForwardLit")>=0 && material.FindPass("ShadowCaster")>=0,"Grass forward/shadow passes missing.");
            Require(material.FindPass("DepthOnly")==-1 && material.FindPass("DepthNormals")==-1,"Grass must not contribute blade edges to camera depth/normals outlines.");
            var shader=material.shader;Require(shader.isSupported && !ShaderUtil.GetShaderMessages(shader).Any(m=>m.severity.ToString()=="Error"),"Grass shader compilation.");
            UnityEngine.Object.DestroyImmediate(go);
        }
        static void CheckPalettes()
        {
            TerrainPaletteBuilder.EnsureDefaults();
            CheckPaletteRelocation();
            foreach(string name in new[]{"Flat Toon","Biomes - Icey"})
            {
                var p=AssetDatabase.LoadAssetAtPath<TerrainPalette>(TerrainPaletteBuilder.PaletteFolder+"/"+name+".asset");TerrainPaletteBuilder.Build(p);
                Require(p.albedoArray && p.albedoArray.depth==16,"Palette texture layers.");
                Require(p.albedoArray.GetPixels(15).All(c=>c.a==0),"Void must remain transparent.");
                Require(p.albedoArray.filterMode==FilterMode.Point,"Pixel palette filtering.");
                Require(p.terrainMaterial && p.terrainMaterial.passCount>=4,"Terrain requires forward, shadow, depth, normals.");
                var shader=p.terrainMaterial.shader;
                Require(shader.isSupported,"Terrain shader unsupported.");
                Require(!ShaderUtil.GetShaderMessages(shader).Any(m=>m.severity.ToString()=="Error"),"Terrain shader compilation error.");
            }
        }
        static void CheckPaletteRelocation()
        {
            string root="Assets/TerrainAuthoring/Editor/PaletteRelocation-"+Guid.NewGuid().ToString("N");
            string original=AssetDatabase.GUIDToAssetPath(TerrainPaletteBuilder.GrassSpriteGuid);
            string moved=root+"/Moved Grass.png";
            Directory.CreateDirectory(root);AssetDatabase.Refresh();
            bool relocated=false;
            try
            {
                Require(!string.IsNullOrEmpty(original),"Bundled grass sprite is missing.");
                Require(string.IsNullOrEmpty(AssetDatabase.MoveAsset(original,moved)),"Could not relocate grass fixture.");relocated=true;
                var palette=ScriptableObject.CreateInstance<TerrainPalette>();palette.resolution=32;
                string path=root+"/Portable Palette.asset";AssetDatabase.CreateAsset(palette,path);
                TerrainPaletteBuilder.Build(palette);
                Require(palette.defaultGrassSprite && AssetDatabase.GetAssetPath(palette.defaultGrassSprite)==moved,"Palette must resolve its default grass sprite after relocation.");
                Require(palette.grassArray && palette.grassArray.GetPixels(0).Any(c=>c.a>0),"Relocated sprite must produce visible grass.");
                Require(AssetDatabase.GetDependencies(path).Contains(moved),"Portable palette dependencies must include the source grass sprite.");
                string customPath=root+"/Custom Grass.png";
                Require(AssetDatabase.CopyAsset(moved,customPath),"Could not create a custom default grass sprite.");
                var sprite=AssetDatabase.LoadAssetAtPath<Texture2D>(customPath);palette.defaultGrassSprite=sprite;
                TerrainPaletteBuilder.Build(palette);
                Require(palette.defaultGrassSprite==sprite && AssetDatabase.GetDependencies(path).Contains(customPath),"Palette rebuilding must preserve and export a custom default sprite.");
                bool missingRejected=false;
                try{TerrainPaletteBuilder.ReadTexture(null,32);}catch(ArgumentNullException){missingRejected=true;}
                Require(missingRejected,"Missing source textures must produce a clear argument error.");
            }
            finally
            {
                if(relocated)
                {
                    string error=AssetDatabase.MoveAsset(moved,original);
                    if(!string.IsNullOrEmpty(error))throw new InvalidOperationException("Could not restore the grass sprite: "+error);
                }
                AssetDatabase.DeleteAsset(root);
            }
        }
        static void CheckBrushes()
        {
            var go=new GameObject("Brush fixture");var t=go.AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=5;t.cellSize=Vector2.one;
            t.AddChunk(Vector2Int.zero);t.AddChunk(Vector2Int.right);var far=t.AddChunk(new Vector2Int(8,0));TerrainPersistence.Reconcile(t);
            var farMesh=t.Cache.chunks.Find(c=>c.coordinate==far.coordinate).mesh;string farHash=t.SourceHash(far);
            var farView=t.GetComponentsInChildren<TerrainChunkView>().Single(v=>v.coordinate==far.coordinate);int colliderRevision=farView.colliderRevision;
            var settings=new TerrainBrushSettings {radius=2,strength=1,amount=2,falloff=false};
            var selected=TerrainBrush.Selection(t,new Vector3(4,0,2),settings);
            using(var stroke=new TerrainStroke(t)) {TerrainBrush.Apply(t,selected,settings);stroke.Finish();}
            Require(farView.colliderRevision==colliderRevision,"Local stroke recooked distant collider.");
            Require(Mathf.Abs(t.Find(Vector2Int.zero).heights[2*5+4]-1.998f)<.0001f && Mathf.Abs(t.Find(Vector2Int.right).heights[2*5]-1.998f)<.0001f,"Brush seam with native applied influence.");
            settings.mode=TerrainBrushMode.GroundPaint;settings.texture=12;TerrainBrush.Apply(t,selected,settings);
            settings.mode=TerrainBrushMode.Grass;settings.grass=GrassRule.Forced;TerrainBrush.Apply(t,selected,settings);
            Require(t.Find(Vector2Int.right).ground[10]==12 && t.Find(Vector2Int.zero).grass[14]==GrassRule.Forced,"Paint/mask seam.");
            string before=string.Join("|",t.chunks.Select(c=>JsonUtility.ToJson(c)));
            using(var stroke=new TerrainStroke(t)) {t.SetSample(0,0,19);TerrainPersistence.Reconcile(t);stroke.Cancel();}
            Require(string.Join("|",t.chunks.Select(c=>JsonUtility.ToJson(c)))==before,"Cancel did not restore serialized source.");
            settings.mode=TerrainBrushMode.Bridge;settings.radius=1;settings.falloff=false;
            var bridgePattern=new Dictionary<Vector2Int,float>();for(int x=0;x<=8;x++)bridgePattern[new Vector2Int(x,0)]=1;
            TerrainBrush.Bridge(t,bridgePattern,new Vector3(0,1,0),new Vector3(8,5,0),settings);
            Require(t.Find(Vector2Int.zero).heights[4]==3,"Bridge midpoint.");
            settings.mode=TerrainBrushMode.Smooth;TerrainBrush.Apply(t,TerrainBrush.Selection(t,Vector3.zero,settings),settings);TerrainPersistence.Reconcile(t);
            Require(t.SourceHash(far)==farHash && t.Cache.chunks.Find(c=>c.coordinate==far.coordinate).mesh==farMesh,"Local stroke modified far chunk.");
            UnityEngine.Object.DestroyImmediate(go);
        }
        static void CheckPersistence(Scene scene)
        {
            string root="Assets/TerrainAuthoring/Editor/Validation-"+Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(root); AssetDatabase.Refresh();
            Scene copy=default;
            try
            {
                var t=new GameObject("Save fixture").AddComponent<MeshTerrain>(); t.samplesX=t.samplesZ=5; t.AddChunk(Vector2Int.zero);t.SetSample(0,0,3);
                TerrainPersistence.Reconcile(t); string path=root+"/Source.unity";
                Require(EditorSceneManager.SaveScene(scene,path),"Save failed.");
                Require(!EditorUtility.IsPersistent(t.Cache)&&!EditorUtility.IsPersistent(t.Cache.chunks[0].mesh)&&t.bakedData&&EditorUtility.IsPersistent(t.bakedData.chunks[0].surface),"Private working set and separate saved surface.");
                string originalAsset=AssetDatabase.GetAssetPath(t.bakedData); var mesh=t.Cache.chunks[0].mesh;
                var objectCopy=UnityEngine.Object.Instantiate(t.gameObject).GetComponent<MeshTerrain>();TerrainPersistence.Reconcile(objectCopy);objectCopy.SetSample(0,0,11);TerrainPersistence.Reconcile(objectCopy);
                Require(objectCopy.Cache!=t.Cache && objectCopy.Cache.chunks[0].mesh!=mesh && t.chunks[0].heights[0]==3,"GameObject duplicate shared cache or source.");UnityEngine.Object.DestroyImmediate(objectCopy.gameObject);
                EditorSceneManager.SaveScene(scene); Require(t.Cache.chunks[0].mesh==mesh,"Save replaced mesh subasset.");
                Require(AssetDatabase.CopyAsset(path,root+"/Copy.unity"),"Copy scene failed.");
                copy=EditorSceneManager.OpenScene(root+"/Copy.unity",OpenSceneMode.Additive);
                var duplicate=copy.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<MeshTerrain>()).Single();
                TerrainPersistence.Reconcile(duplicate);duplicate.SetSample(0,0,9);TerrainPersistence.Reconcile(duplicate); EditorSceneManager.SaveScene(copy);
                Require(AssetDatabase.GetAssetPath(duplicate.bakedData)!=originalAsset,"Scene copies share cache ownership.");
                Require(t.chunks[0].heights[0]==3,"Copy edited original source.");
                Require(duplicate.Cache.chunks[0].mesh!=mesh,"Copy shares original mesh.");
                EditorSceneManager.CloseScene(copy,true);copy=default;
                copy=EditorSceneManager.OpenScene(root+"/Copy.unity",OpenSceneMode.Additive);
                duplicate=copy.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<MeshTerrain>()).Single();
                TerrainPersistence.Reconcile(duplicate);Require(duplicate.chunks[0].heights[0]==9 && duplicate.Cache.chunks[0].mesh.vertexCount>0,"Reopen lost data.");
            }
            finally { if(copy.IsValid())EditorSceneManager.CloseScene(copy,true); AssetDatabase.DeleteAsset(root); }
        }
        static void CheckSourceAndMesh()
        {
            var go=new GameObject("Terrain fixture"); var t=go.AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=5;
            System.Threading.Tasks.Task.Run(()=>{for(int n=0;n<10000;n++)t.NotifyChanged();}).GetAwaiter().GetResult();
            var a=t.AddChunk(Vector2Int.zero); var b=t.AddChunk(Vector2Int.left); var c=t.AddChunk(new Vector2Int(-1,-1));
            t.SetSample(0,0,3,4,7,GrassRule.Forced);
            Require(a.heights[0]==3 && b.heights[4]==3 && c.heights[24]==3,"Shared corner heights.");
            Require(b.ground[4]==4 && c.walls[24]==7 && c.grass[24]==GrassRule.Forced,"Shared paint/mask.");
            a.shape=TerrainShape.Spherical; b.shape=TerrainShape.Cubic;
            Require(t.EffectiveThreshold(a)>t.EffectiveThreshold(c)&&t.EffectiveThreshold(b)<t.EffectiveThreshold(c),"Each chunk must retain its own topology threshold.");
            TerrainPersistence.Reconcile(t); var mesh=t.Cache.chunks.Find(x=>x.coordinate==Vector2Int.zero).mesh;
            Require(mesh.vertexCount>0 && mesh.normals.Any(n=>n.y>.99f),"Mesh floor must face upward.");
            var view=t.GetComponentsInChildren<TerrainChunkView>().First();var block=new MaterialPropertyBlock();
            view.GetComponent<MeshRenderer>().SetPropertyBlock(null);t.ApplyChunk(t.Find(view.coordinate),t.Cache.chunks.Find(x=>x.coordinate==view.coordinate));
            view.GetComponent<MeshRenderer>().GetPropertyBlock(block);Require(block.GetVector("_CellSize").x==t.cellSize.x,"Baked rendering parameters not restored.");
            Vector2 originalCellSize=t.cellSize;string scaleHash=t.SourceHash(a);t.cellSize.x+=.001f;Require(t.SourceHash(a)!=scaleHash,"Sub-centimeter cell changes must invalidate meshes.");t.cellSize=originalCellSize;
            var oldHash=t.Cache.chunks[0].sourceHash;
            Undo.RegisterCompleteObjectUndo(t,"Terrain fixture change");t.SetSample(1,1,8);TerrainPersistence.Reconcile(t);
            Undo.FlushUndoRecordObjects(); Undo.PerformUndo(); TerrainPersistence.Reconcile(t);
            Require(t.Cache.chunks[0].sourceHash==oldHash,"Undo failed to restore source/cache agreement.");
            Require(t.GetComponentsInChildren<MeshCollider>().Length==3,"One collider per chunk.");
            var meshIds=t.Cache.chunks.Select(x=>x.mesh).ToArray(); TerrainPersistence.Reconcile(t);
            Require(meshIds.SequenceEqual(t.Cache.chunks.Select(x=>x.mesh)),"Stable mesh references.");
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
