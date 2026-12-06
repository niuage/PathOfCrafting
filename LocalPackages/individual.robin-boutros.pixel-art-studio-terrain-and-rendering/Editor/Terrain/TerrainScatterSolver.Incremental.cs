using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    public static partial class TerrainScatterSolver
    {
        internal static bool ForceFullSolve;
        static readonly Dictionary<TerrainScatterOwner,SolveState> completedSolves=new Dictionary<TerrainScatterOwner,SolveState>();
        static TerrainScatterSolver()
        {
            Undo.undoRedoPerformed+=ForgetAll;
            AssemblyReloadEvents.beforeAssemblyReload+=ForgetAll;
            EditorSceneManager.sceneClosed+=scene=>ForgetAll();
            EditorApplication.projectChanged+=ForgetAll;
            EditorApplication.playModeStateChanged+=state=>ForgetAll();
        }
        internal static void Commit(TerrainScatterOwner owner,Result prepared)
        {
            if(!owner||prepared?.NextState==null)return;
            completedSolves[owner]=prepared.NextState;
            var dead=completedSolves.Keys.Where(key=>!key).ToArray();foreach(var key in dead)completedSolves.Remove(key);
        }
        internal static void Forget(TerrainScatterOwner owner){if(!ReferenceEquals(owner,null))completedSolves.Remove(owner);}
        internal static void ForgetAll()=>completedSolves.Clear();

        internal sealed class SolveState
        {
            internal string Global;
            internal readonly Dictionary<TileKey,TileState> Tiles=new Dictionary<TileKey,TileState>();
            internal readonly Dictionary<string,RegionSnapshot> Regions=new Dictionary<string,RegionSnapshot>(StringComparer.Ordinal);
            internal Dictionary<Vector2Int,string> SurfaceKeys,SourceHashes;
            internal Dictionary<Vector2Int,ChunkSource> ChunkSources;
            internal Dictionary<Vector2Int,Rect> SurfaceBounds;
            internal Dictionary<EntityId,Bounds> Obstacles;
            internal TerrainScatterObstacles ObstacleSnapshot;
            internal Dictionary<Vector2Int,byte[]> Exclusion;
            internal float MaxRadius,MaxOffset;
            internal readonly List<Placement> Accepted=new List<Placement>();
        }
        internal sealed class ChunkSource
        {
            internal string Hash;
            internal TerrainShape Shape;
            internal int SamplesX,SamplesZ;
            internal Vector2 CellSize;
            internal float[] Heights;
            internal byte[] Ground,Walls;
            internal GrassRule[] Grass;
        }
        internal readonly struct TileKey : IEquatable<TileKey>
        {
            internal readonly string Region;
            internal readonly int X,Z;
            internal TileKey(string region,int x,int z){Region=region;X=x;Z=z;}
            public bool Equals(TileKey other)=>X==other.X&&Z==other.Z&&Region==other.Region;
            public override bool Equals(object other)=>other is TileKey key&&Equals(key);
            public override int GetHashCode(){unchecked{return ((Region.GetHashCode()*397)^X)*397^Z;}}
            internal Rect Bounds=>new Rect(X*TileSize,Z*TileSize,TileSize,TileSize);
        }
        internal sealed class TileState
        {
            internal int Candidates,SurfaceRejected,FilterRejected,ObstacleRejected;
            internal long Comparisons;
            internal readonly List<Placement> Eligible=new List<Placement>();
        }
        internal sealed class RegionSnapshot
        {
            internal TerrainScatterRegion Region;
            internal string Settings;
            internal Rect Bounds;
            internal Dictionary<Vector2Int,byte[]> Mask;
            internal CurveSnapshot[] Curves;
            internal bool Closed;
        }
        internal readonly struct CurveSnapshot
        {
            internal readonly Vector3 A,B,C,D;
            internal CurveSnapshot(Vector3 a,Vector3 b,Vector3 c,Vector3 d){A=a;B=b;C=c;D=d;}
            internal bool Same(CurveSnapshot other)=>A.Equals(other.A)&&B.Equals(other.B)&&C.Equals(other.C)&&D.Equals(other.D);
            internal Rect Bounds=>Rect.MinMaxRect(Mathf.Min(A.x,B.x,C.x,D.x),Mathf.Min(A.z,B.z,C.z,D.z),Mathf.Max(A.x,B.x,C.x,D.x),Mathf.Max(A.z,B.z,C.z,D.z));
        }

        static Result PrepareIncremental(TerrainScatterOwner owner,TerrainScatterSurface surface,List<RegionInput> inputs,int estimated,TerrainScatterObstacles obstacles)
        {
            SolveState next,previous;bool full;float radius,offset;var dirty=new List<Rect>();
            using(TerrainScatterPerformance.Measure(TerrainScatterPerformance.Phase.InputsGeometry))
            {
            completedSolves.TryGetValue(owner,out previous);
            next=new SolveState{Global=TerrainScatterFingerprint.GlobalSettings(owner),SurfaceKeys=surface.GetDependencyKeys(),SurfaceBounds=surface.GetSupportBounds(),SourceHashes=SourceHashes(owner.Terrain),Obstacles=new Dictionary<EntityId,Bounds>(obstacles.SourceBounds),ObstacleSnapshot=obstacles,Exclusion=CaptureMask(owner.ExclusionMask)};
            next.ChunkSources=CaptureChunkSources(owner.Terrain,next.SourceHashes,previous?.ChunkSources);
            foreach(var input in inputs)
            {
                next.Regions.Add(input.Region.LayoutId,CaptureRegion(input));
                foreach(var entry in input.Entries){next.MaxRadius=Mathf.Max(next.MaxRadius,entry.Radius*entry.Scale.y);next.MaxOffset=Mathf.Max(next.MaxOffset,Mathf.Abs(entry.GroundOffset));}
            }
            obstacles.TryReuseIndex(previous?.ObstacleSnapshot);
            full=ForceFullSolve||previous==null||previous.Global!=next.Global;
            radius=Mathf.Max(previous?.MaxRadius??0,next.MaxRadius);offset=Mathf.Max(previous?.MaxOffset??0,next.MaxOffset);
            if(!Finite(radius)||!Finite(offset)||!Finite(radius*4+offset))full=true;
            if(!full)
            {
                DiffSurface(previous,next,dirty,ref full);
                DiffRegions(previous,next,dirty);
                DiffMask(previous.Exclusion,next.Exclusion,dirty);
                DiffObstacles(previous.Obstacles,next.Obstacles,dirty,radius+offset);
            }
            }
            var result=new Result{Candidates=estimated,NextState=next};
            var eligible=new List<Placement>();var frontier=new List<Rect>();
            var prefabBounds=new Dictionary<GameObject,Bounds>();long comparisons=0;int reused=0,recomputed=0;
            using(TerrainScatterPerformance.Measure(TerrainScatterPerformance.Phase.Eligibility))
            {
                foreach(var input in inputs)
                for(int z=input.Z0;z<=input.Z1;z++)for(int x=input.X0;x<=input.X1;x++)
                {
                    var key=new TileKey(input.Region.LayoutId,x,z);
                    TileState tile;
                    if(!full&&previous.Tiles.TryGetValue(key,out tile)&&!TouchesAny(key.Bounds,dirty))reused++;
                    else
                    {
                        tile=EvaluateTile(owner,surface,input,x,z,prefabBounds,obstacles,ref comparisons);recomputed++;frontier.Add(key.Bounds);
                    }
                    next.Tiles.Add(key,tile);eligible.AddRange(tile.Eligible);
                    result.SurfaceRejected+=tile.SurfaceRejected;result.FilterRejected+=tile.FilterRejected;result.ObstacleRejected+=tile.ObstacleRejected;
                }
                if(previous!=null)foreach(var pair in previous.Tiles)if(!next.Tiles.ContainsKey(pair.Key))frontier.Add(pair.Key.Bounds);
            }
            var metrics=TerrainScatterPerformance.Current;
            if(metrics!=null)
            {
                metrics.IncrementalSolve=!full;metrics.TotalTiles=next.Tiles.Count;metrics.RecomputedTiles=recomputed;metrics.ReusedTiles=reused;
                metrics.EligibilityCacheHits=reused;metrics.EligibilityCacheMisses=recomputed;metrics.EligibleCandidates=eligible.Count;
            }
            using(TerrainScatterPerformance.Measure(TerrainScatterPerformance.Phase.Spacing))
            {
                if(full||frontier.Count>Math.Max(16,next.Tiles.Count/2))SolveSpacing(owner,eligible,comparisons,result,null);
                else if(frontier.Count==0)result.Placements.AddRange(previous.Accepted);
                else
                {
                    // Priority thinning compares against every eligible higher-priority candidate,
                    // including suppressed ones. Acceptance has finite support: it never cascades
                    // through accepted winners. Include old/new offsets and radii in both frontiers.
                    var targets=frontier.Select(rect=>Expand(rect,offset+radius*2)).ToList();
                    var halo=targets.Select(rect=>Expand(rect,radius*2)).ToList();
                    var competitors=new List<Placement>();
                    foreach(var p in eligible)if(ContainsAny(p.Position,halo))competitors.Add(p);
                    foreach(var p in previous.Accepted)if(!ContainsAny(p.Position,targets))result.Placements.Add(p);
                    SolveSpacing(owner,competitors,comparisons,result,targets);
                }
                Require(result.Placements.Count<=owner.InstanceBudget,"Managed instance budget exceeded. Reduce density or increase Instance Budget.");
                result.SpacingRejected=eligible.Count-result.Placements.Count;
                result.Placements.Sort((a,b)=>string.CompareOrdinal(a.Key,b.Key));next.Accepted.AddRange(result.Placements);
            }
            return result;
        }
        static void SolveSpacing(TerrainScatterOwner owner,List<Placement> eligible,long comparisons,Result result,List<Rect> targets)
        {
            var order=Enumerable.Range(0,eligible.Count).ToArray();Array.Sort(order,(a,b)=>string.CompareOrdinal(eligible[a].Key,eligible[b].Key));
            var candidates=new TerrainScatterSpacing.Candidate[eligible.Count];int targetCount=0;
            for(int rank=0;rank<order.Length;rank++)
            {
                int i=order[rank];var p=eligible[i];
                candidates[i]=new TerrainScatterSpacing.Candidate{X=p.Position.x,Z=p.Position.z,Radius=p.Radius,Priority=p.Priority,KeyRank=rank};
                if(targets==null||ContainsAny(p.Position,targets))targetCount++;
            }
            var spaced=TerrainScatterSpacing.Solve(candidates,owner.ComparisonBudget,comparisons,SpacingExecution);
            var metrics=TerrainScatterPerformance.Current;if(metrics!=null){metrics.UsedBurstSpacing=spaced.Execution==TerrainScatterSpacing.Execution.Burst;metrics.SpacingTargets=targetCount;metrics.SpacingCompetitors=eligible.Count;}
            for(int i=0;i<eligible.Count;i++)if(spaced.Accepted[i]&&(targets==null||ContainsAny(eligible[i].Position,targets)))result.Placements.Add(eligible[i]);
        }

        static TileState EvaluateTile(TerrainScatterOwner owner,TerrainScatterSurface surface,RegionInput input,int x,int z,Dictionary<GameObject,Bounds> prefabBounds,TerrainScatterObstacles obstacles,ref long comparisons)
        {
            var tile=new TileState();long before=comparisons;int count=TileCount(input,x,z);tile.Candidates=count;
            for(int ordinal=0;ordinal<count;ordinal++)
            {
                var r=input.Region;ulong H(ulong channel)=>CandidateHash(r.LayoutId,r.Seed,x,z,ordinal,channel);
                var point=new Vector2((x+(float)Unit(H(1)))*TileSize,(z+(float)Unit(H(2)))*TileSize);
                float influence=input.Geometry.Sample(point)*(1-(owner.ExclusionMask==null?0:owner.ExclusionMask.Sample(point)));
                if(Unit(H(3))>=Mathf.Clamp01(influence)){tile.FilterRejected++;continue;}
                double choice=Unit(H(4))*input.Weight;var entry=input.Entries[input.Entries.Length-1];foreach(var option in input.Entries){choice-=option.Weight;if(choice<0){entry=option;break;}}
                if(!surface.TryProject(point,out var hit)){tile.SurfaceRejected++;continue;}
                float slope=Vector3.Angle(Vector3.up,hit.Normal);
                if(slope<entry.Slope.x||slope>entry.Slope.y||(entry.LimitHeight&&(hit.Position.y<entry.Height.x||hit.Position.y>entry.Height.y))||(entry.MaterialSlots&(1<<hit.MaterialSlot))==0){tile.FilterRejected++;continue;}
                float multiplier=Range(entry.Scale,H(5)),yaw=Range(entry.Yaw,H(6)),tilt=Range(entry.Tilt,H(7)),axis=(float)Unit(H(8))*360;
                var rotation=Quaternion.Slerp(Quaternion.identity,Quaternion.FromToRotation(Vector3.up,hit.Normal),entry.Alignment)*Quaternion.AngleAxis(yaw,Vector3.up)*Quaternion.AngleAxis(tilt,Quaternion.AngleAxis(axis,Vector3.up)*Vector3.right)*entry.Prefab.transform.localRotation;
                var p=new Placement{Region=r,Entry=entry,Key=r.LayoutId+":"+x+":"+z+":"+ordinal,Position=hit.Position+hit.Normal*entry.GroundOffset,Rotation=rotation,Scale=entry.Prefab.transform.localScale*multiplier,Radius=entry.Radius*multiplier,Priority=H(9)};
                if(!prefabBounds.TryGetValue(entry.Prefab,out var localBounds))prefabBounds[entry.Prefab]=localBounds=TerrainScatterCache.GetPrefabBounds(entry.Prefab);
                var actual=TerrainScatterObstacles.TransformBounds(Matrix4x4.TRS(p.Position,p.Rotation,p.Scale),localBounds);
                float minY=actual.min.y,maxY=actual.max.y;
                if(entry.OverrideVerticalBounds){minY=p.Position.y+entry.VerticalBounds.x*multiplier;maxY=p.Position.y+entry.VerticalBounds.y*multiplier;}
                Require(Finite(minY)&&Finite(maxY),"Prefab placement bounds are nonfinite. Correct its bounds or scale settings.");
                p.Bounds=new Bounds(new Vector3(p.Position.x,(minY+maxY)*.5f,p.Position.z),new Vector3(p.Radius*2,Mathf.Max(.001f,maxY-minY),p.Radius*2));
                if(obstacles.Intersects(p.Bounds,ref comparisons,owner.ComparisonBudget)){tile.ObstacleRejected++;continue;}
                tile.Eligible.Add(p);
            }
            tile.Comparisons=comparisons-before;return tile;
        }

        static RegionSnapshot CaptureRegion(RegionInput input)
        {
            var region=input.Region;var stamp=new StringBuilder();
            stamp.Append((int)region.Mode).Append('|').Append(region.Seed).Append('|').Append(region.DensityMultiplier.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append('|').Append(region.Width.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append('|').Append(region.EdgeFalloff.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
            stamp.Append('|').Append(TerrainScatterAuthoring.MatrixKey(region.Owner.transform.worldToLocalMatrix*region.transform.localToWorldMatrix)).Append('|').Append(TerrainScatterFingerprint.Profile(region.Profile));
            foreach(var entry in input.Entries)
            {
                stamp.Append('|').Append(entry.Prefab.GetEntityId().GetRawData()).Append('|').Append(EditorUtility.GetDirtyCount(entry.Prefab)).Append('|').Append(TerrainScatterAuthoring.MatrixKey(entry.Prefab.transform.localToWorldMatrix));
                stamp.Append('|').Append(TerrainScatterAuthoring.BoundsKey(TerrainScatterCache.GetPrefabBounds(entry.Prefab)));
            }
            var result=new RegionSnapshot{Region=region,Settings=stamp.ToString(),Bounds=input.Geometry.Bounds};
            if(region.Mode==TerrainScatterMode.Brush)result.Mask=CaptureMask(region.Mask);
            else
            {
                var spline=region.Container.Spline;int count=spline.Closed?spline.Count:spline.Count-1;
                result.Closed=spline.Closed;result.Curves=new CurveSnapshot[count];var matrix=region.Owner.transform.worldToLocalMatrix*region.Container.transform.localToWorldMatrix;
                for(int i=0;i<count;i++){var curve=spline.GetCurve(i);result.Curves[i]=new CurveSnapshot(matrix.MultiplyPoint3x4((Vector3)curve.P0),matrix.MultiplyPoint3x4((Vector3)curve.P1),matrix.MultiplyPoint3x4((Vector3)curve.P2),matrix.MultiplyPoint3x4((Vector3)curve.P3));}
            }
            return result;
        }
        static Dictionary<Vector2Int,string> SourceHashes(MeshTerrain terrain)
        {
            var result=new Dictionary<Vector2Int,string>();if(terrain.Cache)foreach(var chunk in terrain.Cache.chunks)if(chunk!=null)result[chunk.coordinate]=chunk.sourceHash;return result;
        }
        static Dictionary<Vector2Int,ChunkSource> CaptureChunkSources(MeshTerrain terrain,Dictionary<Vector2Int,string> hashes,Dictionary<Vector2Int,ChunkSource> previous)
        {
            var result=new Dictionary<Vector2Int,ChunkSource>();
            foreach(var source in terrain.chunks)
            {
                if(source==null||result.ContainsKey(source.coordinate))continue;
                hashes.TryGetValue(source.coordinate,out var hash);
                if(!string.IsNullOrEmpty(hash)&&previous!=null&&previous.TryGetValue(source.coordinate,out var old)&&old.Hash==hash)
                {result.Add(source.coordinate,old);continue;}
                result.Add(source.coordinate,new ChunkSource{Hash=hash,Shape=source.shape,SamplesX=terrain.samplesX,SamplesZ=terrain.samplesZ,CellSize=terrain.cellSize,
                    Heights=source.heights==null?null:(float[])source.heights.Clone(),Ground=source.ground==null?null:(byte[])source.ground.Clone(),
                    Walls=source.walls==null?null:(byte[])source.walls.Clone(),Grass=source.grass==null?null:(GrassRule[])source.grass.Clone()});
            }
            return result;
        }
        static bool TryChangedSampleBounds(Vector2Int coordinate,ChunkSource before,ChunkSource after,out Rect dirty)
        {
            dirty=default;
            if(before==null||after==null||before.Shape!=after.Shape||before.SamplesX!=after.SamplesX||before.SamplesZ!=after.SamplesZ||!before.CellSize.Equals(after.CellSize))return false;
            int sx=after.SamplesX,sz=after.SamplesZ,count=sx*sz;
            if(sx<2||sz<2||before.Heights?.Length!=count||after.Heights?.Length!=count||before.Ground?.Length!=count||after.Ground?.Length!=count||before.Walls?.Length!=count||after.Walls?.Length!=count||before.Grass?.Length!=count||after.Grass?.Length!=count)return false;
            int minX=sx,minZ=sz,maxX=-1,maxZ=-1;
            for(int i=0;i<count;i++)
                if(!before.Heights[i].Equals(after.Heights[i])||before.Ground[i]!=after.Ground[i]||before.Walls[i]!=after.Walls[i]||before.Grass[i]!=after.Grass[i])
                {int x=i%sx,z=i/sx;minX=Math.Min(minX,x);minZ=Math.Min(minZ,z);maxX=Math.Max(maxX,x);maxZ=Math.Max(maxZ,z);}
            // Changed hashes without changed known samples indicate an unrecognized dependency: keep the chunk fallback.
            if(maxX<0)return false;
            // CountJob/EmitJob use four cell corners. Two cells conservatively include every affected
            // triangle/material/normal footprint without relying on edit-event notifications.
            int gx=coordinate.x*(sx-1),gz=coordinate.y*(sz-1);
            dirty=Rect.MinMaxRect((gx+minX-2)*after.CellSize.x,(gz+minZ-2)*after.CellSize.y,(gx+maxX+2)*after.CellSize.x,(gz+maxZ+2)*after.CellSize.y);
            return true;
        }
        static void DiffSurface(SolveState before,SolveState after,List<Rect> dirty,ref bool full)
        {
            foreach(var pair in after.SurfaceKeys)
            {
                if(before.SurfaceKeys.TryGetValue(pair.Key,out var old)&&old==pair.Value)continue;
                if(before.SurfaceKeys.ContainsKey(pair.Key)&&(!before.SourceHashes.TryGetValue(pair.Key,out var oldHash)||!after.SourceHashes.TryGetValue(pair.Key,out var newHash)||oldHash==newHash)){full=true;return;}
                if(before.ChunkSources.TryGetValue(pair.Key,out var oldSource)&&after.ChunkSources.TryGetValue(pair.Key,out var newSource)&&TryChangedSampleBounds(pair.Key,oldSource,newSource,out var sampleBounds))
                {dirty.Add(sampleBounds);continue;}
                if(before.SurfaceBounds.TryGetValue(pair.Key,out var b))dirty.Add(b);if(after.SurfaceBounds.TryGetValue(pair.Key,out var a))dirty.Add(a);
            }
            foreach(var pair in before.SurfaceKeys)if(!after.SurfaceKeys.ContainsKey(pair.Key)&&before.SurfaceBounds.TryGetValue(pair.Key,out var b))dirty.Add(b);
        }
        static void DiffRegions(SolveState before,SolveState after,List<Rect> dirty)
        {
            foreach(var pair in after.Regions)
            {
                var current=pair.Value;
                if(!before.Regions.TryGetValue(pair.Key,out var previous)){dirty.Add(current.Bounds);continue;}
                if(previous.Region!=current.Region||previous.Settings!=current.Settings)
                {dirty.Add(previous.Bounds);dirty.Add(current.Bounds);continue;}
                if(current.Region.Mode==TerrainScatterMode.Brush){DiffMask(previous.Mask,current.Mask,dirty);continue;}
                if(previous.Curves.Length!=current.Curves.Length||previous.Closed!=current.Closed)
                {dirty.Add(previous.Bounds);dirty.Add(current.Bounds);continue;}
                for(int i=0;i<current.Curves.Length;i++)if(!previous.Curves[i].Same(current.Curves[i]))
                {
                    if(current.Region.Mode==TerrainScatterMode.FilledLoop){dirty.Add(previous.Bounds);dirty.Add(current.Bounds);break;}
                    dirty.Add(Expand(previous.Curves[i].Bounds,current.Region.Width*.5f));dirty.Add(Expand(current.Curves[i].Bounds,current.Region.Width*.5f));
                }
            }
            foreach(var pair in before.Regions)if(!after.Regions.ContainsKey(pair.Key))dirty.Add(pair.Value.Bounds);
        }
        static Dictionary<Vector2Int,byte[]> CaptureMask(TerrainScatterMask mask)
        {
            var result=new Dictionary<Vector2Int,byte[]>();if(mask!=null)foreach(var tile in mask.Tiles)if(tile!=null)result[tile.Coordinate]=tile.Samples==null?null:(byte[])tile.Samples.Clone();return result;
        }
        static void DiffMask(Dictionary<Vector2Int,byte[]> before,Dictionary<Vector2Int,byte[]> after,List<Rect> dirty)
        {
            foreach(var pair in after)if(!before.TryGetValue(pair.Key,out var bytes)||!SameBytes(bytes,pair.Value))dirty.Add(MaskBounds(pair.Key));
            foreach(var pair in before)if(!after.ContainsKey(pair.Key))dirty.Add(MaskBounds(pair.Key));
        }
        static bool SameBytes(byte[] a,byte[] b)
        {if(ReferenceEquals(a,b))return true;if(a==null||b==null||a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
        static Rect MaskBounds(Vector2Int tile)
        {
            float size=TerrainScatterMask.TileSize*TerrainScatterMask.Spacing;
            return Expand(new Rect(tile.x*size,tile.y*size,size,size),TerrainScatterMask.Spacing);
        }
        static void DiffObstacles(Dictionary<EntityId,Bounds> before,Dictionary<EntityId,Bounds> after,List<Rect> dirty,float expansion)
        {
            foreach(var pair in after)if(!before.TryGetValue(pair.Key,out var old)||!old.Equals(pair.Value))
            {if(before.ContainsKey(pair.Key))dirty.Add(Expand(XZ(old),expansion));dirty.Add(Expand(XZ(pair.Value),expansion));}
            foreach(var pair in before)if(!after.ContainsKey(pair.Key))dirty.Add(Expand(XZ(pair.Value),expansion));
        }
        static Rect XZ(Bounds bounds)=>Rect.MinMaxRect(bounds.min.x,bounds.min.z,bounds.max.x,bounds.max.z);
        static Rect Expand(Rect rect,float amount)
        {
            // Keep float rounding at large supported coordinates outside the exact competitor frontier.
            float padding=Mathf.Max(.001f,Mathf.Max(Mathf.Abs(rect.xMin),Mathf.Abs(rect.xMax),Mathf.Abs(rect.yMin),Mathf.Abs(rect.yMax))*1e-6f);
            amount+=padding;return Rect.MinMaxRect(rect.xMin-amount,rect.yMin-amount,rect.xMax+amount,rect.yMax+amount);
        }
        static bool Overlaps(Rect a,Rect b)=>a.xMin<=b.xMax&&a.xMax>=b.xMin&&a.yMin<=b.yMax&&a.yMax>=b.yMin;
        static bool TouchesAny(Rect rect,List<Rect> areas){foreach(var area in areas)if(Overlaps(rect,area))return true;return false;}
        static bool ContainsAny(Vector3 point,List<Rect> areas){foreach(var area in areas)if(point.x>=area.xMin&&point.x<=area.xMax&&point.z>=area.yMin&&point.z<=area.yMax)return true;return false;}
    }
}
