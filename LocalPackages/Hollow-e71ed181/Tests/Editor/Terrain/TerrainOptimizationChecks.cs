using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    public static class TerrainOptimizationChecks
    {
        [MenuItem("Tools/Terrain Authoring/Run Optimization Checks")]
        public static void Run()
        {
            TerrainValidation.Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play Mode before checks.");
            var original = SceneManager.GetActiveScene(); Scene fixture = default;
            try
            {
                fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive); SceneManager.SetActiveScene(fixture);
                CheckLookup(); CheckGrassInvalidation(); CheckGrassTransforms();
                File.WriteAllText("Temp/TerrainOptimizationChecks.txt", "PASS " + DateTime.UtcNow.ToString("O") + "; indexed sample precedence/seams/direct edits; no-op/local/settings/transform/removal/recovery/disable grass invalidation; independent matrix and slope/lighting-normal oracle; Play Mode stopped: " + !EditorApplication.isPlaying);
            }
            catch (Exception error) { File.WriteAllText("Temp/TerrainOptimizationChecks.txt", "FAIL " + error); throw; }
            finally { if (fixture.IsValid()) EditorSceneManager.CloseScene(fixture, true); if (original.IsValid()) SceneManager.SetActiveScene(original); }
        }
        static MeshTerrain Fixture()
        {
            var t = new GameObject("Optimization fixture").AddComponent<MeshTerrain>(); t.samplesX = t.samplesZ = 5; t.collision = false;
            return t;
        }
        static void CheckLookup()
        {
            var t = Fixture();
            try
            {
                foreach (var coordinate in new[] { Vector2Int.zero, Vector2Int.left, Vector2Int.down, new Vector2Int(-1, -1), Vector2Int.right }) t.AddChunk(coordinate);
                for (int z = -6; z <= 6; z++) for (int x = -6; x <= 10; x++)
                {
                    bool found = t.TrySample(x, z, out var expected, out int index);
                    using (t.UseChunkLookup())
                    {
                        bool actual = t.TrySample(x, z, out var chunk, out int sample);
                        TerrainValidation.Require(actual == found && chunk == expected && sample == index, "Indexed lookup changed sample precedence at " + new Vector2Int(x, z));
                    }
                }
                using (t.UseChunkLookup()) t.SetSample(0, 0, 7, 3, 4, GrassRule.Forced);
                foreach (var c in t.chunks.Take(4))
                {
                    int x = -c.coordinate.x * 4, z = -c.coordinate.y * 4, i = z * 5 + x;
                    TerrainValidation.Require(c.heights[i] == 7 && c.ground[i] == 3 && c.walls[i] == 4 && c.grass[i] == GrassRule.Forced, "Indexed writes must update all four shared corners.");
                }
                t.chunks.Reverse(); using (t.UseChunkLookup()) TerrainValidation.Require(t.TrySample(0, 0, out var c, out _) && c == t.chunks[1], "Direct chunk reorder must invalidate lookup precedence.");
                t.chunks[0].coordinate = new Vector2Int(20, 20);
                using (t.UseChunkLookup()) TerrainValidation.Require(t.Find(new Vector2Int(20, 20)) == t.chunks[0], "Direct coordinate changes must be indexed anew.");
            }
            finally { UnityEngine.Object.DestroyImmediate(t.gameObject); }
        }
        static void Prepare(TerrainGrassRenderer renderer)
            => typeof(TerrainGrassRenderer).GetMethod("Rebuild", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(renderer, null);
        static void CheckGrassInvalidation()
        {
            var t = Fixture(); var palette = ScriptableObject.CreateInstance<TerrainPalette>(); t.palette = palette;
            try
            {
                var source = t.AddChunk(Vector2Int.zero); t.AddChunk(Vector2Int.right); TerrainPersistence.Reconcile(t);
                var renderer = t.GetComponent<TerrainGrassRenderer>(); Prepare(renderer); int count = renderer.BatchRebuildCount;
                TerrainPersistence.Reconcile(t); Prepare(renderer); TerrainValidation.Require(renderer.BatchRebuildCount == count, "No-op reconciliation rebuilt grass batches.");
                source.heights[6] = .25f; TerrainPersistence.Reconcile(t); Prepare(renderer);
                TerrainValidation.Require(renderer.BatchRebuildCount == ++count, "Direct array edit must rebuild only the affected chunk.");
                t.grassSize *= 2; Prepare(renderer); count += 2; TerrainValidation.Require(renderer.BatchRebuildCount == count, "Grass size must refresh matrices/bounds.");
                t.transform.position = Vector3.one; Prepare(renderer); count += 2; TerrainValidation.Require(renderer.BatchRebuildCount == count, "Transform must refresh matrices/bounds.");
                t.chunks.RemoveAt(1); TerrainPersistence.Reconcile(t); Prepare(renderer);
                TerrainValidation.Require(renderer.BatchRebuildCount == count && renderer.InstanceCount == t.Cache.chunks[0].grass.Count, "Removing a chunk must remove its batches without rebuilding its neighbor.");
                t.Cache = null; TerrainPersistence.Reconcile(t); Prepare(renderer);
                TerrainValidation.Require(renderer.BatchRebuildCount == count, "Recovering the same cache must retain valid batches.");
                t.Cache.Release(); t.Cache = null; TerrainPersistence.Reconcile(t); Prepare(renderer);
                TerrainValidation.Require(renderer.BatchRebuildCount == count + 1, "Replacing a cache must rebuild batches from the new owner.");
                string hash=t.Cache.chunks[0].grassHash;uint revision=t.Cache.chunks[0].grassRevision;
                t.SetSurfaceTint(0,Color.red);t.appearance.grassBaseColors[0]=true;TerrainPersistence.Reconcile(t);Prepare(renderer);
                TerrainValidation.Require(t.Cache.chunks[0].grassHash==hash&&t.Cache.chunks[0].grassRevision==revision&&renderer.BatchRebuildCount==count+1,"Shader-only appearance changes must not regenerate grass or rebuild instance batches.");
                t.grassEnabled=false;TerrainPersistence.Reconcile(t);
                var cameraObject=new GameObject("Disabled grass check");
                try
                {
                    var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;
                    typeof(TerrainGrassRenderer).GetMethod("Draw",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(renderer,new object[]{default(UnityEngine.Rendering.ScriptableRenderContext),camera});
                    TerrainValidation.Require(renderer.BatchCount==0&&renderer.InstanceCount==0&&t.Cache.chunks[0].grass.Capacity==0,"Disabled grass must release batches and retained instance capacity.");
                }
                finally{UnityEngine.Object.DestroyImmediate(cameraObject);}
                t.grassEnabled=true;TerrainPersistence.Reconcile(t);Prepare(renderer);
                TerrainValidation.Require(renderer.InstanceCount>0,"Re-enabled grass must recover its batches.");
            }
            finally { UnityEngine.Object.DestroyImmediate(t.gameObject); UnityEngine.Object.DestroyImmediate(palette); }
        }
        static void CheckGrassTransforms()
        {
            var t=Fixture();var palette=ScriptableObject.CreateInstance<TerrainPalette>();t.palette=palette;
            try
            {
                t.AddChunk(new Vector2Int(-1,2));t.grassSize=new Vector2(.7f,1.8f);t.cellSize=new Vector2(1.25f,2.75f);TerrainPersistence.Reconcile(t);
                var renderer=t.GetComponent<TerrainGrassRenderer>();
                foreach(float scale in new[]{.5f,1f,3f})
                {
                    t.transform.SetPositionAndRotation(new Vector3(-11,8,23),Quaternion.Euler(13,52,-17));t.transform.localScale=Vector3.one*scale;Prepare(renderer);
                    var groups=(System.Collections.IDictionary)typeof(TerrainGrassRenderer).GetField("chunks",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(renderer);
                    foreach(System.Collections.DictionaryEntry group in groups)
                    {
                        var chunk=(TerrainCachedChunk)group.Key;var batches=(System.Collections.IList)group.Value.GetType().GetField("batches").GetValue(group.Value);
                        int first=0;
                        foreach(var batch in batches)
                        {
                            var matrices=(Matrix4x4[])batch.GetType().GetField("matrices").GetValue(batch);var normals=(Vector4[])batch.GetType().GetField("normals").GetValue(batch);
                            for(int i=0;i<matrices.Length;i++)
                            {
                                var grass=chunk.grass[first+i];var offset=new Vector3(chunk.coordinate.x*t.Stride.x*t.cellSize.x,0,chunk.coordinate.y*t.Stride.y*t.cellSize.y);
                                var bladeScale=new Vector3(t.grassSize.x*(t.cellSize.x+t.cellSize.y)/4,t.grassSize.y*(t.cellSize.x+t.cellSize.y)/4,1);
                                var expected=t.transform.localToWorldMatrix*Matrix4x4.TRS(grass.position+offset,Quaternion.identity,bladeScale);
                                for(int element=0;element<16;element++)TerrainValidation.Require(Mathf.Abs(matrices[i][element]-expected[element])<.0001f,"Optimized grass transform differs from TRS reference.");
                                var face=t.transform.TransformDirection(grass.normal).normalized;var lighting=t.transform.TransformDirection(grass.shadingNormal.sqrMagnitude>.5f?grass.shadingNormal:grass.normal).normalized;
                                TerrainValidation.Require(Vector3.Distance(normals[i],lighting)<.0001f&&Mathf.Abs(normals[i].w-face.y)<.0001f,"Grass shading and cliff normals must transform independently.");
                            }
                            first+=matrices.Length;
                        }
                    }
                }
            }
            finally{UnityEngine.Object.DestroyImmediate(t.gameObject);UnityEngine.Object.DestroyImmediate(palette);}
        }
    }
}
