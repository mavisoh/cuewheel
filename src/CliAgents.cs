using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace CopilotRadial
{
    internal static class CliSupport
    {
        public const string KindClaude = "claude";
        public const string KindCodex = "codex";
        public const string KindPi = "pi";

        private static readonly string[] CommandExtensions = { ".exe", ".cmd", ".bat", ".ps1", "" };

        public static string CommandFor(string kind)
        {
            if (string.Equals(kind, KindClaude, StringComparison.OrdinalIgnoreCase)) return "claude";
            if (string.Equals(kind, KindCodex, StringComparison.OrdinalIgnoreCase)) return "codex";
            if (string.Equals(kind, KindPi, StringComparison.OrdinalIgnoreCase)) return "pi";
            return "";
        }

        public static bool IsAvailable(string kind)
        {
            string command = CommandFor(kind);
            return !string.IsNullOrEmpty(command) && FindCommand(command) != null;
        }

        public static string FindCommand(string command)
        {
            if (string.IsNullOrEmpty(command)) return null;
            List<string> dirs = new List<string>();
            string path = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(path))
            {
                string[] parts = path.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    string dir = parts[i].Trim().Trim('"');
                    if (!string.IsNullOrEmpty(dir) && !dirs.Contains(dir)) dirs.Add(dir);
                }
            }
            AddIfMissing(dirs, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
            AddIfMissing(dirs, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));

            for (int d = 0; d < dirs.Count; d++)
            {
                for (int e = 0; e < CommandExtensions.Length; e++)
                {
                    try
                    {
                        string candidate = Path.Combine(dirs[d], command + CommandExtensions[e]);
                        if (File.Exists(candidate)) return candidate;
                    }
                    catch
                    {
                    }
                }
            }
            return null;
        }

        private static void AddIfMissing(List<string> dirs, string dir)
        {
            if (!string.IsNullOrEmpty(dir) && !dirs.Contains(dir)) dirs.Add(dir);
        }

        public static string PowerShellPath()
        {
            try
            {
                string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
                if (!string.IsNullOrEmpty(system))
                {
                    string path = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
                    if (File.Exists(path)) return path;
                }
            }
            catch
            {
            }
            return "powershell.exe";
        }

        public static List<AgentConfig> Discover(bool forceIcons)
        {
            List<AgentConfig> list = new List<AgentConfig>();
            AddDiscovered(list, KindClaude, "Claude CLI", "Claude", "D97757", forceIcons);
            AddDiscovered(list, KindCodex, "Codex CLI", "Codex", "10A37F", forceIcons);
            AddDiscovered(list, KindPi, "Pi CLI", "Pi", "8B7CF6", forceIcons);
            return list;
        }

        private static void AddDiscovered(List<AgentConfig> list, string kind, string name, string shortName,
            string accent, bool forceIcons)
        {
            if (!IsAvailable(kind)) return;
            string sig = "cli:" + kind;
            AgentConfig a = new AgentConfig();
            a.Id = "auto-" + IconExtractor.Sha1(sig).Substring(0, 12);
            a.Name = name;
            a.ShortName = shortName;
            a.Category = "assistant";
            a.TargetType = TargetTypes.Cli;
            a.Target = PowerShellPath();
            a.CliKind = kind;
            a.Aumid = "";
            a.Accent = accent;
            a.Source = AgentSources.Auto;
            a.Enabled = true;
            a.AddedAt = DateTime.Now.Ticks;
            a.ProcessHints = new List<string> { CommandFor(kind), name };
            a.RuntimeAvailable = true;
            a.RuntimeNote = "";
            a.IconFile = IconExtractor.EnsureResourceIcon(sig, "cli-" + kind + ".png", forceIcons);
            if (string.IsNullOrEmpty(a.IconFile))
                a.IconFile = IconExtractor.EnsureIcon(sig, null, name, accent, forceIcons);
            list.Add(a);
        }

        public static AgentAction Launch(AgentConfig agent)
        {
            string kind = agent == null ? "" : (agent.CliKind ?? "").ToLowerInvariant();
            if (!IsAvailable(kind))
                return Fail(agent, "找不到 " + CommandFor(kind) + " 命令，请确认已安装并加入 PATH");
            try
            {
                string arguments;
                if (kind == KindClaude)
                {
                    string script = EnsureClaudeScript();
                    if (string.IsNullOrEmpty(script) || !File.Exists(script))
                        return Fail(agent, "无法准备 Claude 会话选择器");
                    arguments = "-NoLogo -NoExit -ExecutionPolicy Bypass -File \"" + script + "\"";
                }
                else if (kind == KindCodex)
                {
                    arguments = "-NoLogo -NoExit -ExecutionPolicy Bypass -Command " +
                        "\"$Host.UI.RawUI.WindowTitle = 'Codex CLI'; codex resume --all\"";
                }
                else
                {
                    arguments = "-NoLogo -NoExit -ExecutionPolicy Bypass -Command " +
                        "\"$Host.UI.RawUI.WindowTitle = 'Pi CLI'; pi --resume\"";
                }

                string workDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(agent.WorkingDirectory) && Directory.Exists(agent.WorkingDirectory))
                    workDir = agent.WorkingDirectory;

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = PowerShellPath();
                psi.Arguments = arguments;
                psi.WorkingDirectory = workDir;
                psi.UseShellExecute = true;
                Process.Start(psi);
                AgentAction ok = new AgentAction();
                ok.Kind = AgentActionKind.Launched;
                ok.Agent = agent;
                ok.Message = "正在打开 " + agent.Name;
                Log.Info(ok.Message);
                return ok;
            }
            catch (Exception ex)
            {
                Log.Error("启动命令行智能体失败: " + agent.Name, ex);
                return Fail(agent, "打开“" + agent.Name + "”失败：" + ex.Message);
            }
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

        public static string EnsureClaudeScript()
        {
            try
            {
                string path = Path.Combine(AppPaths.ToolsDir, "claude-sessions.ps1");
                string text = ReadResource("claude-sessions.ps1");
                if (text == null)
                {
                    string fallback = Path.Combine(AppPaths.ExeDir, "assets", "claude-sessions.ps1");
                    if (File.Exists(fallback)) text = File.ReadAllText(fallback, Encoding.UTF8);
                }
                if (string.IsNullOrEmpty(text)) return path;

                text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
                bool write = !File.Exists(path);
                if (!write)
                {
                    try { write = !string.Equals(File.ReadAllText(path, Encoding.UTF8), text, StringComparison.Ordinal); }
                    catch { write = true; }
                }
                if (write)
                {
                    File.WriteAllText(path, text, new UTF8Encoding(true));
                    Log.Info("已更新 Claude 会话选择器: " + path);
                }
                return path;
            }
            catch (Exception ex)
            {
                Log.Warn("准备 Claude 会话选择器失败: " + ex.Message);
                return null;
            }
        }

        private static string ReadResource(string name)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(name))
                {
                    if (s == null) return null;
                    using (StreamReader reader = new StreamReader(s, Encoding.UTF8, true))
                        return reader.ReadToEnd();
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
