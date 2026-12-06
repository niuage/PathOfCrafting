using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
namespace TerrainAuthoring.Validation
{
    public sealed class TerrainStorageProbe : MonoBehaviour
    {
        public MeshTerrain[] terrains;
        public string reportPath;
        IEnumerator Start()
        {
            yield return null;yield return null;
            bool passed=false;
            try
            {
                Require(terrains.Length==32,"Storage matrix count");
                foreach(var terrain in terrains)
                {
                    if(!terrain.gameObject.activeSelf)terrain.gameObject.SetActive(true);
                    Require(terrain.Cache&&terrain.Cache.ownerTerrain==terrain,"Private runtime state: "+terrain.name);
                    var chunk=terrain.Cache.chunks[0];Require(chunk.mesh,"Runtime surface");
                    Require((chunk.grass.Count>0)==terrain.grassEnabled,"Runtime grass feature enablement: "+terrain.name);
                    Require((bool)terrain.GetComponentInChildren<MeshCollider>()==terrain.collision,"Runtime collision feature enablement: "+terrain.name);
                    if(terrain.storage==TerrainStorage.RegenerateOnLoad)Require(!terrain.bakedData&&chunk.ownsMesh,"Regenerate source-only state");
                    else
                    {
                        var saved=terrain.bakedData.chunks[0];Require(chunk.mesh==saved.surface&&!chunk.ownsMesh,"Read-only shared geometry at load");
                        Require((bool)saved.grass==(terrain.grassEnabled&&terrain.bakeGrass),"Independent stored grass");
                        Require((bool)saved.collision==(terrain.collision&&terrain.bakeCollision),"Independent stored collision");
                    }
                }
                var original=terrains.First(t=>t.storage==TerrainStorage.Baked&&t.grassEnabled);var vertices=original.Cache.chunks[0].mesh.vertices;int grass=original.Cache.chunks[0].grass.Count;
                var clone=Instantiate(original.gameObject).GetComponent<MeshTerrain>();
                try
                {
                    Require(clone.Cache!=original.Cache&&clone.Cache.chunks[0].grass!=original.Cache.chunks[0].grass,"Runtime instance state isolation");
                    clone.Cache.chunks[0].grass.Clear();Require(original.Cache.chunks[0].grass.Count==grass,"Grass payload was shared mutably");
                    clone.SetSample(1,1,2);clone.RebuildChunk(clone.chunks[0]);
                    Require(original.chunks[0].heights[4]==0&&vertices.SequenceEqual(original.Cache.chunks[0].mesh.vertices)&&clone.Cache.chunks[0].mesh!=original.Cache.chunks[0].mesh,"Runtime sculpt mutated shared geometry/source");
                }
                finally{Destroy(clone.gameObject);}
                File.WriteAllText(reportPath,"PASS "+DateTime.UtcNow.ToString("O")+";32 storage/feature/bake combinations; inactive activation; private player state; read-only saved geometry; copy before edit; independent grass/collision");passed=true;
            }
            catch(Exception error){File.WriteAllText(reportPath,"FAIL "+error);Debug.LogException(error);}
            if(!Application.isEditor)Application.Quit(passed?0:1);
        }
        static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    }
}
