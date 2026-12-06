using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    /// <summary>Freshness tracking never regenerates ordinary objects after Undo, reload or save.</summary>
    [InitializeOnLoad]
    public static class TerrainScatterIntegration
    {
        static readonly HashSet<TerrainScatterOwner> pending = new HashSet<TerrainScatterOwner>();
        static bool allPending = true;
        static bool verifying;
        static double nextCheck;

        static TerrainScatterIntegration()
        {
            TerrainPersistence.Reconciled += terrain => {var owner=terrain.GetComponent<TerrainScatterOwner>();if(owner)pending.Add(owner);};
            ObjectChangeEvents.changesPublished += OnObjectsChanged;
            EditorApplication.projectChanged += QueueAll;
            EditorApplication.hierarchyChanged += QueueAll;
            Undo.undoRedoPerformed += QueueAll;
            EditorSceneManager.sceneOpened += (scene,mode) => QueueAll();
            EditorSceneManager.sceneSaving += (scene,path) => VerifyScene(scene);
            PrefabStage.prefabSaving += root =>
            {
                foreach(var owner in root.GetComponentsInChildren<TerrainScatterOwner>(true))Verify(owner);
            };
            EditorApplication.update += Tick;
        }

        static void OnObjectsChanged(ref ObjectChangeEventStream stream) => QueueAll();
        static void QueueAll() {if(!verifying)allPending=true;}
        static void Tick()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating||BuildPipeline.isBuildingPlayer||EditorApplication.timeSinceStartup<nextCheck)return;
            if(!allPending&&pending.Count==0)return;
            nextCheck=EditorApplication.timeSinceStartup+.5;
            if(allPending)
            {
                foreach(var owner in Resources.FindObjectsOfTypeAll<TerrainScatterOwner>())
                    if(owner&&owner.gameObject.scene.IsValid()&&!EditorUtility.IsPersistent(owner))pending.Add(owner);
                allPending=false;
            }
            var work=pending.ToArray();pending.Clear();
            foreach(var owner in work)if(owner)Verify(owner);
        }

        public static void VerifyScene(Scene scene)
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            foreach(var root in scene.GetRootGameObjects())
                foreach(var owner in root.GetComponentsInChildren<TerrainScatterOwner>(true))Verify(owner);
        }

        static void Verify(TerrainScatterOwner owner)
        {
            if(!owner||verifying||TerrainScatterAuthoring.IsApplying||owner.Status!=TerrainScatterStatus.Current)return;
            verifying=true;
            try
            {
                // Preserve an actionable preparation error until the next explicit regeneration.
                if(TerrainScatterAuthoring.ValidateFreshness(owner,out var reason))return;
                if(owner.Status!=TerrainScatterStatus.Current)return;
                TerrainScatterAuthoring.MarkStale(owner,reason);
            }
            catch(Exception error)
            {
                if(owner.Status==TerrainScatterStatus.Current)TerrainScatterAuthoring.MarkStale(owner,"Scatter inputs could not be verified: "+error.Message+" Regenerate to refresh props.");
            }
            finally {verifying=false;}
        }

        public static void RequireCurrent(MeshTerrain terrain,string operation)
        {
            var owner=terrain?terrain.GetComponent<TerrainScatterOwner>():null;
            if(!owner)return;
            if(!TerrainScatterAuthoring.ValidateFreshness(owner,out var reason))
                throw new InvalidOperationException(operation+" requires current scatter output for '"+terrain.name+"'. "+reason+" Open Scatter and choose Regenerate.");
        }
    }
}
