#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

using Swole.Modding;
using Swole.API.Unity;

/// <summary>
/// Lists Body Mold bindings whose batch regeneration failed because their original scene or renderers could not be found,
/// and lets replacement scene/renderers be assigned (for all failed bindings or individually) before retrying.
/// Missing clothing renderers are supplied by spawning a prefab into the chosen scene and picking a renderer under it.
/// </summary>
public class BodyMoldBindingFixWindow : EditorWindow
{
    class Replacement
    {
        public SceneAsset scene;
        public GameObject clothingPrefab;
        public int clothingRendererIndex = -1;
        public List<BodyMoldBindings.SceneRendererRef> bodyRenderers = new List<BodyMoldBindings.SceneRendererRef>();
    }

    class Item
    {
        public string assetPath;
        public string error;
        public int bodyCount;
        public string originalClothingName;
        public bool clothingMissing;
        public bool retry = true;
        public bool useOwnSettings;
        public bool foldout;
        public Replacement own = new Replacement();
    }

    readonly List<Item> items = new List<Item>();
    readonly Replacement shared = new Replacement();
    Vector2 scroll;

    static bool IsFixable(string error)
    {
        if (string.IsNullOrEmpty(error)) return false;
        return error == BodyMoldBindingWindow.missingClothingError
            || error == BodyMoldBindingWindow.missingBodyError
            || error == BodyMoldBindingWindow.missingClothingAndBodyError
            || error.StartsWith("scene '", StringComparison.Ordinal)
            || error.StartsWith("failed to open scene", StringComparison.Ordinal);
    }

    public static void Open(List<KeyValuePair<string, string>> failures)
    {
        var fixable = failures?.Where(f => IsFixable(f.Value)).ToList();
        if (fixable == null || fixable.Count <= 0) return;

        var window = GetWindow<BodyMoldBindingFixWindow>(true, "Fix Failed Body Mold Bindings");
        window.items.Clear();
        foreach (var f in fixable)
        {
            var item = new Item { assetPath = f.Key, error = f.Value };
            // Scene failures mean nothing could be resolved, so the clothing renderer is treated as missing too.
            item.clothingMissing = f.Value != BodyMoldBindingWindow.missingBodyError;
            try
            {
                var settings = AssetDatabase.LoadAssetAtPath<BodyMoldBindings>(f.Key)?.GetGenerationSettings();
                item.bodyCount = settings?.bodyMeshAssets?.Length ?? 0;
                item.originalClothingName = settings?.clothingRenderer?.ObjectName;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
            window.items.Add(item);
        }
        window.minSize = new Vector2(480, 360);
        window.Show();
    }

    static string GetRelativePath(Transform root, Transform t)
    {
        if (t == root) return string.Empty;
        string path = t.name;
        for (t = t.parent; t != null && t != root; t = t.parent) path = t.name + "/" + path;
        return path;
    }

    static SkinnedMeshRenderer[] GetPrefabRenderers(GameObject prefab) => prefab == null ? Array.Empty<SkinnedMeshRenderer>() : prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);

    void DrawScene(Replacement r)
    {
        EditorGUILayout.BeginHorizontal();
        r.scene = (SceneAsset)EditorGUILayout.ObjectField("Scene", r.scene, typeof(SceneAsset), false);
        using (new EditorGUI.DisabledScope(r.scene == null))
        {
            if (GUILayout.Button("Open", GUILayout.Width(50)) && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                EditorSceneManager.OpenScene(AssetDatabase.GetAssetPath(r.scene), OpenSceneMode.Single);
            }
        }
        EditorGUILayout.EndHorizontal();
    }

