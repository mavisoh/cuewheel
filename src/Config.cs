using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows.Media;
using System.Xml;

namespace CopilotRadial
{
    internal static class TargetTypes
    {
        public const string App = "app";
        public const string Aumid = "aumid";
        public const string Uri = "uri";
        public const string Cli = "cli";
    }

    internal static class AgentSources
    {
        public const string Auto = "auto";
        public const string Manual = "manual";
    }

    [DataContract]
    internal sealed class TriggerBinding
    {
        [DataMember(Name = "enabled")]
        public bool Enabled;

        [DataMember(Name = "vk")]
        public int VirtualKey;

        [DataMember(Name = "ctrl")]
        public bool Ctrl;

        [DataMember(Name = "alt")]
        public bool Alt;

        [DataMember(Name = "shift")]
        public bool Shift;

        [DataMember(Name = "win")]
        public bool Win;

        [DataMember(Name = "label")]
        public string Label;

        public static TriggerBinding CreateDefaultCopilot()
        {
            TriggerBinding b = new TriggerBinding();
            b.Enabled = true;
            b.VirtualKey = Nat.VK_F23;
            b.Shift = true;
            b.Win = true;
            b.Label = "Win + Shift + F23";
            return b;
        }

        public static TriggerBinding CreateDefaultPrompt()
        {
            TriggerBinding b = new TriggerBinding();
            b.Enabled = true;
            b.VirtualKey = 0x20; // VK_SPACE
            b.Ctrl = true;
            b.Alt = true;
            b.Label = "Ctrl + Alt + Space";
            return b;
        }

        public static TriggerBinding CreateDisabled()
        {
            TriggerBinding b = new TriggerBinding();
            b.Enabled = false;
            b.VirtualKey = 0;
            b.Label = "";
            return b;
        }

        public TriggerBinding Clone()
        {
            TriggerBinding b = new TriggerBinding();
            b.Enabled = Enabled;
            b.VirtualKey = VirtualKey;
            b.Ctrl = Ctrl;
            b.Alt = Alt;
            b.Shift = Shift;
            b.Win = Win;
            b.Label = Label;
            return b;
        }

        public string Describe()
        {
            return Keys.DescribeChord(VirtualKey, Ctrl, Alt, Shift, Win);
        }
    }

    [DataContract]
    internal sealed class BindingConfig
    {
        [DataMember(Name = "primary")]
        public TriggerBinding Primary;

        [DataMember(Name = "alternate")]
        public TriggerBinding Alternate;

        [DataMember(Name = "rightCtrl")]
        public bool RightCtrl;

        [DataMember(Name = "mouseBack")]
        public bool MouseBack;

        [DataMember(Name = "mouseForward")]
        public bool MouseForward;

        [DataMember(Name = "holdMs")]
        public int HoldMs;

        [DataMember(Name = "prompt")]
        public TriggerBinding Prompt;

        [DataMember(Name = "promptDoubleTapRightCtrl")]
        public bool PromptDoubleTapRightCtrl;

        [DataMember(Name = "promptDoubleTapPrimary")]
        public bool PromptDoubleTapPrimary;

        [DataMember(Name = "promptDoubleTapMs")]
        public int PromptDoubleTapMs;

        public static BindingConfig CreateDefault()
        {
            BindingConfig b = new BindingConfig();
            b.Primary = TriggerBinding.CreateDefaultCopilot();
            b.Alternate = TriggerBinding.CreateDisabled();
            b.RightCtrl = true;
            b.MouseBack = false;
            b.MouseForward = false;
            b.HoldMs = 280;
            // The palette has its own shortcut by default. The double-tap
            // gestures remain available, but they require the single-tap
            // action to wait for the second press, which is visibly slower.
            b.Prompt = TriggerBinding.CreateDefaultPrompt();
            b.PromptDoubleTapRightCtrl = false;
            b.PromptDoubleTapPrimary = false;
            b.PromptDoubleTapMs = 320;
            return b;
        }
    }

