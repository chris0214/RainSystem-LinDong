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
        }

        [Serializable]
        private sealed class BackupDatabase
        {
            public int version = 1;
            public List<RendererBackupEntry> renderers = new List<RendererBackupEntry>();
            public List<MaterialShaderBackupEntry> materials = new List<MaterialShaderBackupEntry>();
        }

        private static BackupDatabase _db;
        private static Dictionary<string, RendererBackupEntry> _rendererByGid;
        private static Dictionary<string, RendererBackupEntry> _rendererByFallback;
        private static Dictionary<int, RendererBackupEntry> _rendererByInstanceId;
        private static Dictionary<string, MaterialShaderBackupEntry> _materialByGuid;
        private static bool _loaded;

        static VRCSnowMaterialBackupStore()
        {
            EditorSceneManager.sceneSaved -= OnSceneSaved;
            EditorSceneManager.sceneSaved += OnSceneSaved;
        }

        private static string ExtractFallbackScopePrefix(string fallbackPathKey)
        {
            if (string.IsNullOrEmpty(fallbackPathKey)) return string.Empty;
            int sep = fallbackPathKey.IndexOf('|');
            return sep > 0 ? fallbackPathKey.Substring(0, sep) : string.Empty;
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

        private static void OnSceneSaved(Scene savedScene)
        {
            if (!savedScene.IsValid() || string.IsNullOrEmpty(savedScene.path)) return;
            if (!_loaded)
            {
                if (!File.Exists(GetDiskPath())) return;
                EnsureLoaded();
            }
            if (_db == null) return;

            bool anyUpdated = false;
            List<int> deadIds = null;
            List<KeyValuePair<int, RendererBackupEntry>> saveAsRebinds = null;

            // Step A: Backfill live same-session entries (also clone on Save As so original scene backup stays intact!)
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
                    string newFb = GetRendererFallbackKey(r);
                    if (string.Equals(entry.globalObjectId, newGid, StringComparison.Ordinal)
                        && string.Equals(entry.fallbackPathKey, newFb, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string oldScope = ExtractFallbackScopePrefix(entry.fallbackPathKey);
                    bool isSaveAsToNewScene = !string.IsNullOrEmpty(entry.globalObjectId)
                        && !string.IsNullOrEmpty(oldScope)
                        && !oldScope.StartsWith("unsaved:", StringComparison.Ordinal)
                        && !oldScope.StartsWith("prefab:", StringComparison.Ordinal)
                        && !string.Equals(oldScope, savedScene.path, StringComparison.Ordinal);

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

            // Step B: Post-Domain-Reload / post-Play-Mode backfill for any pending scene entries whose globalObjectId is empty
            bool hasPendingUnsavedEntries = false;
            for (int i = 0; i < _db.renderers.Count; i++)
            {
                RendererBackupEntry e = _db.renderers[i];
                if (e != null && string.IsNullOrEmpty(e.globalObjectId)
                    && (string.IsNullOrEmpty(e.fallbackPathKey) || !e.fallbackPathKey.StartsWith("prefab:", StringComparison.Ordinal)))
                {
                    hasPendingUnsavedEntries = true;
                    break;
                }
            }

            if (hasPendingUnsavedEntries)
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
                        // Skip DontSave/invalid objects AND any renderer already indexed under a real saved GlobalObjectId!
                        if (string.IsNullOrEmpty(newGid) || _rendererByGid.ContainsKey(newGid)) continue;

                        string relPath = GetHierarchyRelativePath(r.transform);
                        string savedFb = savedScene.path + "|" + relPath;

                        RendererBackupEntry matched = null;
                        if (_rendererByFallback.TryGetValue(savedFb, out RendererBackupEntry bySaved) && bySaved != null)
                        {
                            // Never fall through to stale "unsaved:" entries when savedFb already belongs to a saved entry!
                            if (!string.IsNullOrEmpty(bySaved.globalObjectId)) continue;
                            matched = bySaved;
                        }
                        else if (HasAnyVRCSnowMaterial(r.sharedMaterials))
                        {
                            if (_rendererByFallback.TryGetValue("unsaved:|" + relPath, out RendererBackupEntry byEmptyUnsaved)
                                && byEmptyUnsaved != null && string.IsNullOrEmpty(byEmptyUnsaved.globalObjectId))
                            {
                                matched = byEmptyUnsaved;
                            }
                            else if (_rendererByFallback.TryGetValue("unsaved:" + savedScene.name + "|" + relPath, out RendererBackupEntry byNamedUnsaved)
                                && byNamedUnsaved != null && string.IsNullOrEmpty(byNamedUnsaved.globalObjectId))
                            {
                                matched = byNamedUnsaved;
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
            _rendererByFallback = new Dictionary<string, RendererBackupEntry>(StringComparer.Ordinal);
            _rendererByInstanceId = new Dictionary<int, RendererBackupEntry>();
            _materialByGuid = new Dictionary<string, MaterialShaderBackupEntry>(StringComparer.Ordinal);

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
            if (!string.IsNullOrEmpty(e.globalObjectId)) _rendererByGid[e.globalObjectId] = e;
            if (!string.IsNullOrEmpty(e.fallbackPathKey)) _rendererByFallback[e.fallbackPathKey] = e;
        }

        private static void UnindexRendererEntry(RendererBackupEntry e)
        {
            if (e == null) return;
            if (!string.IsNullOrEmpty(e.globalObjectId)
                && _rendererByGid.TryGetValue(e.globalObjectId, out RendererBackupEntry curG) && ReferenceEquals(curG, e))
            {
                _rendererByGid.Remove(e.globalObjectId);
            }
            if (!string.IsNullOrEmpty(e.fallbackPathKey)
                && _rendererByFallback.TryGetValue(e.fallbackPathKey, out RendererBackupEntry curF) && ReferenceEquals(curF, e))
            {
                _rendererByFallback.Remove(e.fallbackPathKey);
            }
        }

        private static void RebuildIndices()
        {
            _rendererByGid.Clear();
            _rendererByFallback.Clear();
            _materialByGuid.Clear();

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

        private static string GetRendererGlobalId(Renderer r)
        {
            if (r == null || !r.gameObject.scene.IsValid() || string.IsNullOrEmpty(r.gameObject.scene.path))
            {
                return string.Empty;
            }
            if (PrefabStageUtility.GetPrefabStage(r.gameObject) != null)
            {
                return string.Empty;
            }
            try
            {
                GlobalObjectId gid = GlobalObjectId.GetGlobalObjectIdSlow(r);
                // Guard against unsaved scene objects AND unsaved Prefab instances (including nested AddedGameObject Prefabs!)
                // Any component originating from a Prefab asset carries non-zero targetObjectId while targetPrefabId == 0 before Ctrl+S.
                bool isFromPrefabAsset = PrefabUtility.GetCorrespondingObjectFromSource(r) != null;
                if (gid.identifierType == 0
                    || gid.assetGUID.Empty()
                    || gid.targetObjectId == 0
                    || (isFromPrefabAsset && gid.targetPrefabId == 0))
                {
                    return string.Empty;
                }
                string s = gid.ToString();
                return s ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string GetRendererFallbackKey(Renderer r)
        {
            if (r == null || r.gameObject == null) return string.Empty;

            string scopePrefix;
            PrefabStage stage = PrefabStageUtility.GetPrefabStage(r.gameObject);
            if (stage != null && !string.IsNullOrEmpty(stage.assetPath))
            {
                scopePrefix = "prefab:" + stage.assetPath;
            }
            else if (r.gameObject.scene.IsValid())
            {
                Scene sc = r.gameObject.scene;
                scopePrefix = string.IsNullOrEmpty(sc.path) ? ("unsaved:" + sc.name) : sc.path;
            }
            else
            {
                scopePrefix = "unknown";
            }

            return scopePrefix + "|" + GetHierarchyRelativePath(r.transform);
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
                mat = AssetDatabase.GetBuiltinExtraResource<Material>(builtinName + ".mat");
                if (mat == null) mat = Resources.GetBuiltinResource<Material>(builtinName + ".mat");
                if (mat == null) mat = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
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
            if (!string.IsNullOrEmpty(fb) && _rendererByFallback.TryGetValue(fb, out RendererBackupEntry byFb))
            {
                // Cross-object hijack guard: if BOTH current object and stored entry have non-empty GIDs that differ,
                // they are strictly different saved objects that happen to occupy the same hierarchy path after a move/rename!
                if (!string.IsNullOrEmpty(gid)
                    && !string.IsNullOrEmpty(byFb.globalObjectId)
                    && !string.Equals(gid, byFb.globalObjectId, StringComparison.Ordinal))
                {
                    return null;
                }
                _rendererByInstanceId[r.GetInstanceID()] = byFb;
                return byFb;
            }
            return null;
        }

        private static bool IsStillWearingConvertedSnowRelativeToBackup(Material[] cur, RendererBackupEntry existing)
        {
            if (cur == null || existing == null || existing.originalMaterials == null) return false;
            for (int s = 0; s < cur.Length; s++)
            {
                Material curMat = cur[s];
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
                // Preserve original pre-snow materials across repeated preset/rule conversions
                TouchRendererEntryLRU(existing);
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
            if (_materialByGuid.TryGetValue(guid, out MaterialShaderBackupEntry existing))
            {
                existing.originalShaderName = mat.shader.name;
                existing.originalRenderQueue = customQueue;
                existing.originalEnableInstancing = mat.enableInstancing;
                TouchMaterialEntryLRU(existing);
                return;
            }

            MaterialShaderBackupEntry entry = new MaterialShaderBackupEntry
            {
                materialGuid = guid,
                originalShaderName = mat.shader.name,
                originalRenderQueue = customQueue,
                originalEnableInstancing = mat.enableInstancing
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
            int count = entry.originalMaterials.Count;
            restored = new Material[count];
            int resolvedSlots = 0;

            for (int s = 0; s < count; s++)
            {
                MaterialRefData refData = entry.originalMaterials[s];
                Material curSlot = (current != null && s < current.Length) ? current[s] : null;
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

            if (current != null && current.Length != count && resolvedSlots > 0)
            {
                anySlotChanged = true;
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
            if (!HasAnyVRCSnowMaterial(mats)) return false;

            RendererBackupEntry entry = FindRendererEntry(r);
            if (entry != null
                && IsStillWearingConvertedSnowRelativeToBackup(mats, entry)
                && TryBuildTier1Restore(r, entry, out _, out bool anySlotChanged, out _)
                && anySlotChanged)
            {
                return true;
            }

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

                // If an earlier renderer in this batch already reverted an in-place shared material worn by r, count r as restored too
                if (!hasSnowNow)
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

                // Tier 1: Saved Library backup ledger (only when still wearing converted snow relative to backup!)
                RendererBackupEntry entry = FindRendererEntry(r);
                if (entry != null && IsStillWearingConvertedSnowRelativeToBackup(current, entry))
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

                // Tier 3 BEFORE Tier 2: revert tracked in-place material shaders first so custom Prefab material overrides
                // upgraded in-place get their exact original shader back instead of being wiped to Prefab defaults!
                current = r.sharedMaterials;
                if (HasAnyVRCSnowMaterial(current) && current != null)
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
                if (anyMissingThisRenderer && HasAnyVRCSnowMaterial(r.sharedMaterials))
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
            EditorUtility.SetDirty(mat);
            return true;
        }
    }
}
#endif
