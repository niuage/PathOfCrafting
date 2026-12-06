using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    public static class TerrainPersistence
    {
        static readonly ConcurrentQueue<MeshTerrain> pending=new ConcurrentQueue<MeshTerrain>();
        static bool busy;
        public static event Action<MeshTerrain> Reconciled;
        static TerrainPersistence()
        {
            MeshTerrain.SourceChanged+=Queue;EditorApplication.update+=Tick;
            Undo.undoRedoPerformed+=()=>{foreach(var t in All())Queue(t);};
            EditorSceneManager.sceneSaving+=(scene,path)=>{foreach(var t in All().Where(t=>t.gameObject.scene==scene))Persist(t,path);};
            PrefabStage.prefabSaving+=root=>{foreach(var t in root.GetComponentsInChildren<MeshTerrain>(true))Persist(t);};
            EditorSceneManager.sceneOpened+=(scene,mode)=>{foreach(var t in All().Where(t=>t.gameObject.scene==scene))Queue(t);};
            EditorApplication.delayCall+=()=>{foreach(var t in All())Queue(t);};
        }
        public static IEnumerable<MeshTerrain> All()=>Resources.FindObjectsOfTypeAll<MeshTerrain>().Where(t=>t&&t.gameObject.scene.IsValid()&&!EditorUtility.IsPersistent(t));
        // OnValidate may run on the loading thread; only enqueue managed references.
        public static void Queue(MeshTerrain terrain){if(!ReferenceEquals(terrain,null))pending.Enqueue(terrain);}
        static void Tick()
        {
            if(busy||EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode||BuildPipeline.isBuildingPlayer)return;
            foreach(var orphan in Resources.FindObjectsOfTypeAll<TerrainBakeCache>().Where(cache=>!EditorUtility.IsPersistent(cache)&&!cache.ownerTerrain))orphan.Release();
            var work=new HashSet<MeshTerrain>();while(pending.TryDequeue(out var t))if(t)work.Add(t);
            foreach(var t in work)try{Reconcile(t);}catch(Exception error){Debug.LogException(error,t);}
        }
        public static string Owner(MeshTerrain terrain,string path=null)
        {
            var stage=PrefabStageUtility.GetPrefabStage(terrain.gameObject);
            return (path??(stage!=null?stage.assetPath:terrain.gameObject.scene.path))+"|"+terrain.Identity;
        }
        static void Independent(MeshTerrain t,string path)
        {
            var peers=All().Where(other=>other!=t&&other.Identity==t.Identity&&Owner(other,other.gameObject.scene==t.gameObject.scene?path:null)==Owner(t,path)).ToArray();
            bool existingOwner=t.Cache&&t.Cache.ownerTerrain==t&&t.Cache.owner==Owner(t);
            if(peers.Length>0&&(!existingOwner||peers.Any(other=>other.Cache&&other.Cache.ownerTerrain==other&&other.Cache.owner==Owner(other))))t.RenewIdentity();
            string owner=Owner(t,path);if(t.Cache&&t.Cache.owner==owner&&t.Cache.ownerTerrain==t)return;
            // Native transient objects survive assembly reload. Recover only this
            // component's working set; duplicated objects never acquire its owner reference.
            var recovered=Resources.FindObjectsOfTypeAll<TerrainBakeCache>().FirstOrDefault(c=>!EditorUtility.IsPersistent(c)&&c.owner==owner&&c.ownerTerrain==t);
            if(recovered){t.Cache=recovered;return;}
            var old=t.Cache;if(old&&old.ownerTerrain==t)old.Release();t.CreateWorkingCache(owner);
            if(!t.bakedData)return;
            foreach(var saved in t.bakedData.chunks)
            {
                var source=t.Find(saved.coordinate);if(source==null||!saved.surface||saved.sourceHash!=t.SourceHash(source))continue;
                var mesh=UnityEngine.Object.Instantiate(saved.surface);mesh.hideFlags=HideFlags.HideAndDontSave;
                t.Cache.chunks.Add(new TerrainCachedChunk{coordinate=saved.coordinate,mesh=mesh,collisionMesh=mesh,ownsMesh=true,sourceHash=saved.sourceHash,grassHash=saved.grass?saved.grassHash:null,grass=saved.grass?saved.grass.ReadInstances():new List<TerrainGrassInstance>()});
            }
        }
        public static void Reconcile(MeshTerrain t,bool force=false,string ownerPath=null)
        {
            using(var generation=TerrainGeneration.BeginPass())
            using(var lookup=t?t.UseChunkLookup():default)
            using(var timing=TerrainPerformance.Measure(TerrainWorkPhase.Reconcile))
            {
            if(!t||EditorUtility.IsPersistent(t)||EditorApplication.isPlayingOrWillChangePlaymode)return;
            busy=true;
            try
            {
                Independent(t,ownerPath);t.EnsureAppearance();
                foreach(var source in t.chunks)
                {
                    if(source.heights==null||source.heights.Length!=t.samplesX*t.samplesZ)throw new InvalidOperationException("Terrain sample dimensions cannot change after chunks have been created.");
                    var chunk=t.Cache.chunks.Find(c=>c.coordinate==source.coordinate);
                    string sourceHash=t.SourceHash(source);
                    if(force||chunk==null||!chunk.mesh||chunk.sourceHash!=sourceHash)chunk=t.RebuildChunk(source,sourceHash);
                    else
                    {
                        string grassHash=TerrainGrass.SourceHash(t,source,sourceHash);
                        if(chunk.grassHash!=grassHash)TerrainGrass.Generate(t,source,chunk,grassHash);
                        t.ApplyChunk(source,chunk);
                    }
                }
                foreach(var view in t.GetComponentsInChildren<TerrainChunkView>(true))if(view.transform.parent==t.transform&&t.Find(view.coordinate)==null)UnityEngine.Object.DestroyImmediate(view.gameObject);
                foreach(var chunk in t.Cache.chunks.Where(c=>t.Find(c.coordinate)==null).ToArray())
                {chunk.ReleasePicking();if(chunk.ownsMesh&&chunk.mesh)UnityEngine.Object.DestroyImmediate(chunk.mesh);t.Cache.chunks.Remove(chunk);}
            }
            finally{busy=false;}
            Reconciled?.Invoke(t);

            }
        }
        public static string DataFolder(MeshTerrain t,string path)
        {
            string folder=string.IsNullOrWhiteSpace(t.dataDirectory)?Path.GetDirectoryName(path).Replace('\\','/')+"/"+Path.GetFileNameWithoutExtension(path)+"_TerrainData":t.dataDirectory.Replace('\\','/').TrimEnd('/');
            if((folder!="Assets"&&!folder.StartsWith("Assets/",StringComparison.Ordinal))||folder.Split('/').Any(p=>p==".."||p=="."||p.Length==0)||folder.IndexOfAny(new[]{':','*','?','"','<','>','|'})>=0||File.Exists(folder))
                throw new InvalidOperationException("Terrain data directory must be a writable project folder under Assets: "+folder);
            return folder+"/"+t.Identity;
        }
        public static void Persist(MeshTerrain t,string scenePath=null)
        {
            string path=scenePath??PrefabStageUtility.GetPrefabStage(t.gameObject)?.assetPath??t.gameObject.scene.path;
            if(string.IsNullOrEmpty(path))return;
            // Validate before touching an asset. Invalid custom locations never relocate.
            string folder=DataFolder(t,path);Reconcile(t,false,path);folder=DataFolder(t,path);
            if(t.storage==TerrainStorage.RegenerateOnLoad){t.bakedData=null;Dirty(t);return;}
            if(!Directory.Exists(folder)){Directory.CreateDirectory(folder);AssetDatabase.Refresh();}
            string indexPath=folder+"/TerrainData.asset",owner=Owner(t,path);
            var data=AssetDatabase.LoadAssetAtPath<TerrainBakedData>(indexPath);
            if(data&&data.owner!=owner)throw new InvalidOperationException("Terrain payload belongs to another scene or prefab: "+indexPath);
            if(!data){data=ScriptableObject.CreateInstance<TerrainBakedData>();data.name=t.name+" Saved Terrain";data.owner=owner;AssetDatabase.CreateAsset(data,indexPath);}
            var saved=new List<TerrainPersistedChunk>();
            foreach(var source in t.chunks)
            {
                var working=t.Cache.chunks.Find(c=>c.coordinate==source.coordinate);
                string stem=folder+"/Chunk "+source.coordinate.x+" "+source.coordinate.y;
                var chunk=new TerrainPersistedChunk{coordinate=source.coordinate,sourceHash=working.sourceHash,grassHash=working.grassHash,surface=CopyMesh(working.mesh,stem+" Surface.asset",false)};
                if(t.collision&&t.bakeCollision)chunk.collision=CopyMesh(working.mesh,stem+" Collision.asset",true);
                if(t.grassEnabled&&t.bakeGrass)
                {
                    string grassPath=stem+" Grass.asset";var grass=AssetDatabase.LoadAssetAtPath<TerrainGrassPayload>(grassPath);
                    if(!grass){grass=ScriptableObject.CreateInstance<TerrainGrassPayload>();grass.name="Chunk "+source.coordinate+" Grass";AssetDatabase.CreateAsset(grass,grassPath);}
                    grass.WriteInstances(working.grass);EditorUtility.SetDirty(grass);AssetDatabase.SaveAssetIfDirty(grass);chunk.grass=grass;
                }
                saved.Add(chunk);
            }
            data.chunks=saved;EditorUtility.SetDirty(data);AssetDatabase.SaveAssetIfDirty(data);t.bakedData=data;Dirty(t);
        }
        static Mesh CopyMesh(Mesh source,string path,bool collision)
        {
            var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(!mesh){mesh=new Mesh{name=Path.GetFileNameWithoutExtension(path)};AssetDatabase.CreateAsset(mesh,path);}
            if(collision){mesh.Clear();mesh.indexFormat=source.indexFormat;mesh.vertices=source.vertices;mesh.triangles=source.triangles;mesh.RecalculateBounds();}
            else CopySurfaceGeometry(source,mesh);
            mesh.name=Path.GetFileNameWithoutExtension(path);mesh.hideFlags=HideFlags.None;EditorUtility.SetDirty(mesh);AssetDatabase.SaveAssetIfDirty(mesh);return mesh;
        }
        static void CopySurfaceGeometry(Mesh source,Mesh destination)
        {
            // Write through the Mesh API so the saved asset's live GPU buffers also
            // reflect this stroke when Play Mode starts before the asset is reloaded.
            using var snapshot=Mesh.AcquireReadOnlyMeshData(source);
            var data=snapshot[0];
            destination.Clear(false);
            destination.SetVertexBufferParams(data.vertexCount,source.GetVertexAttributes());
            for(int stream=0;stream<data.vertexBufferCount;stream++)
            {
                var bytes=data.GetVertexData<byte>(stream);
                destination.SetVertexBufferData(bytes,0,0,bytes.Length,stream);
            }
            var indices=data.GetIndexData<byte>();
            int indexSize=data.indexFormat==UnityEngine.Rendering.IndexFormat.UInt16?2:4;
            destination.SetIndexBufferParams(indices.Length/indexSize,data.indexFormat);
            destination.SetIndexBufferData(indices,0,0,indices.Length);
            destination.subMeshCount=data.subMeshCount;
            for(int submesh=0;submesh<data.subMeshCount;submesh++)
                destination.SetSubMesh(submesh,data.GetSubMesh(submesh),UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds);
            destination.bounds=source.bounds;
        }
        static void Dirty(MeshTerrain t){EditorUtility.SetDirty(t);PrefabUtility.RecordPrefabInstancePropertyModifications(t);}
    }
}
