using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace CopilotRadial
{
    internal enum AgentActionKind
    {
        None,
        Launched,
        Focused,
        Minimized,
        Failed
    }

    internal sealed class AgentAction
    {
        public AgentActionKind Kind;
        public AgentConfig Agent;
        public string Message = "";

        public bool Ok
        {
            get { return Kind == AgentActionKind.Launched || Kind == AgentActionKind.Focused || Kind == AgentActionKind.Minimized; }
        }
    }

    internal static class AgentLauncher
    {
        private sealed class CachedWindow
        {
            public IntPtr Hwnd;
            public uint Pid;
        }

        // Resolving an agent window means walking every top-level window,
        // opening each process for its path and AUMID, and scoring all of
        // them. That is unnecessary on the common second tap: remember the
        // exact window we last used, validate it cheaply, and only fall back
        // to a full enumeration when the handle is gone or has been reused.
        private static readonly object CacheSync = new object();
        private static readonly Dictionary<string, CachedWindow> WindowCache =
            new Dictionary<string, CachedWindow>(StringComparer.OrdinalIgnoreCase);

        public static AgentAction Toggle(AgentConfig agent, List<AgentConfig> allAgents)
        {
            if (agent == null) return Fail(null, "没有设置默认智能体");
            if (agent.TargetType == TargetTypes.Uri || agent.TargetType == TargetTypes.Cli)
            {
                List<AgentConfig> list = new List<AgentConfig>();
                list.Add(agent);
                return Launch(agent, list);
            }

            IntPtr cached;
            if (TryGetCachedWindow(agent, out cached))
            {
                if (Nat.GetForegroundWindow() == cached)
                {
                    Nat.MinimizeWindow(cached);
                    return Done(AgentActionKind.Minimized, agent, "已最小化 " + agent.Name);
                }
                Nat.ForceForeground(cached);
                return Done(AgentActionKind.Focused, agent, "已切换到 " + agent.Name);
            }

            List<TopWindow> windows = Nat.EnumerateTopWindows(null);
            TopWindow best = FindBestWindow(agent, allAgents, windows);
            TopWindow fg = FindForegroundWindow(windows);

            if (fg != null && IsClearlyAgentWindow(agent, allAgents, fg))
            {
                RememberWindow(agent, fg.Hwnd);
                Nat.MinimizeWindow(fg.Hwnd);
                return Done(AgentActionKind.Minimized, agent, "已最小化 " + agent.Name);
            }
            if (best != null)
            {
                RememberWindow(agent, best.Hwnd);
                Nat.ForceForeground(best.Hwnd);
                return Done(AgentActionKind.Focused, agent, "已切换到 " + agent.Name);
            }
            return Launch(agent, allAgents);
        }

        public static AgentAction Open(AgentConfig agent, List<AgentConfig> allAgents)
        {
            if (agent == null) return Fail(null, "没有可打开的智能体");
            if (agent.TargetType == TargetTypes.Uri || agent.TargetType == TargetTypes.Cli)
            {
                List<AgentConfig> list = new List<AgentConfig>();
                list.Add(agent);
                return Launch(agent, list);
            }

            IntPtr cached;
            if (TryGetCachedWindow(agent, out cached))
            {
                Nat.ForceForeground(cached);
                return Done(AgentActionKind.Focused, agent, "已切换到 " + agent.Name);
            }

            List<TopWindow> windows = Nat.EnumerateTopWindows(null);
            TopWindow best = FindBestWindow(agent, allAgents, windows);
            if (best != null)
            {
                RememberWindow(agent, best.Hwnd);
                Nat.ForceForeground(best.Hwnd);
                return Done(AgentActionKind.Focused, agent, "已切换到 " + agent.Name);
            }
            return Launch(agent, allAgents);
        }

        public static AgentAction OpenOrToggleDefault(AgentConfig agent, List<AgentConfig> allAgents)
        {
            return Toggle(agent, allAgents);
        }

        private static string CacheKey(AgentConfig agent)
        {
            if (agent == null) return "";
            return (agent.Id ?? "") + "\n" +
                   (agent.Aumid ?? "") + "\n" +
                   (agent.Target ?? "") + "\n" +
                   (agent.Name ?? "");
        }

        private static bool TryGetCachedWindow(AgentConfig agent, out IntPtr hwnd)
        {
            hwnd = IntPtr.Zero;
            string key = CacheKey(agent);
            if (key.Length == 0) return false;
            CachedWindow cached;
            lock (CacheSync)
            {
                if (!WindowCache.TryGetValue(key, out cached) || cached == null) return false;
            }
            if (!Nat.IsWindow(cached.Hwnd) || !Nat.IsWindowVisible(cached.Hwnd) ||
                Nat.IsCloaked(cached.Hwnd))
            {
                ForgetWindow(key);
                return false;
            }
            uint pid;
            Nat.GetWindowThreadProcessId(cached.Hwnd, out pid);
            if (pid != cached.Pid)
            {
                ForgetWindow(key);
                return false;
            }
            hwnd = cached.Hwnd;
            return true;
        }

        private static void RememberWindow(AgentConfig agent, IntPtr hwnd)
        {
            if (agent == null || hwnd == IntPtr.Zero) return;
            string key = CacheKey(agent);
            if (key.Length == 0) return;
            uint pid;
            Nat.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0) return;
            CachedWindow cached = new CachedWindow();
            cached.Hwnd = hwnd;
            cached.Pid = pid;
            lock (CacheSync)
            {
                WindowCache[key] = cached;
            }
        }

        private static void ForgetWindow(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (CacheSync)
            {
                WindowCache.Remove(key);
            }
        }

        private static AgentAction Done(AgentActionKind kind, AgentConfig agent, string message)
        {
            AgentAction r = new AgentAction();
            r.Kind = kind;
            r.Agent = agent;
            r.Message = message;
            Log.Info(message);
            return r;
        }

        private static AgentAction Fail(AgentConfig agent, string message)
        {
            AgentAction r = new AgentAction();
            r.Kind = AgentActionKind.Failed;
            r.Agent = agent;
            r.Message = message;
            Log.Warn(message);
            return r;
        }

        private static AgentAction Launch(AgentConfig agent, List<AgentConfig> allAgents)
        {
            if (agent == null) return Fail(null, "没有可打开的智能体");
            if (agent.TargetType == TargetTypes.Cli) return CliSupport.Launch(agent);
            string target = agent.BuildLaunchTarget();
            if (string.IsNullOrEmpty(target)) return Fail(agent, "“" + agent.Name + "”没有启动目标");

            try
            {
                if (agent.TargetType == TargetTypes.Aumid || (!File.Exists(target) && !string.IsNullOrEmpty(agent.Aumid)))
                {
                    if (TryActivateAumid(string.IsNullOrEmpty(agent.Aumid) ? target : agent.Aumid, agent.Arguments))
                    {
                        ScheduleFocus(agent, allAgents);
                        return Done(AgentActionKind.Launched, agent, "正在打开 " + agent.Name);
                    }
                }

                if (agent.TargetType == TargetTypes.Uri || IsUri(target))
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = target;
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    return Done(AgentActionKind.Launched, agent, "正在打开 " + agent.Name);
                }

                if (!File.Exists(target) && !Directory.Exists(target))
                {
                    if (!string.IsNullOrEmpty(agent.Aumid) && TryActivateAumid(agent.Aumid, agent.Arguments))
                    {
                        ScheduleFocus(agent, allAgents);
                        return Done(AgentActionKind.Launched, agent, "正在打开 " + agent.Name);
                    }
                    return Fail(agent, "找不到“" + agent.Name + "”的启动文件");
                }

                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = target;
                info.UseShellExecute = true;
                if (!string.IsNullOrEmpty(agent.Arguments)) info.Arguments = agent.Arguments;
                if (!string.IsNullOrEmpty(agent.WorkingDirectory) && Directory.Exists(agent.WorkingDirectory))
                    info.WorkingDirectory = agent.WorkingDirectory;
                else if (File.Exists(target))
                {
                    try { info.WorkingDirectory = Path.GetDirectoryName(target); }
                    catch { }
                }
                Process.Start(info);
                ScheduleFocus(agent, allAgents);
                return Done(AgentActionKind.Launched, agent, "正在打开 " + agent.Name);
            }
            catch (Exception ex)
            {
                Log.Error("启动智能体失败: " + agent.Name, ex);
                return Fail(agent, "打开“" + agent.Name + "”失败：" + ex.Message);
            }
        }

        private static bool TryActivateAumid(string aumid, string arguments)
        {
            if (string.IsNullOrEmpty(aumid)) return false;
            try
            {
                Nat.IApplicationActivationManager mgr = (Nat.IApplicationActivationManager)new Nat.ApplicationActivationManager();
                uint pid;
                int hr = mgr.ActivateApplication(aumid, arguments, 0, out pid);
                if (hr >= 0) return true;
                Log.Warn("ActivateApplication 失败 HRESULT=0x" + hr.ToString("X8") + "，尝试 explorer 备用方式");
            }
            catch (Exception ex)
            {
                Log.Warn("ActivateApplication 异常: " + ex.Message);
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "explorer.exe";
                psi.Arguments = "shell:AppsFolder\\" + aumid;
                psi.UseShellExecute = true;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("explorer 打开 AUMID 失败: " + ex.Message);
                return false;
            }
        }

        private static void ScheduleFocus(AgentConfig agent, List<AgentConfig> allAgents)
        {
            if (agent == null) return;
            AgentConfig copy = agent;
            List<AgentConfig> all = allAgents == null ? new List<AgentConfig>() : new List<AgentConfig>(allAgents);
            if (all.Count == 0) all.Add(copy);
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try
                {
                    // Check immediately, then poll quickly during the first
                    // few hundred milliseconds. A cold agent usually paints
                    // its first window in this window of time, and waiting a
                    // flat 160 ms before the first check made the launch feel
                    // noticeably slower than it was.
                    int[] delays = { 0, 40, 70, 110, 160, 220, 300, 400, 520 };
                    for (int i = 0; i < delays.Length; i++)
                    {
                        if (delays[i] > 0) Thread.Sleep(delays[i]);
                        List<TopWindow> windows = Nat.EnumerateTopWindows(null);
                        TopWindow w = FindBestWindow(copy, all, windows);
                        if (w != null)
                        {
                            RememberWindow(copy, w.Hwnd);
                            if (!w.IsForeground) Nat.ForceForeground(w.Hwnd);
                            return;
                        }
                    }
                }
                catch
                {
                }
            });
        }

        private static TopWindow FindForegroundWindow(List<TopWindow> windows)
        {
            for (int i = 0; i < windows.Count; i++)
                if (windows[i].IsForeground) return windows[i];
            return null;
        }

        private static bool IsClearlyAgentWindow(AgentConfig agent, List<AgentConfig> allAgents, TopWindow w)
        {
            int score = ScoreWindow(agent, w);
            if (score <= 0) return false;
            int rival = 0;
            if (allAgents != null)
            {
                for (int i = 0; i < allAgents.Count; i++)
                {
                    AgentConfig other = allAgents[i];
                    if (other == null || other == agent) continue;
                    int s = ScoreWindow(other, w);
                    if (s > rival) rival = s;
                }
            }
            return score > rival;
        }

        private static TopWindow FindBestWindow(AgentConfig agent, List<AgentConfig> allAgents, List<TopWindow> windows)
        {
            TopWindow best = null;
            int bestScore = 0;
            for (int i = 0; i < windows.Count; i++)
            {
                TopWindow w = windows[i];
                int score = ScoreWindow(agent, w);
                if (score <= 0) continue;

                int rival = 0;
                if (allAgents != null)
                {
                    for (int j = 0; j < allAgents.Count; j++)
                    {
                        AgentConfig other = allAgents[j];
                        if (other == null || other == agent) continue;
                        int s = ScoreWindow(other, w);
                        if (s > rival) rival = s;
                    }
                }
                if (score <= rival) continue;

                if (best == null || score > bestScore || (score == bestScore && w.IsForeground))
                {
                    best = w;
                    bestScore = score;
                }
            }
            return best;
        }

        private static int ScoreWindow(AgentConfig agent, TopWindow w)
        {
            if (agent == null || w == null) return 0;
            if (agent.TargetType == TargetTypes.Uri) return 0;

            int score = 0;
            bool processMatched = false;

            if (!string.IsNullOrEmpty(agent.Aumid) && !string.IsNullOrEmpty(w.Aumid))
            {
                if (string.Equals(agent.Aumid, w.Aumid, StringComparison.OrdinalIgnoreCase))
                {
                    score = 1200;
                    processMatched = true;
                }
            }

            if (agent.TargetType == TargetTypes.App && !string.IsNullOrEmpty(agent.Target) && !string.IsNullOrEmpty(w.ProcessPath))
            {
                if (string.Equals(NormalizePath(agent.Target), NormalizePath(w.ProcessPath), StringComparison.OrdinalIgnoreCase))
                {
                    score = Math.Max(score, 1100);
                    processMatched = true;
                }

                try
                {
                    string targetDir = Path.GetDirectoryName(agent.Target);
                    string procDir = Path.GetDirectoryName(w.ProcessPath);
                    if (!string.IsNullOrEmpty(targetDir) && !string.IsNullOrEmpty(procDir) &&
                        string.Equals(NormalizePath(targetDir), NormalizePath(procDir), StringComparison.OrdinalIgnoreCase))
                    {
                        score = Math.Max(score, 760);
                        processMatched = true;
                    }
                }
                catch
                {
                }
            }

            string procName = AppCatalog.NormalizeToken(w.ProcessName);
            string title = AppCatalog.NormalizeToken(w.Title);
            string agentName = AppCatalog.NormalizeToken(agent.Name);
            bool browser = IsBrowserProcess(w.ProcessName);
            List<string> hints = agent.ProcessHints;
            bool hasHints = hints != null && hints.Count > 0;

            // A browser tab titled "ChatGPT" is not the ChatGPT desktop app.
            // Never let a title-only match on Chrome/Edge/Firefox pull the
            // user into the web version while the real agent is closed.
            bool titleCanMatch = !browser && (!hasHints || processMatched);
            if (titleCanMatch && title.Length > 0 && agentName.Length > 0 && title == agentName)
                score = Math.Max(score, 820);

            if (hints != null)
            {
                for (int i = 0; i < hints.Count; i++)
                {
                    string hint = AppCatalog.NormalizeToken(hints[i]);
                    if (hint.Length < 4) continue;
                    if (procName.Length > 0 && procName.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        score = Math.Max(score, 700 + hint.Length * 8);
                        processMatched = true;
                        titleCanMatch = true;
                    }
                    if (titleCanMatch && title.Length > 0 && title.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0)
                        score = Math.Max(score, 480 + hint.Length * 8);
                }
            }

            if (score > 0 && w.IsForeground) score += 15;
            if (score > 0 && w.IsIconic) score -= 5;
            return score;
        }

        private static bool IsBrowserProcess(string processName)
        {
            string name = AppCatalog.NormalizeToken(processName);
            if (name.Length == 0) return false;
            return name == "chrome" || name == "msedge" || name == "msedgewebview2" ||
                   name == "firefox" || name == "brave" || name == "vivaldi" ||
                   name == "opera" || name == "operagx" || name == "chromium" ||
                   name == "iexplore" || name == "safari" || name == "thorium" ||
                   name == "librewolf";
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try { return Path.GetFullPath(path).TrimEnd('\\'); }
            catch { return path.Trim(); }
        }

        private static bool IsUri(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            int colon = target.IndexOf(':');
            if (colon <= 0) return false;
            if (target.Length > colon + 2 && target[colon + 1] == '\\' && target[colon + 2] == '\\') return false;
            if (char.IsLetter(target[0]) && colon == 1) return false;
            return true;
        }
    }
}
