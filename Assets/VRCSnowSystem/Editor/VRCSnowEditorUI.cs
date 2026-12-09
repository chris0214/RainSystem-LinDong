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
        private static GUIStyle _tagOkWrapStyle;
        private static GUIStyle _tagWarnWrapStyle;
        private static GUIStyle _tagErrorWrapStyle;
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

        public static GUIStyle GetWrappedStatusStyle(StatusKind kind)
        {
            if (kind == StatusKind.Ok)
            {
                if (_tagOkWrapStyle == null)
                {
                    _tagOkWrapStyle = new GUIStyle(GetStatusStyle(StatusKind.Ok)) { wordWrap = true };
                }
                return _tagOkWrapStyle;
            }
            if (kind == StatusKind.Warning)
            {
                if (_tagWarnWrapStyle == null)
                {
                    _tagWarnWrapStyle = new GUIStyle(GetStatusStyle(StatusKind.Warning)) { wordWrap = true };
                }
                return _tagWarnWrapStyle;
            }
            if (_tagErrorWrapStyle == null)
            {
                _tagErrorWrapStyle = new GUIStyle(GetStatusStyle(StatusKind.Error)) { wordWrap = true };
            }
            return _tagErrorWrapStyle;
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
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                expanded = !expanded;
                EditorPrefs.SetBool(fullKey, expanded);
                e.Use();
                GUIUtility.ExitGUI();
            }

            Rect toggleRect = new Rect(rect.x + 6f, rect.y + 3f, 14f, 16f);
            bool foldNext = EditorGUI.Foldout(toggleRect, expanded, GUIContent.none, false);
            if (foldNext != expanded)
            {
                EditorPrefs.SetBool(fullKey, foldNext);
                GUIUtility.ExitGUI();
            }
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
                GUIUtility.ExitGUI();
            }
            return isOpen;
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

        /// <summary>
        /// Blender/Houdini-style soft slider: dragging smoothly stays inside [softMin, softMax],
        /// while typing in the right-hand numeric box accepts custom/extreme values within [hardMin, hardMax].
        /// Out-of-slider custom values tint the numeric box subtly warm gold and never snap back on repaint.
        /// </summary>
        public static float DrawSoftSlider(
            GUIContent label, float value, float softMin, float softMax,
            float hardMin = 0f, float hardMax = float.PositiveInfinity)
        {
            Rect line = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            int prefixId = GUIUtility.GetControlID(FocusType.Passive, line);
            Rect controlRect = EditorGUI.PrefixLabel(line, prefixId, label);
            Rect labelRect = new Rect(line.x, line.y, Mathf.Max(0f, controlRect.x - line.x), line.height);
            string fieldName = "VRCSnowSoftField_" + prefixId;

            const float gap = 4f;
            float fieldWidth = Mathf.Min(56f, Mathf.Max(38f, controlRect.width * 0.42f));
            bool showSlider = controlRect.width >= fieldWidth + gap + 24f;
            float sliderWidth = showSlider ? (controlRect.width - fieldWidth - gap) : 0f;
            Rect sliderRect = new Rect(controlRect.x, controlRect.y + 1f, sliderWidth, controlRect.height - 2f);
            Rect fieldRect = showSlider
                ? new Rect(sliderRect.xMax + gap, controlRect.y, fieldWidth, controlRect.height)
                : new Rect(controlRect.x, controlRect.y, controlRect.width, controlRect.height);

            int prevIndent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;

            float span = Mathf.Abs(softMax - softMin);
            float moveEps = Mathf.Max(1e-6f, span * 1e-5f);
            float extremeEps = Mathf.Max(1e-6f, span * 1e-4f);

            bool outerChanged = GUI.changed;
            GUI.changed = false;

            bool isLayoutEvent = Event.current != null && Event.current.type == EventType.Layout;
            float thumbCur = Mathf.Clamp(value, softMin, softMax);
            float thumbNext = thumbCur;
            bool sliderMoved = false;
            if (showSlider || isLayoutEvent)
            {
                Color prevGuiColor = GUI.color;
                if (EditorGUI.showMixedValue)
                {
                    GUI.color = new Color(prevGuiColor.r, prevGuiColor.g, prevGuiColor.b, prevGuiColor.a * 0.45f);
                }
                EditorGUI.BeginChangeCheck();
                thumbNext = GUI.HorizontalSlider(sliderRect, thumbCur, softMin, softMax);
                sliderMoved = EditorGUI.EndChangeCheck();
                GUI.color = prevGuiColor;
            }
            else
            {
                // Keep IMGUI control-ID count AND hint hash strictly identical when narrow panel hides the slider track!
                GUIUtility.GetControlID("Slider".GetHashCode(), FocusType.Passive);
            }

            bool isCustomExtreme = !EditorGUI.showMixedValue && ((value < softMin - extremeEps) || (value > softMax + extremeEps));
            Color prevContentColor = GUI.contentColor;
            if (isCustomExtreme)
            {
                GUI.contentColor = EditorGUIUtility.isProSkin
                    ? new Color(1.0f, 0.84f, 0.48f, 1f)
                    : new Color(0.72f, 0.36f, 0.04f, 1f);
            }

            EditorGUI.BeginChangeCheck();
            GUI.SetNextControlName(fieldName);
            float typedVal = EditorGUI.FloatField(fieldRect, value);
            bool fieldEdited = EditorGUI.EndChangeCheck();

            if (GUI.enabled
                && Event.current != null
                && Event.current.type == EventType.MouseDown
                && Event.current.button == 0
                && labelRect.Contains(Event.current.mousePosition))
            {
                EditorGUI.FocusTextInControl(fieldName);
                Event.current.Use();
            }

            GUI.contentColor = prevContentColor;
            EditorGUI.indentLevel = prevIndent;

            float result = value;
            bool actuallyChanged = false;
            if (sliderMoved && Mathf.Abs(thumbNext - thumbCur) > moveEps)
            {
                float decimals = span <= 0.01f ? 100000f : (span <= 0.1f ? 10000f : (span <= 2.5f ? 1000f : 100f));
                result = Mathf.Clamp(Mathf.Round(thumbNext * decimals) / decimals, softMin, softMax);
                actuallyChanged = EditorGUI.showMixedValue || !Mathf.Approximately(result, value);
            }
            else if (fieldEdited && !float.IsNaN(typedVal) && !float.IsInfinity(typedVal))
            {
                result = Mathf.Clamp(typedVal, hardMin, hardMax);
                actuallyChanged = EditorGUI.showMixedValue || !Mathf.Approximately(result, value);
            }

            GUI.changed = outerChanged || actuallyChanged;
            return result;
        }

        public static float DrawSoftSlider(
            string label, float value, float softMin, float softMax,
            float hardMin = 0f, float hardMax = float.PositiveInfinity)
        {
            return DrawSoftSlider(new GUIContent(label), value, softMin, softMax, hardMin, hardMax);
        }

        public static void DrawSoftProperty(
            SerializedProperty prop, string label, string tooltip,
            float softMin, float softMax, float hardMin = 0f, float hardMax = float.PositiveInfinity)
        {
            if (prop == null) return;
            bool prevMixed = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = prop.hasMultipleDifferentValues;
            EditorGUI.BeginChangeCheck();
            float next = DrawSoftSlider(new GUIContent(label, tooltip), prop.floatValue, softMin, softMax, hardMin, hardMax);
            EditorGUI.showMixedValue = prevMixed;
            if (EditorGUI.EndChangeCheck())
            {
                prop.floatValue = next;
            }
        }

        public static void DrawMatSoftSlider(
            Material mat, string prop, string label, float softMin, float softMax, string tooltip = "",
            float hardMin = float.NegativeInfinity, float hardMax = float.PositiveInfinity)
        {
            if (mat == null || !mat.HasProperty(prop)) return;
            float effHardMin = float.IsNegativeInfinity(hardMin) ? softMin : hardMin;
            EditorGUI.BeginChangeCheck();
            float v = DrawSoftSlider(new GUIContent(label, tooltip), mat.GetFloat(prop), softMin, softMax, effHardMin, hardMax);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(mat, "Edit " + prop);
                mat.SetFloat(prop, v);
                EditorUtility.SetDirty(mat);
                SceneView.RepaintAll();
            }
        }
    }
}
#endif