    void DrawClothing(Replacement r, string originalClothingName)
    {
        EditorGUI.BeginChangeCheck();
        r.clothingPrefab = (GameObject)EditorGUILayout.ObjectField("Clothing Prefab (spawned)", r.clothingPrefab, typeof(GameObject), false);
        var prefabRenderers = GetPrefabRenderers(r.clothingPrefab);
        if (EditorGUI.EndChangeCheck())
        {
            r.clothingRendererIndex = -1;
            if (!string.IsNullOrEmpty(originalClothingName)) r.clothingRendererIndex = Array.FindIndex(prefabRenderers, x => x.name == originalClothingName);
            if (r.clothingRendererIndex < 0 && prefabRenderers.Length > 0) r.clothingRendererIndex = 0;
        }
        if (r.clothingPrefab != null)
        {
            if (prefabRenderers.Length <= 0)
            {
                EditorGUILayout.HelpBox("Prefab has no SkinnedMeshRenderers.", MessageType.Warning);
            }
            else
            {
                var names = prefabRenderers.Select(x => GetRelativePath(r.clothingPrefab.transform, x.transform)).Select(n => string.IsNullOrEmpty(n) ? "(root)" : n).ToArray();
                r.clothingRendererIndex = EditorGUILayout.Popup("Clothing Renderer", Mathf.Clamp(r.clothingRendererIndex, 0, names.Length - 1), names);
            }
        }
    }

    void DrawBodies(Replacement r, int bodyCount)
    {
        EditorGUILayout.LabelField("Body Renderers (pick from the open scene; empty keeps original)", EditorStyles.miniLabel);
        while (r.bodyRenderers.Count < bodyCount) r.bodyRenderers.Add(null);
        for (int i = 0; i < Mathf.Max(bodyCount, r.bodyRenderers.Count); i++)
        {
            var current = r.bodyRenderers[i]?.Resolve();
            var picked = (SkinnedMeshRenderer)EditorGUILayout.ObjectField($"Body {i}", current, typeof(SkinnedMeshRenderer), true);
            if (picked != current) r.bodyRenderers[i] = picked == null ? null : BodyMoldBindings.SceneRendererRef.Create(picked);
        }
        if (r.scene != null && r.bodyRenderers.Exists(b => b != null && b.ScenePath != AssetDatabase.GetAssetPath(r.scene)))
        {
            EditorGUILayout.HelpBox("Some body renderers are not from the chosen scene.", MessageType.Warning);
        }
    }

