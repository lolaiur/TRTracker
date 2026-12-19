using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using BepInEx;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using TRShared;

namespace TRTracker
{
    [BepInPlugin("com.lolaiur.trtracker", "Tavern Tracker", "2.5.1")]
    [BepInProcess("TravellersRest.exe")]
    public class TRTrackerPlugin : BaseUnityPlugin
    {
        public static TRTrackerPlugin Instance;
        public static string LogPath;

        private static TrackerManager _managerRef;
        private float _nextManagerCheck;

        void Awake()
        {
            Instance = this;
            LogPath = Path.Combine(Path.Combine(Paths.GameRootPath, "ModLogs"), "tracker_debug.txt");
            ModLog.Init(LogPath, "TRTracker 2.5.1");
            Logger.LogInfo("TRTracker 2.5.1");

            EnsureManagerForScene(SceneManager.GetActiveScene().name);

            // Do NOT unsubscribe in OnDestroy: with BepInEx HideManagerGameObject=false,
            // Unity destroys the bootstrap manager GO on the first scene transition, so this
            // static handler must remain subscribed to recreate our manager in LoadingScene.
            SceneManager.sceneLoaded += OnPluginSceneLoaded;
        }

        private static void OnPluginSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try
            {
                EnsureManagerForScene(scene.name);
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(LogPath, "sceneLoaded", "Plugin sceneLoaded err: " + ex.Message, 10f);
            }
        }

        void Update()
        {
            if (_managerRef != null) return;
            if (Time.unscaledTime < _nextManagerCheck) return;
            _nextManagerCheck = Time.unscaledTime + 1f;
            EnsureManagerForScene(SceneManager.GetActiveScene().name);
        }

