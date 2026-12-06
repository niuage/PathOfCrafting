using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    public static class TerrainPaletteUndo
    {
        const string Key="TerrainAuthoring.PaletteUndo";
        [Serializable] sealed class Record {public int group;public string guid;}
        [Serializable] sealed class History {public List<Record> records=new List<Record>();}
        static History history;
        static TerrainPaletteUndo()
        {
            string saved=SessionState.GetString(Key,"");history=string.IsNullOrEmpty(saved)?new History():JsonUtility.FromJson<History>(saved);
            Undo.postprocessModifications+=modifications=>
            {
                foreach(var palette in modifications.Where(m=>m.currentValue!=null).Select(m=>m.currentValue.target).OfType<TerrainPalette>().Distinct())Track(palette);
                return modifications;
            };
            Undo.undoRedoEvent+=(in UndoRedoInfo info)=>
            {
                // Only assets recorded in this native Undo group can be saved.
                int group=info.undoGroup;var guids=history.records.Where(r=>r.group==group).Select(r=>r.guid).Distinct().ToArray();
                EditorApplication.delayCall+=()=>{foreach(string guid in guids){var p=AssetDatabase.LoadAssetAtPath<TerrainPalette>(AssetDatabase.GUIDToAssetPath(guid));if(p)TerrainPaletteBuilder.Build(p);}};
            };
        }
        public static void Track(TerrainPalette palette)
        {
            string guid=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(palette));if(string.IsNullOrEmpty(guid))return;
            int group=Undo.GetCurrentGroup();if(history.records.Any(r=>r.group==group&&r.guid==guid))return;
            history.records.Add(new Record{group=group,guid=guid});
            SessionState.SetString(Key,JsonUtility.ToJson(history));
        }
    }
}