    void OnGUI()
    {
        if (items.Count <= 0)
        {
            EditorGUILayout.HelpBox("No failed bindings to fix.", MessageType.Info);
            return;
        }

        int maxBodies = items.Max(i => i.bodyCount);
        EditorGUILayout.LabelField("Apply to all failed bindings", EditorStyles.boldLabel);
        DrawScene(shared);
        DrawBodies(shared, maxBodies);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Failed bindings", EditorStyles.boldLabel);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        foreach (var item in items)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            item.retry = EditorGUILayout.Toggle(item.retry, GUILayout.Width(16));
            item.foldout = EditorGUILayout.Foldout(item.foldout, System.IO.Path.GetFileNameWithoutExtension(item.assetPath), true);
            if (GUILayout.Button("Ping", GUILayout.Width(40))) EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<BodyMoldBindings>(item.assetPath));
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField(item.error, EditorStyles.miniLabel);
            if (item.clothingMissing)
            {
                DrawClothing(item.own, item.originalClothingName);
                if (item.own.clothingPrefab == null) EditorGUILayout.HelpBox("Clothing renderer is missing: assign a prefab to spawn.", MessageType.Warning);
            }
            if (item.foldout)
            {
                item.useOwnSettings = EditorGUILayout.ToggleLeft("Use individual scene/body settings (empty fields fall back to shared)", item.useOwnSettings);
                if (item.useOwnSettings)
                {
                    DrawScene(item.own);
                    DrawBodies(item.own, item.bodyCount);
                }
            }
            EditorGUILayout.EndVertical();
        }
        EditorGUILayout.EndScrollView();

        using (new EditorGUI.DisabledScope(!items.Exists(i => i.retry)))
        {
            if (GUILayout.Button("Retry Selected")) Retry();
        }
    }

    /// <summary>Snapshot of the effective replacement for one binding, independent of this window.</summary>
    class Resolved
    {
        public string scenePath;
        public GameObject clothingPrefab;
        public string clothingRelativePath;
        public BodyMoldBindings.SceneRendererRef[] bodyRenderers;
    }

    Resolved Resolve(Item item)
    {
        var own = item.useOwnSettings ? item.own : null;
        var scene = own?.scene != null ? own.scene : shared.scene;
        var prefabSource = item.own;

        string relPath = null;
        var prefabRenderers = item.clothingMissing ? GetPrefabRenderers(prefabSource.clothingPrefab) : Array.Empty<SkinnedMeshRenderer>();
        if (prefabRenderers.Length > 0)
        {
            int idx = Mathf.Clamp(prefabSource.clothingRendererIndex, 0, prefabRenderers.Length - 1);
            relPath = GetRelativePath(prefabSource.clothingPrefab.transform, prefabRenderers[idx].transform);
        }

        var bodies = new BodyMoldBindings.SceneRendererRef[item.bodyCount];
        for (int i = 0; i < bodies.Length; i++)
        {
            BodyMoldBindings.SceneRendererRef b = null;
            if (own != null && i < own.bodyRenderers.Count) b = own.bodyRenderers[i];
            if (b == null && i < shared.bodyRenderers.Count) b = shared.bodyRenderers[i];
            bodies[i] = b;
        }

        return new Resolved
        {
            scenePath = scene != null ? AssetDatabase.GetAssetPath(scene) : null,
            clothingPrefab = relPath != null ? prefabSource.clothingPrefab : null,
            clothingRelativePath = relPath,
            bodyRenderers = bodies
        };
    }

    void Retry()
    {
        var resolved = new Dictionary<string, Resolved>();
        foreach (var item in items) if (item.retry) resolved[item.assetPath] = Resolve(item);
        var paths = resolved.Keys.ToList();

        // Spawned prefab instances are reused per scene so several bindings sharing a prefab don't spawn duplicates.
        var spawned = new Dictionary<(string, GameObject), GameObject>();

        string GetScenePath(string path)
        {
            var r = resolved[path];
            if (!string.IsNullOrEmpty(r.scenePath)) return r.scenePath;
            var settings = AssetDatabase.LoadAssetAtPath<BodyMoldBindings>(path)?.GetGenerationSettings();
            if (settings?.clothingRenderer != null && !string.IsNullOrEmpty(settings.clothingRenderer.ScenePath)) return settings.clothingRenderer.ScenePath;
            return settings?.bodyMeshAssets?.FirstOrDefault(b => b?.renderer != null && !string.IsNullOrEmpty(b.renderer.ScenePath))?.renderer.ScenePath ?? string.Empty;
        }

        string Regenerate(string path)
        {
            var r = resolved[path];
            var ov = new BodyMoldBindingWindow.BatchOverride();

            if (r.clothingPrefab != null)
            {
                var activeScene = EditorSceneManager.GetActiveScene();
                var key = (activeScene.path, r.clothingPrefab);
                if (!spawned.TryGetValue(key, out var instance) || instance == null)
                {
                    instance = (GameObject)PrefabUtility.InstantiatePrefab(r.clothingPrefab, activeScene);
                    if (instance == null) return $"Failed to spawn prefab '{r.clothingPrefab.name}'.";
                    spawned[key] = instance;
                    EditorSceneManager.MarkSceneDirty(activeScene);
                }
                var t = string.IsNullOrEmpty(r.clothingRelativePath) ? instance.transform : instance.transform.Find(r.clothingRelativePath);
                ov.clothingRenderer = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                if (ov.clothingRenderer == null) return $"Renderer '{r.clothingRelativePath}' not found under spawned prefab.";
            }

            ov.bodyRenderers = r.bodyRenderers.Select(b => b?.Resolve()).ToArray();

            BodyMoldBindingWindow.batchOverrides[path] = ov;
            try
            {
                string error = BodyMoldBindingWindow.RegenerateBodyMoldInBatch(path);
                // Save spawned clothing into the scene so the stored scene reference resolves next time.
                if (error == null && r.clothingPrefab != null)
                {
                    var scene = EditorSceneManager.GetActiveScene();
                    if (scene.isDirty && !string.IsNullOrEmpty(scene.path)) EditorSceneManager.SaveScene(scene);
                }
                return error;
            }
            finally
            {
                BodyMoldBindingWindow.batchOverrides.Remove(path);
            }
        }

        Close();
        EditorApplication.delayCall += () => BindingBatchRegenerator.Run("Body Mold Bindings", paths, GetScenePath, Regenerate, Open);
    }
}
#endif
