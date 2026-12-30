using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace TRTrackerInstaller
{
    /// <summary>
    /// 100% custom pixel-rendered borderless 8-bit medieval tavern installer window.
    /// Zero native Windows GUI controls, borders, dialogs, or antialiased system fonts.
    /// Virtual canvas: 380x275 scaled 2x nearest-neighbor to 760x550.
    /// </summary>
    internal sealed class TavernInstallerForm : Form
    {
        private const int VW = 380;
        private const int VH = 275;
        private const int PixelScale = 2;

        // Core subsystems
        private readonly PixelBuffer _fb;
        private readonly ChiptuneSynth _synth;
        private readonly System.Windows.Forms.Timer _frameTimer;
        private readonly Random _rng = new Random(1337);
        private readonly bool _offlineMode;
        private readonly string _screenshotPath;

        // Payloads & state (synchronized via _stateLock across background worker threads)
        private readonly object _stateLock = new object();
        private Dictionary<string, byte[]> _bundledDlls;
        private Dictionary<string, byte[]> _activeDlls;
        private string _activeVersion = InstallerVersion.Current;
        private bool _usingRemotePayload;
        private GameInstallInfo _info;
        private RemoteReleaseInfo _remoteInfo;

        private bool _busy;
        private float _progress;
        private int _progressMode; // 0=idle/gold, 1=working/gold, 2=success/green, 3=error/red
        private string _statusLine = "Scanning for Travellers Rest...";
        private bool _statusIsError;
        private bool _statusIsSuccess;

        // Animation state
        private int _tick;
        private int _marqueeX = 12;
        private readonly float[] _eqSmooth = new float[4];
        private readonly DustMote[] _motes = new DustMote[16];
        private readonly EmberParticle[] _embers = new EmberParticle[24];
        private readonly BubbleParticle[] _bubbles = new BubbleParticle[8];
        private readonly List<SparkleParticle> _sparkles = new List<SparkleParticle>();
        private int _screenshotFramesRemaining = -1;

        // Mouse & drag state (in virtual coordinates)
        private int _mx = -1;
        private int _my = -1;
        private bool _mouseDown;
        private string _hoveredId = string.Empty;
        private string _pressedId = string.Empty;
        private bool _draggingWindow;
        private Point _dragStartMouse;
        private Point _dragStartForm;

        // Built-in 8-bit pixel Folder Picker modal (zero native Windows dialogs!)
        private bool _folderModalOpen;
        private string _folderCurDir;
        private string[] _folderDrives = new string[0];
        private readonly List<FolderEntry> _folderEntries = new List<FolderEntry>();
        private int _folderScroll;
        private int _folderSelectedIdx = -1;
        private DateTime _folderLastClickTime = DateTime.MinValue;
        private int _folderLastClickIdx = -1;

        // Built-in 8-bit pixel Self-Update Prompt modal (prompts when a newer installer-v* exists)
        private bool _selfUpdateModalOpen;
        private bool _selfUpdatePromptDismissed;

        // Static UI layout rectangles (virtual coordinates)
        private static readonly Rectangle RectTitleDrag = new Rectangle(2, 2, 314, 17);
        private static readonly Rectangle RectBtnSelfUpd = new Rectangle(208, 4, 52, 12);
        private static readonly Rectangle RectBtnMute = new Rectangle(318, 4, 18, 12);
        private static readonly Rectangle RectBtnMin = new Rectangle(339, 4, 16, 12);
        private static readonly Rectangle RectBtnClose = new Rectangle(358, 4, 16, 12);

        private static readonly Rectangle RectBtnScan = new Rectangle(274, 69, 42, 13);
        private static readonly Rectangle RectBtnBrowse = new Rectangle(319, 69, 47, 13);
        private static readonly Rectangle RectBtnBepInEx = new Rectangle(274, 86, 92, 13);

        private static readonly Rectangle RectBtnSelectAll = new Rectangle(74, 110, 34, 9);
        private static readonly Rectangle RectBtnInstall = new Rectangle(8, 200, 138, 18);
        private static readonly Rectangle RectBtnCheckUpd = new Rectangle(150, 200, 68, 18);
        private static readonly Rectangle RectBtnRestore = new Rectangle(222, 200, 52, 18);
        private static readonly Rectangle RectBtnUninstall = new Rectangle(278, 200, 48, 18);
        private static readonly Rectangle RectBtnPlay = new Rectangle(330, 200, 42, 18);

        // Folder modal rectangles
        private static readonly Rectangle RectModalBox = new Rectangle(34, 30, 312, 215);
        private static readonly Rectangle RectModalClose = new Rectangle(328, 34, 14, 11);
        private static readonly Rectangle RectModalUp = new Rectangle(286, 48, 52, 13);
        private static readonly Rectangle RectModalList = new Rectangle(42, 79, 278, 130);
        private static readonly Rectangle RectModalScrollUp = new Rectangle(323, 79, 15, 22);
        private static readonly Rectangle RectModalScrollDn = new Rectangle(323, 187, 15, 22);
        private static readonly Rectangle RectModalOpen = new Rectangle(42, 216, 62, 18);
        private static readonly Rectangle RectModalSelect = new Rectangle(110, 216, 156, 18);
        private static readonly Rectangle RectModalCancel = new Rectangle(272, 216, 66, 18);

        // Self-update prompt modal rectangles
        private static readonly Rectangle RectUpdModalBox = new Rectangle(46, 68, 288, 134);
        private static readonly Rectangle RectUpdModalClose = new Rectangle(316, 72, 14, 11);
        private static readonly Rectangle RectUpdModalAccept = new Rectangle(58, 172, 168, 18);
        private static readonly Rectangle RectUpdModalLater = new Rectangle(234, 172, 88, 18);

        private const string MarqueeText =
            "  *  TRAVELLERS REST MOD SUITE  *  F1: TRACKER  *  F2: BARRELS  *  F3: BAR  *  F4: STATS  *  F5: AUTOLOADER  *  PRESS M TO MUTE CHIPTUNE  *  AUTO-BACKUP BEFORE EVERY INSTALL  *  GITHUB.COM/LOLAIUR/TRTRACKER  *  ";

        private struct DustMote
        {
            public float X, Y, Vx, Vy;
            public int Phase;
        }

        private struct EmberParticle
        {
            public float X, Y, Vx, Vy;
            public int Life, MaxLife;
        }

        private struct BubbleParticle
        {
            public float X, Y, Vy;
            public int Life, MaxLife;
        }

        private struct SparkleParticle
        {
            public float X, Y, Vx, Vy;
            public int Life, MaxLife, Color;
        }

        private sealed class FolderEntry
        {
            public string Name;
            public string FullPath;
            public bool IsGameDir;
        }

        public TavernInstallerForm(bool startMuted, bool offlineMode, string screenshotPath, bool startModal, bool startSelfUpdateModal)
        {
            _offlineMode = offlineMode;
            _screenshotPath = screenshotPath;

            // Zero native Windows border/chrome!
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(VW * PixelScale, VH * PixelScale);
            BackColor = Color.FromArgb(24, 15, 10);
            Text = "TRTracker 8-Bit Installer";
            DoubleBuffered = true;
            KeyPreview = true;
            ShowInTaskbar = true;

            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) Icon = exeIcon;
            }
            catch { }

            _fb = new PixelBuffer(VW, VH);
            _synth = new ChiptuneSynth();
            _synth.IsMuted = startMuted;

            InitParticles();

            // Load embedded plugin DLLs immediately (offline-ready)
            _bundledDlls = ReleaseManager.LoadEmbeddedDlls();
            _activeDlls = _bundledDlls;

            // Initial auto-detect & inspection
            string detected = GameScanner.AutoDetectGameDirectory();
            _info = GameScanner.Inspect(detected, _activeDlls, _activeVersion, null);
            UpdateInitialStatusMessage();

            if (!string.IsNullOrEmpty(_screenshotPath))
            {
                _screenshotFramesRemaining = 26;
                if (startModal)
                {
                    OpenFolderModal();
                }
                else if (startSelfUpdateModal)
                {
                    _remoteInfo = new RemoteReleaseInfo
                    {
                        Checked = true,
                        OnlineOk = true,
                        NewerInstallerTag = "installer-v1.1.0",
                        NewerInstallerVersion = "1.1.0",
                        NewerInstallerExeUrl = "https://github.com/lolaiur/TRTracker/releases/download/installer-v1.1.0/TRTracker-Installer-v1.1.0.exe"
                    };
                    _selfUpdateModalOpen = true;
                }
            }

            _frameTimer = new System.Windows.Forms.Timer();
            _frameTimer.Interval = 30; // ~33 FPS silky retro animation
            _frameTimer.Tick += OnAnimationTick;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _synth.Start();
            _frameTimer.Start();

            if (!_offlineMode && string.IsNullOrEmpty(_screenshotPath))
            {
                StartBackgroundUpdateCheck(false);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _frameTimer.Stop();
            _frameTimer.Dispose();
            _synth.Dispose();
            _fb.Dispose();
            base.OnFormClosed(e);
        }

        private void InitParticles()
        {
            for (int i = 0; i < _motes.Length; i++)
            {
                _motes[i].X = _rng.Next(6, VW - 6);
                _motes[i].Y = _rng.Next(20, VH - 18);
                _motes[i].Vx = (float)(_rng.NextDouble() * 0.16 - 0.08);
                _motes[i].Vy = (float)(-_rng.NextDouble() * 0.14 - 0.04);
                _motes[i].Phase = _rng.Next(0, 60);
            }
            for (int i = 0; i < _embers.Length; i++)
            {
                RespawnEmber(ref _embers[i], true);
            }
            for (int i = 0; i < _bubbles.Length; i++)
            {
                RespawnBubble(ref _bubbles[i], true);
            }
        }

        private void RespawnEmber(ref EmberParticle e, bool randomAge)
        {
            e.X = 336f + (float)(_rng.NextDouble() * 14.0);
            e.Y = 42f + (float)(_rng.NextDouble() * 6.0);
            e.Vx = (float)(_rng.NextDouble() * 0.30 - 0.15);
            e.Vy = (float)(-_rng.NextDouble() * 0.45 - 0.18);
            e.MaxLife = _rng.Next(22, 46);
            e.Life = randomAge ? _rng.Next(0, e.MaxLife) : 0;
        }

        private void RespawnBubble(ref BubbleParticle b, bool randomAge)
        {
            b.X = 21f + (float)(_rng.NextDouble() * 18.0);
            b.Y = 26f + (float)(_rng.NextDouble() * 3.0);
            b.Vy = (float)(-_rng.NextDouble() * 0.22 - 0.08);
            b.MaxLife = _rng.Next(14, 30);
            b.Life = randomAge ? _rng.Next(0, b.MaxLife) : 0;
        }

        private void SpawnCelebrationSparkles(int cx, int cy, int count)
        {
            int[] palette = new int[]
            {
                PixelAssets.GoldBright,
                PixelAssets.GoldPale,
                PixelAssets.GreenBright,
                PixelAssets.AmberBright,
                PixelAssets.CyanBright
            };
            for (int i = 0; i < count; i++)
            {
                double ang = _rng.NextDouble() * Math.PI * 2.0;
                double spd = 0.7 + _rng.NextDouble() * 2.4;
                SparkleParticle sp = new SparkleParticle();
                sp.X = cx + (float)(_rng.NextDouble() * 30.0 - 15.0);
                sp.Y = cy + (float)(_rng.NextDouble() * 10.0 - 5.0);
                sp.Vx = (float)(Math.Cos(ang) * spd);
                sp.Vy = (float)(Math.Sin(ang) * spd - 0.9);
                sp.MaxLife = _rng.Next(24, 48);
                sp.Life = 0;
                sp.Color = palette[_rng.Next(palette.Length)];
                _sparkles.Add(sp);
            }
        }

        private void UpdateInitialStatusMessage()
        {
            if (_info == null || !_info.IsValidGameDir)
            {
                SetStatus("Travellers Rest not auto-detected. Click BROWSE to locate.", false, true);
                return;
            }
            if (_info.IsGameRunning)
            {
                SetStatus("Travellers Rest is running! Close game before installing.", false, true);
                return;
            }
            if (!_info.HasBepInEx)
            {
                SetStatus("Game found (" + _info.GameVersion + ")! Click GET BEPINEX to setup mod loader.", false, false);
                return;
            }
            if (!_info.BepInExIsX64)
            {
                SetStatus("32-bit BepInEx detected! Click GET BEPINEX to install x64.", false, true);
                return;
            }

            int upToDate = 0;
            for (int i = 0; i < _info.Mods.Length; i++)
            {
                if (_info.Mods[i].State == ModInstallState.UpToDate) upToDate++;
            }

            if (upToDate == _info.Mods.Length)
            {
                SetStatus("All 5 mods up to date (v" + _activeVersion + ")! Ready to play.", true, false);
            }
            else
            {
                string verLabel = string.Equals(_info.GameVersion, "Detected", StringComparison.OrdinalIgnoreCase)
                    ? "Game folder detected"
                    : ("Detected " + _info.GameVersion);
                SetStatus(verLabel + " + BepInEx x64. Click INSTALL / UPDATE!", false, false);
            }
        }

        private void SetStatus(string msg, bool isSuccess, bool isError)
        {
            lock (_stateLock)
            {
                _statusLine = msg;
                _statusIsSuccess = isSuccess;
                _statusIsError = isError;
            }
        }

        private void SetProgress(float val, int mode, string msg)
        {
            lock (_stateLock)
            {
                if (val < 0f) val = 0f;
                if (val > 1f) val = 1f;
                _progress = val;
                _progressMode = mode;
                if (!string.IsNullOrEmpty(msg))
                {
                    _statusLine = msg;
                    _statusIsSuccess = (mode == 2);
                    _statusIsError = (mode == 3);
                }
            }
        }

        private bool[] CaptureSelection()
        {
            if (_info == null || _info.Mods == null) return null;
            bool[] sel = new bool[_info.Mods.Length];
            for (int i = 0; i < sel.Length; i++) sel[i] = _info.Mods[i].Selected;
            return sel;
        }

        private void RescanCurrentDirectory(bool autoDetectIfEmpty)
        {
            string path = (_info != null) ? _info.GameRoot : null;
            if (autoDetectIfEmpty || string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                string detected = GameScanner.AutoDetectGameDirectory();
                if (!string.IsNullOrEmpty(detected)) path = detected;
            }
            bool[] sel = CaptureSelection();
            Dictionary<string, byte[]> dlls;
            string ver;
            lock (_stateLock)
            {
                dlls = _activeDlls;
                ver = _activeVersion;
            }
            GameInstallInfo refreshed = GameScanner.Inspect(path, dlls, ver, sel);
            lock (_stateLock)
            {
                _info = refreshed;
            }
            UpdateInitialStatusMessage();
        }

        // ============================================================
        // BACKGROUND OPERATIONS (NON-BLOCKING)
        // ============================================================

        private void StartBackgroundUpdateCheck(bool userInitiated)
        {
            if (userInitiated)
            {
                lock (_stateLock)
                {
                    if (_busy) return;
                    _busy = true;
                }
                SetProgress(0.25f, 1, "Checking GitHub Releases for latest version...");
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                RemoteReleaseInfo rel = ReleaseManager.CheckLatestRelease();
                lock (_stateLock)
                {
                    _remoteInfo = rel;
                    if (userInitiated) _busy = false;
                }

                if (rel.OnlineOk)
                {
                    bool hasNewerInst = !string.IsNullOrEmpty(rel.NewerInstallerExeUrl);
                    if (hasNewerInst && (!_selfUpdatePromptDismissed || userInitiated))
                    {
                        SetProgress(userInitiated ? 1f : _progress, 2, "New installer v" + rel.NewerInstallerVersion + " available! Prompting self-update...");
                        _synth.PlaySuccessSfx();
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                if (!_folderModalOpen) _selfUpdateModalOpen = true;
                            });
                        }
                        catch { }
                    }
                    else if (rel.IsNewerThanBundled && !string.IsNullOrEmpty(rel.ZipDownloadUrl))
                    {
                        SetProgress(userInitiated ? 1f : _progress, 2, "New release " + rel.TagName + " available on GitHub!");
                        if (userInitiated) _synth.PlaySuccessSfx();
                    }
                    else if (userInitiated)
                    {
                        SetProgress(1f, 2, "Bundled v" + InstallerVersion.Current + " & installer v" + InstallerVersion.InstallerAppVersion + " are up to date!");
                        _synth.PlaySuccessSfx();
                    }
                }
                else if (userInitiated)
                {
                    SetProgress(0f, 3, "GitHub check failed (" + rel.ErrorMessage + "). Offline bundle ready.");
                    _synth.PlayErrorSfx();
                }
            });
        }

        private void StartInstallBepInEx()
        {
            string root;
            lock (_stateLock)
            {
                if (_busy) return;
                if (_info == null || !_info.IsValidGameDir)
                {
                    SetStatus("Select a valid Travellers Rest folder first!", false, true);
                    _synth.PlayErrorSfx();
                    return;
                }
                root = _info.GameRoot;
                _busy = true;
            }

            SetProgress(0.05f, 1, "Starting BepInEx " + ReleaseManager.BepInExVersion + " x64 install...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ReleaseManager.InstallBepInEx(root, delegate(float p, string m)
                    {
                        SetProgress(p, 1, m);
                    });

                    RescanCurrentDirectory(false);
                    SetProgress(1f, 2, "BepInEx " + ReleaseManager.BepInExVersion + " x64 installed! Now click INSTALL.");
                    _synth.PlaySuccessSfx();
                    BeginInvoke((MethodInvoker)delegate { SpawnCelebrationSparkles(290, 92, 26); });
                }
                catch (Exception ex)
                {
                    SetProgress(0f, 3, "BepInEx error: " + ex.Message);
                    _synth.PlayErrorSfx();
                }
                finally
                {
                    lock (_stateLock) { _busy = false; }
                }
            });
        }

        private void StartInstallOrUpdateMods()
        {
            GameInstallInfo snapshot;
            RemoteReleaseInfo remote;
            bool needFetch;
            lock (_stateLock)
            {
                if (_busy) return;
                snapshot = _info;
                remote = _remoteInfo;
                needFetch = remote != null && remote.OnlineOk && remote.IsNewerThanBundled
                    && !string.IsNullOrEmpty(remote.ZipDownloadUrl) && !_usingRemotePayload;

                if (snapshot == null || !snapshot.IsValidGameDir)
                {
                    SetStatus("Select a valid Travellers Rest folder first!", false, true);
                    _synth.PlayErrorSfx();
                    return;
                }
                if (!snapshot.HasBepInEx || !snapshot.BepInExIsX64)
                {
                    SetStatus("Install BepInEx x64 first (click GET BEPINEX above).", false, true);
                    _synth.PlayErrorSfx();
                    return;
                }
                _busy = true;
            }

            SetProgress(0.05f, 1, needFetch ? "Fetching latest release " + remote.TagName + "..." : "Preparing mod installation...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Dictionary<string, byte[]> dlls;
                    string ver;
                    lock (_stateLock)
                    {
                        dlls = _activeDlls;
                        ver = _activeVersion;
                    }

                    if (needFetch)
                    {
                        Dictionary<string, byte[]> downloaded = ReleaseManager.DownloadModZip(remote.ZipDownloadUrl, delegate(float p, string m)
                        {
                            SetProgress(p * 0.55f, 1, m);
                        });
                        lock (_stateLock)
                        {
                            _activeDlls = downloaded;
                            _activeVersion = remote.Version;
                            _usingRemotePayload = true;
                            dlls = downloaded;
                            ver = remote.Version;
                        }
                    }

                    float baseP = needFetch ? 0.55f : 0.05f;
                    float spanP = 1.0f - baseP;
                    int count = ReleaseManager.InstallSelectedMods(snapshot, dlls, delegate(float p, string m)
                    {
                        SetProgress(baseP + p * spanP, 1, m);
                    });

                    RescanCurrentDirectory(false);
                    SetProgress(1f, 2, "Installed & verified " + count + " mod(s) v" + ver + "! Auto-backup saved.");
                    _synth.PlaySuccessSfx();
                    BeginInvoke((MethodInvoker)delegate
                    {
                        SpawnCelebrationSparkles(186, 44, 24);
                        SpawnCelebrationSparkles(78, 208, 20);
                    });
                }
                catch (Exception ex)
                {
                    SetProgress(0f, 3, "Install failed: " + ex.Message);
                    _synth.PlayErrorSfx();
                }
                finally
                {
                    lock (_stateLock) { _busy = false; }
                }
            });
        }

        private void StartRestoreBackup()
        {
            GameInstallInfo snapshot;
            lock (_stateLock)
            {
                if (_busy) return;
                snapshot = _info;
                if (snapshot == null || !snapshot.IsValidGameDir || !snapshot.HasBackups)
                {
                    SetStatus("No backup available to restore.", false, true);
                    _synth.PlayErrorSfx();
                    return;
                }
                _busy = true;
            }

            SetProgress(0.3f, 1, "Restoring latest mod backup...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    int n = ReleaseManager.RestoreLatestBackup(snapshot);
                    RescanCurrentDirectory(false);
                    SetProgress(1f, 2, "Restored " + n + " mod file(s) from latest backup!");
                    _synth.PlaySuccessSfx();
                }
                catch (Exception ex)
                {
                    SetProgress(0f, 3, "Restore failed: " + ex.Message);
                    _synth.PlayErrorSfx();
                }
                finally
                {
                    lock (_stateLock) { _busy = false; }
                }
            });
        }

        private void StartUninstallMods()
        {
            GameInstallInfo snapshot;
            lock (_stateLock)
            {
                if (_busy) return;
                snapshot = _info;
                if (snapshot == null || !snapshot.IsValidGameDir)
                {
                    SetStatus("Select a valid game folder first.", false, true);
                    _synth.PlayErrorSfx();
                    return;
                }
                _busy = true;
            }

            SetProgress(0.35f, 1, "Backing up & removing TRTracker mods...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    int removed = ReleaseManager.UninstallMods(snapshot);
                    RescanCurrentDirectory(false);
                    if (removed > 0)
                    {
                        SetProgress(1f, 2, "Removed " + removed + " mod(s). Previous copy backed up.");
                        _synth.PlaySuccessSfx();
                    }
                    else
                    {
                        SetProgress(0f, 0, "No TRTracker mod DLLs were installed.");
                    }
                }
                catch (Exception ex)
                {
                    SetProgress(0f, 3, "Remove failed: " + ex.Message);
                    _synth.PlayErrorSfx();
                }
                finally
                {
                    lock (_stateLock) { _busy = false; }
                }
            });
        }

        private void LaunchGame()
        {
            GameInstallInfo snapshot;
            lock (_stateLock) { snapshot = _info; }
            if (snapshot == null || !snapshot.IsValidGameDir)
            {
                SetStatus("Locate Travellers Rest before launching.", false, true);
                _synth.PlayErrorSfx();
                return;
            }
            if (GameScanner.IsTravellersRestRunning())
            {
                SetStatus("Travellers Rest is already running!", false, false);
                return;
            }
            try
            {
                string exe = Path.Combine(snapshot.GameRoot, "TravellersRest.exe");
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                psi.WorkingDirectory = snapshot.GameRoot;
                Process.Start(psi);
                _synth.PlaySuccessSfx();
                SetStatus("Launching Travellers Rest... Enjoy the tavern!", true, false);
            }
            catch (Exception ex)
            {
                SetStatus("Launch error: " + ex.Message, false, true);
                _synth.PlayErrorSfx();
            }
        }

        private void StartInstallerSelfUpdate()
        {
            RemoteReleaseInfo remote;
            lock (_stateLock)
            {
                if (_busy) return;
                remote = _remoteInfo;
                if (remote == null || string.IsNullOrEmpty(remote.NewerInstallerExeUrl))
                {
                    SetStatus("No newer installer update found on GitHub.", false, false);
                    return;
                }
                _busy = true;
            }

            _selfUpdateModalOpen = false;
            string currentExe = Application.ExecutablePath;
            bool muted = _synth.IsMuted;
            int selfPid = Process.GetCurrentProcess().Id;

            SetProgress(0.05f, 1, "Updating installer to v" + remote.NewerInstallerVersion + "...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string stagedExe = ReleaseManager.StageInstallerSelfUpdate(remote, currentExe, delegate(float p, string m)
                    {
                        SetProgress(p, 1, m);
                    });

                    _synth.PlaySuccessSfx();
                    string targetName = Path.GetFileName(currentExe);
                    string applyArgs = "--apply-update \"" + targetName + "\" " + selfPid + (muted ? " --mute" : "");
                    ProcessStartInfo psi = new ProcessStartInfo(stagedExe, applyArgs);
                    psi.WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(currentExe));
                    psi.UseShellExecute = false;
                    Process.Start(psi);

                    BeginInvoke((MethodInvoker)delegate { Close(); });
                }
                catch (Exception ex)
                {
                    lock (_stateLock) { _busy = false; }
                    SetProgress(0f, 3, "Self-update failed: " + ex.Message);
                    _synth.PlayErrorSfx();
                }
            });
        }

        // ============================================================
        // BUILT-IN 8-BIT PIXEL FOLDER PICKER (ZERO NATIVE DIALOGS)
        // ============================================================

        private void OpenFolderModal()
        {
            List<string> drives = new List<string>();
            try
            {
                DriveInfo[] all = DriveInfo.GetDrives();
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].IsReady && (all[i].DriveType == DriveType.Fixed || all[i].DriveType == DriveType.Removable))
                    {
                        drives.Add(all[i].RootDirectory.FullName);
                    }
                }
            }
            catch { }
            if (drives.Count == 0) drives.Add(@"C:\");
            _folderDrives = drives.ToArray();

            string start = (_info != null && !string.IsNullOrEmpty(_info.GameRoot) && Directory.Exists(_info.GameRoot))
                ? _info.GameRoot
                : _folderDrives[0];

            NavigateFolderModal(start);
            _folderModalOpen = true;
            _synth.PlayClickSfx();
        }

        private void NavigateFolderModal(string path)
        {
            try
            {
                string full = Path.GetFullPath(path);
                if (!Directory.Exists(full)) return;
                _folderCurDir = full;
                _folderEntries.Clear();
                _folderScroll = 0;
                _folderSelectedIdx = -1;

                string[] subDirs = Directory.GetDirectories(full);
                Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    string d = subDirs[i];
                    string name = Path.GetFileName(d);
                    if (string.IsNullOrEmpty(name)) continue;
                    // Skip hidden system junctions like $Recycle.Bin / System Volume Information
                    if (name.StartsWith("$") || string.Equals(name, "System Volume Information", StringComparison.OrdinalIgnoreCase)) continue;

                    FolderEntry fe = new FolderEntry();
                    fe.Name = name;
                    fe.FullPath = d;
                    fe.IsGameDir = File.Exists(Path.Combine(d, "TravellersRest.exe"))
                        || File.Exists(Path.Combine(d, @"Windows\TravellersRest.exe"));
                    _folderEntries.Add(fe);
                }
            }
            catch { }
        }

        private void ConfirmFolderModalSelection()
        {
            string chosen = _folderCurDir;
            if (_folderSelectedIdx >= 0 && _folderSelectedIdx < _folderEntries.Count)
            {
                string candidate = _folderEntries[_folderSelectedIdx].FullPath;
                if (GameScanner.NormalizeGameRoot(candidate) != null)
                {
                    chosen = candidate;
                }
                else if (GameScanner.NormalizeGameRoot(_folderCurDir) == null)
                {
                    chosen = candidate;
                }
            }

            _folderModalOpen = false;
            bool[] sel = CaptureSelection();
            Dictionary<string, byte[]> dlls;
            string ver;
            lock (_stateLock)
            {
                dlls = _activeDlls;
                ver = _activeVersion;
            }
            GameInstallInfo refreshed = GameScanner.Inspect(chosen, dlls, ver, sel);
            lock (_stateLock)
            {
                _info = refreshed;
            }
            UpdateInitialStatusMessage();
            if (refreshed.IsValidGameDir) _synth.PlaySuccessSfx();
            else _synth.PlayErrorSfx();
        }

        // ============================================================
        // ANIMATION LOOP (~33 FPS)
        // ============================================================

        private void OnAnimationTick(object sender, EventArgs e)
        {
            _tick++;

            // Demoscene scrolling marquee
            _marqueeX--;
            int marqueePx = PixelAssets.MeasureText(MarqueeText, 1);
            if (_marqueeX < -marqueePx) _marqueeX = VW;

            // Smooth 4-channel EQ levels (with gentle fallback idle pulse in screenshot mode)
            for (int c = 0; c < 4; c++)
            {
                float target = _synth.ChannelLevels[c];
                if (!string.IsNullOrEmpty(_screenshotPath) && !_synth.IsMuted && target < 0.05f)
                {
                    target = 0.25f + 0.55f * (float)Math.Abs(Math.Sin(_tick * 0.22 + c * 1.1));
                }
                else if (!string.IsNullOrEmpty(_screenshotPath) && _synth.IsMuted)
                {
                    // Show gentle retro visualizer preview during automated screenshot capture
                    target = 0.22f + 0.58f * (float)Math.Abs(Math.Sin(_tick * 0.25 + c * 1.25));
                }
                if (target > _eqSmooth[c]) _eqSmooth[c] = target;
                else _eqSmooth[c] = _eqSmooth[c] * 0.80f + target * 0.20f;
            }

            // Update floating tavern dust motes
            for (int i = 0; i < _motes.Length; i++)
            {
                _motes[i].X += _motes[i].Vx + (float)Math.Sin((_tick + _motes[i].Phase) * 0.06) * 0.07f;
                _motes[i].Y += _motes[i].Vy;
                if (_motes[i].Y < 20f)
                {
                    _motes[i].Y = VH - 18f;
                    _motes[i].X = _rng.Next(6, VW - 6);
                }
                if (_motes[i].X < 4f) _motes[i].X = VW - 5f;
                if (_motes[i].X > VW - 5f) _motes[i].X = 4f;
            }

            // Update hearth rising embers
            for (int i = 0; i < _embers.Length; i++)
            {
                _embers[i].Life++;
                _embers[i].X += _embers[i].Vx + (float)Math.Sin((_tick + i * 7) * 0.18) * 0.14f;
                _embers[i].Y += _embers[i].Vy;
                if (_embers[i].Life >= _embers[i].MaxLife || _embers[i].Y < 22f)
                {
                    RespawnEmber(ref _embers[i], false);
                }
            }

            // Update mug foam bubbles
            for (int i = 0; i < _bubbles.Length; i++)
            {
                _bubbles[i].Life++;
                _bubbles[i].Y += _bubbles[i].Vy;
                if (_bubbles[i].Life >= _bubbles[i].MaxLife || _bubbles[i].Y < 21f)
                {
                    RespawnBubble(ref _bubbles[i], false);
                }
            }

            // Update celebration sparkles
            for (int i = _sparkles.Count - 1; i >= 0; i--)
            {
                SparkleParticle sp = _sparkles[i];
                sp.Life++;
                sp.X += sp.Vx;
                sp.Y += sp.Vy;
                sp.Vy += 0.065f;
                if (sp.Life >= sp.MaxLife) _sparkles.RemoveAt(i);
                else _sparkles[i] = sp;
            }

            RenderFrame();
            Invalidate();

            // Automated visual verification screenshot mode
            if (_screenshotFramesRemaining > 0)
            {
                _screenshotFramesRemaining--;
                if (_screenshotFramesRemaining == 0)
                {
                    SaveScaledScreenshot(_screenshotPath);
                    Close();
                }
            }
        }

        private void SaveScaledScreenshot(string outPath)
        {
            try
            {
                string dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using (Bitmap scaled = new Bitmap(VW * PixelScale, VH * PixelScale, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(scaled))
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(_fb.Bitmap, 0, 0, scaled.Width, scaled.Height);
                    scaled.Save(outPath, ImageFormat.Png);
                }
            }
            catch { }
        }

        // ============================================================
        // PIXEL RENDERING PIPELINE
        // ============================================================

        private void RenderFrame()
        {
            GameInstallInfo info;
            RemoteReleaseInfo remote;
            bool busy;
            float prog;
            int progMode;
            string status;
            bool isSucc, isErr;
            string activeVer;
            bool usingRemote;

            lock (_stateLock)
            {
                info = _info;
                remote = _remoteInfo;
                busy = _busy;
                prog = _progress;
                progMode = _progressMode;
                status = _statusLine;
                isSucc = _statusIsSuccess;
                isErr = _statusIsError;
                activeVer = _activeVersion;
                usingRemote = _usingRemotePayload;
            }

            // 1. Tavern oak wood plank background + riveted brass outer frame
            _fb.FillWoodPlanks(0, 0, VW, VH, PixelAssets.WoodDark, PixelAssets.WoodDeepest, PixelAssets.WoodMid, 12);

            // Drifting golden dust motes across the wood backdrop
            for (int i = 0; i < _motes.Length; i++)
            {
                int pulse = (int)(70 + 65 * Math.Sin((_tick + _motes[i].Phase) * 0.12));
                _fb.BlendPixel((int)_motes[i].X, (int)_motes[i].Y, 255, 224, 130, pulse);
            }

            // Outer carved frame border + brass corner rivets
            _fb.DrawRect(0, 0, VW, VH, PixelAssets.WoodDeepest);
            _fb.DrawRect(1, 1, VW - 2, VH - 2, PixelAssets.BrassDark);
            DrawRivet(4, 259);
            DrawRivet(VW - 6, 259);

            // 2. Custom 8-bit Title Bar
            RenderTitleBar(remote, busy);

            // 3. Hero Tavern Banner (Foaming Mug + Animated Hearth + Title)
            RenderHeroBanner(remote, activeVer, usingRemote);

            // 4. Game Directory & Environment Panel
            RenderEnvironmentPanel(info, activeVer, busy);

            // 5. Mod Selection Table (5 plugins)
            RenderModTable(info, activeVer);

            // 6. Action Buttons Row
            RenderActionButtons(info, remote, busy, usingRemote);

            // 7. Animated Pixel Progress Bar & Status Console
            RenderProgressConsole(info, prog, progMode, status, isSucc, isErr);

            // 8. Demoscene Scrolling Marquee Rail
            RenderMarqueeRail();

            // 9. Celebratory Pixel Sparkles (overlay)
            for (int i = 0; i < _sparkles.Count; i++)
            {
                SparkleParticle sp = _sparkles[i];
                int sx = (int)sp.X;
                int sy = (int)sp.Y;
                _fb.SetPixel(sx, sy, sp.Color);
                if (sp.Life < sp.MaxLife / 2)
                {
                    _fb.SetPixel(sx - 1, sy, PixelAssets.GoldPale);
                    _fb.SetPixel(sx + 1, sy, PixelAssets.GoldPale);
                    _fb.SetPixel(sx, sy - 1, PixelAssets.GoldPale);
                    _fb.SetPixel(sx, sy + 1, PixelAssets.GoldPale);
                }
            }

            // 10. Optional 8-bit Pixel Folder Browser or Self-Update Modal Overlay
            if (_folderModalOpen)
            {
                RenderFolderModal();
            }
            else if (_selfUpdateModalOpen)
            {
                RenderSelfUpdateModal(remote);
            }
        }

        private void DrawRivet(int x, int y)
        {
            _fb.FillRect(x, y, 2, 2, PixelAssets.BrassMid);
            _fb.SetPixel(x, y, PixelAssets.GoldBright);
        }

        private void RenderTitleBar(RemoteReleaseInfo remote, bool busy)
        {
            _fb.FillRect(2, 2, VW - 4, 16, PixelAssets.WoodMid);
            _fb.FillRect(2, 2, VW - 4, 1, PixelAssets.WoodHighlight);
            _fb.FillRect(2, 17, VW - 4, 1, PixelAssets.WoodDeepest);
            _fb.FillRect(2, 18, VW - 4, 1, PixelAssets.BrassDark);

            // Tiny blinking hearth lantern pixel indicator
            int lanternCol = ((_tick / 12) % 2 == 0) ? PixelAssets.GoldBright : PixelAssets.AmberBright;
            _fb.FillRect(6, 7, 4, 5, PixelAssets.BrassDark);
            _fb.FillRect(7, 8, 2, 3, lanternCol);

            PixelAssets.DrawText(_fb, "TRTRACKER 8-BIT INSTALLER", 14, 7, PixelAssets.GoldBright, 1, true);
            PixelAssets.DrawText(_fb, "v" + InstallerVersion.InstallerAppVersion, 170, 7, PixelAssets.MutedText, 1, true);

            if (remote != null && !string.IsNullOrEmpty(remote.NewerInstallerExeUrl))
            {
                DrawRetroButton(RectBtnSelfUpd, "APP UPD!", "selfupd", !busy, 2);
            }

            // 4-channel live chiptune EQ box (x=264..312, y=4..15)
            _fb.DrawBevelPanel(264, 4, 48, 12, PixelAssets.PanelInset, PixelAssets.WoodDeepest, PixelAssets.WoodDark, PixelAssets.WoodLight);
            int[] eqCols = new int[]
            {
                PixelAssets.GoldBright,
                PixelAssets.AmberBright,
                PixelAssets.GreenBright,
                PixelAssets.CyanBright
            };
            for (int c = 0; c < 4; c++)
            {
                int bx = 268 + c * 10;
                int bars = (int)Math.Round(_eqSmooth[c] * 4.0f);
                if (bars > 4) bars = 4;
                for (int b = 0; b < 4; b++)
                {
                    int by = 13 - b * 2;
                    int col = (b < bars) ? eqCols[c] : PixelAssets.WoodDark;
                    _fb.FillRect(bx, by, 7, 1, col);
                }
            }

            // Mute button
            DrawSmallTitleButton(RectBtnMute, "mute", false);
            int mOff = (_pressedId == "mute") ? 1 : 0;
            _fb.DrawSprite(_synth.IsMuted ? PixelAssets.SpeakerOffIcon : PixelAssets.SpeakerOnIcon,
                PixelAssets.TavernPalette, RectBtnMute.X + 5 + mOff, RectBtnMute.Y + 2 + mOff, 1);

            // Minimize button
            DrawSmallTitleButton(RectBtnMin, "min", false);
            int minOff = (_pressedId == "min") ? 1 : 0;
            _fb.FillRect(RectBtnMin.X + 4 + minOff, RectBtnMin.Y + 8 + minOff, 8, 2, PixelAssets.CreamText);

            // Close button
            DrawSmallTitleButton(RectBtnClose, "close", true);
            int cOff = (_pressedId == "close") ? 1 : 0;
            int xCol = (_hoveredId == "close") ? PixelAssets.GoldPale : PixelAssets.CreamText;
            for (int d = 0; d < 6; d++)
            {
                _fb.SetPixel(RectBtnClose.X + 5 + d + cOff, RectBtnClose.Y + 3 + d + cOff, xCol);
                _fb.SetPixel(RectBtnClose.X + 10 - d + cOff, RectBtnClose.Y + 3 + d + cOff, xCol);
            }
        }

        private void DrawSmallTitleButton(Rectangle r, string id, bool danger)
        {
            bool modalOpen = _folderModalOpen || _selfUpdateModalOpen;
            bool hov = !modalOpen && _hoveredId == id;
            bool prs = !modalOpen && _pressedId == id;
            int fill = danger
                ? (hov ? PixelAssets.RedBright : PixelAssets.RedDark)
                : (hov ? PixelAssets.WoodHighlight : PixelAssets.WoodLight);
            int top = prs ? PixelAssets.WoodDeepest : (danger ? PixelAssets.AmberBright : PixelAssets.BrassMid);
            int bot = prs ? PixelAssets.WoodHighlight : PixelAssets.WoodDeepest;
            _fb.DrawBevelPanel(r.X, r.Y, r.Width, r.Height, fill, PixelAssets.WoodDeepest, top, bot);
        }

        private void RenderHeroBanner(RemoteReleaseInfo remote, string activeVer, bool usingRemote)
        {
            _fb.DrawBevelPanel(8, 21, 364, 40, PixelAssets.PanelBg, PixelAssets.WoodDeepest, PixelAssets.BrassDark, PixelAssets.WoodLight);

            // Warm animated radial glows inside the tavern banner
            int hearthPulse = 36 + (int)(12 * Math.Sin(_tick * 0.35)) + ((_tick % 7 == 0) ? 8 : 0);
            _fb.AddGlowCircle(342, 43, 36, 255, 128, 30, hearthPulse);
            _fb.AddGlowCircle(32, 42, 24, 250, 194, 76, 24);

            // Re-stamp banner border cleanly so glows never bleed outside
            _fb.DrawRect(8, 21, 364, 40, PixelAssets.WoodDeepest);
            _fb.DrawRect(9, 22, 362, 38, PixelAssets.BrassDark);

            // Left animated Foaming Tavern Mug (16x16 @ 2x = 32x32)
            int mugFrame = (_tick / 8) % PixelAssets.MugFrames.Length;
            _fb.DrawSprite(PixelAssets.MugFrames[mugFrame], PixelAssets.TavernPalette, 16, 25, 2);

            // Rising foam bubbles above mug
            for (int i = 0; i < _bubbles.Length; i++)
            {
                int bx = (int)_bubbles[i].X;
                int by = (int)_bubbles[i].Y;
                if (by >= 23 && by <= 30)
                {
                    int col = (_bubbles[i].Life < _bubbles[i].MaxLife / 2) ? PixelAssets.GoldPale : PixelAssets.CreamText;
                    _fb.SetPixel(bx, by, col);
                }
            }

            // Right animated Cozy Stone Hearth (20x16 @ 2x = 40x32)
            int hearthFrame = (_tick / 5) % PixelAssets.HearthFrames.Length;
            _fb.DrawSprite(PixelAssets.HearthFrames[hearthFrame], PixelAssets.TavernPalette, 324, 25, 2);

            // Rising glowing hearth embers (gold -> orange -> red)
            for (int i = 0; i < _embers.Length; i++)
            {
                int ex = (int)_embers[i].X;
                int ey = (int)_embers[i].Y;
                if (ex <= 325 || ex >= 362 || ey <= 22 || ey >= 58) continue;
                float ratio = (float)_embers[i].Life / (float)_embers[i].MaxLife;
                int col = ratio < 0.35f ? PixelAssets.GoldPale : (ratio < 0.7f ? PixelAssets.AmberBright : PixelAssets.RedBright);
                _fb.SetPixel(ex, ey, col);
                if (ratio < 0.45f)
                {
                    _fb.BlendPixel(ex, ey + 1, 255, 140, 30, 150);
                }
            }

            // Center title text
            string title = "TRAVELLERS REST";
            int tw = PixelAssets.MeasureText(title, 2);
            int tx = 186 - tw / 2;
            PixelAssets.DrawText(_fb, title, tx, 24, PixelAssets.GoldBright, 2, true);
            // Subtle pale gold shimmer across top row of title every few seconds
            int shimmer = (_tick * 3) % 240;
            if (shimmer < tw)
            {
                _fb.BlendPixel(tx + shimmer, 24, 255, 255, 240, 140);
                _fb.BlendPixel(tx + shimmer + 1, 25, 255, 255, 240, 140);
            }

            // Subtitle line 1 (GitHub update status)
            string sub1;
            int sub1Col;
            if (remote == null || !remote.Checked)
            {
                sub1 = "MOD SUITE v" + activeVer + " * STANDALONE BUNDLE";
                sub1Col = PixelAssets.CreamText;
            }
            else if (remote.OnlineOk && remote.IsNewerThanBundled && !usingRemote)
            {
                sub1 = "NEW RELEASE " + remote.TagName + " READY ON GITHUB!";
                sub1Col = ((_tick / 10) % 2 == 0) ? PixelAssets.GoldBright : PixelAssets.GreenBright;
            }
            else if (remote.OnlineOk)
            {
                sub1 = "MOD SUITE v" + activeVer + " * LATEST ON GITHUB";
                sub1Col = PixelAssets.GreenBright;
            }
            else
            {
                sub1 = "MOD SUITE v" + activeVer + " * OFFLINE BUNDLE";
                sub1Col = PixelAssets.MutedText;
            }
            int s1w = PixelAssets.MeasureText(sub1, 1);
            PixelAssets.DrawText(_fb, sub1, 186 - s1w / 2, 41, sub1Col, 1, true);

            // Subtitle line 2 (game compatibility)
            string sub2 = "FOR GAME v" + InstallerVersion.SupportedGameVersion + " * 5 BEPINEX PLUGINS";
            int s2w = PixelAssets.MeasureText(sub2, 1);
            PixelAssets.DrawText(_fb, sub2, 186 - s2w / 2, 50, PixelAssets.MutedText, 1, true);
        }

        private void RenderEnvironmentPanel(GameInstallInfo info, string activeVer, bool busy)
        {
            _fb.DrawBevelPanel(8, 65, 364, 38, PixelAssets.PanelBg, PixelAssets.WoodDeepest, PixelAssets.WoodLight, PixelAssets.WoodDeepest);

            // Row 1: Game directory path box + SCAN + BROWSE
            PixelAssets.DrawText(_fb, "GAME:", 14, 72, PixelAssets.GoldPale, 1, true);
            _fb.DrawBevelPanel(46, 69, 224, 13, PixelAssets.PanelInset, PixelAssets.WoodDeepest, PixelAssets.WoodDark, PixelAssets.WoodMid);

            string pathDisp;
            int pathCol;
            if (info != null && info.IsValidGameDir)
            {
                pathDisp = TruncateMiddle(info.GameRoot, 35);
                pathCol = PixelAssets.CreamText;
            }
            else if (info != null && !string.IsNullOrEmpty(info.GameRoot))
            {
                pathDisp = TruncateMiddle(info.GameRoot, 35);
                pathCol = PixelAssets.RedBright;
            }
            else
            {
                pathDisp = "NOT FOUND - CLICK BROWSE";
                pathCol = PixelAssets.AmberBright;
            }
            PixelAssets.DrawTextClipped(_fb, pathDisp, 50, 72, 49, 218, pathCol, 1, false);

            DrawRetroButton(RectBtnScan, "SCAN", "scan", !busy, 0);
            DrawRetroButton(RectBtnBrowse, "BROWSE", "browse", !busy, 0);

            // Row 2: Detected Game Version + BepInEx x64 status
            PixelAssets.DrawText(_fb, "VER:", 14, 89, PixelAssets.MutedText, 1, true);
            string gVer = (info != null && !string.IsNullOrEmpty(info.GameVersion)) ? info.GameVersion : "NONE";
            int gVerCol = (info != null && info.IsValidGameDir) ? PixelAssets.GreenBright : PixelAssets.RedBright;
            PixelAssets.DrawText(_fb, gVer, 40, 89, gVerCol, 1, true);

            if (info == null || !info.IsValidGameDir)
            {
                PixelAssets.DrawText(_fb, "BEPINEX: WAITING FOR GAME DIR", 118, 89, PixelAssets.MutedText, 1, true);
            }
            else if (!info.HasBepInEx)
            {
                PixelAssets.DrawText(_fb, "BEPINEX: MISSING!", 118, 89, PixelAssets.AmberBright, 1, true);
                DrawRetroButton(RectBtnBepInEx, "GET BEPINEX", "bepinex", !busy, 2);
            }
            else if (!info.BepInExIsX64)
            {
                PixelAssets.DrawText(_fb, "BEPINEX: x86 (NEED x64)", 118, 89, PixelAssets.RedBright, 1, true);
                DrawRetroButton(RectBtnBepInEx, "GET x64", "bepinex", !busy, 2);
            }
            else
            {
                // Crisp emerald checkmark + status
                DrawMiniCheck(118, 89, PixelAssets.GreenBright);
                PixelAssets.DrawText(_fb, "BEPINEX x64 OK", 128, 89, PixelAssets.GreenBright, 1, true);

                string rightText;
                int rightCol;
                if (info.IsGameRunning)
                {
                    rightText = "CLOSE GAME FIRST!";
                    rightCol = ((_tick / 8) % 2 == 0) ? PixelAssets.RedBright : PixelAssets.AmberBright;
                }
                else if (info.HasBackups)
                {
                    rightText = "BACKUP: READY";
                    rightCol = PixelAssets.CyanBright;
                }
                else
                {
                    rightText = "BUNDLE: v" + activeVer;
                    rightCol = PixelAssets.GoldPale;
                }
                int rw = PixelAssets.MeasureText(rightText, 1);
                PixelAssets.DrawText(_fb, rightText, 366 - rw, 89, rightCol, 1, true);
            }
        }

        private void RenderModTable(GameInstallInfo info, string activeVer)
        {
            _fb.DrawBevelPanel(8, 107, 364, 89, PixelAssets.PanelBg, PixelAssets.WoodDeepest, PixelAssets.WoodLight, PixelAssets.WoodDeepest);

            // Header bar
            _fb.FillRect(10, 109, 360, 11, PixelAssets.PanelInset);
            _fb.FillRect(10, 120, 360, 1, PixelAssets.BrassDark);
            PixelAssets.DrawText(_fb, "MOD SUITE", 14, 111, PixelAssets.GoldPale, 1, false);

            // Clickable [ALL] toggle pill
            bool allSel = true;
            if (info != null && info.Mods != null)
            {
                for (int i = 0; i < info.Mods.Length; i++)
                {
                    if (!info.Mods[i].Selected) { allSel = false; break; }
                }
            }
            bool allHov = !_folderModalOpen && _hoveredId == "all";
            _fb.DrawRect(RectBtnSelectAll.X, RectBtnSelectAll.Y, RectBtnSelectAll.Width, RectBtnSelectAll.Height,
                allHov ? PixelAssets.GoldBright : PixelAssets.BrassDark);
            string allLbl = allSel ? "ALL" : "NONE";
            int aw = PixelAssets.MeasureText(allLbl, 1);
            PixelAssets.DrawText(_fb, allLbl, RectBtnSelectAll.X + (RectBtnSelectAll.Width - aw) / 2, RectBtnSelectAll.Y + 1,
                allHov ? PixelAssets.GoldBright : PixelAssets.MutedText, 1, false);

            PixelAssets.DrawText(_fb, "KEY", 118, 111, PixelAssets.MutedText, 1, false);
            PixelAssets.DrawText(_fb, "INSTALLED", 150, 111, PixelAssets.MutedText, 1, false);
            PixelAssets.DrawText(_fb, "TARGET", 220, 111, PixelAssets.MutedText, 1, false);
            PixelAssets.DrawText(_fb, "STATUS", 312, 111, PixelAssets.MutedText, 1, false);

            if (info == null || info.Mods == null) return;

            for (int i = 0; i < info.Mods.Length; i++)
            {
                ModAuditEntry entry = info.Mods[i];
                int ry = 122 + i * 14;
                string rowId = "mod_" + i;
                bool hov = !_folderModalOpen && _hoveredId == rowId;

                int rowBg = hov
                    ? PixelAssets.WoodMid
                    : ((i % 2 == 0) ? PixelAssets.PanelBg : PixelBuffer.Rgb(26, 16, 10));
                _fb.FillRect(10, ry, 360, 14, rowBg);
                if (hov)
                {
                    _fb.FillRect(10, ry, 2, 14, PixelAssets.GoldBright);
                }

                // Pixel Checkbox (8x8)
                int cbX = 15;
                int cbY = ry + 3;
                _fb.DrawBevelPanel(cbX, cbY, 8, 8, PixelAssets.PanelInset,
                    entry.Selected ? PixelAssets.BrassMid : PixelAssets.WoodLight,
                    PixelAssets.WoodDeepest, PixelAssets.WoodMid);
                if (entry.Selected)
                {
                    DrawMiniCheck(cbX + 1, cbY + 1, PixelAssets.GreenBright);
                }

                // Custom 9x9 Mod Icon Sprite
                _fb.DrawSprite(PixelAssets.ModIcons[entry.Spec.IconIndex], PixelAssets.TavernPalette, 27, ry + 2, 1);

                // Mod Name + Hotkey
                int nameCol = entry.Selected ? PixelAssets.CreamText : PixelAssets.MutedText;
                PixelAssets.DrawText(_fb, entry.Spec.DisplayName, 40, ry + 3, nameCol, 1, true);
                PixelAssets.DrawText(_fb, "[" + entry.Spec.Hotkey + "]", 115, ry + 3,
                    entry.Selected ? PixelAssets.GoldBright : PixelAssets.MutedText, 1, false);

                // Installed version -> Target version
                string instStr = entry.Installed
                    ? (string.IsNullOrEmpty(entry.InstalledVersion) ? "v?.?.?" : "v" + entry.InstalledVersion)
                    : "NONE";
                int instCol = entry.Installed ? PixelAssets.CreamText : PixelAssets.MutedText;
                PixelAssets.DrawText(_fb, instStr, 152, ry + 3, instCol, 1, false);
                PixelAssets.DrawText(_fb, "\u2192", 204, ry + 3, PixelAssets.BrassMid, 1, false);
                PixelAssets.DrawText(_fb, "v" + activeVer, 218, ry + 3, PixelAssets.GoldPale, 1, false);

                // Status badge pill
                string badge;
                int badgeBg;
                int badgeFg;
                switch (entry.State)
                {
                    case ModInstallState.UpToDate:
                        badge = "UP TO DATE";
                        badgeBg = PixelAssets.GreenDark;
                        badgeFg = PixelAssets.GreenBright;
                        break;
                    case ModInstallState.UpdateAvailable:
                        badge = "UPDATE!";
                        badgeBg = PixelBuffer.Rgb(106, 62, 12);
                        badgeFg = PixelAssets.AmberBright;
                        break;
                    case ModInstallState.Modified:
                        badge = "CUSTOM";
                        badgeBg = PixelBuffer.Rgb(98, 56, 18);
                        badgeFg = PixelAssets.GoldBright;
                        break;
                    default:
                        badge = "NEW MOD";
                        badgeBg = PixelBuffer.Rgb(22, 66, 86);
                        badgeFg = PixelAssets.CyanBright;
                        break;
                }

                int bx = 294;
                int bw = 70;
                _fb.FillRect(bx, ry + 1, bw, 11, badgeBg);
                _fb.DrawRect(bx, ry + 1, bw, 11, badgeFg);
                int bTextW = PixelAssets.MeasureText(badge, 1);
                PixelAssets.DrawText(_fb, badge, bx + (bw - bTextW) / 2, ry + 3, badgeFg, 1, false);
            }
        }

        private void RenderActionButtons(GameInstallInfo info, RemoteReleaseInfo remote, bool busy, bool usingRemote)
        {
            bool valid = info != null && info.IsValidGameDir;
            bool canInstall = !busy && valid && info.HasBepInEx && info.BepInExIsX64 && !info.IsGameRunning;

            bool hasNewerOnline = remote != null && remote.OnlineOk && remote.IsNewerThanBundled
                && !string.IsNullOrEmpty(remote.ZipDownloadUrl) && !usingRemote;

            bool anyNeedsInstall = false;
            if (info != null && info.Mods != null)
            {
                for (int i = 0; i < info.Mods.Length; i++)
                {
                    if (info.Mods[i].Selected && info.Mods[i].State != ModInstallState.UpToDate)
                    {
                        anyNeedsInstall = true;
                        break;
                    }
                }
            }

            string installLabel;
            if (busy) installLabel = "WORKING...";
            else if (hasNewerOnline) installLabel = "GET & INSTALL " + remote.TagName;
            else if (anyNeedsInstall) installLabel = "INSTALL / UPDATE";
            else installLabel = "REINSTALL MODS";

            DrawRetroButton(RectBtnInstall, installLabel, "install", canInstall, hasNewerOnline ? 2 : 1);
            DrawRetroButton(RectBtnCheckUpd, "CHECK UPD", "checkupd", !busy, 0);
            DrawRetroButton(RectBtnRestore, "RESTORE", "restore", !busy && valid && info.HasBackups && !info.IsGameRunning, 0);
            DrawRetroButton(RectBtnUninstall, "REMOVE", "uninstall", !busy && valid && !info.IsGameRunning, 3);
            DrawRetroButton(RectBtnPlay, "PLAY", "play", !busy && valid && !info.IsGameRunning, 1);
        }

        private void RenderProgressConsole(GameInstallInfo info, float prog, int progMode, string status, bool isSucc, bool isErr)
        {
            _fb.DrawBevelPanel(8, 222, 364, 33, PixelAssets.PanelInset, PixelAssets.WoodDeepest, PixelAssets.WoodMid, PixelAssets.WoodLight);

            // Progress bar track
            int px = 13, py = 226, pw = 354, ph = 9;
            _fb.FillRect(px, py, pw, ph, PixelAssets.WoodDeepest);
            _fb.DrawRect(px, py, pw, ph, PixelAssets.BrassDark);

            int fillW = (int)Math.Round((pw - 2) * prog);
            if (fillW > 0)
            {
                int colA = progMode == 2 ? PixelAssets.GreenBright : (progMode == 3 ? PixelAssets.RedBright : PixelAssets.GoldBright);
                int colB = progMode == 2 ? PixelAssets.GreenDark : (progMode == 3 ? PixelAssets.RedDark : PixelAssets.AmberBright);
                int stripeShift = _tick / 2;
                for (int y = 0; y < ph - 2; y++)
                {
                    for (int x = 0; x < fillW; x++)
                    {
                        bool stripe = (((x - y + stripeShift) / 4) & 1) == 0;
                        _fb.SetPixel(px + 1 + x, py + 1 + y, stripe ? colA : colB);
                    }
                }
            }

            if (prog > 0.01f)
            {
                string pct = ((int)Math.Round(prog * 100f)) + "%";
                int pwText = PixelAssets.MeasureText(pct, 1);
                PixelAssets.DrawText(_fb, pct, px + (pw - pwText) / 2, py + 1, PixelAssets.GoldPale, 1, true);
            }

            // Status console line (shows hovered mod tooltip when idle!)
            string displayStatus = status;
            int statusCol = isErr ? PixelAssets.RedBright : (isSucc ? PixelAssets.GreenBright : PixelAssets.CreamText);

            if (!_folderModalOpen && _hoveredId.StartsWith("mod_") && info != null && info.Mods != null && progMode != 1)
            {
                int idx;
                if (int.TryParse(_hoveredId.Substring(4), out idx) && idx >= 0 && idx < info.Mods.Length)
                {
                    ModSpec sp = info.Mods[idx].Spec;
                    displayStatus = sp.DisplayName + " [" + sp.Hotkey + "]: " + sp.ShortDesc + " (click to toggle)";
                    statusCol = PixelAssets.GoldPale;
                }
            }

            // Blinking retro console cursor
            string prompt = ((_tick / 14) % 2 == 0) ? ">" : " ";
            PixelAssets.DrawText(_fb, prompt, 14, 240, PixelAssets.GoldBright, 1, false);
            PixelAssets.DrawTextClipped(_fb, displayStatus ?? string.Empty, 22, 240, 22, 344, statusCol, 1, false);
        }

        private void RenderMarqueeRail()
        {
            _fb.FillRect(2, 258, VW - 4, 1, PixelAssets.BrassDark);
            _fb.FillRect(2, 259, VW - 4, 14, PixelAssets.PanelInset);
            PixelAssets.DrawTextClipped(_fb, MarqueeText, _marqueeX, 262, 10, VW - 20, PixelAssets.BrassMid, 1, false);
        }

        private void RenderFolderModal()
        {
            // Dim backdrop
            _fb.FillRectAlpha(0, 0, VW, VH, 8, 5, 3, 190);

            _fb.DrawBevelPanel(RectModalBox.X, RectModalBox.Y, RectModalBox.Width, RectModalBox.Height,
                PixelAssets.WoodDark, PixelAssets.WoodDeepest, PixelAssets.BrassMid, PixelAssets.WoodDeepest);

            // Modal Header
            _fb.FillRect(RectModalBox.X + 2, RectModalBox.Y + 2, RectModalBox.Width - 4, 13, PixelAssets.WoodMid);
            PixelAssets.DrawText(_fb, "SELECT TRAVELLERS REST FOLDER", RectModalBox.X + 8, RectModalBox.Y + 5, PixelAssets.GoldBright, 1, true);
            DrawRetroButton(RectModalClose, "X", "m_close", true, 3);

            // Current path + UP button
            _fb.DrawBevelPanel(42, 48, 240, 13, PixelAssets.PanelInset, PixelAssets.WoodDeepest, PixelAssets.WoodDark, PixelAssets.WoodLight);
            PixelAssets.DrawTextClipped(_fb, TruncateMiddle(_folderCurDir ?? "", 38), 46, 51, 45, 234, PixelAssets.CreamText, 1, false);
            DrawRetroButton(RectModalUp, ".. UP", "m_up", true, 0);

            // Drive quick buttons
            for (int d = 0; d < _folderDrives.Length && d < 8; d++)
            {
                Rectangle dr = GetDriveButtonRect(d);
                bool active = !string.IsNullOrEmpty(_folderCurDir) && _folderCurDir.StartsWith(_folderDrives[d], StringComparison.OrdinalIgnoreCase);
                string lbl = _folderDrives[d].TrimEnd('\\');
                DrawRetroButton(dr, lbl, "m_drv_" + d, true, active ? 2 : 0);
            }

            // Directory list box
            _fb.DrawBevelPanel(RectModalList.X, RectModalList.Y, RectModalList.Width, RectModalList.Height,
                PixelAssets.PanelInset, PixelAssets.WoodDeepest, PixelAssets.WoodDark, PixelAssets.WoodMid);

            int visibleRows = 10;
            for (int row = 0; row < visibleRows; row++)
            {
                int idx = _folderScroll + row;
                if (idx >= _folderEntries.Count) break;
                FolderEntry fe = _folderEntries[idx];
                int ry = RectModalList.Y + 2 + row * 12;
                bool sel = idx == _folderSelectedIdx;
                bool hov = _hoveredId == ("m_row_" + row);

                if (sel) _fb.FillRect(RectModalList.X + 2, ry, RectModalList.Width - 4, 12, PixelAssets.BrassDark);
                else if (hov) _fb.FillRect(RectModalList.X + 2, ry, RectModalList.Width - 4, 12, PixelAssets.WoodMid);

                // Tiny 8-bit folder icon (7x5)
                int fx = RectModalList.X + 5;
                int fy = ry + 3;
                _fb.FillRect(fx, fy, 3, 1, PixelAssets.GoldBright);
                _fb.FillRect(fx, fy + 1, 7, 4, fe.IsGameDir ? PixelAssets.GreenBright : PixelAssets.BrassMid);

                int nameCol = fe.IsGameDir ? PixelAssets.GreenBright : (sel ? PixelAssets.GoldPale : PixelAssets.CreamText);
                int maxW = fe.IsGameDir ? 204 : 254;
                PixelAssets.DrawTextClipped(_fb, fe.Name, RectModalList.X + 16, ry + 2, RectModalList.X + 16, maxW, nameCol, 1, false);
                if (fe.IsGameDir)
                {
                    PixelAssets.DrawText(_fb, "[GAME!]", RectModalList.X + 226, ry + 2, PixelAssets.GreenBright, 1, false);
                }
            }

            if (_folderEntries.Count == 0)
            {
                PixelAssets.DrawText(_fb, "(No subfolders here)", RectModalList.X + 12, RectModalList.Y + 12, PixelAssets.MutedText, 1, false);
            }

            // Scroll up/down buttons + scrollbar track
            DrawRetroButton(RectModalScrollUp, "^", "m_scrup", _folderScroll > 0, 0);
            _fb.FillRect(323, 102, 15, 84, PixelAssets.PanelInset);
            _fb.DrawRect(323, 102, 15, 84, PixelAssets.WoodMid);
            if (_folderEntries.Count > visibleRows)
            {
                int maxScroll = _folderEntries.Count - visibleRows;
                int thumbH = Math.Max(12, (80 * visibleRows) / _folderEntries.Count);
                int thumbY = 104 + ((80 - thumbH) * _folderScroll) / maxScroll;
                _fb.FillRect(325, thumbY, 11, thumbH, PixelAssets.BrassMid);
            }
            DrawRetroButton(RectModalScrollDn, "v", "m_scrdn", _folderScroll + visibleRows < _folderEntries.Count, 0);

            // Bottom action buttons
            DrawRetroButton(RectModalOpen, "OPEN", "m_open", _folderSelectedIdx >= 0 && _folderSelectedIdx < _folderEntries.Count, 0);
            DrawRetroButton(RectModalSelect, "SELECT THIS FOLDER", "m_select", true, 1);
            DrawRetroButton(RectModalCancel, "CANCEL", "m_cancel", true, 0);
        }

        private void RenderSelfUpdateModal(RemoteReleaseInfo remote)
        {
            _fb.FillRectAlpha(0, 0, VW, VH, 8, 5, 3, 195);

            _fb.DrawBevelPanel(RectUpdModalBox.X, RectUpdModalBox.Y, RectUpdModalBox.Width, RectUpdModalBox.Height,
                PixelAssets.WoodDark, PixelAssets.WoodDeepest, PixelAssets.GoldBright, PixelAssets.WoodDeepest);

            _fb.FillRect(RectUpdModalBox.X + 2, RectUpdModalBox.Y + 2, RectUpdModalBox.Width - 4, 14, PixelAssets.WoodMid);
            PixelAssets.DrawText(_fb, "INSTALLER SELF-UPDATE READY!", RectUpdModalBox.X + 8, RectUpdModalBox.Y + 5, PixelAssets.GoldBright, 1, true);
            DrawRetroButton(RectUpdModalClose, "X", "u_close", true, 3);

            string newVer = (remote != null && !string.IsNullOrEmpty(remote.NewerInstallerVersion))
                ? remote.NewerInstallerVersion
                : "NEW";

            _fb.DrawBevelPanel(RectUpdModalBox.X + 10, RectUpdModalBox.Y + 22, RectUpdModalBox.Width - 20, 74,
                PixelAssets.PanelInset, PixelAssets.WoodDeepest, PixelAssets.WoodDark, PixelAssets.WoodMid);

            string line1 = "CURRENT APP: v" + InstallerVersion.InstallerAppVersion + "  \u2192  NEW: v" + newVer;
            int w1 = PixelAssets.MeasureText(line1, 1);
            PixelAssets.DrawText(_fb, line1, 190 - w1 / 2, RectUpdModalBox.Y + 32, PixelAssets.GreenBright, 1, true);

            string line2 = "UPDATE THIS INSTALLER IN-PLACE";
            int w2 = PixelAssets.MeasureText(line2, 1);
            PixelAssets.DrawText(_fb, line2, 190 - w2 / 2, RectUpdModalBox.Y + 48, PixelAssets.CreamText, 1, false);

            string line3 = "AND RESTART AUTOMATICALLY?";
            int w3 = PixelAssets.MeasureText(line3, 1);
            PixelAssets.DrawText(_fb, line3, 190 - w3 / 2, RectUpdModalBox.Y + 59, PixelAssets.CreamText, 1, false);

            string line4 = "(VERIFIES SHA-256 * NO BROWSER DOWNLOAD)";
            int w4 = PixelAssets.MeasureText(line4, 1);
            PixelAssets.DrawText(_fb, line4, 190 - w4 / 2, RectUpdModalBox.Y + 76, PixelAssets.GoldPale, 1, false);

            DrawRetroButton(RectUpdModalAccept, "UPDATE & RESTART", "u_accept", true, 2);
            DrawRetroButton(RectUpdModalLater, "LATER", "u_later", true, 0);
        }

        private Rectangle GetDriveButtonRect(int index)
        {
            return new Rectangle(42 + index * 32, 64, 29, 12);
        }

        /// <summary>
        /// Draws a crisp pixel-art beveled wooden/brass button.
        /// style: 0=wood, 1=emerald primary, 2=pulsing gold highlight, 3=red danger
        /// </summary>
        private void DrawRetroButton(Rectangle r, string label, string id, bool enabled, int style)
        {
            bool activeModal = _folderModalOpen
                ? id.StartsWith("m_")
                : (_selfUpdateModalOpen ? id.StartsWith("u_") : (!id.StartsWith("m_") && !id.StartsWith("u_")));
            bool hov = activeModal && enabled && _hoveredId == id;
            bool prs = activeModal && enabled && _pressedId == id;

            int fill, top, bot, textCol;
            if (!enabled)
            {
                fill = PixelAssets.PanelInset;
                top = PixelAssets.WoodDark;
                bot = PixelAssets.WoodDeepest;
                textCol = PixelAssets.WoodHighlight;
            }
            else if (style == 1) // Emerald primary
            {
                fill = hov ? PixelBuffer.Rgb(46, 122, 56) : PixelAssets.GreenDark;
                top = hov ? PixelAssets.GreenBright : PixelBuffer.Rgb(72, 168, 82);
                bot = PixelBuffer.Rgb(18, 48, 22);
                textCol = hov ? PixelAssets.GoldPale : PixelAssets.CreamText;
            }
            else if (style == 2) // Pulsing gold highlight
            {
                bool pulse = ((_tick / 10) % 2 == 0);
                fill = hov ? PixelAssets.BrassMid : PixelAssets.BrassDark;
                top = (hov || pulse) ? PixelAssets.GoldBright : PixelAssets.BrassMid;
                bot = PixelAssets.WoodDeepest;
                textCol = PixelAssets.GoldPale;
            }
            else if (style == 3) // Red danger
            {
                fill = hov ? PixelAssets.RedBright : PixelAssets.RedDark;
                top = hov ? PixelAssets.GoldPale : PixelBuffer.Rgb(166, 62, 54);
                bot = PixelAssets.WoodDeepest;
                textCol = PixelAssets.CreamText;
            }
            else // Classic tavern oak
            {
                fill = hov ? PixelAssets.WoodHighlight : PixelAssets.WoodLight;
                top = hov ? PixelAssets.GoldBright : PixelAssets.BrassMid;
                bot = PixelAssets.WoodDeepest;
                textCol = hov ? PixelAssets.GoldPale : PixelAssets.CreamText;
            }

            if (prs)
            {
                int tmp = top;
                top = bot;
                bot = tmp;
            }

            _fb.DrawBevelPanel(r.X, r.Y, r.Width, r.Height, fill, PixelAssets.WoodDeepest, top, bot);

            int tw = PixelAssets.MeasureText(label, 1);
            int tx = r.X + (r.Width - tw) / 2 + (prs ? 1 : 0);
            int ty = r.Y + (r.Height - 7) / 2 + (prs ? 1 : 0);
            PixelAssets.DrawTextClipped(_fb, label, tx, ty, r.X + 2, r.Width - 4, textCol, 1, enabled);
        }

        private void DrawMiniCheck(int x, int y, int col)
        {
            _fb.SetPixel(x, y + 3, col);
            _fb.SetPixel(x + 1, y + 4, col);
            _fb.SetPixel(x + 2, y + 5, col);
            _fb.SetPixel(x + 3, y + 4, col);
            _fb.SetPixel(x + 4, y + 3, col);
            _fb.SetPixel(x + 5, y + 2, col);
            _fb.SetPixel(x + 6, y + 1, col);
        }

        private static string TruncateMiddle(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text ?? string.Empty;
            int keepLeft = (maxChars - 3) / 2;
            int keepRight = maxChars - 3 - keepLeft;
            return text.Substring(0, keepLeft) + "..." + text.Substring(text.Length - keepRight);
        }

        // ============================================================
        // WINFORMS PAINT & INPUT HANDLING (ZERO CHILD CONTROLS)
        // ============================================================

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Prevent any Windows background erase flicker
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.SmoothingMode = SmoothingMode.None;
            g.DrawImage(_fb.Bitmap, 0, 0, VW * PixelScale, VH * PixelScale);
        }

        private string HitTest(int vx, int vy)
        {
            if (_folderModalOpen)
            {
                if (RectModalClose.Contains(vx, vy)) return "m_close";
                if (RectModalUp.Contains(vx, vy)) return "m_up";
                if (RectModalScrollUp.Contains(vx, vy)) return "m_scrup";
                if (RectModalScrollDn.Contains(vx, vy)) return "m_scrdn";
                if (RectModalOpen.Contains(vx, vy)) return "m_open";
                if (RectModalSelect.Contains(vx, vy)) return "m_select";
                if (RectModalCancel.Contains(vx, vy)) return "m_cancel";

                for (int d = 0; d < _folderDrives.Length && d < 8; d++)
                {
                    if (GetDriveButtonRect(d).Contains(vx, vy)) return "m_drv_" + d;
                }
                if (RectModalList.Contains(vx, vy))
                {
                    int row = (vy - (RectModalList.Y + 2)) / 12;
                    if (row >= 0 && row < 10 && _folderScroll + row < _folderEntries.Count)
                    {
                        return "m_row_" + row;
                    }
                }
                return string.Empty;
            }

            if (_selfUpdateModalOpen)
            {
                if (RectUpdModalClose.Contains(vx, vy)) return "u_close";
                if (RectUpdModalAccept.Contains(vx, vy)) return "u_accept";
                if (RectUpdModalLater.Contains(vx, vy)) return "u_later";
                return string.Empty;
            }

            RemoteReleaseInfo remHit;
            lock (_stateLock) { remHit = _remoteInfo; }
            if (remHit != null && !string.IsNullOrEmpty(remHit.NewerInstallerExeUrl) && RectBtnSelfUpd.Contains(vx, vy))
            {
                return "selfupd";
            }

            if (RectBtnMute.Contains(vx, vy)) return "mute";
            if (RectBtnMin.Contains(vx, vy)) return "min";
            if (RectBtnClose.Contains(vx, vy)) return "close";
            if (RectBtnScan.Contains(vx, vy)) return "scan";
            if (RectBtnBrowse.Contains(vx, vy)) return "browse";

            GameInstallInfo info;
            lock (_stateLock) { info = _info; }
            if (info != null && info.IsValidGameDir && (!info.HasBepInEx || !info.BepInExIsX64) && RectBtnBepInEx.Contains(vx, vy))
            {
                return "bepinex";
            }

            if (RectBtnSelectAll.Contains(vx, vy)) return "all";
            for (int i = 0; i < GameScanner.AllMods.Length; i++)
            {
                Rectangle rr = new Rectangle(10, 122 + i * 14, 360, 14);
                if (rr.Contains(vx, vy)) return "mod_" + i;
            }

            if (RectBtnInstall.Contains(vx, vy)) return "install";
            if (RectBtnCheckUpd.Contains(vx, vy)) return "checkupd";
            if (RectBtnRestore.Contains(vx, vy)) return "restore";
            if (RectBtnUninstall.Contains(vx, vy)) return "uninstall";
            if (RectBtnPlay.Contains(vx, vy)) return "play";

            return string.Empty;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_draggingWindow)
            {
                Point cur = Cursor.Position;
                Location = new Point(_dragStartForm.X + (cur.X - _dragStartMouse.X),
                                     _dragStartForm.Y + (cur.Y - _dragStartMouse.Y));
                return;
            }

            _mx = e.X / PixelScale;
            _my = e.Y / PixelScale;
            string hit = HitTest(_mx, _my);
            if (hit != _hoveredId)
            {
                _hoveredId = hit;
                if (!string.IsNullOrEmpty(hit) && !hit.StartsWith("m_row_"))
                {
                    _synth.PlayHoverSfx();
                }
                Cursor = string.IsNullOrEmpty(hit) ? Cursors.Default : Cursors.Hand;
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoveredId = string.Empty;
            Cursor = Cursors.Default;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            _mx = e.X / PixelScale;
            _my = e.Y / PixelScale;
            _mouseDown = true;

            string hit = HitTest(_mx, _my);
            if (string.IsNullOrEmpty(hit) && !_folderModalOpen && !_selfUpdateModalOpen && RectTitleDrag.Contains(_mx, _my))
            {
                _draggingWindow = true;
                _dragStartMouse = Cursor.Position;
                _dragStartForm = Location;
                return;
            }

            _pressedId = hit;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_draggingWindow)
            {
                _draggingWindow = false;
                return;
            }
            if (!_mouseDown) return;
            _mouseDown = false;

            _mx = e.X / PixelScale;
            _my = e.Y / PixelScale;
            string hit = HitTest(_mx, _my);
            string pressed = _pressedId;
            _pressedId = string.Empty;

            if (!string.IsNullOrEmpty(hit) && hit == pressed)
            {
                HandleClick(hit);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!_folderModalOpen) return;
            int maxScroll = Math.Max(0, _folderEntries.Count - 10);
            if (e.Delta > 0) _folderScroll = Math.Max(0, _folderScroll - 2);
            else if (e.Delta < 0) _folderScroll = Math.Min(maxScroll, _folderScroll + 2);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                if (_folderModalOpen)
                {
                    _folderModalOpen = false;
                    _synth.PlayClickSfx();
                }
                else if (_selfUpdateModalOpen)
                {
                    _selfUpdateModalOpen = false;
                    _selfUpdatePromptDismissed = true;
                    _synth.PlayClickSfx();
                }
                else
                {
                    Close();
                }
            }
            else if (e.KeyCode == Keys.M && !_folderModalOpen && !_selfUpdateModalOpen)
            {
                ToggleMute();
            }
            else if (e.KeyCode == Keys.F5 && !_folderModalOpen)
            {
                _synth.PlayClickSfx();
                RescanCurrentDirectory(false);
            }
        }

        private void ToggleMute()
        {
            _synth.IsMuted = !_synth.IsMuted;
            if (!_synth.IsMuted) _synth.PlayClickSfx();
            SetStatus(_synth.IsMuted ? "Chiptune audio muted (press M to unmute)." : "Chiptune audio playing! Enjoy the tavern jig.", false, false);
        }

        private void HandleClick(string id)
        {
            if (_folderModalOpen)
            {
                HandleFolderModalClick(id);
                return;
            }
            if (_selfUpdateModalOpen)
            {
                if (id == "u_accept")
                {
                    _synth.PlayClickSfx();
                    StartInstallerSelfUpdate();
                }
                else if (id == "u_later" || id == "u_close")
                {
                    _selfUpdateModalOpen = false;
                    _selfUpdatePromptDismissed = true;
                    _synth.PlayClickSfx();
                    SetStatus("Installer update deferred (click APP UPD! in title bar anytime).", false, false);
                }
                return;
            }
            if (id == "selfupd")
            {
                _synth.PlayClickSfx();
                _selfUpdateModalOpen = true;
                return;
            }

            if (id == "mute")
            {
                ToggleMute();
                return;
            }
            if (id == "min")
            {
                _synth.PlayClickSfx();
                WindowState = FormWindowState.Minimized;
                return;
            }
            if (id == "close")
            {
                Close();
                return;
            }
            if (id == "scan")
            {
                _synth.PlayClickSfx();
                RescanCurrentDirectory(true);
                return;
            }
            if (id == "browse")
            {
                OpenFolderModal();
                return;
            }
            if (id == "bepinex")
            {
                _synth.PlayClickSfx();
                StartInstallBepInEx();
                return;
            }
            if (id == "all")
            {
                _synth.PlayClickSfx();
                lock (_stateLock)
                {
                    if (_info != null && _info.Mods != null)
                    {
                        bool anyOff = false;
                        for (int i = 0; i < _info.Mods.Length; i++)
                        {
                            if (!_info.Mods[i].Selected) { anyOff = true; break; }
                        }
                        for (int i = 0; i < _info.Mods.Length; i++) _info.Mods[i].Selected = anyOff;
                    }
                }
                return;
            }
            if (id.StartsWith("mod_"))
            {
                int idx;
                if (int.TryParse(id.Substring(4), out idx))
                {
                    _synth.PlayClickSfx();
                    lock (_stateLock)
                    {
                        if (_info != null && _info.Mods != null && idx >= 0 && idx < _info.Mods.Length)
                        {
                            _info.Mods[idx].Selected = !_info.Mods[idx].Selected;
                        }
                    }
                }
                return;
            }
            if (id == "install")
            {
                _synth.PlayClickSfx();
                StartInstallOrUpdateMods();
                return;
            }
            if (id == "checkupd")
            {
                _synth.PlayClickSfx();
                StartBackgroundUpdateCheck(true);
                return;
            }
            if (id == "restore")
            {
                _synth.PlayClickSfx();
                StartRestoreBackup();
                return;
            }
            if (id == "uninstall")
            {
                _synth.PlayClickSfx();
                StartUninstallMods();
                return;
            }
            if (id == "play")
            {
                _synth.PlayClickSfx();
                LaunchGame();
            }
        }

        private void HandleFolderModalClick(string id)
        {
            if (id == "m_close" || id == "m_cancel")
            {
                _folderModalOpen = false;
                _synth.PlayClickSfx();
                return;
            }
            if (id == "m_up")
            {
                _synth.PlayClickSfx();
                try
                {
                    DirectoryInfo parent = Directory.GetParent(_folderCurDir);
                    if (parent != null) NavigateFolderModal(parent.FullName);
                }
                catch { }
                return;
            }
            if (id == "m_scrup")
            {
                _folderScroll = Math.Max(0, _folderScroll - 3);
                _synth.PlayHoverSfx();
                return;
            }
            if (id == "m_scrdn")
            {
                int maxScroll = Math.Max(0, _folderEntries.Count - 10);
                _folderScroll = Math.Min(maxScroll, _folderScroll + 3);
                _synth.PlayHoverSfx();
                return;
            }
            if (id.StartsWith("m_drv_"))
            {
                int idx;
                if (int.TryParse(id.Substring(6), out idx) && idx >= 0 && idx < _folderDrives.Length)
                {
                    _synth.PlayClickSfx();
                    NavigateFolderModal(_folderDrives[idx]);
                }
                return;
            }
            if (id.StartsWith("m_row_"))
            {
                int row;
                if (int.TryParse(id.Substring(6), out row))
                {
                    int idx = _folderScroll + row;
                    if (idx >= 0 && idx < _folderEntries.Count)
                    {
                        DateTime now = DateTime.UtcNow;
                        bool doubleClick = (_folderLastClickIdx == idx && (now - _folderLastClickTime).TotalMilliseconds < 450);
                        _folderLastClickIdx = idx;
                        _folderLastClickTime = now;
                        _folderSelectedIdx = idx;
                        _synth.PlayClickSfx();
                        if (doubleClick)
                        {
                            NavigateFolderModal(_folderEntries[idx].FullPath);
                        }
                    }
                }
                return;
            }
            if (id == "m_open")
            {
                if (_folderSelectedIdx >= 0 && _folderSelectedIdx < _folderEntries.Count)
                {
                    _synth.PlayClickSfx();
                    NavigateFolderModal(_folderEntries[_folderSelectedIdx].FullPath);
                }
                return;
            }
            if (id == "m_select")
            {
                ConfirmFolderModalSelection();
            }
        }
    }
}
