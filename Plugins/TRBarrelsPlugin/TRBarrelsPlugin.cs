using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using TRShared;

namespace TRBarrels
{
    [BepInPlugin("com.lolaiur.trbarrels", "Tavern Barrels", "2.5.1")]
    [BepInProcess("TravellersRest.exe")]
    public class TRBarrelsPlugin : BaseUnityPlugin
    {
        public static TRBarrelsPlugin Instance;
        public static GameObject UI_OBJ;
        public static string LogPath;

        private static BarrelManager _managerRef;

        void Awake()
        {
            Instance = this;
            LogPath = Path.Combine(Path.Combine(Paths.GameRootPath, "ModLogs"), "barrels_debug.txt");
            ModLog.Init(LogPath, "TRBarrels 2.5.1");
            Logger.LogInfo("TRBarrels 2.5.1");

            try
            {
                new Harmony("com.lolaiur.trbarrels").PatchAll();
            }
            catch (Exception ex)
            {
                ModLog.WriteLine(LogPath, "Harmony patch error (will fall back to scene scan): " + ex.Message);
            }

            EnsureManager();

            // Do NOT unsubscribe in OnDestroy: with BepInEx HideManagerGameObject=false,
            // Unity destroys the bootstrap manager GO on the first scene transition.
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void EnsureManager()
        {
            if (_managerRef != null) return;
            _managerRef = FindObjectOfType<BarrelManager>();
            if (_managerRef != null) return;

            GameObject go = new GameObject("TRBarrels_Manager");
            DontDestroyOnLoad(go);
            _managerRef = go.AddComponent<BarrelManager>();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            BarrelRegistry.OnSceneLoaded();
            if (_managerRef == null)
            {
                EnsureManager();
            }
            else
            {
                _managerRef.OnSceneChanged();
            }
        }

        internal static void CreateUIForManager(BarrelManager mgr)
        {
            if (UI_OBJ != null) return;
            try
            {
                if (FindObjectOfType<EventSystem>() == null)
                {
                    GameObject es = new GameObject("TR_EventSystem");
                    es.AddComponent<EventSystem>();
                    es.AddComponent<StandaloneInputModule>();
                    DontDestroyOnLoad(es);
                }

                Font uiFont = UIFontUtil.GetUIFont();
                Font monoFont = UIFontUtil.GetMonoFont(12);

                UI_OBJ = new GameObject("TRBarrelsCanvas");
                DontDestroyOnLoad(UI_OBJ);

                Canvas c = UI_OBJ.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 101;

                CanvasScaler cs = UI_OBJ.AddComponent<CanvasScaler>();
                cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                cs.referenceResolution = new Vector2(1920, 1080);

                UI_OBJ.AddComponent<GraphicRaycaster>();

                // === MAIN PANEL ===
                GameObject panel = new GameObject("BarrelsPanel");
                panel.transform.SetParent(UI_OBJ.transform, false);
                Image border = panel.AddComponent<Image>();
                border.color = new Color(0.6f, 0.4f, 0.2f);
                border.raycastTarget = false;
                RectTransform panelRT = panel.GetComponent<RectTransform>();
                panelRT.anchorMin = new Vector2(0, 1);
                panelRT.anchorMax = new Vector2(0, 1);
                panelRT.pivot = new Vector2(0, 1);
                panelRT.anchoredPosition = new Vector2(20, -555);
                panelRT.sizeDelta = new Vector2(360, 400);

                // Background
                GameObject bg = new GameObject("InnerBg");
                bg.transform.SetParent(panel.transform, false);
                Image bgImg = bg.AddComponent<Image>();
                bgImg.color = new Color(0.15f, 0.1f, 0.05f, 0.98f);
                bgImg.raycastTarget = true;
                bg.AddComponent<WindowPointerFocus>();
                RectTransform bgRT = bg.GetComponent<RectTransform>();
                bgRT.anchorMin = Vector2.zero;
                bgRT.anchorMax = Vector2.one;
                bgRT.offsetMin = new Vector2(2, 2);
                bgRT.offsetMax = new Vector2(-2, -2);

                // === HEADER ===
                GameObject header = new GameObject("Header");
                header.transform.SetParent(bg.transform, false);
                Image hImg = header.AddComponent<Image>();
                hImg.color = new Color(0.25f, 0.15f, 0.05f, 1f);
                RectTransform headerRT = header.GetComponent<RectTransform>();
                headerRT.anchorMin = new Vector2(0, 1);
                headerRT.anchorMax = new Vector2(1, 1);
                headerRT.pivot = new Vector2(0, 1);
                headerRT.anchoredPosition = Vector2.zero;
                headerRT.sizeDelta = new Vector2(0, 30);

                GameObject hTitle = new GameObject("Title");
                hTitle.transform.SetParent(header.transform, false);
                Text ht = hTitle.AddComponent<Text>();
                if (uiFont != null) ht.font = uiFont;
                ht.text = "TR AGING TRACKER 2.5.1 (F2)";
                ht.alignment = TextAnchor.MiddleCenter;
                ht.color = new Color(1f, 0.8f, 0.4f);
                ht.fontSize = 14;
                ht.raycastTarget = false;
                RectTransform htRT = hTitle.GetComponent<RectTransform>();
                htRT.anchorMin = Vector2.zero;
                htRT.anchorMax = Vector2.one;
                htRT.offsetMin = Vector2.zero;
                htRT.offsetMax = Vector2.zero;

                WindowDragger drag = header.AddComponent<WindowDragger>();
                drag.TargetRect = panelRT;

                // === BODY CONTAINER ===
                GameObject body = new GameObject("Body");
                body.transform.SetParent(bg.transform, false);
                RectTransform bodyRT = body.AddComponent<RectTransform>();
                bodyRT.anchorMin = Vector2.zero;
                bodyRT.anchorMax = Vector2.one;
                bodyRT.offsetMin = Vector2.zero;
                bodyRT.offsetMax = new Vector2(0, -30);

                // === SUMMARY BAR ===
                GameObject summaryObj = new GameObject("Summary");
                summaryObj.transform.SetParent(body.transform, false);
                Text summaryText = summaryObj.AddComponent<Text>();
                if (uiFont != null) summaryText.font = uiFont;
                summaryText.fontSize = 11;
                summaryText.color = new Color(0.85f, 0.8f, 0.7f);
                summaryText.alignment = TextAnchor.MiddleCenter;
                summaryText.raycastTarget = false;
                summaryText.text = "Scanning barrels...";
                RectTransform summaryRT = summaryObj.GetComponent<RectTransform>();
                summaryRT.anchorMin = new Vector2(0, 1);
                summaryRT.anchorMax = new Vector2(1, 1);
                summaryRT.pivot = new Vector2(0.5f, 1);
                summaryRT.anchoredPosition = new Vector2(0, -2);
                summaryRT.sizeDelta = new Vector2(-10, 20);

                // === SCROLL VIEW ===
                GameObject scrollObj = new GameObject("Scroll View");
                scrollObj.transform.SetParent(body.transform, false);
                RectTransform scrollRT = scrollObj.AddComponent<RectTransform>();
                scrollRT.anchorMin = Vector2.zero;
                scrollRT.anchorMax = Vector2.one;
                scrollRT.offsetMin = new Vector2(5, 22);
                scrollRT.offsetMax = new Vector2(-22, -24);

                ScrollRect sr = scrollObj.AddComponent<ScrollRect>();
                sr.horizontal = false;
                sr.vertical = true;
                sr.scrollSensitivity = 25f;
                sr.movementType = ScrollRect.MovementType.Elastic;
                sr.elasticity = 0.1f;
                sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

                GameObject viewport = new GameObject("Viewport");
                viewport.transform.SetParent(scrollObj.transform, false);
                viewport.AddComponent<WindowPointerFocus>();
                RectTransform viewRT = viewport.AddComponent<RectTransform>();
                viewRT.anchorMin = Vector2.zero;
                viewRT.anchorMax = Vector2.one;
                viewRT.offsetMin = Vector2.zero;
                viewRT.offsetMax = Vector2.zero;
                viewport.AddComponent<RectMask2D>();
                Image vImg = viewport.AddComponent<Image>();
                vImg.color = new Color(0, 0, 0, 0);
                vImg.raycastTarget = true;
                sr.viewport = viewRT;

                GameObject content = new GameObject("Content");
                content.transform.SetParent(viewport.transform, false);
                RectTransform contentRT = content.AddComponent<RectTransform>();
                contentRT.anchorMin = new Vector2(0, 1);
                contentRT.anchorMax = new Vector2(1, 1);
                contentRT.pivot = new Vector2(0, 1);
                contentRT.sizeDelta = new Vector2(0, 300);
                sr.content = contentRT;

                // === SCROLLBAR (child of Body so collapse hides it cleanly) ===
                GameObject scrollbarObj = new GameObject("Scrollbar Vertical");
                scrollbarObj.transform.SetParent(body.transform, false);
                RectTransform sbRT = scrollbarObj.AddComponent<RectTransform>();
                sbRT.anchorMin = new Vector2(1, 0);
                sbRT.anchorMax = new Vector2(1, 1);
                sbRT.pivot = new Vector2(1, 1);
                sbRT.anchoredPosition = new Vector2(-4, -24);
                sbRT.sizeDelta = new Vector2(14, -46);

                Image sbImg = scrollbarObj.AddComponent<Image>();
                sbImg.color = new Color(0.1f, 0.1f, 0.1f, 0.5f);
                sbImg.raycastTarget = false;

                Scrollbar sb = scrollbarObj.AddComponent<Scrollbar>();
                sb.direction = Scrollbar.Direction.BottomToTop;
                sr.verticalScrollbar = sb;

                GameObject slidingArea = new GameObject("Sliding Area");
                slidingArea.transform.SetParent(scrollbarObj.transform, false);
                RectTransform slideRT = slidingArea.AddComponent<RectTransform>();
                slideRT.anchorMin = Vector2.zero;
                slideRT.anchorMax = Vector2.one;
                slideRT.offsetMin = Vector2.zero;
                slideRT.offsetMax = Vector2.zero;

                GameObject handle = new GameObject("Handle");
                handle.transform.SetParent(slidingArea.transform, false);
                RectTransform handleRT = handle.AddComponent<RectTransform>();
                handleRT.offsetMin = Vector2.zero;
                handleRT.offsetMax = Vector2.zero;

                Image handleImg = handle.AddComponent<Image>();
                handleImg.color = new Color(0.45f, 0.35f, 0.25f, 0.85f);
                sb.handleRect = handleRT;
                sb.targetGraphic = handleImg;

                // --- RESIZE GRIP (child of Body so collapse hides it cleanly) ---
                GameObject grip = new GameObject("ResizeGrip");
                grip.transform.SetParent(body.transform, false);
                RectTransform gripRT = grip.AddComponent<RectTransform>();
                gripRT.anchorMin = new Vector2(1, 0);
                gripRT.anchorMax = new Vector2(1, 0);
                gripRT.pivot = new Vector2(1, 0);
                gripRT.anchoredPosition = Vector2.zero;
                gripRT.sizeDelta = new Vector2(20, 20);

                Image gripImg = grip.AddComponent<Image>();
                gripImg.color = new Color(0.5f, 0.35f, 0.15f, 0.9f);

                GameObject tri = new GameObject("Triangle");
                tri.transform.SetParent(grip.transform, false);
                Text triText = tri.AddComponent<Text>();
                if (uiFont != null) triText.font = uiFont;
                triText.text = "\u25E2";
                triText.fontSize = 16;
                triText.color = new Color(1f, 0.9f, 0.7f, 0.8f);
                triText.alignment = TextAnchor.MiddleCenter;
                triText.raycastTarget = false;
                RectTransform triRT = tri.GetComponent<RectTransform>();
                triRT.anchorMin = Vector2.zero;
                triRT.anchorMax = Vector2.one;
                triRT.sizeDelta = Vector2.zero;

                ResizeHandler rh = grip.AddComponent<ResizeHandler>();
                rh.PanelRect = panelRT;

                // --- COLLAPSE BUTTON ---
                GameObject btnObj = new GameObject("CollapseBtn");
                btnObj.transform.SetParent(header.transform, false);
                Image btnImg = btnObj.AddComponent<Image>();
                btnImg.color = new Color(0.18f, 0.28f, 0.18f, 1f);
                RectTransform btnRT = btnObj.GetComponent<RectTransform>();
                btnRT.anchorMin = new Vector2(1, 0.5f);
                btnRT.anchorMax = new Vector2(1, 0.5f);
                btnRT.pivot = new Vector2(1, 0.5f);
                btnRT.anchoredPosition = new Vector2(-5, 0);
                btnRT.sizeDelta = new Vector2(18, 18);

                Button btn = btnObj.AddComponent<Button>();
                btn.targetGraphic = btnImg;
                UIStyleUtil.ApplyButtonColors(btn, btnImg.color);

                GameObject btnLabelObj = new GameObject("Label");
                btnLabelObj.transform.SetParent(btnObj.transform, false);
                Text btnLabel = btnLabelObj.AddComponent<Text>();
                if (uiFont != null) btnLabel.font = uiFont;
                btnLabel.text = "-";
                btnLabel.alignment = TextAnchor.MiddleCenter;
                btnLabel.color = Color.white;
                btnLabel.fontStyle = FontStyle.Bold;
                btnLabel.raycastTarget = false;
                RectTransform btnLabelRT = btnLabelObj.GetComponent<RectTransform>();
                btnLabelRT.anchorMin = Vector2.zero;
                btnLabelRT.anchorMax = Vector2.one;
                btnLabelRT.offsetMin = Vector2.zero;
                btnLabelRT.offsetMax = Vector2.zero;

                CollapseHandler ch = btnObj.AddComponent<CollapseHandler>();
                ch.PanelRect = panelRT;
                ch.ContentObj = body;
                ch.ExpandedHeight = 400f;
                ch.CollapsedHeight = 34f;
                ch.Label = btnLabel;
                btn.onClick.AddListener(ch.OnToggle);

                // === WIRE MANAGER & PROPORTIONAL COLUMNS ===
                mgr.ContentRect = contentRT;
                mgr.SummaryText = summaryText;
                mgr.TextName = CreateProportionalColumn(content.transform, "ColName", monoFont, 0.01f, 0.54f, TextAnchor.UpperLeft);
                mgr.TextStage = CreateProportionalColumn(content.transform, "ColStage", monoFont, 0.55f, 0.77f, TextAnchor.UpperCenter);
                mgr.TextTime = CreateProportionalColumn(content.transform, "ColTime", monoFont, 0.78f, 0.99f, TextAnchor.UpperRight);

                UIRaycastUtil.Optimize(UI_OBJ);
                UI_OBJ.SetActive(mgr.ShowUI);
                ModLog.WriteLine(LogPath, "UI created (font=" + (monoFont != null ? monoFont.name : "null") + ")");
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(LogPath, "CreateUI", "CreateUI err: " + ex.Message, 30f);
            }
        }

        private static Text CreateProportionalColumn(Transform parent, string name, Font font, float anchorMinX, float anchorMaxX, TextAnchor align)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Text t = go.AddComponent<Text>();
            t.raycastTarget = false;
            if (font != null) t.font = font;
            t.fontStyle = FontStyle.Normal;
            t.fontSize = 12;
            t.lineSpacing = 1.15f;
            t.color = Color.white;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(anchorMinX, 1f);
            rt.anchorMax = new Vector2(anchorMaxX, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            ContentSizeFitter csf = go.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return t;
        }
    }

