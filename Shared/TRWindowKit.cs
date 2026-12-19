using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// Shared window-chrome, UI, reflection, and logging helpers used by every TR panel mod.
// Compiled into each plugin DLL (see build_all_mods.ps1) so all panels share identical
// drag / collapse / resize / focus / text-dirty-check behavior without cross-DLL coupling.
namespace TRShared
{
    public static class UIRaycastUtil
    {
        // Unity's GraphicRaycaster tests every Graphic with raycastTarget enabled, so a panel full
        // of labels and backdrops silently steals clicks meant for the game underneath. Turn the
        // flag off for everything that does not actually handle input (including inactive children).
        public static void Optimize(GameObject root)
        {
            if (root == null) return;
            try
            {
                Graphic[] graphics = root.GetComponentsInChildren<Graphic>(true);
                for (int i = 0; i < graphics.Length; i++)
                {
                    Graphic g = graphics[i];
                    if (g == null) continue;
                    // Sliders/toggles/inputs put their Selectable on a parent GO while the graphic
                    // that absorbs the click sits on a child GO, so walk up the hierarchy.
                    bool interactive = false;
                    Transform t = g.transform;
                    while (t != null)
                    {
                        GameObject go = t.gameObject;
                        if (go.GetComponent<Selectable>() != null
                            || go.GetComponent<IPointerClickHandler>() != null
                            || go.GetComponent<IPointerDownHandler>() != null
                            || go.GetComponent<IDragHandler>() != null
                            || go.GetComponent<IScrollHandler>() != null)
                        {
                            interactive = true;
                            break;
                        }
                        t = t.parent;
                    }
                    if (!interactive) g.raycastTarget = false;
                }
            }
            catch { }
        }
    }

    public static class UIFontUtil
    {
        private static Font _uiFont;
        private static readonly Dictionary<int, Font> _monoFonts = new Dictionary<int, Font>();

        public static Font GetUIFont()
        {
            if (_uiFont != null) return _uiFont;
            try { _uiFont = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }
            if (_uiFont == null)
            {
                try { _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            }
            if (_uiFont == null)
            {
                try
                {
                    Font[] fonts = Resources.FindObjectsOfTypeAll<Font>();
                    if (fonts != null && fonts.Length > 0)
                    {
                        for (int i = 0; i < fonts.Length; i++)
                        {
                            if (fonts[i] != null && fonts[i].name == "Arial")
                            {
                                _uiFont = fonts[i];
                                break;
                            }
                        }
                        if (_uiFont == null) _uiFont = fonts[0];
                    }
                }
                catch { }
            }
            return _uiFont;
        }

        public static Font GetMonoFont(int size)
        {
            Font cached;
            if (_monoFonts.TryGetValue(size, out cached) && cached != null) return cached;

            Font mono = null;
            try { mono = Font.CreateDynamicFontFromOSFont("Consolas", size); } catch { }
            if (mono == null) mono = GetUIFont();
            _monoFonts[size] = mono;
            return mono;
        }
    }

    public static class UITextUtil
    {
        // Compares a StringBuilder against the last string written to a Unity Text component
        // character-by-character before allocating a new string. When unchanged, this avoids BOTH
        // a heap string allocation AND Unity's Canvas mesh/layout dirty rebuild.
        public static bool SetTextIfChanged(Text target, StringBuilder sb, ref string lastText)
        {
            if (target == null || sb == null) return false;
            if (lastText != null && lastText.Length == sb.Length)
            {
                bool same = true;
                for (int i = 0; i < sb.Length; i++)
                {
                    if (lastText[i] != sb[i])
                    {
                        same = false;
                        break;
                    }
                }
                if (same) return false;
            }
            string next = sb.ToString();
            lastText = next;
            target.text = next;
            return true;
        }

        public static bool SetTextIfChanged(Text target, string value)
        {
            if (target == null) return false;
            if (value == null) value = string.Empty;
            if (string.Equals(target.text, value, StringComparison.Ordinal)) return false;
            target.text = value;
            return true;
        }
    }

