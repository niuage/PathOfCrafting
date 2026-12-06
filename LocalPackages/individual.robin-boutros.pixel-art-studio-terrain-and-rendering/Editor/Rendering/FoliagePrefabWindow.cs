using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace PixelDemo.Atmosphere.Editor
{
    public sealed class FoliagePrefabWindow : EditorWindow
    {
        [SerializeField] GameObject source;
        [SerializeField] MeshFilter canopy;
        [SerializeField] PixelTreeBake template;
        [SerializeField] DefaultAsset folder;
        [SerializeField] string prefabName = "Foliage";
        [SerializeField] GameObject created;
        [SerializeField] PixelTreeBake createdBake;
        [SerializeField] string failure;
        Vector2 scroll;

        [MenuItem("Tools/Pixel Rendering/Create Foliage Prefab")]
        static void OpenMenu() => Open(Selection.activeObject as PixelTreeBake);

        public static FoliagePrefabWindow Open(PixelTreeBake bake)
        {
            var window = GetWindow<FoliagePrefabWindow>("Foliage Prefab");
            window.minSize = new Vector2(340, 430);
            if (bake != null) window.template = bake;
            if (Selection.activeGameObject != null) window.SetSource(Selection.activeGameObject);
            if (window.folder == null) window.folder = AssetDatabase.LoadAssetAtPath<DefaultAsset>("Assets");
            window.Show();
            return window;
        }

        void SetSource(GameObject value)
        {
            source = value;
            canopy = null;
            if (source == null) return;
            prefabName = source.name + " Foliage";
            var candidates = source.GetComponentsInChildren<MeshFilter>(true).Where(item => item.GetComponent<MeshRenderer>() != null).ToArray();
            var matches = candidates.Where(item => template != null && item.sharedMesh == template.canopySurface).ToArray();
            if (matches.Length == 1) canopy = matches[0];
            else if (candidates.Length == 1) canopy = candidates[0];
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Create Foliage Prefab", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Bake leaf cards for bushes, shrubs and trees.", EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space(8);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Source", EditorStyles.boldLabel);
                var nextSource = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Hierarchy", "A scene hierarchy, prefab or imported model. Its root and children are copied."), source, typeof(GameObject), true);
                if (nextSource != source) { SetSource(nextSource); failure = null; created = null; }
                var nextTemplate = (PixelTreeBake)EditorGUILayout.ObjectField(new GUIContent("Bake template", "A saved Foliage Surface Bake. The helper copies its settings and leaf material."), template, typeof(PixelTreeBake), false);
                if (nextTemplate != template) { template = nextTemplate; if (canopy == null) SetSource(source); failure = null; }
                DrawCanopy();
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField("Canopy mesh", canopy != null ? canopy.sharedMesh : null, typeof(Mesh), false);
                if (template != null && GUILayout.Button("Edit Bake Template")) Selection.activeObject = template;
            }
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Output", EditorStyles.boldLabel);
                folder = (DefaultAsset)EditorGUILayout.ObjectField(new GUIContent("Parent folder", "Choose an existing folder under Assets. Each creation gets a unique subfolder."), folder, typeof(DefaultAsset), false);
                prefabName = EditorGUILayout.TextField("Prefab name", prefabName);
                EditorGUILayout.LabelField("Creates a prefab, bake settings, leaf material and leaf mesh together in a new folder.", EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.Space(4);
            EditorGUILayout.HelpBox("The source hierarchy and template assets stay unchanged. Existing colliders and LOD references are retained. LOD meshes and colliders are not generated.", MessageType.Info);
            string error;
            try { error = FoliagePrefabBuilder.Validate(source, canopy, template) ?? FoliagePrefabBuilder.ValidateDestination(AssetDatabase.GetAssetPath(folder), prefabName); }
            catch (Exception exception) { error = exception.Message; }
            if (error != null) EditorGUILayout.HelpBox(error, MessageType.Warning);
            if (!string.IsNullOrEmpty(failure)) EditorGUILayout.HelpBox(failure, MessageType.Error);
            using (new EditorGUI.DisabledScope(error != null))
                if (GUILayout.Button("Create Foliage Prefab", GUILayout.Height(30))) Create();
            if (created != null)
            {
                EditorGUILayout.Space(8);
                EditorGUILayout.HelpBox($"Created {created.name}. Baked {createdBake?.achievedCount ?? 0:N0} leaf cards. Add the prefab to a Scatter profile or place it in a scene.", MessageType.Info);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Select Prefab")) { Selection.activeObject = created; EditorGUIUtility.PingObject(created); }
                    if (GUILayout.Button("Edit Created Bake")) Selection.activeObject = createdBake;
                }
            }
            EditorGUILayout.EndScrollView();
        }

        void DrawCanopy()
        {
            var candidates = source != null ? source.GetComponentsInChildren<MeshFilter>(true).Where(item => item.GetComponent<MeshRenderer>() != null).ToArray() : Array.Empty<MeshFilter>();
            var labels = new[] { "Choose canopy…" }.Concat(candidates.Select((item, i) => $"{i + 1}. {(item.transform == source.transform ? source.name : AnimationUtility.CalculateTransformPath(item.transform, source.transform))}")).ToArray();
            int index = Array.IndexOf(candidates, canopy) + 1;
            int next = EditorGUILayout.Popup(new GUIContent("Canopy renderer", "Only this renderer's mesh and materials are replaced in the copy. Other renderers remain intact."), index, labels);
            if (next != index) { canopy = next > 0 ? candidates[next - 1] : null; failure = null; }
        }

        void Create()
        {
            failure = null;
            created = null;
            try
            {
                created = FoliagePrefabBuilder.Create(source, canopy, template, AssetDatabase.GetAssetPath(folder), prefabName);
                string path = AssetDatabase.GetAssetPath(created);
                createdBake = AssetDatabase.LoadAssetAtPath<PixelTreeBake>(System.IO.Path.GetDirectoryName(path) + "/" + created.name + " Bake.asset");
                EditorGUIUtility.PingObject(created);
            }
            catch (Exception exception)
            {
                failure = "Could not create foliage prefab. " + exception.Message;
                Debug.LogException(exception);
            }
        }
    }
}
