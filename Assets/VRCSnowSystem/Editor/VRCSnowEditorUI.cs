#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Shared native-Unity Pro UI primitives for VRCSnowSystem Editor windows,
    /// component inspectors, and custom ShaderGUIs.
    /// </summary>
    internal static class VRCSnowEditorUI
    {
        public enum StatusKind
        {
            Ok,
            Warning,
            Error
        }

        private static GUIStyle _miniMutedStyle;
        private static GUIStyle _wordWrapMiniStyle;
        private static GUIStyle _tagOkStyle;
        private static GUIStyle _tagWarnStyle;
        private static GUIStyle _tagErrorStyle;
        private static GUIStyle _sectionTitleStyle;

        public static GUIStyle MiniMutedStyle
        {
            get
            {
                if (_miniMutedStyle == null)
                {
                    _miniMutedStyle = new GUIStyle(EditorStyles.miniLabel);
                    _miniMutedStyle.normal.textColor = EditorGUIUtility.isProSkin
                        ? new Color(0.65f, 0.67f, 0.70f, 1f)
                        : new Color(0.36f, 0.38f, 0.41f, 1f);
                }
                return _miniMutedStyle;
            }
        }

        public static GUIStyle WordWrapMiniStyle
        {
            get
            {
                if (_wordWrapMiniStyle == null)
                {
                    _wordWrapMiniStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
                    _wordWrapMiniStyle.normal.textColor = EditorGUIUtility.isProSkin
                        ? new Color(0.74f, 0.76f, 0.79f, 1f)
                        : new Color(0.26f, 0.28f, 0.31f, 1f);
                }
                return _wordWrapMiniStyle;
            }
        }

        private static GUIStyle SectionTitleStyle
        {
            get
            {
                if (_sectionTitleStyle == null)
                {
                    _sectionTitleStyle = new GUIStyle(EditorStyles.boldLabel);
                    _sectionTitleStyle.alignment = TextAnchor.MiddleLeft;
                }
                return _sectionTitleStyle;
            }
        }

        public static GUIStyle GetStatusStyle(StatusKind kind)
        {
            if (kind == StatusKind.Ok)
            {
                if (_tagOkStyle == null)
                {
                    _tagOkStyle = new GUIStyle(EditorStyles.miniBoldLabel);
                    _tagOkStyle.normal.textColor = EditorGUIUtility.isProSkin
                        ? new Color(0.45f, 0.86f, 0.56f, 1f)
                        : new Color(0.10f, 0.52f, 0.22f, 1f);
                }
                return _tagOkStyle;
            }
            if (kind == StatusKind.Warning)
            {
                if (_tagWarnStyle == null)
                {
                    _tagWarnStyle = new GUIStyle(EditorStyles.miniBoldLabel);
                    _tagWarnStyle.normal.textColor = EditorGUIUtility.isProSkin
                        ? new Color(0.96f, 0.76f, 0.30f, 1f)
                        : new Color(0.66f, 0.44f, 0.04f, 1f);
                }
                return _tagWarnStyle;
            }

            if (_tagErrorStyle == null)
            {
                _tagErrorStyle = new GUIStyle(EditorStyles.miniBoldLabel);
                _tagErrorStyle.normal.textColor = EditorGUIUtility.isProSkin
                    ? new Color(0.96f, 0.44f, 0.44f, 1f)
                    : new Color(0.76f, 0.14f, 0.14f, 1f);
            }
            return _tagErrorStyle;
        }

        public static bool DrawSectionHeader(string prefKey, string title, bool defaultExpanded)
        {
            string fullKey = "VRCSnow_Fold_" + prefKey;
            bool expanded = EditorPrefs.GetBool(fullKey, defaultExpanded);

            EditorGUILayout.Space(4f);
            Rect rect = GUILayoutUtility.GetRect(16f, 22f, GUILayout.ExpandWidth(true));
            Color bg = EditorGUIUtility.isProSkin
                ? new Color(0.24f, 0.25f, 0.27f, 1f)
                : new Color(0.82f, 0.83f, 0.85f, 1f);
            EditorGUI.DrawRect(rect, bg);

            Rect border = new Rect(rect.x, rect.yMax - 1f, rect.width, 1f);
            EditorGUI.DrawRect(border, EditorGUIUtility.isProSkin
                ? new Color(0.14f, 0.15f, 0.16f, 1f)
                : new Color(0.65f, 0.66f, 0.68f, 1f));

            Event e = Event.current;
            if (e.type == EventType.MouseDown && rect.Contains(e.mousePosition))
            {
                expanded = !expanded;
                EditorPrefs.SetBool(fullKey, expanded);
                e.Use();
            }

            Rect toggleRect = new Rect(rect.x + 6f, rect.y + 3f, 14f, 16f);
            EditorGUI.Foldout(toggleRect, expanded, GUIContent.none, false);
            Rect labelRect = new Rect(rect.x + 22f, rect.y + 2f, rect.width - 26f, 18f);
            GUI.Label(labelRect, title, SectionTitleStyle);

            return expanded;
        }

        public static bool DrawSubFoldout(string stateKey, string title, bool defaultOpen = false)
        {
            string fullKey = "VRCSnow_Sub_" + stateKey;
            bool isOpen = SessionState.GetBool(fullKey, defaultOpen);
            bool nextOpen = EditorGUILayout.Foldout(isOpen, title, true);
            if (nextOpen != isOpen)
            {
                SessionState.SetBool(fullKey, nextOpen);
            }
            return nextOpen;
        }

        public static void DrawSubHeader(string title)
        {
            EditorGUILayout.Space(3f);
            EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);
        }

        public static int DrawSegmentedButtons(int activeIndex, GUIContent[] items, float height = 22f)
        {
            int clicked = -1;
            EditorGUILayout.BeginHorizontal();
            for (int i = 0; i < items.Length; i++)
            {
                GUIStyle style = items.Length == 1
                    ? EditorStyles.miniButton
                    : (i == 0 ? EditorStyles.miniButtonLeft
                        : (i == items.Length - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid));

                bool wasActive = (i == activeIndex);
                bool nextActive = GUILayout.Toggle(wasActive, items[i], style, GUILayout.Height(height));
                if (nextActive && !wasActive)
                {
                    clicked = i;
                }
            }
            EditorGUILayout.EndHorizontal();
            return clicked;
        }

        public static void DrawDivider(float verticalPadding = 3f)
        {
            EditorGUILayout.Space(verticalPadding);
            Rect r = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(r, EditorGUIUtility.isProSkin
                ? new Color(0.28f, 0.29f, 0.31f, 1f)
                : new Color(0.72f, 0.73f, 0.75f, 1f));
            EditorGUILayout.Space(verticalPadding);
        }
    }
}
#endif