    // Event-driven registry of live AgingBarrel instances, populated via Harmony hooks on
    // AgingBarrel.OnEnable / OnDisable so TRBarrels never has to call FindObjectsOfType on a timer.
    internal static class BarrelRegistry
    {
        private static readonly HashSet<AgingBarrel> _barrels = new HashSet<AgingBarrel>();
        private static readonly List<AgingBarrel> _deadScratch = new List<AgingBarrel>(8);
        private static bool _harmonyActive;
        private static bool _seededThisScene;

        public static void Register(AgingBarrel barrel)
        {
            if (barrel == null) return;
            _harmonyActive = true;
            _barrels.Add(barrel);
        }

        public static void Unregister(AgingBarrel barrel)
        {
            if (barrel == null) return;
            _barrels.Remove(barrel);
        }

        public static void OnSceneLoaded()
        {
            _seededThisScene = false;
            PruneDead();
        }

        public static void EnsureSeeded(List<AgingBarrel> output)
        {
            if (!_seededThisScene && (!_harmonyActive || _barrels.Count == 0))
            {
                _seededThisScene = true;
                AgingBarrel[] found = UnityEngine.Object.FindObjectsOfType<AgingBarrel>();
                for (int i = 0; i < found.Length; i++)
                {
                    if (found[i] != null) _barrels.Add(found[i]);
                }
            }

            output.Clear();
            _deadScratch.Clear();
            foreach (AgingBarrel b in _barrels)
            {
                if (b == null) _deadScratch.Add(b);
                else output.Add(b);
            }
            for (int i = 0; i < _deadScratch.Count; i++) _barrels.Remove(_deadScratch[i]);
        }