        private static void EnsureManagerForScene(string sceneName)
        {
            if (_managerRef != null) return;
            _managerRef = FindObjectOfType<TrackerManager>();
            if (_managerRef != null) return;

            GameObject go = new GameObject("TRTracker_Manager");
            DontDestroyOnLoad(go);
            _managerRef = go.AddComponent<TrackerManager>();
            ModLog.WriteLine(LogPath, "Created manager for scene " + (string.IsNullOrEmpty(sceneName) ? "<init>" : sceneName));
        }
    }

    public class TrackerManager : MonoBehaviour
    {
        public static GameObject UI_OBJ;
        public static UIHandler UI;
        public static StatsHandler Stats;
        public static TimeHandler TimeCtrl;

        private Coroutine _refreshLoop;
        private bool _showUI = true;
        private static bool _bannerShown;

        void Awake()
        {
            Stats = new StatsHandler();
            TimeCtrl = new TimeHandler();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try
            {
                TRTrackerPatch.ClearSceneCache();
                if (scene.name == "Gameplay")
                {
                    EnsureRefreshLoop();
                }
                ForceRecreate();
            }
            catch { }
        }

        public void ForceRecreate()
        {
            if (UI_OBJ != null)
            {
                if (_showUI && !UI_OBJ.activeSelf) UI_OBJ.SetActive(true);
                return;
            }
            CreateUI();
        }

        void Start()
        {
            if (!_bannerShown)
            {
                _bannerShown = true;
                LoadStatusBanner banner = new GameObject("TRTracker_LoadMsg").AddComponent<LoadStatusBanner>();
                banner.ModName = "TRTracker";
                banner.SlotIndex = 0;
                DontDestroyOnLoad(banner.gameObject);
            }
            CreateUI();
            EnsureRefreshLoop();
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (_refreshLoop != null)
            {
                StopCoroutine(_refreshLoop);
                _refreshLoop = null;
            }
        }

        private void EnsureRefreshLoop()
        {
            if (_refreshLoop == null) _refreshLoop = StartCoroutine(RefreshTrackerLoop());
        }

        private IEnumerator RefreshTrackerLoop()
        {
            WaitForSecondsRealtime delay = new WaitForSecondsRealtime(2f);
            while (true)
            {
                if (_showUI && UI_OBJ != null && UI_OBJ.activeInHierarchy)
                {
                    try { TRTrackerPatch.Refresh(); } catch { }
                }
                yield return delay;
            }
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F1))
            {
                _showUI = !_showUI;
                if (UI_OBJ != null)
                {
                    UI_OBJ.SetActive(_showUI);
                    if (_showUI)
                    {
                        try { TRTrackerPatch.Refresh(); } catch { }
                    }
                }
            }
            if (Input.GetKeyDown(KeyCode.F9))
            {
                if (TimeCtrl != null)
                {
                    TimeCtrl.ToggleFreeze();
                    if (_showUI)
                    {
                        try { TRTrackerPatch.Refresh(); } catch { }
                    }
                }
            }

            if (UI_OBJ == null) CreateUI();
        }

        void CreateUI()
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
                Font monoFont = UIFontUtil.GetMonoFont(14);

                UI_OBJ = new GameObject("TRTrackerCanvas");
                DontDestroyOnLoad(UI_OBJ);

                Canvas c = UI_OBJ.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 104;

                CanvasScaler cs = UI_OBJ.AddComponent<CanvasScaler>();
                cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                cs.referenceResolution = new Vector2(1920, 1080);

                UI_OBJ.AddComponent<GraphicRaycaster>();

                // --- PANEL (Root) ---
                GameObject panel = new GameObject("TRPanel");
                panel.transform.SetParent(UI_OBJ.transform, false);
                RectTransform panelRT = panel.AddComponent<RectTransform>();

                Image border = panel.AddComponent<Image>();
                border.color = new Color(0.6f, 0.4f, 0.2f);
                border.raycastTarget = false;
                panelRT.anchorMin = new Vector2(0, 1);
                panelRT.anchorMax = new Vector2(0, 1);
                panelRT.pivot = new Vector2(0, 1);
                panelRT.anchoredPosition = new Vector2(20, -120);
                panelRT.sizeDelta = new Vector2(360, 420);

                // --- BACKGROUND ---
                GameObject bg = new GameObject("Background");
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

                // --- HEADER ---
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

                // Header Title
                GameObject hTitle = new GameObject("Title");
                hTitle.transform.SetParent(header.transform, false);
                Text ht = hTitle.AddComponent<Text>();
                if (uiFont != null) ht.font = uiFont;
                ht.text = "TR TAVERN TRACKER 2.5.1 (F1)";
                ht.alignment = TextAnchor.MiddleCenter;
                ht.color = new Color(1f, 0.8f, 0.4f);
                ht.fontSize = 14;
                ht.raycastTarget = false;
                RectTransform htRT = hTitle.GetComponent<RectTransform>();
                htRT.anchorMin = Vector2.zero;
                htRT.anchorMax = Vector2.one;
                htRT.sizeDelta = Vector2.zero;
                htRT.anchoredPosition = Vector2.zero;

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
                ch.ExpandedHeight = 420f;
                ch.CollapsedHeight = 34f;
                ch.Label = btnLabel;
                btn.onClick.AddListener(ch.OnToggle);

                UI = panel.AddComponent<UIHandler>();

                // --- SCROLL VIEW ---
                GameObject scrollObj = new GameObject("Scroll View");
                scrollObj.transform.SetParent(bg.transform, false);
                RectTransform scrollRT = scrollObj.AddComponent<RectTransform>();
                scrollRT.anchorMin = Vector2.zero;
                scrollRT.anchorMax = Vector2.one;
                scrollRT.offsetMin = new Vector2(10, 22);
                scrollRT.offsetMax = new Vector2(-24, -35);

                ScrollRect sr = scrollObj.AddComponent<ScrollRect>();
                sr.horizontal = false;
                sr.vertical = true;
                sr.scrollSensitivity = 25f;
                sr.movementType = ScrollRect.MovementType.Elastic;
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
                contentRT.sizeDelta = Vector2.zero;
                sr.content = contentRT;

                ContentSizeFitter csf = content.AddComponent<ContentSizeFitter>();
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                VerticalLayoutGroup vlg = content.AddComponent<VerticalLayoutGroup>();
                vlg.childControlHeight = true;
                vlg.childControlWidth = true;
                vlg.childForceExpandHeight = false;
                vlg.childForceExpandWidth = true;

                // --- SCROLLBAR ---
                GameObject scrollbarObj = new GameObject("Scrollbar Vertical");
                scrollbarObj.transform.SetParent(bg.transform, false);
                RectTransform sbRT = scrollbarObj.AddComponent<RectTransform>();
                sbRT.anchorMin = new Vector2(1, 0);
                sbRT.anchorMax = new Vector2(1, 1);
                sbRT.pivot = new Vector2(1, 1);
                sbRT.anchoredPosition = new Vector2(-4, -35);
                sbRT.sizeDelta = new Vector2(14, -58);

                Image sbBgImg = scrollbarObj.AddComponent<Image>();
                sbBgImg.color = new Color(0.1f, 0.1f, 0.1f, 0.5f);
                sbBgImg.raycastTarget = false;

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

                UI.ContentObj = scrollObj;

                // --- CONTENT TEXT ---
                GameObject text = new GameObject("TRText");
                text.transform.SetParent(content.transform, false);
                Text t = text.AddComponent<Text>();
                t.raycastTarget = false;
                if (monoFont != null) t.font = monoFont;
                t.color = Color.white;
                t.fontSize = 14;
                t.lineSpacing = 1.15f;
                t.alignment = TextAnchor.UpperLeft;
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                UI.MainText = t;

                // --- RESIZE GRIP ---
                GameObject grip = new GameObject("ResizeGrip");
                grip.transform.SetParent(bg.transform, false);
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

                // Wire collapse to hide scroll view, scrollbar, and resize grip cleanly.
                ch.ContentObj = scrollObj;
                ch.ExtraHideObj = scrollbarObj;
                ch.ExtraHideObj2 = grip;

                WindowDragger drag = header.AddComponent<WindowDragger>();
                drag.TargetRect = panelRT;

                UIRaycastUtil.Optimize(UI_OBJ);

                t.text = "Waiting for game data...";
                UI_OBJ.SetActive(_showUI);
                ModLog.WriteLine(TRTrackerPlugin.LogPath, "UI created (font=" + (monoFont != null ? monoFont.name : "null") + ")");
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(TRTrackerPlugin.LogPath, "CreateUI", "CreateUI CRASH: " + ex, 30f);
            }
        }
    }

    public class UIHandler : MonoBehaviour
    {
        public Text MainText;
        public GameObject ContentObj;

        private readonly StringBuilder _sb = new StringBuilder(512);
        private string _lastText;

        private static void AppendMoneySigned(StringBuilder sb, long copperTotal)
        {
            sb.Append(copperTotal >= 0 ? '+' : '-');
            long abs = copperTotal >= 0 ? copperTotal : -copperTotal;
            sb.Append(abs / 10000).Append("g ")
              .Append((abs % 10000) / 100).Append("s ")
              .Append(abs % 100).Append('c');
        }

        private static void AppendSignedLong(StringBuilder sb, long val)
        {
            if (val >= 0) sb.Append('+');
            sb.Append(val);
        }

        public void UpdateDisplay(
            int hour, int minute, string seasonName, int year, string dayShort, int dayNum,
            bool open, long g, long s, long c,
            int rawXP, int level, int maxXP, int occ,
            string heatColor, string heatName,
            string dirtColor, string dirtName,
            bool hasZone, int comfortVal, string comfortColor, string zoneLabel,
            int totalServed)
        {
            if (MainText == null) return;

            long totalCopper = (g * 10000L) + (s * 100L) + c;
            TrackerManager.Stats.Update(totalCopper, rawXP, level, maxXP, open, occ, totalServed);

            int hour12 = hour <= 12 ? hour : hour - 12;
            if (hour12 == 0) hour12 = 12;

            _sb.Length = 0;
            _sb.Append("<size=16><b>TIME:   ").Append(hour12).Append(':');
            if (minute < 10) _sb.Append('0');
            _sb.Append(minute).Append(hour < 12 ? " AM" : " PM").Append("</b></size>");
            if (TrackerManager.TimeCtrl != null && TrackerManager.TimeCtrl.IsFrozen)
            {
                _sb.Append(" <color=#00ffff>[PAUSED]</color>");
            }
            _sb.Append('\n');

            _sb.Append("DATE:   ").Append(seasonName).Append(", ").Append(year)
               .Append(" (").Append(dayShort).Append(", Day ").Append(dayNum).Append(")\n");

            _sb.Append("STATUS: ").Append(open ? "<color=#00ff00>OPEN</color>" : "<color=#ff4444>CLOSED</color>")
               .Append("   TEMP: <color=").Append(heatColor).Append('>').Append(heatName).Append("</color>\n");

            _sb.Append("COMFORT:");
            if (hasZone)
            {
                _sb.Append("<color=").Append(comfortColor).Append("> ")
                   .Append(comfortVal).Append(" <size=10>(").Append(zoneLabel).Append(")</size></color>\n");
            }
            else
            {
                _sb.Append(' ').Append(zoneLabel).Append('\n');
            }

            _sb.Append("DIRT:   <color=").Append(dirtColor).Append('>').Append(dirtName).Append("</color>\n");
            _sb.Append("------------------------------\n");

            _sb.Append("<size=16><color=#ffd700>WEALTH: ").Append(g).Append("g ").Append(s).Append("s ").Append(c).Append("c</color></size>\n");

            _sb.Append("PROFIT: ");
            AppendMoneySigned(_sb, TrackerManager.Stats.SessionProfit);
            _sb.Append(" (").Append(TrackerManager.Stats.RateMin.ToString("F1")).Append("/m)\n");

            _sb.Append("PREV.P: ");
            AppendMoneySigned(_sb, TrackerManager.Stats.LastSessionProfit);
            _sb.Append('\n');

            _sb.Append("------------------------------\n");
            if (maxXP > 0)
            {
                _sb.Append("XP:     ").Append(rawXP).Append('/').Append(maxXP).Append(" (Lvl ").Append(level).Append(")\n");
            }
            else
            {
                _sb.Append("XP:     ").Append(TrackerManager.Stats.SessionXD_Display).Append(" (Lvl ").Append(level).Append(")\n");
            }

            _sb.Append("GAIN:   ");
            AppendSignedLong(_sb, TrackerManager.Stats.SessionXD);
            _sb.Append('\n');

            _sb.Append("PREV.X: ");
            AppendSignedLong(_sb, TrackerManager.Stats.LastSessionXD);
            _sb.Append('\n');

            _sb.Append("------------------------------\n");
            _sb.Append("CUST:   ").Append(occ).Append(" (Served: ").Append(TrackerManager.Stats.SessionCustomers).Append(')');

            UITextUtil.SetTextIfChanged(MainText, _sb, ref _lastText);
        }
    }

    public class StatsHandler
    {
        public long SessionStart = -1;
        public long WorkingSessionStart = -1;
        public long LastSessionProfit = 0;
        public long SessionProfit = 0;

        public long LifetimeXP = 0;
        public long SessionXD = 0;
        public long LastSessionXD = 0;
        public long SessionStartLifetimeXP = -1;
        public long WorkingStartLifetimeXP = -1;
        public long SessionXD_Display = 0;

        private int _lastLevel = -1;
        private int _lastRawXP = -1;
        private int _lastMaxXP = 0;

        public int SessionCustomers = 0;
        public int WorkingStartCustomersTotal = 0;

        public float RateMin = 0f;
        private bool _wasOpen = false;
        private readonly Queue<KeyValuePair<float, long>> _history = new Queue<KeyValuePair<float, long>>(36);

        public void Update(long currentTotal, int rawXP, int level, int maxXP, bool isOpen, int customersActive, int totalServed)
        {
            if (_lastLevel == -1)
            {
                _lastLevel = level;
                _lastRawXP = rawXP;
                _lastMaxXP = maxXP;
            }
            if (SessionStart == -1)
            {
                SessionStart = currentTotal;
                SessionStartLifetimeXP = 0;
            }

            long deltaFrame = 0;
            if (level > _lastLevel)
            {
                // Preserve XP earned up to the level boundary when leveling up.
                long toLevelCap = (_lastMaxXP > _lastRawXP) ? (_lastMaxXP - _lastRawXP) : 0;
                deltaFrame = toLevelCap + rawXP;
            }
            else if (level == _lastLevel)
            {
                deltaFrame = rawXP - _lastRawXP;
            }

            _lastLevel = level;
            _lastRawXP = rawXP;
            if (maxXP > 0) _lastMaxXP = maxXP;

            LifetimeXP += deltaFrame;
            SessionXD_Display = LifetimeXP - SessionStartLifetimeXP;

            if (isOpen && !_wasOpen)
            {
                WorkingSessionStart = currentTotal;
                WorkingStartLifetimeXP = LifetimeXP;
                WorkingStartCustomersTotal = totalServed;
                _history.Clear();
                RateMin = 0f;
            }
            if (!isOpen && _wasOpen)
            {
                LastSessionProfit = currentTotal - WorkingSessionStart;
                LastSessionXD = LifetimeXP - WorkingStartLifetimeXP;
                SessionCustomers = totalServed - WorkingStartCustomersTotal;
                if (SessionCustomers < 0) SessionCustomers = 0;
            }

            _wasOpen = isOpen;

            if (isOpen)
            {
                SessionProfit = currentTotal - WorkingSessionStart;
                SessionXD = LifetimeXP - WorkingStartLifetimeXP;
                SessionCustomers = totalServed - WorkingStartCustomersTotal;
                if (SessionCustomers < 0) SessionCustomers = 0;

                float now = Time.unscaledTime;
                _history.Enqueue(new KeyValuePair<float, long>(now, currentTotal));
                while (_history.Count > 0 && (now - _history.Peek().Key) > 60f) _history.Dequeue();

                if (_history.Count > 1)
                {
                    KeyValuePair<float, long> oldest = _history.Peek();
                    float dt = now - oldest.Key;
                    long dc = currentTotal - oldest.Value;
                    if (dt > 1f) RateMin = ((dc / dt) * 60f) / 10000f;
                }
            }
            else
            {
                SessionProfit = 0;
                SessionXD = 0;
                SessionCustomers = 0;
                RateMin = 0f;
            }
        }
    }

    public class TimeHandler
    {
        public bool IsFrozen = false;
        private float _savedMultiplier = 1f;

        public void ToggleFreeze()
        {
            try
            {
                float cur = WorldTime.multiplier;
                if (cur > 0.01f)
                {
                    _savedMultiplier = cur;
                    WorldTime.SetTimeMultiplier(0f);
                    IsFrozen = true;
                }
                else
                {
                    WorldTime.SetTimeMultiplier(_savedMultiplier > 0.01f ? _savedMultiplier : 1f);
                    IsFrozen = false;
                }
            }
            catch { }
        }
    }

    public static class TRTrackerPatch
    {
        private static bool _membersResolved;
        private static Func<GameDate> _getGameDate;
        private static FieldInfo _gameDateField;
        private static PropertyInfo _gameDateProp;

        private static FieldInfo _openField;
        private static Func<TavernManager, HeatLevel> _getHeatLevel;
        private static PropertyInfo _heatProp;
        private static Func<TavernManager, DirtLevel> _getDirtLevel;
        private static PropertyInfo _dirtProp;

        private static TavernManager _cachedTavern;
        private static TavernServiceManager _cachedService;
        private static TavernZonesManager _cachedZones;

        private static readonly Dictionary<int, string> _seasonNames = new Dictionary<int, string>();
        private static readonly Dictionary<int, string> _dayShortNames = new Dictionary<int, string>();
        private static readonly Dictionary<int, string> _heatNames = new Dictionary<int, string>();
        private static readonly Dictionary<int, string> _heatColors = new Dictionary<int, string>();
        private static readonly Dictionary<int, string> _dirtNames = new Dictionary<int, string>();
        private static readonly Dictionary<int, string> _dirtColors = new Dictionary<int, string>();
        private static readonly Dictionary<int, string> _zoneNames = new Dictionary<int, string>();

        public static void ClearSceneCache()
        {
            _cachedTavern = null;
            _cachedService = null;
            _cachedZones = null;
        }

        private static void EnsureMembersResolved()
        {
            if (_membersResolved) return;
            _membersResolved = true;

            // Resolve WorldTime's static GameDate getter once and bind a typed delegate for zero boxing.
            _gameDateProp = FastReflection.FindStaticPropertyOfType(typeof(WorldTime), typeof(GameDate));
            if (_gameDateProp != null)
            {
                try
                {
                    MethodInfo getter = _gameDateProp.GetGetMethod(true);
                    if (getter != null)
                    {
                        _getGameDate = (Func<GameDate>)Delegate.CreateDelegate(typeof(Func<GameDate>), getter);
                    }
                }
                catch { }
            }
            if (_getGameDate == null)
            {
                _gameDateField = FastReflection.FindStaticFieldOfType(typeof(WorldTime), typeof(GameDate));
            }

            _openField = typeof(TavernManager).GetField("_open", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            _heatProp = FastReflection.FindInstancePropertyOfType(typeof(TavernManager), typeof(HeatLevel));
            if (_heatProp != null)
            {
                try
                {
                    MethodInfo getter = _heatProp.GetGetMethod(true);
                    if (getter != null)
                    {
                        _getHeatLevel = (Func<TavernManager, HeatLevel>)Delegate.CreateDelegate(typeof(Func<TavernManager, HeatLevel>), getter);
                    }
                }
                catch { }
            }

            _dirtProp = FastReflection.FindInstancePropertyOfType(typeof(TavernManager), typeof(DirtLevel));
            if (_dirtProp != null)
            {
                try
                {
                    MethodInfo getter = _dirtProp.GetGetMethod(true);
                    if (getter != null)
                    {
                        _getDirtLevel = (Func<TavernManager, DirtLevel>)Delegate.CreateDelegate(typeof(Func<TavernManager, DirtLevel>), getter);
                    }
                }
                catch { }
            }
        }

        private static bool TryGetGameDate(out GameDate date)
        {
            if (_getGameDate != null)
            {
                try { date = _getGameDate(); return true; } catch { }
            }
            if (_gameDateProp != null)
            {
                try { date = (GameDate)_gameDateProp.GetValue(null, null); return true; } catch { }
            }
            if (_gameDateField != null)
            {
                try { date = (GameDate)_gameDateField.GetValue(null); return true; } catch { }
            }
            date = default(GameDate);
            return false;
        }

        private static string GetSeasonName(Season s)
        {
            int key = (int)s;
            string name;
            if (!_seasonNames.TryGetValue(key, out name))
            {
                name = s.ToString();
                _seasonNames[key] = name;
            }
            return name;
        }

        private static string GetDayShortName(Day d)
        {
            int key = (int)d;
            string name;
            if (!_dayShortNames.TryGetValue(key, out name))
            {
                name = d.ToString();
                if (name.Length > 3) name = name.Substring(0, 3);
                _dayShortNames[key] = name;
            }
            return name;
        }

        private static void GetHeatDisplay(HeatLevel heat, out string name, out string color)
        {
            int key = (int)heat;
            if (!_heatNames.TryGetValue(key, out name))
            {
                name = heat.ToString();
                color = "white";
                if (name.IndexOf("Perfect", StringComparison.Ordinal) >= 0) color = "green";
                else if (name.IndexOf("Cold", StringComparison.Ordinal) >= 0 || name.IndexOf("Freezing", StringComparison.Ordinal) >= 0) color = "blue";
                else if (name.IndexOf("Hot", StringComparison.Ordinal) >= 0 || name.IndexOf("Warm", StringComparison.Ordinal) >= 0) color = "red";
                _heatNames[key] = name;
                _heatColors[key] = color;
            }
            else
            {
                color = _heatColors[key];
            }
        }

        private static void GetDirtDisplay(DirtLevel dirt, out string name, out string color)
        {
            int key = (int)dirt;
            if (!_dirtNames.TryGetValue(key, out name))
            {
                name = dirt.ToString();
                color = "white";
                if (name.IndexOf("Perfect", StringComparison.Ordinal) >= 0 || name.IndexOf("Clean", StringComparison.Ordinal) >= 0) color = "green";
                else if (name.IndexOf("Dirty", StringComparison.Ordinal) >= 0 || name.IndexOf("Filthy", StringComparison.Ordinal) >= 0 || name.IndexOf("Messy", StringComparison.Ordinal) >= 0 || name.IndexOf("Disgusting", StringComparison.Ordinal) >= 0) color = "red";
                _dirtNames[key] = name;
                _dirtColors[key] = color;
            }
            else
            {
                color = _dirtColors[key];
            }
        }

        private static string GetZoneLabel(ZoneType zt)
        {
            int key = (int)zt;
            string label;
            if (!_zoneNames.TryGetValue(key, out label))
            {
                string raw = zt.ToString();
                if (raw == "DiningRoom") label = "Dining";
                else if (raw == "CraftingRoom") label = "Crafting";
                else if (raw == "RentedRoom") label = "Room";
                else if (raw == "WithoutZone") label = "None";
                else label = raw;
                _zoneNames[key] = label;
            }
            return label;
        }

        private static TavernManager GetTavernManager()
        {
            if (_cachedTavern != null) return _cachedTavern;
            _cachedTavern = FastReflection.GetStaticFieldSingleton<TavernManager>();
            return _cachedTavern;
        }

        private static TavernServiceManager GetServiceManager()
        {
            if (_cachedService != null) return _cachedService;
            _cachedService = FastReflection.GetStaticFieldSingleton<TavernServiceManager>();
            return _cachedService;
        }

        private static TavernZonesManager GetZonesManager()
        {
            if (_cachedZones != null) return _cachedZones;
            _cachedZones = FastReflection.GetStaticFieldSingleton<TavernZonesManager>();
            return _cachedZones;
        }

        public static void Refresh()
        {
            if (TrackerManager.UI == null || TrackerManager.UI.MainText == null || !TrackerManager.UI.MainText.gameObject.activeInHierarchy) return;

            EnsureMembersResolved();

            TavernManager tm = GetTavernManager();
            if (tm == null) return;

            bool isOpen = false;
            if (_openField != null)
            {
                try { isOpen = (bool)_openField.GetValue(tm); } catch { }
            }

            Gather(tm, isOpen);
        }

        private static void Gather(TavernManager tm, bool isOpen)
        {
            try
            {
                GameDate date;
                if (!TryGetGameDate(out date)) return;

                string seasonName = GetSeasonName(date.season);
                string dayShort = GetDayShortName(date.day);
                int dayNum = (date.week * 7) + (int)date.day + 1;

                // Direct Money API — zero reflection, zero boxing.
                if (Money.GetInstance() == null) return;
                long g = Money.GetGold();
                long s = Money.GetSilver();
                long c = Money.GetCopper();

                // Direct TavernReputation API — zero reflection, zero field scanning.
                int rawXP = TavernReputation.GetReputationExp();
                int level = TavernReputation.GetMilestone();
                int maxXP = TavernReputation.GetReputationExpMax();

                int occ = tm.customers != null ? tm.customers.Count : 0;

                int totalServed = 0;
                TavernServiceManager tsMgr = GetServiceManager();
                if (tsMgr != null)
                {
                    try
                    {
                        List<TavernServiceManager.TavernStats> statsList = tsMgr.GetAllTavernStats();
                        if (statsList != null && statsList.Count > 0)
                        {
                            totalServed = statsList[statsList.Count - 1].customersCount;
                        }
                    }
                    catch { }
                }

                string heatName = "Unknown";
                string heatColor = "white";
                if (_getHeatLevel != null)
                {
                    GetHeatDisplay(_getHeatLevel(tm), out heatName, out heatColor);
                }
                else if (_heatProp != null)
                {
                    GetHeatDisplay((HeatLevel)_heatProp.GetValue(tm, null), out heatName, out heatColor);
                }

                string dirtName = "Unknown";
                string dirtColor = "white";
                if (_getDirtLevel != null)
                {
                    GetDirtDisplay(_getDirtLevel(tm), out dirtName, out dirtColor);
                }
                else if (_dirtProp != null)
                {
                    GetDirtDisplay((DirtLevel)_dirtProp.GetValue(tm, null), out dirtName, out dirtColor);
                }

                bool hasZone = false;
                int comfortVal = 0;
                string comfortColor = "white";
                string zoneLabel = "N/A";
                try
                {
                    PlayerController player = PlayerController.GetPlayer(1);
                    if (player == null)
                    {
                        for (int i = 2; i <= 4; i++)
                        {
                            player = PlayerController.GetPlayer(i);
                            if (player != null) break;
                        }
                    }

                    if (player == null)
                    {
                        zoneLabel = "NoPlayer";
                    }
                    else
                    {
                        TavernZonesManager zoneMgr = GetZonesManager();
                        if (zoneMgr == null)
                        {
                            zoneLabel = "NoMgr";
                        }
                        else
                        {
                            TavernZone zone = zoneMgr.GetTavernZone(player.zoneIndex);
                            if (zone == null)
                            {
                                zoneLabel = "Outside";
                            }
                            else
                            {
                                hasZone = true;
                                comfortVal = zone.comfort;
                                if (comfortVal > 100) comfortColor = "green";
                                else if (comfortVal < 0) comfortColor = "red";
                                zoneLabel = GetZoneLabel(zone.zoneType);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    ModLog.WriteErrorThrottled(TRTrackerPlugin.LogPath, "comfort", "COMFORT CRASH: " + ex.Message, 30f);
                    zoneLabel = "Err";
                }

                TrackerManager.UI.UpdateDisplay(
                    date.hour, date.min, seasonName, date.year, dayShort, dayNum,
                    isOpen, g, s, c,
                    rawXP, level, maxXP, occ,
                    heatColor, heatName,
                    dirtColor, dirtName,
                    hasZone, comfortVal, comfortColor, zoneLabel,
                    totalServed);
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(TRTrackerPlugin.LogPath, "gather", "Gather Err: " + ex.Message, 30f);
            }
        }
    }
}
