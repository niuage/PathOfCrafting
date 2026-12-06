using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Validation
{
    public sealed class NativeReferenceProbe : MonoBehaviour
    {
        public string reportPath;
        IEnumerator Start()
        {
            var terrains=FindObjectsByType<MeshTerrain>(FindObjectsInactive.Exclude);int frames=0;
            while(frames++<240&&terrains.SelectMany(t=>t.GetComponentsInChildren<TerrainChunkView>()).Any(v=>v.atlasStatus!=TerrainAtlasStatus.Ready)){yield return null;}
            bool passed=false;
            try
            {
                if(terrains.Length==0||terrains.Any(t=>!t.Cache||t.Cache.chunks.Count!=t.chunks.Count||t.Cache.chunks.Any(c=>!c.mesh||c.grass.Count==0))||terrains.SelectMany(t=>t.GetComponentsInChildren<TerrainChunkView>()).Any(v=>v.atlasStatus!=TerrainAtlasStatus.Ready))throw new InvalidOperationException("Native scene did not create source, grass and runtime atlases: "+string.Join(",",terrains.SelectMany(t=>t.GetComponentsInChildren<TerrainChunkView>()).Select(v=>v.atlasStatus+" "+v.atlasError)));
                File.WriteAllText(reportPath,"PASS "+DateTime.UtcNow.ToString("O")+"; "+SceneManager.GetActiveScene().name+"; "+terrains.Sum(t=>t.chunks.Count)+" native saved chunks; "+terrains.Sum(t=>t.Cache.chunks.Sum(c=>c.grass.Count))+" grass instances; native-resolution atlases ready; "+SystemInfo.graphicsDeviceName);passed=true;
            }
            catch(Exception error){File.WriteAllText(reportPath,"FAIL "+error);Debug.LogException(error);}
            if(!Application.isEditor)Application.Quit(passed?0:1);
        }
    }
}
