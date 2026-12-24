using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace CopilotRadial
{
    internal interface IAppHost
    {
        AppConfig Config { get; }
        bool IsScanning { get; }
        bool IsHookInstalled { get; }
        string HookError { get; }
        string ScanMessage { get; }
        string Version { get; }
        bool ShowWelcome { get; }
        PromptLibrary Prompts { get; }
        bool IsPromptSyncRunning { get; }
        bool IsOnlinePromptsLoading { get; }

        event Action ScanStateChanged;
        event Action<TriggerBinding> BindingLearned;
        event Action BindingLearnCancelled;
        event Action<bool, string> PromptSyncCompleted;
        event Action<string> PromptSyncProgress;

        void NotifyConfigChanged();
        void RescanAgents(bool forceIcons);
        bool AddManualAgent(AgentConfig agent, out string error);
        void RemoveAgent(AgentConfig agent);
        void SetDefaultAgent(AgentConfig agent);
        void SetAgentEnabled(AgentConfig agent, bool enabled);
        void MoveAgent(AgentConfig agent, int delta);
        void MoveAgentTo(AgentConfig agent, int targetIndex);
        void BeginLearnBinding(bool alternate);
        void BeginLearnPromptBinding();
        void CancelLearnBinding();
        void ShowPromptPalette();
        void ShowPromptPlaza(bool startInPlaza);
        void ShowDiscover();
        void SyncPrompts(Action<bool, string> done);
        void EnsureOnlinePrompts(Action<bool, string> done);
        void RefreshOnlinePrompts(Action<bool, string> done);
        void InvalidateOnlinePrompts();
        void SetPromptCommunityMode(string mode);
        void ClearPromptCommunityCache();
        void SetAutoStart(bool enabled);
        bool GetAutoStart();
        void OpenConfigFolder();
        void OpenLogsFolder();
        void ShowRingPreview();
        void ShowSettings();
        void OpenAgentNow(AgentConfig agent);
        void ShowToast(string message);
        void ExitApp();
    }

    internal sealed class AppController : IAppHost
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "CopilotRadial";

        private readonly object _sync = new object();
        private readonly AppConfig _config;
        private readonly bool _firstLaunch;
        private readonly bool _openSettingsOnStart;
        private readonly bool _openRingOnStart;
        private readonly bool _openPlazaOnStart;
        private readonly bool _openPromptOnStart;
        private readonly bool _openDiscoverOnStart;
        private readonly string _version;
        private readonly Dispatcher _ui;
        private readonly string _singleInstanceEventName;
        private readonly PromptLibrary _prompts = new PromptLibrary();

        private TriggerHook _hook;
        private TrayIcon _tray;
        private RadialMenuWindow _ring;
        private SettingsWindow _settings;
        private PromptPaletteWindow _promptPalette;
        private string _promptPaletteTheme;
        private bool _promptPaletteReduceMotion;
        private PromptPlazaWindow _promptPlaza;
        private DiscoveryWindow _discover;
        private IntPtr _promptTarget;
        private bool _ringVisible;
        private bool _previewMode;
        private bool _pendingCommit;
        private bool _pendingCancel;
        private bool _pendingLearn;
        private bool _learningAlternate;
        private bool _learningPrompt;
        private volatile bool _promptSyncRunning;
        private volatile bool _onlinePromptsLoading;
        private bool _onlinePromptsLoaded;
        private int _onlineLoadGeneration;
        private volatile bool _scanRunning;
        private string _scanMessage = "";
        private bool _disposed;
        private DispatcherTimer _previewTimer;
        private DispatcherTimer _startRingTimer;
        private DispatcherTimer _promptNoticeTimer;

        public AppController(AppConfig config, bool firstLaunch, bool openSettingsOnStart, bool openRingOnStart,
            bool openPlazaOnStart, bool openPromptOnStart, bool openDiscoverOnStart, string singleInstanceEventName)
        {
            _config = config;
            _firstLaunch = firstLaunch;
            _openSettingsOnStart = openSettingsOnStart;
            _openRingOnStart = openRingOnStart;
            _openPlazaOnStart = openPlazaOnStart;
            _openPromptOnStart = openPromptOnStart;
            _openDiscoverOnStart = openDiscoverOnStart;
            _singleInstanceEventName = singleInstanceEventName;
            _ui = Dispatcher.CurrentDispatcher;
            _version = FormatVersion();
        }

        public AppConfig Config { get { return _config; } }
        public bool IsScanning { get { return _scanRunning; } }
        public bool IsHookInstalled { get { return _hook != null && _hook.Installed; } }
        public string HookError { get { return _hook == null ? "输入钩子尚未启动" : _hook.InstallError; } }
        public string ScanMessage { get { return _scanMessage; } }
        public string Version { get { return _version; } }
        public bool ShowWelcome { get { return !_config.General.OnboardingDone; } }
        public PromptLibrary Prompts { get { return _prompts; } }
        public bool IsPromptSyncRunning { get { return _promptSyncRunning; } }
        public bool IsOnlinePromptsLoading { get { return _onlinePromptsLoading; } }

        public event Action ScanStateChanged;
        public event Action<TriggerBinding> BindingLearned;
        public event Action BindingLearnCancelled;
        public event Action<bool, string> PromptSyncCompleted;
        public event Action<string> PromptSyncProgress;

        private static string FormatVersion()
        {
            try
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
            catch
            {
                return "1.0.0";
            }
        }

        public void Start()
        {
            try
            {
                Perf.Mark("start");
                Ui.ConfigureIconRounding(_config.Appearance.IconRounding, _config.Appearance.IconCorner);
                _prompts.Load(_config.Prompts.CommunityMode);
                Perf.Mark("prompts loaded");
                _tray = new TrayIcon(this);

                _hook = new TriggerHook();
                _hook.TriggerTap += OnHookTap;
                _hook.TriggerShowMenu += OnHookShowMenu;
                _hook.TriggerCommit += OnHookCommit;
                _hook.TriggerCancel += OnHookCancel;
                _hook.TriggerPrompt += OnHookPrompt;
                _hook.LearnCompleted += OnHookLearnCompleted;
                _hook.LearnCancelled += OnHookLearnCancelled;
                _hook.UpdateBindings(_config.Bindings);
                _hook.Start();
                Perf.Mark("tray+hook");
                if (!_hook.Installed)
                {
                    Log.Warn("输入钩子安装失败: " + _hook.InstallError);
                    BeginToast("全局按键不可用，请在设置中查看详情。");
                }

                bool autoStart = GetAutoStart();
                _config.General.AutoStart = autoStart;
                if (autoStart) WriteAutoStartValue();

                lock (_sync)
                {
                    AgentPipeline.RefreshAvailability(_config);
                    ConfigStore.Save(_config);
                }

                if (_config.General.PromptShortcutNotice)
                    SchedulePromptShortcutNotice();

                if (_config.General.AutoScan)
                    RescanAgents(false);
                else
                    _scanMessage = _config.Agents.Count > 0
                        ? "已加载 " + _config.Agents.Count + " 个智能体"
                        : "尚未发现智能体";

                if (_config.Prompts.SyncOnStartup)
                {
                    if (_prompts.IsOnlineMode) EnsureOnlinePrompts(null);
                    else if (!_prompts.IsOffMode) SyncPrompts(null);
                }

                if (_firstLaunch || _openSettingsOnStart)
                    ShowSettings();
                else if (_config.Agents.Count == 0)
                    ShowSettings();

                if (_openRingOnStart)
                {
                    _startRingTimer = new DispatcherTimer();
                    _startRingTimer.Interval = TimeSpan.FromMilliseconds(700);
                    _startRingTimer.Tick += delegate
                    {
                        _startRingTimer.Stop();
                        ShowRingPreview();
                    };
                    _startRingTimer.Start();
                }

                if (_openPlazaOnStart || _openPromptOnStart || _openDiscoverOnStart)
                {
                    DispatcherTimer windowTimer = new DispatcherTimer();
                    windowTimer.Interval = TimeSpan.FromMilliseconds(520);
                    windowTimer.Tick += delegate
                    {
                        windowTimer.Stop();
                        if (_openDiscoverOnStart) ShowDiscover();
                        else if (_openPlazaOnStart) ShowPromptPlaza(true);
                        else ShowPromptPalette();
                    };
                    windowTimer.Start();
                }

                if (Perf.MemoryLog)
                {
                    DispatcherTimer memTimer = new DispatcherTimer();
                    memTimer.Interval = TimeSpan.FromSeconds(4);
                    memTimer.Tick += delegate
                    {
                        memTimer.Stop();
                        Perf.Mark("idle 4s");
                    };
                    memTimer.Start();
                }

                // Build the palette's visual tree after startup settles. This
                // moves the one-off construction/JIT cost off the first
                // summon. It deliberately does not create the HWND or render:
                // doing that early costs far more memory than it saves.
                DispatcherTimer warmTimer = new DispatcherTimer();
                warmTimer.Interval = TimeSpan.FromMilliseconds(1400);
                warmTimer.Tick += delegate
                {
                    warmTimer.Stop();
                    if (_disposed) return;
                    try { EnsurePromptPalette(); }
                    catch { }
                };
                warmTimer.Start();

                // Warm the ring's layered window after the main window has
                // settled. Doing this lazily on the first long-press makes the
                // first summon pay ~300 ms of HWND/DWM setup, during which the
                // key is often already released. The window stays hidden; it
                // only pre-creates its handle and one composition pass.
                DispatcherTimer ringWarmTimer = new DispatcherTimer();
                ringWarmTimer.Interval = TimeSpan.FromMilliseconds(2600);
                ringWarmTimer.Tick += delegate
                {
                    ringWarmTimer.Stop();
                    if (_disposed) return;
                    try
                    {
                        if (_ring == null)
                        {
                            _ring = new RadialMenuWindow();
                            _ring.RingClosed += OnRingClosed;
                        }
                        Palette palette = Palette.Get(_config.Appearance.Theme);
                        List<AgentConfig> agents;
                        AgentConfig def;
                        lock (_sync)
                        {
                            agents = _config.RingAgents;
                            def = _config.DefaultAgent;
                        }
                        _ring.Prewarm(palette, agents, def,
                            _config.Appearance.ReduceMotion, _config.Appearance.Blur,
                            _config.Appearance.Noise, !_config.Appearance.HideLabels,
                            _config.Appearance.RingScale, _config.Appearance.InnerGap,
                            _config.Appearance.IconScale, _config.Appearance.EntranceStyle,
                            _config.Appearance.WheelTransparency);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("轮盘预热失败: " + ex.Message);
                    }
                };
                ringWarmTimer.Start();
            }
            catch (Exception ex)
            {
                Log.Error("应用启动失败", ex);
                MessageBox.Show(Brand.DisplayName + " 启动失败：\n" + ex.Message, Brand.DisplayName,
                    MessageBoxButton.OK, MessageBoxImage.Error);
                ExitApp();
            }
        }

        private void StartSingleInstanceListener()
        {
            if (string.IsNullOrEmpty(_singleInstanceEventName)) return;
            Thread t = new Thread(delegate()
            {
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting(_singleInstanceEventName))
                    {
                        while (!_disposed && ev.WaitOne())
                        {
                            if (_disposed) return;
                            _ui.BeginInvoke(new Action(delegate
                            {
                                if (_disposed) return;
                                ShowSettings();
                            }));
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("单实例监听退出: " + ex.Message);
                }
            });
            t.IsBackground = true;
            t.Name = "CopilotRadial.SingleInstance";
            t.Start();
        }

        public void EnableSingleInstanceListener()
        {
            StartSingleInstanceListener();
        }

        // ------------------------------------------------------------------
        // Trigger hook events
        // ------------------------------------------------------------------

        private void OnHookTap()
        {
            long queued = Stopwatch.GetTimestamp();
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    double queueMs = Perf.MsSince(queued);
                    AgentConfig def;
                    List<AgentConfig> all;
                    lock (_sync)
                    {
                        def = _config.DefaultAgent;
                        all = new List<AgentConfig>(_config.Agents);
                    }
                    if (def == null)
                    {
                        _ui.BeginInvoke(new Action(delegate
                        {
                            if (_config.RingAgents.Count > 0) ShowRing(false);
                            else ShowSettings();
                        }));
                        return;
                    }
                    Stopwatch sw = Stopwatch.StartNew();
                    AgentAction result = AgentLauncher.Toggle(def, all);
                    if (Perf.TimingLog)
                    {
                        Log.Info("PERF tap action: " + result.Kind + " · queue " +
                            queueMs.ToString("F1") + " ms · action " +
                            sw.ElapsedMilliseconds + " ms");
                    }
                    if (!result.Ok)
                    {
                        string msg = result.Message;
                        _ui.BeginInvoke(new Action(delegate { ShowToast(msg); }));
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("处理点按失败", ex);
                }
            });
        }

        private void OnHookShowMenu()
        {
            _ui.BeginInvoke(new Action(delegate
            {
                ShowRing(false);
            }));
        }

        private void OnHookCommit()
        {
            _ui.BeginInvoke(new Action(delegate
            {
                CommitRing();
            }));
        }

        private void OnHookCancel()
        {
            _ui.BeginInvoke(new Action(delegate
            {
                CancelRing();
            }));
        }

        private void OnHookPrompt()
        {
            _ui.BeginInvoke(new Action(delegate
            {
                ShowPromptPalette();
            }));
        }

        private void OnHookLearnCompleted(TriggerBinding binding)
        {
            _ui.BeginInvoke(new Action(delegate
            {
                if (!_pendingLearn || binding == null) return;
                _pendingLearn = false;
                if (_learningPrompt)
                {
                    _config.Bindings.Prompt = binding;
                    _config.Bindings.Prompt.Enabled = true;
                }
                else if (_learningAlternate)
                {
                    _config.Bindings.Alternate = binding;
                    _config.Bindings.Alternate.Enabled = true;
                }
                else
                {
                    _config.Bindings.Primary = binding;
                    _config.Bindings.Primary.Enabled = true;
                }
                _learningPrompt = false;
                _learningAlternate = false;
                NotifyConfigChanged();
                Log.Info("绑定已更新: " + binding.Describe());
                if (BindingLearned != null) BindingLearned(binding);
            }));
        }

        private void OnHookLearnCancelled()
        {
            _ui.BeginInvoke(new Action(delegate
            {
                if (!_pendingLearn) return;
                _pendingLearn = false;
                _learningPrompt = false;
                _learningAlternate = false;
                if (BindingLearnCancelled != null) BindingLearnCancelled();
            }));
        }

        // ------------------------------------------------------------------
        // Ring
        // ------------------------------------------------------------------

        private void ShowRing(bool preview)
        {
            if (_disposed) return;
            if (_ringVisible)
            {
                if (preview && _hook != null) _hook.EndPreview();
                return;
            }            if (_pendingCancel)
            {
                _pendingCancel = false;
                if (_hook != null) _hook.SetMenuOpen(false);
                return;
            }

            AgentConfig def;
            List<AgentConfig> agents;
            lock (_sync) { agents = _config.RingAgents; def = _config.DefaultAgent; }
            if (agents.Count == 0)
            {
                if (preview && _hook != null) _hook.EndPreview();
                ShowSettings();
                ShowToast("还没有可用的智能体，请先添加或启用一个。");
                return;
            }

            Nat.POINT cursor;
            if (!Nat.GetCursorPos(out cursor)) return;
            Log.Info("显示轮盘: preview=" + preview + " agents=" + agents.Count + " cursor=" + cursor.X + "," + cursor.Y);

            if (_ring == null)
            {
                _ring = new RadialMenuWindow();
                _ring.RingClosed += OnRingClosed;
            }

            if (preview)
            {
                _previewMode = true;
                if (_hook != null) _hook.BeginPreview();
                if (_previewTimer == null)
                {
                    _previewTimer = new DispatcherTimer();
                    _previewTimer.Interval = TimeSpan.FromSeconds(15);
                    _previewTimer.Tick += delegate
                    {
                        _previewTimer.Stop();
                        if (_ringVisible) CancelRing();
                    };
                }
                _previewTimer.Stop();
                _previewTimer.Start();
            }
            else
            {
                _previewMode = false;
            }

            _pendingCommit = false;
            _ringVisible = true;
            Palette palette = Palette.Get(_config.Appearance.Theme);
            _ring.ShowAt(cursor, palette, agents, def,
                _config.Appearance.ReduceMotion, _config.Appearance.Blur, _config.Appearance.Noise,
                !_config.Appearance.HideLabels, _config.Appearance.RingScale,
                _config.Appearance.InnerGap, _config.Appearance.IconScale,
                _config.Appearance.EntranceStyle, _config.Appearance.WheelTransparency, OnRingClosedInternal);

            if (!_ring.IsRingOpen)
            {
                _ringVisible = false;
                if (preview && _hook != null) _hook.EndPreview();
                StopPreviewTimer();
                return;
            }

            if (_pendingCommit)
            {
                _pendingCommit = false;
                CommitRing();
            }
        }

        private void OnRingClosed()
        {
            _ringVisible = false;
            StopPreviewTimer();
            if (_previewMode)
            {
                _previewMode = false;
                if (_hook != null) _hook.EndPreview();
            }
        }

        private void OnRingClosedInternal()
        {
            OnRingClosed();
            if (RingClosedByUser != null) RingClosedByUser();
        }

        public event Action RingClosedByUser;

        private void CommitRing()
        {
            if (!_ringVisible)
            {
                _pendingCommit = true;
                return;
            }
            AgentConfig selected = null;
            if (_ring != null) selected = _ring.CommitSelection();
            _ringVisible = false;
            StopPreviewTimer();
            if (_hook != null) _hook.SetMenuOpen(false);
            if (_previewMode)
            {
                _previewMode = false;
                if (_hook != null) _hook.EndPreview();
            }
            if (selected == null)
            {
                Log.Info("轮盘居中取消");
                return;
            }

            AgentConfig target = selected;
            List<AgentConfig> all;
            lock (_sync) { all = new List<AgentConfig>(_config.Agents); }
            ThreadPool.QueueUserWorkItem(delegate
            {
                AgentAction result = AgentLauncher.Open(target, all);
                if (!result.Ok)
                {
                    string msg = result.Message;
                    _ui.BeginInvoke(new Action(delegate { ShowToast(msg); }));
                }
            });
        }

        private void CancelRing()
        {
            if (!_ringVisible)
            {
                _pendingCancel = true;
                return;
            }
            Log.Info("取消轮盘");
            _ringVisible = false;
            StopPreviewTimer();
            if (_ring != null) _ring.CancelSelection();
            if (_hook != null) _hook.SetMenuOpen(false);
            if (_previewMode)
            {
                _previewMode = false;
                if (_hook != null) _hook.EndPreview();
            }
        }

        private void StopPreviewTimer()
        {
            if (_previewTimer != null) _previewTimer.Stop();
        }

        public void ShowRingPreview()
        {
            if (_disposed) return;
            ShowRing(true);
        }

        // ------------------------------------------------------------------
        // Agents
        // ------------------------------------------------------------------

        public void RescanAgents(bool forceIcons)
        {
            if (_disposed || _scanRunning) return;
            _scanRunning = true;
            _scanMessage = "正在扫描开始菜单与已安装应用…";
            if (ScanStateChanged != null) ScanStateChanged();

            Thread t = new Thread(delegate()
            {
                DiscoveryResult result = null;
                try
                {
                    result = AgentDiscovery.Scan(forceIcons);
                }
                catch (Exception ex)
                {
                    Log.Error("扫描智能体失败", ex);
                    result = new DiscoveryResult();
                    result.Success = false;
                    result.Message = "扫描失败：" + ex.Message;
                }

                DiscoveryResult r = result;
                _ui.BeginInvoke(new Action(delegate
                {
                    _scanRunning = false;
                    if (r != null && r.Success)
                    {
                        lock (_sync)
                        {
                            AgentPipeline.Merge(_config, r, forceIcons);
                            AgentPipeline.RefreshAvailability(_config);
                            ConfigStore.Save(_config);
                        }
                        Ui.ClearIconCache();
                        int usable = _config.RingAgents.Count;
                        _scanMessage = "已发现 " + r.Agents.Count + " 个应用 · " + usable + " 个可用智能体";
                        Log.Info(_scanMessage + "（检查 " + r.Inspected + " 项）");
                    }
                    else
                    {
                        _scanMessage = r == null ? "扫描失败" : r.Message;
                        Log.Warn("扫描未完成: " + _scanMessage);
                    }

                    if (_settings != null) _settings.RefreshFromConfig();
                    if (ScanStateChanged != null) ScanStateChanged();

                    if (_firstLaunch && r != null && r.Success)
                    {
                        ShowReadyBalloon();
                    }
                    else if (r == null || !r.Success)
                    {
                        ShowToast(_scanMessage);
                    }
                }));
            });
            t.IsBackground = true;
            t.Name = "CopilotRadial.Discovery";
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        private void ShowReadyBalloon()
        {
            if (!_config.General.Notifications || _tray == null) return;
            string text;
            if (_config.RingAgents.Count == 0)
                text = "尚未发现智能体。打开设置即可手动添加，或检查开始菜单。";
            else
                text = "已发现 " + _config.RingAgents.Count + " 个智能体。长按右 Ctrl 呼出轮盘，按 Ctrl + Alt + Space 打开提示词面板。";
            _tray.ShowBalloon(Brand.DisplayName + " 已就绪", text, WinForms.ToolTipIcon.Info, 5200);
        }

        public bool AddManualAgent(AgentConfig agent, out string error)
        {
            error = "";
            if (agent == null) { error = "参数为空"; return false; }
            string name = (agent.Name ?? "").Trim();
            string target = (agent.Target ?? "").Trim();
            if (name.Length == 0) { error = "请填写显示名称"; return false; }
            if (target.Length == 0) { error = "请选择程序或填写启动目标"; return false; }

            try
            {
                string targetType;
                string aumid = null;
                string normalizedTarget = target;

                if (target.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
                {
                    aumid = target.Substring("shell:AppsFolder\\".Length);
                    targetType = TargetTypes.Aumid;
                    normalizedTarget = aumid;
                }
                else if (File.Exists(target))
                {
                    targetType = TargetTypes.App;
                }
                else if (Directory.Exists(target))
                {
                    error = "请选择具体的程序文件，而不是文件夹";
                    return false;
                }
                else if (LooksLikeAumid(target))
                {
                    targetType = TargetTypes.Aumid;
                    aumid = target;
                }
                else if (LooksLikeUri(target))
                {
                    targetType = TargetTypes.Uri;
                }
                else if (Path.IsPathRooted(target))
                {
                    error = "找不到该程序文件，请检查路径";
                    return false;
                }
                else
                {
                    error = "无法识别的启动目标，请选择 exe / lnk 文件，或输入协议链接";
                    return false;
                }

                string signature = (targetType == TargetTypes.Aumid ? "aumid:" + aumid : targetType + ":" + normalizedTarget).ToLowerInvariant();
                lock (_sync)
                {
                    for (int i = 0; i < _config.Agents.Count; i++)
                    {
                        AgentConfig existing = _config.Agents[i];
                        if (existing != null && string.Equals(existing.Signature, signature, StringComparison.OrdinalIgnoreCase))
                        {
                            error = "该应用已经在智能体列表中";
                            return false;
                        }
                    }
                }

                AgentConfig a = new AgentConfig();
                a.Id = "manual-" + Guid.NewGuid().ToString("N").Substring(0, 10);
                a.Name = name;
                a.ShortName = string.IsNullOrEmpty(agent.ShortName) ? AppCatalog.ShortNameFor(name) : agent.ShortName.Trim();
                a.Category = string.IsNullOrEmpty(agent.Category) ? AppCatalog.CategoryFor(name) : agent.Category;
                a.TargetType = targetType;
                a.Target = normalizedTarget;
                a.Aumid = aumid;
                a.Arguments = agent.Arguments;
                a.WorkingDirectory = agent.WorkingDirectory;
                a.Accent = string.IsNullOrEmpty(agent.Accent) ? AppCatalog.AccentFor(name) : agent.Accent;
                a.Enabled = true;
                a.Source = AgentSources.Manual;
                a.AddedAt = DateTime.Now.Ticks;
                a.ProcessHints = AppCatalog.HintsFor(name, normalizedTarget, aumid);
                a.RuntimeAvailable = true;
                a.RuntimeNote = "";

                if (targetType == TargetTypes.App && string.IsNullOrEmpty(a.WorkingDirectory))
                {
                    try { a.WorkingDirectory = Path.GetDirectoryName(normalizedTarget); }
                    catch { }
                }

                string iconSource = agent.IconFile;
                if (!string.IsNullOrEmpty(iconSource) && File.Exists(iconSource))
                {
                    string imported = IconExtractor.ImportIconFile(iconSource, name, a.Accent);
                    if (imported != null) a.IconFile = imported;
                }
                if (string.IsNullOrEmpty(a.IconFile))
                {
                    string parsing = targetType == TargetTypes.Aumid
                        ? "shell:AppsFolder\\" + a.Aumid
                        : normalizedTarget;
                    if (targetType == TargetTypes.Uri) parsing = null;
                    if (!string.IsNullOrEmpty(parsing))
                        a.IconFile = IconExtractor.EnsureIcon("manual:" + signature, parsing, name, a.Accent, true);
                }
                if (string.IsNullOrEmpty(a.IconFile))
                {
                    string fallback = IconExtractor.CachePathFor("manual-fallback:" + signature);
                    a.IconFile = IconExtractor.CreateFallback(fallback, name, a.Accent);
                }

                lock (_sync)
                {
                    _config.Agents.Add(a);
                    _config.IgnoredSignatures.RemoveAll(delegate(string s)
                    {
                        return string.Equals(s, signature, StringComparison.OrdinalIgnoreCase);
                    });
                    if (string.IsNullOrEmpty(_config.DefaultAgentId)) _config.DefaultAgentId = a.Id;
                    ConfigStore.Save(_config);
                    AgentPipeline.RefreshAvailability(_config);
                }
                Ui.ClearIconCache();
                Log.Info("手动添加智能体: " + name + " -> " + normalizedTarget);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("添加智能体失败", ex);
                error = "添加失败：" + ex.Message;
                return false;
            }
        }

        private static bool LooksLikeAumid(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf(":\\", StringComparison.Ordinal) >= 0) return false;
            if (text.IndexOf('/') >= 0) return false;
            if (text.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return false;
            return text.IndexOf('!') > 0 || (text.IndexOf('.') > 0 && text.IndexOf(' ') < 0 && text.IndexOf('\\') < 0);
        }

        private static bool LooksLikeUri(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf("://", StringComparison.Ordinal) > 0) return true;
            if (text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return true;
            if (text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public void RemoveAgent(AgentConfig agent)
        {
            if (agent == null) return;
            lock (_sync)
            {
                bool isAuto = agent.IsAuto;
                string sig = agent.Signature;
                _config.Agents.Remove(agent);
                if (isAuto && !string.IsNullOrEmpty(sig)
                    && !_config.IgnoredSignatures.Contains(sig))
                {
                    _config.IgnoredSignatures.Add(sig);
                }
                if (_config.DefaultAgentId == agent.Id) _config.DefaultAgentId = "";
                AgentPipeline.RefreshAvailability(_config);
                ConfigStore.Save(_config);
            }
            Log.Info("移除智能体: " + (agent.Name ?? ""));
        }

        public void SetDefaultAgent(AgentConfig agent)
        {
            if (agent == null || !agent.IsUsable()) return;
            lock (_sync)
            {
                _config.DefaultAgentId = agent.Id;
                ConfigStore.Save(_config);
            }
        }

        public void SetAgentEnabled(AgentConfig agent, bool enabled)
        {
            if (agent == null) return;
            lock (_sync)
            {
                agent.Enabled = enabled;
                if (!enabled && _config.DefaultAgentId == agent.Id)
                    _config.DefaultAgentId = "";
                AgentPipeline.RefreshAvailability(_config);
                ConfigStore.Save(_config);
            }
        }

        public void MoveAgent(AgentConfig agent, int delta)
        {
            if (agent == null || delta == 0) return;
            lock (_sync)
            {
                int index = _config.Agents.IndexOf(agent);
                if (index < 0) return;
                int target = index + delta;
                if (target < 0 || target >= _config.Agents.Count) return;
                _config.Agents.RemoveAt(index);
                _config.Agents.Insert(target, agent);
                ConfigStore.Save(_config);
            }
        }

        public void MoveAgentTo(AgentConfig agent, int targetIndex)
        {
            if (agent == null) return;
            lock (_sync)
            {
                int index = _config.Agents.IndexOf(agent);
                if (index < 0) return;
                if (targetIndex < 0) targetIndex = 0;
                if (targetIndex >= _config.Agents.Count) targetIndex = _config.Agents.Count - 1;
                if (targetIndex == index) return;
                _config.Agents.RemoveAt(index);
                _config.Agents.Insert(targetIndex, agent);
                ConfigStore.Save(_config);
            }
        }

        public void OpenAgentNow(AgentConfig agent)
        {
            if (agent == null) return;
            AgentConfig a = agent;
            List<AgentConfig> all;
            lock (_sync) { all = new List<AgentConfig>(_config.Agents); }
            ThreadPool.QueueUserWorkItem(delegate
            {
                AgentAction result = AgentLauncher.Open(a, all);
                if (!result.Ok)
                {
                    string msg = result.Message;
                    _ui.BeginInvoke(new Action(delegate { ShowToast(msg); }));
                }
            });
        }

        // ------------------------------------------------------------------
        // Bindings & settings
        // ------------------------------------------------------------------

        public void BeginLearnBinding(bool alternate)
        {
            if (_hook == null || !_hook.Installed)
            {
                ShowToast("全局按键暂不可用，无法录制绑定。");
                return;
            }
            if (_pendingLearn) _hook.SetLearning(false);
            _pendingLearn = true;
            _learningAlternate = alternate;
            _learningPrompt = false;
            _hook.SetLearning(true);
            if (_settings != null) _settings.BeginLearnVisual(alternate);
        }

        public void BeginLearnPromptBinding()
        {
            if (_hook == null || !_hook.Installed)
            {
                ShowToast("全局按键暂不可用，无法录制绑定。");
                return;
            }
            if (_pendingLearn) _hook.SetLearning(false);
            _pendingLearn = true;
            _learningPrompt = true;
            _learningAlternate = false;
            _hook.SetLearning(true);
            if (_settings != null) _settings.BeginLearnPromptVisual();
        }

        public void CancelLearnBinding()
        {
            if (_pendingLearn)
            {
                _pendingLearn = false;
                _learningPrompt = false;
                _learningAlternate = false;
                if (_hook != null) _hook.SetLearning(false);
            }
        }

        public void ShowPromptPalette()
        {
            if (_disposed) return;
            if (_promptPalette != null && _promptPalette.IsPaletteOpen)
            {
                _promptPalette.Dismiss();
                return;
            }
            IntPtr foreground = Nat.GetForegroundWindow();
            uint foregroundPid;
            Nat.GetWindowThreadProcessId(foreground, out foregroundPid);
            // Opened from our own settings window or the tray: there is no
            // external input field to paste into, so leave the prompt on the
            // clipboard instead of typing into our own UI.
            _promptTarget = foregroundPid == (uint)Process.GetCurrentProcess().Id
                ? IntPtr.Zero : foreground;
            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                PromptPaletteWindow palette = EnsurePromptPalette();
                long built = sw.ElapsedMilliseconds;
                Perf.Mark("palette constructed");
                palette.ShowPalette();
                Log.Info("打开提示词面板: " + _prompts.TotalCount + " 条 · " +
                    _prompts.CommunityMode + " · " + sw.ElapsedMilliseconds + " ms" +
                    (built > 0 ? " · 建窗 " + built + " ms" : ""));
                Perf.Mark("palette shown");
            }
            catch (Exception ex)
            {
                Log.Error("打开提示词面板失败", ex);
                _promptPalette = null;
                _promptPaletteTheme = null;
                ShowToast("无法打开提示词面板：" + ex.Message);
            }
        }

        private PromptPaletteWindow EnsurePromptPalette()
        {
            string theme = _config.Appearance.Theme ?? "";
            bool reduceMotion = _config.Appearance.ReduceMotion;
            if (_promptPalette != null &&
                (!string.Equals(_promptPaletteTheme, theme, StringComparison.OrdinalIgnoreCase) ||
                 _promptPaletteReduceMotion != reduceMotion))
            {
                try { _promptPalette.CloseNow(); } catch { }
                _promptPalette = null;
            }
            if (_promptPalette == null)
            {
                PromptPaletteWindow palette = new PromptPaletteWindow(
                    _prompts, _config.Prompts, Palette.Get(_config.Appearance.Theme),
                    _config.Appearance.ReduceMotion, EnsureOnlinePrompts);
                palette.Chosen += OnPromptChosen;
                palette.ManageRequested += delegate { ShowPromptPlaza(false); };
                palette.DiscoverRequested += delegate { ShowDiscover(); };
                palette.Closed += delegate
                {
                    if (ReferenceEquals(_promptPalette, palette))
                    {
                        _promptPalette = null;
                        _promptPaletteTheme = null;
                    }
                };
                _promptPalette = palette;
                _promptPaletteTheme = theme;
                _promptPaletteReduceMotion = reduceMotion;
            }
            return _promptPalette;
        }

        public void ShowPromptPlaza(bool startInPlaza)
        {
            if (_disposed) return;
            if (_promptPalette != null && _promptPalette.IsPaletteOpen)
                _promptPalette.DismissNow();
            if (_promptPlaza != null)
            {
                try
                {
                    if (_promptPlaza.WindowState == WindowState.Minimized)
                        _promptPlaza.WindowState = WindowState.Normal;
                    _promptPlaza.ShowView(startInPlaza ? "plaza" : "mine");
                    _promptPlaza.Activate();
                }
                catch { }
                return;
            }
            try
            {
                PromptPlazaWindow plaza = new PromptPlazaWindow(this, startInPlaza);
                plaza.Closed += delegate
                {
                    if (ReferenceEquals(_promptPlaza, plaza)) _promptPlaza = null;
                };
                _promptPlaza = plaza;
                plaza.ShowAndActivate();
            }
            catch (Exception ex)
            {
                Log.Error("打开提示词广场失败", ex);
                _promptPlaza = null;
                ShowToast("无法打开提示词广场：" + ex.Message);
            }
        }

        public void ShowDiscover()
        {
            if (_disposed) return;
            if (_promptPalette != null && _promptPalette.IsPaletteOpen)
                _promptPalette.DismissNow();
            if (_discover != null)
            {
                try
                {
                    if (_discover.WindowState == WindowState.Minimized)
                        _discover.WindowState = WindowState.Normal;
                    _discover.ShowAndActivate();
                }
                catch { }
                return;
            }
            try
            {
                DiscoveryWindow discover = new DiscoveryWindow(_config);
                discover.Closed += delegate
                {
                    if (ReferenceEquals(_discover, discover)) _discover = null;
                };
                _discover = discover;
                discover.ShowAndActivate();
            }
            catch (Exception ex)
            {
                Log.Error("打开发现失败", ex);
                _discover = null;
                ShowToast("无法打开发现：" + ex.Message);
            }
        }

        private void OnPromptChosen(PromptItem item, bool copyOnly)
        {
            if (item == null || copyOnly) return;
            IntPtr target = _promptTarget;
            bool keepClipboard = _config.Prompts.KeepClipboard;
            string body = item.Body;
            PromptInserter.Insert(body, target, keepClipboard, delegate(string message)
            {
                if (!string.IsNullOrEmpty(message)) ShowToast(message);
            });
        }

        public void SyncPrompts(Action<bool, string> done)
        {
            if (_prompts.IsOnlineMode)
            {
                RefreshOnlinePrompts(done);
                return;
            }
            if (_prompts.IsOffMode)
            {
                if (done != null) done(false, "社区词库已关闭。");
                return;
            }
            if (_promptSyncRunning)
            {
                if (done != null) done(false, "正在同步社区词库…");
                return;
            }
            _promptSyncRunning = true;
            try
            {
                PromptSyncService.SyncLocal(_config.Prompts, _prompts,
                    delegate(PromptSourceConfig source, string message)
                    {
                        _ui.BeginInvoke(new Action(delegate
                        {
                            if (PromptSyncProgress != null) PromptSyncProgress(message);
                        }));
                    },
                    delegate(bool ok, string message)
                    {
                        _ui.BeginInvoke(new Action(delegate
                        {
                            _promptSyncRunning = false;
                            lock (_sync) { ConfigStore.Save(_config); }
                            if (PromptSyncCompleted != null) PromptSyncCompleted(ok, message);
                            RefreshPromptWindows();
                            if (done != null) done(ok, message);
                            else if (!ok && !string.IsNullOrEmpty(message))
                                ShowToast("提示词同步失败：" + message);
                        }));
                    });
            }
            catch (Exception ex)
            {
                _promptSyncRunning = false;
                Log.Error("启动提示词同步失败", ex);
                if (done != null) done(false, ex.Message);
            }
        }

        public void EnsureOnlinePrompts(Action<bool, string> done)
        {
            if (!_prompts.IsOnlineMode)
            {
                if (done != null) done(true, "");
                return;
            }
            if (_onlinePromptsLoaded)
            {
                if (done != null) done(true, "在线词库已就绪");
                return;
            }
            if (_onlinePromptsLoading)
            {
                if (done != null) done(false, "正在加载在线词库…");
                return;
            }
            LoadOnlinePrompts(done);
        }

        public void RefreshOnlinePrompts(Action<bool, string> done)
        {
            if (!_prompts.IsOnlineMode)
            {
                if (done != null) done(false, "当前不是在线模式。");
                return;
            }
            if (_onlinePromptsLoading)
            {
                if (done != null) done(false, "正在加载在线词库…");
                return;
            }
            _onlinePromptsLoaded = false;
            LoadOnlinePrompts(done);
        }

        private void LoadOnlinePrompts(Action<bool, string> done)
        {
            int generation = ++_onlineLoadGeneration;
            _onlinePromptsLoading = true;
            try
            {
                PromptSyncService.LoadOnline(_config.Prompts,
                    delegate(PromptSourceConfig source, string message)
                    {
                        _ui.BeginInvoke(new Action(delegate
                        {
                            if (generation != _onlineLoadGeneration) return;
                            if (PromptSyncProgress != null) PromptSyncProgress(message);
                        }));
                    },
                    delegate(List<PromptItem> items, bool ok, string message)
                    {
                        _ui.BeginInvoke(new Action(delegate
                        {
                            if (generation != _onlineLoadGeneration) return;
                            _onlinePromptsLoading = false;
                            if (ok && items != null)
                            {
                                _prompts.SetOnlineItems(items);
                                _onlinePromptsLoaded = true;
                            }
                            lock (_sync) { ConfigStore.Save(_config); }
                            if (PromptSyncCompleted != null) PromptSyncCompleted(ok, message);
                            RefreshPromptWindows();
                            if (done != null) done(ok, message);
                            else if (!ok && !string.IsNullOrEmpty(message))
                                ShowToast("在线词库加载失败：" + message);
                        }));
                    });
            }
            catch (Exception ex)
            {
                _onlinePromptsLoading = false;
                Log.Error("启动在线词库加载失败", ex);
                if (done != null) done(false, ex.Message);
            }
        }

        public void InvalidateOnlinePrompts()
        {
            _onlinePromptsLoaded = false;
            _onlineLoadGeneration++;
            _onlinePromptsLoading = false;
            _prompts.ClearOnlineItems();
            RefreshPromptWindows();
        }

        public void SetPromptCommunityMode(string mode)
        {
            _config.Prompts.CommunityMode = mode;
            _onlinePromptsLoaded = false;
            _onlineLoadGeneration++;
            _onlinePromptsLoading = false;
            _prompts.SetCommunityMode(mode);
            lock (_sync) { ConfigStore.Save(_config); }
            RefreshPromptWindows();
        }

        public void ClearPromptCommunityCache()
        {
            int removed = _prompts.ClearCommunity();
            _onlinePromptsLoaded = false;
            _onlineLoadGeneration++;
            _onlinePromptsLoading = false;
            lock (_sync) { ConfigStore.Save(_config); }
            RefreshPromptWindows();
            ShowToast(removed > 0 ? "已清除本地社区词库。" : "没有可清除的社区缓存。");
        }

        private void RefreshPromptWindows()
        {
            if (_promptPalette != null) _promptPalette.RefreshFromLibrary();
            if (_promptPlaza != null) _promptPlaza.RefreshFromHost();
        }

        public void NotifyConfigChanged()
        {
            try
            {
                Ui.ConfigureIconRounding(_config.Appearance.IconRounding, _config.Appearance.IconCorner);
                lock (_sync)
                {
                    AgentPipeline.RefreshAvailability(_config);
                    ConfigStore.Save(_config);
                }
                if (_hook != null) _hook.UpdateBindings(_config.Bindings);
                if (_config.General.AutoStart) WriteAutoStartValue();
            }
            catch (Exception ex)
            {
                Log.Error("应用配置失败", ex);
            }
        }

        public void SetAutoStart(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null) throw new InvalidOperationException("无法打开开机启动注册表项");
                    if (enabled) key.SetValue(RunValueName, BuildStartupCommand(), RegistryValueKind.String);
                    else if (key.GetValue(RunValueName) != null) key.DeleteValue(RunValueName, false);
                }
                _config.General.AutoStart = enabled;
                ConfigStore.Save(_config);
                Log.Info("开机启动: " + (enabled ? "开启" : "关闭"));
            }
            catch (Exception ex)
            {
                Log.Error("设置开机启动失败", ex);
                _config.General.AutoStart = GetAutoStart();
                ShowToast("无法修改开机启动：" + ex.Message);
            }
        }

        public bool GetAutoStart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    return key.GetValue(RunValueName) != null;
                }
            }
            catch
            {
                return false;
            }
        }

        private void WriteAutoStartValue()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null)
                        key.SetValue(RunValueName, BuildStartupCommand(), RegistryValueKind.String);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("更新开机启动路径失败: " + ex.Message);
            }
        }

        private string BuildStartupCommand()
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            string cmd = "\"" + exe + "\"";
            if (!string.IsNullOrEmpty(AppPaths.CustomDir))
                cmd += " --config \"" + AppPaths.CustomDir + "\"";
            else if (AppPaths.Portable)
                cmd += " --portable";
            return cmd;
        }

        public void OpenConfigFolder()
        {
            OpenFolder(AppPaths.BaseDir);
        }

        public void OpenLogsFolder()
        {
            OpenFolder(AppPaths.LogsDir);
        }

        private void OpenFolder(string path)
        {
            try
            {
                if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                Log.Warn("打开目录失败: " + ex.Message);
                ShowToast("无法打开目录。");
            }
        }

        public void ShowSettings()
        {
            if (_disposed) return;
            if (_settings != null)
            {
                if (_settings.WindowState == WindowState.Minimized)
                    SystemCommands.RestoreWindow(_settings);
                _settings.Activate();
                return;
            }
            try
            {
                _settings = new SettingsWindow(this);
                _settings.Closed += delegate { _settings = null; };
                _settings.Show();
                _settings.Activate();
            }
            catch (Exception ex)
            {
                Log.Error("打开设置失败", ex);
                ShowToast("无法打开设置窗口：" + ex.Message);
            }
        }

        public void ShowToast(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (_tray != null) _tray.ShowBalloon(Brand.DisplayName, message, WinForms.ToolTipIcon.Info, 2600);
        }

        private void BeginToast(string message)
        {
            _ui.BeginInvoke(new Action(delegate { ShowToast(message); }));
        }

        private void SchedulePromptShortcutNotice()
        {
            if (_promptNoticeTimer != null) return;
            _promptNoticeTimer = new DispatcherTimer();
            _promptNoticeTimer.Interval = TimeSpan.FromMilliseconds(1600);
            _promptNoticeTimer.Tick += delegate
            {
                _promptNoticeTimer.Stop();
                _config.General.PromptShortcutNotice = false;
                ConfigStore.Save(_config);
                ShowToast("双击手势已关闭，点按现在即时响应。提示词面板默认快捷键为 Ctrl + Alt + Space，可在设置中修改或重新开启双击。");
            };
            _promptNoticeTimer.Start();
        }

        public void ExitApp()
        {
            if (_disposed) return;
            try { ConfigStore.Save(_config); }
            catch { }
            try { _prompts.FlushSave(); }
            catch { }
            _disposed = true;
            Application.Current.Shutdown();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                if (_hook != null) { try { _hook.Dispose(); } catch { } _hook = null; }
                if (_tray != null) { try { _tray.Dispose(); } catch { } _tray = null; }
                return;
            }
            _disposed = true;
            try { _prompts.FlushSave(); } catch { }
            if (_startRingTimer != null) _startRingTimer.Stop();
            if (_previewTimer != null) _previewTimer.Stop();
            if (_hook != null)
            {
                try
                {
                    _hook.TriggerTap -= OnHookTap;
                    _hook.TriggerShowMenu -= OnHookShowMenu;
                    _hook.TriggerCommit -= OnHookCommit;
                    _hook.TriggerCancel -= OnHookCancel;
                    _hook.TriggerPrompt -= OnHookPrompt;
                    _hook.LearnCompleted -= OnHookLearnCompleted;
                    _hook.LearnCancelled -= OnHookLearnCancelled;
                    _hook.Dispose();
                }
                catch (Exception ex) { Log.Warn("释放钩子失败: " + ex.Message); }
                _hook = null;
            }
            if (_ring != null)
            {
                try { _ring.CloseImmediately(); } catch { }
                _ring = null;
            }
            if (_promptPalette != null)
            {
                try { _promptPalette.CloseNow(); } catch { }
                _promptPalette = null;
            }
            if (_promptPlaza != null)
            {
                try { _promptPlaza.Close(); } catch { }
                _promptPlaza = null;
            }
            if (_discover != null)
            {
                try { _discover.Close(); } catch { }
                _discover = null;
            }
            if (_tray != null)
            {
                try { _tray.Dispose(); } catch { }
                _tray = null;
            }
        }
    }

    internal sealed class RadialApp : Application
    {
        private AppController _controller;
        private readonly AppConfig _config;
        private readonly bool _firstLaunch;
        private readonly bool _openSettings;
        private readonly bool _openRing;
        private readonly bool _openPlaza;
        private readonly bool _openPrompt;
        private readonly bool _openDiscover;
        private readonly string _eventName;

        public RadialApp(AppConfig config, bool firstLaunch, bool openSettings, bool openRing,
            bool openPlaza, bool openPrompt, bool openDiscover, string eventName)
        {
            _config = config;
            _firstLaunch = firstLaunch;
            _openSettings = openSettings;
            _openRing = openRing;
            _openPlaza = openPlaza;
            _openPrompt = openPrompt;
            _openDiscover = openDiscover;
            _eventName = eventName;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            DispatcherUnhandledException += OnDispatcherUnhandledException;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs args)
            {
                Log.Error("未处理异常", args.ExceptionObject as Exception);
            };

            _controller = new AppController(_config, _firstLaunch, _openSettings, _openRing,
                _openPlaza, _openPrompt, _openDiscover, _eventName);
            _controller.EnableSingleInstanceListener();
            _controller.Start();
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log.Error("界面线程异常", e.Exception);
            e.Handled = true;
            if (_controller != null)
                _controller.ShowToast("发生了一个界面错误，已记录到日志。");
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_controller != null)
            {
                _controller.Dispose();
                _controller = null;
            }
            base.OnExit(e);
        }
    }
}