        private static void PruneDead()
        {
            _deadScratch.Clear();
            foreach (AgingBarrel b in _barrels)
            {
                if (b == null) _deadScratch.Add(b);
            }
            for (int i = 0; i < _deadScratch.Count; i++) _barrels.Remove(_deadScratch[i]);
        }
    }

    [HarmonyPatch(typeof(AgingBarrel))]
    internal static class AgingBarrelLifecyclePatches
    {
        [HarmonyPatch("OnEnable")]
        [HarmonyPostfix]
        public static void OnEnable_Postfix(AgingBarrel __instance)
        {
            BarrelRegistry.Register(__instance);
        }

        [HarmonyPatch("OnDisable")]
        [HarmonyPostfix]
        public static void OnDisable_Postfix(AgingBarrel __instance)
        {
            BarrelRegistry.Unregister(__instance);
        }
    }

    // Resolves FoodInstance's obfuscated aging-level member once and compiles it into a delegate
    // for zero-boxing hot-path reads. Checks the 0.7.7.6 name (FGAHADLHIDO) first, then falls back
    // to structural IL detection (the int property whose setter clamps at 4, distinguishing it from
    // quality which clamps at 5) so future obfuscation passes keep working automatically.
    internal static class AgingLevelAccessor
    {
        private const string KnownAgingMember = "FGAHADLHIDO";

