using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using TRShared;

namespace TRAutoloaderPlugin
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    [BepInProcess("TravellersRest.exe")]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance;
        public static string LogPath;

        public static ConfigEntry<KeyCode> ToggleUIKey;
        public static ConfigEntry<bool> AutoLoadEnabled;
        public static ConfigEntry<float> AutoloaderIntervalSeconds;
        public static ConfigEntry<string> FoodLoaderGuid;
        public static ConfigEntry<string> DrinkLoaderGuid;
        public static ConfigEntry<bool> VerboseDebug;

        private static AutoloaderManager _managerRef;

        void Awake()
        {
            Instance = this;

            LogPath = Path.Combine(Path.Combine(Paths.GameRootPath, "ModLogs"), "autoload_debug.txt");
            ModLog.Init(LogPath, "TR Autoloader " + PluginInfo.PLUGIN_VERSION);
            Logger.LogInfo("TR Autoloader " + PluginInfo.PLUGIN_VERSION);

            ToggleUIKey = Config.Bind("UI", "ToggleKey", KeyCode.F5,
                "Key to toggle the autoloader UI");

            AutoLoadEnabled = Config.Bind("Autoloaders", "Enabled", true,
                "Master switch for auto food/drink loading (use the panel toggle to change it at runtime)");

            AutoloaderIntervalSeconds = Config.Bind("Autoloaders", "IntervalSeconds", 6f,
                new ConfigDescription("Seconds between autoloader refill checks",
                    new AcceptableValueRange<float>(2f, 30f)));

            FoodLoaderGuid = Config.Bind("Autoloaders", "FoodLoaderGuid", string.Empty,
                "Persistent placeable GUID for the assigned food/barback loader container");

            DrinkLoaderGuid = Config.Bind("Autoloaders", "DrinkLoaderGuid", string.Empty,
                "Persistent placeable GUID for the assigned drink/keg loader container");

            VerboseDebug = Config.Bind("Debug", "VerboseDrinkLog", false,
                "Log per-target drink loading detail to ModLogs/autoload_debug.txt.");

            BarAutoloaderService.NotifySceneLoaded(SceneManager.GetActiveScene().name);

            EnsureManager();

            // Do NOT unsubscribe in OnDestroy: with BepInEx HideManagerGameObject=false,
            // Unity destroys the bootstrap manager GO on the first scene transition.
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void EnsureManager()
        {
            if (_managerRef != null) return;
            _managerRef = FindObjectOfType<AutoloaderManager>();
            if (_managerRef != null) return;

            GameObject go = new GameObject("TRAutoloader_Manager");
            DontDestroyOnLoad(go);
            _managerRef = go.AddComponent<AutoloaderManager>();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try
            {
                BarAutoloaderService.NotifySceneLoaded(scene.name);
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

    public class AutoloaderManager : MonoBehaviour
    {
        private GameObject _uiObj;
        private RectTransform _panelRT;
        private GameObject _contentObj;
        private bool _showUI = true;
        private const float ExpandedHeight = 470f;
        private const float CollapsedHeight = 34f;

        private Text _infoText;
        private Toggle _enabledToggle;
        private Slider _intervalSlider;
        private Text _intervalText;
        private Coroutine _loopCoroutine;
        private const float LoopPollInterval = 2f;

        private readonly StringBuilder _infoSb = new StringBuilder(512);
        private string _lastInfoText;
        private static bool _bannerShown;

        void Start()
        {
            try
            {
                if (!_bannerShown)
                {
                    _bannerShown = true;
                    LoadStatusBanner banner = new GameObject("TRAutoloader_LoadMsg").AddComponent<LoadStatusBanner>();
                    banner.ModName = "TR Autoloader";
                    banner.SlotIndex = 4;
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

        IEnumerator GameLoop()
        {
            WaitForSecondsRealtime wait = new WaitForSecondsRealtime(LoopPollInterval);
            while (true)
            {
                if (_uiObj == null) CreateUI();
                BarAutoloaderService.TryRun();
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
                _infoSb.Append("Loading: ").Append(Plugin.AutoLoadEnabled.Value ? "<color=#66ff66>ON</color>" : "<color=#ff6666>OFF</color>");
                _infoSb.Append("   Interval: ").Append(Plugin.AutoloaderIntervalSeconds.Value.ToString("F0")).Append("s\n");
                _infoSb.Append("Food Loader: ");
                BarAutoloaderService.AppendFoodLoaderSummary(_infoSb);
                _infoSb.Append("\nDrink Loader: ");
                BarAutoloaderService.AppendDrinkLoaderSummary(_infoSb);
                _infoSb.Append("\nLast: ");
                BarAutoloaderService.AppendLastStatusSummary(_infoSb);
                BarAutoloaderService.AppendRecentActions(_infoSb);

                UITextUtil.SetTextIfChanged(_infoText, _infoSb, ref _lastInfoText);
            }
            catch { }
        }

        void CreateUI()
        {
            try
            {
                if (_uiObj != null) return;

                if (FindObjectOfType<EventSystem>() == null)
                {
                    GameObject es = new GameObject("TRAutoloader_EventSystem");
                    es.AddComponent<EventSystem>();
                    es.AddComponent<StandaloneInputModule>();
                    DontDestroyOnLoad(es);
                }

                Font uiFont = UIFontUtil.GetUIFont();

                _uiObj = new GameObject("TRAutoloaderCanvas");
                DontDestroyOnLoad(_uiObj);

                Canvas c = _uiObj.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 103;

                CanvasScaler cs = _uiObj.AddComponent<CanvasScaler>();
                cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                cs.referenceResolution = new Vector2(1920, 1080);

                _uiObj.AddComponent<GraphicRaycaster>();

                // Panel — top-right pivot left of TRStats so all 5 default panels never overlap
                // and collapsing/resizing behaves consistently with F1-F4.
                GameObject panel = new GameObject("TRAutoloaderPanel");
                panel.transform.SetParent(_uiObj.transform, false);

                Image border = panel.AddComponent<Image>();
                border.color = new Color(0.5f, 0.3f, 0.1f);
                border.raycastTarget = false;

                _panelRT = panel.GetComponent<RectTransform>();
                _panelRT.anchorMin = new Vector2(1, 1);
                _panelRT.anchorMax = new Vector2(1, 1);
                _panelRT.pivot = new Vector2(1, 1);
                _panelRT.anchoredPosition = new Vector2(-415, -20);
                _panelRT.sizeDelta = new Vector2(340, ExpandedHeight);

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
                ht.text = "TR AUTOLOADER " + PluginInfo.PLUGIN_VERSION + " (F5)";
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
                vlg.childAlignment = TextAnchor.UpperCenter;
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

                // Controls
                CreateToggleRow(_contentObj.transform, uiFont, "Auto-Loading Enabled", Plugin.AutoLoadEnabled.Value, out _enabledToggle);
                _enabledToggle.onValueChanged.AddListener(delegate
                {
                    Plugin.AutoLoadEnabled.Value = _enabledToggle.isOn;
                    UpdateInfoText();
                });

                CreateSliderRow(_contentObj.transform, uiFont, "Refill Interval:", 2f, 30f, Plugin.AutoloaderIntervalSeconds.Value, out _intervalText, out _intervalSlider);
                _intervalSlider.wholeNumbers = true;
                _intervalSlider.onValueChanged.AddListener(delegate
                {
                    float val = Mathf.Round(_intervalSlider.value);
                    Plugin.AutoloaderIntervalSeconds.Value = val;
                    if (_intervalText != null) _intervalText.text = val.ToString("F0") + "s";
                    UpdateInfoText();
                });

                CreateSectionHeader(_contentObj.transform, uiFont, "LOADERS");
                CreateButton(_contentObj.transform, uiFont, "Assign Nearby Food Loader", delegate { AssignFoodLoader(); });
                CreateButton(_contentObj.transform, uiFont, "Assign Nearby Drink Loader", delegate { AssignDrinkLoader(); });
                CreateButton(_contentObj.transform, uiFont, "Clear Food Loader", delegate { ClearFoodLoader(); });
                CreateButton(_contentObj.transform, uiFont, "Clear Drink Loader", delegate { ClearDrinkLoader(); });

                GameObject infoObj = new GameObject("InfoText");
                infoObj.transform.SetParent(_contentObj.transform, false);
                LayoutElement infoLayout = infoObj.AddComponent<LayoutElement>();
                infoLayout.minHeight = 140;
                _infoText = infoObj.AddComponent<Text>();
                if (uiFont != null) _infoText.font = uiFont;
                _infoText.text = "Loading...";
                _infoText.color = new Color(0.75f, 0.72f, 0.65f);
                _infoText.fontSize = 11;
                _infoText.lineSpacing = 1.15f;
                _infoText.alignment = TextAnchor.UpperLeft;
                _infoText.horizontalOverflow = HorizontalWrapMode.Wrap;
                _infoText.verticalOverflow = VerticalWrapMode.Overflow;
                ContentSizeFitter infoFitter = infoObj.AddComponent<ContentSizeFitter>();
                infoFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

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

        private static void CreateSliderRow(Transform parent, Font font, string label, float min, float max, float defaultVal, out Text valueText, out Slider slider)
        {
            GameObject rowObj = new GameObject(label + "_Row");
            rowObj.transform.SetParent(parent, false);
            LayoutElement leRow = rowObj.AddComponent<LayoutElement>();
            leRow.minHeight = 40;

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
            labelRT.sizeDelta = new Vector2(160, 18);

            GameObject valObj = new GameObject("Value");
            valObj.transform.SetParent(rowObj.transform, false);
            valueText = valObj.AddComponent<Text>();
            if (font != null) valueText.font = font;
            valueText.text = defaultVal.ToString("F0") + "s";
            valueText.color = new Color(0.4f, 1f, 0.4f);
            valueText.fontSize = 12;
            valueText.alignment = TextAnchor.MiddleRight;
            RectTransform valRT = valObj.GetComponent<RectTransform>();
            valRT.anchorMin = new Vector2(1, 1);
            valRT.anchorMax = new Vector2(1, 1);
            valRT.pivot = new Vector2(1, 1);
            valRT.anchoredPosition = new Vector2(-4, -2);
            valRT.sizeDelta = new Vector2(60, 18);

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

        void AssignFoodLoader()
        {
            BarAutoloaderService.AssignNearestFoodLoader();
            UpdateInfoText();
        }

        void AssignDrinkLoader()
        {
            BarAutoloaderService.AssignNearestDrinkLoader();
            UpdateInfoText();
        }

        void ClearFoodLoader()
        {
            BarAutoloaderService.ClearFoodLoader();
            UpdateInfoText();
        }

        void ClearDrinkLoader()
        {
            BarAutoloaderService.ClearDrinkLoader();
            UpdateInfoText();
        }
    }

    public static class BarAutoloaderService
    {
        private const string KnownPriceField = "CFFANFCMBPL";
        private const float MaxAssignDistance = 4.5f;
        private const float GameplayWarmupSeconds = 10f;
        private const float AssignmentDelaySeconds = 1.5f;
        private const float FallbackDispenserScanSeconds = 15f;
        private const float MissingLoaderRetrySeconds = 5f;
        private const float DrinkRejectCooldownSeconds = 120f;
        private const int MaxDrinkTargetsPerTick = 12;
        private const int MaxFoodMovesPerTick = 16;
        private const int MaxDrinkUnitsPerTick = 30;
        private const int ActionFeedCapacity = 6;

        private static bool VerboseDrinkDebug;
        private static float _nextRunTime;
        private static float _nextFallbackDispenserScan;
        private static float _nextFoodLoaderResolveTime;
        private static float _nextDrinkLoaderResolveTime;
        private static float _nextFoodIdleLogTime;
        private static float _nextDrinkIdleLogTime;
        private static float _nextNoSourceLogTime;

        private static string _lastStatus = "Idle";
        private static float _lastStatusTime = -999f;
        private static readonly List<string> _actionFeed = new List<string>(ActionFeedCapacity);

        private static ItemContainer _cachedFoodLoader;
        private static string _cachedFoodLoaderKey;
        private static ItemContainer _cachedDrinkLoader;
        private static string _cachedDrinkLoaderKey;
        private static DrinkDispensersManager _cachedDispenserMgr;
        private static DrinkDispenser[] _fallbackDispensers = new DrinkDispenser[0];
        private static TavernZonesManager _cachedZoneManager;

        // Reusable working collections to keep autoload ticks allocation-light.
        private static readonly Dictionary<int, int> _foodCountsScratch = new Dictionary<int, int>(32);
        private static readonly HashSet<int> _preferredFoodIdsScratch = new HashSet<int>();
        private static readonly HashSet<int> _placedFoodIdsScratch = new HashSet<int>();
        private static readonly Dictionary<int, int> _activeDrinkCountsScratch = new Dictionary<int, int>(16);
        private static readonly HashSet<int> _placedDrinkIdsScratch = new HashSet<int>();
        private static readonly HashSet<int> _exactDrinkIdScratch = new HashSet<int>();
        private static readonly HashSet<int> _activeDrinkIdScratch = new HashSet<int>();
        private static readonly HashSet<string> _seenNamesScratch = new HashSet<string>();

        private static readonly HashSet<long> _drinkCompatibilityCache = new HashSet<long>();
        private static readonly Dictionary<long, float> _drinkRejectCooldowns = new Dictionary<long, float>();
        private static readonly Dictionary<string, MethodInfo> _itemCloneMethodCache = new Dictionary<string, MethodInfo>();
        private static readonly Dictionary<Type, MethodInfo> _itemFactoryMethodCache = new Dictionary<Type, MethodInfo>();
        private static readonly Dictionary<Type, FieldInfo> _priceFieldCache = new Dictionary<Type, FieldInfo>();
        private static readonly Dictionary<Item, string> _itemLabelCache = new Dictionary<Item, string>(64);

        private static readonly FieldInfo ItemContainerPlaceableField =
            typeof(ItemContainer).GetField("_placeable", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo ItemInstanceItemField =
            typeof(ItemInstance).GetField("item", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo ItemIdField =
            typeof(Item).GetField("id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo ContainerUIPlaceableField =
            FastReflection.FindInstanceFieldOfType(typeof(ContainerUI), typeof(Placeable));
        private static readonly PropertyInfo ContainerUICurrentContainerProperty =
            FastReflection.FindInstancePropertyOfType(typeof(ContainerUI), typeof(Container));
        private static readonly MethodInfo PlaceableUniqueIdGetter =
            typeof(Placeable).GetMethod("get_uniqueId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly PropertyInfo ItemContainerPlaceableProperty =
            FastReflection.FindInstancePropertyOfType(typeof(ItemContainer), typeof(Placeable));

        public static void NotifySceneLoaded(string sceneName)
        {
            _cachedFoodLoader = null;
            _cachedFoodLoaderKey = null;
            _cachedDrinkLoader = null;
            _cachedDrinkLoaderKey = null;
            _cachedDispenserMgr = null;
            _fallbackDispensers = new DrinkDispenser[0];
            _cachedZoneManager = null;
            _nextFallbackDispenserScan = 0f;
            _nextFoodLoaderResolveTime = 0f;
            _nextDrinkLoaderResolveTime = 0f;
            _nextFoodIdleLogTime = 0f;
            _nextDrinkIdleLogTime = 0f;
            _drinkCompatibilityCache.Clear();
            _drinkRejectCooldowns.Clear();
            _itemLabelCache.Clear();
            _nextRunTime = string.Equals(sceneName, "Gameplay", StringComparison.Ordinal)
                ? Time.unscaledTime + GameplayWarmupSeconds
                : 0f;
        }

        public static void AssignNearestFoodLoader()
        {
            AssignNearestLoader(Plugin.FoodLoaderGuid, "Food");
        }

        public static void AssignNearestDrinkLoader()
        {
            AssignNearestLoader(Plugin.DrinkLoaderGuid, "Drink");
        }

        public static void ClearFoodLoader()
        {
            Plugin.FoodLoaderGuid.Value = string.Empty;
            _cachedFoodLoader = null;
            _cachedFoodLoaderKey = null;
            SetStatus("Food loader cleared.", true);
        }

        public static void ClearDrinkLoader()
        {
            Plugin.DrinkLoaderGuid.Value = string.Empty;
            _cachedDrinkLoader = null;
            _cachedDrinkLoaderKey = null;
            SetStatus("Drink loader cleared.", true);
        }

        public static void AppendFoodLoaderSummary(StringBuilder sb)
        {
            AppendLoaderSummary(sb, Plugin.FoodLoaderGuid.Value, ref _cachedFoodLoader, ref _cachedFoodLoaderKey, ref _nextFoodLoaderResolveTime, false);
        }

        public static void AppendDrinkLoaderSummary(StringBuilder sb)
        {
            AppendLoaderSummary(sb, Plugin.DrinkLoaderGuid.Value, ref _cachedDrinkLoader, ref _cachedDrinkLoaderKey, ref _nextDrinkLoaderResolveTime, true);
        }

        public static void AppendLastStatusSummary(StringBuilder sb)
        {
            if (string.IsNullOrEmpty(_lastStatus))
            {
                sb.Append("<color=#bbbbbb>Idle</color>");
                return;
            }
            sb.Append(_lastStatus);
            if (_lastStatusTime >= 0f)
            {
                int ago = Mathf.RoundToInt(Mathf.Max(0f, Time.unscaledTime - _lastStatusTime));
                sb.Append(" <size=10>(").Append(ago).Append("s ago)</size>");
            }
        }

        public static void AppendRecentActions(StringBuilder sb)
        {
            if (_actionFeed.Count == 0) return;
            sb.Append("\n--- recent ---");
            for (int i = 0; i < _actionFeed.Count; i++)
            {
                sb.Append('\n').Append(_actionFeed[i]);
            }
        }

        public static void TryRun()
        {
            try
            {
                if (Plugin.AutoLoadEnabled != null && !Plugin.AutoLoadEnabled.Value) return;
                if (OnlineManager.PlayingOnline() && !OnlineManager.IsMasterClient()) return;

                VerboseDrinkDebug = Plugin.VerboseDebug != null && Plugin.VerboseDebug.Value;

                float interval = Plugin.AutoloaderIntervalSeconds != null ? Mathf.Max(2f, Plugin.AutoloaderIntervalSeconds.Value) : 6f;
                if (Time.unscaledTime < _nextRunTime) return;
                _nextRunTime = Time.unscaledTime + interval;

                if (SceneManager.GetActiveScene().name != "Gameplay") return;

                int foodMoved = RunFoodLoader();
                int drinkMoved = RunDrinkLoader();
                if (foodMoved > 0 || drinkMoved > 0)
                {
                    SetStatus(string.Format("Loaded {0} food, {1} drink{2}.",
                        foodMoved, drinkMoved, drinkMoved == 1 ? string.Empty : "s"), VerboseDrinkDebug);
                }
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(Plugin.LogPath, "tick", "[Autoloader] tick error: " + ex.Message, 30f);
            }
        }

        private static void AssignNearestLoader(ConfigEntry<string> entry, string label)
        {
            ItemContainer activeContainer = TryGetOpenContainer();
            if (IsAssignableContainer(activeContainer))
            {
                string key = BuildContainerKey(activeContainer);
                entry.Value = key;
                CacheLoaderReference(entry, activeContainer, key);
                ScheduleNextRun(AssignmentDelaySeconds);
                SetStatus(label + " loader assigned to open " + DescribeContainer(activeContainer) + ".", true);
                return;
            }

            PlayerController player = FindLocalPlayer();
            if (player == null)
            {
                SetStatus(label + " assignment failed: no local player.", true);
                return;
            }

            ItemContainer bestContainer = null;
            float bestDistance = float.MaxValue;
            Vector3 playerPos = player.transform.position;

            ItemContainer[] allContainers = UnityEngine.Object.FindObjectsOfType<ItemContainer>();
            for (int i = 0; i < allContainers.Length; i++)
            {
                ItemContainer container = allContainers[i];
                if (!IsAssignableContainer(container)) continue;

                float distance = Vector2.Distance(playerPos, container.transform.position);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestContainer = container;
                }
            }

            if (bestContainer == null || bestDistance > MaxAssignDistance)
            {
                SetStatus(string.Format("No nearby container within {0:0.0}m.", MaxAssignDistance), true);
                return;
            }

            string bestKey = BuildContainerKey(bestContainer);
            entry.Value = bestKey;
            CacheLoaderReference(entry, bestContainer, bestKey);
            ScheduleNextRun(AssignmentDelaySeconds);
            SetStatus(label + " loader assigned to " + DescribeContainer(bestContainer) + ".", true);
        }

        private static int RunFoodLoader()
        {
            ItemContainer loader = ResolveLoaderByKey(Plugin.FoodLoaderGuid.Value, ref _cachedFoodLoader, ref _cachedFoodLoaderKey, ref _nextFoodLoaderResolveTime);
            if (loader == null || !loader.isActiveAndEnabled) return 0;

            BarMenuInventory barInventory = BarMenuInventory.GetInstance();
            if (barInventory == null || barInventory.slots == null)
            {
                LogFoodIdle("Food tick skipped: bar menu inventory unavailable.");
                return 0;
            }

            bool halloweenActive = IsHalloweenActive();
            Trends trends = GetActiveTrends();

            _foodCountsScratch.Clear();
            PopulateFoodCounts(barInventory, _foodCountsScratch);

            _preferredFoodIdsScratch.Clear();
            foreach (KeyValuePair<int, int> pair in _foodCountsScratch)
            {
                _preferredFoodIdsScratch.Add(pair.Key);
            }

            if (_preferredFoodIdsScratch.Count == 0)
            {
                Slot fallback = FindBestFoodSourceSlot(loader, null, null, barInventory);
                int fallbackId = GetItemId(fallback != null ? fallback.itemInstance : null);
                if (fallbackId <= 0)
                {
                    LogFoodIdle("Food tick skipped: no valid food source in loader.");
                    return 0;
                }
                _preferredFoodIdsScratch.Add(fallbackId);
                _foodCountsScratch[fallbackId] = 0;
            }

            int moved = 0;
            bool foundSource = false;
            bool transferFailed = false;

            // Top off existing bar menu items evenly in small batches (up to 4 at a time per item)
            // so we cut CloneItemInstance & network sync calls while preserving menu balance.
            while (moved < MaxFoodMovesPerTick)
            {
                Slot sourceSlot = FindBestFoodSourceSlot(loader, _preferredFoodIdsScratch, _foodCountsScratch, barInventory);
                if (sourceSlot == null)
                {
                    sourceSlot = FindBestFoodSourceSlot(loader, null, null, barInventory);
                    if (sourceSlot == null) break;
                }
                foundSource = true;

                int itemId = GetItemId(sourceSlot.itemInstance);
                if (itemId <= 0) break;

                int batch = Mathf.Min(Mathf.Min(4, MaxFoodMovesPerTick - moved), sourceSlot.Stack);
                int added = TryMoveFoodBatch(barInventory, sourceSlot, batch);
                if (added <= 0)
                {
                    transferFailed = true;
                    break;
                }

                moved += added;
                int currentCount;
                _foodCountsScratch.TryGetValue(itemId, out currentCount);
                _foodCountsScratch[itemId] = currentCount + added;
            }

            // Smart-fill empty bar menu slots: event-special first, then trending, then highest revenue,
            // preferring diversity (different food per slot).
            if (moved < MaxFoodMovesPerTick && HasEmptySlot(barInventory))
            {
                _placedFoodIdsScratch.Clear();
                foreach (KeyValuePair<int, int> pair in _foodCountsScratch) _placedFoodIdsScratch.Add(pair.Key);

                while (moved < MaxFoodMovesPerTick && HasEmptySlot(barInventory))
                {
                    Slot source = PickBestSourceSlot(loader, false, halloweenActive, trends, _placedFoodIdsScratch);
                    if (source == null) source = PickBestSourceSlot(loader, false, halloweenActive, trends, null);
                    if (source == null) break;

                    int itemId = GetItemId(source.itemInstance);
                    int batch = Mathf.Min(Mathf.Min(4, MaxFoodMovesPerTick - moved), source.Stack);
                    int added = TryMoveFoodBatch(barInventory, source, batch);
                    if (added <= 0) break;

                    if (itemId > 0) _placedFoodIdsScratch.Add(itemId);
                    moved += added;
                }
            }

            if (moved == 0 && VerboseDrinkDebug)
            {
                if (transferFailed) LogFoodIdle("Food tick idle: matching food source found, but transfer failed.");
                else if (!foundSource) LogFoodIdle("Food tick idle: no valid loader food could fit the bar menu.");
            }

            return moved;
        }

        private static int RunDrinkLoader()
        {
            string loaderKey = Plugin.DrinkLoaderGuid.Value;
            if (string.IsNullOrEmpty(loaderKey)) return 0;

            ItemContainer loader = ResolveLoaderByKey(loaderKey, ref _cachedDrinkLoader, ref _cachedDrinkLoaderKey, ref _nextDrinkLoaderResolveTime);
            if (loader == null || !IsLoaderInDiningRoom(loader))
            {
                if (VerboseDrinkDebug) LogDrinkDebug("Drink tick skipped: loader missing or outside dining room.");
                return 0;
            }

            IList<DrinkDispenser> dispensers = GetDispensersFast();
            BanquetBarrel[] barrels = GetBanquetBarrelsFast();
            int dispenserCount = dispensers != null ? dispensers.Count : 0;
            int barrelCount = barrels != null ? barrels.Length : 0;
            if (dispenserCount == 0 && barrelCount == 0) return 0;

            _activeDrinkCountsScratch.Clear();
            PopulateActiveDrinkCounts(dispensers, barrels, _activeDrinkCountsScratch);

            int unitsMoved = 0;
            int targetsAttempted = 0;

            if (dispensers != null)
            {
                for (int i = 0; i < dispenserCount; i++)
                {
                    if (unitsMoved >= MaxDrinkUnitsPerTick || targetsAttempted >= MaxDrinkTargetsPerTick) break;
                    DrinkDispenser dispenser = dispensers[i];
                    if (!IsDrinkTargetUsable(dispenser)) continue;

                    targetsAttempted++;
                    unitsMoved += FillDrinkTarget(
                        loader,
                        dispenser,
                        GetDispenserSlot(dispenser),
                        _activeDrinkCountsScratch,
                        MaxDrinkUnitsPerTick - unitsMoved,
                        dispenser.isBeerTap ? "tap" : "service barrel");
                }
            }

            if (barrels != null)
            {
                for (int i = 0; i < barrelCount; i++)
                {
                    if (unitsMoved >= MaxDrinkUnitsPerTick || targetsAttempted >= MaxDrinkTargetsPerTick) break;
                    BanquetBarrel barrel = barrels[i];
                    if (!IsDrinkTargetUsable(barrel)) continue;

                    targetsAttempted++;
                    int movedNow = FillDrinkTarget(loader, barrel, barrel.slots[0], _activeDrinkCountsScratch, MaxDrinkUnitsPerTick - unitsMoved, "bar barrel slot 0");
                    unitsMoved += movedNow;
                    if (movedNow <= 0 && barrel.slots.Length > 1 && unitsMoved < MaxDrinkUnitsPerTick)
                    {
                        unitsMoved += FillDrinkTarget(loader, barrel, barrel.slots[1], _activeDrinkCountsScratch, MaxDrinkUnitsPerTick - unitsMoved, "bar barrel slot 1");
                    }
                }
            }

            // Smart-fill still-empty dispenser/keg slots with priority-chosen drinks (diversity first).
            if (unitsMoved < MaxDrinkUnitsPerTick && dispensers != null)
            {
                bool halloweenActive = IsHalloweenActive();
                Trends trends = GetActiveTrends();
                _placedDrinkIdsScratch.Clear();
                foreach (KeyValuePair<int, int> pair in _activeDrinkCountsScratch) _placedDrinkIdsScratch.Add(pair.Key);

                for (int i = 0; i < dispenserCount; i++)
                {
                    if (unitsMoved >= MaxDrinkUnitsPerTick) break;
                    DrinkDispenser dispenser = dispensers[i];
                    if (!IsDrinkTargetUsable(dispenser)) continue;

                    Slot slot = GetDispenserSlot(dispenser);
                    if (slot == null || slot.itemInstance != null) continue;

                    Slot source = PickBestSourceSlot(loader, true, halloweenActive, trends, _placedDrinkIdsScratch);
                    if (source == null) source = PickBestSourceSlot(loader, true, halloweenActive, trends, null);
                    if (source == null) break;

                    int itemId = GetItemId(source.itemInstance);
                    int movedHere = TryMoveFoodBatch(dispenser, source, 1);
                    if (movedHere <= 0)
                    {
                        int desired = Mathf.Min(MaxDrinkUnitsPerTick - unitsMoved, Mathf.Min(source.Stack, 20));
                        movedHere = TryMoveDrinkBatchDirect(dispenser, slot, source, desired);
                        if (movedHere > 0)
                        {
                            RecordAction("Smart-fill direct: " + GetItemLabel(source.itemInstance) + " x" + movedHere, VerboseDrinkDebug);
                        }
                    }
                    if (movedHere > 0)
                    {
                        if (itemId > 0) _placedDrinkIdsScratch.Add(itemId);
                        unitsMoved += movedHere;
                    }
                }
            }

            if (unitsMoved == 0 && VerboseDrinkDebug)
            {
                LogDrinkIdle("Drink tick idle: attempted=" + targetsAttempted + " dispensers=" + dispenserCount + ".");
            }
            return unitsMoved;
        }

        private static int FillDrinkTarget(ItemContainer loader, Container target, Slot drinkSlot, Dictionary<int, int> activeDrinkCounts, int maxUnits, string targetLabel)
        {
            if (loader == null || target == null || drinkSlot == null || maxUnits <= 0) return 0;

            ItemInstance currentDrink = drinkSlot.itemInstance;
            if (currentDrink == null) return 0;

            int currentId = GetItemId(currentDrink);
            int currentAmount = GetDrinkAmount(drinkSlot);
            int currentMax = GetDrinkTargetMax(target, currentDrink);
            bool wasActive = currentAmount > 0;
            bool shouldTopOff = currentAmount <= 0 || (currentMax > 0 && currentAmount < currentMax);
            if (!shouldTopOff) return 0;

            bool directSlotTransfer = target is DrinkDispenser || target is BanquetBarrel;
            Slot sourceSlot = FindBestDrinkSourceSlot(loader, target, currentId, wasActive, activeDrinkCounts, !directSlotTransfer);
            if (sourceSlot == null)
            {
                if (VerboseDrinkDebug) LogDrinkNoSource(target, currentDrink, loader);
                return 0;
            }

            int candidateId = GetItemId(sourceSlot.itemInstance);
            if (candidateId <= 0) return 0;

            if (drinkSlot.itemInstance != null && currentAmount <= 0)
            {
                Slot removedEmpty = target.RemoveItemInstance(drinkSlot.itemInstance, true);
                if (removedEmpty == null) return 0;
            }

            int targetMax = GetDrinkTargetMax(target, sourceSlot.itemInstance);
            if (targetMax <= 0) return 0;

            int amountNeeded = Mathf.Min(targetMax - GetDrinkAmount(drinkSlot), maxUnits);
            if (amountNeeded <= 0) return 0;

            int movedNow;
            if (directSlotTransfer)
            {
                // Move all needed units from sourceSlot in a SINGLE batch (zero wasted clones, single
                // UI/dispenser notification, single multiplayer SendSlot!).
                movedNow = TryMoveDrinkBatchDirect(target, drinkSlot, sourceSlot, amountNeeded);
            }
            else
            {
                movedNow = TryMoveFoodBatch(target, sourceSlot, amountNeeded);
            }

            if (movedNow <= 0) return 0;

            if (!wasActive)
            {
                int currentCount;
                activeDrinkCounts.TryGetValue(candidateId, out currentCount);
                activeDrinkCounts[candidateId] = currentCount + 1;
            }

            if (VerboseDrinkDebug)
            {
                LogDrinkDebug("Loaded " + targetLabel + " with " + GetItemLabel(sourceSlot.itemInstance) + " x" + movedNow + ".");
            }

            return movedNow;
        }

        // Moves up to `amount` units from sourceSlot into targetSlot in a single atomic batch.
        // When topping off an existing stack, zero clones are created and dispenser callbacks/network
        // sync fire ONCE instead of once per unit.
        private static int TryMoveDrinkBatchDirect(Container target, Slot targetSlot, Slot sourceSlot, int amount)
        {
            if (target == null || targetSlot == null || sourceSlot == null || sourceSlot.itemInstance == null || sourceSlot.Stack <= 0 || amount <= 0)
            {
                return 0;
            }

            int sourceItemId = GetItemId(sourceSlot.itemInstance);
            int targetItemId = GetItemId(targetSlot.itemInstance);
            if (targetItemId > 0 && sourceItemId > 0 && targetItemId != sourceItemId) return 0;

            ItemInstance refInstance = targetSlot.itemInstance != null ? targetSlot.itemInstance : sourceSlot.itemInstance;
            int currentAmount = GetDrinkAmount(targetSlot);
            int targetMax = GetDrinkTargetMax(target, refInstance);
            int room = targetMax > 0 ? Mathf.Max(0, targetMax - currentAmount) : amount;
            int toMove = Mathf.Min(Mathf.Min(amount, room), sourceSlot.Stack);
            if (toMove <= 0) return 0;

            ItemInstance previousInstance = targetSlot.itemInstance;
            int previousStack = targetSlot.Stack;
            try
            {
                if (previousInstance == null || previousStack <= 0)
                {
                    ItemInstance clone = CloneItemInstance(sourceSlot.itemInstance);
                    if (clone == null) return 0;
                    targetSlot.itemInstance = clone;
                    clone.currentSlot = targetSlot;
                    targetSlot.Stack = toMove;
                    targetSlot.OnItemInstanceChange();
                }
                else
                {
                    // Slot.Stack setter automatically marks isDirty and fires OnItemAdded callbacks.
                    targetSlot.Stack = previousStack + toMove;
                }

                // Slot.Stack setter automatically handles decrement, callbacks, and nulling at 0.
                sourceSlot.Stack = sourceSlot.Stack - toMove;
            }
            catch
            {
                RestoreDirectDrinkSlot(targetSlot, previousInstance, previousStack);
                return 0;
            }

            NotifyDrinkTargetChanged(target);
            SyncSlot(targetSlot);
            SyncSlot(sourceSlot);
            return toMove;
        }

        // Transfers up to `amount` units via Container.AddItemInstances (one clone + one SendSlots
        // call per batch instead of looping 1-by-1).
        private static int TryMoveFoodBatch(Container target, Slot sourceSlot, int amount)
        {
            if (target == null || sourceSlot == null || sourceSlot.itemInstance == null || sourceSlot.Stack <= 0 || amount <= 0)
            {
                return 0;
            }

            int toMove = Mathf.Min(amount, sourceSlot.Stack);
            if (!target.CanFitItems(sourceSlot.itemInstance, 1)) return 0;

            ItemInstance clone = CloneItemInstance(sourceSlot.itemInstance);
            if (clone == null) return 0;

            int leftover = target.AddItemInstances(1, clone, toMove, false, true, null);
            int added = toMove - leftover;
            if (added <= 0) return 0;

            sourceSlot.Stack = sourceSlot.Stack - added;
            SyncSlot(sourceSlot);
            return added;
        }

        private static void RestoreDirectDrinkSlot(Slot slot, ItemInstance previousInstance, int previousStack)
        {
            if (slot == null) return;
            try
            {
                slot.itemInstance = previousInstance;
                if (previousInstance != null) previousInstance.currentSlot = slot;
                slot.Stack = previousStack;
                slot.OnItemInstanceChange();
                slot.isDirty = true;
            }
            catch { }
        }

        private static void NotifyDrinkTargetChanged(Container target)
        {
            DrinkDispenser dispenser = target as DrinkDispenser;
            if (dispenser != null)
            {
                try { DrinkDispenser.DrinkDispenserContainerUpdated(dispenser); } catch { }
            }
        }

        private static Slot GetDispenserSlot(DrinkDispenser dispenser)
        {
            if (dispenser == null || dispenser.slots == null || dispenser.slots.Length == 0) return null;
            if (dispenser.isBeerTap) return dispenser.slots[0];
            return dispenser.slots.Length > 1 ? dispenser.slots[1] : dispenser.slots[0];
        }

        private static bool HasEmptySlot(Container container)
        {
            if (container == null || container.slots == null) return false;
            Slot[] slots = container.slots;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != null && (slots[i].itemInstance == null || slots[i].Stack <= 0)) return true;
            }
            return false;
        }

        private static Slot FindBestFoodSourceSlot(ItemContainer loader, HashSet<int> preferredIds, Dictionary<int, int> currentCounts, Container target)
        {
            if (loader == null || loader.slots == null) return null;

            Slot bestSlot = null;
            int bestCount = int.MaxValue;
            int bestValue = int.MinValue;

            Slot[] slots = loader.slots;
            for (int i = 0; i < slots.Length; i++)
            {
                Slot slot = slots[i];
                if (slot == null || slot.Stack <= 0) continue;
                FoodInstance food = slot.itemInstance as FoodInstance;
                if (food == null) continue;

                int itemId = GetItemId(food);
                if (itemId <= 0) continue;
                if (preferredIds != null && preferredIds.Count > 0 && !preferredIds.Contains(itemId)) continue;
                // Container.CanFitItems is strictly read-only — no reflection clone needed!
                if (target != null && !target.CanFitItems(food, 1)) continue;

                int currentCount = 0;
                if (currentCounts != null) currentCounts.TryGetValue(itemId, out currentCount);

                int value = GetInstanceValue(food);
                if (bestSlot == null || currentCount < bestCount || (currentCount == bestCount && value > bestValue))
                {
                    bestSlot = slot;
                    bestCount = currentCount;
                    bestValue = value;
                }
            }

            return bestSlot;
        }

        private static Slot FindBestDrinkSourceSlot(ItemContainer loader, Container target, int preferredId, bool exactOnly, Dictionary<int, int> activeDrinkCounts, bool requireCompatibility)
        {
            if (loader == null || target == null) return null;

            if (preferredId > 0)
            {
                _exactDrinkIdScratch.Clear();
                _exactDrinkIdScratch.Add(preferredId);
                Slot exactMatch = FindBestCompatibleDrinkSourceSlot(loader, target, _exactDrinkIdScratch, activeDrinkCounts, requireCompatibility);
                if (exactMatch != null) return exactMatch;
            }

            if (exactOnly) return null;

            if (activeDrinkCounts != null && activeDrinkCounts.Count > 0)
            {
                _activeDrinkIdScratch.Clear();
                foreach (KeyValuePair<int, int> pair in activeDrinkCounts) _activeDrinkIdScratch.Add(pair.Key);

                Slot activeMatch = FindBestCompatibleDrinkSourceSlot(loader, target, _activeDrinkIdScratch, activeDrinkCounts, requireCompatibility);
                if (activeMatch != null) return activeMatch;
            }

            return FindBestCompatibleDrinkSourceSlot(loader, target, null, null, requireCompatibility);
        }

        private static Slot FindBestCompatibleDrinkSourceSlot(ItemContainer loader, Container target, HashSet<int> allowedIds, Dictionary<int, int> currentCounts, bool requireCompatibility)
        {
            if (loader == null || target == null || loader.slots == null) return null;

            Slot bestSlot = null;
            int bestCount = int.MaxValue;
            int bestValue = int.MinValue;

            Slot[] slots = loader.slots;
            for (int i = 0; i < slots.Length; i++)
            {
                Slot slot = slots[i];
                if (slot == null || slot.itemInstance == null || slot.Stack <= 0) continue;
                if (!IsLooseDrinkInstance(slot.itemInstance)) continue;

                int itemId = GetItemId(slot.itemInstance);
                if (itemId <= 0) continue;
                if (allowedIds != null && allowedIds.Count > 0 && !allowedIds.Contains(itemId)) continue;
                if (requireCompatibility && !CanDispenseItem(target, slot.itemInstance)) continue;

                int currentCount = 0;
                if (currentCounts != null) currentCounts.TryGetValue(itemId, out currentCount);

                int value = GetInstanceValue(slot.itemInstance);
                if (bestSlot == null || currentCount < bestCount || (currentCount == bestCount && value > bestValue))
                {
                    bestSlot = slot;
                    bestCount = currentCount;
                    bestValue = value;
                }
            }

            return bestSlot;
        }

        private static void ScheduleNextRun(float delaySeconds)
        {
            _nextRunTime = Time.unscaledTime + Mathf.Max(0.25f, delaySeconds);
        }

        // O(1) lookup via DrinkDispensersManager.allDrinkDispensers (zero FindObjectsOfType scans!).
        private static IList<DrinkDispenser> GetDispensersFast()
        {
            if (_cachedDispenserMgr == null)
            {
                _cachedDispenserMgr = FastReflection.GetStaticFieldSingleton<DrinkDispensersManager>();
            }
            if (_cachedDispenserMgr != null && _cachedDispenserMgr.allDrinkDispensers != null)
            {
                return _cachedDispenserMgr.allDrinkDispensers;
            }

            if (Time.unscaledTime >= _nextFallbackDispenserScan)
            {
                _fallbackDispensers = UnityEngine.Object.FindObjectsOfType<DrinkDispenser>();
                _nextFallbackDispenserScan = Time.unscaledTime + FallbackDispenserScanSeconds;
            }
            return _fallbackDispensers;
        }

        // O(1) lookup via BanquetDrinksManager.instance (eliminates the bug where empty
        // banquetBarrels triggered FindObjectsOfType on every single autoloader tick!).
        private static BanquetBarrel[] GetBanquetBarrelsFast()
        {
            BanquetDrinksManager mgr = BanquetDrinksManager.instance;
            if (mgr == null) return null;
            return mgr.banquetBarrels;
        }

        private static void SyncSlot(Slot slot)
        {
            if (slot == null || !OnlineManager.PlayingOnline()) return;
            try
            {
                if (OnlineSlotsManager.instance != null) OnlineSlotsManager.instance.SendSlot(slot);
            }
            catch { }
        }

        private static long GetDrinkCacheKey(Container target, ItemInstance instance)
        {
            if (target == null || instance == null) return 0L;
            int itemId = GetItemId(instance);
            if (itemId <= 0) return 0L;
            return ((long)target.GetInstanceID() << 32) ^ (uint)itemId;
        }

        private static void PopulateFoodCounts(Container container, Dictionary<int, int> counts)
        {
            if (container == null || container.slots == null) return;
            Slot[] slots = container.slots;
            for (int i = 0; i < slots.Length; i++)
            {
                Slot slot = slots[i];
                if (slot == null || slot.Stack <= 0) continue;
                FoodInstance food = slot.itemInstance as FoodInstance;
                if (food == null) continue;

                int itemId = GetItemId(food);
                if (itemId <= 0) continue;

                int currentCount;
                counts.TryGetValue(itemId, out currentCount);
                counts[itemId] = currentCount + slot.Stack;
            }
        }

        private static void PopulateActiveDrinkCounts(IList<DrinkDispenser> dispensers, BanquetBarrel[] barrels, Dictionary<int, int> counts)
        {
            if (dispensers != null)
            {
                for (int i = 0; i < dispensers.Count; i++)
                {
                    DrinkDispenser dispenser = dispensers[i];
                    if (!IsDrinkTargetUsable(dispenser)) continue;
                    AddActiveDrinkCount(counts, GetDispenserSlot(dispenser));
                }
            }

            if (barrels != null)
            {
                for (int i = 0; i < barrels.Length; i++)
                {
                    BanquetBarrel barrel = barrels[i];
                    if (!IsDrinkTargetUsable(barrel)) continue;
                    AddActiveDrinkCount(counts, barrel.slots[0]);
                    if (barrel.slots.Length > 1) AddActiveDrinkCount(counts, barrel.slots[1]);
                }
            }
        }

        private static void AddActiveDrinkCount(Dictionary<int, int> counts, Slot slot)
        {
            if (counts == null || slot == null || slot.itemInstance == null) return;
            if (GetDrinkAmount(slot) <= 0) return;

            int itemId = GetItemId(slot.itemInstance);
            if (itemId <= 0) return;

            int currentCount;
            counts.TryGetValue(itemId, out currentCount);
            counts[itemId] = currentCount + 1;
        }

        private static ItemContainer ResolveLoaderByKey(string key, ref ItemContainer cachedContainer, ref string cachedKey, ref float nextResolveTime)
        {
            if (string.IsNullOrEmpty(key)) return null;

            if (cachedContainer != null && string.Equals(cachedKey, key, StringComparison.OrdinalIgnoreCase))
            {
                return cachedContainer;
            }

            if (Time.unscaledTime < nextResolveTime) return null;
            nextResolveTime = Time.unscaledTime + MissingLoaderRetrySeconds;

            ItemContainer openContainer = TryGetOpenContainer();
            if (openContainer != null && MatchesContainerKey(openContainer, key))
            {
                cachedContainer = openContainer;
                cachedKey = key;
                return openContainer;
            }

            ItemContainer[] containers = UnityEngine.Object.FindObjectsOfType<ItemContainer>();
            for (int i = 0; i < containers.Length; i++)
            {
                if (MatchesContainerKey(containers[i], key))
                {
                    cachedContainer = containers[i];
                    cachedKey = key;
                    return containers[i];
                }
            }

            return null;
        }

        private static bool IsLoaderInDiningRoom(ItemContainer container)
        {
            if (container == null || !container.isActiveAndEnabled) return false;
            TavernZone zone = GetTavernZone(container.transform.position);
            return zone != null && zone.zoneType == ZoneType.DiningRoom;
        }

        private static bool IsDrinkTargetUsable(Container target)
        {
            return target != null && target.isActiveAndEnabled && target.slots != null && target.slots.Length > 0;
        }

        private static TavernZonesManager GetZoneManager()
        {
            if (_cachedZoneManager != null) return _cachedZoneManager;
            _cachedZoneManager = FastReflection.GetStaticFieldSingleton<TavernZonesManager>();
            return _cachedZoneManager;
        }

        private static TavernZone GetTavernZone(Vector3 position)
        {
            try
            {
                TavernZonesManager zoneManager = GetZoneManager();
                if (zoneManager != null) return zoneManager.GetTavernZone(position);
            }
            catch { }
            return null;
        }

        private static PlayerController FindLocalPlayer()
        {
            for (int i = 1; i <= 4; i++)
            {
                try
                {
                    PlayerController player = PlayerController.GetPlayer(i);
                    if (player != null) return player;
                }
                catch { }
            }
            return null;
        }

        private static ItemInstance CloneItemInstance(ItemInstance source)
        {
            Item item = GetInstanceItem(source);
            if (source == null || item == null) return null;

            try
            {
                MethodInfo cloneMethod = GetItemCloneMethod(item.GetType(), source.GetType());
                ItemInstance clone = cloneMethod != null ? cloneMethod.Invoke(item, new object[] { source }) as ItemInstance : null;
                if (clone != null) return clone;
            }
            catch { }

            try
            {
                MethodInfo factoryMethod = GetItemFactoryMethod(item.GetType());
                ItemInstance created = factoryMethod != null ? factoryMethod.Invoke(item, null) as ItemInstance : null;
                if (created != null) return created;
            }
            catch { }

            return null;
        }

        private static MethodInfo GetItemCloneMethod(Type itemType, Type sourceType)
        {
            if (itemType == null || sourceType == null) return null;

            string key = itemType.FullName + "|" + sourceType.FullName;
            MethodInfo cached;
            if (_itemCloneMethodCache.TryGetValue(key, out cached)) return cached;

            MethodInfo fallback = null;
            MethodInfo[] methods = itemType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
                if (!typeof(ItemInstance).IsAssignableFrom(method.ReturnType)) continue;
                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != 1) continue;
                if (!parameters[0].ParameterType.IsAssignableFrom(sourceType)) continue;

                if (method.DeclaringType == itemType)
                {
                    _itemCloneMethodCache[key] = method;
                    return method;
                }
                if (fallback == null) fallback = method;
            }

            _itemCloneMethodCache[key] = fallback;
            return fallback;
        }

        private static MethodInfo GetItemFactoryMethod(Type itemType)
        {
            if (itemType == null) return null;

            MethodInfo cached;
            if (_itemFactoryMethodCache.TryGetValue(itemType, out cached)) return cached;

            MethodInfo fallback = null;
            MethodInfo[] methods = itemType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
                if (!typeof(ItemInstance).IsAssignableFrom(method.ReturnType)) continue;
                if (method.GetParameters().Length != 0) continue;

                if (method.DeclaringType == itemType)
                {
                    _itemFactoryMethodCache[itemType] = method;
                    return method;
                }
                if (fallback == null) fallback = method;
            }

            _itemFactoryMethodCache[itemType] = fallback;
            return fallback;
        }

        private static void AppendLoaderSummary(StringBuilder sb, string key, ref ItemContainer cachedContainer, ref string cachedKey, ref float nextResolveTime, bool requireDiningRoom)
        {
            if (string.IsNullOrEmpty(key))
            {
                sb.Append("<color=#bbbbbb>unassigned</color>");
                return;
            }

            ItemContainer container = ResolveLoaderByKey(key, ref cachedContainer, ref cachedKey, ref nextResolveTime);
            if (container == null)
            {
                sb.Append("<color=#ffcc66>missing</color>");
                return;
            }

            TavernZone zone = GetTavernZone(container.transform.position);
            string zoneName = zone != null ? zone.zoneType.ToString() : "Outside";
            bool ready = !requireDiningRoom
                ? container.isActiveAndEnabled
                : (container.isActiveAndEnabled && zone != null && zone.zoneType == ZoneType.DiningRoom);

            sb.Append(ready ? "<color=#66ff66>ready</color>" : "<color=#ffcc66>inactive (move to DiningRoom)</color>");
            sb.Append(" <size=10>(").Append(zoneName).Append(", ")
              .Append(container.transform.position.x.ToString("0.0")).Append('/')
              .Append(container.transform.position.y.ToString("0.0")).Append(")</size>\n<size=9>")
              .Append(requireDiningRoom ? "Drinks: " : "Items: ");

            AppendSourceTypes(sb, container);
            sb.Append("</size>");
        }

        private static void AppendSourceTypes(StringBuilder sb, ItemContainer loader)
        {
            if (loader == null || loader.slots == null)
            {
                sb.Append("empty");
                return;
            }

            _seenNamesScratch.Clear();
            int count = 0;
            Slot[] slots = loader.slots;
            for (int i = 0; i < slots.Length; i++)
            {
                Slot slot = slots[i];
                if (slot == null || slot.itemInstance == null || slot.Stack <= 0) continue;
                string label = GetItemLabel(slot.itemInstance);
                if (_seenNamesScratch.Add(label))
                {
                    if (count > 0) sb.Append(", ");
                    if (count >= 10)
                    {
                        sb.Append("...");
                        return;
                    }
                    sb.Append(label);
                    count++;
                }
            }
            if (count == 0) sb.Append("empty");
        }

        private static string DescribeContainer(ItemContainer container)
        {
            if (container == null) return "missing container";

            TavernZone zone = GetTavernZone(container.transform.position);
            string zoneName = zone != null ? zone.zoneType.ToString() : "Outside";
            string label = container.bigContainer ? "big container" : "container";
            return string.Format("{0} [{1}] ({2:0.0}/{3:0.0})",
                label, zoneName, container.transform.position.x, container.transform.position.y);
        }

        private static int GetItemId(ItemInstance instance)
        {
            return GetItemId(GetInstanceItem(instance));
        }

        private static int GetItemId(Item item)
        {
            try
            {
                if (item == null || ItemIdField == null) return -1;
                return (int)ItemIdField.GetValue(item);
            }
            catch { return -1; }
        }

        // O(1) static-field check — zero FindObjectOfType<HalloweenEvent> scans.
        private static bool IsHalloweenActive()
        {
            return FastReflection.GetStaticFieldSingleton<HalloweenEvent>() != null;
        }

        private static Trends GetActiveTrends()
        {
            try
            {
                if (Trends.HasUnlockedTrends())
                {
                    return FastReflection.GetStaticFieldSingleton<Trends>();
                }
            }
            catch { }
            return null;
        }

        private static Slot PickBestSourceSlot(ItemContainer loader, bool drinks, bool halloweenActive, Trends trends, HashSet<int> excludedIds)
        {
            if (loader == null || loader.slots == null) return null;

            Slot best = null;
            long bestScore = long.MinValue;

            Slot[] slots = loader.slots;
            for (int i = 0; i < slots.Length; i++)
            {
                Slot slot = slots[i];
                if (slot == null || slot.itemInstance == null || slot.Stack <= 0) continue;
                if (drinks ? !IsLooseDrinkInstance(slot.itemInstance) : !(slot.itemInstance is FoodInstance)) continue;

                int itemId = GetItemId(slot.itemInstance);
                if (excludedIds != null && itemId > 0 && excludedIds.Contains(itemId)) continue;

                Food food = GetInstanceItem(slot.itemInstance) as Food;
                long score = GetInstanceValue(slot.itemInstance);
                if (halloweenActive && food != null && food.halloweenFood) score += 1000000L;
                if (trends != null && food != null)
                {
                    try
                    {
                        if (trends.IsTrendingMeal(food)) score += 50000L;
                        else if (trends.IsUnpopularTrendingMeal(food)) score -= 50000L;
                    }
                    catch { }
                }

                if (best == null || score > bestScore)
                {
                    best = slot;
                    bestScore = score;
                }
            }

            return best;
        }

        private static int GetInstanceValue(ItemInstance instance)
        {
            if (instance == null) return 0;

            try
            {
                FieldInfo priceField = GetCachedPriceField(instance.GetType());
                if (priceField != null)
                {
                    object boxed = priceField.GetValue(instance);
                    if (boxed is Price)
                    {
                        int total = GetPriceValue((Price)boxed);
                        if (total > 0) return total;
                    }
                }
            }
            catch { }

            try
            {
                Item item = GetInstanceItem(instance);
                if (item != null)
                {
                    int sellValue = GetPriceValue(item.sellPrice);
                    if (sellValue > 0) return sellValue;
                    return GetPriceValue(item.price);
                }
            }
            catch { }

            return 0;
        }

        // Resolves FoodInstance's cached-price field once per runtime type. Checks the 0.7.7.6 name
        // (CFFANFCMBPL) first, then falls back to locating the instance field of type Price so
        // future obfuscation passes continue working automatically.
        private static FieldInfo GetCachedPriceField(Type type)
        {
            FieldInfo field;
            if (_priceFieldCache.TryGetValue(type, out field)) return field;

            field = FindFieldOnType(type, KnownPriceField);
            if (field == null || field.FieldType != typeof(Price))
            {
                field = FastReflection.FindInstanceFieldOfType(type, typeof(Price));
            }
            _priceFieldCache[type] = field;
            return field;
        }

        private static int GetPriceValue(Price price)
        {
            return (price.gold * 10000) + (price.silver * 100) + price.copper;
        }

        private static int GetDrinkAmount(Slot slot)
        {
            if (slot == null || slot.itemInstance == null) return 0;
            OldKegInstance keg = slot.itemInstance as OldKegInstance;
            if (keg != null) return Mathf.Max(0, keg.beersLeft);
            return Mathf.Max(0, slot.Stack);
        }

        private static int GetDrinkTargetMax(Container target, ItemInstance instance)
        {
            if (target == null || instance == null) return 0;

            int itemMax = 0;
            try { itemMax = Mathf.Max(0, target.GetMaxStack(instance)); } catch { }
            if (itemMax > 0) return itemMax;

            int slotMax = 0;
            try
            {
                Slot slot = target.slots != null && target.slots.Length > 0 ? target.slots[0] : null;
                if (slot != null) slotMax = Mathf.Max(0, slot.maxStack);
            }
            catch { }
            if (slotMax > 0) return slotMax;

            try
            {
                Item item = GetInstanceItem(instance);
                if (item != null) return Mathf.Max(0, item.amountStack);
            }
            catch { }

            return 0;
        }

        private static bool CanDispenseItem(Container target, ItemInstance instance)
        {
            if (target == null || instance == null) return false;

            long key = GetDrinkCacheKey(target, instance);
            if (key == 0L) return false;

            float retryTime;
            if (_drinkRejectCooldowns.TryGetValue(key, out retryTime) && Time.unscaledTime < retryTime) return false;
            if (_drinkCompatibilityCache.Contains(key)) return true;

            try
            {
                bool result = target.CanFitItems(instance, 1);
                if (result) _drinkCompatibilityCache.Add(key);
                else _drinkRejectCooldowns[key] = Time.unscaledTime + DrinkRejectCooldownSeconds;
                return result;
            }
            catch
            {
                _drinkRejectCooldowns[key] = Time.unscaledTime + DrinkRejectCooldownSeconds;
                return false;
            }
        }

        private static bool IsLooseDrinkInstance(ItemInstance instance)
        {
            if (instance == null) return false;
            if (!(instance is FoodInstance)) return false;
            if (instance is OldKegInstance) return false;
            return true;
        }

        private static void LogFoodIdle(string message)
        {
            if (!VerboseDrinkDebug) return;
            if (Time.unscaledTime < _nextFoodIdleLogTime) return;
            _nextFoodIdleLogTime = Time.unscaledTime + 30f;
            ModLog.WriteLine(Plugin.LogPath, "[FoodDebug] " + message);
        }

        private static void LogDrinkIdle(string message)
        {
            if (!VerboseDrinkDebug) return;
            if (Time.unscaledTime < _nextDrinkIdleLogTime) return;
            _nextDrinkIdleLogTime = Time.unscaledTime + 30f;
            ModLog.WriteLine(Plugin.LogPath, "[DrinkDebug] " + message);
        }

        private static void LogDrinkNoSource(Container target, ItemInstance wanted, ItemContainer loader)
        {
            if (Time.unscaledTime < _nextNoSourceLogTime) return;
            _nextNoSourceLogTime = Time.unscaledTime + 30f;
            ModLog.WriteLine(Plugin.LogPath, string.Format("[Autoloader] No source for {0}: wants {1} (id {2}).",
                target.GetType().Name, GetItemLabel(wanted), GetItemId(wanted)));
        }

        private static string GetItemLabel(ItemInstance instance)
        {
            Item item = GetInstanceItem(instance);
            if (item == null) return "Unknown";

            string cached;
            if (_itemLabelCache.TryGetValue(item, out cached)) return cached;

            string resolved = null;
            try
            {
                if (!string.IsNullOrEmpty(item.nameId))
                {
                    resolved = LocalisationSystem.Get(item.nameId);
                }
            }
            catch { }

            if (string.IsNullOrEmpty(resolved)) resolved = item.name;
            if (string.IsNullOrEmpty(resolved)) resolved = "Unknown";
            _itemLabelCache[item] = resolved;
            return resolved;
        }

        private static Item GetInstanceItem(ItemInstance instance)
        {
            try
            {
                if (instance == null || ItemInstanceItemField == null) return null;
                return ItemInstanceItemField.GetValue(instance) as Item;
            }
            catch { return null; }
        }

        private static Placeable GetContainerPlaceable(ItemContainer container)
        {
            try
            {
                if (container == null) return null;
                if (ItemContainerPlaceableProperty != null)
                {
                    Placeable propertyPlaceable = ItemContainerPlaceableProperty.GetValue(container, null) as Placeable;
                    if (propertyPlaceable != null) return propertyPlaceable;
                }
                if (ItemContainerPlaceableField != null)
                {
                    Placeable fieldPlaceable = ItemContainerPlaceableField.GetValue(container) as Placeable;
                    if (fieldPlaceable != null) return fieldPlaceable;
                }
            }
            catch { }
            return null;
        }

        private static ItemContainer TryGetOpenContainer()
        {
            for (int i = 1; i <= 4; i++)
            {
                ItemContainer container = TryGetOpenContainer(BigContainerUI.Get(i));
                if (container != null) return container;

                container = TryGetOpenContainer(SmallContainerUI.Get(i));
                if (container != null) return container;
            }
            return null;
        }

        private static ItemContainer TryGetOpenContainer(ContainerUI ui)
        {
            try
            {
                if (ui == null || !ui.isActiveAndEnabled || !ui.gameObject.activeInHierarchy) return null;
                if (ContainerUICurrentContainerProperty != null)
                {
                    return ContainerUICurrentContainerProperty.GetValue(ui, null) as ItemContainer;
                }
            }
            catch { }
            return null;
        }

        private static bool IsAssignableContainer(ItemContainer container)
        {
            if (container == null || !container.isActiveAndEnabled) return false;
            return !string.IsNullOrEmpty(BuildContainerKey(container));
        }

        private static bool MatchesContainerKey(ItemContainer container, string key)
        {
            if (container == null || string.IsNullOrEmpty(key)) return false;
            return string.Equals(BuildContainerKey(container), key, StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildContainerKey(ItemContainer container)
        {
            Placeable placeable = GetContainerPlaceable(container);
            if (placeable == null) placeable = TryGetContainerUIPlaceable(container);
            if (placeable != null && !string.IsNullOrEmpty(placeable.guidString))
            {
                return "guid:" + placeable.guidString;
            }

            if (placeable != null)
            {
                int uniqueId = GetPlaceableUniqueId(placeable);
                if (uniqueId > 0) return "id:" + uniqueId;
            }

            Vector3 pos = container.transform.position;
            return string.Format("pos:{0:F2}:{1:F2}:{2:F2}", pos.x, pos.y, pos.z);
        }

        private static Placeable TryGetContainerUIPlaceable(ItemContainer container)
        {
            for (int i = 1; i <= 4; i++)
            {
                Placeable placeable = TryGetContainerUIPlaceable(BigContainerUI.Get(i), container);
                if (placeable != null) return placeable;

                placeable = TryGetContainerUIPlaceable(SmallContainerUI.Get(i), container);
                if (placeable != null) return placeable;
            }
            return null;
        }

        private static Placeable TryGetContainerUIPlaceable(ContainerUI ui, ItemContainer container)
        {
            try
            {
                if (ui == null || ContainerUICurrentContainerProperty == null) return null;
                Container current = ContainerUICurrentContainerProperty.GetValue(ui, null) as Container;
                if (!object.ReferenceEquals(current, container)) return null;
                if (ContainerUIPlaceableField != null)
                {
                    return ContainerUIPlaceableField.GetValue(ui) as Placeable;
                }
            }
            catch { }
            return null;
        }

        private static int GetPlaceableUniqueId(Placeable placeable)
        {
            try
            {
                if (placeable == null || PlaceableUniqueIdGetter == null) return 0;
                return (int)PlaceableUniqueIdGetter.Invoke(placeable, null);
            }
            catch { return 0; }
        }

        private static void CacheLoaderReference(ConfigEntry<string> entry, ItemContainer container, string key)
        {
            if (entry == Plugin.FoodLoaderGuid)
            {
                _cachedFoodLoader = container;
                _cachedFoodLoaderKey = key;
                _nextFoodLoaderResolveTime = 0f;
            }
            else if (entry == Plugin.DrinkLoaderGuid)
            {
                _cachedDrinkLoader = container;
                _cachedDrinkLoaderKey = key;
                _nextDrinkLoaderResolveTime = 0f;
            }
        }

        private static FieldInfo FindFieldOnType(Type type, string name)
        {
            while (type != null)
            {
                FieldInfo field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (field != null) return field;
                type = type.BaseType;
            }
            return null;
        }

        private static void SetStatus(string message, bool logToDisk)
        {
            _lastStatus = message;
            _lastStatusTime = Time.unscaledTime;
            RecordAction(message, logToDisk);
        }

        private static void RecordAction(string message, bool logToDisk)
        {
            _actionFeed.Insert(0, message);
            while (_actionFeed.Count > ActionFeedCapacity) _actionFeed.RemoveAt(_actionFeed.Count - 1);
            if (logToDisk) ModLog.WriteLine(Plugin.LogPath, "[Autoloader] " + message);
        }

        private static void LogDrinkDebug(string message)
        {
            if (!VerboseDrinkDebug) return;
            ModLog.WriteLine(Plugin.LogPath, "[DrinkDebug] " + message);
        }
    }

    public static class PluginInfo
    {
        public const string PLUGIN_GUID = "com.lolaiur.trautoloader";
        public const string PLUGIN_NAME = "TR Autoloader";
        public const string PLUGIN_VERSION = "2.5.1";
    }
}
