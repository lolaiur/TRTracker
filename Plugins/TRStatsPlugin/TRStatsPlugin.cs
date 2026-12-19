using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using TRShared;

namespace TRStats
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    [BepInProcess("TravellersRest.exe")]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance;
        public static string LogPath;

        public static ConfigEntry<float> PlayerSpeedMultiplier;
        public static ConfigEntry<int> ExtraCustomerCapacity;
        public static ConfigEntry<float> PriceModifier;
        public static ConfigEntry<KeyCode> ToggleUIKey;

        public static ConfigEntry<bool> InfiniteCoal;
        public static ConfigEntry<bool> InfiniteMagicFuel;
        public static ConfigEntry<bool> InfiniteWater;
        public static ConfigEntry<bool> SkipMinePiecePoolPrewarm;
        public static ConfigEntry<int> ServeSpeedSeconds;
        public static ConfigEntry<float> CustomerSpeedMultiplier;

        private static StatsManager _managerRef;

        void Awake()
        {
            Instance = this;

            LogPath = Path.Combine(Path.Combine(Paths.GameRootPath, "ModLogs"), "trstats_debug.txt");
            ModLog.Init(LogPath, "TRStats " + PluginInfo.PLUGIN_VERSION);
            Logger.LogInfo("TRStats " + PluginInfo.PLUGIN_VERSION);

            PlayerSpeedMultiplier = Config.Bind("Player", "SpeedMultiplier", 1.0f,
                new ConfigDescription("Player movement speed multiplier", new AcceptableValueRange<float>(0.5f, 5.0f)));

            ExtraCustomerCapacity = Config.Bind("Tavern", "ExtraCustomerCapacity", 0,
                new ConfigDescription("Extra customer capacity bonus", new AcceptableValueRange<int>(-50, 100)));

            PriceModifier = Config.Bind("Tavern", "PriceModifier", 0f,
                new ConfigDescription("Price modifier percentage", new AcceptableValueRange<float>(-50f, 100f)));

            ToggleUIKey = Config.Bind("UI", "ToggleKey", KeyCode.F4,
                "Key to toggle the stats UI");

            InfiniteCoal = Config.Bind("Cheats", "InfiniteCoal", false,
                "When enabled, coal and other regular fuel is never consumed (arcane machines follow InfiniteMagicFuel)");

            InfiniteMagicFuel = Config.Bind("Cheats", "InfiniteMagicFuel", false,
                "When enabled, magic fuel is never consumed by arcane crafters or the Arcane Book Stand");

            InfiniteWater = Config.Bind("Cheats", "InfiniteWater", false,
                "When enabled, water buckets are never emptied");

            SkipMinePiecePoolPrewarm = Config.Bind("Compatibility", "SkipMinePiecePoolPrewarm", true,
                "Skips the updated game's mine-piece pool prewarm that can hard-crash while loading saves");

            ServeSpeedSeconds = Config.Bind("Bar", "ServeSpeedSeconds", 2,
                new ConfigDescription("Barworker seconds per serve (1=fast, 25=slow). Applied to all barworkers.",
                    new AcceptableValueRange<int>(1, 25)));

            CustomerSpeedMultiplier = Config.Bind("Customers", "SpeedMultiplier", 1.0f,
                new ConfigDescription("Customer eat speed multiplier (lower = faster turnover, 0.1x to 3x).",
                    new AcceptableValueRange<float>(0.1f, 3.0f)));

            Patches.InitializeConfig(Config);

            // Cheats do not persist across launches: every launch starts at true vanilla.
            PlayerSpeedMultiplier.Value = 1.0f;
            ExtraCustomerCapacity.Value = 0;
            PriceModifier.Value = 0f;
            InfiniteCoal.Value = false;
            InfiniteMagicFuel.Value = false;
            InfiniteWater.Value = false;
            ServeSpeedSeconds.Value = 2;
            CustomerSpeedMultiplier.Value = 1.0f;
            Patches.EmployeeWorkAvoidanceMultiplier.Value = 1.0f;
            Patches.SyncCachedConfig();

            EnsureManager();

            // Do NOT unsubscribe in OnDestroy: with BepInEx HideManagerGameObject=false,
            // Unity destroys the bootstrap manager GO on the first scene transition.
            SceneManager.sceneLoaded += OnSceneLoaded;

            try
            {
                new Harmony(PluginInfo.PLUGIN_GUID).PatchAll();
            }
            catch (Exception ex)
            {
                ModLog.WriteLine(LogPath, "Harmony error: " + ex.Message);
            }
            Patches.LogPatchDiagnostics();
        }

        private static void EnsureManager()
        {
            if (_managerRef != null) return;
            _managerRef = FindObjectOfType<StatsManager>();
            if (_managerRef != null) return;

            GameObject go = new GameObject("TRStats_Manager");
            DontDestroyOnLoad(go);
            _managerRef = go.AddComponent<StatsManager>();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try
            {
                Patches.ClearSceneCaches();
                StatsManager.OnSceneChanged();
                if (_managerRef == null)
                {
                    EnsureManager();
                }
                else
                {
                    _managerRef.ForceRecreate();
                }
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(LogPath, "sceneLoad", "SceneLoad Err: " + ex.Message, 10f);
            }
        }
    }

    public class StatsManager : MonoBehaviour
    {
        private struct EmployeeVanillaAvoid
        {
            public float MinTime;
            public float MaxTime;
            public float RateMin;
            public float RateMax;
        }

        private GameObject _uiObj;
        private RectTransform _panelRT;
        private GameObject _contentObj;
        private bool _showUI = true;
        private const float ExpandedHeight = 560f;
        private const float CollapsedHeight = 34f;

        private Text _speedText;
        private Slider _speedSlider;
        private Text _capacityText;
        private Slider _capacitySlider;
        private Text _priceText;
        private Slider _priceSlider;
        private Text _workAvoidText;
        private Slider _workAvoidSlider;
        private Text _serveSpeedText;
        private Slider _serveSpeedSlider;
        private Text _custSpeedText;
        private Slider _custSpeedSlider;
        private Toggle _infiniteCoalToggle;
        private Toggle _infiniteWaterToggle;
        private Toggle _infiniteMagicFuelToggle;
        private InputField _spawnQtyInput;
        private Text _spawnStatusText;
        private Text _actionStatusText;
        private Text _infoText;

        private Coroutine _loopCoroutine;
        private const float InfoUpdateInterval = 2f;
        private readonly StringBuilder _infoSb = new StringBuilder(128);
        private string _lastInfoText;

        // Tracked via Harmony hooks (zero periodic FindObjectsOfType scans!).
        private static bool _serveSpeedEngaged;
        private static float _appliedCustomerSpeed = 1.0f;
        private static readonly HashSet<Barworker> _liveBarworkers = new HashSet<Barworker>();
        private static readonly Dictionary<Barworker, float> _originalServeTaking = new Dictionary<Barworker, float>();
        private static readonly Dictionary<Barworker, float> _originalServeAfter = new Dictionary<Barworker, float>();

        private static readonly HashSet<Employee> _liveEmployees = new HashSet<Employee>();
        private static readonly Dictionary<Employee, EmployeeVanillaAvoid> _originalEmployeeAvoid = new Dictionary<Employee, EmployeeVanillaAvoid>();
        private static readonly List<Barworker> _deadBarworkers = new List<Barworker>(4);
        private static readonly List<Employee> _deadEmployees = new List<Employee>(8);

        // Cached reflection members for crop & animal actions (resolved once, never inside loops).
        private static PropertyInfo _cropSetterCropProp;
        private static bool _cropSetterPropResolved;
        private static readonly FieldInfo GrowableStateField =
            typeof(Growable).GetField("_currentGrowState", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo FeederLevelField =
            typeof(AnimalFeeder).GetField("_level", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo ItemIdField =
            typeof(Item).GetField("id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        private const int MaxSpawnQuantity = 999;
        private const int DefaultSpawnQuantity = 10;
        private static Fuel _magicFuel;
        private static readonly Dictionary<Type, MethodInfo> _itemInstanceFactories = new Dictionary<Type, MethodInfo>();

        public static void OnSceneChanged()
        {
            PruneDeadBarworkers();
            PruneDeadEmployees();
        }

        public static void RegisterBarworker(Barworker bw)
        {
            if (bw == null) return;
            _liveBarworkers.Add(bw);
            CaptureVanillaServe(bw);
            if (_serveSpeedEngaged)
            {
                ApplyServeToOne(bw, (float)Plugin.ServeSpeedSeconds.Value);
            }
        }

        public static void UnregisterBarworker(Barworker bw)
        {
            if (bw == null) return;
            _liveBarworkers.Remove(bw);
            _originalServeTaking.Remove(bw);
            _originalServeAfter.Remove(bw);
        }

        public static void RegisterEmployee(Employee emp)
        {
            if (emp == null) return;
            _liveEmployees.Add(emp);
            CaptureVanillaEmployee(emp);
            float mult = Patches.WorkAvoidanceValue;
            if (Mathf.Abs(mult - 1.0f) > 0.01f)
            {
                ApplyWorkAvoidToOne(emp, mult);
            }
        }

        public static void UnregisterEmployee(Employee emp)
        {
            if (emp == null) return;
            _liveEmployees.Remove(emp);
            _originalEmployeeAvoid.Remove(emp);
        }

        private static void CaptureVanillaServe(Barworker bw)
        {
            if (bw == null || _originalServeTaking.ContainsKey(bw)) return;
            _originalServeTaking[bw] = bw.timeTakingDrink;
            _originalServeAfter[bw] = bw.timeAfterServe;
        }

        private static void ApplyServeToOne(Barworker bw, float seconds)
        {
            if (bw == null) return;
            try
            {
                CaptureVanillaServe(bw);
                bw.timeTakingDrink = seconds;
                bw.timeAfterServe = seconds * 0.25f;
            }
            catch { }
        }

        private static void CaptureVanillaEmployee(Employee emp)
        {
            if (emp == null || _originalEmployeeAvoid.ContainsKey(emp)) return;
            EmployeeVanillaAvoid vanilla;
            vanilla.MinTime = emp.avoidWorkMinTime;
            vanilla.MaxTime = emp.avoidWorkMaxTime;
            vanilla.RateMin = emp.avoidWorkRateMin;
            vanilla.RateMax = emp.avoidWorkRateMax;
            _originalEmployeeAvoid[emp] = vanilla;
        }

        private static void ApplyWorkAvoidToOne(Employee emp, float mult)
        {
            if (emp == null) return;
            try
            {
                CaptureVanillaEmployee(emp);
                EmployeeVanillaAvoid v = _originalEmployeeAvoid[emp];
                emp.avoidWorkMinTime = v.MinTime * mult;
                emp.avoidWorkMaxTime = v.MaxTime * mult;
                emp.avoidWorkRateMin = v.RateMin * mult;
                emp.avoidWorkRateMax = v.RateMax * mult;
            }
            catch { }
        }

        private static void PruneDeadBarworkers()
        {
            _deadBarworkers.Clear();
            foreach (Barworker bw in _liveBarworkers)
            {
                if (bw == null) _deadBarworkers.Add(bw);
            }
            for (int i = 0; i < _deadBarworkers.Count; i++)
            {
                Barworker dead = _deadBarworkers[i];
                _liveBarworkers.Remove(dead);
                _originalServeTaking.Remove(dead);
                _originalServeAfter.Remove(dead);
            }
        }

        private static void PruneDeadEmployees()
        {
            _deadEmployees.Clear();
            foreach (Employee emp in _liveEmployees)
            {
                if (emp == null) _deadEmployees.Add(emp);
            }
            for (int i = 0; i < _deadEmployees.Count; i++)
            {
                Employee dead = _deadEmployees[i];
                _liveEmployees.Remove(dead);
                _originalEmployeeAvoid.Remove(dead);
            }
        }

        private static bool _bannerShown;

        void Start()
        {
            try
            {
                if (!_bannerShown)
                {
                    _bannerShown = true;
                    LoadStatusBanner banner = new GameObject("TRStats_LoadMsg").AddComponent<LoadStatusBanner>();
                    banner.ModName = "TRStats";
                    banner.SlotIndex = 3;
                    DontDestroyOnLoad(banner.gameObject);
                }
                CreateUI();
                EnsureGameLoop();
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(Plugin.LogPath, "start", "Start error: " + ex.Message, 30f);
            }
        }

        void OnEnable() { EnsureGameLoop(); }

        void OnDisable()
        {
            if (_loopCoroutine != null)
            {
                StopCoroutine(_loopCoroutine);
                _loopCoroutine = null;
            }
        }

        public void ForceRecreate()
        {
            try
            {
                if (_uiObj == null) CreateUI();
                EnsureGameLoop();
            }
            catch { }
        }

        void EnsureGameLoop()
        {
            if (_loopCoroutine == null)
            {
                _loopCoroutine = StartCoroutine(GameLoop());
            }
        }

        void Update()
        {
            if (Input.GetKeyDown(Plugin.ToggleUIKey.Value))
            {
                _showUI = !_showUI;
                if (_uiObj != null)
                {
                    _uiObj.SetActive(_showUI);
                    if (_showUI) UpdateInfoText();
                }
            }
        }

        // Only refreshes the small status readout while the F4 panel is visible.
        // Customer speed, serve speed, and employee work avoidance are all event-driven via Harmony.
        IEnumerator GameLoop()
        {
            WaitForSecondsRealtime wait = new WaitForSecondsRealtime(InfoUpdateInterval);
            while (true)
            {
                if (_uiObj == null) CreateUI();
                if (_showUI && _uiObj != null && _uiObj.activeInHierarchy)
                {
                    UpdateInfoText();
                }
                yield return wait;
            }
        }

        void UpdateInfoText()
        {
            if (_infoText == null) return;
            try
            {
                _infoSb.Length = 0;
                PlayerController player = FindLocalPlayer();
                if (player != null)
                {
                    _infoSb.Append("Speed: ").Append(player.speed.ToString("F2")).Append("  ");
                }

                try
                {
                    ReputationInfo repInfo = ReputationDBAccessor.GetReputation(TavernReputation.GetMilestoneMaster());
                    if (repInfo != null)
                    {
                        int baseCap = repInfo.customersCapacity;
                        int extra = Patches.ExtraCustomerCapacityValue;
                        _infoSb.Append("Capacity: ").Append(baseCap);
                        if (extra != 0)
                        {
                            _infoSb.Append(" (").Append(extra > 0 ? "+" : "").Append(extra).Append(')');
                        }
                    }
                }
                catch { }

                UITextUtil.SetTextIfChanged(_infoText, _infoSb, ref _lastInfoText);
            }
            catch { }
        }

        private static PlayerController FindLocalPlayer()
        {
            for (int i = 1; i <= 4; i++)
            {
                try
                {
                    PlayerController p = PlayerController.GetPlayer(i);
                    if (p != null) return p;
                }
                catch { }
            }
            return null;
        }

        void CreateUI()
        {
            try
            {
                if (_uiObj != null) return;

                if (FindObjectOfType<EventSystem>() == null)
                {
                    GameObject es = new GameObject("TRStats_EventSystem");
                    es.AddComponent<EventSystem>();
                    es.AddComponent<StandaloneInputModule>();
                    DontDestroyOnLoad(es);
                }

                Font uiFont = UIFontUtil.GetUIFont();

                _uiObj = new GameObject("TRStatsCanvas");
                DontDestroyOnLoad(_uiObj);

                Canvas c = _uiObj.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 102;

                CanvasScaler cs = _uiObj.AddComponent<CanvasScaler>();
                cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                cs.referenceResolution = new Vector2(1920, 1080);

                _uiObj.AddComponent<GraphicRaycaster>();

                // Panel
                GameObject panel = new GameObject("TRStatsPanel");
                panel.transform.SetParent(_uiObj.transform, false);

                Image border = panel.AddComponent<Image>();
                border.color = new Color(0.5f, 0.3f, 0.1f);
                border.raycastTarget = false;

                _panelRT = panel.GetComponent<RectTransform>();
                _panelRT.anchorMin = new Vector2(1, 1);
                _panelRT.anchorMax = new Vector2(1, 1);
                _panelRT.pivot = new Vector2(1, 1);
                _panelRT.anchoredPosition = new Vector2(-20, -20);
                _panelRT.sizeDelta = new Vector2(380, ExpandedHeight);

                // Background
                GameObject bg = new GameObject("Background");
                bg.transform.SetParent(panel.transform, false);
                Image bgImg = bg.AddComponent<Image>();
                bgImg.color = new Color(0.1f, 0.08f, 0.05f, 0.96f);
                bgImg.raycastTarget = true;
                bg.AddComponent<WindowPointerFocus>();
                RectTransform bgRT = bg.GetComponent<RectTransform>();
                bgRT.anchorMin = Vector2.zero;
                bgRT.anchorMax = Vector2.one;
                bgRT.offsetMin = new Vector2(3, 3);
                bgRT.offsetMax = new Vector2(-3, -3);

                // Header
                GameObject header = new GameObject("Header");
                header.transform.SetParent(bg.transform, false);
                Image hImg = header.AddComponent<Image>();
                hImg.color = new Color(0.2f, 0.12f, 0.05f);
                RectTransform headerRT = header.GetComponent<RectTransform>();
                headerRT.anchorMin = new Vector2(0, 1);
                headerRT.anchorMax = new Vector2(1, 1);
                headerRT.pivot = new Vector2(0.5f, 1);
                headerRT.anchoredPosition = Vector2.zero;
                headerRT.sizeDelta = new Vector2(0, 30);

                GameObject hTitle = new GameObject("Title");
                hTitle.transform.SetParent(header.transform, false);
                Text ht = hTitle.AddComponent<Text>();
                if (uiFont != null) ht.font = uiFont;
                ht.text = "TR CHEATS " + PluginInfo.PLUGIN_VERSION + " (F4)";
                ht.alignment = TextAnchor.MiddleCenter;
                ht.color = new Color(1f, 0.8f, 0.4f);
                ht.fontSize = 14;
                ht.raycastTarget = false;
                RectTransform htRT = hTitle.GetComponent<RectTransform>();
                htRT.anchorMin = Vector2.zero;
                htRT.anchorMax = Vector2.one;
                htRT.sizeDelta = Vector2.zero;

                WindowDragger drag = header.AddComponent<WindowDragger>();
                drag.TargetRect = _panelRT;

                // Collapse Button
                GameObject collapseBtn = new GameObject("CollapseBtn");
                collapseBtn.transform.SetParent(header.transform, false);
                Image collapseBtnImg = collapseBtn.AddComponent<Image>();
                collapseBtnImg.color = new Color(0.18f, 0.28f, 0.18f, 1f);
                RectTransform collapseBtnRT = collapseBtn.GetComponent<RectTransform>();
                collapseBtnRT.anchorMin = new Vector2(1, 0.5f);
                collapseBtnRT.anchorMax = new Vector2(1, 0.5f);
                collapseBtnRT.pivot = new Vector2(1, 0.5f);
                collapseBtnRT.anchoredPosition = new Vector2(-5, 0);
                collapseBtnRT.sizeDelta = new Vector2(18, 18);

                Button collapseButton = collapseBtn.AddComponent<Button>();
                collapseButton.targetGraphic = collapseBtnImg;
                UIStyleUtil.ApplyButtonColors(collapseButton, collapseBtnImg.color);

                GameObject collapseLabelObj = new GameObject("Label");
                collapseLabelObj.transform.SetParent(collapseBtn.transform, false);
                Text collapseLabel = collapseLabelObj.AddComponent<Text>();
                if (uiFont != null) collapseLabel.font = uiFont;
                collapseLabel.text = "-";
                collapseLabel.alignment = TextAnchor.MiddleCenter;
                collapseLabel.color = Color.white;
                collapseLabel.fontStyle = FontStyle.Bold;
                collapseLabel.raycastTarget = false;
                RectTransform collapseLabelRT = collapseLabelObj.GetComponent<RectTransform>();
                collapseLabelRT.anchorMin = Vector2.zero;
                collapseLabelRT.anchorMax = Vector2.one;
                collapseLabelRT.offsetMin = Vector2.zero;
                collapseLabelRT.offsetMax = Vector2.zero;

                CollapseHandler ch = collapseBtn.AddComponent<CollapseHandler>();
                ch.PanelRect = _panelRT;
                ch.ExpandedHeight = ExpandedHeight;
                ch.CollapsedHeight = CollapsedHeight;
                ch.Label = collapseLabel;
                collapseButton.onClick.AddListener(ch.OnToggle);

                // --- SCROLL VIEW ---
                GameObject scrollObj = new GameObject("Scroll View");
                scrollObj.transform.SetParent(bg.transform, false);
                RectTransform scrollRT = scrollObj.AddComponent<RectTransform>();
                scrollRT.anchorMin = Vector2.zero;
                scrollRT.anchorMax = Vector2.one;
                scrollRT.offsetMin = new Vector2(4, 22);
                scrollRT.offsetMax = new Vector2(-20, -34);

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

                _contentObj = new GameObject("Content");
                _contentObj.transform.SetParent(viewport.transform, false);
                RectTransform contentRT = _contentObj.AddComponent<RectTransform>();
                contentRT.anchorMin = new Vector2(0, 1);
                contentRT.anchorMax = new Vector2(1, 1);
                contentRT.pivot = new Vector2(0, 1);
                contentRT.sizeDelta = Vector2.zero;
                sr.content = contentRT;

                ContentSizeFitter csf = _contentObj.AddComponent<ContentSizeFitter>();
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                VerticalLayoutGroup vlg = _contentObj.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(6, 6, 4, 8);
                vlg.spacing = 4;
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
                sbRT.anchoredPosition = new Vector2(-3, -34);
                sbRT.sizeDelta = new Vector2(14, -56);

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

                // === PLAYER SECTION ===
                CreateSectionHeader(_contentObj.transform, uiFont, "PLAYER");
                CreateSliderRow(_contentObj.transform, uiFont, "Speed Multiplier:", 0.5f, 5f, Plugin.PlayerSpeedMultiplier.Value,
                    Plugin.PlayerSpeedMultiplier.Value.ToString("F2") + "x", out _speedText, out _speedSlider);
                _speedSlider.onValueChanged.AddListener(delegate { OnSpeedChanged(); });

                // === TAVERN SECTION ===
                CreateSectionHeader(_contentObj.transform, uiFont, "TAVERN");
                CreateSliderRow(_contentObj.transform, uiFont, "Extra Capacity:", -50, 100, Plugin.ExtraCustomerCapacity.Value,
                    FormatSignedInt(Plugin.ExtraCustomerCapacity.Value), out _capacityText, out _capacitySlider);
                _capacitySlider.wholeNumbers = true;
                _capacitySlider.onValueChanged.AddListener(delegate { OnCapacityChanged(); });

                CreateSliderRow(_contentObj.transform, uiFont, "Price Modifier %:", -50, 100, Plugin.PriceModifier.Value,
                    FormatSignedPercent(Plugin.PriceModifier.Value), out _priceText, out _priceSlider);
                _priceSlider.onValueChanged.AddListener(delegate { OnPriceChanged(); });

                // === EMPLOYEES SECTION ===
                CreateSectionHeader(_contentObj.transform, uiFont, "EMPLOYEES");
                CreateSliderRow(_contentObj.transform, uiFont, "Work Avoidance:", 0.1f, 3f, Patches.EmployeeWorkAvoidanceMultiplier.Value,
                    Patches.EmployeeWorkAvoidanceMultiplier.Value.ToString("F1") + "x", out _workAvoidText, out _workAvoidSlider);
                _workAvoidSlider.onValueChanged.AddListener(delegate { OnWorkAvoidChanged(); });

                // === BAR SECTION ===
                CreateSectionHeader(_contentObj.transform, uiFont, "BAR");
                CreateSliderRow(_contentObj.transform, uiFont, "Serve Speed (s):", 1f, 25f, Plugin.ServeSpeedSeconds.Value,
                    Plugin.ServeSpeedSeconds.Value + "s", out _serveSpeedText, out _serveSpeedSlider);
                _serveSpeedSlider.wholeNumbers = true;
                _serveSpeedSlider.onValueChanged.AddListener(delegate { OnServeSpeedChanged(); });

                CreateSliderRow(_contentObj.transform, uiFont, "Customer Speed:", 0.1f, 3f, Plugin.CustomerSpeedMultiplier.Value,
                    Plugin.CustomerSpeedMultiplier.Value.ToString("F1") + "x", out _custSpeedText, out _custSpeedSlider);
                _custSpeedSlider.onValueChanged.AddListener(delegate { OnCustomerSpeedChanged(); });

                // === CHEATS SECTION ===
                CreateSectionHeader(_contentObj.transform, uiFont, "CHEATS");
                CreateToggleRow(_contentObj.transform, uiFont, "Infinite Coal/Fuel", Plugin.InfiniteCoal.Value, out _infiniteCoalToggle);
                _infiniteCoalToggle.onValueChanged.AddListener(delegate
                {
                    Plugin.InfiniteCoal.Value = _infiniteCoalToggle.isOn;
                    Patches.InfiniteCoalActive = _infiniteCoalToggle.isOn;
                });

                CreateToggleRow(_contentObj.transform, uiFont, "Infinite Water Bucket", Plugin.InfiniteWater.Value, out _infiniteWaterToggle);
                _infiniteWaterToggle.onValueChanged.AddListener(delegate
                {
                    Plugin.InfiniteWater.Value = _infiniteWaterToggle.isOn;
                    Patches.InfiniteWaterActive = _infiniteWaterToggle.isOn;
                });

                CreateToggleRow(_contentObj.transform, uiFont, "Infinite Magic Fuel", Plugin.InfiniteMagicFuel.Value, out _infiniteMagicFuelToggle);
                _infiniteMagicFuelToggle.onValueChanged.AddListener(delegate
                {
                    Plugin.InfiniteMagicFuel.Value = _infiniteMagicFuelToggle.isOn;
                    Patches.InfiniteMagicFuelActive = _infiniteMagicFuelToggle.isOn;
                });

                CreateSpawnRow(_contentObj.transform, uiFont, "Spawn Magic Fuel", out _spawnQtyInput, delegate { SpawnMagicFuel(); });
                CreateStatusLine(_contentObj.transform, uiFont, "Drops at your feet, up to " + MaxSpawnQuantity + " per click.", out _spawnStatusText);

                // === ACTION BUTTONS ===
                CreateSectionHeader(_contentObj.transform, uiFont, "ACTIONS");
                CreateButton(_contentObj.transform, uiFont, "Water All Crops", delegate { WaterAllCrops(); });
                CreateButton(_contentObj.transform, uiFont, "Insta-Grow All Crops", delegate { InstaGrowAllCrops(); });
                CreateButton(_contentObj.transform, uiFont, "Care for Animals", delegate { CareForAnimals(); });
                CreateButton(_contentObj.transform, uiFont, "Apply Speed", delegate { ApplyChanges(); });
                CreateButton(_contentObj.transform, uiFont, "Reset to Defaults", delegate { ResetToDefaults(); });

                CreateStatusLine(_contentObj.transform, uiFont, "", out _actionStatusText);

                // Info Text at bottom
                GameObject infoObj = new GameObject("InfoText");
                infoObj.transform.SetParent(_contentObj.transform, false);
                LayoutElement infoLayout = infoObj.AddComponent<LayoutElement>();
                infoLayout.minHeight = 24;
                _infoText = infoObj.AddComponent<Text>();
                if (uiFont != null) _infoText.font = uiFont;
                _infoText.text = "Loading...";
                _infoText.color = new Color(0.65f, 0.65f, 0.65f);
                _infoText.fontSize = 11;
                _infoText.alignment = TextAnchor.UpperLeft;
                _infoText.horizontalOverflow = HorizontalWrapMode.Wrap;
                _infoText.verticalOverflow = VerticalWrapMode.Overflow;
                ContentSizeFitter infoFitter = infoObj.AddComponent<ContentSizeFitter>();
                infoFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                // Resize Grip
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
                rh.PanelRect = _panelRT;

                ch.ContentObj = scrollObj;
                ch.ExtraHideObj = scrollbarObj;
                ch.ExtraHideObj2 = grip;

                UIRaycastUtil.Optimize(_uiObj);
                _uiObj.SetActive(_showUI);
                ModLog.WriteLine(Plugin.LogPath, "UI created (font=" + (uiFont != null ? uiFont.name : "null") + ")");
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(Plugin.LogPath, "CreateUI", "CreateUI Error: " + ex, 30f);
            }
        }

        private static string FormatSignedInt(int val)
        {
            return (val >= 0 ? "+" : "") + val.ToString();
        }

        private static string FormatSignedPercent(float val)
        {
            return (val >= 0f ? "+" : "") + val.ToString("F0") + "%";
        }

        private static void CreateSectionHeader(Transform parent, Font font, string text)
        {
            GameObject headerObj = new GameObject(text + "_Header");
            headerObj.transform.SetParent(parent, false);
            LayoutElement le = headerObj.AddComponent<LayoutElement>();
            le.minHeight = 20;

            Text headerText = headerObj.AddComponent<Text>();
            if (font != null) headerText.font = font;
            headerText.text = "=== " + text + " ===";
            headerText.color = new Color(1f, 0.8f, 0.4f);
            headerText.fontSize = 12;
            headerText.fontStyle = FontStyle.Bold;
            headerText.alignment = TextAnchor.MiddleCenter;
        }

        private static void CreateSliderRow(Transform parent, Font font, string label, float min, float max, float defaultVal, string formattedDefault, out Text valueText, out Slider slider)
        {
            GameObject rowObj = new GameObject(label + "_Row");
            rowObj.transform.SetParent(parent, false);
            LayoutElement leRow = rowObj.AddComponent<LayoutElement>();
            leRow.minHeight = 42;

            GameObject labelObj = new GameObject("Label");
            labelObj.transform.SetParent(rowObj.transform, false);
            Text labelText = labelObj.AddComponent<Text>();
            if (font != null) labelText.font = font;
            labelText.text = label;
            labelText.color = new Color(0.9f, 0.85f, 0.7f);
            labelText.fontSize = 12;
            labelText.alignment = TextAnchor.MiddleLeft;
            RectTransform labelRT = labelObj.GetComponent<RectTransform>();
            labelRT.anchorMin = new Vector2(0, 1);
            labelRT.anchorMax = new Vector2(0, 1);
            labelRT.pivot = new Vector2(0, 1);
            labelRT.anchoredPosition = new Vector2(4, -2);
            labelRT.sizeDelta = new Vector2(180, 18);

            GameObject valObj = new GameObject("Value");
            valObj.transform.SetParent(rowObj.transform, false);
            valueText = valObj.AddComponent<Text>();
            if (font != null) valueText.font = font;
            valueText.text = formattedDefault;
            valueText.color = new Color(0.4f, 1f, 0.4f);
            valueText.fontSize = 12;
            valueText.alignment = TextAnchor.MiddleRight;
            RectTransform valRT = valObj.GetComponent<RectTransform>();
            valRT.anchorMin = new Vector2(1, 1);
            valRT.anchorMax = new Vector2(1, 1);
            valRT.pivot = new Vector2(1, 1);
            valRT.anchoredPosition = new Vector2(-4, -2);
            valRT.sizeDelta = new Vector2(70, 18);

            GameObject sliderObj = new GameObject("Slider");
            sliderObj.transform.SetParent(rowObj.transform, false);
            slider = sliderObj.AddComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.value = defaultVal;

            RectTransform sliderRT = sliderObj.GetComponent<RectTransform>();
            sliderRT.anchorMin = new Vector2(0, 0);
            sliderRT.anchorMax = new Vector2(1, 0);
            sliderRT.pivot = new Vector2(0.5f, 0);
            sliderRT.anchoredPosition = new Vector2(0, 4);
            sliderRT.sizeDelta = new Vector2(-8, 16);

            GameObject bgObj = new GameObject("Background");
            bgObj.transform.SetParent(sliderObj.transform, false);
            Image bgImg = bgObj.AddComponent<Image>();
            bgImg.color = new Color(0.2f, 0.15f, 0.1f);
            RectTransform bgRT = bgObj.GetComponent<RectTransform>();
            bgRT.anchorMin = Vector2.zero;
            bgRT.anchorMax = Vector2.one;
            bgRT.sizeDelta = Vector2.zero;
            slider.targetGraphic = bgImg;

            GameObject fillArea = new GameObject("Fill Area");
            fillArea.transform.SetParent(sliderObj.transform, false);
            RectTransform fillAreaRT = fillArea.AddComponent<RectTransform>();
            fillAreaRT.anchorMin = new Vector2(0, 0.25f);
            fillAreaRT.anchorMax = new Vector2(1, 0.75f);
            fillAreaRT.sizeDelta = new Vector2(-10, 0);

            GameObject fill = new GameObject("Fill");
            fill.transform.SetParent(fillArea.transform, false);
            Image fillImg = fill.AddComponent<Image>();
            fillImg.color = new Color(0.6f, 0.4f, 0.1f);
            RectTransform fillRT = fill.GetComponent<RectTransform>();
            fillRT.anchorMin = Vector2.zero;
            fillRT.anchorMax = Vector2.one;
            fillRT.sizeDelta = Vector2.zero;
            slider.fillRect = fillRT;

            GameObject handleArea = new GameObject("Handle Slide Area");
            handleArea.transform.SetParent(sliderObj.transform, false);
            RectTransform handleAreaRT = handleArea.AddComponent<RectTransform>();
            handleAreaRT.anchorMin = Vector2.zero;
            handleAreaRT.anchorMax = Vector2.one;
            handleAreaRT.sizeDelta = new Vector2(-10, 0);

            GameObject handle = new GameObject("Handle");
            handle.transform.SetParent(handleArea.transform, false);
            Image handleImg = handle.AddComponent<Image>();
            handleImg.color = new Color(0.9f, 0.7f, 0.3f);
            RectTransform handleRT = handle.GetComponent<RectTransform>();
            handleRT.sizeDelta = new Vector2(12, 0);
            slider.handleRect = handleRT;
        }

        private static void CreateToggleRow(Transform parent, Font font, string label, bool defaultVal, out Toggle toggle)
        {
            GameObject rowObj = new GameObject(label + "_Row");
            rowObj.transform.SetParent(parent, false);
            LayoutElement le = rowObj.AddComponent<LayoutElement>();
            le.minHeight = 24;

            GameObject toggleBg = new GameObject("Background");
            toggleBg.transform.SetParent(rowObj.transform, false);
            Image bgImg = toggleBg.AddComponent<Image>();
            bgImg.color = new Color(0.2f, 0.15f, 0.1f);
            RectTransform bgRT = toggleBg.GetComponent<RectTransform>();
            bgRT.anchorMin = new Vector2(0, 0.5f);
            bgRT.anchorMax = new Vector2(0, 0.5f);
            bgRT.pivot = new Vector2(0, 0.5f);
            bgRT.anchoredPosition = new Vector2(4, 0);
            bgRT.sizeDelta = new Vector2(20, 20);

            GameObject checkmark = new GameObject("Checkmark");
            checkmark.transform.SetParent(toggleBg.transform, false);
            Image checkImg = checkmark.AddComponent<Image>();
            checkImg.color = new Color(0.4f, 1f, 0.4f);
            RectTransform checkRT = checkmark.GetComponent<RectTransform>();
            checkRT.anchorMin = new Vector2(0.15f, 0.15f);
            checkRT.anchorMax = new Vector2(0.85f, 0.85f);
            checkRT.sizeDelta = Vector2.zero;

            toggle = rowObj.AddComponent<Toggle>();
            toggle.isOn = defaultVal;
            toggle.targetGraphic = bgImg;
            toggle.graphic = checkImg;

            GameObject labelObj = new GameObject("Label");
            labelObj.transform.SetParent(rowObj.transform, false);
            Text labelText = labelObj.AddComponent<Text>();
            if (font != null) labelText.font = font;
            labelText.text = label;
            labelText.color = new Color(0.9f, 0.85f, 0.7f);
            labelText.fontSize = 12;
            labelText.alignment = TextAnchor.MiddleLeft;
            RectTransform labelRT = labelObj.GetComponent<RectTransform>();
            labelRT.anchorMin = new Vector2(0, 0);
            labelRT.anchorMax = new Vector2(1, 1);
            labelRT.offsetMin = new Vector2(32, 0);
            labelRT.offsetMax = new Vector2(-4, 0);
        }

        private static void CreateSpawnRow(Transform parent, Font font, string buttonText, out InputField qtyInput, UnityEngine.Events.UnityAction onClick)
        {
            GameObject rowObj = new GameObject(buttonText + "_Row");
            rowObj.transform.SetParent(parent, false);
            LayoutElement le = rowObj.AddComponent<LayoutElement>();
            le.minHeight = 28;

            GameObject fieldObj = new GameObject("Quantity");
            fieldObj.transform.SetParent(rowObj.transform, false);
            Image fieldBg = fieldObj.AddComponent<Image>();
            fieldBg.color = new Color(0.15f, 0.1f, 0.06f);
            RectTransform fieldRT = fieldObj.GetComponent<RectTransform>();
            fieldRT.anchorMin = new Vector2(0, 0);
            fieldRT.anchorMax = new Vector2(0, 1);
            fieldRT.pivot = new Vector2(0, 0.5f);
            fieldRT.anchoredPosition = new Vector2(4, 0);
            fieldRT.sizeDelta = new Vector2(64, 0);

            Text fieldText = CreateInnerText(fieldObj.transform, "Text", font, new Color(1f, 0.9f, 0.6f), FontStyle.Normal);
            Text placeholder = CreateInnerText(fieldObj.transform, "Placeholder", font, new Color(0.55f, 0.5f, 0.4f), FontStyle.Italic);
            placeholder.text = "Qty";

            qtyInput = fieldObj.AddComponent<InputField>();
            qtyInput.targetGraphic = fieldBg;
            qtyInput.textComponent = fieldText;
            qtyInput.placeholder = placeholder;
            qtyInput.contentType = InputField.ContentType.IntegerNumber;
            qtyInput.characterLimit = 3;
            qtyInput.text = DefaultSpawnQuantity.ToString();

            GameObject btnObj = new GameObject(buttonText + "_Button");
            btnObj.transform.SetParent(rowObj.transform, false);
            Image btnImg = btnObj.AddComponent<Image>();
            btnImg.color = new Color(0.3f, 0.2f, 0.1f);
            Button btn = btnObj.AddComponent<Button>();
            btn.targetGraphic = btnImg;
            UIStyleUtil.ApplyButtonColors(btn, btnImg.color);
            btn.onClick.AddListener(onClick);
            RectTransform btnRT = btnObj.GetComponent<RectTransform>();
            btnRT.anchorMin = Vector2.zero;
            btnRT.anchorMax = Vector2.one;
            btnRT.offsetMin = new Vector2(74, 0);
            btnRT.offsetMax = new Vector2(-4, 0);

            Text btnText = CreateInnerText(btnObj.transform, "Text", font, new Color(1f, 0.9f, 0.6f), FontStyle.Normal);
            btnText.text = buttonText;
        }

        private static Text CreateInnerText(Transform parent, string name, Font font, Color color, FontStyle style)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            Text t = obj.AddComponent<Text>();
            if (font != null) t.font = font;
            t.fontSize = 12;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.MiddleCenter;
            t.supportRichText = false;
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(4, 2);
            rt.offsetMax = new Vector2(-4, -2);
            return t;
        }

        private static void CreateStatusLine(Transform parent, Font font, string initialText, out Text statusText)
        {
            GameObject rowObj = new GameObject("StatusLine");
            rowObj.transform.SetParent(parent, false);
            LayoutElement le = rowObj.AddComponent<LayoutElement>();
            le.minHeight = 16;

            statusText = CreateInnerText(rowObj.transform, "Text", font, new Color(0.68f, 0.65f, 0.58f), FontStyle.Normal);
            statusText.fontSize = 11;
            statusText.alignment = TextAnchor.MiddleLeft;
            statusText.rectTransform.offsetMin = new Vector2(4, 0);
            statusText.text = initialText;
        }

        private static void CreateButton(Transform parent, Font font, string text, UnityEngine.Events.UnityAction onClick)
        {
            GameObject btnObj = new GameObject(text + "_Button");
            btnObj.transform.SetParent(parent, false);
            LayoutElement le = btnObj.AddComponent<LayoutElement>();
            le.minHeight = 27;

            Image btnImg = btnObj.AddComponent<Image>();
            btnImg.color = new Color(0.3f, 0.2f, 0.1f);

            Button btn = btnObj.AddComponent<Button>();
            btn.targetGraphic = btnImg;
            UIStyleUtil.ApplyButtonColors(btn, btnImg.color);
            btn.onClick.AddListener(onClick);

            GameObject txtObj = new GameObject("Text");
            txtObj.transform.SetParent(btnObj.transform, false);
            Text btnText = txtObj.AddComponent<Text>();
            if (font != null) btnText.font = font;
            btnText.text = text;
            btnText.color = new Color(1f, 0.9f, 0.6f);
            btnText.fontSize = 12;
            btnText.alignment = TextAnchor.MiddleCenter;
            RectTransform txtRT = txtObj.GetComponent<RectTransform>();
            txtRT.anchorMin = Vector2.zero;
            txtRT.anchorMax = Vector2.one;
            txtRT.sizeDelta = Vector2.zero;
        }

        void OnSpeedChanged()
        {
            if (_speedSlider == null || _speedText == null) return;
            Plugin.PlayerSpeedMultiplier.Value = _speedSlider.value;
            _speedText.text = _speedSlider.value.ToString("F2") + "x";
        }

        void OnCapacityChanged()
        {
            if (_capacitySlider == null || _capacityText == null) return;
            int val = Mathf.RoundToInt(_capacitySlider.value);
            Plugin.ExtraCustomerCapacity.Value = val;
            Patches.ExtraCustomerCapacityValue = val;
            _capacityText.text = FormatSignedInt(val);
            UpdateInfoText();
        }

        void OnPriceChanged()
        {
            if (_priceSlider == null || _priceText == null) return;
            Plugin.PriceModifier.Value = _priceSlider.value;
            Patches.PriceModifierValue = _priceSlider.value;
            _priceText.text = FormatSignedPercent(_priceSlider.value);
        }

        void OnWorkAvoidChanged()
        {
            if (_workAvoidSlider == null || _workAvoidText == null) return;
            float mult = _workAvoidSlider.value;
            Patches.EmployeeWorkAvoidanceMultiplier.Value = mult;
            Patches.WorkAvoidanceValue = mult;
            _workAvoidText.text = mult.ToString("F1") + "x";
            ApplyWorkAvoidanceToLiveEmployees(mult);
        }

        void OnServeSpeedChanged()
        {
            if (_serveSpeedSlider == null || _serveSpeedText == null) return;
            int seconds = Mathf.RoundToInt(_serveSpeedSlider.value);
            Plugin.ServeSpeedSeconds.Value = seconds;
            _serveSpeedText.text = seconds + "s";
            _serveSpeedEngaged = true;
            ApplyServeSpeedToLiveBarworkers((float)seconds);
        }

        void OnCustomerSpeedChanged()
        {
            if (_custSpeedSlider == null || _custSpeedText == null) return;
            float newMult = _custSpeedSlider.value;
            Plugin.CustomerSpeedMultiplier.Value = newMult;
            Patches.CustomerSpeedValue = newMult;
            _custSpeedText.text = newMult.ToString("F1") + "x";
            RescaleCurrentlyEatingCustomers(newMult);
        }

        // Rescales currently-eating customers ONCE when the user moves the slider, using
        // TavernManager.customers (O(N_customers), zero FindObjectsOfType) and ratio newMult/oldMult
        // so repeated slider adjustments stay mathematically exact.
        private static void RescaleCurrentlyEatingCustomers(float newMult)
        {
            float prevMult = _appliedCustomerSpeed;
            _appliedCustomerSpeed = newMult;
            if (prevMult <= 0.01f) prevMult = 1.0f;
            float ratio = newMult / prevMult;
            if (Mathf.Abs(ratio - 1.0f) <= 0.005f) return;

            try
            {
                TavernManager tm = FastReflection.GetStaticFieldSingleton<TavernManager>();
                if (tm == null || tm.customers == null) return;

                float now = Time.time;
                List<Customer> list = tm.customers;
                for (int i = 0; i < list.Count; i++)
                {
                    Customer c = list[i];
                    if (c == null) continue;
                    if (c.currentFinishEatTime > now)
                    {
                        float remaining = c.currentFinishEatTime - now;
                        c.currentFinishEatTime = now + Mathf.Max(0.5f, remaining * ratio);
                    }
                }
            }
            catch { }
        }

        private static void ApplyServeSpeedToLiveBarworkers(float seconds)
        {
            PruneDeadBarworkers();

            // Also check the Barworker static singleton in case one existed before hooks attached.
            Barworker singleton = FastReflection.GetStaticFieldSingleton<Barworker>();
            if (singleton != null) _liveBarworkers.Add(singleton);

            foreach (Barworker bw in _liveBarworkers)
            {
                ApplyServeToOne(bw, seconds);
            }
        }

        private static void ApplyWorkAvoidanceToLiveEmployees(float mult)
        {
            PruneDeadEmployees();
            foreach (Employee emp in _liveEmployees)
            {
                ApplyWorkAvoidToOne(emp, mult);
            }
        }

        private static void ResetServeSpeed()
        {
            PruneDeadBarworkers();
            foreach (KeyValuePair<Barworker, float> pair in _originalServeTaking)
            {
                Barworker bw = pair.Key;
                if (bw == null) continue;
                try
                {
                    bw.timeTakingDrink = pair.Value;
                    float after;
                    if (_originalServeAfter.TryGetValue(bw, out after)) bw.timeAfterServe = after;
                }
                catch { }
            }
            _originalServeTaking.Clear();
            _originalServeAfter.Clear();
        }

        private static void ResetEmployeeWorkAvoidance()
        {
            PruneDeadEmployees();
            foreach (KeyValuePair<Employee, EmployeeVanillaAvoid> pair in _originalEmployeeAvoid)
            {
                Employee emp = pair.Key;
                if (emp == null) continue;
                try
                {
                    emp.avoidWorkMinTime = pair.Value.MinTime;
                    emp.avoidWorkMaxTime = pair.Value.MaxTime;
                    emp.avoidWorkRateMin = pair.Value.RateMin;
                    emp.avoidWorkRateMax = pair.Value.RateMax;
                }
                catch { }
            }
            _originalEmployeeAvoid.Clear();
        }

        void SetActionStatus(string message)
        {
            UITextUtil.SetTextIfChanged(_actionStatusText, message);
        }

        void SetSpawnStatus(string message)
        {
            UITextUtil.SetTextIfChanged(_spawnStatusText, message);
        }

        void WaterAllCrops()
        {
            try
            {
                int count = 0;
                FertileSoil[] soils = FindObjectsOfType<FertileSoil>();
                for (int i = 0; i < soils.Length; i++)
                {
                    FertileSoil soil = soils[i];
                    if (soil != null)
                    {
                        soil.daysUntilDry = 5;
                        try { soil.ChangeCropAppearanceIfWatered(); } catch { }
                        count++;
                    }
                }
                string msg = "Watered " + count + " soil tiles.";
                SetActionStatus(msg);
                ModLog.WriteLine(Plugin.LogPath, msg);
            }
            catch (Exception ex)
            {
                SetActionStatus("Water crops failed: " + ex.Message);
                ModLog.WriteErrorThrottled(Plugin.LogPath, "waterCrops", "WaterAllCrops Error: " + ex.Message, 10f);
            }
        }

        void CareForAnimals()
        {
            try
            {
                int water = 0;
                AnimalFeederWater[] waters = FindObjectsOfType<AnimalFeederWater>();
                for (int i = 0; i < waters.Length; i++)
                {
                    AnimalFeederWater feeder = waters[i];
                    if (feeder == null) continue;
                    try
                    {
                        feeder.FillFeeder(1, 9999);
                        water++;
                    }
                    catch (Exception ex)
                    {
                        ModLog.WriteErrorThrottled(Plugin.LogPath, "animalWater", "CareForAnimals water error: " + ex.Message, 10f);
                    }
                }

                int henWater = 0;
                AnimalFeederWaterHenHouse[] henHouses = FindObjectsOfType<AnimalFeederWaterHenHouse>();
                for (int i = 0; i < henHouses.Length; i++)
                {
                    AnimalFeederWaterHenHouse feeder = henHouses[i];
                    if (feeder == null) continue;
                    try
                    {
                        int level = GetFeederLevel(feeder);
                        int[] maxAmount = feeder.maxAmount;
                        int max = (maxAmount != null && level >= 0 && level < maxAmount.Length) ? maxAmount[level] : 0;
                        if (max > 0)
                        {
                            feeder.currentAmount = max;
                            if (feeder.farmBuilding != null)
                            {
                                try { feeder.farmBuilding.UpdateAnimalsState(); } catch { }
                            }
                            feeder.UpdateSprite();
                            henWater++;
                        }
                    }
                    catch (Exception ex)
                    {
                        ModLog.WriteErrorThrottled(Plugin.LogPath, "henWater", "CareForAnimals hen-house error: " + ex.Message, 10f);
                    }
                }

                int food = 0;
                food += FillFoodFeeders(FindObjectsOfType<AnimalFeederFood>());
                food += FillFoodFeeders(FindObjectsOfType<AnimalFeederChicken>());

                string msg = "Animals: " + water + " water, " + henWater + " coop water, " + food + " food troughs.";
                SetActionStatus(msg);
                ModLog.WriteLine(Plugin.LogPath, msg);
            }
            catch (Exception ex)
            {
                SetActionStatus("Care for animals failed: " + ex.Message);
                ModLog.WriteErrorThrottled(Plugin.LogPath, "careAnimals", "CareForAnimals Error: " + ex.Message, 10f);
            }
        }

        private static int FillFoodFeeders<T>(T[] feeders) where T : AnimalFeeder
        {
            if (feeders == null) return 0;
            int filled = 0;
            for (int i = 0; i < feeders.Length; i++)
            {
                AnimalFeeder feeder = feeders[i];
                if (feeder == null) continue;
                try
                {
                    Container container = feeder.container;
                    if (container == null) continue;
                    Item[] allowed = container.allowedItemsList;
                    if (allowed == null || allowed.Length == 0) continue;
                    Item foodItem = allowed[0];
                    int level = GetFeederLevel(feeder);
                    int[] maxAmount = feeder.maxAmount;
                    int max = (maxAmount != null && level >= 0 && level < maxAmount.Length) ? maxAmount[level] : 0;
                    int current = container.GetNumberOfItems();
                    int need = max > current ? max - current : 0;
                    int added = 0;
                    while (added < need)
                    {
                        ItemInstance foodInstance = CreateItemInstance(foodItem);
                        if (foodInstance == null) break;
                        Slot addedSlot = container.AddItemInstance(1, foodInstance, false, false);
                        if (addedSlot == null) break;
                        added++;
                    }
                    if (added > 0)
                    {
                        if (feeder.farmBuilding != null)
                        {
                            try { feeder.farmBuilding.UpdateAnimalsState(); } catch { }
                        }
                        filled++;
                    }
                }
                catch (Exception ex)
                {
                    ModLog.WriteErrorThrottled(Plugin.LogPath, "animalFood", "CareForAnimals food error: " + ex.Message, 10f);
                }
            }
            return filled;
        }

        private static int GetFeederLevel(AnimalFeeder feeder)
        {
            if (feeder == null || FeederLevelField == null) return 0;
            try { return (int)FeederLevelField.GetValue(feeder); } catch { return 0; }
        }

        void SpawnMagicFuel()
        {
            try
            {
                int qty;
                string raw = _spawnQtyInput != null ? _spawnQtyInput.text : "";
                if (!int.TryParse(raw, out qty) || qty < 1)
                {
                    SetSpawnStatus("Enter a quantity of 1 or more.");
                    return;
                }
                if (qty > MaxSpawnQuantity)
                {
                    qty = MaxSpawnQuantity;
                    if (_spawnQtyInput != null) _spawnQtyInput.text = qty.ToString();
                }

                PlayerController player = FindLocalPlayer();
                if (player == null)
                {
                    SetSpawnStatus("No player found. Load into a save first.");
                    return;
                }

                Fuel fuel = FindMagicFuelItem();
                if (fuel == null)
                {
                    SetSpawnStatus("Could not find a magic fuel item in the game data.");
                    return;
                }

                ItemInstance instance = CreateItemInstance(fuel);
                if (instance == null)
                {
                    SetSpawnStatus("Could not create " + GetItemLabel(fuel) + ".");
                    return;
                }

                DroppedItem.SpawnDroppedItem(player.transform.position, instance, qty);

                string message = "Spawned " + qty + " " + GetItemLabel(fuel) + " at your feet.";
                SetSpawnStatus(message);
                ModLog.WriteLine(Plugin.LogPath, message);
            }
            catch (Exception ex)
            {
                SetSpawnStatus("Spawn failed: " + ex.Message);
                ModLog.WriteErrorThrottled(Plugin.LogPath, "spawnFuel", "SpawnMagicFuel Error: " + ex.Message, 10f);
            }
            finally
            {
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            }
        }

        private static Fuel FindMagicFuelItem()
        {
            if (_magicFuel != null) return _magicFuel;

            List<Fuel> found = new List<Fuel>();
            ItemDatabase[] dbs = Resources.FindObjectsOfTypeAll<ItemDatabase>();
            for (int d = 0; d < dbs.Length; d++)
            {
                ItemDatabase db = dbs[d];
                if (db == null || db.items == null) continue;
                for (int i = 0; i < db.items.Length; i++)
                {
                    Fuel f = db.items[i] as Fuel;
                    if (f != null && f.isMagical && !found.Contains(f)) found.Add(f);
                }
            }
            if (found.Count == 0)
            {
                Fuel[] fuels = Resources.FindObjectsOfTypeAll<Fuel>();
                for (int i = 0; i < fuels.Length; i++)
                {
                    Fuel f = fuels[i];
                    if (f != null && f.isMagical && !found.Contains(f)) found.Add(f);
                }
            }

            Fuel best = null;
            for (int i = 0; i < found.Count; i++)
            {
                if (best == null || found[i].fuelAmount > best.fuelAmount) best = found[i];
            }
            _magicFuel = best;

            List<string> names = new List<string>();
            for (int i = 0; i < found.Count; i++)
            {
                names.Add(GetItemLabel(found[i]) + " (" + found[i].fuelAmount + " fuel)");
            }
            ModLog.WriteLine(Plugin.LogPath,
                "Magic fuel items: " + (names.Count == 0 ? "none" : string.Join(", ", names.ToArray()))
                + (best != null ? "; spawning " + GetItemLabel(best) : ""));

            return best;
        }

        private static string GetItemLabel(Item item)
        {
            if (item == null) return "item";
            try
            {
                if (!string.IsNullOrEmpty(item.nameId))
                {
                    string name = LocalisationSystem.Get(item.nameId);
                    if (!string.IsNullOrEmpty(name)) return name;
                }
                if (ItemIdField != null)
                {
                    string name = LocalisationSystem.Get("Items/item_name_" + (int)ItemIdField.GetValue(item));
                    if (!string.IsNullOrEmpty(name)) return name;
                }
            }
            catch { }
            return item.name;
        }

        private static ItemInstance CreateItemInstance(Item item)
        {
            if (item == null) return null;
            try
            {
                Type itemType = item.GetType();
                MethodInfo factory;
                if (!_itemInstanceFactories.TryGetValue(itemType, out factory))
                {
                    factory = FindItemInstanceFactory(itemType);
                    _itemInstanceFactories[itemType] = factory;
                }
                if (factory == null) return null;
                return factory.Invoke(item, null) as ItemInstance;
            }
            catch
            {
                return null;
            }
        }

        private static MethodInfo FindItemInstanceFactory(Type itemType)
        {
            MethodInfo fallback = null;
            MethodInfo[] methods = typeof(Item).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.GetParameters().Length != 0) continue;
                if (!typeof(ItemInstance).IsAssignableFrom(m.ReturnType)) continue;
                if (fallback == null) fallback = m;
                if (!m.IsVirtual || itemType == typeof(Item)) continue;

                MethodInfo mostDerived = itemType.GetMethod(m.Name, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (mostDerived != null && mostDerived.DeclaringType != typeof(Item)) return m;
            }
            return fallback;
        }

        private static Crop GetCropFromSetter(CropSetter cropSetter)
        {
            if (cropSetter == null) return null;
            if (!_cropSetterPropResolved)
            {
                _cropSetterPropResolved = true;
                _cropSetterCropProp = FastReflection.FindInstancePropertyOfType(typeof(CropSetter), typeof(Crop));
            }
            if (_cropSetterCropProp == null) return null;
            try { return _cropSetterCropProp.GetValue(cropSetter, null) as Crop; } catch { return null; }
        }

        void InstaGrowAllCrops()
        {
            try
            {
                int count = 0;
                Growable[] growables = FindObjectsOfType<Growable>();
                for (int i = 0; i < growables.Length; i++)
                {
                    Growable g = growables[i];
                    if (g == null || g.grown || g.isDead) continue;

                    CropSetter cropSetter = g.cropSetter;
                    if (cropSetter == null) continue;

                    Crop crop = GetCropFromSetter(cropSetter);
                    if (crop == null || crop.growingSprites == null || crop.growingSprites.Length == 0) continue;

                    int maxStage = crop.growingSprites.Length - 1;
                    if (GrowableStateField != null) GrowableStateField.SetValue(g, maxStage);

                    g.grown = true;
                    g.daysPlanted = crop.daysToGrow;

                    try { if (cropSetter.harvestable != null) cropSetter.harvestable.isHarvestable = true; } catch { }
                    try { cropSetter.SetUniqueCropHarvestable(); } catch { }
                    try { cropSetter.UpdateCropVisual(maxStage); } catch { }
                    try { g.OnGrow(maxStage); } catch { }

                    count++;
                }

                string msg = "Grew " + count + " crops.";
                SetActionStatus(msg);
                ModLog.WriteLine(Plugin.LogPath, msg);
            }
            catch (Exception ex)
            {
                SetActionStatus("Insta-grow failed: " + ex.Message);
                ModLog.WriteErrorThrottled(Plugin.LogPath, "instaGrow", "InstaGrowAllCrops Error: " + ex.Message, 10f);
            }
        }

        void ApplyChanges()
        {
            try
            {
                float speed = 1f * Plugin.PlayerSpeedMultiplier.Value;
                PlayerController p1 = PlayerController.GetPlayer(1);
                if (p1 != null) p1.speed = speed;

                PlayerController p2 = PlayerController.GetPlayer(2);
                if (p2 != null) p2.speed = speed;

                _serveSpeedEngaged = true;
                ApplyServeSpeedToLiveBarworkers((float)Plugin.ServeSpeedSeconds.Value);
                UpdateInfoText();

                string msg = "Applied speed " + Plugin.PlayerSpeedMultiplier.Value.ToString("F2") + "x.";
                SetActionStatus(msg);
                ModLog.WriteLine(Plugin.LogPath, msg);
            }
            catch (Exception ex)
            {
                SetActionStatus("Apply failed: " + ex.Message);
                ModLog.WriteErrorThrottled(Plugin.LogPath, "apply", "Apply Error: " + ex.Message, 10f);
            }
        }

        void ResetToDefaults()
        {
            Plugin.PlayerSpeedMultiplier.Value = 1.0f;
            Plugin.ExtraCustomerCapacity.Value = 0;
            Plugin.PriceModifier.Value = 0f;
            Patches.EmployeeWorkAvoidanceMultiplier.Value = 1.0f;
            Plugin.InfiniteCoal.Value = false;
            Plugin.InfiniteMagicFuel.Value = false;
            Plugin.InfiniteWater.Value = false;
            Plugin.ServeSpeedSeconds.Value = 2;
            Plugin.CustomerSpeedMultiplier.Value = 1.0f;
            Patches.SyncCachedConfig();

            // SetValueWithoutNotify avoids firing intermediate onValueChanged callbacks during Reset.
            if (_speedSlider != null) _speedSlider.SetValueWithoutNotify(1.0f);
            if (_speedText != null) _speedText.text = "1.00x";
            if (_capacitySlider != null) _capacitySlider.SetValueWithoutNotify(0);
            if (_capacityText != null) _capacityText.text = "+0";
            if (_priceSlider != null) _priceSlider.SetValueWithoutNotify(0f);
            if (_priceText != null) _priceText.text = "+0%";
            if (_workAvoidSlider != null) _workAvoidSlider.SetValueWithoutNotify(1.0f);
            if (_workAvoidText != null) _workAvoidText.text = "1.0x";
            if (_serveSpeedSlider != null) _serveSpeedSlider.SetValueWithoutNotify(2);
            if (_serveSpeedText != null) _serveSpeedText.text = "2s";
            if (_custSpeedSlider != null) _custSpeedSlider.SetValueWithoutNotify(1.0f);
            if (_custSpeedText != null) _custSpeedText.text = "1.0x";

            if (_infiniteCoalToggle != null) _infiniteCoalToggle.SetIsOnWithoutNotify(false);
            if (_infiniteMagicFuelToggle != null) _infiniteMagicFuelToggle.SetIsOnWithoutNotify(false);
            if (_infiniteWaterToggle != null) _infiniteWaterToggle.SetIsOnWithoutNotify(false);

            _serveSpeedEngaged = false;
            ResetServeSpeed();
            ResetEmployeeWorkAvoidance();
            RescaleCurrentlyEatingCustomers(1.0f);

            PlayerController p1 = PlayerController.GetPlayer(1);
            if (p1 != null) p1.speed = 1f;
            PlayerController p2 = PlayerController.GetPlayer(2);
            if (p2 != null) p2.speed = 1f;

            UpdateInfoText();
            SetActionStatus("Reset all cheats to vanilla defaults.");
            ModLog.WriteLine(Plugin.LogPath, "Reset to defaults");
        }
    }

    public static class PluginInfo
    {
        public const string PLUGIN_GUID = "com.trstats.mod";
        public const string PLUGIN_NAME = "TR Stats";
        public const string PLUGIN_VERSION = "2.5.1";
    }
}