        private static bool _resolved;
        private static Func<FoodInstance, int> _getterDelegate;
        private static PropertyInfo _prop;
        private static FieldInfo _field;

        public static int GetAgingLevel(FoodInstance food)
        {
            if (food == null) return -1;
            if (!_resolved) Resolve();

            if (_getterDelegate != null)
            {
                try { return _getterDelegate(food); } catch { }
            }
            if (_prop != null)
            {
                try { return (int)_prop.GetValue(food, null); } catch { }
            }
            if (_field != null)
            {
                try { return (int)_field.GetValue(food); } catch { }
            }
            return -1;
        }

        private static void Resolve()
        {
            _resolved = true;
            Type t = typeof(FoodInstance);
            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

            // 1. Direct known name (0.7.7.6: FGAHADLHIDO).
            PropertyInfo knownProp = t.GetProperty(KnownAgingMember, flags);
            if (knownProp != null && knownProp.PropertyType == typeof(int) && knownProp.GetGetMethod(true) != null)
            {
                BindProperty(knownProp);
                return;
            }
            FieldInfo knownField = t.GetField(KnownAgingMember, flags);
            if (knownField != null && knownField.FieldType == typeof(int))
            {
                _field = knownField;
                return;
            }

            // 2. Obfuscation-resilient fallback: AgingLevel's setter clamps value > 4 (ldc.i4.4 = 0x1A)
            //    without loading 5 (ldc.i4.5 = 0x1B, which belongs to quality 0..5).
            PropertyInfo[] props = t.GetProperties(flags);
            for (int i = 0; i < props.Length; i++)
            {
                PropertyInfo p = props[i];
                if (p.PropertyType != typeof(int) || p.GetIndexParameters().Length != 0) continue;
                MethodInfo getter = p.GetGetMethod(true);
                MethodInfo setter = p.GetSetMethod(true);
                if (getter == null || setter == null) continue;

                if (SetterClampsAtFourOnly(setter))
                {
                    BindProperty(p);
                    ModLog.WriteLine(TRBarrelsPlugin.LogPath, "Resolved aging-level property dynamically: " + p.Name);
                    return;
                }
            }
        }

