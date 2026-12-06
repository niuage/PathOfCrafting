using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    public enum TerrainBrushMode { RaiseLower, Level, Smooth, Bridge, GroundPaint, WallPaint, Grass, Debug, Plants }
    [Serializable]
    public sealed class TerrainBrushSettings
    {
        public TerrainBrushMode mode;
        public bool square, falloff=true, flatten=true;
        public float radius=4, strength=1, amount=1, level;
        public int texture;
        public GrassRule grass=GrassRule.Disabled;
        public string plantType;
        public bool erasePlants;
        public float plantDensity=1, plantSizeVariation=.2f;
        public AnimationCurve falloffCurve=new AnimationCurve(new Keyframe(0,0,0,0),new Keyframe(1,1,0,0));
        public float bridgeEase=-1;
        public TerrainQuickPaint quickPaint;
        [HideInInspector] public int sculptWall=-1;
    }
    public sealed class TerrainStroke : IDisposable
    {
        readonly MeshTerrain terrain;
        readonly int undoGroup;
        readonly string snapshot;
        readonly TerrainBakeCache originalCache;
        readonly bool plantsOnly;
        readonly TerrainPlants plants;
        bool finished;
        public TerrainStroke(MeshTerrain terrain,string label="Terrain stroke",bool plantsOnly=false)
        {
            this.plantsOnly=plantsOnly;
            this.terrain=terrain; originalCache=terrain.Cache; snapshot=plantsOnly?null:EditorJsonUtility.ToJson(terrain);
            Undo.IncrementCurrentGroup();undoGroup=Undo.GetCurrentGroup();Undo.SetCurrentGroupName(label);
            if(plantsOnly)
            {
                plants=terrain.GetComponent<TerrainPlants>();
                if(plants)Undo.RegisterCompleteObjectUndo(plants,label);
            }
            else Undo.RegisterCompleteObjectUndo(terrain,label);
        }
        public void Finish()
        {
            if(finished)return;
            if(plantsOnly)
            {
                if(plants)TerrainPlantBrush.Dirty(plants);
                Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(undoGroup);finished=true;return;
            }
            EditorUtility.SetDirty(terrain);PrefabUtility.RecordPrefabInstancePropertyModifications(terrain);EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
            TerrainPersistence.Reconcile(terrain);
            var scatter=terrain.GetComponent<TerrainScatterOwner>();
            if(scatter)TerrainScatterAuthoring.RegenerateReconciled(scatter);
            // Scatter output belongs to the same gesture, after the final terrain surface exists.
            Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(undoGroup);finished=true;
        }
        public void Cancel()
        {
            if(finished)return;finished=true;
            Undo.RevertAllDownToGroup(undoGroup);
            if(plantsOnly){if(plants)plants.Invalidate();return;}
            if(!terrain)return; EditorJsonUtility.FromJsonOverwrite(snapshot,terrain);terrain.Cache=originalCache;TerrainPersistence.Reconcile(terrain,true);
        }
        public void Dispose() { if(!finished) Cancel(); }
    }
    public static class TerrainBrush
    {
        public static float HeightPreview(float original,float weight,float target,float origin,bool flatten)
            =>Mathf.Lerp(original,flatten?target:original+target-origin,AppliedInfluence(weight));
        public static float AppliedInfluence(float raw)=>Mathf.Clamp(raw,.001f,.999f);
        public static float RawInfluence(float dx,float dz,TerrainBrushSettings settings)
        {
            float radius=Mathf.Max(.0001f,settings.radius),distanceSquared=dx*dx+dz*dz;
            if(distanceSquared>radius*radius*(settings.square?2:1))return -1;
            if(!settings.falloff)return 1;
            float t=settings.square?1-Mathf.Clamp(Mathf.Max(Mathf.Abs(dx/radius),Mathf.Abs(dz/radius)),.2f,1):1-distanceSquared/(radius*radius);
            t=Mathf.Clamp(t,.001f,.999f);
            return settings.falloffCurve!=null?settings.falloffCurve.Evaluate(t):t*t*(3-2*t);
        }
        public static void ApplyHeight(MeshTerrain t,Dictionary<Vector2Int,float> selection,TerrainBrushSettings settings,float target,float origin)
            =>ApplyHeight(t,selection,settings,target,origin,true);
        public static void ApplyHeight(MeshTerrain t,Dictionary<Vector2Int,float> selection,TerrainBrushSettings settings,float target,float origin,bool paintSculpt)
        {
            using(var lookup=t.UseChunkLookup())
            using(var timing=TerrainPerformance.Measure(TerrainWorkPhase.SampleChanges))
            {
            if(paintSculpt)PaintSculpt(t,selection,settings);
            foreach(var entry in selection)
            {
                var p=entry.Key;if(!t.TrySample(p.x,p.y,out var chunk,out int index))continue;
                t.SetSample(p.x,p.y,HeightPreview(chunk.heights[index],entry.Value,target,origin,settings.flatten));
            }

            }
        }
        public static Dictionary<Vector2Int,float> Selection(MeshTerrain t,Vector3 local,TerrainBrushSettings settings)
        {
            using(var lookup=t.UseChunkLookup())
            using(var timing=TerrainPerformance.Measure(TerrainWorkPhase.Selection))
            {
            var result=new Dictionary<Vector2Int,float>();
            int minX=Mathf.FloorToInt((local.x-settings.radius)/t.cellSize.x),maxX=Mathf.CeilToInt((local.x+settings.radius)/t.cellSize.x);
            int minZ=Mathf.FloorToInt((local.z-settings.radius)/t.cellSize.y),maxZ=Mathf.CeilToInt((local.z+settings.radius)/t.cellSize.y);
            for(int z=minZ;z<=maxZ;z++)for(int x=minX;x<=maxX;x++)
            {
                float dx=Mathf.Abs(x*t.cellSize.x-local.x),dz=Mathf.Abs(z*t.cellSize.y-local.z);
                if(settings.square&&(dx>settings.radius||dz>settings.radius))continue;
                float raw=RawInfluence(dx,dz,settings);
                if(raw<0 || !t.TrySample(x,z,out _,out _))continue;
                result[new Vector2Int(x,z)]=AppliedInfluence(raw);
            }
            return result;

            }
        }
        public static void Apply(MeshTerrain t,Dictionary<Vector2Int,float> selection,TerrainBrushSettings settings,bool reverse=false,float? flattenHeight=null)
        {
            using(var lookup=t.UseChunkLookup())
            using(var timing=TerrainPerformance.Measure(TerrainWorkPhase.SampleChanges))
            {
            var heights=new Dictionary<Vector2Int,float>();
            // Dictionary keys are unique physical samples (stride = samples - 1),
            // so shared chunk boundaries participate exactly once in the mean.
            double sum=0;int count=0;
            if(settings.mode==TerrainBrushMode.Smooth)
                foreach(var p in selection.Keys)if(t.TrySample(p.x,p.y,out var source,out int index)){sum+=source.heights[index];count++;}
            float mean=count>0?(float)(sum/count):0;
            foreach(var entry in selection)
            {
                var p=entry.Key; if(!t.TrySample(p.x,p.y,out var c,out int i))continue;
                float h=c.heights[i],weight=Mathf.Clamp01(settings.strength*AppliedInfluence(entry.Value));
                switch(settings.mode)
                {
                    case TerrainBrushMode.RaiseLower: heights[p]=flattenHeight.HasValue?Mathf.Lerp(h,flattenHeight.Value,weight):h+settings.amount*(reverse?-1:1)*weight;break;
                    case TerrainBrushMode.Level: heights[p]=Mathf.Lerp(h,settings.level,AppliedInfluence(entry.Value));break;
                    case TerrainBrushMode.Smooth:
                        heights[p]=Mathf.Lerp(h,mean,weight);break;
                    case TerrainBrushMode.GroundPaint: t.SetSample(p.x,p.y,ground:settings.texture);break;
                    case TerrainBrushMode.WallPaint: t.SetSample(p.x,p.y,wall:settings.texture);break;
                    case TerrainBrushMode.Grass: t.SetSample(p.x,p.y,grass:reverse?GrassRule.Automatic:settings.grass);break;
                    case TerrainBrushMode.Debug: Debug.Log($"Grid {p}, local height {h}, ground {c.ground[i]+1}, wall {c.walls[i]+1}, grass {c.grass[i]}",t);break;
                }
            }
            if(settings.mode<=TerrainBrushMode.Bridge)PaintSculpt(t,selection,settings);
            foreach(var h in heights)t.SetSample(h.Key.x,h.Key.y,h.Value);

            }
        }
        static void PaintSculpt(MeshTerrain t,Dictionary<Vector2Int,float> selection,TerrainBrushSettings settings)
        {
            if(!settings.quickPaint&&settings.mode==TerrainBrushMode.Smooth)return;
            var ring=new HashSet<Vector2Int>();
            foreach(var key in selection.Keys)
            {
                if(!t.TrySample(key.x,key.y,out _,out _))continue;
                if(settings.quickPaint)t.SetSample(key.x,key.y,ground:settings.quickPaint.ground,grass:settings.quickPaint.grass);
                for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++)ring.Add(key+new Vector2Int(dx,dz));
            }
            int wall=settings.quickPaint?settings.quickPaint.wall:settings.sculptWall>=0?settings.sculptWall:t.defaultWall;
            foreach(var key in ring)t.SetSample(key.x,key.y,wall:wall);
        }
        // Godot ease(x, curve), including the -1 sentinel used by Bridge for linear.
        public static float BridgeProgress(float progress,float curve)
        {
            progress=Mathf.Clamp01(progress);if(curve==-1)return progress;
            if(curve>0)return curve<1?1-Mathf.Pow(1-progress,1/curve):Mathf.Pow(progress,curve);
            if(curve<0)return progress<.5f?Mathf.Pow(progress*2,-curve)*.5f:1-Mathf.Pow((1-progress)*2,-curve)*.5f;
            return 0;
        }
        public static bool Bridge(MeshTerrain t,Dictionary<Vector2Int,float> selection,Vector3 start,Vector3 end,TerrainBrushSettings settings)
        {
            using var lookup=t.UseChunkLookup();
            var a=new Vector2(start.x,start.z);var delta=new Vector2(end.x-start.x,end.z-start.z);float length=delta.sqrMagnitude;
            int count=0;foreach(var p in selection.Keys)if(t.TrySample(p.x,p.y,out _,out _))count++;
            if(count<3||length<.25f)return false;
            PaintSculpt(t,selection,settings);
            foreach(var key in selection.Keys)
            {
                if(!t.TrySample(key.x,key.y,out _,out _))continue;
                var p=new Vector2(key.x*t.cellSize.x,key.y*t.cellSize.y);float u=Mathf.Clamp01(Vector2.Dot(p-a,delta)/length);
                t.SetSample(key.x,key.y,Mathf.Lerp(start.y,end.y,BridgeProgress(u,settings.bridgeEase)));
            }
            return true;
        }
    }
}
