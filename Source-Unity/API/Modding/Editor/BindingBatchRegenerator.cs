#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Swole.Modding
{
    /// <summary>
    /// Regenerates a set of binding assets from their saved settings, grouped by the scene their references live in so each scene is opened only once.
    /// Shows a cancelable progress bar and reports one combined summary at the end.
    /// </summary>
    public static class BindingBatchRegenerator
    {
        /// <param name="assetPaths">Asset paths to regenerate. Assets are reloaded by path for every step because opening a scene can unload previously loaded assets.</param>
        /// <param name="getScenePath">Returns the scene the asset's references live in, or empty if it needs no scene.</param>
        /// <param name="regenerate">Regenerates one asset by path. Returns null on success, or an error message.</param>
        /// <param name="onFailures">Optional. Invoked after the summary with every failed asset path and its error.</param>
        public static void Run(string label, List<string> assetPaths, Func<string, string> getScenePath, Func<string, string> regenerate, Action<List<KeyValuePair<string, string>>> onFailures = null)
        {
            if (assetPaths == null || assetPaths.Count <= 0)
            {
                EditorUtility.DisplayDialog($"Regenerate All {label}", "No matching assets with saved generation settings were found.", "OK");
                return;
            }

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var failures = new List<string>();
            var failedItems = new List<KeyValuePair<string, string>>();

            // Assets
            var groups = assetPaths
                .GroupBy(p =>
                {
                    try
                    {
                        return getScenePath(p) ?? string.Empty;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogException(ex);
                        return string.Empty;
                    }
                })
                .OrderBy(g => string.IsNullOrEmpty(g.Key) ? 0 : 1)
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var assets = assetPaths;

            var originalScenes = new List<string>();
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var s = EditorSceneManager.GetSceneAt(i);
                if (s.isLoaded && !string.IsNullOrEmpty(s.path)) originalScenes.Add(s.path);
            }

            int succeeded = 0;
            int processed = 0;
            bool canceled = false;

            try
            {
                foreach (var group in groups)
                {
                    string scenePath = group.Key;
                    if (!string.IsNullOrEmpty(scenePath))
                    {
                        var scene = EditorSceneManager.GetSceneByPath(scenePath);
                        if (!scene.isLoaded)
                        {
                            if (!System.IO.File.Exists(scenePath))
                            {
                                foreach (var path in group)
                                {
                                    failures.Add($"{System.IO.Path.GetFileNameWithoutExtension(path)}: scene '{scenePath}' not found.");
                                    failedItems.Add(new KeyValuePair<string, string>(path, $"scene '{scenePath}' not found."));
                                }
                                processed += group.Count();
                                continue;
                            }
                            try
                            {
                                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                            }
                            catch (Exception ex)
                            {
                                Debug.LogException(ex);
                                foreach (var path in group)
                                {
                                    failures.Add($"{System.IO.Path.GetFileNameWithoutExtension(path)}: failed to open scene '{scenePath}'.");
                                    failedItems.Add(new KeyValuePair<string, string>(path, $"failed to open scene '{scenePath}'."));
                                }
                                processed += group.Count();
                                continue;
                            }
                        }
                    }

                    foreach (var path in group)
                    {
                        string assetName = System.IO.Path.GetFileNameWithoutExtension(path);
                        string sceneLabel = string.IsNullOrEmpty(scenePath) ? "" : $" [{System.IO.Path.GetFileNameWithoutExtension(scenePath)}]";
                        if (EditorUtility.DisplayCancelableProgressBar($"Regenerating {label}", $"{processed + 1}/{assets.Count}{sceneLabel}: {assetName}", processed / (float)assets.Count))
                        {
                            canceled = true;
                            break;
                        }

                        string error;
                        try
                        {
                            error = regenerate(path);
                        }
                        catch (Exception ex)
                        {
                            Debug.LogException(ex);
                            error = ex.Message;
                        }

                        if (error == null) succeeded++;
                        else
                        {
                            failures.Add($"{assetName}: {error}");
                            failedItems.Add(new KeyValuePair<string, string>(path, error));
                        }
                        processed++;
                    }

                    if (canceled) break;
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }

            try
            {
                if (originalScenes.Count > 0 && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                {
                    var active = EditorSceneManager.GetActiveScene();
                    if (active.path != originalScenes[0])
                    {
                        EditorSceneManager.OpenScene(originalScenes[0], OpenSceneMode.Single);
                        for (int i = 1; i < originalScenes.Count; i++) EditorSceneManager.OpenScene(originalScenes[i], OpenSceneMode.Additive);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }

            var summary = new StringBuilder();
            summary.AppendLine($"Regenerate All {label}{(canceled ? " (canceled)" : "")}: {succeeded} succeeded, {failures.Count} failed, {assets.Count - processed} skipped.");
            foreach (var f in failures) summary.AppendLine(f);
            if (failures.Count > 0) Debug.LogWarning(summary.ToString()); else Debug.Log(summary.ToString());

            EditorUtility.DisplayDialog($"Regenerate All {label}", summary.ToString(), "OK");

            if (onFailures != null && failedItems.Count > 0)
            {
                try
                {
                    onFailures(failedItems);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }
    }

    /// <summary>
    /// Options window for batch regeneration. Optionally filters assets by when they were last updated (asset file write time).
    /// </summary>
    public class BindingBatchRegenerateWindow : EditorWindow
    {
        private string label;
        private Func<List<string>> findAssetPaths;
        private Func<string, string> getScenePath;
        private Func<string, string> regenerate;
        private Func<string, DateTime?> getLastGenerationDate;
        private Action<List<KeyValuePair<string, string>>> onFailures;

        private bool useOlderThan;
        private string olderThanText;
        private bool useNewerThan;
        private string newerThanText;

        private const string dateFormat = "yyyy-MM-dd HH:mm";

        /// <param name="getLastGenerationDate">Returns the stored last generation date for an asset path, or null to fall back to the asset file modification time.</param>
        /// <param name="onFailures">Optional. Receives failed asset paths and errors after the batch finishes.</param>
        public static void Open(string label, Func<List<string>> findAssetPaths, Func<string, string> getScenePath, Func<string, string> regenerate, Func<string, DateTime?> getLastGenerationDate = null, Action<List<KeyValuePair<string, string>>> onFailures = null)
        {
            var window = GetWindow<BindingBatchRegenerateWindow>(true, $"Regenerate All {label}");
            window.onFailures = onFailures;
            window.label = label;
            window.findAssetPaths = findAssetPaths;
            window.getScenePath = getScenePath;
            window.regenerate = regenerate;
            window.getLastGenerationDate = getLastGenerationDate;
            if (string.IsNullOrEmpty(window.olderThanText)) window.olderThanText = DateTime.Now.ToString(dateFormat);
            if (string.IsNullOrEmpty(window.newerThanText)) window.newerThanText = DateTime.Now.AddDays(-1).ToString(dateFormat);
            window.minSize = new Vector2(380, 150);
            window.Show();
        }

        private static bool TryParseDate(string text, out DateTime date)
        {
            return DateTime.TryParse(text, System.Globalization.CultureInfo.CurrentCulture, System.Globalization.DateTimeStyles.AssumeLocal, out date);
        }

        private void DateField(string title, ref bool enabled, ref string text)
        {
            EditorGUILayout.BeginHorizontal();
            enabled = EditorGUILayout.ToggleLeft(title, enabled, GUILayout.Width(170));
            using (new EditorGUI.DisabledScope(!enabled))
            {
                text = EditorGUILayout.TextField(text);
                if (GUILayout.Button("Now", GUILayout.Width(40))) text = DateTime.Now.ToString(dateFormat);
            }
            EditorGUILayout.EndHorizontal();
            if (enabled && !TryParseDate(text, out _)) EditorGUILayout.HelpBox($"Invalid date. Use {dateFormat}.", MessageType.Error);
        }

        private void OnGUI()
        {
            if (findAssetPaths == null || regenerate == null)
            {
                EditorGUILayout.HelpBox("Reopen this window from the Swole menu.", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField($"Regenerate {label} from saved settings", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Last updated = stored generation date, else asset file modification time (local).", EditorStyles.miniLabel);
            DateField("Only last updated before", ref useOlderThan, ref olderThanText);
            DateField("Only last updated after", ref useNewerThan, ref newerThanText);

            DateTime olderThan = default, newerThan = default;
            bool valid = (!useOlderThan || TryParseDate(olderThanText, out olderThan)) && (!useNewerThan || TryParseDate(newerThanText, out newerThan));

            List<string> matching = null;
            if (valid)
            {
                try
                {
                    matching = Filter(findAssetPaths(), getLastGenerationDate, useOlderThan, olderThan, useNewerThan, newerThan);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Matching assets: {(matching == null ? 0 : matching.Count)}");

            using (new EditorGUI.DisabledScope(!valid || matching == null || matching.Count <= 0))
            {
                if (GUILayout.Button("Regenerate"))
                {
                    var paths = matching;
                    var l = label; var gs = getScenePath; var rg = regenerate; var of = onFailures;
                    Close();
                    EditorApplication.delayCall += () => BindingBatchRegenerator.Run(l, paths, gs, rg, of);
                }
            }
        }

        private static List<string> Filter(List<string> paths, Func<string, DateTime?> getLastGenerationDate, bool useOlderThan, DateTime olderThan, bool useNewerThan, DateTime newerThan)
        {
            var result = new List<string>();
            if (paths == null) return result;
            foreach (var path in paths)
            {
                DateTime lastUpdated;
                try
                {
                    DateTime? stored = getLastGenerationDate?.Invoke(path);
                    lastUpdated = stored ?? System.IO.File.GetLastWriteTime(path);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                    continue;
                }
                if (useOlderThan && lastUpdated >= olderThan) continue;
                if (useNewerThan && lastUpdated <= newerThan) continue;
                result.Add(path);
            }
            return result;
        }
    }
}
#endif