        private static void BindProperty(PropertyInfo prop)
        {
            _prop = prop;
            try
            {
                MethodInfo getter = prop.GetGetMethod(true);
                if (getter != null)
                {
                    _getterDelegate = (Func<FoodInstance, int>)Delegate.CreateDelegate(typeof(Func<FoodInstance, int>), getter);
                }
            }
            catch { }
        }

        private static bool SetterClampsAtFourOnly(MethodInfo setter)
        {
            try
            {
                MethodBody body = setter.GetMethodBody();
                if (body == null) return false;
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0 || il.Length > 48) return false;

                bool hasFour = false;
                bool hasFive = false;
                for (int i = 0; i < il.Length; i++)
                {
                    byte op = il[i];
                    if (op == 0x1A) hasFour = true;      // ldc.i4.4
                    else if (op == 0x1B) hasFive = true; // ldc.i4.5
                }
                return hasFour && !hasFive;
            }
            catch
            {
                return false;
            }
        }
    }

    public class BarrelManager : MonoBehaviour
    {
        public Text SummaryText;
        public Text TextName;
        public Text TextStage;
        public Text TextTime;
        public RectTransform ContentRect;
        public bool ShowUI = true;

        private const float ListUpdateInterval = 2f;
        private float _nextUpdateTime = 0f;
        private static bool _bannerShown;

