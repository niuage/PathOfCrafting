using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEditorInternal;
namespace TerrainAuthoring.Editor
{
    [CustomEditor(typeof(MeshTerrain))]
    public sealed class TerrainInspector : UnityEditor.Editor
    {
        ReorderableList accentList;
        public override void OnInspectorGUI()
        {
            var t=(MeshTerrain)target;
            if(EditorUtility.IsPersistent(t))
            {
                EditorGUILayout.HelpBox("Author terrain prefab assets in Prefab Mode. Scene instances support sculpt overrides.",MessageType.Info);
                if(GUILayout.Button("Open Prefab to Author Terrain"))PrefabStageUtility.OpenPrefab(AssetDatabase.GetAssetPath(t));
                return;
            }
            t.EnsureAppearance();serializedObject.Update();
            using(new EditorGUI.DisabledScope(t.chunks.Count>0))
            { EditorGUILayout.PropertyField(serializedObject.FindProperty("samplesX")); EditorGUILayout.PropertyField(serializedObject.FindProperty("samplesZ")); }
            EditorGUILayout.LabelField("Storage",EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("storage"));
            if(serializedObject.FindProperty("storage").enumValueIndex==(int)TerrainStorage.Baked)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("bakeGrass"),new GUIContent("Bake grass instances","Save grass instances. When off, enabled grass regenerates at runtime."));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("bakeCollision"),new GUIContent("Bake collision","Save collision geometry. When off, enabled collision regenerates at runtime."));
            }
            using(new EditorGUI.DisabledScope(t.storage!=TerrainStorage.Baked))EditorGUILayout.PropertyField(serializedObject.FindProperty("dataDirectory"),new GUIContent("Baked data folder"));
            DrawTerrainProperties();
            DrawAccents(t);
            var noise=serializedObject.FindProperty("colorNoise");noise.isExpanded=EditorGUILayout.Foldout(noise.isExpanded,"Color variation",true);
            if(noise.isExpanded)
            {
                EditorGUILayout.HelpBox("Two noise layers vary painted colors before lighting. Increase Strength to enable a layer. Assign a Texture for a custom pattern, or leave it empty for procedural noise. Gain 1 preserves a channel; lower darkens it, higher brightens it.",MessageType.Info);
                EditorGUILayout.PropertyField(noise.FindPropertyRelative("affectGrass"));
                EditorGUILayout.PropertyField(noise.FindPropertyRelative("affectWalls"));
                DrawColorNoiseLayer(noise.FindPropertyRelative("layer1"),"Layer 1");
                DrawColorNoiseLayer(noise.FindPropertyRelative("layer2"),"Layer 2");
            }
            var appearance=serializedObject.FindProperty("appearance");appearance.isExpanded=EditorGUILayout.Foldout(appearance.isExpanded,"Surface and grass appearance",true);
            if(appearance.isExpanded)
            {
                EditorGUILayout.HelpBox("Palette edits update inherited settings. Changes here override this terrain only. Apply Palette Appearance Defaults to reset overrides. Changing a surface tint also updates its grass tint.",MessageType.Info);
                for(int i=0;i<15;i++)
                {
                    EditorGUILayout.LabelField(t.palette?t.palette.slots[i].name:"Surface "+(i+1),EditorStyles.boldLabel);
                    var tint=appearance.FindPropertyRelative("surfaceTints").GetArrayElementAtIndex(i);
                    EditorGUI.BeginChangeCheck();EditorGUILayout.PropertyField(tint,new GUIContent("Surface tint"));
                    if(EditorGUI.EndChangeCheck())appearance.FindPropertyRelative("grassTints").GetArrayElementAtIndex(i).colorValue=tint.colorValue;
                    EditorGUILayout.PropertyField(appearance.FindPropertyRelative("grassTints").GetArrayElementAtIndex(i),new GUIContent("Grass tint"));
                    EditorGUILayout.PropertyField(appearance.FindPropertyRelative("grassBaseColors").GetArrayElementAtIndex(i),new GUIContent("Use grass tint only"));
                    if(i>0)EditorGUILayout.PropertyField(appearance.FindPropertyRelative("grassTextures").GetArrayElementAtIndex(i),new GUIContent("Automatic grass"));
                    EditorGUILayout.PropertyField(appearance.FindPropertyRelative("scales").GetArrayElementAtIndex(i),new GUIContent("Texture repeats per chunk","1 spans the entire chunk. Higher values make the texture tiles smaller."));
                }
            }
            if(serializedObject.ApplyModifiedProperties()) {TerrainPersistence.Queue(t);EditorSceneManager.MarkSceneDirty(t.gameObject.scene);}
            if(GUILayout.Button("Apply Palette Appearance Defaults")){Undo.RecordObject(t,"Apply palette defaults");t.ResetAppearance();TerrainPersistence.Queue(t);EditorUtility.SetDirty(t);}
            if(Application.isPlaying&&t.runtimeAtlasEnabled)
            {
                foreach(var view in t.GetComponentsInChildren<TerrainChunkView>(true))
                {
                    string status=view.atlasStatus.ToString();var runtime=t.GetComponent<TerrainRuntimeAtlas>();
                    if(view.atlasStatus==TerrainAtlasStatus.Queued&&runtime&&runtime.WaitingForCamera(view))status="Waiting for camera";
                    EditorGUILayout.LabelField("Atlas "+view.coordinate,status);
                    if(view.atlasStatus==TerrainAtlasStatus.Failed)EditorGUILayout.HelpBox(view.atlasError,MessageType.Error);
                }
                if(GUILayout.Button("Retry Surface Atlases"))t.GetComponent<TerrainRuntimeAtlas>()?.Retry();
            }
            var grass=t.GetComponent<TerrainGrassRenderer>();
            if(Application.isPlaying&&grass&&grass.RuntimeError!=null)
            {
                EditorGUILayout.HelpBox(grass.RuntimeError,MessageType.Error);
                if(GUILayout.Button("Retry Grass Preparation"))grass.Invalidate();
            }
            if(t.storage==TerrainStorage.Baked&&!string.IsNullOrEmpty(t.dataDirectory))
            {try{TerrainPersistence.DataFolder(t,t.gameObject.scene.path);}catch(System.Exception error){EditorGUILayout.HelpBox(error.Message,MessageType.Error);}}
            if(!t.palette)
            {
                EditorGUILayout.HelpBox("Assign a terrain palette to render the surface and grass.",MessageType.Info);
                if(GUILayout.Button("Assign Default Palette")){Undo.RecordObject(t,"Assign terrain palette");t.palette=TerrainPaletteBuilder.DefaultPalette();TerrainPersistence.Queue(t);EditorUtility.SetDirty(t);EditorSceneManager.MarkSceneDirty(t.gameObject.scene);}
            }
            if(!t.SupportedTransform) EditorGUILayout.HelpBox("Authoring requires positive uniform world scale. Translation and rotation are supported.",MessageType.Error);
            EditorGUILayout.LabelField("Chunks",t.chunks.Count.ToString());
            if(GUILayout.Button("Open Terrain Authoring")) TerrainWindow.Open(t);
            if(GUILayout.Button("Rebuild Terrain")) {TerrainPersistence.Reconcile(t,true);EditorSceneManager.MarkSceneDirty(t.gameObject.scene);}
        }
        static void DrawColorNoiseLayer(SerializedProperty layer,string label)
        {
            bool textured=layer.FindPropertyRelative("texture").objectReferenceValue;
            EditorGUILayout.PropertyField(layer,new GUIContent(label+(textured?" (Texture)":" (Procedural)"),
                "The texture slot selects the source automatically. Clear it to use procedural noise. Strength 0 disables this layer."),true);
        }
        void DrawAccents(MeshTerrain terrain)
        {
            var settings=serializedObject.FindProperty("decorativeAccents");
            settings.isExpanded=EditorGUILayout.Foldout(settings.isExpanded,"Decorative accents",true);
            if(!settings.isExpanded)return;
            EditorGUILayout.HelpBox("Replace a small fraction of eligible grass with decorative sprites. Frequency 0.01 means 1%. Types share the grass draw calls, wind, lighting and cloud shadows.",MessageType.Info);
            EditorGUILayout.PropertyField(settings.FindPropertyRelative("enabled"),new GUIContent("Enable accents"));
            var types=settings.FindPropertyRelative("types");
            using(new EditorGUI.DisabledScope(!settings.FindPropertyRelative("enabled").boolValue))
            {
                EditorGUILayout.PropertyField(settings.FindPropertyRelative("seed"));
                var resolution=settings.FindPropertyRelative("textureResolution");
                resolution.intValue=EditorGUILayout.IntPopup(new GUIContent("Sprite resolution","Point-resize each sprite to this square size. 128 uses 64 KiB of GPU memory per active type."),Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Clamp(resolution.intValue,16,512)),16,512),new[]{new GUIContent("16"),new GUIContent("32"),new GUIContent("64"),new GUIContent("128"),new GUIContent("256"),new GUIContent("512")},new[]{16,32,64,128,256,512});
                EditorGUILayout.PropertyField(settings.FindPropertyRelative("affectColorVariation"),new GUIContent("Apply color variation"));
                if(accentList==null)
                {
                    accentList=new ReorderableList(serializedObject,types,true,true,true,true);
                    accentList.drawHeaderCallback=rect=>EditorGUI.LabelField(rect,"Accent types ("+types.arraySize+" / "+TerrainGrassAccents.MaxTypes+")");
                    accentList.elementHeightCallback=index=>EditorGUI.GetPropertyHeight(types.GetArrayElementAtIndex(index),true)+6;
                    accentList.drawElementCallback=(rect,index,active,focused)=>
                    {
                        var element=types.GetArrayElementAtIndex(index);rect.y+=3;rect.height=EditorGUI.GetPropertyHeight(element,true);
                        string name=element.FindPropertyRelative("name").stringValue;
                        EditorGUI.PropertyField(rect,element,new GUIContent(string.IsNullOrWhiteSpace(name)?"Accent "+(index+1):name),true);
                    };
                    accentList.onCanAddCallback=list=>types.arraySize<TerrainGrassAccents.MaxTypes;
                    accentList.onAddCallback=list=>AddAccent(types,-1);
                }
                accentList.DoLayoutList();
            }
            using(new EditorGUI.DisabledScope(types.arraySize>TerrainGrassAccents.MaxTypes-2))
                if(GUILayout.Button("Add Original Leaf and Flower Accents"))
                {AddAccent(types,0);AddAccent(types,1);settings.FindPropertyRelative("enabled").boolValue=true;}
            float total=0;bool missing=false;
            for(int i=0;i<types.arraySize;i++)
            {
                var type=types.GetArrayElementAtIndex(i);
                if(!type.FindPropertyRelative("enabled").boolValue||type.FindPropertyRelative("frequency").floatValue<=0)continue;
                if(type.FindPropertyRelative("texture").objectReferenceValue)total+=Mathf.Clamp01(type.FindPropertyRelative("frequency").floatValue);else missing=true;
            }
            if(total>1)EditorGUILayout.HelpBox("Total frequency exceeds 100%. Frequencies are normalized to relative shares; every eligible grass blade becomes an accent.",MessageType.Info);
            if(missing)EditorGUILayout.HelpBox("Types without a texture are skipped. Assign a sprite alpha mask to enable them.",MessageType.Info);
            if(types.arraySize>TerrainGrassAccents.MaxTypes)EditorGUILayout.HelpBox("Only the first 32 types are supported. Remove extra entries to keep the Inspector and runtime list consistent.",MessageType.Warning);
            var renderer=terrain.GetComponent<TerrainGrassRenderer>();
            if(renderer&&!string.IsNullOrEmpty(renderer.AccentError))
            {EditorGUILayout.HelpBox(renderer.AccentError,MessageType.Warning);if(GUILayout.Button("Retry Accent Textures"))renderer.RetryAccents();}
        }
        static void AddAccent(SerializedProperty types,int original)
        {
            int index=types.arraySize;types.arraySize++;
            var type=types.GetArrayElementAtIndex(index);type.isExpanded=true;
            type.FindPropertyRelative("name").stringValue=original==0?"Leaf tufts":original==1?"Golden flowers":"Accent "+(index+1);
            type.FindPropertyRelative("enabled").boolValue=true;
            type.FindPropertyRelative("texture").objectReferenceValue=original<0?null:AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(original==0?"613ddde11507bbc47b5df3bb52fe7fc3":"14604e287d3fa9b4990b11c119ef4b0e"));
            type.FindPropertyRelative("tint").colorValue=original==0?new Color(74/255f,110/255f,42/255f):original==1?new Color(212/255f,200/255f,74/255f):Color.white;
            type.FindPropertyRelative("frequency").floatValue=original==0?.001f:.01f;
            type.FindPropertyRelative("scale").floatValue=1;
            type.FindPropertyRelative("heightOffset").floatValue=.5f;
            type.FindPropertyRelative("brightnessVariation").floatValue=0;
            type.FindPropertyRelative("useTextureColor").boolValue=false;
        }
        void DrawTerrainProperties()
        {
            var excluded=new System.Collections.Generic.HashSet<string>{"m_Script","samplesX","samplesZ","appearance","storage","bakeGrass","bakeCollision","dataDirectory","colorNoise","decorativeAccents","blendSharpness","blendNoiseScale","blendNoiseStrength"};
            var property=serializedObject.GetIterator();bool children=true;
            while(property.NextVisible(children))
            {
                children=false;if(excluded.Contains(property.name))continue;
                if(property.name==nameof(MeshTerrain.showGroundTextureOnlyOnBareSoil))
                {
                    var rect=EditorGUILayout.GetControlRect();
                    var label=EditorGUI.BeginProperty(rect,new GUIContent("Show ground texture only on bare soil",property.tooltip),property);
                    property.boolValue=EditorGUI.ToggleLeft(rect,label,property.boolValue);
                    EditorGUI.EndProperty();
                    continue;
                }
                EditorGUILayout.PropertyField(property,true);
                if(property.name!="blendMode")continue;
                bool crisp=property.enumValueIndex==(int)TerrainBlend.CrispPatches;
                if(crisp)
                {
                    EditorGUILayout.HelpBox("Crisp Patches keeps one painted surface per pixel. Borders follow smooth paint masks, with optional noise for irregular edges. Grass follows the same borders.",MessageType.Info);
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("blendNoiseStrength"),new GUIContent("Edge irregularity","0 gives clean curved borders. Higher values break up the edges without mixing surface colors."));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("blendNoiseScale"),new GUIContent("Edge noise scale","Noise frequency per terrain unit. Lower values give broad irregular shapes; higher values give finer edge detail."));
                }
                else
                {
                    using(new EditorGUI.DisabledScope(property.enumValueIndex!=(int)TerrainBlend.SmoothedTriangles))
                    {
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("blendSharpness"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("blendNoiseScale"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("blendNoiseStrength"));
                    }
                }
            }
        }
        [MenuItem("GameObject/Terrain Authoring/Terrain",false,10)]
        static void Create()
        {
            var go=new GameObject("Terrain"); Undo.RegisterCreatedObjectUndo(go,"Create Terrain");
            var t=go.AddComponent<MeshTerrain>(); t.palette=TerrainPaletteBuilder.DefaultPalette(); t.AddChunk(Vector2Int.zero);
            TerrainPersistence.Reconcile(t); Selection.activeGameObject=go; EditorSceneManager.MarkSceneDirty(go.scene);
        }
    }
}
