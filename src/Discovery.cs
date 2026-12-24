using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace CopilotRadial
{
#pragma warning disable 0649
    [DataContract]
    internal sealed class DiscoveryFile
    {
        [DataMember(Name = "version")]
        public int Version;

        [DataMember(Name = "generatedAt")]
        public string GeneratedAt;

        [DataMember(Name = "source")]
        public string Source;

        [DataMember(Name = "items")]
        public List<DiscoveryItem> Items;
    }

    [DataContract]
    internal sealed class DiscoveryItem
    {
        [DataMember(Name = "kind")]
        public string Kind;

        [DataMember(Name = "name")]
        public string Name;

        [DataMember(Name = "fullName")]
        public string FullName;

        [DataMember(Name = "summary")]
        public string Summary;

        [DataMember(Name = "categories")]
        public List<string> Categories;

        [DataMember(Name = "repoUrl")]
        public string RepoUrl;

        [DataMember(Name = "homepage")]
        public string Homepage;

        [DataMember(Name = "stars")]
        public int Stars;

        // -1 means the growth snapshot has not been collected for this repo.
        [DataMember(Name = "stars7d")]
        public int Stars7d = -1;

        [DataMember(Name = "language")]
        public string Language;

        [DataMember(Name = "license")]
        public string License;

        [DataMember(Name = "updatedAt")]
        public string UpdatedAt;

        [DataMember(Name = "topics")]
        public List<string> Topics;

        [DataMember(Name = "curated")]
        public bool Curated;

        [DataMember(Name = "official")]
        public bool Official;

        public string DisplayKind
        {
            get
            {
                if (string.Equals(Kind, "mcp", StringComparison.OrdinalIgnoreCase)) return "MCP Server";
                if (string.Equals(Kind, "skill", StringComparison.OrdinalIgnoreCase)) return "Agent Skill";
                return "Agent / CLI";
            }
        }

        public string KindShort
        {
            get
            {
                if (string.Equals(Kind, "mcp", StringComparison.OrdinalIgnoreCase)) return "MCP";
                if (string.Equals(Kind, "skill", StringComparison.OrdinalIgnoreCase)) return "SKL";
                return "CLI";
            }
        }

        public string SummaryText
        {
            get { return string.IsNullOrEmpty(Summary) ? "暂无简介" : Summary; }
        }

        public string FullNameText
        {
            get { return string.IsNullOrEmpty(FullName) ? Name : FullName; }
        }

        public string StarText
        {
            get { return FormatStars(Stars); }
        }

        public string StarExactText
        {
            get { return Stars.ToString("N0"); }
        }

        public bool HasGrowth
        {
            get { return Stars7d >= 0; }
        }

        public string GrowthText
        {
            get
            {
                if (Stars7d < 0) return "";
                return "近 7 天 +" + FormatStars(Stars7d);
            }
        }

        public string GrowthExactText
        {
            get { return Stars7d < 0 ? "—" : "+" + Stars7d.ToString("N0"); }
        }

        public string UpdatedText
        {
            get { return FormatUpdated(UpdatedAt); }
        }

        public string MetaText
        {
            get
            {
                string meta = FullNameText;
                if (!string.IsNullOrEmpty(Language)) meta += " · " + Language;
                string updated = UpdatedText;
                if (!string.IsNullOrEmpty(updated)) meta += " · " + updated;
                return meta;
            }
        }

        public string LicenseText
        {
            get { return string.IsNullOrEmpty(License) ? "未标注" : License; }
        }

        public string CategoriesText
        {
            get
            {
                if (Categories == null || Categories.Count == 0) return "通用";
                return string.Join(" / ", Categories.ToArray());
            }
        }

        public string TopicsText
        {
            get
            {
                if (Topics == null || Topics.Count == 0) return "—";
                List<string> shown = new List<string>();
                for (int i = 0; i < Topics.Count && shown.Count < 6; i++)
                {
                    if (!string.IsNullOrEmpty(Topics[i])) shown.Add(Topics[i]);
                }
                return shown.Count == 0 ? "—" : string.Join(" · ", shown.ToArray());
            }
        }

        public string BadgeText
        {
            get
            {
                if (Official) return "官方";
                if (Curated) return "精选";
                return "";
            }
        }

        public bool HasBadge
        {
            get { return Official || Curated; }
        }

        public static string FormatStars(int stars)
        {
            if (stars >= 1000000) return (stars / 1000000.0).ToString("0.#") + "m";
            if (stars >= 1000) return (stars / 1000.0).ToString("0.#") + "k";
            return stars.ToString();
        }

        public static string FormatUpdated(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            DateTime date;
            if (!DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out date)) return value;
            DateTime today = DateTime.UtcNow.Date;
            int days = (int)(today - date.ToUniversalTime().Date).TotalDays;
            if (days <= 0) return "今天";
            if (days == 1) return "昨天";
            if (days < 30) return days + " 天前";
            return date.ToString("yyyy-MM-dd");
        }
    }
