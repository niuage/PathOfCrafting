using System;
using System.Diagnostics;

namespace TerrainAuthoring.Editor
{
    /// <summary>A completed operation's exclusive phase timings and committed prefab changes.</summary>
    [Serializable]
    public sealed class TerrainScatterMetrics
    {
        public bool Succeeded, RolledBack;
        public string Error;
        public double TotalMs, ReconcileMs, SurfaceMs, InputsGeometryMs, ObstaclesMs, EligibilityMs, SpacingMs, SignatureMs, HierarchyScanMs, ApplyMs;
        public int Candidates, Placements, Created, Changed, Unchanged, Destroyed;
        public int AttemptedCreated, AttemptedChanged, AttemptedDestroyed;
        public int SurfaceCacheHits, SurfaceCacheMisses, EligibilityCacheHits, EligibilityCacheMisses;
        public bool UsedBurstSpacing;
        public int TotalTiles, RecomputedTiles, ReusedTiles, EligibleCandidates, SpacingTargets, SpacingCompetitors;
        public bool IncrementalSolve;
    }

    /// <summary>Editor operation profiling. Timing scopes are exclusive, including nested scopes.</summary>
    public static class TerrainScatterPerformance
    {
        public enum Phase { Reconcile, Surface, InputsGeometry, Obstacles, Eligibility, Spacing, Signature, HierarchyScan, Apply }
        static Operation current;
        public static TerrainScatterMetrics LastMetrics { get; private set; }
        internal static TerrainScatterMetrics Current=>current?.Metrics;
        internal static Operation Begin()
        {
            if(current!=null)throw new InvalidOperationException("A scatter measurement is already in progress.");
            return current=new Operation();
        }
        internal static TimingScope Measure(Phase phase)=>new TimingScope(current,(int)phase);
        internal readonly struct TimingScope : IDisposable
        {
            readonly Operation operation;
            readonly int previous;
            internal TimingScope(Operation operation,int phase)
            {this.operation=operation;previous=operation==null?-1:operation.Switch(phase);}
            public void Dispose(){operation?.Switch(previous);}
        }
        internal sealed class Operation : IDisposable
        {
            internal readonly TerrainScatterMetrics Metrics=new TerrainScatterMetrics();
            readonly long started=Stopwatch.GetTimestamp();
            readonly long[] ticks=new long[9];
            long phaseStarted;
            int phase=-1;
            bool completed;
            internal int Switch(int next)
            {
                long now=Stopwatch.GetTimestamp();
                if(phase>=0)ticks[phase]+=now-phaseStarted;
                int previous=phase;phase=next;phaseStarted=now;return previous;
            }
            internal void Complete(bool succeeded,string error=null,bool rolledBack=false)
            {
                if(completed)return;
                Switch(-1);completed=true;
                double milliseconds=1000.0/Stopwatch.Frequency;
                Metrics.TotalMs=(Stopwatch.GetTimestamp()-started)*milliseconds;
                Metrics.ReconcileMs=ticks[0]*milliseconds;Metrics.SurfaceMs=ticks[1]*milliseconds;Metrics.InputsGeometryMs=ticks[2]*milliseconds;
                Metrics.ObstaclesMs=ticks[3]*milliseconds;Metrics.EligibilityMs=ticks[4]*milliseconds;Metrics.SpacingMs=ticks[5]*milliseconds;
                Metrics.SignatureMs=ticks[6]*milliseconds;Metrics.HierarchyScanMs=ticks[7]*milliseconds;Metrics.ApplyMs=ticks[8]*milliseconds;
                Metrics.Succeeded=succeeded;Metrics.Error=error;Metrics.RolledBack=rolledBack;
                Metrics.AttemptedCreated=Metrics.Created;Metrics.AttemptedChanged=Metrics.Changed;Metrics.AttemptedDestroyed=Metrics.Destroyed;
                if(!succeeded){Metrics.Created=0;Metrics.Changed=0;Metrics.Destroyed=0;Metrics.Unchanged=0;}
                LastMetrics=Metrics;
                if(ReferenceEquals(current,this))current=null;
            }
            public void Dispose(){if(!completed)Complete(false,"Scatter operation did not complete.");}
        }
    }
}