        private readonly List<AgingBarrel> _activeBarrels = new List<AgingBarrel>(32);
        private readonly List<BarrelEntry> _entryPool = new List<BarrelEntry>(64);
        private readonly List<BarrelEntry> _entries = new List<BarrelEntry>(64);

        private readonly StringBuilder _sbSummary = new StringBuilder(96);
        private readonly StringBuilder _sbName = new StringBuilder(1024);
        private readonly StringBuilder _sbStage = new StringBuilder(512);
        private readonly StringBuilder _sbTime = new StringBuilder(512);
        private string _lastSummary;
        private string _lastName;
        private string _lastStage;
        private string _lastTime;

        private readonly Dictionary<Item, string> _itemNameCache = new Dictionary<Item, string>(64);

        private static readonly FieldInfo ItemInstanceItemField =
            typeof(ItemInstance).GetField("item", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo ItemIdField =
            typeof(Item).GetField("id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        private static bool _worldMinuteResolved;
        private static Func<ulong> _getWorldMinute;
        private static PropertyInfo _worldMinuteProp;
        private static FieldInfo _worldMinuteField;

        private class BarrelEntry
        {
            public string DisplayName;
            public int Qty;
            public string Stage;
            public string Time;
            public double ProgressVal;
            public int StageVal;
        }

        void Start()
        {
            if (!_bannerShown)
            {
                _bannerShown = true;
                LoadStatusBanner banner = new GameObject("TRBarrels_LoadMsg").AddComponent<LoadStatusBanner>();
                banner.ModName = "TRBarrels";
                banner.SlotIndex = 1;
                DontDestroyOnLoad(banner.gameObject);
            }
            if (TRBarrelsPlugin.UI_OBJ == null) TRBarrelsPlugin.CreateUIForManager(this);
        }

        public void OnSceneChanged()
        {
            _itemNameCache.Clear();
            _nextUpdateTime = 0f;
            if (TRBarrelsPlugin.UI_OBJ == null) TRBarrelsPlugin.CreateUIForManager(this);
        }

        public void TriggerImmediateRefresh()
        {
            _nextUpdateTime = 0f;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F2))
            {
                ShowUI = !ShowUI;
                if (TRBarrelsPlugin.UI_OBJ != null)
                {
                    TRBarrelsPlugin.UI_OBJ.SetActive(ShowUI);
                    if (ShowUI) _nextUpdateTime = 0f;
                }
            }

            if (TRBarrelsPlugin.UI_OBJ == null) TRBarrelsPlugin.CreateUIForManager(this);
            if (TRBarrelsPlugin.UI_OBJ == null || !TRBarrelsPlugin.UI_OBJ.activeInHierarchy) return;
            if (Time.unscaledTime < _nextUpdateTime) return;
            _nextUpdateTime = Time.unscaledTime + ListUpdateInterval;
            UpdateList();
        }

        private static ulong GetCurrentWorldMinute()
        {
            if (!_worldMinuteResolved)
            {
                _worldMinuteResolved = true;
                _worldMinuteProp = FastReflection.FindStaticPropertyOfType(typeof(WorldTime), typeof(ulong));
                if (_worldMinuteProp != null)
                {
                    try
                    {
                        MethodInfo getter = _worldMinuteProp.GetGetMethod(true);
                        if (getter != null)
                        {
                            _getWorldMinute = (Func<ulong>)Delegate.CreateDelegate(typeof(Func<ulong>), getter);
                        }
                    }
                    catch { }
                }
                if (_getWorldMinute == null)
                {
                    _worldMinuteField = FastReflection.FindStaticFieldOfType(typeof(WorldTime), typeof(ulong));
                }
            }

            if (_getWorldMinute != null)
            {
                try { return _getWorldMinute(); } catch { }
            }
            if (_worldMinuteProp != null)
            {
                try { return (ulong)_worldMinuteProp.GetValue(null, null); } catch { }
            }
            if (_worldMinuteField != null)
            {
                try { return (ulong)_worldMinuteField.GetValue(null); } catch { }
            }
            return 0UL;
        }

