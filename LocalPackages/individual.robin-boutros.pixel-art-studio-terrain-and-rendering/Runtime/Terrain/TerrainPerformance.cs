using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Unity.Profiling;

namespace TerrainAuthoring
{
    public enum TerrainWorkPhase { ChunkCreation, Selection, SampleChanges, Hashing, Reconcile, Meshing, Normals, Grass, Collider, GrassBatches, Picking }

    // Timings are inclusive. Capture is opt-in; profiler markers remain available normally.
    public static class TerrainPerformance
    {
        static readonly long[] ticks = new long[Enum.GetValues(typeof(TerrainWorkPhase)).Length];
        static readonly int[] calls = new int[ticks.Length];
        static readonly ProfilerMarker[] markers = CreateMarkers();
        public static bool Capturing { get; private set; }
        public static long NativeBytes { get; private set; }
        public static long PeakNativeBytes { get; private set; }
        public static long NativeResidentBytes { get; private set; }
        internal static void ResidentAllocated(long bytes) { NativeResidentBytes += bytes; }
        internal static void ResidentReleased(long bytes) { NativeResidentBytes -= bytes; }
        static ProfilerMarker[] CreateMarkers()
        {
            var result = new ProfilerMarker[ticks.Length];
            for (int i = 0; i < result.Length; i++) result[i] = new ProfilerMarker("Terrain." + (TerrainWorkPhase)i);
            return result;
        }
        public static void BeginCapture()
        {
            Array.Clear(ticks, 0, ticks.Length); Array.Clear(calls, 0, calls.Length);
            PeakNativeBytes = NativeBytes; Capturing = true;
        }
        public static string EndCapture()
        {
            Capturing = false; var report = new StringBuilder();
            for (int i = 0; i < ticks.Length; i++) if (calls[i] > 0)
                report.Append((TerrainWorkPhase)i).Append('=').Append((ticks[i] * 1000.0 / Stopwatch.Frequency).ToString("F2", CultureInfo.InvariantCulture)).Append("ms/").Append(calls[i]).Append(" calls; ");
            return report.Append("tracked native peak=").Append(PeakNativeBytes).Append(" bytes; picking resident=").Append(NativeResidentBytes).Append(" bytes").ToString();
        }
        // Only buffers owned by the optimized terrain pipeline are counted, not Unity/GPU allocations.
        internal static void NativeAllocated(long bytes) { NativeBytes += bytes; PeakNativeBytes = Math.Max(PeakNativeBytes, NativeBytes); }
        internal static void NativeReleased(long bytes) { NativeBytes -= bytes; }
        public static Sample Measure(TerrainWorkPhase phase) => new Sample(phase);
        public readonly struct Sample : IDisposable
        {
            readonly int phase;
            readonly bool capture;
            readonly long start;
            public Sample(TerrainWorkPhase phase)
            {
                this.phase = (int)phase; capture = Capturing; start = capture ? Stopwatch.GetTimestamp() : 0;
                markers[this.phase].Begin();
            }
            public void Dispose()
            {
                markers[phase].End();
                if (capture) { ticks[phase] += Stopwatch.GetTimestamp() - start; calls[phase]++; }
            }
        }
    }
}
