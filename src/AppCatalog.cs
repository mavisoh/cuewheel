using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CopilotRadial
{
    internal sealed class KnownApp
    {
        public string Name;
        public string Category;
        public string Accent;
        public string[] Patterns;
        public string[] Hints;
    }

    internal static class AppCatalog
    {
        private static readonly List<KnownApp> Apps = Build();

        private static List<KnownApp> Build()
        {
            List<KnownApp> list = new List<KnownApp>();

            Add(list, "GitHub Copilot", "ide", "6E40C9", new string[] { "github copilot" }, new string[] { "github copilot", "copilot" });
            Add(list, "Antigravity IDE", "ide", "3B82F6", new string[] { "antigravity ide" }, new string[] { "antigravity ide", "antigravity" });
            Add(list, "Antigravity", "assistant", "06B6D4", new string[] { "antigravity" }, new string[] { "antigravity" });
            Add(list, "Qoder IDE", "ide", "A855F7", new string[] { "qoder ide", "qoder cn ide", "qoderide" }, new string[] { "qoder ide", "qoder cn ide", "qoder" });
            Add(list, "Qoder", "assistant", "FF6A00", new string[] { "qoder cn", "qoder" }, new string[] { "qoder cn", "qoder" });
            Add(list, "ChatGPT", "assistant", "10A37F", new string[] { "chatgpt", "openai" }, new string[] { "chatgpt", "openai" });
            Add(list, "Claude", "assistant", "D97757", new string[] { "claude" }, new string[] { "claude" });
            Add(list, "Gemini", "assistant", "4285F4", new string[] { "gemini" }, new string[] { "gemini" });
            Add(list, "Copilot", "assistant", "7B61FF", new string[] { "copilot" }, new string[] { "copilot" });
            Add(list, "WorkBuddy", "assistant", "00C070", new string[] { "workbuddy", "worldbuddy" }, new string[] { "workbuddy", "worldbuddy" });
            Add(list, "Cursor", "ide", "8A8A8E", new string[] { "cursor" }, new string[] { "cursor" });
            Add(list, "Windsurf", "ide", "0EA5E9", new string[] { "windsurf" }, new string[] { "windsurf" });
            Add(list, "Trae", "ide", "16A34A", new string[] { "trae" }, new string[] { "trae" });
            Add(list, "Zed", "ide", "6E6E73", new string[] { "zed" }, new string[] { "zed" });
            Add(list, "T3 Code", "ide", "8B5CF6", new string[] { "t3 code", "t3code" }, new string[] { "t3 code", "t3code" });
            Add(list, "OpenCode", "ide", "6E6E73", new string[] { "opencode", "open code" }, new string[] { "opencode", "open code" });
            Add(list, "Paseo", "ide", "14B8A6", new string[] { "paseo" }, new string[] { "paseo" });
            Add(list, "ZCode", "ide", "2563EB", new string[] { "zcode" }, new string[] { "zcode" });
            Add(list, "Kiro", "ide", "9046FF", new string[] { "kiro" }, new string[] { "kiro" });
            Add(list, "CodeBuddy", "ide", "0EA5E9", new string[] { "codebuddy" }, new string[] { "codebuddy" });
            Add(list, "豆包", "assistant", "3370FF", new string[] { "doubao", "豆包" }, new string[] { "doubao", "豆包" });
            Add(list, "Kimi", "assistant", "8E8E93", new string[] { "kimi" }, new string[] { "kimi" });
            Add(list, "DeepSeek", "assistant", "4D6BFE", new string[] { "deepseek", "深度求索" }, new string[] { "deepseek", "深度求索" });
            Add(list, "Ollama", "assistant", "A78BFA", new string[] { "ollama" }, new string[] { "ollama" });
            Add(list, "LM Studio", "assistant", "8B5CF6", new string[] { "lm studio", "lmstudio" }, new string[] { "lm studio", "lmstudio" });
            Add(list, "Chatbox", "assistant", "4F46E5", new string[] { "chatbox" }, new string[] { "chatbox" });
            Add(list, "Cherry Studio", "assistant", "FF5C8A", new string[] { "cherry studio" }, new string[] { "cherry studio" });
            Add(list, "Perplexity", "assistant", "20808D", new string[] { "perplexity" }, new string[] { "perplexity" });
            Add(list, "Poe", "assistant", "5D5CDE", new string[] { "poe" }, new string[] { "poe" });
            Add(list, "Grok", "assistant", "8E8E93", new string[] { "grok" }, new string[] { "grok" });
            Add(list, "Monica", "assistant", "7C3AED", new string[] { "monica" }, new string[] { "monica" });
            Add(list, "通义", "assistant", "6B5BFF", new string[] { "通义", "tongyi", "qwen" }, new string[] { "通义", "tongyi", "qwen" });
            Add(list, "文心一言", "assistant", "2932E1", new string[] { "文心", "wenxin", "yiyan", "一言" }, new string[] { "文心", "wenxin", "yiyan" });
            Add(list, "腾讯元宝", "assistant", "0052D9", new string[] { "元宝", "yuanbao" }, new string[] { "元宝", "yuanbao" });
            Add(list, "智谱清言", "assistant", "3859FF", new string[] { "智谱", "chatglm", "zhipu", "glm" }, new string[] { "智谱", "chatglm", "zhipu", "glm" });
            Add(list, "海螺 AI", "assistant", "8B5CF6", new string[] { "海螺", "minimax", "hailuo" }, new string[] { "海螺", "minimax", "hailuo" });
            Add(list, "Mistral", "assistant", "FF7000", new string[] { "mistral" }, new string[] { "mistral" });
            Add(list, "Jan", "assistant", "6C5CE7", new string[] { "jan" }, new string[] { "jan" });

            return list;
        }

        private static void Add(List<KnownApp> list, string name, string cat, string accent, string[] patterns, string[] hints)
        {
            KnownApp a = new KnownApp();
            a.Name = name;
            a.Category = cat;
            a.Accent = accent;
            a.Patterns = patterns;
            a.Hints = hints;
            list.Add(a);
        }

        public static KnownApp Match(string displayName)
        {
            if (string.IsNullOrEmpty(displayName)) return null;
            string n = displayName.ToLowerInvariant();
            for (int i = 0; i < Apps.Count; i++)
            {
                KnownApp a = Apps[i];
                for (int j = 0; j < a.Patterns.Length; j++)
                {
                    string p = a.Patterns[j];
                    if (p == "poe" || p == "jan" || p == "zed" || p == "kiro")
                    {
                        if (n == p || n.StartsWith(p + " ") || n.StartsWith(p + ".") || n.EndsWith(" " + p))
                            return a;
                    }
                    else if (n.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return a;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Our own shortcut is called "CopilotRadial", which the "copilot"
        /// pattern would otherwise list as an agent that opens this app.
        /// </summary>
        public static bool IsSelf(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            try
            {
                string own = Path.GetFileName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                return string.Equals(Path.GetFileName(target), own, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static KnownApp MatchFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            string n = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
            n = n.Replace("_", " ").Replace("-", " ");
            return Match(n);
        }

        public static string CanonicalName(string displayName)
        {
            KnownApp a = Match(displayName);
            if (a != null) return a.Name;
            string name = (displayName ?? "").Trim();
            string[] remove = new string[] { " Desktop", " desktop", " App", " (Beta)", " (beta)", " - 快捷方式" };
            for (int i = 0; i < remove.Length; i++)
                if (name.EndsWith(remove[i], StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - remove[i].Length).Trim();
            return name;
        }

        public static string ShortNameFor(string canonicalName)
        {
            if (string.IsNullOrEmpty(canonicalName)) return "AI";
            string n = canonicalName.Trim();
            if (n == "Antigravity IDE") return "AGY IDE";
            if (n == "GitHub Copilot") return "Copilot";
            if (n == "Cherry Studio") return "Cherry";
            if (n == "腾讯元宝") return "元宝";
            if (n == "文心一言") return "文心";
            if (n == "智谱清言") return "智谱";
            if (n == "海螺 AI") return "海螺";
            if (n == "LM Studio") return "LM Studio";
            if (n.Length > 12) return n.Substring(0, 12);
            return n;
        }

        public static string CategoryFor(string displayName)
        {
            KnownApp a = Match(displayName);
            if (a != null) return a.Category;
            string n = (displayName ?? "").ToLowerInvariant();
            if (n.Contains(" ide") || n.Contains("studio") || n.Contains("code")) return "ide";
            return "assistant";
        }

        public static string AccentFor(string displayName)
        {
            KnownApp a = Match(displayName);
            if (a != null) return a.Accent;
            string[] palette = new string[] { "64D2FF", "BF5AF2", "FF9F0A", "30D158", "FF375F", "5E5CE6", "FF6A00", "0EA5E9" };
            int hash = 0;
            string n = displayName ?? "";
            for (int i = 0; i < n.Length; i++) hash = (hash * 31 + n[i]) & 0x7FFFFFFF;
            return palette[hash % palette.Length];
        }

        public static List<string> HintsFor(string displayName, string target, string aumid)
        {
            List<string> hints = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            KnownApp a = Match(displayName);
            if (a != null)
            {
                for (int i = 0; i < a.Hints.Length; i++)
                    if (!string.IsNullOrEmpty(a.Hints[i]) && seen.Add(a.Hints[i])) hints.Add(a.Hints[i]);
            }
            string canonical = CanonicalName(displayName);
            if (!string.IsNullOrEmpty(canonical) && seen.Add(canonical)) hints.Add(canonical);
            if (!string.IsNullOrEmpty(target))
            {
                try
                {
                    string fn = Path.GetFileNameWithoutExtension(target);
                    if (!string.IsNullOrEmpty(fn) && fn.Length > 2 && seen.Add(fn)) hints.Add(fn);
                }
                catch
                {
                }
            }
            if (!string.IsNullOrEmpty(aumid))
            {
                string tail = aumid;
                int bang = tail.IndexOf('!');
                if (bang > 0) tail = tail.Substring(0, bang);
                int dot = tail.LastIndexOf('.');
                if (dot >= 0 && dot + 1 < tail.Length) tail = tail.Substring(dot + 1);
                if (tail.Length > 2 && seen.Add(tail)) hints.Add(tail);
            }
            List<string> filtered = new List<string>();
            for (int i = 0; i < hints.Count; i++)
            {
                string token = NormalizeToken(hints[i]);
                if (token.Length < 3) continue;
                if (IsGenericHint(token)) continue;
                filtered.Add(hints[i]);
            }
            filtered.Sort(delegate(string x, string y) { return y.Length.CompareTo(x.Length); });
            return filtered;
        }

        private static bool IsGenericHint(string token)
        {
            string[] generic = new string[]
            {
                "app", "apps", "application", "windows", "window", "launcher", "desktop",
                "client", "electron", "chat", "chatapp", "aiapp", "assistant", "main",
                "bin", "x64", "x86", "setup", "installer", "update", "helper", "service",
                "codex", "openai", "google", "microsoft", "exe"
            };
            for (int i = 0; i < generic.Length; i++)
                if (token == generic[i]) return true;
            return false;
        }


        public static string NormalizeToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }
    }
}