    [DataContract]
    internal sealed class PromptSourceConfig
    {
        [DataMember(Name = "id")]
        public string Id;

        [DataMember(Name = "name")]
        public string Name;

        [DataMember(Name = "url")]
        public string Url;

        [DataMember(Name = "format")]
        public string Format;

        [DataMember(Name = "enabled")]
        public bool Enabled;

        [DataMember(Name = "lastSync")]
        public long LastSync;

        [DataMember(Name = "itemCount")]
        public int ItemCount;

        public static PromptSourceConfig Create(string id, string name, string url, string format)
        {
            PromptSourceConfig s = new PromptSourceConfig();
            s.Id = id;
            s.Name = name;
            s.Url = url;
            s.Format = format;
            s.Enabled = true;
            return s;
        }
    }

    [DataContract]
    internal sealed class PromptConfig
    {
        [DataMember(Name = "keepClipboard")]
        public bool KeepClipboard;

        [DataMember(Name = "syncOnStartup")]
        public bool SyncOnStartup;

        /// <summary>
        /// "local" keeps a parsed copy of the community library on disk;
        /// "online" loads it into memory for this session only; "off" leaves
        /// the community out entirely.
        /// </summary>
        [DataMember(Name = "communityMode")]
        public string CommunityMode;

        /// <summary>
        /// Close the floating prompt palette when it loses focus. The old
        /// behaviour only closed on Esc; this is on by default.
        /// </summary>
        [DataMember(Name = "closeOnBlur")]
        public bool CloseOnBlur;

        [DataMember(Name = "lastSync")]
        public long LastSync;

        [DataMember(Name = "sources")]
        public List<PromptSourceConfig> Sources;

        public static PromptConfig CreateDefault()
        {
            PromptConfig p = new PromptConfig();
            p.KeepClipboard = true;
            p.SyncOnStartup = false;
            p.CommunityMode = "local";
            p.CloseOnBlur = true;
            p.Sources = new List<PromptSourceConfig>();
            p.Sources.Add(PromptSourceConfig.Create("prompts-chat", "prompts.chat",
                "https://raw.githubusercontent.com/f/prompts.chat/main/prompts.csv", "prompts-chat-csv"));
            p.Sources.Add(PromptSourceConfig.Create("chatgpt-shortcut", "ChatGPT-Shortcut",
                "https://raw.githubusercontent.com/rockbenben/ChatGPT-Shortcut/main/src/data/prompt.json", "chatgpt-shortcut-json"));
            p.Sources.Add(PromptSourceConfig.Create("awesome-ai-research-writing", "AI 科研写作",
                "https://raw.githubusercontent.com/Leey21/awesome-ai-research-writing/main/README.md", "awesome-ai-research-writing-md"));
            p.Sources.Add(PromptSourceConfig.Create("awesome-prompts", "Awesome Prompts",
                "https://raw.githubusercontent.com/ai-boost/awesome-prompts/main/library/prompts.csv", "awesome-prompts-csv"));
            return p;
        }
    }

    [DataContract]
    internal sealed class AppearanceConfig
    {
        [DataMember(Name = "theme")]
        public string Theme;

        [DataMember(Name = "ringScale")]
        public double RingScale;

        [DataMember(Name = "reduceMotion")]
        public bool ReduceMotion;

        [DataMember(Name = "blur")]
        public bool Blur;

        [DataMember(Name = "noise")]
        public bool Noise;

        [DataMember(Name = "hideLabels")]
        public bool HideLabels;

        [DataMember(Name = "innerGap")]
        public double InnerGap;

        [DataMember(Name = "iconScale")]
        public double IconScale;

        [DataMember(Name = "entranceStyle")]
        public string EntranceStyle;

        [DataMember(Name = "wheelTransparency")]
        public double WheelTransparency;