        private BarrelEntry AcquireEntry(int poolIndex)
        {
            if (poolIndex < _entryPool.Count) return _entryPool[poolIndex];
            BarrelEntry e = new BarrelEntry();
            _entryPool.Add(e);
            return e;
        }

        private static int CompareEntries(BarrelEntry a, BarrelEntry b)
        {
            int r = b.StageVal.CompareTo(a.StageVal);
            if (r != 0) return r;
            r = b.ProgressVal.CompareTo(a.ProgressVal);
            if (r != 0) return r;
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.Ordinal);
        }

        void UpdateList()
        {
            if (TextName == null) return;
            try
            {
                BarrelRegistry.EnsureSeeded(_activeBarrels);
                _entries.Clear();

                // Read current game minute ONCE per refresh (previously re-reflected per slot!).
                ulong currentMinute = GetCurrentWorldMinute();

                int poolIdx = 0;
                int readyCount = 0;
                int agingCount = 0;
                int emptyCount = 0;

                for (int bIdx = 0; bIdx < _activeBarrels.Count; bIdx++)
                {
                    AgingBarrel barrel = _activeBarrels[bIdx];
                    if (barrel == null || !barrel.gameObject.activeInHierarchy || !barrel.enabled) continue;

                    Slot[] slots = barrel.inputSlot;
                    if (slots == null || slots.Length == 0) continue;
                    Timer[] timers = barrel.timer;

                    for (int i = 0; i < slots.Length; i++)
                    {
                        BarrelEntry e = AcquireEntry(poolIdx++);
                        Slot slot = slots[i];
                        if (slot == null || slot.Stack <= 0 || slot.itemInstance == null)
                        {
                            e.DisplayName = null;
                            e.Qty = 0;
                            e.Stage = "<color=#888888>---</color>";
                            e.Time = "<color=#888888>---</color>";
                            e.ProgressVal = -1;
                            e.StageVal = -1;
                            emptyCount++;
                            _entries.Add(e);
                            continue;
                        }

                        e.Qty = slot.Stack;
                        e.DisplayName = GetCachedItemName(slot.itemInstance);

                        FoodInstance foodInst = slot.itemInstance as FoodInstance;
                        int agingLevel = foodInst != null ? AgingLevelAccessor.GetAgingLevel(foodInst) : -1;

                        double timerProgress = 0.0;
                        bool haveTimer = false;
                        if (timers != null && i < timers.Length && timers[i] != null)
                        {
                            Timer t = timers[i];
                            if (t.totalMinToFinish > 0UL && t.dateStartedMin > 0UL && currentMinute >= t.dateStartedMin)
                            {
                                timerProgress = ((double)(currentMinute - t.dateStartedMin) / (double)t.totalMinToFinish) * 100.0;
                                if (timerProgress < 0.0) timerProgress = 0.0;
                                else if (timerProgress > 100.0) timerProgress = 100.0;
                                haveTimer = true;
                            }
                        }

                        e.StageVal = agingLevel;
                        if (agingLevel >= 4)
                        {
                            e.Stage = "<color=#FF4500>Grand R.</color>";
                            e.Time = "<color=green>100.0%</color>";
                            e.ProgressVal = 101.0;
                            readyCount++;
                        }
                        else
                        {
                            if (agingLevel == 3) e.Stage = "<color=#cc88ff>Reserve</color>";
                            else if (agingLevel == 2) e.Stage = "<color=#66ff66>Young</color>";
                            else if (agingLevel == 1) e.Stage = "<color=#88ccff>Aging</color>";
                            else e.Stage = "Unaged";

                            double progress;
                            if (haveTimer) progress = timerProgress;
                            else if (agingLevel == 3) progress = 75.0;
                            else if (agingLevel == 2) progress = 40.0;
                            else progress = 0.0;

                            if (progress > 0.0)
                            {
                                e.ProgressVal = progress;
                                e.Time = progress.ToString("F1") + "%";
                                agingCount++;
                            }
                            else
                            {
                                e.ProgressVal = 0.0;
                                e.Time = "---";
                                agingCount++;
                            }
                        }

                        _entries.Add(e);
                    }
                }

                _entries.Sort(CompareEntries);

                // Summary bar
                if (SummaryText != null)
                {
                    _sbSummary.Length = 0;
                    _sbSummary.Append("<color=#FF6633>Grand R: ").Append(readyCount)
                              .Append("</color>  |  <color=#88ccff>Aging: ").Append(agingCount)
                              .Append("</color>  |  <color=#888888>Empty: ").Append(emptyCount).Append("</color>");
                    UITextUtil.SetTextIfChanged(SummaryText, _sbSummary, ref _lastSummary);
                }

                _sbName.Length = 0;
                _sbStage.Length = 0;
                _sbTime.Length = 0;

                _sbName.Append("<size=13><b>Product</b></size>\n");
                _sbStage.Append("<size=13><b>Stage</b></size>\n");
                _sbTime.Append("<size=13><b>Progress</b></size>\n");

                if (_entries.Count == 0)
                {
                    _sbName.Append("<color=#888888>No aging barrels found</color>\n");
                    _sbStage.Append('\n');
                    _sbTime.Append('\n');
                }
                else
                {
                    for (int i = 0; i < _entries.Count; i++)
                    {
                        BarrelEntry e = _entries[i];
                        if (e.DisplayName == null)
                        {
                            _sbName.Append("<color=#888888>Empty</color>\n");
                        }
                        else
                        {
                            int maxChars = 17;
                            if (e.DisplayName.Length > maxChars)
                            {
                                _sbName.Append(e.DisplayName, 0, maxChars - 1).Append('.');
                            }
                            else
                            {
                                _sbName.Append(e.DisplayName);
                            }
                            _sbName.Append(" <size=11>(x").Append(e.Qty).Append(")</size>\n");
                        }
                        _sbStage.Append(e.Stage).Append('\n');
                        _sbTime.Append(e.Time).Append('\n');
                    }
                }

                bool changed = UITextUtil.SetTextIfChanged(TextName, _sbName, ref _lastName);
                changed |= UITextUtil.SetTextIfChanged(TextStage, _sbStage, ref _lastStage);
                changed |= UITextUtil.SetTextIfChanged(TextTime, _sbTime, ref _lastTime);

                if (changed && ContentRect != null)
                {
                    float h = Mathf.Max(300f, (_entries.Count + 2) * 18f);
                    if (TextName.preferredHeight + 16f > h) h = TextName.preferredHeight + 16f;
                    ContentRect.sizeDelta = new Vector2(0f, h);
                }
            }
            catch (Exception ex)
            {
                UITextUtil.SetTextIfChanged(TextName, "UI Err: " + ex.Message);
            }
        }

