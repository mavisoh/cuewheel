using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace CopilotRadial
{
    internal sealed class TriggerHook : IDisposable
    {
        private enum Source
        {
            None,
            Primary,
            Alternate,
            RightCtrl,
            MouseBack,
            MouseForward,
            Prompt
        }

        private sealed class Snapshot
        {
            public TriggerBinding Primary;
            public TriggerBinding Alternate;
            public TriggerBinding Prompt;
            public bool RightCtrl;
            public bool MouseBack;
            public bool MouseForward;
            public int HoldMs;
            public bool PromptDoubleTapRightCtrl;
            public bool PromptDoubleTapPrimary;
            public int PromptDoubleTapMs;
        }

        public event Action TriggerTap;
        public event Action TriggerShowMenu;
        public event Action TriggerCommit;
        public event Action TriggerCancel;
        public event Action TriggerPrompt;
        public event Action<TriggerBinding> LearnCompleted;
        public event Action LearnCancelled;

        private readonly object _sync = new object();
        private Snapshot _snap;
        private Thread _thread;
        private uint _threadId;
        private int _threadManagedId;
        private IntPtr _kbHook;
        private IntPtr _mouseHook;
        private Nat.LowLevelKeyboardProc _kbProc;
        private Nat.LowLevelMouseProc _mouseProc;
        private readonly ManualResetEvent _ready = new ManualResetEvent(false);
        private volatile bool _disposed;
        private volatile bool _learning;
        private volatile bool _menuOpen;
        private volatile bool _installed;
        private volatile string _installError = "";

        private Source _source;
        private int _sourceVk;
        private int _sourceMouseButton;
        private long _downTs;
        private bool _longFired;
        private bool _rcUsedAsModifier;
        private bool _holdTimerOn;
        private IntPtr _holdTimerId;
        private bool _swallowWinUp;
        private bool _escSuppressUp;
        private int _pendingKeyUp = -1;
        private int _pendingMouseUp = 0;
        private int _promptVk;
        private bool _deferredTap;
        private Source _deferredSource;
        private int _deferredVk;
        private bool _doubleTimerOn;
        private IntPtr _doubleTimerId;
        private readonly HashSet<int> _down = new HashSet<int>();
        private readonly HashSet<int> _suppressedDown = new HashSet<int>();
        private readonly HashSet<int> _mouseSuppressed = new HashSet<int>();

        private const int TIMER_HOLD = 1;
        private const int TIMER_DOUBLE = 2;
        private static readonly IntPtr SyntheticWinUpMark = new IntPtr(0x4357454C);

        public TriggerHook()
        {
            _snap = MakeSnapshot(BindingConfig.CreateDefault());
        }

        public bool Installed { get { return _installed; } }
        public string InstallError { get { return _installError; } }
        public bool MenuOpen { get { return _menuOpen; } }
        public bool IsLearning { get { return _learning; } }

        public void UpdateBindings(BindingConfig bindings)
        {
            lock (_sync)
            {
                _snap = MakeSnapshot(bindings ?? BindingConfig.CreateDefault());
            }
        }

        private Snapshot MakeSnapshot(BindingConfig b)
        {
            Snapshot s = new Snapshot();
            s.Primary = b.Primary == null ? TriggerBinding.CreateDefaultCopilot() : b.Primary.Clone();
            s.Alternate = b.Alternate == null ? TriggerBinding.CreateDisabled() : b.Alternate.Clone();
            s.Prompt = b.Prompt == null ? TriggerBinding.CreateDisabled() : b.Prompt.Clone();
            s.RightCtrl = b.RightCtrl;
            s.MouseBack = b.MouseBack;
            s.MouseForward = b.MouseForward;
            s.HoldMs = b.HoldMs <= 0 ? 280 : b.HoldMs;
            s.PromptDoubleTapRightCtrl = b.PromptDoubleTapRightCtrl;
            s.PromptDoubleTapPrimary = b.PromptDoubleTapPrimary;
            s.PromptDoubleTapMs = b.PromptDoubleTapMs <= 0 ? 320 : b.PromptDoubleTapMs;
            return s;
        }

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(HookThreadProc);
            _thread.IsBackground = true;
            _thread.Name = "CopilotRadial.InputHook";
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _ready.WaitOne(2000);
        }

        public void SetLearning(bool learning)
        {
            _learning = learning;
            if (learning)
            {
                _menuOpen = false;
                _source = Source.None;
                StopHoldTimer();
                DropDeferredTap();
            }
        }

        public void SetMenuOpen(bool open)
        {
            _menuOpen = open;
            if (!open) StopHoldTimer();
            else DropDeferredTap();
        }

        public void BeginPreview()
        {
            _menuOpen = true;
            _source = Source.None;
            _longFired = false;
            _rcUsedAsModifier = false;
            DropDeferredTap();
        }

        public void EndPreview()
        {
            _menuOpen = false;
            _source = Source.None;
            _longFired = false;
        }

        public void CancelFromUi()
        {
            _menuOpen = false;
            StopHoldTimer();
            RememberPendingSuppression();
            _source = Source.None;
            _longFired = false;
            _rcUsedAsModifier = false;
            DropDeferredTap();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_threadId != 0) Nat.PostThreadMessage(_threadId, Nat.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
            try
            {
                if (_thread != null) _thread.Join(1500);
            }
            catch { }
            try
            {
                if (_kbHook != IntPtr.Zero) Nat.UnhookWindowsHookEx(_kbHook);
                if (_mouseHook != IntPtr.Zero) Nat.UnhookWindowsHookEx(_mouseHook);
            }
            catch { }
            _kbHook = IntPtr.Zero;
            _mouseHook = IntPtr.Zero;
        }

        private void HookThreadProc()
        {
            _threadId = Nat.GetCurrentThreadId();
            _threadManagedId = Thread.CurrentThread.ManagedThreadId;
            try
            {
                _kbProc = new Nat.LowLevelKeyboardProc(KeyboardProc);
                _mouseProc = new Nat.LowLevelMouseProc(MouseProc);
                IntPtr module = Nat.GetModuleHandle(null);
                _kbHook = Nat.SetWindowsHookEx(Nat.WH_KEYBOARD_LL, _kbProc, module, 0);
                _mouseHook = Nat.SetWindowsHookEx(Nat.WH_MOUSE_LL, _mouseProc, module, 0);
                if (_kbHook == IntPtr.Zero || _mouseHook == IntPtr.Zero)
                {
                    _installError = "按键监听安装失败";
                    Log.Error("低级键鼠钩子安装失败: kb=" + _kbHook + " mouse=" + _mouseHook + " err=" + Marshal.GetLastWin32Error(), null);
                }
                else
                {
                    _installed = true;
                    Log.Info("按键监听已启动");
                }

                Nat.MSG dummy;
                Nat.PeekMessage(out dummy, IntPtr.Zero, 0x0400, 0x0400, 0);
                _ready.Set();

                Nat.MSG msg;
                while (!_disposed)
                {
                    int r = Nat.GetMessage(out msg, IntPtr.Zero, 0, 0) ? 1 : 0;
                    if (r <= 0) break;
                    if (msg.message == Nat.WM_TIMER)
                    {
                        if (_holdTimerOn && msg.wParam == _holdTimerId) CheckHold();
                        else if (_doubleTimerOn && msg.wParam == _doubleTimerId) CompleteDeferredTap();
                        continue;
                    }
                    Nat.TranslateMessage(ref msg);
                    Nat.DispatchMessage(ref msg);
                }
            }
            catch (Exception ex)
            {
                _installError = ex.Message;
                Log.Error("按键监听线程异常", ex);
                _ready.Set();
            }
            finally
            {
                if (_kbHook != IntPtr.Zero) { try { Nat.UnhookWindowsHookEx(_kbHook); } catch { } _kbHook = IntPtr.Zero; }
                if (_mouseHook != IntPtr.Zero) { try { Nat.UnhookWindowsHookEx(_mouseHook); } catch { } _mouseHook = IntPtr.Zero; }
                _installed = false;
            }
        }

        private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0 || _disposed) return Nat.CallNextHookEx(_kbHook, nCode, wParam, lParam);
            try
            {
                int msg = wParam.ToInt32();
                Nat.KBDLLHOOKSTRUCT data = (Nat.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Nat.KBDLLHOOKSTRUCT));
                // The delayed Win-key release below must reach the OS but
                // must not be interpreted as another tap or long press.
                if ((data.flags & Nat.LLKHF_INJECTED) != 0 &&
                    data.dwExtraInfo == SyntheticWinUpMark)
                    return Nat.CallNextHookEx(_kbHook, nCode, wParam, lParam);
                int vk = (int)data.vkCode;
                bool isDown = msg == Nat.WM_KEYDOWN || msg == Nat.WM_SYSKEYDOWN;
                bool isUp = msg == Nat.WM_KEYUP || msg == Nat.WM_SYSKEYUP;

                if (isDown)
                {
                    if (HandleKeyDown(vk)) return new IntPtr(1);
                }
                else if (isUp)
                {
                    if (HandleKeyUp(vk)) return new IntPtr(1);
                }
            }
            catch (Exception ex)
            {
                Log.Error("键盘钩子处理异常", ex);
            }
            return Nat.CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        private bool HandleKeyDown(int vk)
        {
            bool alreadyDown = _down.Contains(vk);

            if (_learning)
            {
                if (vk == Nat.VK_ESCAPE)
                {
                    _learning = false;
                    _down.Add(vk);
                    _escSuppressUp = true;
                    RaiseLearnCancelled();
                    return true;
                }
                if (Keys.IsModifier(vk))
                {
                    _down.Add(vk);
                    return false;
                }
                TriggerBinding b = new TriggerBinding();
                b.Enabled = true;
                b.VirtualKey = vk;
                b.Ctrl = IsCtrlDown();
                b.Alt = IsAltDown();
                b.Shift = IsShiftDown();
                b.Win = IsWinDown();
                b.Label = b.Describe();
                _learning = false;
                _down.Add(vk);
                _pendingKeyUp = vk;
                if (b.Win) _swallowWinUp = true;
                RaiseLearnCompleted(b);
                return true;
            }

            if (_menuOpen)
            {
                if (vk == Nat.VK_ESCAPE)
                {
                    if (!alreadyDown)
                    {
                        _escSuppressUp = true;
                        CancelFromHook(true);
                    }
                    _down.Add(vk);
                    return true;
                }
                if (Keys.IsModifier(vk))
                {
                    _down.Add(vk);
                    return false;
                }
                if (!alreadyDown) _suppressedDown.Add(vk);
                _down.Add(vk);
                return true;
            }

            if (alreadyDown)
            {
                if (_source != Source.None && vk == _sourceVk) return _suppressForSource();
                return false;
            }

            Snapshot snap;
            lock (_sync) { snap = _snap; }

            if (Matches(snap.Prompt, vk))
            {
                DropDeferredTap();
                _promptVk = vk;
                _down.Add(vk);
                RaisePrompt();
                return true;
            }

            if (_deferredTap && !Keys.IsModifier(vk) && vk != _deferredVk)
                DropDeferredTap();

            if (_source == Source.RightCtrl && !Keys.IsModifier(vk))
            {
                _rcUsedAsModifier = true;
                StopHoldTimer();
                _source = Source.None;
                _longFired = false;
            }
            else if (_source != Source.None && !Keys.IsModifier(vk) && vk != Nat.VK_ESCAPE)
            {
                RememberPendingSuppression();
                _source = Source.None;
                _longFired = false;
                StopHoldTimer();
            }

            if (vk == Nat.VK_ESCAPE)
            {
                if (_source != Source.None)
                {
                    RememberPendingSuppression();
                    _source = Source.None;
                    _longFired = false;
                    StopHoldTimer();
                    _escSuppressUp = true;
                    _down.Add(vk);
                    return true;
                }
            }

            if (Matches(snap.Primary, vk))
            {
                StartTrigger(Source.Primary, vk, 0, snap, snap.Primary.Win);
                _down.Add(vk);
                return true;
            }
            if (Matches(snap.Alternate, vk))
            {
                StartTrigger(Source.Alternate, vk, 0, snap, snap.Alternate.Win);
                _down.Add(vk);
                return true;
            }
            if (vk == Nat.VK_RCONTROL && snap.RightCtrl && _source == Source.None && !HasOtherKeysDown(vk))
            {
                StartTrigger(Source.RightCtrl, vk, 0, snap, false);
                _down.Add(vk);
                return false;
            }

            _down.Add(vk);
            return false;
        }

        private bool HandleKeyUp(int vk)
        {
            if (_pendingKeyUp == vk)
            {
                _pendingKeyUp = -1;
                _down.Remove(vk);
                ConsumeWinUp(vk);
                return true;
            }
            if (_promptVk == vk)
            {
                _promptVk = 0;
                _down.Remove(vk);
                _suppressedDown.Remove(vk);
                return true;
            }
            if (_escSuppressUp && vk == Nat.VK_ESCAPE)
            {
                _escSuppressUp = false;
                _down.Remove(vk);
                return true;
            }

            if (_menuOpen)
            {
                if (_source != Source.None && vk == _sourceVk)
                {
                    bool suppress = _source != Source.RightCtrl;
                    FinishCommit();
                    _down.Remove(vk);
                    _suppressedDown.Remove(vk);
                    if (ConsumeWinUp(vk)) suppress = true;
                    return suppress;
                }
                if (Keys.IsModifier(vk))
                {
                    _down.Remove(vk);
                    if (ConsumeWinUp(vk)) return true;
                    return false;
                }
                if (_suppressedDown.Remove(vk))
                {
                    _down.Remove(vk);
                    return true;
                }
                _down.Remove(vk);
                return false;
            }

            if (_source != Source.None && vk == _sourceVk)
            {
                bool suppress = _source != Source.RightCtrl;
                FinishTapOrCommit();
                _down.Remove(vk);
                if (ConsumeWinUp(vk)) suppress = true;
                return suppress;
            }

            _down.Remove(vk);
            if (ConsumeWinUp(vk)) return true;
            if (_source == Source.RightCtrl && vk == Nat.VK_RCONTROL)
            {
                return false;
            }
            return false;
        }

        private void StartTrigger(Source source, int vk, int mouseButton, Snapshot snap, bool bindingUsesWin)
        {
            _source = source;
            _sourceVk = vk;
            _sourceMouseButton = mouseButton;
            _downTs = Stopwatch.GetTimestamp();
            _longFired = false;
            _rcUsedAsModifier = false;
            if (bindingUsesWin) _swallowWinUp = true;
            StartHoldTimer();
        }

        private void StartHoldTimer()
        {
            if (_holdTimerOn || _threadId == 0) return;
            IntPtr id = Nat.SetTimer(IntPtr.Zero, (IntPtr)TIMER_HOLD, 12, IntPtr.Zero);
            if (id == IntPtr.Zero)
            {
                Log.Warn("长按计时器创建失败");
                return;
            }
            _holdTimerId = id;
            _holdTimerOn = true;
        }

        private void StopHoldTimer()
        {
            if (!_holdTimerOn) return;
            if (_threadId == 0 || Thread.CurrentThread.ManagedThreadId != _threadManagedId) return;
            _holdTimerOn = false;
            IntPtr id = _holdTimerId;
            _holdTimerId = IntPtr.Zero;
            if (id != IntPtr.Zero) Nat.KillTimer(IntPtr.Zero, id);
        }

        private double ElapsedMs()
        {
            long now = Stopwatch.GetTimestamp();
            return (now - _downTs) * 1000.0 / Stopwatch.Frequency;
        }

        private void CheckHold()
        {
            if (_source == Source.None || _longFired || _menuOpen)
            {
                StopHoldTimer();
                return;
            }
            Snapshot snap;
            lock (_sync) { snap = _snap; }
            if (_source == Source.RightCtrl && _rcUsedAsModifier)
            {
                StopHoldTimer();
                return;
            }
            if (ElapsedMs() >= snap.HoldMs)
            {
                _longFired = true;
                StopHoldTimer();
                DropDeferredTap();
                _menuOpen = true;
                Log.Info("长按已触发");
                RaiseShowMenu();
            }
        }

        private void FinishTapOrCommit()
        {
            Source source = _source;
            int sourceVk = _sourceVk;
            bool wasLong = _longFired;
            _source = Source.None;
            _longFired = false;
            StopHoldTimer();
            _menuOpen = false;
            _suppressedDown.Clear();
            _mouseSuppressed.Clear();
            if (wasLong)
            {
                DropDeferredTap();
                RaiseCommit();
                return;
            }

            if (_deferredTap)
            {
                if (_deferredSource == source)
                {
                    DropDeferredTap();
                    RaisePrompt();
                    return;
                }
                DropDeferredTap();
            }

            Snapshot snap;
            lock (_sync) { snap = _snap; }
            bool defer = (source == Source.RightCtrl && snap.PromptDoubleTapRightCtrl) ||
                         (source == Source.Primary && snap.PromptDoubleTapPrimary);
            if (defer)
            {
                _deferredTap = true;
                _deferredSource = source;
                _deferredVk = sourceVk;
                StartDoubleTimer(snap.PromptDoubleTapMs);
                return;
            }
            RaiseTap();
        }

        private void StartDoubleTimer(int ms)
        {
            if (_doubleTimerOn) StopDoubleTimer();
            if (_threadId == 0 || Thread.CurrentThread.ManagedThreadId != _threadManagedId)
            {
                _deferredTap = false;
                RaiseTap();
                return;
            }
            if (ms < 120) ms = 120;
            IntPtr id = Nat.SetTimer(IntPtr.Zero, (IntPtr)TIMER_DOUBLE, (uint)ms, IntPtr.Zero);
            if (id == IntPtr.Zero)
            {
                _deferredTap = false;
                RaiseTap();
                return;
            }
            _doubleTimerId = id;
            _doubleTimerOn = true;
        }

        private void StopDoubleTimer()
        {
            if (!_doubleTimerOn) return;
            if (_threadId == 0 || Thread.CurrentThread.ManagedThreadId != _threadManagedId) return;
            _doubleTimerOn = false;
            IntPtr id = _doubleTimerId;
            _doubleTimerId = IntPtr.Zero;
            if (id != IntPtr.Zero) Nat.KillTimer(IntPtr.Zero, id);
        }

        private bool ConsumeWinUp(int vk)
        {
            if (!_swallowWinUp || (vk != Nat.VK_LWIN && vk != Nat.VK_RWIN)) return false;
            _swallowWinUp = false;
            // Swallowing the physical Win release stops the shell from
            // opening Start, but it also leaves the OS believing Win is
            // still held, so the next key becomes a Win shortcut. Release a
            // synthetic copy shortly afterwards: long enough that the shell
            // ignores it as a Start-menu gesture, short enough that the user
            // never notices the temporary modifier state.
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try
                {
                    Thread.Sleep(50);
                    Nat.keybd_event((byte)(int)state, 0, Nat.KEYEVENTF_KEYUP,
                        new UIntPtr((ulong)SyntheticWinUpMark.ToInt64()));
                }
                catch { }
            }, (int)vk);
            return true;
        }

        private void CompleteDeferredTap()
        {
            if (!_deferredTap)
            {
                StopDoubleTimer();
                return;
            }
            _deferredTap = false;
            _deferredSource = Source.None;
            _deferredVk = 0;
            StopDoubleTimer();
            RaiseTap();
        }

        private void DropDeferredTap()
        {
            _deferredTap = false;
            _deferredSource = Source.None;
            _deferredVk = 0;
            StopDoubleTimer();
        }

        private void FinishCommit()
        {
            _source = Source.None;
            _longFired = false;
            _menuOpen = false;
            StopHoldTimer();
            _suppressedDown.Clear();
            _mouseSuppressed.Clear();
            DropDeferredTap();
            RaiseCommit();
        }

        private void CancelFromHook(bool raiseEvent)
        {
            RememberPendingSuppression();
            _source = Source.None;
            _longFired = false;
            _menuOpen = false;
            StopHoldTimer();
            _suppressedDown.Clear();
            _mouseSuppressed.Clear();
            DropDeferredTap();
            if (raiseEvent) RaiseCancel();
        }

        private void RememberPendingSuppression()
        {
            if (_source == Source.Primary || _source == Source.Alternate)
                _pendingKeyUp = _sourceVk;
            else if (_source == Source.MouseBack || _source == Source.MouseForward)
                _pendingMouseUp = _sourceMouseButton;
        }

        private bool _suppressForSource()
        {
            return _source == Source.Primary || _source == Source.Alternate || _source == Source.MouseBack || _source == Source.MouseForward;
        }

        private bool Matches(TriggerBinding b, int vk)
        {
            if (b == null || !b.Enabled || b.VirtualKey <= 0 || b.VirtualKey != vk) return false;
            if (b.Ctrl && !IsCtrlDown()) return false;
            if (b.Alt && !IsAltDown()) return false;
            if (b.Shift && !IsShiftDown()) return false;
            if (b.Win && !IsWinDown()) return false;
            return true;
        }

        private bool IsCtrlDown()
        {
            return IsPhysicallyDown(Nat.VK_LCONTROL) || IsPhysicallyDown(Nat.VK_RCONTROL) || IsPhysicallyDown(Nat.VK_CONTROL);
        }

        private bool IsAltDown()
        {
            return IsPhysicallyDown(Nat.VK_LMENU) || IsPhysicallyDown(Nat.VK_RMENU) || IsPhysicallyDown(Nat.VK_MENU);
        }

        private bool IsShiftDown()
        {
            return IsPhysicallyDown(Nat.VK_LSHIFT) || IsPhysicallyDown(Nat.VK_RSHIFT) || IsPhysicallyDown(Nat.VK_SHIFT);
        }

        private bool IsWinDown()
        {
            return IsPhysicallyDown(Nat.VK_LWIN) || IsPhysicallyDown(Nat.VK_RWIN);
        }

        private bool IsPhysicallyDown(int vk)
        {
            if (_down.Contains(vk)) return true;
            try { return (Nat.GetAsyncKeyState(vk) & 0x8000) != 0; }
            catch { return false; }
        }

        private bool HasOtherKeysDown(int except)
        {
            foreach (int k in _down)
                if (k != except) return true;
            return false;
        }

        private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0 || _disposed) return Nat.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            try
            {
                int msg = wParam.ToInt32();
                Nat.MSLLHOOKSTRUCT data = (Nat.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Nat.MSLLHOOKSTRUCT));
                int button = 0;
                if (msg == Nat.WM_XBUTTONDOWN || msg == Nat.WM_XBUTTONUP)
                    button = (int)((data.mouseData >> 16) & 0xFFFF);

                if (_menuOpen)
                {
                    if (msg == Nat.WM_LBUTTONDOWN)
                    {
                        _mouseSuppressed.Add(1);
                        FinishCommit();
                        return new IntPtr(1);
                    }
                    if (msg == Nat.WM_RBUTTONDOWN)
                    {
                        _mouseSuppressed.Add(2);
                        CancelFromHook(true);
                        return new IntPtr(1);
                    }
                    if (msg == Nat.WM_MBUTTONDOWN)
                    {
                        _mouseSuppressed.Add(3);
                        CancelFromHook(true);
                        return new IntPtr(1);
                    }
                    if (msg == Nat.WM_XBUTTONDOWN)
                    {
                        _mouseSuppressed.Add(100 + button);
                        return new IntPtr(1);
                    }
                    if (msg == Nat.WM_LBUTTONUP)
                    {
                        if (_mouseSuppressed.Remove(1)) return new IntPtr(1);
                        return Nat.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                    }
                    if (msg == Nat.WM_RBUTTONUP)
                    {
                        if (_mouseSuppressed.Remove(2)) return new IntPtr(1);
                        return Nat.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                    }
                    if (msg == Nat.WM_MBUTTONUP)
                    {
                        if (_mouseSuppressed.Remove(3)) return new IntPtr(1);
                        return Nat.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                    }
                    if (msg == Nat.WM_XBUTTONUP)
                    {
                        if ((_source == Source.MouseBack || _source == Source.MouseForward) && _sourceMouseButton == button)
                        {
                            _mouseSuppressed.Remove(100 + button);
                            FinishCommit();
                            return new IntPtr(1);
                        }
                        if (_mouseSuppressed.Remove(100 + button)) return new IntPtr(1);
                        return Nat.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                    }
                    if (msg == Nat.WM_MOUSEWHEEL || msg == Nat.WM_MOUSEHWHEEL) return new IntPtr(1);
                    return Nat.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                }

                Snapshot snap;
                lock (_sync) { snap = _snap; }

                if (msg == Nat.WM_XBUTTONDOWN)
                {
                    bool back = button == 1 && snap.MouseBack;
                    bool forward = button == 2 && snap.MouseForward;
                    if ((back || forward) && _source == Source.None)
                    {
                        StartTrigger(back ? Source.MouseBack : Source.MouseForward, 0, button, snap, false);
                        return new IntPtr(1);
                    }
                    if (back || forward) return new IntPtr(1);
                    return Nat.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                }

                if (msg == Nat.WM_XBUTTONUP)
                {
                    if (_pendingMouseUp == button)
                    {
                        _pendingMouseUp = 0;
                        return new IntPtr(1);
                    }
                    if (_source == Source.MouseBack || _source == Source.MouseForward)
                    {
                        if (_sourceMouseButton == button)
                        {
                            FinishTapOrCommit();
                            return new IntPtr(1);
                        }
                        return new IntPtr(1);
                    }
                    return Nat.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                }

                if (msg == Nat.WM_LBUTTONDOWN && _source == Source.MouseBack || msg == Nat.WM_LBUTTONDOWN && _source == Source.MouseForward)
                {
                    RememberPendingSuppression();
                    _source = Source.None;
                    StopHoldTimer();
                }
            }
            catch (Exception ex)
            {
                Log.Error("鼠标钩子处理异常", ex);
            }
            return Nat.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private void RaiseTap()
        {
            double ms = Perf.MsSince(_downTs);
            try { Action a = TriggerTap; if (a != null) a(); } catch (Exception ex) { Log.Error("点按处理异常", ex); }
            if (Perf.TimingLog) Log.Info("PERF tap hook: " + ms.ToString("F1") + " ms");
        }
        private void RaiseShowMenu() { try { Action a = TriggerShowMenu; if (a != null) a(); } catch (Exception ex) { Log.Error("显示轮盘异常", ex); } }
        private void RaiseCommit() { try { Action a = TriggerCommit; if (a != null) a(); } catch (Exception ex) { Log.Error("确认选择异常", ex); } }
        private void RaiseCancel() { try { Action a = TriggerCancel; if (a != null) a(); } catch (Exception ex) { Log.Error("取消选择异常", ex); } }
        private void RaisePrompt() { try { Action a = TriggerPrompt; if (a != null) a(); } catch (Exception ex) { Log.Error("显示提示词面板异常", ex); } }
        private void RaiseLearnCompleted(TriggerBinding b) { try { Action<TriggerBinding> a = LearnCompleted; if (a != null) a(b); } catch (Exception ex) { Log.Error("按键学习异常", ex); } }
        private void RaiseLearnCancelled() { try { Action a = LearnCancelled; if (a != null) a(); } catch (Exception ex) { Log.Error("按键学习取消异常", ex); } }
    }
}