        [DataMember(Name = "iconRounding")]
        public bool IconRounding;

        [DataMember(Name = "iconCorner")]
        public double IconCorner;

        public static AppearanceConfig CreateDefault()
        {
            AppearanceConfig a = new AppearanceConfig();
            a.Theme = "liquid-light";
            a.RingScale = 1.0;
            a.ReduceMotion = false;
            a.Blur = true;
            a.Noise = true;
            a.HideLabels = false;
            a.InnerGap = 1.0;
            a.IconScale = 1.0;
            a.EntranceStyle = "stagger";
            a.WheelTransparency = 0.0;
            a.IconRounding = true;
            a.IconCorner = 0.24;
            return a;
        }
    }

    [DataContract]
    internal sealed class GeneralConfig
    {
        [DataMember(Name = "autoStart")]
        public bool AutoStart;

        [DataMember(Name = "autoScan")]
        public bool AutoScan;

        [DataMember(Name = "notifications")]
        public bool Notifications;

        [DataMember(Name = "onboardingDone")]
        public bool OnboardingDone;

        [DataMember(Name = "promptShortcutNotice")]
        public bool PromptShortcutNotice;

        public static GeneralConfig CreateDefault()
        {
            GeneralConfig g = new GeneralConfig();
            g.AutoStart = false;
            g.AutoScan = true;
            g.Notifications = true;
            g.OnboardingDone = false;
            return g;
        }
    }

    [DataContract]
    internal sealed class AgentConfig
    {
        [DataMember(Name = "id")]
        public string Id;

        [DataMember(Name = "name")]
        public string Name;

        [DataMember(Name = "shortName")]
        public string ShortName;

        [DataMember(Name = "category")]
        public string Category;

        [DataMember(Name = "targetType")]
        public string TargetType;

        [DataMember(Name = "target")]
        public string Target;

        [DataMember(Name = "cliKind")]
        public string CliKind;

        [DataMember(Name = "aumid")]
        public string Aumid;

        [DataMember(Name = "arguments")]
        public string Arguments;

        [DataMember(Name = "workingDir")]
        public string WorkingDirectory;

        [DataMember(Name = "iconFile")]
        public string IconFile;

        [DataMember(Name = "accent")]
        public string Accent;

        [DataMember(Name = "enabled")]
        public bool Enabled;

        [DataMember(Name = "source")]
        public string Source;

        [DataMember(Name = "processHints")]
        public List<string> ProcessHints;

        [DataMember(Name = "addedAt")]
        public long AddedAt;

        [IgnoreDataMember]
        public bool RuntimeAvailable;

        [IgnoreDataMember]
        public string RuntimeNote;

        public bool IsAuto { get { return string.Equals(Source, AgentSources.Auto, StringComparison.OrdinalIgnoreCase); } }

        public string CardName
        {
            get { return string.IsNullOrEmpty(ShortName) ? Name : ShortName; }
        }

        public string CategoryLabel
        {
            get
            {
                if (Category == "ide") return "开发工具";
                if (Category == "other") return "其他";
                return "AI 助手";
            }
        }

        public string TargetLabel
        {
            get
            {
                if (TargetType == TargetTypes.Aumid) return "应用商店应用 · " + (Aumid ?? Target);
                if (TargetType == TargetTypes.Uri) return Target;
                if (TargetType == TargetTypes.Cli) return "命令行 · " + CliSupport.CommandFor(CliKind);
                if (!string.IsNullOrEmpty(Target))
                {
                    string file = Path.GetFileName(Target);
                    if (string.IsNullOrEmpty(file)) file = Target;
                    return file + " · " + Path.GetDirectoryName(Target);
                }
                return "未配置启动目标";
            }
        }

        public Color AccentColor
        {
            get
            {
                Color c = Palette.Hex(string.IsNullOrEmpty(Accent) ? "64D2FF" : Accent);
                if (c.A == 0) c = Palette.Hex("64D2FF");
                return c;
            }
        }

