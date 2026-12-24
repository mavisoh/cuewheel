using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CopilotRadial
{
    internal sealed class DiscoveryUpdateResult
    {
        public bool Success;
        public string Message;
        public int Count;
        public int NewCount;
        public string Path;
    }

    /// <summary>
    /// Refreshes the embedded discovery snapshot from GitHub's public API.
    /// The refreshed JSON is written next to config.json and is preferred by
    /// DiscoveryCatalog, so the user does not need to rebuild the executable.
    /// </summary>
    internal static class DiscoveryUpdater
    {
        private const int PerKind = 60;
        private const int MinStars = 200;

        private sealed class SearchQuery
        {
            public string Kind;
            public string Query;
            public string Label;

            public SearchQuery(string kind, string query, string label)
            {
                Kind = kind;
                Query = query;
                Label = label;
            }
        }

        private static readonly SearchQuery[] Queries = new SearchQuery[]
        {
            new SearchQuery("mcp", "topic:mcp-server mcp in:name archived:false", "MCP Servers"),
            new SearchQuery("mcp", "topic:model-context-protocol mcp in:name archived:false", "MCP Servers"),
            new SearchQuery("skill", "topic:claude-skills skill in:name archived:false", "Skills"),
            new SearchQuery("skill", "topic:agent-skills skill in:name archived:false", "Skills"),
            new SearchQuery("skill", "topic:claude-skills skills in:name archived:false", "Skills"),
            new SearchQuery("tool", "topic:ai-cli archived:false", "Agent / CLI")
        };

#pragma warning disable 0649
        [DataContract]
        private sealed class GitHubLicense
        {
            [DataMember(Name = "spdx_id")]
            public string SpdxId;
        }

        [DataContract]
        private sealed class GitHubRepo
        {
            [DataMember(Name = "full_name")]
            public string FullName;

            [DataMember(Name = "name")]
            public string Name;

            [DataMember(Name = "description")]
            public string Description;

            [DataMember(Name = "html_url")]
            public string HtmlUrl;

            [DataMember(Name = "homepage")]
            public string Homepage;

            [DataMember(Name = "stargazers_count")]
            public int Stars;

            [DataMember(Name = "language")]
            public string Language;

            [DataMember(Name = "pushed_at")]
            public string PushedAt;

            [DataMember(Name = "archived")]
            public bool Archived;

            [DataMember(Name = "fork")]
            public bool Fork;

            [DataMember(Name = "topics")]
            public List<string> Topics;

            [DataMember(Name = "license")]
            public GitHubLicense License;
        }

        [DataContract]
        private sealed class GitHubSearchResult
        {
            [DataMember(Name = "items")]
            public List<GitHubRepo> Items;
        }
#pragma warning restore 0649

        public static DiscoveryUpdateResult Refresh(List<DiscoveryItem> current, Action<int, string> progress)
        {
            DiscoveryUpdateResult result = new DiscoveryUpdateResult();
            try
            {
                Report(progress, 2, "正在连接 GitHub…");
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
                catch { }
                try { ServicePointManager.Expect100Continue = false; }
                catch { }

                string token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
                if (string.IsNullOrEmpty(token)) token = Environment.GetEnvironmentVariable("GH_TOKEN");
                bool hasToken = !string.IsNullOrEmpty(token);

                Dictionary<string, DiscoveryItem> oldItems =
                    new Dictionary<string, DiscoveryItem>(StringComparer.OrdinalIgnoreCase);
                if (current != null)
                {
                    for (int i = 0; i < current.Count; i++)
                    {
                        DiscoveryItem old = current[i];
                        if (old != null && !string.IsNullOrEmpty(old.FullName))
                            oldItems[old.FullName] = old;
                    }
                }

                Dictionary<string, DiscoveryItem> items =
                    new Dictionary<string, DiscoveryItem>(StringComparer.OrdinalIgnoreCase);
                int searchOk = 0;

                for (int q = 0; q < Queries.Length; q++)
                {
                    SearchQuery query = Queries[q];
                    Report(progress, 5 + q * 50 / Queries.Length, "正在搜索 " + query.Label + "…");
                    try
                    {
                        string uri = "https://api.github.com/search/repositories?q=" +
                            Uri.EscapeDataString(query.Query) +
                            "&sort=stars&order=desc&per_page=100";
                        string json = GetJson(uri, token);
                        GitHubSearchResult page = Deserialize<GitHubSearchResult>(json);
                        if (page != null && page.Items != null)
                        {
                            searchOk++;
                            for (int i = 0; i < page.Items.Count; i++)
                            {
                                GitHubRepo repo = page.Items[i];
                                if (repo == null || string.IsNullOrEmpty(repo.FullName)) continue;
                                AddRepo(repo, query.Kind, null, false, false, oldItems, items);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("发现榜单搜索失败: " + query.Query + " · " + ex.Message);
                    }

                    Report(progress, 5 + (q + 1) * 50 / Queries.Length, "已完成 " + query.Label);

                    if (q < Queries.Length - 1)
                        Thread.Sleep(hasToken ? 450 : 1600);
                }

                if (searchOk == 0)
                {
                    result.Success = false;
                    result.Message = "GitHub 暂时无法访问，已保留现有榜单";
                    return result;
                }

                // Curated entries are the spine of the featured view. Keep all
                // of them even if GitHub rate-limits a seed request, and merge
                // their hand-picked tags into fresh search results.
                List<DiscoveryItem> curated = new List<DiscoveryItem>();
                foreach (DiscoveryItem old in oldItems.Values)
                    if (old != null && old.Curated) curated.Add(old);

                for (int i = 0; i < curated.Count; i++)
                {
                    DiscoveryItem old = curated[i];
                    if (string.IsNullOrEmpty(old.FullName)) continue;

                    DiscoveryItem present;
                    if (items.TryGetValue(old.FullName, out present))
                    {
                        present.Kind = old.Kind;
                        present.Curated = true;
                        present.Official = present.Official || old.Official;
                        MergeTopics(present, old.Topics);
                        continue;
                    }

                    Report(progress, 55 + (i + 1) * 40 / Math.Max(1, curated.Count),
                        "正在更新精选仓库 " + (i + 1) + "/" + curated.Count + "…");
                    try
                    {
                        string uri = "https://api.github.com/repos/" + Uri.EscapeDataString(old.FullName);
                        string json = GetJson(uri, token);
                        GitHubRepo repo = Deserialize<GitHubRepo>(json);
                        if (repo != null) AddRepo(repo, old.Kind, old.Topics, true, old.Official, oldItems, items);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("发现榜单精选仓库更新失败: " + old.FullName + " · " + ex.Message);
                    }

                    if (!items.ContainsKey(old.FullName))
                    {
                        // Keep the old curated row rather than silently losing
                        // it because of a transient network error.
                        items[old.FullName] = old;
                    }
                    Thread.Sleep(hasToken ? 80 : 220);
                }

                Report(progress, 96, "正在写入本地快照…");
                List<DiscoveryItem> selected = SelectItems(items);
                int newCount = 0;
                for (int i = 0; i < selected.Count; i++)
                {
                    DiscoveryItem item = selected[i];
                    if (item != null && !oldItems.ContainsKey(item.FullName ?? "")) newCount++;
                }

                DiscoveryFile file = new DiscoveryFile();
                file.Version = 1;
                file.GeneratedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                file.Source = "GitHub topics + curated seeds";
                file.Items = selected;

                string path = DiscoveryCatalog.LocalPath;
                if (string.IsNullOrEmpty(path)) throw new Exception("找不到本地榜单路径");
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                WriteFile(path, file);

                result.Success = true;
                result.Count = selected.Count;
                result.NewCount = newCount;
                result.Path = path;
                result.Message = "已更新 " + selected.Count + " 项" +
                    (newCount > 0 ? " · 新增 " + newCount + " 项" : "") +
                    " · 近 7 天增长沿用上次快照";
                Report(progress, 100, result.Message);
                return result;
            }
            catch (Exception ex)
            {
                Log.Warn("刷新发现榜单失败: " + ex.Message);
                result.Success = false;
                result.Message = "刷新失败：" + ex.Message;
                return result;
            }
        }

        private static List<DiscoveryItem> SelectItems(Dictionary<string, DiscoveryItem> items)
        {
            List<DiscoveryItem> selected = new List<DiscoveryItem>();
            string[] kinds = new string[] { "mcp", "skill", "tool" };
            for (int k = 0; k < kinds.Length; k++)
            {
                List<DiscoveryItem> list = new List<DiscoveryItem>();
                foreach (DiscoveryItem item in items.Values)
                {
                    if (item != null && string.Equals(item.Kind, kinds[k], StringComparison.OrdinalIgnoreCase))
                        list.Add(item);
                }
                list.Sort(delegate(DiscoveryItem a, DiscoveryItem b)
                {
                    int c = b.Stars.CompareTo(a.Stars);
                    return c != 0 ? c : string.Compare(a.FullNameText, b.FullNameText, StringComparison.OrdinalIgnoreCase);
                });

                int count = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    DiscoveryItem item = list[i];
                    if (count >= PerKind && !item.Curated) continue;
                    selected.Add(item);
                    count++;
                }
            }
            return selected;
        }

        private static void AddRepo(GitHubRepo repo, string kind, List<string> extraTopics,
            bool curated, bool official, Dictionary<string, DiscoveryItem> oldItems,
            Dictionary<string, DiscoveryItem> items)
        {
            if (repo == null || string.IsNullOrEmpty(repo.FullName)) return;

            DiscoveryItem old;
            oldItems.TryGetValue(repo.FullName, out old);

            if (old != null && old.Curated)
            {
                curated = true;
                official = official || old.Official;
                if (!string.IsNullOrEmpty(old.Kind)) kind = old.Kind;
                extraTopics = MergeTopicLists(old.Topics, extraTopics);
            }

            DiscoveryItem present;
            if (items.TryGetValue(repo.FullName, out present))
            {
                if (curated) present.Curated = true;
                if (official) present.Official = true;
                MergeTopics(present, extraTopics);
                return;
            }

            if (!curated && IsNoise(repo)) return;

            DiscoveryItem item = new DiscoveryItem();
            item.Kind = kind;
            item.Name = string.IsNullOrEmpty(repo.Name) ? repo.FullName : repo.Name;
            item.FullName = repo.FullName;
            item.Summary = CleanText(repo.Description, 260);
            item.RepoUrl = string.IsNullOrEmpty(repo.HtmlUrl)
                ? "https://github.com/" + repo.FullName : repo.HtmlUrl;
            item.Homepage = repo.Homepage ?? "";
            item.Stars = repo.Stars;
            item.Stars7d = old != null ? old.Stars7d : -1;
            item.Language = repo.Language ?? "";
            item.License = "未标注";
            if (repo.License != null && !string.IsNullOrEmpty(repo.License.SpdxId) &&
                !string.Equals(repo.License.SpdxId, "NOASSERTION", StringComparison.OrdinalIgnoreCase))
                item.License = repo.License.SpdxId;
            item.UpdatedAt = FormatDate(repo.PushedAt);
            item.Topics = BuildTopics(repo.Topics, extraTopics);
            item.Curated = curated;
            item.Official = official;
            item.Categories = BuildCategories(item);
            items[repo.FullName] = item;
        }

        private static bool IsNoise(GitHubRepo repo)
        {
            if (repo.Archived || repo.Fork) return true;
            if (repo.Stars < MinStars) return true;
            string fullName = repo.FullName ?? "";
            string description = repo.Description ?? "";

            if (Regex.IsMatch(fullName, "(?i)/awesome-|awesome[-_]mcp|awesome[-_]claude")) return true;
            if (Regex.IsMatch(description, "(?i)curated list|awesome list|learning|course|curriculum|tutorial|getting started|roadmap|interview")) return true;
            if (Regex.IsMatch(description, "(?i)\\b(framework|sdk|library|module|adapter|proxy|gateway)\\b")) return true;
            if (Regex.IsMatch(fullName, "(?i)mcp-for-beginners|MCP-Chinese-Getting-Started|Awesome-MCP|mcp-agent|mcp-nest|arcade-mcp|mcp-hub|mcp-use|mcp-adapter")) return true;
            return false;
        }

        private static List<string> BuildTopics(List<string> repoTopics, List<string> extraTopics)
        {
            List<string> result = new List<string>();
            if (extraTopics != null)
            {
                for (int i = 0; i < extraTopics.Count; i++)
                {
                    string tag = (extraTopics[i] ?? "").Trim();
                    if (tag.Length > 0 && !result.Contains(tag)) result.Add(tag);
                }
            }
            if (repoTopics != null)
            {
                string[] reserved = new string[] {
                    "mcp", "mcp-server", "model-context-protocol", "ai", "llm", "agent",
                    "agents", "skills", "skill", "claude", "claude-code", "ai-cli",
                    "tool", "tools"
                };
                for (int i = 0; i < repoTopics.Count && result.Count < 8; i++)
                {
                    string tag = (repoTopics[i] ?? "").Trim();
                    if (tag.Length == 0) continue;
                    bool skip = false;
                    for (int r = 0; r < reserved.Length; r++)
                    {
                        if (string.Equals(tag, reserved[r], StringComparison.OrdinalIgnoreCase))
                        {
                            skip = true;
                            break;
                        }
                    }
                    if (!skip && !result.Contains(tag)) result.Add(tag);
                }
            }
            return result;
        }

        private static List<string> MergeTopicLists(List<string> first, List<string> second)
        {
            List<string> result = new List<string>();
            if (first != null)
            {
                for (int i = 0; i < first.Count; i++)
                    if (!string.IsNullOrEmpty(first[i]) && !result.Contains(first[i])) result.Add(first[i]);
            }
            if (second != null)
            {
                for (int i = 0; i < second.Count; i++)
                    if (!string.IsNullOrEmpty(second[i]) && !result.Contains(second[i])) result.Add(second[i]);
            }
            return result;
        }

        private static void MergeTopics(DiscoveryItem item, List<string> topics)
        {
            if (item == null || topics == null) return;
            if (item.Topics == null) item.Topics = new List<string>();
            for (int i = 0; i < topics.Count; i++)
            {
                string tag = (topics[i] ?? "").Trim();
                if (tag.Length > 0 && !item.Topics.Contains(tag)) item.Topics.Add(tag);
            }
        }

        private static List<string> BuildCategories(DiscoveryItem item)
        {
            List<string> categories = new List<string>();
            string text = ((item.Name ?? "") + " " + (item.Summary ?? "") + " " +
                string.Join(" ", (item.Topics ?? new List<string>()).ToArray())).ToLowerInvariant();
            AddCategory(categories, text, "科研",
                "arxiv|paper|scholar|zotero|academic|scientific|literature|latex|bibtex|bibliography|thesis|dissertation|scholarly|preprint|论文|科研|学术|文献|实验室");
            AddCategory(categories, text, "编程",
                "code|coding|developer|programming|\bide\b|\bgit\b|debug|\btest\b|开发|编程|代码");
            AddCategory(categories, text, "浏览器",
                "browser|chrome|playwright|crawl|scrap|web automation|浏览器|爬虫");
            AddCategory(categories, text, "数据",
                "database|sql|postgres|mongo|redis|data |analytics|excel|spreadsheet|数据|数据库|表格");
            AddCategory(categories, text, "办公",
                "office|email|gmail|calendar|notion|obsidian|slack|document|productivity|办公|文档|笔记");
            AddCategory(categories, text, "设计",
                "design|figma|image|video|audio|chart|diagram|设计|图像|视频|图表");
            AddCategory(categories, text, "营销",
                "marketing|\bseo\b|social media|growth|advertis|营销|广告|增长");
            return categories;
        }

        private static void AddCategory(List<string> categories, string text, string category, string pattern)
        {
            if (Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase) && !categories.Contains(category))
                categories.Add(category);
        }

        private static string CleanText(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return "";
            string text = WebUtility.HtmlDecode(value);
            text = Regex.Replace(text, "<[^>]+>", " ");
            text = Regex.Replace(text, "!\\[[^\\]]*\\]\\([^)]*\\)", " ");
            text = Regex.Replace(text, "\\[([^\\]]+)\\]\\([^)]*\\)", "$1");
            text = Regex.Replace(text, "\\s+", " ").Trim();
            if (max > 0 && text.Length > max)
                text = text.Substring(0, max - 1).TrimEnd() + "…";
            return text;
        }

        private static string FormatDate(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            DateTime date;
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out date))
                return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return "";
        }

        private static T Deserialize<T>(string json)
        {
            if (string.IsNullOrEmpty(json)) return default(T);
            using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(T));
                return (T)ser.ReadObject(stream);
            }
        }

        private static void WriteFile(string path, DiscoveryFile file)
        {
            string temp = path + ".tmp";
            using (FileStream stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(DiscoveryFile));
                ser.WriteObject(stream, file);
            }
            try
            {
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch
            {
                File.Copy(temp, path, true);
                try { File.Delete(temp); } catch { }
            }
        }

        private static void Report(Action<int, string> progress, int percent, string message)
        {
            if (progress == null) return;
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            progress(percent, message);
        }

        private static string GetJson(string url, string token)
        {
            try
            {
                return GetJsonOnce(url, token);
            }
            catch (WebException ex)
            {
                int code = 0;
                try
                {
                    HttpWebResponse response = ex.Response as HttpWebResponse;
                    if (response != null) code = (int)response.StatusCode;
                }
                catch { }

                if (code == 403 || code == 429)
                {
                    string hint = string.IsNullOrEmpty(token)
                        ? "；可在环境变量中设置 GITHUB_TOKEN 提高额度" : "";
                    throw new Exception("GitHub 请求额度已用完或请求过快，请稍后再试" + hint, ex);
                }
                if (code == 0 || code >= 500)
                {
                    Thread.Sleep(1200);
                    return GetJsonOnce(url, token);
                }
                throw;
            }
        }

        private static string GetJsonOnce(string url, string token)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.UserAgent = "Cuewheel-Discovery";
            request.Accept = "application/vnd.github+json";
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            if (!string.IsNullOrEmpty(token))
                request.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }
    }
}
