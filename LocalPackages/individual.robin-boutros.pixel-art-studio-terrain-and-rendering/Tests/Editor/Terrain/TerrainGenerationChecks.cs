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
    public static class TerrainGenerationChecks
    {
        [MenuItem("Tools/Terrain Authoring/Run Burst Generation Checks")]
        public static void Run()
        {
            TerrainValidation.Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play Mode before generation checks.");
            var original = SceneManager.GetActiveScene(); Scene scene = default; var mode = TerrainGeneration.ExecutionMode;
            try
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive); SceneManager.SetActiveScene(scene);
                CheckCells(); CheckMeshes(); CheckGrass();
                TerrainValidation.Require(TerrainPerformance.NativeBytes == 0, "Native buffers leaked.");
                File.WriteAllText("Temp/TerrainGenerationChecks.txt", "PASS " + DateTime.UtcNow.ToString("O") + "; 572 native cell fixtures; independent mesh/material/normal oracle in all shapes/blends/execution modes; grass contact/masks/colors/stable IDs/normals; old and extended grass payloads; Play Mode stopped: " + !EditorApplication.isPlaying);
            }
            catch (Exception error) { File.WriteAllText("Temp/TerrainGenerationChecks.txt", "FAIL " + error); throw; }
            finally { TerrainGeneration.ExecutionMode = mode; if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true); if (original.IsValid()) SceneManager.SetActiveScene(original); }
        }
        static void CheckCells()
        {
            using var reader = new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/Cells.bytes"));
            int count = reader.ReadInt32(); TerrainValidation.Require(count == 572, "Cell fixture count.");
            for (int j = 0; j < count; j++)
            {
                var cell = new TerrainCellKernel(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()); cell.Generate();
                int n = reader.ReadInt32(); TerrainValidation.Require(n == cell.vertices.Length, "Native cell count " + j);
                for (int i = 0; i < n; i++)
                {
                    var p = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()); var uv = new Vector2(reader.ReadSingle(), reader.ReadSingle()); bool floor = reader.ReadBoolean();
                    var v = cell.vertices[i]; TerrainValidation.Require(Vector3.Distance(p, v.position) < .0001f && Vector2.Distance(uv, v.edge) < .0001f && floor == (v.floor != 0), "Native topology differs at " + j + ":" + i);
                }
            }
        }
        static void CheckMeshes()
        {
            var t = new GameObject("Native mesh oracle").AddComponent<MeshTerrain>(); t.samplesX = 7; t.samplesZ = 5; t.cellSize = new Vector2(1.5f, .75f); t.grassEnabled = false; t.collision = false;
            var source = t.AddChunk(new Vector2Int(-2, 3)); var expected = new Mesh(); var actual = new Mesh();
            try
            {
                var random = new System.Random(1947);
                for (int i = 0; i < source.heights.Length; i++) { source.heights[i] = (float)random.NextDouble() * 8 - 4; source.ground[i] = (byte)random.Next(16); source.walls[i] = (byte)random.Next(16); }
                foreach (TerrainShape shape in Enum.GetValues(typeof(TerrainShape))) foreach (TerrainBlend blend in Enum.GetValues(typeof(TerrainBlend)))
                {
                    source.shape = shape; t.blendMode = blend; TerrainReferenceMesher.Build(t, source, expected);
                    foreach (var execution in new[] { TerrainExecutionMode.Managed, TerrainExecutionMode.Burst, TerrainExecutionMode.Parallel })
                    {
                        TerrainGeneration.ExecutionMode = execution; TerrainMesher.Build(t, source, actual);
                        TerrainValidation.Require(expected.vertexCount == actual.vertexCount && expected.triangles.SequenceEqual(actual.triangles), "Mesh topology " + shape + "/" + blend + "/" + execution);
                        var ep = expected.vertices; var ap = actual.vertices; var en = expected.normals; var an = actual.normals; var ec = expected.colors; var ac = actual.colors;
                        for (int i = 0; i < ep.Length; i++) TerrainValidation.Require(Vector3.Distance(ep[i], ap[i]) < .0001f && Vector3.Distance(en[i], an[i]) < .0001f && Vector4.Distance(ec[i], ac[i]) < .0001f, "Independent position/normal/color oracle at " + i + " " + execution);
                        for (int channel = 0; channel < 6; channel++)
                        {
                            var ev = new List<Vector4>(); var av = new List<Vector4>(); expected.GetUVs(channel, ev); actual.GetUVs(channel, av);
                            TerrainValidation.Require(ev.Count == av.Count, "UV count");
                            for (int i = 0; i < ev.Count; i++) TerrainValidation.Require(Vector4.Distance(ev[i], av[i]) < .0001f, "Independent material/UV channel " + channel + " vertex " + i + " " + execution);
                        }
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(expected); UnityEngine.Object.DestroyImmediate(actual); UnityEngine.Object.DestroyImmediate(t.gameObject); }
        }
        static void CheckGrass()
        {
            var t = new GameObject("Native grass contact").AddComponent<MeshTerrain>(); t.samplesX = t.samplesZ = 5; t.cellSize = Vector2.one; t.collision = false;
            var palette = ScriptableObject.CreateInstance<TerrainPalette>(); t.palette = palette;
            palette.grassColorImages[0] = new TerrainTextureReadback { width = 2, height = 2, srgbPixels = new byte[] { 32, 64, 128, 255, 255, 0, 64, 255, 128, 32, 255, 255, 0, 255, 128, 255 } };
            var source = t.AddChunk(Vector2Int.zero); source.shape = TerrainShape.Spherical;
            for (int z = 0; z < 5; z++) for (int x = 0; x < 5; x++) source.heights[z * 5 + x] = x * .05f + z * z * .01f;
            try
            {
                TerrainGeneration.ExecutionMode = TerrainExecutionMode.Managed; TerrainPersistence.Reconcile(t);
                var chunk = t.Cache.chunks[0]; var first = chunk.grass.ToArray();
                TerrainGeneration.ExecutionMode = TerrainExecutionMode.Parallel; TerrainGrass.Generate(t, source, chunk);
                TerrainValidation.Require(first.Length > 0 && first.Length == chunk.grass.Count && first.Select(g => g.index).SequenceEqual(chunk.grass.Select(g => g.index)), "Grass order/IDs differ across execution modes.");
                for (int i = 0; i < first.Length; i++)
                {
                    var g = chunk.grass[i]; TerrainValidation.Require(Vector3.Distance(g.position, first[i].position) < .0001f, "Grass must be deterministic across execution modes.");
                    TerrainValidation.Require(TerrainSurfacePicker.Raycast(t, new Ray(g.position + Vector3.up * 20, Vector3.down), out var hit) && Vector3.Distance(hit, g.position) < .0001f, "Grass root is off the emitted surface.");
                    TerrainValidation.Require(Mathf.Abs(g.normal.magnitude - 1) < .0001f && Mathf.Abs(g.shadingNormal.magnitude - 1) < .0001f, "Grass needs valid geometric and shading normals.");
                    TerrainValidation.Require(Vector4.Distance(g.color, TerrainGrass.SampleColor(t, g.position, g.style)) < .0001f, "Grass texture sampling/sRGB conversion changed.");
                }
                var payload = ScriptableObject.CreateInstance<TerrainGrassPayload>();
                try
                {
                    payload.WriteInstances(chunk.grass); var restored = payload.ReadInstances();
                    TerrainValidation.Require(restored.Select(g => g.shadingNormal).SequenceEqual(chunk.grass.Select(g => g.shadingNormal)), "Surface normals must survive payload roundtrip.");
                    var serialized = new SerializedObject(payload); serialized.FindProperty("surfaceNormals").arraySize = 0; serialized.ApplyModifiedPropertiesWithoutUndo();
                    TerrainValidation.Require(payload.ReadInstances().Select(g => g.normal).SequenceEqual(chunk.grass.Select(g => g.normal)), "Old 46-byte grass payloads must remain readable.");
                }
                finally { UnityEngine.Object.DestroyImmediate(payload); }
                source.grass[0] = GrassRule.Disabled; TerrainGrass.Generate(t, source, chunk);
                TerrainValidation.Require(chunk.grass.All(g => g.position.x >= 1 || g.position.z >= 1), "Disabled mask leaked grass.");
                Array.Fill(source.ground, (byte)15); TerrainGrass.Generate(t, source, chunk); TerrainValidation.Require(chunk.grass.Count == 0, "Automatic void grew grass.");
                source.grass[0] = GrassRule.Forced; TerrainGrass.Generate(t, source, chunk);
                TerrainValidation.Require(chunk.grass.Count == 9 && chunk.grass.All(g => g.forced && g.style == 5), "Forced void fallback failed.");
            }
            finally { UnityEngine.Object.DestroyImmediate(t.gameObject); UnityEngine.Object.DestroyImmediate(palette); }
        }
    }
}