        private string GetCachedItemName(ItemInstance itemInstance)
        {
            if (itemInstance == null) return "Unknown";
            Item itemObj = null;
            if (ItemInstanceItemField != null)
            {
                try { itemObj = ItemInstanceItemField.GetValue(itemInstance) as Item; } catch { }
            }

            if (itemObj != null)
            {
                string cached;
                if (_itemNameCache.TryGetValue(itemObj, out cached)) return cached;

                string resolved = ResolveCleanName(itemObj);
                _itemNameCache[itemObj] = resolved;
                return resolved;
            }
            return "Unknown";
        }

        private static string ResolveCleanName(Item itemObj)
        {
            string name = null;
            try
            {
                if (!string.IsNullOrEmpty(itemObj.nameId))
                {
                    name = LocalisationSystem.Get(itemObj.nameId);
                }
                if (string.IsNullOrEmpty(name) && ItemIdField != null)
                {
                    int idVal = (int)ItemIdField.GetValue(itemObj);
                    name = LocalisationSystem.Get("Items/item_name_" + idVal);
                }
            }
            catch { }

            if (string.IsNullOrEmpty(name)) name = itemObj.name;
            if (!string.IsNullOrEmpty(name))
            {
                int dash = name.IndexOf('-');
                if (dash >= 0 && dash + 1 < name.Length) name = name.Substring(dash + 1).Trim();
                name = name.Replace("(Food)", "").Replace("(Clone)", "").Trim();
            }
            return string.IsNullOrEmpty(name) ? "Unknown" : name;
        }
    }
}