        public string Signature
        {
            get
            {
                if (TargetType == TargetTypes.Cli && !string.IsNullOrEmpty(CliKind))
                    return "cli:" + CliKind.ToLowerInvariant();
                if (!string.IsNullOrEmpty(Aumid)) return "aumid:" + Aumid.ToLowerInvariant();
                if (!string.IsNullOrEmpty(Target)) return (TargetType ?? "") + ":" + Target.ToLowerInvariant();
                return "name:" + (Name ?? "").ToLowerInvariant();
            }
        }

        public bool IsTargetValid()
        {
            if (!string.IsNullOrEmpty(TargetType) && TargetType == TargetTypes.Uri)
                return !string.IsNullOrEmpty(Target);
            if (TargetType == TargetTypes.Cli)
                return CliSupport.IsAvailable(CliKind);
            if (!string.IsNullOrEmpty(Aumid)) return true;
            if (string.IsNullOrEmpty(Target)) return false;
            if (TargetType == TargetTypes.Aumid) return true;
            try
            {
                return File.Exists(Target) || Directory.Exists(Target) || Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public bool IsUsable()
        {
            return Enabled && RuntimeAvailable && IsTargetValid();
        }

        public string BuildLaunchTarget()
        {
            if (!string.IsNullOrEmpty(TargetType) && TargetType == TargetTypes.Aumid)
                return Aumid ?? Target;
            if (TargetType == TargetTypes.App && !string.IsNullOrEmpty(Aumid) && !File.Exists(Target))
                return Aumid;
            return Target;
        }
    }

    [DataContract]
    internal sealed class AppConfig
    {
        [DataMember(Name = "version")]
        public int Version;

        [DataMember(Name = "defaultAgentId")]
        public string DefaultAgentId;

        [DataMember(Name = "agents")]
        public List<AgentConfig> Agents;

        [DataMember(Name = "ignoredSignatures")]
        public List<string> IgnoredSignatures;

        [DataMember(Name = "bindings")]
        public BindingConfig Bindings;

        [DataMember(Name = "appearance")]
        public AppearanceConfig Appearance;

        [DataMember(Name = "general")]
        public GeneralConfig General;

        [DataMember(Name = "prompts")]
        public PromptConfig Prompts;

        public static AppConfig CreateDefault()
        {
            AppConfig c = new AppConfig();
            c.Version = 9;
            c.DefaultAgentId = "";
            c.Agents = new List<AgentConfig>();
            c.IgnoredSignatures = new List<string>();
            c.Bindings = BindingConfig.CreateDefault();
            c.Appearance = AppearanceConfig.CreateDefault();
            c.General = GeneralConfig.CreateDefault();
            c.Prompts = PromptConfig.CreateDefault();
            return c;
        }

        public AgentConfig FindAgent(string id)
        {
            if (string.IsNullOrEmpty(id) || Agents == null) return null;
            for (int i = 0; i < Agents.Count; i++)
                if (Agents[i] != null && Agents[i].Id == id) return Agents[i];
            return null;
        }

        public AgentConfig DefaultAgent
        {
            get
            {
                AgentConfig a = FindAgent(DefaultAgentId);
                if (a != null && a.IsUsable()) return a;
                if (Agents != null)
                {
                    for (int i = 0; i < Agents.Count; i++)
                        if (Agents[i] != null && Agents[i].IsUsable()) return Agents[i];
                }
                return null;
            }
        }

        public List<AgentConfig> RingAgents
        {
            get
            {
                List<AgentConfig> list = new List<AgentConfig>();
                if (Agents == null) return list;
                for (int i = 0; i < Agents.Count && list.Count < 12; i++)
                {
                    AgentConfig a = Agents[i];
                    if (a != null && a.Enabled && a.IsUsable()) list.Add(a);
                }
                return list;
            }
        }

        public void Normalize()
        {
            // v3 introduced uniform icon rounding. Existing configs opt in by
            // default; the guard on Version keeps a later "off" choice intact.
            if (Version < 3)
            {
                AppearanceConfig appearance = Appearance ?? AppearanceConfig.CreateDefault();
                appearance.IconRounding = true;
                if (appearance.IconCorner <= 0) appearance.IconCorner = 0.24;
            }
            if (Version < 2) Version = 2;
            if (Version < 3) Version = 3;
            if (Version < 4) Version = 4;
            // v5 introduced the prompt palette gestures. The bool members did
            // not exist before, so an old config deserializes them as false;
            // opt existing users into the documented double-tap defaults once.
            if (Version < 5)
            {
                if (Bindings != null)
                {
                    Bindings.PromptDoubleTapRightCtrl = true;
                    Bindings.PromptDoubleTapPrimary = true;
                    Bindings.PromptDoubleTapMs = 320;
                }
                Version = 5;
            }
            // v6 introduced the community storage mode and close-on-blur.
            // Missing bools deserialize as false, so opt existing users into
            // the documented default (close on blur) exactly once.
            if (Version < 6)
            {
                if (Prompts != null)
                {
                    if (string.IsNullOrEmpty(Prompts.CommunityMode)) Prompts.CommunityMode = "local";
                    Prompts.CloseOnBlur = true;
                }
                Version = 6;
            }
            if (Agents == null) Agents = new List<AgentConfig>();
            if (IgnoredSignatures == null) IgnoredSignatures = new List<string>();
            if (Bindings == null) Bindings = BindingConfig.CreateDefault();
            if (Appearance == null) Appearance = AppearanceConfig.CreateDefault();
            if (General == null) General = GeneralConfig.CreateDefault();
            if (Prompts == null) Prompts = PromptConfig.CreateDefault();
            if (Prompts.Sources == null || Prompts.Sources.Count == 0)
                Prompts.Sources = PromptConfig.CreateDefault().Sources;
            if (string.IsNullOrEmpty(Prompts.CommunityMode)) Prompts.CommunityMode = "local";
            if (Prompts.CommunityMode != "local" &&
                Prompts.CommunityMode != "online" &&
                Prompts.CommunityMode != "off") Prompts.CommunityMode = "local";
            // v8 adds the awesome-ai-research-writing README as a real prompt
            // source. Existing installations receive it once; the user can
            // still turn it off or remove it like any other source.
            if (Version < 8)
            {
                bool hasResearchWriting = false;
                for (int i = 0; i < Prompts.Sources.Count; i++)
                {
                    PromptSourceConfig source = Prompts.Sources[i];
                    if (source != null && string.Equals(source.Id, "awesome-ai-research-writing",
                        StringComparison.OrdinalIgnoreCase))
                    {
                        hasResearchWriting = true;
                        break;
                    }
                }
                if (!hasResearchWriting)
                {
                    Prompts.Sources.Add(PromptSourceConfig.Create("awesome-ai-research-writing", "AI 科研写作",
                        "https://raw.githubusercontent.com/Leey21/awesome-ai-research-writing/main/README.md",
                        "awesome-ai-research-writing-md"));
                }
                Version = 8;
            }
            // v9 adds the ai-boost/awesome-prompts everyday prompt library.
            // It is bilingual upstream; the app imports the Chinese side.
            if (Version < 9)
            {
                bool hasAwesomePrompts = false;
                for (int i = 0; i < Prompts.Sources.Count; i++)
                {
                    PromptSourceConfig source = Prompts.Sources[i];
                    if (source != null && string.Equals(source.Id, "awesome-prompts",
                        StringComparison.OrdinalIgnoreCase))
                    {
                        hasAwesomePrompts = true;
                        break;
                    }
                }
                if (!hasAwesomePrompts)
                {
                    Prompts.Sources.Add(PromptSourceConfig.Create("awesome-prompts", "Awesome Prompts",
                        "https://raw.githubusercontent.com/ai-boost/awesome-prompts/main/library/prompts.csv",
                        "awesome-prompts-csv"));
                }
                Version = 9;
            }

            if (Bindings.Primary == null) Bindings.Primary = TriggerBinding.CreateDefaultCopilot();
            if (Bindings.Alternate == null) Bindings.Alternate = TriggerBinding.CreateDisabled();
            if (Bindings.Prompt == null) Bindings.Prompt = TriggerBinding.CreateDisabled();
            // v7 makes the prompt palette use a dedicated shortcut by default.
            // Double-tapping the summon key necessarily forces every single
            // tap to wait for the second press, which was the main source of
            // summon latency. Existing users who had the old default get the
            // dedicated shortcut once; they can re-enable either double-tap
            // gesture in Settings.
            if (Version < 7)
            {
                bool hadDoubleTap = Bindings.PromptDoubleTapRightCtrl || Bindings.PromptDoubleTapPrimary;
                if (!Bindings.Prompt.Enabled)
                {
                    Bindings.Prompt = TriggerBinding.CreateDefaultPrompt();
                }
                Bindings.PromptDoubleTapRightCtrl = false;
                Bindings.PromptDoubleTapPrimary = false;
                if (hadDoubleTap)
                {
                    General.PromptShortcutNotice = true;
                }
                Version = 7;
            }
            if (Bindings.HoldMs < 140) Bindings.HoldMs = 140;
            if (Bindings.HoldMs > 1200) Bindings.HoldMs = 1200;
            if (Bindings.PromptDoubleTapMs < 180) Bindings.PromptDoubleTapMs = 180;
            if (Bindings.PromptDoubleTapMs > 700) Bindings.PromptDoubleTapMs = 700;
            for (int i = 0; i < Prompts.Sources.Count; i++)
            {
                PromptSourceConfig src = Prompts.Sources[i];
                if (src == null) continue;
                if (string.IsNullOrEmpty(src.Id)) src.Id = "source-" + i;
                if (string.IsNullOrEmpty(src.Name)) src.Name = src.Id;
            }

            if (string.IsNullOrEmpty(Appearance.Theme)) Appearance.Theme = "liquid-light";
            if (Appearance.RingScale < 0.75) Appearance.RingScale = 0.75;
            if (Appearance.RingScale > 1.35) Appearance.RingScale = 1.35;
            if (Appearance.InnerGap <= 0) Appearance.InnerGap = 1.0;
            if (Appearance.InnerGap < 0.60) Appearance.InnerGap = 0.60;
            if (Appearance.InnerGap > 1.40) Appearance.InnerGap = 1.40;
            if (Appearance.IconScale <= 0) Appearance.IconScale = 1.0;
            if (Appearance.IconScale < 0.80) Appearance.IconScale = 0.80;
            if (Appearance.IconScale > 1.25) Appearance.IconScale = 1.25;
            if (string.IsNullOrEmpty(Appearance.EntranceStyle)) Appearance.EntranceStyle = "stagger";
            if (Appearance.EntranceStyle != "stagger" &&
                Appearance.EntranceStyle != "fade" &&
                Appearance.EntranceStyle != "spring") Appearance.EntranceStyle = "stagger";
            if (Appearance.WheelTransparency < 0) Appearance.WheelTransparency = 0;
            if (Appearance.WheelTransparency > 0.75) Appearance.WheelTransparency = 0.75;
            if (Appearance.IconCorner < 0) Appearance.IconCorner = 0;
            if (Appearance.IconCorner > 0.50) Appearance.IconCorner = 0.50;

            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<AgentConfig> clean = new List<AgentConfig>();
            for (int i = 0; i < Agents.Count; i++)
            {
                AgentConfig a = Agents[i];
                if (a == null) continue;
                if (string.IsNullOrEmpty(a.Id) || ids.Contains(a.Id))
                    a.Id = "agent-" + Guid.NewGuid().ToString("N").Substring(0, 10);
                ids.Add(a.Id);
                if (string.IsNullOrEmpty(a.Name)) a.Name = "未命名应用";
                a.Name = a.Name.Trim();
                if (string.IsNullOrEmpty(a.ShortName)) a.ShortName = AppCatalog.ShortNameFor(a.Name);
                if (string.IsNullOrEmpty(a.Category)) a.Category = "assistant";
                if (string.IsNullOrEmpty(a.TargetType)) a.TargetType = TargetTypes.App;
                if (string.IsNullOrEmpty(a.Source)) a.Source = AgentSources.Manual;
                if (a.ProcessHints == null) a.ProcessHints = new List<string>();
                if (string.IsNullOrEmpty(a.Accent)) a.Accent = "64D2FF";
                if (a.AddedAt == 0) a.AddedAt = DateTime.Now.Ticks;
                clean.Add(a);
            }
            Agents = clean;

            if (!string.IsNullOrEmpty(DefaultAgentId))
            {
                bool found = false;
                for (int i = 0; i < Agents.Count; i++)
                    if (Agents[i].Id == DefaultAgentId) { found = true; break; }
                if (!found) DefaultAgentId = "";
            }
            if (string.IsNullOrEmpty(DefaultAgentId))
            {
                for (int i = 0; i < Agents.Count; i++)
                {
                    if (Agents[i].Enabled && Agents[i].IsTargetValid())
                    {
                        DefaultAgentId = Agents[i].Id;
                        break;
                    }
                }
                if (string.IsNullOrEmpty(DefaultAgentId) && Agents.Count > 0)
                    DefaultAgentId = Agents[0].Id;
            }
        }
    }

    internal static class ConfigStore
    {
        private static readonly object Sync = new object();

        public static AppConfig Load(out bool existed)
        {
            existed = false;
            try
            {
                if (!File.Exists(AppPaths.ConfigPath)) return AppConfig.CreateDefault();
                existed = true;
                byte[] bytes = File.ReadAllBytes(AppPaths.ConfigPath);
                int offset = 0;
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) offset = 3;
                using (MemoryStream ms = new MemoryStream(bytes, offset, bytes.Length - offset))
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppConfig));
                    AppConfig cfg = ser.ReadObject(ms) as AppConfig;
                    if (cfg == null) return AppConfig.CreateDefault();
                    cfg.Normalize();
                    return cfg;
                }
            }
            catch (Exception ex)
            {
                Log.Error("读取配置失败，将使用默认配置", ex);
                return AppConfig.CreateDefault();
            }
        }

        public static bool Save(AppConfig config)
        {
            lock (Sync)
            {
                try
                {
                    if (config == null) return false;
                    config.Normalize();
                    string temp = AppPaths.ConfigPath + ".tmp";
                    using (FileStream fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (XmlDictionaryWriter writer = JsonReaderWriterFactory.CreateJsonWriter(fs, new UTF8Encoding(false), true, true, "  "))
                    {
                        DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppConfig));
                        ser.WriteObject(writer, config);
                        writer.Flush();
                    }
                    if (File.Exists(AppPaths.ConfigPath))
                    {
                        string backup = AppPaths.ConfigPath + ".bak";
                        try
                        {
                            if (File.Exists(backup)) File.Delete(backup);
                            File.Replace(temp, AppPaths.ConfigPath, backup, true);
                        }
                        catch
                        {
                            File.Copy(temp, AppPaths.ConfigPath, true);
                            File.Delete(temp);
                        }
                    }
                    else
                    {
                        File.Move(temp, AppPaths.ConfigPath);
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    Log.Error("保存配置失败", ex);
                    return false;
                }
            }
        }
    }
}