#pragma warning restore 0649

    internal sealed class DiscoveryCatalog
    {
        private static readonly object Sync = new object();
        private static DiscoveryCatalog _instance;

        private readonly List<DiscoveryItem> _items = new List<DiscoveryItem>();

        public string GeneratedAt = "";
        public string DataSource = "";

        public static DiscoveryCatalog Instance
        {
            get
            {
                lock (Sync)
                {
                    if (_instance == null) _instance = new DiscoveryCatalog();
                    return _instance;
                }
            }
        }

        private DiscoveryCatalog()
        {
            Load();
        }

        /// <summary>
        /// A refreshed snapshot is written here and preferred over the copy
        /// embedded in the executable, so refreshing does not require a new
        /// build. The embedded snapshot remains the fallback for first run.
        /// </summary>
        public static string LocalPath
        {
            get
            {
                string dir = AppPaths.BaseDir;
                if (string.IsNullOrEmpty(dir)) dir = AppPaths.AssetsDir;
                return Path.Combine(dir ?? "", "discovery.json");
            }
        }

        public void Reload()
        {
            lock (Sync)
            {
                Load();
            }
        }

        public List<DiscoveryItem> Snapshot()
        {
            lock (Sync)
            {
                return new List<DiscoveryItem>(_items);
            }
        }

        private void Load()
        {
            _items.Clear();
            GeneratedAt = "";
            DataSource = "";

            DiscoveryFile file = null;

            // A user-refreshed copy takes precedence over the embedded one.
            try
            {
                string local = LocalPath;
                if (!string.IsNullOrEmpty(local) && File.Exists(local))
                    file = ReadFile(local);
            }
            catch (Exception ex)
            {
                Log.Warn("读取本地发现榜单失败: " + ex.Message);
            }

            if (file == null)
            {
                try
                {
                    Assembly asm = Assembly.GetExecutingAssembly();
                    Stream stream = asm.GetManifestResourceStream("discovery.json");
                    if (stream != null) file = ReadStream(stream);
                }
                catch (Exception ex)
                {
                    Log.Warn("读取内置发现榜单失败: " + ex.Message);
                }
            }

            if (file == null && !string.IsNullOrEmpty(AppPaths.AssetsDir))
            {
                try
                {
                    string path = Path.Combine(AppPaths.AssetsDir, "discovery.json");
                    if (File.Exists(path)) file = ReadFile(path);
                }
                catch (Exception ex)
                {
                    Log.Warn("读取发现榜单文件失败: " + ex.Message);
                }
            }

            if (file != null && file.Items != null)
            {
                for (int i = 0; i < file.Items.Count; i++)
                {
                    DiscoveryItem item = file.Items[i];
                    if (item == null || string.IsNullOrEmpty(item.Name) || string.IsNullOrEmpty(item.Kind)) continue;
                    Normalize(item);
                    _items.Add(item);
                }
                GeneratedAt = file.GeneratedAt ?? "";
                DataSource = file.Source ?? "GitHub";
            }
            if (_items.Count == 0)
            {
                DiscoveryItem fallback = new DiscoveryItem();
                fallback.Kind = "mcp";
                fallback.Name = "modelcontextprotocol/servers";
                fallback.FullName = "modelcontextprotocol/servers";
                fallback.Summary = "官方 MCP 参考服务器集合";
                fallback.RepoUrl = "https://github.com/modelcontextprotocol/servers";
                fallback.Stars = 0;
                fallback.Stars7d = -1;
                fallback.Curated = true;
                fallback.Official = true;
                fallback.Topics = new List<string>();
                fallback.Categories = new List<string>();
                _items.Add(fallback);
            }
        }

        private static DiscoveryFile ReadFile(string path)
        {
            using (FileStream stream = File.OpenRead(path))
                return ReadStream(stream);
        }

        private static DiscoveryFile ReadStream(Stream stream)
        {
            using (stream)
            {
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(DiscoveryFile));
                return ser.ReadObject(stream) as DiscoveryFile;
            }
        }

        private static void Normalize(DiscoveryItem item)
        {
            if (item.Topics == null) item.Topics = new List<string>();
            if (item.Categories == null) item.Categories = new List<string>();
            if (string.IsNullOrEmpty(item.FullName)) item.FullName = item.Name;
            if (string.IsNullOrEmpty(item.RepoUrl) && !string.IsNullOrEmpty(item.FullName))
                item.RepoUrl = "https://github.com/" + item.FullName;
            if (string.IsNullOrEmpty(item.Kind)) item.Kind = "tool";

            string text = (item.Name + " " + item.Summary + " " + string.Join(" ", item.Topics.ToArray()) +
                " " + string.Join(" ", item.Categories.ToArray())).ToLowerInvariant();
            AddCategory(item, text, "科研", new string[] {
                "arxiv", "paper", "scholar", "zotero", "academic", "scientific",
                "literature", "latex", "bibtex", "bibliography", "thesis", "dissertation",
                "scholarly", "preprint", "论文", "科研", "学术", "文献", "实验室"
            });
            AddCategory(item, text, "编程", new string[] {
                "code", "coding", "developer", "programming", " ide", "git", "debug", "test", "开发", "编程", "代码"
            });
            AddCategory(item, text, "浏览器", new string[] {
                "browser", "chrome", "playwright", "crawl", "scrap", "web automation", "浏览器", "爬虫"
            });
            AddCategory(item, text, "数据", new string[] {
                "database", "sql", "postgres", "mongo", "redis", "analytics", "excel", "spreadsheet", "数据", "数据库", "表格"
            });
            AddCategory(item, text, "办公", new string[] {
                "office", "email", "gmail", "calendar", "notion", "obsidian", "slack", "document", "productivity", "办公", "文档", "笔记"
            });
            AddCategory(item, text, "设计", new string[] {
                "design", "figma", "image", "video", "audio", "chart", "diagram", "设计", "图像", "视频", "图表"
            });
            AddCategory(item, text, "营销", new string[] {
                "marketing", "seo", "social media", "growth", "advertis", "营销", "广告", "增长"
            });
        }

        private static void AddCategory(DiscoveryItem item, string text, string category, string[] keywords)
        {
            for (int i = 0; i < keywords.Length; i++)
            {
                if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (!item.Categories.Contains(category)) item.Categories.Add(category);
                    return;
                }
            }
        }

        public int TotalCount
        {
            get { return _items.Count; }
        }

        public int Count(string view)
        {
            int count = 0;
            for (int i = 0; i < _items.Count; i++)
                if (MatchesView(_items[i], view)) count++;
            return count;
        }

        public List<DiscoveryItem> Query(string view, string query, string sort)
        {
            List<DiscoveryItem> list = new List<DiscoveryItem>();
            string needle = (query ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < _items.Count; i++)
            {
                DiscoveryItem item = _items[i];
                if (!MatchesView(item, view)) continue;
                if (needle.Length > 0 && !MatchesText(item, needle)) continue;
                list.Add(item);
            }
            if (string.Equals(sort, "growth", StringComparison.OrdinalIgnoreCase))
            {
                list.Sort(delegate(DiscoveryItem a, DiscoveryItem b)
                {
                    int ga = a.Stars7d < 0 ? -1 : a.Stars7d;
                    int gb = b.Stars7d < 0 ? -1 : b.Stars7d;
                    int c = gb.CompareTo(ga);
                    if (c != 0) return c;
                    c = b.Stars.CompareTo(a.Stars);
                    return c != 0 ? c : string.Compare(a.FullNameText, b.FullNameText, StringComparison.OrdinalIgnoreCase);
                });
            }
            else if (string.Equals(sort, "updated", StringComparison.OrdinalIgnoreCase))
            {
                list.Sort(delegate(DiscoveryItem a, DiscoveryItem b)
                {
                    int c = string.Compare(b.UpdatedAt, a.UpdatedAt, StringComparison.Ordinal);
                    return c != 0 ? c : b.Stars.CompareTo(a.Stars);
                });
            }
            else if (string.Equals(sort, "name", StringComparison.OrdinalIgnoreCase))
            {
                list.Sort(delegate(DiscoveryItem a, DiscoveryItem b)
                {
                    return string.Compare(a.FullNameText, b.FullNameText, StringComparison.OrdinalIgnoreCase);
                });
            }
            else
            {
                list.Sort(delegate(DiscoveryItem a, DiscoveryItem b)
                {
                    int c = b.Stars.CompareTo(a.Stars);
                    return c != 0 ? c : string.Compare(a.FullNameText, b.FullNameText, StringComparison.OrdinalIgnoreCase);
                });
            }
            return list;
        }

        private static bool MatchesView(DiscoveryItem item, string view)
        {
            if (string.IsNullOrEmpty(view)) return true;
            if (string.Equals(view, "featured", StringComparison.OrdinalIgnoreCase))
                return item.Curated;
            if (string.Equals(view, "mcp", StringComparison.OrdinalIgnoreCase)) return string.Equals(item.Kind, "mcp", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(view, "skill", StringComparison.OrdinalIgnoreCase)) return string.Equals(item.Kind, "skill", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(view, "tool", StringComparison.OrdinalIgnoreCase)) return string.Equals(item.Kind, "tool", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(view, "research", StringComparison.OrdinalIgnoreCase)) return item.Categories.Contains("科研");
            if (string.Equals(view, "coding", StringComparison.OrdinalIgnoreCase)) return item.Categories.Contains("编程");
            if (string.Equals(view, "browser", StringComparison.OrdinalIgnoreCase)) return item.Categories.Contains("浏览器");
            if (string.Equals(view, "data", StringComparison.OrdinalIgnoreCase)) return item.Categories.Contains("数据");
            if (string.Equals(view, "office", StringComparison.OrdinalIgnoreCase)) return item.Categories.Contains("办公");
            return true;
        }

        private static bool MatchesText(DiscoveryItem item, string needle)
        {
            string text = (item.Name + " " + item.FullName + " " + item.Summary + " " + item.Language +
                " " + string.Join(" ", item.Topics.ToArray()) + " " + string.Join(" ", item.Categories.ToArray()))
                .ToLowerInvariant();
            string[] terms = needle.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < terms.Length; i++)
                if (text.IndexOf(terms[i], StringComparison.Ordinal) < 0) return false;
            return true;
        }

        public string GeneratedDateText
        {
            get
            {
                DateTime date;
                if (DateTime.TryParse(GeneratedAt, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out date))
                    return date.ToLocalTime().ToString("yyyy-MM-dd");
                return "内置快照";
            }
        }
    }
}