    public static class UIStyleUtil
    {
        public static void ApplyButtonColors(Button btn, Color baseColor)
        {
            if (btn == null) return;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.22f, 1.18f, 1.1f, 1f);
            cb.pressedColor = new Color(0.82f, 0.78f, 0.72f, 1f);
            cb.selectedColor = Color.white;
            cb.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.6f);
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            btn.colors = cb;
        }
    }

    public static class WindowLayerUtil
    {
        public static void BringToFront(Component component)
        {
            Canvas c = null;
            RectTransform rt = null;
            BringToFront(component, ref c, ref rt);
        }

        public static void BringToFront(Component component, ref Canvas cachedCanvas, ref RectTransform cachedRect)
        {
            if (component == null) return;

            if (cachedCanvas == null)
            {
                Canvas c = component.GetComponentInParent<Canvas>();
                if (c != null) cachedCanvas = c.rootCanvas;
            }
            if (cachedCanvas != null)
            {
                cachedCanvas.overrideSorting = true;
                cachedCanvas.sortingOrder = 1000 + (int)((DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond) % 100000);
            }

            if (cachedRect == null) cachedRect = component.GetComponent<RectTransform>();
            if (cachedRect != null) cachedRect.SetAsLastSibling();
        }

        public static float GetScaleFactor(Component component, ref Canvas cachedCanvas)
        {
            if (cachedCanvas == null && component != null)
            {
                Canvas c = component.GetComponentInParent<Canvas>();
                if (c != null) cachedCanvas = c.rootCanvas;
            }
            if (cachedCanvas != null && cachedCanvas.scaleFactor > 0.01f)
            {
                return cachedCanvas.scaleFactor;
            }
            return 1f;
        }

        // Keeps a dragged panel's header reachable inside its parent Canvas rect so panels cannot
        // be dragged permanently off-screen.
        public static void ClampToCanvas(RectTransform panelRect)
        {
            if (panelRect == null) return;
            RectTransform parentRect = panelRect.parent as RectTransform;
            if (parentRect == null) return;

            Rect parentBounds = parentRect.rect;
            Vector2 size = panelRect.rect.size;
            Vector2 pivot = panelRect.pivot;
            Vector2 anchorCenter = (panelRect.anchorMin + panelRect.anchorMax) * 0.5f;

            // Compute panel edges in parent local space relative to parent rect center.
            float anchorX = parentBounds.xMin + anchorCenter.x * parentBounds.width;
            float anchorY = parentBounds.yMin + anchorCenter.y * parentBounds.height;

            Vector2 pos = panelRect.anchoredPosition;
            float minVisibleX = Mathf.Min(80f, size.x);
            float headerHeight = 32f;

            float leftEdge = anchorX + pos.x - pivot.x * size.x;
            float rightEdge = leftEdge + size.x;
            float topEdge = anchorY + pos.y + (1f - pivot.y) * size.y;

            if (rightEdge < parentBounds.xMin + minVisibleX)
            {
                pos.x += (parentBounds.xMin + minVisibleX) - rightEdge;
            }
            else if (leftEdge > parentBounds.xMax - minVisibleX)
            {
                pos.x -= leftEdge - (parentBounds.xMax - minVisibleX);
            }

            if (topEdge > parentBounds.yMax)
            {
                pos.y -= topEdge - parentBounds.yMax;
            }
            else if (topEdge < parentBounds.yMin + headerHeight)
            {
                pos.y += (parentBounds.yMin + headerHeight) - topEdge;
            }

            panelRect.anchoredPosition = pos;
        }
    }

    public class WindowPointerFocus : MonoBehaviour, IPointerDownHandler
    {
        private Canvas _cachedCanvas;
        private RectTransform _cachedRect;

        public void OnPointerDown(PointerEventData data)
        {
            WindowLayerUtil.BringToFront(this, ref _cachedCanvas, ref _cachedRect);
        }
    }

    // Moves a panel by dragging its header. Scales drag deltas by Canvas.scaleFactor so cursor
    // tracking is 1:1 at every resolution and clamps position so headers stay on-screen.
    public class WindowDragger : MonoBehaviour, IDragHandler, IPointerDownHandler
    {
        public RectTransform TargetRect;
        private Canvas _cachedCanvas;
        private RectTransform _cachedRect;

        public void OnPointerDown(PointerEventData data)
        {
            WindowLayerUtil.BringToFront(this, ref _cachedCanvas, ref _cachedRect);
        }

        public void OnDrag(PointerEventData data)
        {
            if (TargetRect == null) return;
            float scale = WindowLayerUtil.GetScaleFactor(this, ref _cachedCanvas);
            TargetRect.anchoredPosition += data.delta / scale;
            WindowLayerUtil.ClampToCanvas(TargetRect);
        }
    }

    // Legacy alias kept for compatibility; delegates identically to WindowDragger.
    public class WindowDestroyer : MonoBehaviour, IDragHandler, IPointerDownHandler
    {
        public RectTransform TargetMover;
        private Canvas _cachedCanvas;
        private RectTransform _cachedRect;

        public void OnPointerDown(PointerEventData data)
        {
            WindowLayerUtil.BringToFront(this, ref _cachedCanvas, ref _cachedRect);
        }

        public void OnDrag(PointerEventData data)
        {
            if (TargetMover == null) return;
            float scale = WindowLayerUtil.GetScaleFactor(this, ref _cachedCanvas);
            TargetMover.anchoredPosition += data.delta / scale;
            WindowLayerUtil.ClampToCanvas(TargetMover);
        }
    }

    public class ResizeHandler : MonoBehaviour, IDragHandler, IPointerDownHandler
    {
        public RectTransform PanelRect;
        public Vector2 MinSize = new Vector2(220, 150);
        public Vector2 MaxSize = new Vector2(800, 900);
        private Canvas _cachedCanvas;
        private RectTransform _cachedRect;

        public void OnPointerDown(PointerEventData data)
        {
            WindowLayerUtil.BringToFront(this, ref _cachedCanvas, ref _cachedRect);
        }

        public void OnDrag(PointerEventData data)
        {
            if (PanelRect == null) return;
            float scale = WindowLayerUtil.GetScaleFactor(this, ref _cachedCanvas);
            Vector2 delta = data.delta / scale;
            Vector2 size = PanelRect.sizeDelta;
            size.x = Mathf.Clamp(size.x + delta.x, MinSize.x, MaxSize.x);
            size.y = Mathf.Clamp(size.y - delta.y, MinSize.y, MaxSize.y);
            PanelRect.sizeDelta = size;
        }
    }

    public class CollapseHandler : MonoBehaviour
    {
        public RectTransform PanelRect;
        public GameObject ContentObj;
        public GameObject ExtraHideObj;
        public GameObject ExtraHideObj2;
        public float ExpandedHeight;
        public float CollapsedHeight;
        public bool IsCollapsed = false;
        public Text Label;

        public void OnToggle()
        {
            if (!IsCollapsed && PanelRect != null && PanelRect.sizeDelta.y > CollapsedHeight + 5f)
            {
                // Preserve any height the user resized to before collapsing.
                ExpandedHeight = PanelRect.sizeDelta.y;
            }

            IsCollapsed = !IsCollapsed;
            if (PanelRect != null)
            {
                PanelRect.sizeDelta = new Vector2(PanelRect.sizeDelta.x, IsCollapsed ? CollapsedHeight : ExpandedHeight);
            }
            if (ContentObj != null) ContentObj.SetActive(!IsCollapsed);
            if (ExtraHideObj != null) ExtraHideObj.SetActive(!IsCollapsed);
            if (ExtraHideObj2 != null) ExtraHideObj2.SetActive(!IsCollapsed);
            if (Label != null) Label.text = IsCollapsed ? "+" : "-";
        }
    }

    // Zero-GC startup banner. Each mod passes a distinct SlotIndex so loaded banners stack
    // cleanly vertically instead of overlapping at (20, 20), and destroys itself after 4s.
    public class LoadStatusBanner : MonoBehaviour
    {
        public string ModName = "";
        public int SlotIndex = 0;
        private float _alpha = 1f;
        private GUIStyle _style;
        private string _labelText;
        private Rect _shadowRect;
        private Rect _mainRect;

        void Start()
        {
            _labelText = ModName + " Loaded!";
            float y = 20f + (SlotIndex * 26f);
            _shadowRect = new Rect(21f, y + 1f, 400f, 30f);
            _mainRect = new Rect(20f, y, 400f, 30f);
        }

        void OnGUI()
        {
            if (_alpha <= 0f)
            {
                Destroy(gameObject);
                return;
            }
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label);
                _style.fontSize = 18;
                _style.fontStyle = FontStyle.Bold;
            }
            Color prevColor = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, _alpha);
            GUI.Label(_shadowRect, _labelText, _style);
            GUI.color = new Color(0.2f, 1f, 0.2f, _alpha);
            GUI.Label(_mainRect, _labelText, _style);
            GUI.color = prevColor;

            if (Event.current != null && Event.current.type == EventType.Repaint)
            {
                _alpha -= Time.unscaledDeltaTime / 4f;
            }
        }
    }

    // Lightweight throttled file logger to avoid main-thread open/write/flush/close stutter
    // during gameplay loops while still preserving startup/error diagnostics in ModLogs/.
    public static class ModLog
    {
        private static readonly Dictionary<string, float> _lastErrorTimes = new Dictionary<string, float>();

        public static void Init(string path, string headerLine)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, headerLine + "\n");
            }
            catch { }
        }

        public static void WriteLine(string path, string line)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { File.AppendAllText(path, line + "\n"); } catch { }
        }

        // Rate-limits repeated error keys so a broken hook or scene state can never spam disk I/O.
        public static void WriteErrorThrottled(string path, string key, string message, float cooldownSeconds)
        {
            if (string.IsNullOrEmpty(path)) return;
            float now = Time.unscaledTime;
            float last;
            if (_lastErrorTimes.TryGetValue(key, out last) && (now - last) < cooldownSeconds) return;
            _lastErrorTimes[key] = now;
            WriteLine(path, message);
        }
    }

    // Fast cached reflection helpers for obfuscated game singletons and fields.
    // Reading a static backing field avoids calling FindObjectOfType or invoking lazy singleton
    // getters that themselves call FindObjectOfType when an object is absent from the scene.
    public static class FastReflection
    {
        private static readonly BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private static readonly BindingFlags AnyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly Dictionary<Type, FieldInfo> _staticSelfFields = new Dictionary<Type, FieldInfo>();
        private static readonly Dictionary<Type, PropertyInfo> _staticSelfProps = new Dictionary<Type, PropertyInfo>();

        // Returns the static field of type T declared on T (cached once). O(1) after first call,
        // NEVER calls FindObjectOfType. Safe for optional singletons like HalloweenEvent or Trends.
        public static T GetStaticFieldSingleton<T>() where T : class
        {
            Type type = typeof(T);
            FieldInfo field;
            if (!_staticSelfFields.TryGetValue(type, out field))
            {
                field = FindStaticFieldOfType(type, type);
                _staticSelfFields[type] = field;
            }
            if (field == null) return null;
            try
            {
                T val = field.GetValue(null) as T;
                if (val == null) return null;
                UnityEngine.Object uo = val as UnityEngine.Object;
                if (!object.ReferenceEquals(uo, null) && uo == null) return null;
                return val;
            }
            catch { return null; }
        }

        public static T GetStaticPropertySingleton<T>() where T : class
        {
            Type type = typeof(T);
            PropertyInfo prop;
            if (!_staticSelfProps.TryGetValue(type, out prop))
            {
                prop = FindStaticPropertyOfType(type, type);
                _staticSelfProps[type] = prop;
            }
            if (prop == null) return null;
            try
            {
                T val = prop.GetValue(null, null) as T;
                if (val == null) return null;
                UnityEngine.Object uo = val as UnityEngine.Object;
                if (!object.ReferenceEquals(uo, null) && uo == null) return null;
                return val;
            }
            catch { return null; }
        }

        public static FieldInfo FindStaticFieldOfType(Type ownerType, Type valueType)
        {
            if (ownerType == null || valueType == null) return null;
            FieldInfo[] fields = ownerType.GetFields(AnyStatic);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType == valueType) return fields[i];
            }
            return null;
        }

        public static PropertyInfo FindStaticPropertyOfType(Type ownerType, Type valueType)
        {
            if (ownerType == null || valueType == null) return null;
            PropertyInfo[] props = ownerType.GetProperties(AnyStatic);
            for (int i = 0; i < props.Length; i++)
            {
                if (props[i].PropertyType == valueType && props[i].GetIndexParameters().Length == 0 && props[i].GetGetMethod(true) != null)
                {
                    return props[i];
                }
            }
            return null;
        }

        public static FieldInfo FindInstanceFieldOfType(Type ownerType, Type valueType)
        {
            while (ownerType != null)
            {
                FieldInfo[] fields = ownerType.GetFields(AnyInstance | BindingFlags.DeclaredOnly);
                for (int i = 0; i < fields.Length; i++)
                {
                    if (fields[i].FieldType == valueType) return fields[i];
                }
                ownerType = ownerType.BaseType;
            }
            return null;
        }

        public static PropertyInfo FindInstancePropertyOfType(Type ownerType, Type valueType)
        {
            while (ownerType != null)
            {
                PropertyInfo[] props = ownerType.GetProperties(AnyInstance | BindingFlags.DeclaredOnly);
                for (int i = 0; i < props.Length; i++)
                {
                    if (props[i].PropertyType == valueType && props[i].GetIndexParameters().Length == 0 && props[i].GetGetMethod(true) != null)
                    {
                        return props[i];
                    }
                }
                ownerType = ownerType.BaseType;
            }
            return null;
        }
    }
}
