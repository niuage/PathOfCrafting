using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    /// <summary>Coalesces explicit settings edits. No terrain discovery or hashing runs while idle.</summary>
    [InitializeOnLoad]
    public static class TerrainScatterAutoRegenerate
    {
        const string PreferenceKey="TerrainAuthoring.Scatter.AutoRegenerate";
        const double DebounceSeconds=.5;
        sealed class Pending
        {
            internal TerrainScatterOwner Owner;
            internal EntityId Id;
            internal double Due;
            internal int UndoGroup;
            internal bool CanCollapse=true;
        }
        sealed class Restored
        {
            internal TerrainScatterOwner Owner;
            internal string Signature;
        }
        static readonly Dictionary<EntityId,Pending> pending=new Dictionary<EntityId,Pending>();
        static readonly Dictionary<EntityId,Restored> restored=new Dictionary<EntityId,Restored>();
        static bool listening;

        static TerrainScatterAutoRegenerate()
        {
            Undo.undoRedoPerformed+=OnUndoRedo;
            AssemblyReloadEvents.beforeAssemblyReload+=OnLifecycle;
            EditorApplication.playModeStateChanged+=state=>OnLifecycle();
            EditorApplication.quitting+=OnLifecycle;
            EditorSceneManager.sceneClosing+=(scene,removing)=>OnLifecycle();
            EditorSceneManager.sceneSaving+=(scene,path)=>OnLifecycle();
            PrefabStage.prefabSaving+=root=>OnLifecycle();
        }

        public static bool Enabled
        {
            get=>EditorPrefs.GetBool(PreferenceKey,true);
            set {EditorPrefs.SetBool(PreferenceKey,value);if(!value)CancelAll();}
        }

        public static bool IsPending(TerrainScatterOwner owner)=>owner&&pending.ContainsKey(owner.GetEntityId());

        public static void Request(TerrainScatterOwner owner)
        {
            if(!Enabled||!CanAuthor(owner)||EditorApplication.isPlayingOrWillChangePlaymode||TerrainScatterAuthoring.IsApplying||ShouldIgnoreNotification(owner))return;
            var id=owner.GetEntityId();int group=Undo.GetCurrentGroup();
            if(!pending.TryGetValue(id,out var work))
                pending.Add(id,work=new Pending{Owner=owner,Id=id,UndoGroup=group});
            else if(work.UndoGroup!=group)work.CanCollapse=false;
            work.Due=EditorApplication.timeSinceStartup+DebounceSeconds;
            if(!listening){EditorApplication.update+=Tick;listening=true;}
        }

        public static void Cancel(TerrainScatterOwner owner)
        {
            if(owner)pending.Remove(owner.GetEntityId());
            StopListeningWhenEmpty();
        }

        public static void CancelAll()
        {
            pending.Clear();StopListeningWhenEmpty();
        }

        internal static void OnLifecycle(){CancelAll();restored.Clear();}

        /// <summary>Call only after a real serialized profile edit, including when Auto is disabled.</summary>
        public static void ProfileChanged(TerrainScatterProfile profile)
        {
            if(!profile||EditorApplication.isPlayingOrWillChangePlaymode)return;
            foreach(var owner in Resources.FindObjectsOfTypeAll<TerrainScatterOwner>())
            {
                if(!CanAuthor(owner))continue;
                foreach(var region in owner.Regions)
                    if(region&&region.Profile==profile){TerrainScatterAuthoring.NotifyChanged(owner);break;}
            }
        }

        /// <summary>
        /// UI Toolkit can publish restored serialized values after Undo has finished. Keep the restored
        /// source fingerprint until a genuinely different edit arrives; status and output are excluded.
        /// Call before marking an owner stale, as well as before queuing work.
        /// </summary>
        public static bool ShouldIgnoreNotification(TerrainScatterOwner owner)
        {
            if(!owner||!restored.TryGetValue(owner.GetEntityId(),out var baseline)||baseline.Owner!=owner)return false;
            if(TrySignature(owner,out var signature)&&signature==baseline.Signature)return true;
            restored.Remove(owner.GetEntityId());return false;
        }

        static bool CanAuthor(TerrainScatterOwner owner)=>owner&&owner.isActiveAndEnabled&&owner.gameObject.scene.IsValid()&&owner.gameObject.scene.isLoaded&&!EditorUtility.IsPersistent(owner);
        static bool TrySignature(TerrainScatterOwner owner,out string signature)
        {
            try{signature=TerrainScatterAuthoring.ComputeSourceSignature(owner);return true;}
            catch{signature=null;return false;}
        }
        static void OnUndoRedo()
        {
            CancelAll();restored.Clear();
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            // Undo is rare. Snapshot once here, never in the update loop or a global change callback.
            foreach(var owner in Resources.FindObjectsOfTypeAll<TerrainScatterOwner>())
                if(CanAuthor(owner)&&TrySignature(owner,out var signature))
                    restored[owner.GetEntityId()]=new Restored{Owner=owner,Signature=signature};
        }
        static void StopListeningWhenEmpty()
        {
            if(pending.Count!=0||!listening)return;
            EditorApplication.update-=Tick;listening=false;
        }
        static void Tick()
        {
            if(!Enabled||EditorApplication.isPlayingOrWillChangePlaymode){CancelAll();return;}
            if(EditorApplication.isCompiling||EditorApplication.isUpdating||BuildPipeline.isBuildingPlayer||TerrainScatterAuthoring.IsApplying||GUIUtility.hotControl!=0||EditorGUIUtility.editingTextField)return;
            double now=EditorApplication.timeSinceStartup;
            // Snapshot queued owners only: authoring callbacks may cancel or request work during apply.
            var work=new List<Pending>(pending.Values);
            foreach(var item in work)
            {
                if(!item.Owner){pending.Remove(item.Id);continue;}
                var id=item.Owner.GetEntityId();
                if(!pending.TryGetValue(id,out var current)||current!=item||now<item.Due)continue;
                pending.Remove(id); // Consume before running. A failure waits for another explicit edit.
                if(!CanAuthor(item.Owner))continue;
                bool collapse=item.CanCollapse&&Undo.GetCurrentGroup()==item.UndoGroup;
                try
                {
                    if(TerrainScatterAuthoring.Regenerate(item.Owner)&&collapse)
                    {Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(item.UndoGroup);}
                }
                catch(Exception error){Debug.LogException(error,item.Owner);}
            }
            StopListeningWhenEmpty();
        }
    }

    // Asset saves must not leave a delayed scene mutation behind, even when no scene is being saved.
    sealed class TerrainScatterAutoSaveGuard : AssetModificationProcessor
    {
        static string[] OnWillSaveAssets(string[] paths){TerrainScatterAutoRegenerate.OnLifecycle();return paths;}
    }
}
