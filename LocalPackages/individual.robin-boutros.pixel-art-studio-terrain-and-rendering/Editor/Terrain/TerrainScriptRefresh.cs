using System.IO;
using UnityEditor;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    internal static class TerrainScriptRefresh
    {
        static TerrainScriptRefresh(){EditorApplication.update+=()=>{const string path="Temp/TerrainRefreshScripts.request";if(File.Exists(path)&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating){File.Delete(path);AssetDatabase.Refresh();}};}
    }
}
