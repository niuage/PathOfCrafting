using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    public static class TerrainGrassParityChecks
    {
        sealed class Source {public TerrainBlend mode;public float[] heights;public byte[] ground,walls;}
        public static void Run()
        {
            var inputs=new List<Source>();
            using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativeMaterials.bytes")))
            {
                int count=reader.ReadInt32();
                for(int i=0;i<count;i++)
                {
                    var source=new Source{mode=(TerrainBlend)reader.ReadInt32(),heights=new float[9],ground=new byte[9],walls=new byte[9]};
                    for(int j=0;j<9;j++)source.heights[j]=reader.ReadSingle();for(int j=0;j<9;j++)source.ground[j]=(byte)reader.ReadInt32();for(int j=0;j<9;j++)source.walls[j]=(byte)reader.ReadInt32();
                    for(int cell=0;cell<4;cell++){int vertices=reader.ReadInt32();reader.BaseStream.Position+=vertices*85;}inputs.Add(source);
                }
            }
            var palette=ScriptableObject.CreateInstance<TerrainPalette>();for(int i=0;i<15;i++)palette.slots[i].grass=i<6; // Native oracle only enables the original six grass styles.
            int originalDifferences=0,correctedCount=0;
            try
            {
                using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativeGrass.bytes")))
                {
                    int cases=reader.ReadInt32();TerrainValidation.Require(cases==90,"Native grass fixture count");
                    for(int fixture=0;fixture<cases;fixture++)
                    {
                        int index=reader.ReadInt32();var rule=(GrassRule)reader.ReadInt32();var input=inputs[index];var candidates=new Vector2[36];for(int i=0;i<36;i++)candidates[i]=new Vector2(reader.ReadSingle(),reader.ReadSingle());
                        var original=ReadInstances(reader);var expected=ReadInstances(reader);correctedCount+=expected.Count;
                        if(original.Count!=expected.Count||original.Any(o=>!expected.Any(e=>Vector3.Distance(o.position,e.position)<.0001f)))originalDifferences++;
                        var t=new GameObject("Native grass fixture").AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=3;t.cellSize=Vector2.one;t.palette=palette;t.blendMode=input.mode;t.collision=false;
                        try
                        {
                            var c=t.AddChunk(Vector2Int.zero);c.heights=input.heights;c.ground=input.ground;c.walls=input.walls;Array.Fill(c.grass,rule);
                            int n=0;var actual=new List<TerrainGrassInstance>();
                            for(int z=0;z<2;z++)for(int x=0;x<2;x++)
                            {
                                var cell=TerrainGrass.Cell(t,c,x,z);var materials=new TerrainMaterialAssignment(t,c,x,z);
                                for(int j=0;j<9;j++){var p=candidates[n++];if(TerrainGrass.TryCandidate(t,c,x,z,cell,materials,p.x,p.y,out var g))actual.Add(g);}
                            }
                            TerrainValidation.Require(actual.Count==expected.Count,$"Corrected native grass count fixture {index} rule {rule}: {actual.Count} != {expected.Count}");
                            foreach(var g in actual)
                            {
                                int found=expected.FindIndex(e=>Vector3.Distance(g.position,e.position)<.0001f&&Vector3.Distance(g.normal,e.normal)<.0001f&&(g.style==e.style||(e.style==5&&g.style>=6))); // Legacy Forced oracle clamps extended slots to style 6.
                                TerrainValidation.Require(found>=0,$"Corrected native grass fixture {index} rule {rule}: {g.position}, {g.normal}, style {g.style}");expected.RemoveAt(found);
                            }
                        }
                        finally{UnityEngine.Object.DestroyImmediate(t.gameObject);}
                    }
                }
                TerrainValidation.Require(originalDifferences>0&&correctedCount>0,"Native grass oracle must expose original defects and corrected visible output");
                var terrain=new GameObject("Grass rules").AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=3;terrain.cellSize=Vector2.one;terrain.palette=palette;var chunk=terrain.AddChunk(Vector2Int.zero);
                try
                {
                    var cache=new TerrainCachedChunk();TerrainGrass.Generate(terrain,chunk,cache);var first=cache.grass.Select(g=>g.position).ToArray();TerrainGrass.Generate(terrain,chunk,cache);TerrainValidation.Require(first.SequenceEqual(cache.grass.Select(g=>g.position)),"Deterministic Unity jitter");
                    chunk.grass[0]=GrassRule.Disabled;TerrainGrass.Generate(terrain,chunk,cache);TerrainValidation.Require(cache.grass.All(g=>g.position.x>=1||g.position.z>=1),"Masks use cell origin, not nearest corner");
                    chunk.grass[0]=GrassRule.Forced;Array.Fill(chunk.ground,(byte)15);TerrainGrass.Generate(terrain,chunk,cache);TerrainValidation.Require(cache.grass.Count==9&&cache.grass.All(g=>g.style==5),"Forced void permitted with style6; Automatic void disabled");
                    terrain.wallThreshold=0;TerrainValidation.Require(TerrainGrass.Visible(terrain,chunk,Vector3.up)&&!TerrainGrass.Visible(terrain,chunk,Vector3.right),"Strict world-up slope gate");
                    terrain.transform.rotation=Quaternion.Euler(0,0,180);TerrainValidation.Require(!TerrainGrass.Visible(terrain,chunk,Vector3.up),"Rotated root world slope gate");chunk.shape=TerrainShape.SemiRound;TerrainValidation.Require(TerrainGrass.Visible(terrain,chunk,Vector3.up),"Rounded threshold adjustment");terrain.wallThreshold=.1f;TerrainValidation.Require(!TerrainGrass.Visible(terrain,chunk,Vector3.up),"Positive threshold disables rounded adjustment");
                    string json=EditorJsonUtility.ToJson(terrain);chunk.grass[0]=GrassRule.Disabled;EditorJsonUtility.FromJsonOverwrite(json,terrain);TerrainValidation.Require(terrain.chunks[0].grass[0]==GrassRule.Forced,"Forced source serialization");
                }
                finally{UnityEngine.Object.DestroyImmediate(terrain.gameObject);}
            }
            finally{UnityEngine.Object.DestroyImmediate(palette);}
        }
        static List<TerrainGrassInstance> ReadInstances(BinaryReader reader)
        {
            int count=reader.ReadInt32();var result=new List<TerrainGrassInstance>();
            for(int i=0;i<count;i++)result.Add(new TerrainGrassInstance{position=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle()),normal=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle()),style=(int)reader.ReadSingle()});return result;
        }
    }
}
