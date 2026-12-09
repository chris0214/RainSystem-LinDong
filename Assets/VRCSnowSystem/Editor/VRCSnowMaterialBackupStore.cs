#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Editor-only persistent backup ledger stored in Library/VRCSnow_MaterialBackup.json.
    /// Zero runtime/VRChat upload footprint (never attaches components to scene objects, never writes inside Assets/).
    /// Enables 1-click material & shader rollback even across Unity restarts, first-time scene saves, or after Undo history expires.
    /// </summary>
    [InitializeOnLoad]
    internal static class VRCSnowMaterialBackupStore
    {
        private const string BackupRelativePath = "Library/VRCSnow_MaterialBackup.json";
        private const int MaxRendererEntries = 4096;
        private const int MaxMaterialEntries = 2048;

        [Serializable]
        public sealed class MaterialRefData
        {
            public string guid;
            public long localFileId;
            public string subAssetName;
            public bool isBuiltinDefault;
            public bool isNull;
        }

        [Serializable]
        public sealed class RendererBackupEntry
        {
            public string globalObjectId;
            public string fallbackPathKey;
            public List<MaterialRefData> originalMaterials = new List<MaterialRefData>();
        }

        [Serializable]
        public sealed class MaterialShaderBackupEntry
        {
            public string materialGuid;
            public string originalShaderName;
            public int originalRenderQueue = -1;
            public bool originalEnableInstancing;
            public string originalRenderTypeOverride = "";
        }

        [Serializable]
        public sealed class TerrainBackupEntry
        {
            public string globalObjectId;
            public string fallbackPathKey;
            public MaterialRefData originalMaterial = new MaterialRefData();
            public bool wasBuiltinDefaultTerrain;
            public bool originalDrawInstanced;
        }

        [Serializable]
        private sealed class BackupDatabase
        {
            public int version = 1;
            public List<RendererBackupEntry> renderers = new List<RendererBackupEntry>();
            public List<MaterialShaderBackupEntry> materials = new List<MaterialShaderBackupEntry>();
            public List<TerrainBackupEntry> terrains = new List<TerrainBackupEntry>();
        }

        private static BackupDatabase _db;
        private static Dictionary<string, RendererBackupEntry> _rendererByGid;
        private static Dictionary<string, RendererBackupEntry> _rendererByFallback;
        private static Dictionary<string, RendererBackupEntry> _pendingRendererByFallback;
        private static Dictionary<int, RendererBackupEntry> _rendererByInstanceId;
        private static Dictionary<string, MaterialShaderBackupEntry> _materialByGuid;
        private static Dictionary<string, TerrainBackupEntry> _terrainByGid;
        private static Dictionary<string, TerrainBackupEntry> _terrainByFallback;
        private static Dictionary<string, TerrainBackupEntry> _pendingTerrainByFallback;
        private static Dictionary<int, TerrainBackupEntry> _terrainByInstanceId;
        private static readonly Dictionary<string, string> _pendingSaveAsSourceByTarget = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _pendingFirstSaveTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, HashSet<int>> _pendingUnsavedRendererIdsByTarget = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, HashSet<int>> _pendingUnsavedTerrainIdsByTarget = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        private static bool _loaded;

        private static string NormalizeScenePath(string path)
        {
            return string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/');
        }

        static VRCSnowMaterialBackupStore()
        {
            EditorSceneManager.sceneSaving -= OnSceneSaving;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved -= OnSceneSaved;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorSceneManager.sceneClosing -= OnSceneClosing;
            EditorSceneManager.sceneClosing += OnSceneClosing;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            PrefabStage.prefabStageClosing -= OnPrefabStageClosing;
            PrefabStage.prefabStageClosing += OnPrefabStageClosing;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode || state == PlayModeStateChange.ExitingPlayMode)
            {
                _rendererByInstanceId?.Clear();
                _terrainByInstanceId?.Clear();
            }
        }

        private static void ClearInstanceIdsForScene(Scene scene)
        {
            if (_rendererByInstanceId != null && _rendererByInstanceId.Count > 0)
            {
                List<int> toRemove = null;
                foreach (KeyValuePair<int, RendererBackupEntry> kv in _rendererByInstanceId)
                {
                    Renderer r = EditorUtility.InstanceIDToObject(kv.Key) as Renderer;
                    if (r == null || r.gameObject.scene == scene)
                    {
                        if (toRemove == null) toRemove = new List<int>();
                        toRemove.Add(kv.Key);
                    }
                }
                if (toRemove != null)
                {
                    for (int i = 0; i < toRemove.Count; i++) _rendererByInstanceId.Remove(toRemove[i]);
                }
            }
            if (_terrainByInstanceId != null && _terrainByInstanceId.Count > 0)
            {
                List<int> toRemoveT = null;
                foreach (KeyValuePair<int, TerrainBackupEntry> kv in _terrainByInstanceId)
                {
                    Terrain t = EditorUtility.InstanceIDToObject(kv.Key) as Terrain;
                    if (t == null || t.gameObject.scene == scene)
                    {
                        if (toRemoveT == null) toRemoveT = new List<int>();
                        toRemoveT.Add(kv.Key);
                    }
                }
                if (toRemoveT != null)
                {
                    for (int i = 0; i < toRemoveT.Count; i++) _terrainByInstanceId.Remove(toRemoveT[i]);
                }
            }
        }

        private static void OnSceneClosing(Scene scene, bool removingScene)
        {
            ClearInstanceIdsForScene(scene);
        }

        private static void OnPrefabStageClosing(PrefabStage stage)
        {
            if (stage != null) ClearInstanceIdsForScene(stage.scene);
        }

        private static void OnSceneSaving(Scene scene, string targetPath)
        {
            if (Application.isPlaying) return;
            string normTarget = NormalizeScenePath(targetPath);
            if (!scene.IsValid() || string.IsNullOrEmpty(normTarget)) return;
            string normSrc = NormalizeScenePath(scene.path);
            if (string.IsNullOrEmpty(normSrc))
            {
                _pendingSaveAsSourceByTarget.Remove(normTarget);
                _pendingFirstSaveTargets.Add(normTarget);
            }
            else if (!string.Equals(normSrc, normTarget, StringComparison.OrdinalIgnoreCase))
            {
                _pendingFirstSaveTargets.Remove(normTarget);
                _pendingSaveAsSourceByTarget[normTarget] = normSrc;
            }
            else
            {
                _pendingSaveAsSourceByTarget.Remove(normTarget);
                _pendingFirstSaveTargets.Remove(normTarget);
            }

            // Snapshot which Renderers/Terrains in `scene` are genuinely unsaved (empty GlobalObjectId) BEFORE Unity writes the scene,
            // so Step B & Step B2 pending-fallback backfill can NEVER hijack already-saved objects lacking a Tier-1 entry!
            if (!_loaded && File.Exists(GetDiskPath())) EnsureLoaded();
            bool trackR = _loaded && _pendingRendererByFallback != null && _pendingRendererByFallback.Count > 0;
            bool trackT = _loaded && _pendingTerrainByFallback != null && _pendingTerrainByFallback.Count > 0;
            if (trackR || trackT)
            {
                HashSet<int> unsavedR = trackR ? new HashSet<int>() : null;
                HashSet<int> unsavedT = trackT ? new HashSet<int>() : null;
                GameObject[] roots = scene.GetRootGameObjects();
                for (int g = 0; g < roots.Length; g++)
                {
                    if (roots[g] == null) continue;
                    if (trackR)
                    {
                        Renderer[] rs = roots[g].GetComponentsInChildren<Renderer>(true);
                        for (int ri = 0; ri < rs.Length; ri++)
                        {
                            if (rs[ri] != null && string.IsNullOrEmpty(GetRendererGlobalId(rs[ri])))
                            {
                                unsavedR.Add(rs[ri].GetInstanceID());
                            }
                        }
                    }
                    if (trackT)
                    {
                        Terrain[] ts = roots[g].GetComponentsInChildren<Terrain>(true);
                        for (int ti = 0; ti < ts.Length; ti++)
                        {
                            if (ts[ti] != null && string.IsNullOrEmpty(GetComponentGlobalId(ts[ti])))
                            {
                                unsavedT.Add(ts[ti].GetInstanceID());
                            }
                        }
                    }
                }
                if (unsavedR != null && unsavedR.Count > 0) _pendingUnsavedRendererIdsByTarget[normTarget] = unsavedR;
                else _pendingUnsavedRendererIdsByTarget.Remove(normTarget);
                if (unsavedT != null && unsavedT.Count > 0) _pendingUnsavedTerrainIdsByTarget[normTarget] = unsavedT;
                else _pendingUnsavedTerrainIdsByTarget.Remove(normTarget);
            }
            else
            {
                _pendingUnsavedRendererIdsByTarget.Remove(normTarget);
                _pendingUnsavedTerrainIdsByTarget.Remove(normTarget);
            }
        }

        private static string ExtractFallbackScopePrefix(string fallbackPathKey)
        {
            if (string.IsNullOrEmpty(fallbackPathKey)) return string.Empty;
            int sep = fallbackPathKey.IndexOf('|');
            return sep > 0 ? NormalizeScenePath(fallbackPathKey.Substring(0, sep)) : string.Empty;
        }

        private static string GetHierarchyRelativePath(Transform tr)
        {
            if (tr == null) return string.Empty;
            List<string> segs = new List<string>();
            Transform cur = tr;
            while (cur != null)
            {
                segs.Add(cur.name + "#" + cur.GetSiblingIndex());
                cur = cur.parent;
            }
            segs.Reverse();
            return string.Join("/", segs);
        }

        private static string ExtractGlobalIdSceneGuid(string gid)
        {
            if (string.IsNullOrEmpty(gid)) return string.Empty;
            string[] parts = gid.Split('-');
            if (parts.Length < 5) return string.Empty;
            return parts[2];
        }

        private static string DeriveOldSceneGlobalId(string newGid, string oldSceneGuid)
        {
            if (string.IsNullOrEmpty(newGid) || string.IsNullOrEmpty(oldSceneGuid)) return string.Empty;
            string[] parts = newGid.Split('-');
            if (parts.Length < 5) return string.Empty;
            parts[2] = oldSceneGuid;
            return string.Join("-", parts);
        }

        private static string ResolveLiveRelocatedScenePath(string sceneGuid, string targetScenePath, string projectRoot)
        {
            if (string.IsNullOrEmpty(sceneGuid)) return string.Empty;
            string livePath = NormalizeScenePath(AssetDatabase.GUIDToAssetPath(sceneGuid));
            if (string.IsNullOrEmpty(livePath)
                || !livePath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)
                || string.Equals(livePath, targetScenePath, StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
            string fullPath = string.IsNullOrEmpty(projectRoot) ? livePath : Path.Combine(projectRoot, livePath);
            if (File.Exists(fullPath)) return livePath;
            if (livePath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase) && AssetDatabase.GetMainAssetTypeAtPath(livePath) != null)
            {
                return livePath;
            }
            return string.Empty;
        }

        private static bool PurgeSceneEntriesBeforeSaveAsOverwrite(
            string targetScenePath,
            string targetSceneGuid,
            string preserveSourceSceneGuid,
            string preserveSourceScenePath,
            HashSet<RendererBackupEntry> liveRenderersInSavedScene,
            HashSet<TerrainBackupEntry> liveTerrainsInSavedScene)
        {
            if (_db == null || string.IsNullOrEmpty(targetScenePath)) return false;
            bool changedAny = false;
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            string gidNeedle = string.IsNullOrEmpty(targetSceneGuid) ? null : ("-" + targetSceneGuid + "-");
            string preserveNeedle = (!string.IsNullOrEmpty(preserveSourceSceneGuid)
                && !string.Equals(preserveSourceSceneGuid, targetSceneGuid, StringComparison.Ordinal))
                ? ("-" + preserveSourceSceneGuid + "-")
                : null;

            HashSet<RendererBackupEntry> purgedRenderers = null;
            for (int i = _db.renderers.Count - 1; i >= 0; i--)
            {
                RendererBackupEntry e = _db.renderers[i];
                if (e == null) { _db.renderers.RemoveAt(i); continue; }
                bool sameScope = string.Equals(ExtractFallbackScopePrefix(e.fallbackPathKey), targetScenePath, StringComparison.OrdinalIgnoreCase);
                bool sameGuid = !string.IsNullOrEmpty(gidNeedle) && !string.IsNullOrEmpty(e.globalObjectId) && e.globalObjectId.IndexOf(gidNeedle, StringComparison.Ordinal) >= 0;
                if (!sameScope && !sameGuid) continue;

                // Preserve any entry belonging to the active Save-As source scene OR to ANY other live renamed/moved scene
                // whose GUID resolves to a different existing .unity file on disk, re-scoping its stale fallbackPathKey!
                if (!sameGuid && !string.IsNullOrEmpty(e.globalObjectId))
                {
                    bool belongsToPreserveSource = !string.IsNullOrEmpty(preserveNeedle)
                        && e.globalObjectId.IndexOf(preserveNeedle, StringComparison.Ordinal) >= 0;
                    string relocatedPath = belongsToPreserveSource && !string.IsNullOrEmpty(preserveSourceScenePath)
                        ? preserveSourceScenePath
                        : ResolveLiveRelocatedScenePath(ExtractGlobalIdSceneGuid(e.globalObjectId), targetScenePath, projectRoot);
                    if (!string.IsNullOrEmpty(relocatedPath))
                    {
                        if (sameScope)
                        {
                            int sep = e.fallbackPathKey.IndexOf('|');
                            if (sep > 0)
                            {
                                UnindexRendererEntry(e);
                                e.fallbackPathKey = relocatedPath + e.fallbackPathKey.Substring(sep);
                                IndexRendererEntry(e);
                                changedAny = true;
                            }
                        }
                        continue;
                    }
                }

                // Never delete a live unsaved entry actively bound to a Renderer in savedScene (Step A will re-index it)
                if (liveRenderersInSavedScene != null && liveRenderersInSavedScene.Contains(e)) continue;

                UnindexRendererEntry(e);
                _db.renderers.RemoveAt(i);
                if (purgedRenderers == null) purgedRenderers = new HashSet<RendererBackupEntry>();
                purgedRenderers.Add(e);
                changedAny = true;
            }
            if (purgedRenderers != null && _rendererByInstanceId != null && _rendererByInstanceId.Count > 0)
            {
                List<int> removeInst = null;
                foreach (KeyValuePair<int, RendererBackupEntry> kv in _rendererByInstanceId)
                {
                    if (purgedRenderers.Contains(kv.Value))
                    {
                        if (removeInst == null) removeInst = new List<int>();
                        removeInst.Add(kv.Key);
                    }
                }
                if (removeInst != null)
                {
                    for (int i = 0; i < removeInst.Count; i++) _rendererByInstanceId.Remove(removeInst[i]);
                }
            }

            HashSet<TerrainBackupEntry> purgedTerrains = null;
            for (int i = _db.terrains.Count - 1; i >= 0; i--)
            {
                TerrainBackupEntry t = _db.terrains[i];
                if (t == null) { _db.terrains.RemoveAt(i); continue; }
                bool sameScope = string.Equals(ExtractFallbackScopePrefix(t.fallbackPathKey), targetScenePath, StringComparison.OrdinalIgnoreCase);
                bool sameGuid = !string.IsNullOrEmpty(gidNeedle) && !string.IsNullOrEmpty(t.globalObjectId) && t.globalObjectId.IndexOf(gidNeedle, StringComparison.Ordinal) >= 0;
                if (!sameScope && !sameGuid) continue;

                if (!sameGuid && !string.IsNullOrEmpty(t.globalObjectId))
                {
                    bool belongsToPreserveSource = !string.IsNullOrEmpty(preserveNeedle)
                        && t.globalObjectId.IndexOf(preserveNeedle, StringComparison.Ordinal) >= 0;
                    string relocatedPath = belongsToPreserveSource && !string.IsNullOrEmpty(preserveSourceScenePath)
                        ? preserveSourceScenePath
                        : ResolveLiveRelocatedScenePath(ExtractGlobalIdSceneGuid(t.globalObjectId), targetScenePath, projectRoot);
                    if (!string.IsNullOrEmpty(relocatedPath))
                    {
                        if (sameScope)
                        {
                            int sep = t.fallbackPathKey.IndexOf('|');
                            if (sep > 0)
                            {
                                UnindexTerrainEntry(t);
                                t.fallbackPathKey = relocatedPath + t.fallbackPathKey.Substring(sep);
                                IndexTerrainEntry(t);
                                changedAny = true;
                            }
                        }
                        continue;
                    }
                }

                if (liveTerrainsInSavedScene != null && liveTerrainsInSavedScene.Contains(t)) continue;

                UnindexTerrainEntry(t);
                _db.terrains.RemoveAt(i);
                if (purgedTerrains == null) purgedTerrains = new HashSet<TerrainBackupEntry>();
                purgedTerrains.Add(t);
                changedAny = true;
            }
            if (purgedTerrains != null && _terrainByInstanceId != null && _terrainByInstanceId.Count > 0)
            {
                List<int> removeTInst = null;
                foreach (KeyValuePair<int, TerrainBackupEntry> kv in _terrainByInstanceId)
                {
                    if (purgedTerrains.Contains(kv.Value))
                    {
                        if (removeTInst == null) removeTInst = new List<int>();
                        removeTInst.Add(kv.Key);
                    }
                }
                if (removeTInst != null)
                {
                    for (int i = 0; i < removeTInst.Count; i++) _terrainByInstanceId.Remove(removeTInst[i]);
                }
            }

            return changedAny;
        }

        private static void OnSceneSaved(Scene savedScene)
        {
            string savedPath = NormalizeScenePath(savedScene.path);
            if (!savedScene.IsValid() || string.IsNullOrEmpty(savedPath)) return;

            // Always pop pending Save-As / First-Save / Pre-Save Unsaved-ID entries BEFORE any early return!
            bool isFirstSaveOfUnsaved = _pendingFirstSaveTargets.Remove(savedPath);
            bool isSaveAs = _pendingSaveAsSourceByTarget.TryGetValue(savedPath, out string saveAsOldPath);
            _pendingSaveAsSourceByTarget.Remove(savedPath);
            _pendingUnsavedRendererIdsByTarget.TryGetValue(savedPath, out HashSet<int> preSaveUnsavedRendererIds);
            _pendingUnsavedRendererIdsByTarget.Remove(savedPath);
            _pendingUnsavedTerrainIdsByTarget.TryGetValue(savedPath, out HashSet<int> preSaveUnsavedTerrainIds);
            _pendingUnsavedTerrainIdsByTarget.Remove(savedPath);
            saveAsOldPath = NormalizeScenePath(saveAsOldPath);
            isSaveAs = isSaveAs
                && !string.IsNullOrEmpty(saveAsOldPath)
                && !string.Equals(saveAsOldPath, savedPath, StringComparison.OrdinalIgnoreCase);

            if (!_loaded)
            {
                if (!File.Exists(GetDiskPath())) return;
                EnsureLoaded();
            }
            if (_db == null) return;

            bool anyUpdated = false;
            string oldSceneGuid = isSaveAs ? AssetDatabase.AssetPathToGUID(saveAsOldPath) : string.Empty;

            // Step 0: On Save As OR First-Save of an unsaved scene overwriting an existing/previous path,
            // purge stale target-scene entries FIRST (while preserving renamed-source & live savedScene entries)!
            if (isSaveAs || isFirstSaveOfUnsaved)
            {
                HashSet<RendererBackupEntry> liveRenderers = null;
                if (_rendererByInstanceId != null && _rendererByInstanceId.Count > 0)
                {
                    foreach (KeyValuePair<int, RendererBackupEntry> kv in _rendererByInstanceId)
                    {
                        Renderer lr = EditorUtility.InstanceIDToObject(kv.Key) as Renderer;
                        if (lr != null && lr.gameObject.scene == savedScene && kv.Value != null)
                        {
                            if (liveRenderers == null) liveRenderers = new HashSet<RendererBackupEntry>();
                            liveRenderers.Add(kv.Value);
                        }
                    }
                }
                HashSet<TerrainBackupEntry> liveTerrains = null;
                if (_terrainByInstanceId != null && _terrainByInstanceId.Count > 0)
                {
                    foreach (KeyValuePair<int, TerrainBackupEntry> kv in _terrainByInstanceId)
                    {
                        Terrain lt = EditorUtility.InstanceIDToObject(kv.Key) as Terrain;
                        if (lt != null && lt.gameObject.scene == savedScene && kv.Value != null)
                        {
                            if (liveTerrains == null) liveTerrains = new HashSet<TerrainBackupEntry>();
                            liveTerrains.Add(kv.Value);
                        }
                    }
                }

                string newSceneGuid = AssetDatabase.AssetPathToGUID(savedPath);
                if (PurgeSceneEntriesBeforeSaveAsOverwrite(savedPath, newSceneGuid, oldSceneGuid, saveAsOldPath, liveRenderers, liveTerrains))
                {
                    anyUpdated = true;
                }
            }

            List<int> deadIds = null;
            List<KeyValuePair<int, RendererBackupEntry>> saveAsRebinds = null;

            // Step A: Backfill live same-session Renderer entries (clone on Save As so original scene backup stays intact!)
            if (_rendererByInstanceId != null && _rendererByInstanceId.Count > 0)
            {
                foreach (KeyValuePair<int, RendererBackupEntry> kv in _rendererByInstanceId)
                {
                    UnityEngine.Object obj = EditorUtility.InstanceIDToObject(kv.Key);
                    Renderer r = obj as Renderer;
                    if (r == null)
                    {
                        if (deadIds == null) deadIds = new List<int>();
                        deadIds.Add(kv.Key);
                        continue;
                    }
                    if (r.gameObject.scene != savedScene) continue;

                    RendererBackupEntry entry = kv.Value;
                    if (entry == null) continue;

                    string newGid = GetRendererGlobalId(r);
                    if (string.IsNullOrEmpty(newGid)) continue;
                    string newFb = GetRendererFallbackKey(r);
                    if (string.Equals(entry.globalObjectId, newGid, StringComparison.Ordinal)
                        && string.Equals(entry.fallbackPathKey, newFb, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    // Only clone on genuine Save As when GlobalObjectId actually switched to the new scene file
                    // (ordinary Project-window scene rename + Ctrl+S keeps the same GlobalObjectId and updates fallbackPathKey in-place!)
                    bool isSaveAsToNewScene = isSaveAs
                        && !string.IsNullOrEmpty(entry.globalObjectId)
                        && !string.Equals(entry.globalObjectId, newGid, StringComparison.Ordinal);

                    if (isSaveAsToNewScene)
                    {
                        RendererBackupEntry cloned = new RendererBackupEntry
                        {
                            globalObjectId = newGid,
                            fallbackPathKey = newFb,
                            originalMaterials = new List<MaterialRefData>(entry.originalMaterials)
                        };
                        _db.renderers.Add(cloned);
                        IndexRendererEntry(cloned);
                        if (saveAsRebinds == null) saveAsRebinds = new List<KeyValuePair<int, RendererBackupEntry>>();
                        saveAsRebinds.Add(new KeyValuePair<int, RendererBackupEntry>(kv.Key, cloned));
                        anyUpdated = true;
                    }
                    else
                    {
                        UnindexRendererEntry(entry);
                        entry.globalObjectId = newGid;
                        entry.fallbackPathKey = newFb;
                        IndexRendererEntry(entry);
                        anyUpdated = true;
                    }
                }
            }

            if (deadIds != null)
            {
                for (int i = 0; i < deadIds.Count; i++) _rendererByInstanceId.Remove(deadIds[i]);
            }
            if (saveAsRebinds != null)
            {
                for (int i = 0; i < saveAsRebinds.Count; i++)
                {
                    _rendererByInstanceId[saveAsRebinds[i].Key] = saveAsRebinds[i].Value;
                }
            }

            // Step C: Update live same-session Terrain entries (clone on Save As so original scene terrain backup stays intact!)
            if (_terrainByInstanceId != null && _terrainByInstanceId.Count > 0)
            {
                List<int> deadT = null;
                List<KeyValuePair<int, TerrainBackupEntry>> saveAsTerrainRebinds = null;
                foreach (KeyValuePair<int, TerrainBackupEntry> kv in _terrainByInstanceId)
                {
                    Terrain t = EditorUtility.InstanceIDToObject(kv.Key) as Terrain;
                    if (t == null)
                    {
                        if (deadT == null) deadT = new List<int>();
                        deadT.Add(kv.Key);
                        continue;
                    }
                    if (t.gameObject.scene != savedScene) continue;
                    TerrainBackupEntry te = kv.Value;
                    if (te == null) continue;
                    string newGid = GetComponentGlobalId(t);
                    if (string.IsNullOrEmpty(newGid)) continue;
                    string newFb = GetComponentFallbackKey(t);
                    if (string.Equals(te.globalObjectId, newGid, StringComparison.Ordinal)
                        && string.Equals(te.fallbackPathKey, newFb, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    bool isSaveAsToNewScene = isSaveAs
                        && !string.IsNullOrEmpty(te.globalObjectId)
                        && !string.Equals(te.globalObjectId, newGid, StringComparison.Ordinal);

                    if (isSaveAsToNewScene)
                    {
                        TerrainBackupEntry clonedT = new TerrainBackupEntry
                        {
                            globalObjectId = newGid,
                            fallbackPathKey = newFb,
                            originalMaterial = te.originalMaterial,
                            wasBuiltinDefaultTerrain = te.wasBuiltinDefaultTerrain,
                            originalDrawInstanced = te.originalDrawInstanced
                        };
                        _db.terrains.Add(clonedT);
                        IndexTerrainEntry(clonedT);
                        if (saveAsTerrainRebinds == null) saveAsTerrainRebinds = new List<KeyValuePair<int, TerrainBackupEntry>>();
                        saveAsTerrainRebinds.Add(new KeyValuePair<int, TerrainBackupEntry>(kv.Key, clonedT));
                        anyUpdated = true;
                    }
                    else
                    {
                        UnindexTerrainEntry(te);
                        te.globalObjectId = newGid;
                        te.fallbackPathKey = newFb;
                        IndexTerrainEntry(te);
                        anyUpdated = true;
                    }
                }
                if (deadT != null)
                {
                    for (int i = 0; i < deadT.Count; i++) _terrainByInstanceId.Remove(deadT[i]);
                }
                if (saveAsTerrainRebinds != null)
                {
                    for (int i = 0; i < saveAsTerrainRebinds.Count; i++)
                    {
                        _terrainByInstanceId[saveAsTerrainRebinds[i].Key] = saveAsTerrainRebinds[i].Value;
                    }
                }
            }

            // Step B: Post-Domain-Reload / post-Play-Mode backfill for any pending Renderer or Terrain entries whose globalObjectId is empty
            bool hasPendingUnsavedRenderers = false;
            for (int i = 0; i < _db.renderers.Count; i++)
            {
                RendererBackupEntry e = _db.renderers[i];
                if (e != null && string.IsNullOrEmpty(e.globalObjectId)
                    && (string.IsNullOrEmpty(e.fallbackPathKey) || !e.fallbackPathKey.StartsWith("prefab:", StringComparison.Ordinal)))
                {
                    hasPendingUnsavedRenderers = true;
                    break;
                }
            }
            bool hasPendingUnsavedTerrains = false;
            for (int i = 0; i < _db.terrains.Count; i++)
            {
                TerrainBackupEntry te = _db.terrains[i];
                if (te != null && string.IsNullOrEmpty(te.globalObjectId)
                    && (string.IsNullOrEmpty(te.fallbackPathKey) || !te.fallbackPathKey.StartsWith("prefab:", StringComparison.Ordinal)))
                {
                    hasPendingUnsavedTerrains = true;
                    break;
                }
            }

            if (hasPendingUnsavedRenderers || hasPendingUnsavedTerrains)
            {
                GameObject[] roots = savedScene.GetRootGameObjects();
                for (int g = 0; g < roots.Length; g++)
                {
                    if (roots[g] == null) continue;

                    if (hasPendingUnsavedRenderers)
                    {
                        Renderer[] rs = roots[g].GetComponentsInChildren<Renderer>(true);
                        for (int ri = 0; ri < rs.Length; ri++)
                        {
                            Renderer r = rs[ri];
                            if (r == null) continue;
                            if (preSaveUnsavedRendererIds == null || !preSaveUnsavedRendererIds.Contains(r.GetInstanceID())) continue;

                            string newGid = GetRendererGlobalId(r);
                            // Skip DontSave/invalid objects AND any renderer already indexed under a real saved GlobalObjectId!
                            if (string.IsNullOrEmpty(newGid) || _rendererByGid.ContainsKey(newGid)) continue;

                            string relPath = GetHierarchyRelativePath(r.transform);
                            string savedFb = savedPath + "|" + relPath;

                            RendererBackupEntry matched = null;
                            bool canMatchPending = HasAnyVRCSnowMaterial(r.sharedMaterials) || HasAnyNullSlot(r.sharedMaterials);
                            if (canMatchPending && _pendingRendererByFallback.TryGetValue(savedFb, out RendererBackupEntry bySaved) && bySaved != null)
                            {
                                matched = bySaved;
                            }
                            else if (isFirstSaveOfUnsaved && canMatchPending)
                            {
                                if (_pendingRendererByFallback.TryGetValue("unsaved:|" + relPath, out RendererBackupEntry byEmptyUnsaved)
                                    && byEmptyUnsaved != null)
                                {
                                    matched = byEmptyUnsaved;
                                }
                                else if (_pendingRendererByFallback.TryGetValue("unsaved:" + savedScene.name + "|" + relPath, out RendererBackupEntry byNamedUnsaved)
                                    && byNamedUnsaved != null)
                                {
                                    matched = byNamedUnsaved;
                                }
                                else
                                {
                                    // Handle unsaved scene templates with a non-empty scene.name saved under a different filename
                                    string suffix = "|" + relPath;
                                    for (int ei = _db.renderers.Count - 1; ei >= 0; ei--)
                                    {
                                        RendererBackupEntry cand = _db.renderers[ei];
                                        if (cand != null && string.IsNullOrEmpty(cand.globalObjectId)
                                            && !string.IsNullOrEmpty(cand.fallbackPathKey)
                                            && cand.fallbackPathKey.StartsWith("unsaved:", StringComparison.Ordinal)
                                            && cand.fallbackPathKey.EndsWith(suffix, StringComparison.Ordinal))
                                        {
                                            matched = cand;
                                            break;
                                        }
                                    }
                                }
                            }

                            if (matched == null) continue;

                            if (!string.Equals(matched.globalObjectId, newGid, StringComparison.Ordinal)
                                || !string.Equals(matched.fallbackPathKey, savedFb, StringComparison.Ordinal))
                            {
                                UnindexRendererEntry(matched);
                                matched.globalObjectId = newGid;
                                matched.fallbackPathKey = savedFb;
                                IndexRendererEntry(matched);
                                _rendererByInstanceId[r.GetInstanceID()] = matched;
                                anyUpdated = true;
                            }
                        }
                    }

                    if (hasPendingUnsavedTerrains)
                    {
                        Terrain[] ts = roots[g].GetComponentsInChildren<Terrain>(true);
                        for (int ti = 0; ti < ts.Length; ti++)
                        {
                            Terrain t = ts[ti];
                            if (t == null) continue;
                            if (preSaveUnsavedTerrainIds == null || !preSaveUnsavedTerrainIds.Contains(t.GetInstanceID())) continue;

                            string newGid = GetComponentGlobalId(t);
                            if (string.IsNullOrEmpty(newGid) || _terrainByGid.ContainsKey(newGid)) continue;

                            string relPath = GetHierarchyRelativePath(t.transform);
                            string savedFb = savedPath + "|" + relPath;

                            TerrainBackupEntry matchedT = null;
                            bool canMatchPendingT = IsVRCSnowMaterial(t.materialTemplate) || t.materialTemplate == null;
                            if (canMatchPendingT && _pendingTerrainByFallback.TryGetValue(savedFb, out TerrainBackupEntry bySavedT) && bySavedT != null)
                            {
                                matchedT = bySavedT;
                            }
                            else if (isFirstSaveOfUnsaved && canMatchPendingT)
                            {
                                if (_pendingTerrainByFallback.TryGetValue("unsaved:|" + relPath, out TerrainBackupEntry byEmptyUnsavedT)
                                    && byEmptyUnsavedT != null)
                                {
                                    matchedT = byEmptyUnsavedT;
                                }
                                else if (_pendingTerrainByFallback.TryGetValue("unsaved:" + savedScene.name + "|" + relPath, out TerrainBackupEntry byNamedUnsavedT)
                                    && byNamedUnsavedT != null)
                                {
                                    matchedT = byNamedUnsavedT;
                                }
                                else
                                {
                                    string suffix = "|" + relPath;
                                    for (int ei = _db.terrains.Count - 1; ei >= 0; ei--)
                                    {
                                        TerrainBackupEntry cand = _db.terrains[ei];
                                        if (cand != null && string.IsNullOrEmpty(cand.globalObjectId)
                                            && !string.IsNullOrEmpty(cand.fallbackPathKey)
                                            && cand.fallbackPathKey.StartsWith("unsaved:", StringComparison.Ordinal)
                                            && cand.fallbackPathKey.EndsWith(suffix, StringComparison.Ordinal))
                                        {
                                            matchedT = cand;
                                            break;
                                        }
                                    }
                                }
                            }

                            if (matchedT == null) continue;

                            if (!string.Equals(matchedT.globalObjectId, newGid, StringComparison.Ordinal)
                                || !string.Equals(matchedT.fallbackPathKey, savedFb, StringComparison.Ordinal))
                            {
                                UnindexTerrainEntry(matchedT);
                                matchedT.globalObjectId = newGid;
                                matchedT.fallbackPathKey = savedFb;
                                IndexTerrainEntry(matchedT);
                                _terrainByInstanceId[t.GetInstanceID()] = matchedT;
                                anyUpdated = true;
                            }
                        }
                    }
                }
            }

            // Step B2: Post-Domain-Reload "Save As" cloning (derives old GlobalObjectId FIRST so renamed/reparented/reordered renderers & terrains stay 100% intact!)
            if (isSaveAs)
            {
                GameObject[] roots = savedScene.GetRootGameObjects();
                for (int g = 0; g < roots.Length; g++)
                {
                    if (roots[g] == null) continue;
                    Renderer[] rs = roots[g].GetComponentsInChildren<Renderer>(true);
                    for (int ri = 0; ri < rs.Length; ri++)
                    {
                        Renderer r = rs[ri];
                        if (r == null) continue;
                        string newGid = GetRendererGlobalId(r);
                        if (string.IsNullOrEmpty(newGid) || _rendererByGid.ContainsKey(newGid)) continue;

                        string relPath = GetHierarchyRelativePath(r.transform);
                        RendererBackupEntry srcEntry = null;
                        bool moveUnsavedFromOldScene = false;
                        string derivedOldGid = DeriveOldSceneGlobalId(newGid, oldSceneGuid);
                        if (!string.IsNullOrEmpty(derivedOldGid))
                        {
                            _rendererByGid.TryGetValue(derivedOldGid, out srcEntry);
                        }
                        if (srcEntry == null
                            && preSaveUnsavedRendererIds != null
                            && preSaveUnsavedRendererIds.Contains(r.GetInstanceID())
                            && (HasAnyVRCSnowMaterial(r.sharedMaterials) || HasAnyNullSlot(r.sharedMaterials))
                            && _pendingRendererByFallback.TryGetValue(saveAsOldPath + "|" + relPath, out RendererBackupEntry fbEntry)
                            && fbEntry != null)
                        {
                            // Only accept an empty-GID unsaved-object entry from SceneA (NEVER shadowed by saved entries & NEVER hijacks a deleted saved object!),
                            // and move it to SceneB so no empty-GID orphan remains under SceneA!
                            srcEntry = fbEntry;
                            moveUnsavedFromOldScene = true;
                        }

                        if (srcEntry != null
                            && srcEntry.originalMaterials != null
                            && srcEntry.originalMaterials.Count > 0)
                        {
                            if (moveUnsavedFromOldScene)
                            {
                                UnindexRendererEntry(srcEntry);
                                srcEntry.globalObjectId = newGid;
                                srcEntry.fallbackPathKey = savedPath + "|" + relPath;
                                IndexRendererEntry(srcEntry);
                                _rendererByInstanceId[r.GetInstanceID()] = srcEntry;
                            }
                            else
                            {
                                RendererBackupEntry cloned = new RendererBackupEntry
                                {
                                    globalObjectId = newGid,
                                    fallbackPathKey = savedPath + "|" + relPath,
                                    originalMaterials = new List<MaterialRefData>(srcEntry.originalMaterials)
                                };
                                _db.renderers.Add(cloned);
                                IndexRendererEntry(cloned);
                                _rendererByInstanceId[r.GetInstanceID()] = cloned;
                            }
                            anyUpdated = true;
                        }
                    }

                    Terrain[] ts = roots[g].GetComponentsInChildren<Terrain>(true);
                    for (int ti = 0; ti < ts.Length; ti++)
                    {
                        Terrain t = ts[ti];
                        if (t == null) continue;
                        string newGid = GetComponentGlobalId(t);
                        if (string.IsNullOrEmpty(newGid) || _terrainByGid.ContainsKey(newGid)) continue;

                        string relPath = GetHierarchyRelativePath(t.transform);
                        TerrainBackupEntry srcT = null;
                        bool moveUnsavedTerrainFromOldScene = false;
                        string derivedOldGid = DeriveOldSceneGlobalId(newGid, oldSceneGuid);
                        if (!string.IsNullOrEmpty(derivedOldGid))
                        {
                            _terrainByGid.TryGetValue(derivedOldGid, out srcT);
                        }
                        if (srcT == null
                            && preSaveUnsavedTerrainIds != null
                            && preSaveUnsavedTerrainIds.Contains(t.GetInstanceID())
                            && (IsVRCSnowMaterial(t.materialTemplate) || t.materialTemplate == null)
                            && _pendingTerrainByFallback.TryGetValue(saveAsOldPath + "|" + relPath, out TerrainBackupEntry fbT)
                            && fbT != null)
                        {
                            srcT = fbT;
                            moveUnsavedTerrainFromOldScene = true;
                        }
                        if (srcT != null)
                        {
                            if (moveUnsavedTerrainFromOldScene)
                            {
                                UnindexTerrainEntry(srcT);
                                srcT.globalObjectId = newGid;
                                srcT.fallbackPathKey = savedPath + "|" + relPath;
                                IndexTerrainEntry(srcT);
                                _terrainByInstanceId[t.GetInstanceID()] = srcT;
                            }
                            else
                            {
                                TerrainBackupEntry clonedT = new TerrainBackupEntry
                                {
                                    globalObjectId = newGid,
                                    fallbackPathKey = savedPath + "|" + relPath,
                                    originalMaterial = srcT.originalMaterial,
                                    wasBuiltinDefaultTerrain = srcT.wasBuiltinDefaultTerrain,
                                    originalDrawInstanced = srcT.originalDrawInstanced
                                };
                                _db.terrains.Add(clonedT);
                                IndexTerrainEntry(clonedT);
                                _terrainByInstanceId[t.GetInstanceID()] = clonedT;
                            }
                            anyUpdated = true;
                        }
                    }
                }
            }

            if (anyUpdated)
            {
                SaveToDisk();
            }
        }

        private static string GetDiskPath()
        {
            string projRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            return Path.Combine(projRoot, BackupRelativePath);
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            _db = new BackupDatabase();
            _rendererByGid = new Dictionary<string, RendererBackupEntry>(StringComparer.Ordinal);
            _rendererByFallback = new Dictionary<string, RendererBackupEntry>(StringComparer.OrdinalIgnoreCase);
            _pendingRendererByFallback = new Dictionary<string, RendererBackupEntry>(StringComparer.OrdinalIgnoreCase);
            _rendererByInstanceId = new Dictionary<int, RendererBackupEntry>();
            _materialByGuid = new Dictionary<string, MaterialShaderBackupEntry>(StringComparer.Ordinal);
            _terrainByGid = new Dictionary<string, TerrainBackupEntry>(StringComparer.Ordinal);
            _terrainByFallback = new Dictionary<string, TerrainBackupEntry>(StringComparer.OrdinalIgnoreCase);
            _pendingTerrainByFallback = new Dictionary<string, TerrainBackupEntry>(StringComparer.OrdinalIgnoreCase);
            _terrainByInstanceId = new Dictionary<int, TerrainBackupEntry>();

            string path = GetDiskPath();
            if (!File.Exists(path)) return;

            try
            {
                string json = File.ReadAllText(path);
                if (!string.IsNullOrEmpty(json))
                {
                    BackupDatabase parsed = JsonUtility.FromJson<BackupDatabase>(json);
                    if (parsed != null)
                    {
                        _db = parsed;
                        if (_db.renderers == null) _db.renderers = new List<RendererBackupEntry>();
                        if (_db.materials == null) _db.materials = new List<MaterialShaderBackupEntry>();
                        if (_db.terrains == null) _db.terrains = new List<TerrainBackupEntry>();
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VRCSnow] Failed to read material backup ledger, starting clean: " + ex.Message);
                _db = new BackupDatabase();
            }

            RebuildIndices();
        }

        private static void IndexRendererEntry(RendererBackupEntry e)
        {
            if (e == null) return;
            if (!string.IsNullOrEmpty(e.globalObjectId))
            {
                _rendererByGid[e.globalObjectId] = e;
                if (!string.IsNullOrEmpty(e.fallbackPathKey)) _rendererByFallback[e.fallbackPathKey] = e;
            }
            else if (!string.IsNullOrEmpty(e.fallbackPathKey))
            {
                _pendingRendererByFallback[e.fallbackPathKey] = e;
            }
        }

        private static void UnindexRendererEntry(RendererBackupEntry e)
        {
            if (e == null) return;
            if (!string.IsNullOrEmpty(e.globalObjectId)
                && _rendererByGid.TryGetValue(e.globalObjectId, out RendererBackupEntry curG) && ReferenceEquals(curG, e))
            {
                _rendererByGid.Remove(e.globalObjectId);
            }
            if (!string.IsNullOrEmpty(e.fallbackPathKey))
            {
                if (_rendererByFallback.TryGetValue(e.fallbackPathKey, out RendererBackupEntry curF) && ReferenceEquals(curF, e))
                {
                    _rendererByFallback.Remove(e.fallbackPathKey);
                }
                if (_pendingRendererByFallback.TryGetValue(e.fallbackPathKey, out RendererBackupEntry curP) && ReferenceEquals(curP, e))
                {
                    _pendingRendererByFallback.Remove(e.fallbackPathKey);
                }
            }
        }

        private static void IndexTerrainEntry(TerrainBackupEntry e)
        {
            if (e == null) return;
            if (!string.IsNullOrEmpty(e.globalObjectId))
            {
                _terrainByGid[e.globalObjectId] = e;
                if (!string.IsNullOrEmpty(e.fallbackPathKey)) _terrainByFallback[e.fallbackPathKey] = e;
            }
            else if (!string.IsNullOrEmpty(e.fallbackPathKey))
            {
                _pendingTerrainByFallback[e.fallbackPathKey] = e;
            }
        }

        private static void UnindexTerrainEntry(TerrainBackupEntry e)
        {
            if (e == null) return;
            if (!string.IsNullOrEmpty(e.globalObjectId)
                && _terrainByGid.TryGetValue(e.globalObjectId, out TerrainBackupEntry curG) && ReferenceEquals(curG, e))
            {
                _terrainByGid.Remove(e.globalObjectId);
            }
            if (!string.IsNullOrEmpty(e.fallbackPathKey))
            {
                if (_terrainByFallback.TryGetValue(e.fallbackPathKey, out TerrainBackupEntry curF) && ReferenceEquals(curF, e))
                {
                    _terrainByFallback.Remove(e.fallbackPathKey);
                }
                if (_pendingTerrainByFallback.TryGetValue(e.fallbackPathKey, out TerrainBackupEntry curP) && ReferenceEquals(curP, e))
                {
                    _pendingTerrainByFallback.Remove(e.fallbackPathKey);
                }
            }
        }

        private static void RebuildIndices()
        {
            _rendererByGid.Clear();
            _rendererByFallback.Clear();
            _pendingRendererByFallback.Clear();
            _materialByGuid.Clear();
            _terrainByGid.Clear();
            _terrainByFallback.Clear();
            _pendingTerrainByFallback.Clear();

            for (int i = 0; i < _db.renderers.Count; i++)
            {
                IndexRendererEntry(_db.renderers[i]);
            }
            for (int i = 0; i < _db.materials.Count; i++)
            {
                MaterialShaderBackupEntry e = _db.materials[i];
                if (e == null || string.IsNullOrEmpty(e.materialGuid)) continue;
                _materialByGuid[e.materialGuid] = e;
            }
            for (int i = 0; i < _db.terrains.Count; i++)
            {
                IndexTerrainEntry(_db.terrains[i]);
            }
        }

        private static void TouchRendererEntryLRU(RendererBackupEntry e)
        {
            if (e == null || _db == null || _db.renderers.Count <= 1) return;
            int idx = _db.renderers.IndexOf(e);
            if (idx >= 0 && idx < _db.renderers.Count - 1)
            {
                _db.renderers.RemoveAt(idx);
                _db.renderers.Add(e);
            }
        }

        private static void TouchMaterialEntryLRU(MaterialShaderBackupEntry e)
        {
            if (e == null || _db == null || _db.materials.Count <= 1) return;
            int idx = _db.materials.IndexOf(e);
            if (idx >= 0 && idx < _db.materials.Count - 1)
            {
                _db.materials.RemoveAt(idx);
                _db.materials.Add(e);
            }
        }

        public static void SaveToDisk()
        {
            if (!_loaded || _db == null) return;
            string tmpPath = null;
            try
            {
                // LRU eviction on massive multi-scene projects
                if (_db.renderers.Count > MaxRendererEntries)
                {
                    int removeCount = _db.renderers.Count - MaxRendererEntries;
                    HashSet<RendererBackupEntry> evicted = new HashSet<RendererBackupEntry>();
                    for (int i = 0; i < removeCount; i++) evicted.Add(_db.renderers[i]);
                    _db.renderers.RemoveRange(0, removeCount);
                    if (_rendererByInstanceId != null && _rendererByInstanceId.Count > 0)
                    {
                        List<int> dropIds = new List<int>();
                        foreach (KeyValuePair<int, RendererBackupEntry> kv in _rendererByInstanceId)
                        {
                            if (evicted.Contains(kv.Value)) dropIds.Add(kv.Key);
                        }
                        for (int i = 0; i < dropIds.Count; i++) _rendererByInstanceId.Remove(dropIds[i]);
                    }
                    RebuildIndices();
                }
                if (_db.materials.Count > MaxMaterialEntries)
                {
                    _db.materials.RemoveRange(0, _db.materials.Count - MaxMaterialEntries);
                    RebuildIndices();
                }

                string path = GetDiskPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                tmpPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tmpPath, JsonUtility.ToJson(_db, false));
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmpPath, path, null);
                    }
                    catch
                    {
                        File.Copy(tmpPath, path, true);
                        try { File.Delete(tmpPath); } catch { }
                    }
                }
                else
                {
                    File.Move(tmpPath, path);
                }
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrEmpty(tmpPath) && File.Exists(tmpPath))
                {
                    try { File.Delete(tmpPath); } catch { }
                }
                Debug.LogWarning("[VRCSnow] Failed to write material backup ledger: " + ex.Message);
            }
        }

        private static string GetComponentGlobalId(Component c)
        {
            if (c == null || !c.gameObject.scene.IsValid() || string.IsNullOrEmpty(c.gameObject.scene.path))
            {
                return string.Empty;
            }
            if (PrefabStageUtility.GetPrefabStage(c.gameObject) != null)
            {
                return string.Empty;
            }
            try
            {
                GlobalObjectId gid = GlobalObjectId.GetGlobalObjectIdSlow(c);
                bool isFromPrefabAsset = PrefabUtility.GetCorrespondingObjectFromSource(c) != null;
                if (gid.identifierType == 0
                    || gid.assetGUID.Empty()
                    || gid.targetObjectId == 0
                    || (isFromPrefabAsset && gid.targetPrefabId == 0))
                {
                    return string.Empty;
                }
                return gid.ToString() ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string GetComponentFallbackKey(Component c)
        {
            if (c == null || c.gameObject == null) return string.Empty;

            string scopePrefix;
            PrefabStage stage = PrefabStageUtility.GetPrefabStage(c.gameObject);
            if (stage != null && !string.IsNullOrEmpty(stage.assetPath))
            {
                scopePrefix = "prefab:" + NormalizeScenePath(stage.assetPath);
            }
            else if (c.gameObject.scene.IsValid())
            {
                Scene sc = c.gameObject.scene;
                string normScenePath = NormalizeScenePath(sc.path);
                scopePrefix = string.IsNullOrEmpty(normScenePath) ? ("unsaved:" + sc.name) : normScenePath;
            }
            else
            {
                scopePrefix = "unknown";
            }

            return scopePrefix + "|" + GetHierarchyRelativePath(c.transform);
        }

        private static string GetRendererGlobalId(Renderer r) => GetComponentGlobalId(r);

        private static string GetRendererFallbackKey(Renderer r) => GetComponentFallbackKey(r);

        private static bool HasAnyNullSlot(Material[] mats)
        {
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) return true;
            }
            return false;
        }

        public static void RecordTerrainBeforeSnow(Terrain t)
        {
            if (Application.isPlaying || t == null || !t.gameObject.scene.IsValid()) return;
            EnsureLoaded();
            if (IsVRCSnowMaterial(t.materialTemplate)) return;

            TerrainBackupEntry existing = FindTerrainEntry(t);
            // If M_VRCSnow_SnowTerrain was deleted (leaving materialTemplate == null) while a backup already exists,
            // preserve the original custom terrain material and originalDrawInstanced!
            if (existing != null && t.materialTemplate == null) return;
            string gid = GetComponentGlobalId(t);
            string fb = GetComponentFallbackKey(t);
            Material curMat = t.materialTemplate;
            Material builtinDef = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Terrain-Standard.mat");
            bool isBuiltinDef = (curMat == null || curMat == builtinDef || (curMat.name == "Default-Terrain-Standard" && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(curMat))));

            if (existing == null)
            {
                existing = new TerrainBackupEntry();
                _db.terrains.Add(existing);
            }
            else
            {
                UnindexTerrainEntry(existing);
            }

            existing.globalObjectId = gid;
            existing.fallbackPathKey = fb;
            existing.wasBuiltinDefaultTerrain = isBuiltinDef;
            existing.originalMaterial = isBuiltinDef ? new MaterialRefData { isBuiltinDefault = true } : CaptureMaterialRef(curMat);
            existing.originalDrawInstanced = t.drawInstanced;

            IndexTerrainEntry(existing);
            _terrainByInstanceId[t.GetInstanceID()] = existing;
            SaveToDisk();
        }

        public static TerrainBackupEntry FindTerrainEntry(Terrain t)
        {
            EnsureLoaded();
            if (t == null) return null;
            if (_terrainByInstanceId.TryGetValue(t.GetInstanceID(), out TerrainBackupEntry byInst) && byInst != null)
            {
                return byInst;
            }
            string gid = GetComponentGlobalId(t);
            if (!string.IsNullOrEmpty(gid) && _terrainByGid.TryGetValue(gid, out TerrainBackupEntry byGid))
            {
                _terrainByInstanceId[t.GetInstanceID()] = byGid;
                return byGid;
            }
            string fb = GetComponentFallbackKey(t);
            if (!string.IsNullOrEmpty(fb))
            {
                if (string.IsNullOrEmpty(gid))
                {
                    if (_pendingTerrainByFallback.TryGetValue(fb, out TerrainBackupEntry byPending) && byPending != null)
                    {
                        int curId = t.GetInstanceID();
                        int otherOwnerId = 0;
                        bool hasOtherOwner = false;
                        foreach (KeyValuePair<int, TerrainBackupEntry> kv in _terrainByInstanceId)
                        {
                            if (kv.Key != curId && ReferenceEquals(kv.Value, byPending))
                            {
                                otherOwnerId = kv.Key;
                                hasOtherOwner = true;
                                break;
                            }
                        }
                        if (hasOtherOwner)
                        {
                            Terrain liveOwner = EditorUtility.InstanceIDToObject(otherOwnerId) as Terrain;
                            if (liveOwner != null)
                            {
                                string ownerFb = GetComponentFallbackKey(liveOwner);
                                if (!string.IsNullOrEmpty(ownerFb) && !string.Equals(byPending.fallbackPathKey, ownerFb, StringComparison.Ordinal))
                                {
                                    UnindexTerrainEntry(byPending);
                                    byPending.fallbackPathKey = ownerFb;
                                    IndexTerrainEntry(byPending);
                                }
                            }
                            else
                            {
                                _terrainByInstanceId.Remove(otherOwnerId);
                                if (fb.StartsWith("prefab:", StringComparison.Ordinal))
                                {
                                    _terrainByInstanceId[curId] = byPending;
                                    return byPending;
                                }
                                UnindexTerrainEntry(byPending);
                                _db.terrains.Remove(byPending);
                            }
                            return null;
                        }
                        _terrainByInstanceId[curId] = byPending;
                        return byPending;
                    }
                }
                else if (_terrainByFallback.TryGetValue(fb, out TerrainBackupEntry byFb)
                    && byFb != null
                    && string.Equals(gid, byFb.globalObjectId, StringComparison.Ordinal))
                {
                    _terrainByInstanceId[t.GetInstanceID()] = byFb;
                    return byFb;
                }
            }
            return null;
        }

        public static bool TryResolveTerrainRestore(Terrain t, out Material restoredMat, out bool restoreDrawInstanced, out bool hasBackup)
        {
            Material builtinDef = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Terrain-Standard.mat");
            restoredMat = builtinDef;
            restoreDrawInstanced = t != null && t.drawInstanced;
            hasBackup = false;
            if (t == null) return false;

            TerrainBackupEntry entry = FindTerrainEntry(t);
            if (entry == null) return false;

            hasBackup = true;
            restoreDrawInstanced = entry.originalDrawInstanced;
            if (entry.wasBuiltinDefaultTerrain)
            {
                restoredMat = builtinDef;
                return true;
            }
            if (TryResolveMaterialRef(entry.originalMaterial, out Material orig) && orig != null && !IsVRCSnowMaterial(orig))
            {
                restoredMat = orig;
                return true;
            }
            restoredMat = builtinDef;
            return true;
        }

        private static bool IsVRCSnowMaterial(Material m)
        {
            return m != null && m.shader != null && m.shader.name.StartsWith("VRCSnow/", StringComparison.Ordinal);
        }

        private static bool HasAnyVRCSnowMaterial(Material[] mats)
        {
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (IsVRCSnowMaterial(mats[i])) return true;
            }
            return false;
        }

        private static MaterialRefData CaptureMaterialRef(Material mat)
        {
            MaterialRefData data = new MaterialRefData();
            if (mat == null)
            {
                data.isNull = true;
                return data;
            }
            string path = AssetDatabase.GetAssetPath(mat);
            if (!string.IsNullOrEmpty(path)
                && (path.IndexOf("unity_builtin_extra", StringComparison.OrdinalIgnoreCase) >= 0
                    || path.IndexOf("unity default resources", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                data.isBuiltinDefault = true;
                data.subAssetName = mat.name;
                return data;
            }
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mat, out string guid, out long localId) && !string.IsNullOrEmpty(guid))
            {
                data.guid = guid;
                data.localFileId = localId;
                data.subAssetName = mat.name;
                return data;
            }
            // Runtime / scene-only procedural material not saved to disk: keep isNull=false with empty guid
            // so TryResolveMaterialRef reports it as missing instead of overwriting the slot with pink null!
            data.isNull = false;
            data.guid = string.Empty;
            data.subAssetName = mat.name;
            return data;
        }

        private static bool TryResolveMaterialRef(MaterialRefData data, out Material mat)
        {
            mat = null;
            if (data == null) return false;
            if (data.isNull) return true;

            if (data.isBuiltinDefault)
            {
                string builtinName = string.IsNullOrEmpty(data.subAssetName) ? "Default-Material" : data.subAssetName;
                try { mat = AssetDatabase.GetBuiltinExtraResource<Material>(builtinName + ".mat"); } catch { mat = null; }
                if (mat == null) { try { mat = Resources.GetBuiltinResource<Material>(builtinName + ".mat"); } catch { mat = null; } }
                if (mat == null) { try { mat = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat"); } catch { mat = null; } }
                return mat != null;
            }

            if (string.IsNullOrEmpty(data.guid)) return false;
            string assetPath = AssetDatabase.GUIDToAssetPath(data.guid);
            if (string.IsNullOrEmpty(assetPath)) return false;

            // Fast path: standalone .mat asset
            if (assetPath.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
            {
                mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
                if (mat != null) return true;
            }

            // Embedded FBX / multi-sub-asset material lookup: match exact localFileId first, then subAssetName
            UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            Material nameFallback = null;
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (!(all[i] is Material cand)) continue;
                    if (data.localFileId != 0
                        && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(cand, out _, out long candId)
                        && candId == data.localFileId)
                    {
                        mat = cand;
                        return true;
                    }
                    if (nameFallback == null && !string.IsNullOrEmpty(data.subAssetName) && cand.name == data.subAssetName)
                    {
                        nameFallback = cand;
                    }
                }
            }
            if (nameFallback != null)
            {
                mat = nameFallback;
                return true;
            }
            return false;
        }

        private static RendererBackupEntry FindRendererEntry(Renderer r)
        {
            EnsureLoaded();
            if (r == null) return null;

            if (_rendererByInstanceId.TryGetValue(r.GetInstanceID(), out RendererBackupEntry byInst) && byInst != null)
            {
                return byInst;
            }

            string gid = GetRendererGlobalId(r);
            if (!string.IsNullOrEmpty(gid) && _rendererByGid.TryGetValue(gid, out RendererBackupEntry byGid))
            {
                _rendererByInstanceId[r.GetInstanceID()] = byGid;
                return byGid;
            }

            string fb = GetRendererFallbackKey(r);
            if (!string.IsNullOrEmpty(fb))
            {
                // Only unsaved/PrefabStage objects (empty GID) query _pendingRendererByFallback so a discarded pending entry
                // can NEVER hijack an unrelated saved object, while saved entries can NEVER shadow an unsaved object!
                if (string.IsNullOrEmpty(gid))
                {
                    if (_pendingRendererByFallback.TryGetValue(fb, out RendererBackupEntry byPending) && byPending != null)
                    {
                        int curId = r.GetInstanceID();
                        int otherOwnerId = 0;
                        bool hasOtherOwner = false;
                        foreach (KeyValuePair<int, RendererBackupEntry> kv in _rendererByInstanceId)
                        {
                            if (kv.Key != curId && ReferenceEquals(kv.Value, byPending))
                            {
                                otherOwnerId = kv.Key;
                                hasOtherOwner = true;
                                break;
                            }
                        }
                        if (hasOtherOwner)
                        {
                            Renderer liveOwner = EditorUtility.InstanceIDToObject(otherOwnerId) as Renderer;
                            if (liveOwner != null)
                            {
                                string ownerFb = GetRendererFallbackKey(liveOwner);
                                if (!string.IsNullOrEmpty(ownerFb) && !string.Equals(byPending.fallbackPathKey, ownerFb, StringComparison.Ordinal))
                                {
                                    UnindexRendererEntry(byPending);
                                    byPending.fallbackPathKey = ownerFb;
                                    IndexRendererEntry(byPending);
                                }
                            }
                            else
                            {
                                _rendererByInstanceId.Remove(otherOwnerId);
                                if (fb.StartsWith("prefab:", StringComparison.Ordinal))
                                {
                                    _rendererByInstanceId[curId] = byPending;
                                    return byPending;
                                }
                                UnindexRendererEntry(byPending);
                                _db.renderers.Remove(byPending);
                            }
                            return null;
                        }
                        _rendererByInstanceId[curId] = byPending;
                        return byPending;
                    }
                }
                else if (_rendererByFallback.TryGetValue(fb, out RendererBackupEntry byFb)
                    && byFb != null
                    && string.Equals(gid, byFb.globalObjectId, StringComparison.Ordinal))
                {
                    _rendererByInstanceId[r.GetInstanceID()] = byFb;
                    return byFb;
                }
            }
            return null;
        }

        private static bool IsStillWearingConvertedSnowRelativeToBackup(Material[] cur, RendererBackupEntry existing)
        {
            if (cur == null || existing == null || existing.originalMaterials == null) return false;
            for (int s = 0; s < cur.Length; s++)
            {
                Material curMat = cur[s];
                if (curMat == null)
                {
                    // If Materials/Converted/ was deleted leaving a null slot where the backup recorded a real original material,
                    // keep the renderer in converted state so re-converting another slot never overwrites this slot with isNull=true!
                    if (s < existing.originalMaterials.Count && existing.originalMaterials[s] != null && !existing.originalMaterials[s].isNull)
                    {
                        return true;
                    }
                    continue;
                }
                if (!IsVRCSnowMaterial(curMat)) continue;

                // If slot was originally non-VRCSnow (or different from curMat), renderer is still in converted state!
                if (s >= existing.originalMaterials.Count) return true;
                if (!TryResolveMaterialRef(existing.originalMaterials[s], out Material origMat)) return true;
                if (!IsVRCSnowMaterial(origMat) || origMat != curMat) return true;
            }
            return false;
        }

        /// <summary>
        /// Records a Renderer's pre-snow sharedMaterials BEFORE modifying them.
        /// Never overwrites an existing backup while the renderer is still wearing converted VRCSnow materials,
        /// and never poisons the ledger with unknown v1.2.2 snow clones during SetObjectsSnowRule edits!
        /// </summary>
        public static void RecordRendererBeforeSnow(Renderer r, bool isFromSnowRuleEdit = false)
        {
            if (Application.isPlaying) return;
            EnsureLoaded();
            if (r == null || !r.gameObject.scene.IsValid()) return;
            Material[] cur = r.sharedMaterials;
            if (cur == null || cur.Length == 0) return;

            RendererBackupEntry existing = FindRendererEntry(r);
            if (existing != null && IsStillWearingConvertedSnowRelativeToBackup(cur, existing))
            {
                // Preserve original pre-snow materials on already-snow slots, while refreshing any non-snow slot
                // the artist edited (e.g. replaced Slot 1 from M_Wall -> M_NewBrick before converting Slot 1 too)!
                bool refreshedAnySlot = false;
                if (existing.originalMaterials != null)
                {
                    while (existing.originalMaterials.Count < cur.Length)
                    {
                        existing.originalMaterials.Add(CaptureMaterialRef(cur[existing.originalMaterials.Count]));
                        refreshedAnySlot = true;
                    }
                    for (int s = 0; s < cur.Length; s++)
                    {
                        if (cur[s] != null && !IsVRCSnowMaterial(cur[s]))
                        {
                            if (!TryResolveMaterialRef(existing.originalMaterials[s], out Material recordedM) || recordedM != cur[s])
                            {
                                existing.originalMaterials[s] = CaptureMaterialRef(cur[s]);
                                refreshedAnySlot = true;
                            }
                        }
                    }
                }
                string curFb = GetRendererFallbackKey(r);
                if (!string.IsNullOrEmpty(curFb) && !string.Equals(existing.fallbackPathKey, curFb, StringComparison.Ordinal))
                {
                    UnindexRendererEntry(existing);
                    existing.fallbackPathKey = curFb;
                    IndexRendererEntry(existing);
                    refreshedAnySlot = true;
                }
                TouchRendererEntryLRU(existing);
                if (refreshedAnySlot) SaveToDisk();
                return;
            }

            if (existing == null && isFromSnowRuleEdit)
            {
                // SetObjectsSnowRule only swaps VRCSnow slots -> isolated VRCSnow clones.
                // If an older v1.2.2 object has no backup yet and wears an unknown snow clone (not in _materialByGuid),
                // do NOT create a poison backup entry that would block Tier 2 Prefab revert!
                for (int i = 0; i < cur.Length; i++)
                {
                    if (IsVRCSnowMaterial(cur[i]) && !CanRevertMaterialShader(cur[i]))
                    {
                        return;
                    }
                }
            }

            // Allow recording if at least one slot is non-VRCSnow OR is an in-place snow material tracked in _materialByGuid
            // (so in-place -> cloned follow-up conversion still creates a Tier 1 -> Tier 3 revert chain!)
            bool anyRecordableOrigin = false;
            for (int i = 0; i < cur.Length; i++)
            {
                if (cur[i] != null && (!IsVRCSnowMaterial(cur[i]) || CanRevertMaterialShader(cur[i])))
                {
                    anyRecordableOrigin = true;
                    break;
                }
            }
            if (!anyRecordableOrigin) return;

            string gid = GetRendererGlobalId(r);
            string fb = GetRendererFallbackKey(r);
            if (existing == null)
            {
                existing = new RendererBackupEntry();
                _db.renderers.Add(existing);
            }
            else
            {
                UnindexRendererEntry(existing);
                TouchRendererEntryLRU(existing);
            }

            existing.globalObjectId = gid;
            existing.fallbackPathKey = fb;
            existing.originalMaterials.Clear();
            for (int i = 0; i < cur.Length; i++)
            {
                existing.originalMaterials.Add(CaptureMaterialRef(cur[i]));
            }

            IndexRendererEntry(existing);
            _rendererByInstanceId[r.GetInstanceID()] = existing;
        }

        private static int ReadSerializedCustomRenderQueue(Material mat)
        {
            if (mat == null) return -1;
            try
            {
                using (SerializedObject so = new SerializedObject(mat))
                {
                    SerializedProperty prop = so.FindProperty("m_CustomRenderQueue");
                    if (prop != null && prop.propertyType == SerializedPropertyType.Integer)
                    {
                        return prop.intValue;
                    }
                }
            }
            catch { }
            return (mat.shader != null && mat.renderQueue == mat.shader.renderQueue) ? -1 : mat.renderQueue;
        }

        private static string ReadSerializedRenderTypeOverride(Material mat)
        {
            if (mat == null) return string.Empty;
            try
            {
                using (SerializedObject so = new SerializedObject(mat))
                {
                    SerializedProperty map = so.FindProperty("stringTagMap");
                    if (map != null && map.isArray)
                    {
                        for (int i = 0; i < map.arraySize; i++)
                        {
                            SerializedProperty pair = map.GetArrayElementAtIndex(i);
                            SerializedProperty k = pair.FindPropertyRelative("first");
                            SerializedProperty v = pair.FindPropertyRelative("second");
                            if (k != null && v != null && string.Equals(k.stringValue, "RenderType", StringComparison.Ordinal))
                            {
                                return v.stringValue ?? string.Empty;
                            }
                        }
                    }
                }
            }
            catch { }
            return string.Empty;
        }

        /// <summary>
        /// Records a standalone .mat asset's original shader before an in-place upgrade.
        /// Never overwrites an existing backup if the material is already using a VRCSnow shader!
        /// </summary>
        public static void RecordMaterialShaderBeforeInPlaceUpgrade(Material mat)
        {
            if (Application.isPlaying) return;
            EnsureLoaded();
            if (mat == null || mat.shader == null) return;
            if (mat.shader.name.StartsWith("VRCSnow/", StringComparison.Ordinal)) return;

            string path = AssetDatabase.GetAssetPath(mat);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) return;
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid)) return;

            int customQueue = ReadSerializedCustomRenderQueue(mat);
            string rtOverride = ReadSerializedRenderTypeOverride(mat);
            if (_materialByGuid.TryGetValue(guid, out MaterialShaderBackupEntry existing))
            {
                existing.originalShaderName = mat.shader.name;
                existing.originalRenderQueue = customQueue;
                existing.originalEnableInstancing = mat.enableInstancing;
                existing.originalRenderTypeOverride = rtOverride;
                TouchMaterialEntryLRU(existing);
                return;
            }

            MaterialShaderBackupEntry entry = new MaterialShaderBackupEntry
            {
                materialGuid = guid,
                originalShaderName = mat.shader.name,
                originalRenderQueue = customQueue,
                originalEnableInstancing = mat.enableInstancing,
                originalRenderTypeOverride = rtOverride
            };
            _db.materials.Add(entry);
            _materialByGuid[guid] = entry;
        }

        private static bool TryBuildTier1Restore(
            Renderer r,
            RendererBackupEntry entry,
            out Material[] restored,
            out bool anySlotChanged,
            out bool anyMissing)
        {
            restored = null;
            anySlotChanged = false;
            anyMissing = false;
            if (r == null || entry == null || entry.originalMaterials == null || entry.originalMaterials.Count == 0)
            {
                return false;
            }

            Material[] current = r.sharedMaterials;
            int count = (current != null && current.Length > 0) ? current.Length : entry.originalMaterials.Count;
            restored = new Material[count];
            int resolvedSlots = 0;

            for (int s = 0; s < count; s++)
            {
                Material curSlot = (current != null && s < current.Length) ? current[s] : null;
                if (s >= entry.originalMaterials.Count)
                {
                    restored[s] = curSlot;
                    continue;
                }
                // Preserve user-edited non-snow material slots (e.g., replaced glass slot) — only restore slots currently wearing VRCSnow!
                if (curSlot != null && !IsVRCSnowMaterial(curSlot))
                {
                    restored[s] = curSlot;
                    continue;
                }
                MaterialRefData refData = entry.originalMaterials[s];
                if (TryResolveMaterialRef(refData, out Material origMat))
                {
                    restored[s] = origMat;
                    resolvedSlots++;
                    if (origMat != curSlot) anySlotChanged = true;
                }
                else
                {
                    anyMissing = true;
                    restored[s] = curSlot;
                }
            }

            return resolvedSlots > 0 && anySlotChanged;
        }

        private static bool IsSlotAlreadyMatchingKnownOrigin(RendererBackupEntry knownEntry, int slotIndex, Material curMat)
        {
            if (knownEntry == null || knownEntry.originalMaterials == null) return false;
            if (slotIndex < 0 || slotIndex >= knownEntry.originalMaterials.Count) return false;
            return TryResolveMaterialRef(knownEntry.originalMaterials[slotIndex], out Material origM) && origM == curMat;
        }

        /// <summary>
        /// Per-slot Prefab override check: returns true ONLY if at least one m_Materials slot is currently overridden
        /// to an UNTRACKED VRCSnow shader (neither owned by Tier 3 in-place shader backup nor already matching Tier 1 original!)
        /// while the source Prefab's corresponding slot exists and is NOT a VRCSnow shader!
        /// </summary>
        public static bool CanRevertPrefabMaterialsOverride(Renderer r, RendererBackupEntry knownEntry = null)
        {
            if (r == null || !PrefabUtility.IsPartOfPrefabInstance(r)) return false;
            Material[] curMats = r.sharedMaterials;
            if (!HasAnyVRCSnowMaterial(curMats)) return false;

            Renderer srcRenderer = PrefabUtility.GetCorrespondingObjectFromSource(r);
            Material[] srcMats = srcRenderer != null ? srcRenderer.sharedMaterials : null;
            if (srcRenderer == null || srcMats == null) return false;

            using (SerializedObject so = new SerializedObject(r))
            {
                SerializedProperty matArray = so.FindProperty("m_Materials");
                if (matArray == null || !matArray.isArray) return false;
                int arrLen = matArray.arraySize;
                for (int s = 0; s < arrLen; s++)
                {
                    if (s >= srcMats.Length) continue;
                    SerializedProperty elem = matArray.GetArrayElementAtIndex(s);
                    if (elem == null || !elem.prefabOverride) continue;
                    Material curM = (curMats != null && s < curMats.Length) ? curMats[s] : null;
                    if (!IsVRCSnowMaterial(curM)) continue;
                    if (CanRevertMaterialShader(curM)) continue;
                    if (IsSlotAlreadyMatchingKnownOrigin(knownEntry, s, curM)) continue;
                    Material srcM = srcMats[s];
                    if (srcM == curM || IsVRCSnowMaterial(srcM)) continue;
                    return true;
                }
            }
            return false;
        }

        private static bool RevertPrefabSnowOverridesPerSlot(Renderer r, RendererBackupEntry knownEntry = null)
        {
            if (r == null || !PrefabUtility.IsPartOfPrefabInstance(r)) return false;
            Material[] curMats = r.sharedMaterials;
            if (!HasAnyVRCSnowMaterial(curMats)) return false;

            Renderer srcRenderer = PrefabUtility.GetCorrespondingObjectFromSource(r);
            Material[] srcMats = srcRenderer != null ? srcRenderer.sharedMaterials : null;
            if (srcRenderer == null || srcMats == null) return false;

            bool anyReverted = false;
            using (SerializedObject so = new SerializedObject(r))
            {
                SerializedProperty matArray = so.FindProperty("m_Materials");
                if (matArray == null || !matArray.isArray) return false;
                List<int> slotsToRevert = new List<int>();
                int arrLen = matArray.arraySize;
                for (int s = 0; s < arrLen; s++)
                {
                    if (s >= srcMats.Length) continue;
                    SerializedProperty elem = matArray.GetArrayElementAtIndex(s);
                    if (elem == null || !elem.prefabOverride) continue;
                    Material curM = (curMats != null && s < curMats.Length) ? curMats[s] : null;
                    if (!IsVRCSnowMaterial(curM)) continue;
                    if (CanRevertMaterialShader(curM)) continue;
                    if (IsSlotAlreadyMatchingKnownOrigin(knownEntry, s, curM)) continue;
                    Material srcM = srcMats[s];
                    if (srcM == curM || IsVRCSnowMaterial(srcM)) continue;
                    slotsToRevert.Add(s);
                }

                for (int k = 0; k < slotsToRevert.Count; k++)
                {
                    so.Update();
                    SerializedProperty freshArr = so.FindProperty("m_Materials");
                    int s = slotsToRevert[k];
                    if (freshArr == null || !freshArr.isArray || s >= freshArr.arraySize) continue;
                    SerializedProperty elem = freshArr.GetArrayElementAtIndex(s);
                    if (elem != null && elem.prefabOverride)
                    {
                        PrefabUtility.RevertPropertyOverride(elem, InteractionMode.UserAction);
                        anyReverted = true;
                    }
                }
            }
            if (anyReverted && r.gameObject.scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
            }
            return anyReverted;
        }

        private static void CleanupMatchingPrefabMaterialOverrides(Renderer r)
        {
            if (r == null || !PrefabUtility.IsPartOfPrefabInstance(r)) return;
            Renderer srcRenderer = PrefabUtility.GetCorrespondingObjectFromSource(r);
            if (srcRenderer == null) return;
            Material[] curMats = r.sharedMaterials;
            Material[] srcMats = srcRenderer.sharedMaterials;
            if (curMats == null || srcMats == null || curMats.Length != srcMats.Length) return;

            using (SerializedObject so = new SerializedObject(r))
            {
                for (int s = 0; s < srcMats.Length; s++)
                {
                    if (curMats[s] != srcMats[s]) continue;
                    so.Update();
                    SerializedProperty matArray = so.FindProperty("m_Materials");
                    if (matArray == null || !matArray.isArray || s >= matArray.arraySize) break;
                    SerializedProperty elem = matArray.GetArrayElementAtIndex(s);
                    if (elem != null && elem.prefabOverride)
                    {
                        PrefabUtility.RevertPropertyOverride(elem, InteractionMode.UserAction);
                    }
                }
            }
        }

        public static bool CanRevertRenderer(Renderer r)
        {
            if (r == null || !r.gameObject.scene.IsValid()) return false;
            Material[] mats = r.sharedMaterials;
            bool hasSnow = HasAnyVRCSnowMaterial(mats);
            bool hasNull = HasAnyNullSlot(mats);
            if (!hasSnow && !hasNull) return false;

            RendererBackupEntry entry = FindRendererEntry(r);
            if (entry != null
                && (hasNull || IsStillWearingConvertedSnowRelativeToBackup(mats, entry))
                && TryBuildTier1Restore(r, entry, out _, out bool anySlotChanged, out _)
                && anySlotChanged)
            {
                return true;
            }
            if (!hasSnow) return false;

            if (mats != null)
            {
                for (int i = 0; i < mats.Length; i++)
                {
                    if (CanRevertMaterialShader(mats[i])) return true;
                }
            }

            if (CanRevertPrefabMaterialsOverride(r, entry)) return true;
            return false;
        }

        public static bool CanRevertMaterialShader(Material mat)
        {
            EnsureLoaded();
            if (mat == null || mat.shader == null) return false;
            if (!mat.shader.name.StartsWith("VRCSnow/", StringComparison.Ordinal)) return false;
            string path = AssetDatabase.GetAssetPath(mat);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) return false;
            string guid = AssetDatabase.AssetPathToGUID(path);
            return !string.IsNullOrEmpty(guid) && _materialByGuid.ContainsKey(guid);
        }

        /// <summary>
        /// Restores selected scene Renderers (MeshRenderer & SkinnedMeshRenderer) back to their original pre-snow materials:
        /// 1) Tier 1: Saved Library backup ledger (standalone, built-in, or embedded FBX materials)
        /// 2) Tier 3: In-place material shader backup (chains before Tier 2 so custom Prefab overrides keep their exact material & revert shader!)
        /// 3) Tier 2: Per-slot Unity Prefab m_Materials override fallback (rescues untracked v1.2.1/v1.2.2 buildings without wiping non-snow overrides!)
        /// </summary>
        public static int RevertRenderersToOriginalMaterials(
            IReadOnlyList<Renderer> targets,
            out int prefabRevertedCount,
            out int inPlaceShaderRevertedCount,
            out int missingOriginCount)
        {
            prefabRevertedCount = 0;
            inPlaceShaderRevertedCount = 0;
            missingOriginCount = 0;
            if (Application.isPlaying || targets == null || targets.Count == 0) return 0;
            EnsureLoaded();

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Revert VRCSnow Materials to Original");

            int restoredRenderers = 0;
            HashSet<Material> revertedInPlaceMats = new HashSet<Material>();

            for (int i = 0; i < targets.Count; i++)
            {
                Renderer r = targets[i];
                if (r == null || !r.gameObject.scene.IsValid()) continue;

                Material[] current = r.sharedMaterials;
                bool hasSnowNow = HasAnyVRCSnowMaterial(current);
                bool hasNullNow = HasAnyNullSlot(current);

                // If an earlier renderer in this batch already reverted an in-place shared material worn by r, count r as restored too
                if (!hasSnowNow && !hasNullNow)
                {
                    bool woreRevertedShared = false;
                    if (current != null && revertedInPlaceMats.Count > 0)
                    {
                        for (int s = 0; s < current.Length; s++)
                        {
                            if (current[s] != null && revertedInPlaceMats.Contains(current[s]))
                            {
                                woreRevertedShared = true;
                                break;
                            }
                        }
                    }
                    if (woreRevertedShared) restoredRenderers++;
                    continue;
                }

                bool changedThisRenderer = false;
                bool anyMissingThisRenderer = false;

                // Tier 1: Saved Library backup ledger (also rescues null slots if Materials/Converted/ was deleted!)
                RendererBackupEntry entry = FindRendererEntry(r);
                if (entry != null && (hasNullNow || IsStillWearingConvertedSnowRelativeToBackup(current, entry)))
                {
                    bool canApplyTier1 = TryBuildTier1Restore(r, entry, out Material[] restored, out bool anySlotChanged, out bool tier1Missing);
                    if (tier1Missing) anyMissingThisRenderer = true;
                    if (canApplyTier1 && anySlotChanged && restored != null)
                    {
                        Undo.RecordObject(r, "Restore Original Materials");
                        r.sharedMaterials = restored;
                        EditorUtility.SetDirty(r);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                        CleanupMatchingPrefabMaterialOverrides(r);
                        EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
                        changedThisRenderer = true;
                    }
                }
                // Recompute snow status AFTER Tier 1 restore (a deleted-clone null slot may have just been restored to an in-place snow material needing Tier 3!)
                current = r.sharedMaterials;
                bool hasSnowAfterTier1 = HasAnyVRCSnowMaterial(current);
                if (!hasSnowAfterTier1)
                {
                    if (changedThisRenderer) restoredRenderers++;
                    if (anyMissingThisRenderer) missingOriginCount++;
                    continue;
                }

                // Tier 3 BEFORE Tier 2: revert tracked in-place material shaders first so custom Prefab material overrides
                // upgraded in-place get their exact original shader back instead of being wiped to Prefab defaults!
                if (current != null)
                {
                    for (int s = 0; s < current.Length; s++)
                    {
                        Material m = current[s];
                        if (m == null) continue;
                        if (revertedInPlaceMats.Contains(m))
                        {
                            changedThisRenderer = true;
                            continue;
                        }
                        if (CanRevertMaterialShader(m))
                        {
                            if (RevertSingleMaterialShaderInternal(m, out bool missingShader))
                            {
                                revertedInPlaceMats.Add(m);
                                inPlaceShaderRevertedCount++;
                                changedThisRenderer = true;
                            }
                            else if (missingShader)
                            {
                                anyMissingThisRenderer = true;
                            }
                        }
                    }
                }

                // Tier 2 (last-resort fallback for untracked v1.2.1/v1.2.2 Prefab overrides):
                // skips Tier-3 tracked shaders AND slots already matching Tier-1 known originals!
                current = r.sharedMaterials;
                if (HasAnyVRCSnowMaterial(current) && CanRevertPrefabMaterialsOverride(r, entry))
                {
                    if (RevertPrefabSnowOverridesPerSlot(r, entry))
                    {
                        prefabRevertedCount++;
                        changedThisRenderer = true;
                    }
                }

                if (changedThisRenderer) restoredRenderers++;
                if (anyMissingThisRenderer && (HasAnyVRCSnowMaterial(r.sharedMaterials) || HasAnyNullSlot(r.sharedMaterials)))
                {
                    missingOriginCount++;
                }
            }

            if (inPlaceShaderRevertedCount > 0) AssetDatabase.SaveAssets();

            Undo.CollapseUndoOperations(undoGroup);
            if (restoredRenderers > 0)
            {
                VRCSnowSceneViewPreview.MarkDirty();
                SceneView.RepaintAll();
            }
            return restoredRenderers;
        }

        public static int RevertMaterialAssetsShader(List<Material> mats, out int missingShaderCount)
        {
            missingShaderCount = 0;
            if (Application.isPlaying || mats == null || mats.Count == 0) return 0;
            EnsureLoaded();

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Revert VRCSnow Material Shaders");

            int reverted = 0;
            for (int i = 0; i < mats.Count; i++)
            {
                Material m = mats[i];
                if (!CanRevertMaterialShader(m)) continue;
                if (RevertSingleMaterialShaderInternal(m, out bool missingShader))
                {
                    reverted++;
                }
                else if (missingShader)
                {
                    missingShaderCount++;
                }
            }

            if (reverted > 0)
            {
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undoGroup);
                VRCSnowSceneViewPreview.MarkDirty();
                SceneView.RepaintAll();
            }
            return reverted;
        }

        private static bool RevertSingleMaterialShaderInternal(Material mat, out bool missingShader)
        {
            missingShader = false;
            if (mat == null) return false;
            string path = AssetDatabase.GetAssetPath(mat);
            if (string.IsNullOrEmpty(path)) return false;
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid) || !_materialByGuid.TryGetValue(guid, out MaterialShaderBackupEntry entry))
            {
                return false;
            }

            Shader origShader = Shader.Find(entry.originalShaderName);
            if (origShader == null)
            {
                missingShader = true;
                Debug.LogWarning($"[VRCSnow] Cannot revert '{mat.name}': original shader '{entry.originalShaderName}' was not found in project.");
                return false;
            }

            Undo.RecordObject(mat, "Revert Material Shader");
            mat.shader = origShader;
            mat.renderQueue = entry.originalRenderQueue;
            mat.enableInstancing = entry.originalEnableInstancing;
            mat.SetOverrideTag("RenderType", entry.originalRenderTypeOverride ?? string.Empty);
            EditorUtility.SetDirty(mat);
            return true;
        }
    }
}
#endif
