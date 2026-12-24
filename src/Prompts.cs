using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;

namespace CopilotRadial
{
    [DataContract]
    internal sealed class PromptItem
    {
        [DataMember(Name = "id")]
        public string Id;

        [DataMember(Name = "title")]
        public string Title;

        [DataMember(Name = "body")]
        public string Body;

        /// <summary>
        /// Short introduction/remark supplied by the community source. For
        /// ChatGPT-Shortcut the zh localization provides a Chinese remark even
        /// when the prompt body itself stays in English.
        /// </summary>
        [DataMember(Name = "description")]
        public string Description;

        [DataMember(Name = "category")]
        public string Category;

        [DataMember(Name = "tags")]
        public List<string> Tags;

        [DataMember(Name = "trigger")]
        public string Trigger;

        [DataMember(Name = "favorite")]
        public bool Favorite;

        [DataMember(Name = "source")]
        public string Source;

        [DataMember(Name = "remoteId")]
        public string RemoteId;

        [DataMember(Name = "sourceUrl")]
        public string SourceUrl;

        [DataMember(Name = "origin")]
        public string Origin;

        [DataMember(Name = "originId")]
        public string OriginId;

        [DataMember(Name = "language")]
        public string Language;

        [DataMember(Name = "updatedAt")]
        public long UpdatedAt;

        [DataMember(Name = "useCount")]
        public int UseCount;

        [DataMember(Name = "lastUsedAt")]
        public long LastUsedAt;

        /// <summary>Session-only community record. Never written to disk.</summary>
        [IgnoreDataMember]
        public bool Transient;

        public bool IsLocal
        {
            get { return string.IsNullOrEmpty(Source) || string.Equals(Source, "local", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsCommunity
        {
            get { return !IsLocal; }
        }

        public string SourceLabel
        {
            get
            {
                if (IsLocal) return "我的";
                if (string.Equals(Source, "prompts-chat", StringComparison.OrdinalIgnoreCase)) return "prompts.chat";
                if (string.Equals(Source, "chatgpt-shortcut", StringComparison.OrdinalIgnoreCase)) return "ChatGPT-Shortcut";
                if (string.Equals(Source, "awesome-ai-research-writing", StringComparison.OrdinalIgnoreCase)) return "AI 科研写作";
                if (string.Equals(Source, "awesome-prompts", StringComparison.OrdinalIgnoreCase)) return "Awesome Prompts";
                return string.IsNullOrEmpty(Source) ? "社区" : Source;
            }
        }

        public string OriginLabel
        {
            get
            {
                if (string.IsNullOrEmpty(Origin)) return "";
                if (string.Equals(Origin, "prompts-chat", StringComparison.OrdinalIgnoreCase)) return "来自 prompts.chat";
                if (string.Equals(Origin, "chatgpt-shortcut", StringComparison.OrdinalIgnoreCase)) return "来自 ChatGPT-Shortcut";
                if (string.Equals(Origin, "awesome-ai-research-writing", StringComparison.OrdinalIgnoreCase)) return "来自 AI 科研写作";
                if (string.Equals(Origin, "awesome-prompts", StringComparison.OrdinalIgnoreCase)) return "来自 Awesome Prompts";
                return "来自 " + Origin;
            }
        }

        public string LanguageLabel
        {
            get
            {
                if (string.IsNullOrEmpty(Language)) return "";
                if (string.Equals(Language, "zh", StringComparison.OrdinalIgnoreCase)) return "中文";
                if (string.Equals(Language, "en", StringComparison.OrdinalIgnoreCase)) return "English";
                return Language;
            }
        }

        public string TriggerLabel
        {
            get { return string.IsNullOrEmpty(Trigger) ? "" : ":" + Trigger; }
        }

        public string DisplayTitle
        {
            get { return string.IsNullOrEmpty(Title) ? "未命名提示词" : Title; }
        }

        public bool IsFavorite { get { return Favorite; } }

        public bool IsTransient { get { return Transient; } }

        public string FavoriteGlyph
        {
            get { return ((char)(Favorite ? 0xE735 : 0xE734)).ToString(); }
        }

        public string MetaText
        {
            get
            {
                StringBuilder sb = new StringBuilder();
                if (!string.IsNullOrEmpty(Category)) sb.Append(Category);
                if (!string.IsNullOrEmpty(Trigger))
                {
                    if (sb.Length > 0) sb.Append("  ·  ");
                    sb.Append(':').Append(Trigger);
                }
                if (!string.IsNullOrEmpty(OriginLabel))
                {
                    if (sb.Length > 0) sb.Append("  ·  ");
                    sb.Append(OriginLabel);
                }
                if (UseCount > 0)
                {
                    if (sb.Length > 0) sb.Append("  ·  ");
                    sb.Append("用过 ").Append(UseCount).Append(" 次");
                }
                return sb.ToString();
            }
        }

        public string Preview
        {
            get
            {
                string s = string.IsNullOrEmpty(Description) ? (Body ?? "") : Description;
                // Long community prompts can be tens of kilobytes. Cap before
                // Replace/Trim so list rendering does not copy the whole body
                // just to show the first 160 characters.
                if (s.Length > 400) s = s.Substring(0, 400);
                s = s.Replace("\r", " ").Replace("\n", " ").Trim();
                if (s.Length > 160) s = s.Substring(0, 160) + "…";
                return s;
            }
        }

        public PromptItem Clone()
        {
            PromptItem p = new PromptItem();
            p.Id = Id;
            p.Title = Title;
            p.Body = Body;
            p.Description = Description;
            p.Category = Category;
            p.Tags = Tags == null ? new List<string>() : new List<string>(Tags);
            p.Trigger = Trigger;
            p.Favorite = Favorite;
            p.Source = Source;
            p.RemoteId = RemoteId;
            p.SourceUrl = SourceUrl;
            p.Origin = Origin;
            p.OriginId = OriginId;
            p.Language = Language;
            p.UpdatedAt = UpdatedAt;
            p.UseCount = UseCount;
            p.LastUsedAt = LastUsedAt;
            p.Transient = Transient;
            return p;
        }
    }

    [DataContract]
    internal sealed class PromptFile
    {
        [DataMember(Name = "version")]
        public int Version;

        [DataMember(Name = "items")]
        public List<PromptItem> Items;
    }

    internal sealed class PromptCategoryCount
    {
        public string Name;
        public int Count;

        public PromptCategoryCount(string name, int count)
        {
            Name = name;
            Count = count;
        }
    }

    /// <summary>
    /// Personal prompts and community prompts live in separate stores:
    /// prompts.json stays small and fast, community.json is a disposable
    /// local cache. In online mode the community is held in memory for the
    /// session only and neither prompts.json nor community.json is touched.
    /// </summary>
    internal sealed class PromptLibrary
    {
        private readonly object _sync = new object();
        private List<PromptItem> _local = new List<PromptItem>();
        private List<PromptItem> _community = new List<PromptItem>();
        private List<PromptItem> _online = new List<PromptItem>();
        private string _mode = "local";
        private Timer _saveTimer;
        private bool _localDirty;
        private bool _communityDirty;

        public event Action Changed;

        public string CommunityMode
        {
            get { lock (_sync) { return _mode; } }
        }

        public bool IsOnlineMode { get { return string.Equals(CommunityMode, "online", StringComparison.OrdinalIgnoreCase); } }
        public bool IsOffMode { get { return string.Equals(CommunityMode, "off", StringComparison.OrdinalIgnoreCase); } }

        public int LocalCount
        {
            get { lock (_sync) { return _local.Count; } }
        }

        public int CommunityCount
        {
            get
            {
                lock (_sync)
                {
                    if (_mode == "online") return _online.Count;
                    if (_mode == "off") return 0;
                    return _community.Count;
                }
            }
        }

        public int OnlineCount
        {
            get { lock (_sync) { return _online.Count; } }
        }

        public bool HasOnlineItems
        {
            get { lock (_sync) { return _online.Count > 0; } }
        }

        public int FavoriteCount
        {
            get
            {
                lock (_sync)
                {
                    int count = 0;
                    for (int i = 0; i < _local.Count; i++)
                        if (_local[i] != null && _local[i].Favorite) count++;
                    if (_mode == "local")
                    {
                        for (int i = 0; i < _community.Count; i++)
                            if (_community[i] != null && _community[i].Favorite) count++;
                    }
                    return count;
                }
            }
        }

        public int TotalCount
        {
            get
            {
                lock (_sync)
                {
                    if (_mode == "online") return _local.Count + _online.Count;
                    if (_mode == "off") return _local.Count;
                    return _local.Count + _community.Count;
                }
            }
        }

        /// <summary>Backward-compatible alias used by the palette footer.</summary>
        public int Count { get { return TotalCount; } }

        public void Load(string communityMode)
        {
            bool hadPromptFile = false;
            bool needLocalSave = false;
            bool needCommunitySave = false;
            List<PromptItem> oldItems = null;

            _mode = NormalizeMode(communityMode);
            try
            {
                if (File.Exists(AppPaths.PromptsPath))
                {
                    hadPromptFile = true;
                    oldItems = ReadFile(AppPaths.PromptsPath);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("读取我的提示词失败: " + ex.Message);
            }

            List<PromptItem> local = new List<PromptItem>();
            List<PromptItem> oldCommunity = new List<PromptItem>();
            if (oldItems != null)
            {
                HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < oldItems.Count; i++)
                {
                    PromptItem item = oldItems[i];
                    if (item == null) continue;
                    NormalizeItem(item);
                    if (ids.Contains(item.Id)) item.Id = NewLocalId();
                    ids.Add(item.Id);
                    if (item.IsLocal) local.Add(item);
                    else oldCommunity.Add(item);
                }
            }

            List<PromptItem> cachedCommunity = null;
            if (_mode == "local" && File.Exists(AppPaths.CommunityPath))
            {
                try
                {
                    cachedCommunity = ReadFile(AppPaths.CommunityPath);
                }
                catch (Exception ex)
                {
                    Log.Warn("读取社区词库缓存失败: " + ex.Message);
                }
            }

            List<PromptItem> community = MergeCommunityLists(cachedCommunity, oldCommunity);
            for (int i = 0; i < community.Count; i++)
            {
                if (NormalizeItem(community[i])) needCommunitySave = true;
            }

            if (!hadPromptFile && local.Count == 0)
            {
                local = CreateSeedItems();
                needLocalSave = true;
            }
            if (oldCommunity.Count > 0) needCommunitySave = true;
            if (needLocalSave || oldCommunity.Count > 0 || !File.Exists(AppPaths.PromptsPath))
                needLocalSave = true;

            lock (_sync)
            {
                _local = local;
                _community = community;
                _online = new List<PromptItem>();
                if (needLocalSave) SaveLocalLocked();
                // Even in online mode, migrate community records found in an
                // old merged prompts.json into community.json first, then
                // release them from memory.
                if (needCommunitySave) SaveCommunityLocked();
                // In online/off mode the parsed community cache stays on disk
                // (so switching back is instant) but is not kept in memory.
                if (_mode != "local") _community = new List<PromptItem>();
            }

            // The old implementation kept the raw downloaded CSV/JSON next to
            // the parsed library. That duplicated ~18 MB on disk; the parsed
            // community.json is now the only cache.
            CleanupLegacySourceCaches();

            RaiseChanged();
        }

        public void SetCommunityMode(string communityMode)
        {
            string mode = NormalizeMode(communityMode);
            bool changed;
            lock (_sync)
            {
                changed = !string.Equals(_mode, mode, StringComparison.OrdinalIgnoreCase);
                if (!changed) return;
                _mode = mode;
                if (mode == "local")
                {
                    _online = new List<PromptItem>();
                    if (_community.Count == 0) _community = LoadCommunityFileLocked();
                }
                else if (mode == "online")
                {
                    _community = new List<PromptItem>();
                }
                else
                {
                    _community = new List<PromptItem>();
                    _online = new List<PromptItem>();
                }
            }
            if (changed) RaiseChanged();
        }

        public void Save()
        {
            lock (_sync)
            {
                StopSaveTimerLocked();
                SaveLocalLocked();
                if (_mode == "local") SaveCommunityLocked();
                _localDirty = false;
                _communityDirty = false;
            }
            RaiseChanged();
        }

        /// <summary>
        /// Flushes deferred metadata saves without raising Changed. Called on
        /// app exit so a quick insert followed by shutdown is not lost.
        /// </summary>
        public void FlushSave()
        {
            lock (_sync)
            {
                StopSaveTimerLocked();
                if (_localDirty || _communityDirty)
                {
                    SaveLocalLocked();
                    if (_mode == "local") SaveCommunityLocked();
                    _localDirty = false;
                    _communityDirty = false;
                }
            }
        }

        public List<PromptItem> Snapshot()
        {
            lock (_sync)
            {
                List<PromptItem> copy = new List<PromptItem>(_local.Count);
                for (int i = 0; i < _local.Count; i++)
                    if (_local[i] != null) copy.Add(_local[i].Clone());
                return copy;
            }
        }

        public PromptItem AddLocal(string title, string body, string category, List<string> tags, string trigger)
        {
            PromptItem item = new PromptItem();
            item.Id = NewLocalId();
            item.Title = Clean(title, "未命名提示词");
            item.Body = body ?? "";
            item.Category = Clean(category, "通用");
            item.Tags = CleanTags(tags);
            item.Trigger = CleanTrigger(trigger);
            item.Source = "local";
            item.UpdatedAt = DateTime.Now.Ticks;
            lock (_sync)
            {
                _local.Add(item);
                SaveLocalLocked();
            }
            RaiseChanged();
            return item;
        }

        public void UpdateLocal(PromptItem item, string title, string body, string category,
            List<string> tags, string trigger)
        {
            if (item == null) return;
            lock (_sync)
            {
                item.Title = Clean(title, "未命名提示词");
                item.Body = body ?? "";
                item.Category = Clean(category, "通用");
                item.Tags = CleanTags(tags);
                item.Trigger = CleanTrigger(trigger);
                item.UpdatedAt = DateTime.Now.Ticks;
                SaveLocalLocked();
            }
            RaiseChanged();
        }

        public void Delete(PromptItem item)
        {
            if (item == null) return;
            lock (_sync)
            {
                if (RemoveItemLocked(_local, item)) SaveLocalLocked();
                else if (RemoveItemLocked(_community, item)) SaveCommunityLocked();
            }
            RaiseChanged();
        }

        public void ToggleFavorite(PromptItem item)
        {
            if (item == null || item.Transient) return;
            lock (_sync)
            {
                if (ContainsReference(_local, item))
                {
                    item.Favorite = !item.Favorite;
                    ScheduleSaveLocked(true, false);
                }
                else if (ContainsReference(_community, item))
                {
                    item.Favorite = !item.Favorite;
                    ScheduleSaveLocked(false, true);
                }
            }
            RaiseChanged();
        }

        public void MarkUsed(PromptItem item)
        {
            if (item == null) return;
            lock (_sync)
            {
                item.UseCount++;
                item.LastUsedAt = DateTime.Now.Ticks;
                if (item.Transient) return;
                if (ContainsReference(_local, item)) ScheduleSaveLocked(true, false);
                else if (ContainsReference(_community, item)) ScheduleSaveLocked(false, true);
            }
        }

        /// <summary>
        /// Copies a community prompt into the personal library. The copy is
        /// what the user edits and keeps; the community record stays read-only.
        /// </summary>
        public PromptItem CopyToLocal(PromptItem source, out bool created)
        {
            return CopyToLocal(source, false, out created);
        }

        public PromptItem CopyToLocal(PromptItem source, bool favorite, out bool created)
        {
            created = false;
            if (source == null) return null;
            if (source.IsLocal) return source;

            string originId = !string.IsNullOrEmpty(source.OriginId)
                ? source.OriginId
                : source.Source + ":" + (source.RemoteId ?? source.Id ?? source.Title);
            PromptItem result = null;
            lock (_sync)
            {
                for (int i = 0; i < _local.Count; i++)
                {
                    PromptItem existing = _local[i];
                    if (existing == null) continue;
                    if (string.Equals(existing.OriginId, originId, StringComparison.OrdinalIgnoreCase))
                    {
                        result = existing;
                        break;
                    }
                }

                if (result == null)
                {
                    PromptItem item = source.Clone();
                    item.Id = NewLocalId();
                    item.Source = "local";
                    item.RemoteId = "";
                    item.Origin = source.Source;
                    item.OriginId = originId;
                    item.Trigger = "";
                    item.Transient = false;
                    item.Favorite = favorite;
                    item.UpdatedAt = DateTime.Now.Ticks;
                    item.UseCount = 0;
                    item.LastUsedAt = 0;
                    NormalizeItem(item);
                    _local.Add(item);
                    SaveLocalLocked();
                    created = true;
                    result = item;
                }
            }
            if (created) RaiseChanged();
            return result;
        }

        public List<PromptItem> Search(string query, string scope, string category, int limit)
        {
            return Search(query, scope, category, "", limit);
        }

        public List<PromptItem> Search(string query, string scope, string category, string source, int limit)
        {
            string q = (query ?? "").Trim();
            string categoryOverride = null;
            if (q.StartsWith("#") && q.Length > 1)
            {
                categoryOverride = q.Substring(1).Trim();
                q = "";
            }
            string qTrigger = q;
            if (qTrigger.StartsWith(":")) qTrigger = qTrigger.Substring(1).Trim();
            if (qTrigger.StartsWith("#")) qTrigger = qTrigger.Substring(1).Trim();

            List<PromptItem> sourceList;
            lock (_sync)
            {
                // One reference list instead of three temporary copies. The
                // items themselves are immutable during a search, so holding
                // references is enough.
                int capacity = _local.Count;
                if (!string.Equals(scope, "mine", StringComparison.OrdinalIgnoreCase))
                {
                    if (_mode == "online") capacity += _online.Count;
                    else if (_mode == "local") capacity += _community.Count;
                }
                sourceList = new List<PromptItem>(capacity);
                if (!string.Equals(scope, "community", StringComparison.OrdinalIgnoreCase))
                    sourceList.AddRange(_local);
                if (!string.Equals(scope, "mine", StringComparison.OrdinalIgnoreCase))
                {
                    if (_mode == "online") sourceList.AddRange(_online);
                    else if (_mode == "local") sourceList.AddRange(_community);
                }
            }

            List<Hit> hits = new List<Hit>();
            string cat = category ?? "";
            bool categoryContains = false;
            if (!string.IsNullOrEmpty(categoryOverride))
            {
                cat = categoryOverride;
                categoryContains = true;
            }
            string sourceFilter = (source ?? "").Trim();
            for (int i = 0; i < sourceList.Count; i++)
            {
                PromptItem item = sourceList[i];
                if (item == null) continue;
                if (string.Equals(scope, "mine", StringComparison.OrdinalIgnoreCase) && !item.IsLocal) continue;
                if (string.Equals(scope, "community", StringComparison.OrdinalIgnoreCase) && item.IsLocal) continue;
                if (string.Equals(scope, "favorite", StringComparison.OrdinalIgnoreCase) && !item.Favorite) continue;
                if (sourceFilter.Length > 0 &&
                    !string.Equals(item.Source, sourceFilter, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(cat) && cat != "全部分类")
                {
                    string itemCategory = item.Category ?? "";
                    bool match = categoryContains
                        ? itemCategory.IndexOf(cat, StringComparison.OrdinalIgnoreCase) >= 0
                        : string.Equals(itemCategory, cat, StringComparison.OrdinalIgnoreCase);
                    if (!match) continue;
                }

                int score = 0;
                if (q.Length > 0)
                {
                    // Search without allocating lowercase copies of every
                    // title/body/tag on each keystroke. With a community
                    // library this is the difference between several MB of
                    // garbage per keypress and effectively none.
                    string title = item.Title ?? "";
                    string body = item.Body ?? "";
                    string trigger = item.Trigger ?? "";
                    string itemCat = item.Category ?? "";

                    if (trigger.Length > 0 && qTrigger.Length > 0)
                    {
                        if (string.Equals(trigger, qTrigger, StringComparison.OrdinalIgnoreCase)) score += 1400;
                        else if (trigger.StartsWith(qTrigger, StringComparison.OrdinalIgnoreCase)) score += 1000;
                        else if (trigger.IndexOf(qTrigger, StringComparison.OrdinalIgnoreCase) >= 0) score += 560;
                    }
                    if (string.Equals(title, q, StringComparison.OrdinalIgnoreCase)) score += 900;
                    else if (title.StartsWith(q, StringComparison.OrdinalIgnoreCase)) score += 600;
                    else if (title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) score += 320;
                    if (itemCat.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) score += 150;
                    if (TagsContain(item.Tags, q)) score += 130;
                    if (body.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) score += 70;
                    if (q.Length >= 2 && score == 0 && Fuzzy(title, q)) score += 45;
                    if (score == 0) continue;
                }

                if (item.Favorite) score += 40;
                long used = item.LastUsedAt;
                if (used > 0)
                {
                    long age = DateTime.Now.Ticks - used;
                    if (age > 0)
                    {
                        double days = age / (double)TimeSpan.TicksPerDay;
                        if (days < 1) score += 28;
                        else if (days < 7) score += 14;
                        else if (days < 30) score += 5;
                    }
                }
                if (item.UseCount > 0) score += Math.Min(18, item.UseCount);

                Hit h = new Hit();
                h.Item = item;
                h.Score = score;
                hits.Add(h);
            }

            hits.Sort(delegate(Hit a, Hit b)
            {
                int c = b.Score.CompareTo(a.Score);
                if (c != 0) return c;
                c = b.Item.Favorite.CompareTo(a.Item.Favorite);
                if (c != 0) return c;
                c = b.Item.LastUsedAt.CompareTo(a.Item.LastUsedAt);
                if (c != 0) return c;
                c = b.Item.UpdatedAt.CompareTo(a.Item.UpdatedAt);
                if (c != 0) return c;
                return string.Compare(a.Item.Title, b.Item.Title, StringComparison.OrdinalIgnoreCase);
            });

            int max = limit <= 0 ? 500 : limit;
            List<PromptItem> result = new List<PromptItem>();
            for (int i = 0; i < hits.Count && result.Count < max; i++) result.Add(hits[i].Item);
            return result;
        }

        public List<PromptCategoryCount> Categories(string scope, string source = "")
        {
            List<PromptItem> sourceList;
            lock (_sync)
            {
                // One reference list instead of three temporary copies. The
                // items themselves are immutable during a search, so holding
                // references is enough.
                int capacity = _local.Count;
                if (!string.Equals(scope, "mine", StringComparison.OrdinalIgnoreCase))
                {
                    if (_mode == "online") capacity += _online.Count;
                    else if (_mode == "local") capacity += _community.Count;
                }
                sourceList = new List<PromptItem>(capacity);
                if (!string.Equals(scope, "community", StringComparison.OrdinalIgnoreCase))
                    sourceList.AddRange(_local);
                if (!string.Equals(scope, "mine", StringComparison.OrdinalIgnoreCase))
                {
                    if (_mode == "online") sourceList.AddRange(_online);
                    else if (_mode == "local") sourceList.AddRange(_community);
                }
            }

            string sourceFilter = (source ?? "").Trim();
            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < sourceList.Count; i++)
            {
                PromptItem item = sourceList[i];
                if (item == null) continue;
                if (string.Equals(scope, "favorite", StringComparison.OrdinalIgnoreCase) && !item.Favorite) continue;
                if (string.Equals(scope, "mine", StringComparison.OrdinalIgnoreCase) && !item.IsLocal) continue;
                if (string.Equals(scope, "community", StringComparison.OrdinalIgnoreCase) && item.IsLocal) continue;
                if (sourceFilter.Length > 0 &&
                    !string.Equals(item.Source, sourceFilter, StringComparison.OrdinalIgnoreCase)) continue;
                string cat = Clean(item.Category, "通用");
                int n;
                counts.TryGetValue(cat, out n);
                counts[cat] = n + 1;
            }
            List<KeyValuePair<string, int>> list = new List<KeyValuePair<string, int>>(counts);
            list.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b)
            {
                int c = b.Value.CompareTo(a.Value);
                if (c != 0) return c;
                return string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
            });
            List<PromptCategoryCount> result = new List<PromptCategoryCount>();
            for (int i = 0; i < list.Count; i++) result.Add(new PromptCategoryCount(list[i].Key, list[i].Value));
            return result;
        }

        public int MergeCommunity(string sourceId, List<PromptItem> incoming)
        {
            if (incoming == null) return 0;
            int changed = 0;
            lock (_sync)
            {
                Dictionary<string, PromptItem> existing = new Dictionary<string, PromptItem>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < _community.Count; i++)
                {
                    PromptItem old = _community[i];
                    if (old == null) continue;
                    if (string.Equals(old.Source, sourceId, StringComparison.OrdinalIgnoreCase))
                        existing[old.RemoteId ?? old.Id] = old;
                }

                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < incoming.Count; i++)
                {
                    PromptItem add = incoming[i];
                    if (add == null || string.IsNullOrEmpty(add.RemoteId)) continue;
                    add.Source = sourceId;
                    add.Id = sourceId + ":" + add.RemoteId;
                    add.Transient = false;
                    if (NormalizeItem(add)) changed++;
                    seen.Add(add.RemoteId);
                    PromptItem old;
                    if (existing.TryGetValue(add.RemoteId, out old))
                    {
                        add.Favorite = old.Favorite;
                        add.UseCount = old.UseCount;
                        add.LastUsedAt = old.LastUsedAt;
                        add.Origin = old.Origin;
                        add.OriginId = old.OriginId;
                        add.UpdatedAt = old.UpdatedAt == 0 ? add.UpdatedAt : old.UpdatedAt;
                        int index = _community.IndexOf(old);
                        if (index >= 0) _community[index] = add; else _community.Add(add);
                    }
                    else
                    {
                        _community.Add(add);
                    }
                    changed++;
                }

                // Community items removed upstream disappear locally, except
                // favorites, which the user explicitly pinned.
                for (int i = _community.Count - 1; i >= 0; i--)
                {
                    PromptItem item = _community[i];
                    if (item == null) continue;
                    if (!string.Equals(item.Source, sourceId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (seen.Contains(item.RemoteId ?? "")) continue;
                    if (item.Favorite) continue;
                    _community.RemoveAt(i);
                    changed++;
                }
                SaveCommunityLocked();
            }
            RaiseChanged();
            return changed;
        }

        public void SetOnlineItems(List<PromptItem> items)
        {
            List<PromptItem> prepared = new List<PromptItem>();
            if (items != null)
            {
                HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < items.Count; i++)
                {
                    PromptItem item = items[i];
                    if (item == null) continue;
                    PromptItem copy = item.Clone();
                    copy.Transient = true;
                    copy.Favorite = false;
                    copy.UseCount = 0;
                    copy.LastUsedAt = 0;
                    NormalizeItem(copy);
                    if (string.IsNullOrEmpty(copy.Id) || ids.Contains(copy.Id))
                        copy.Id = copy.Source + ":" + (copy.RemoteId ?? Guid.NewGuid().ToString("N").Substring(0, 10));
                    ids.Add(copy.Id);
                    prepared.Add(copy);
                }
            }
            lock (_sync)
            {
                _online = prepared;
                if (_mode != "online") _mode = "online";
            }
            RaiseChanged();
        }

        public void ClearOnlineItems()
        {
            lock (_sync) { _online = new List<PromptItem>(); }
            RaiseChanged();
        }

        public int ClearCommunity()
        {
            int removed = 0;
            lock (_sync)
            {
                removed = _community.Count + _online.Count;
                _community = new List<PromptItem>();
                _online = new List<PromptItem>();
                try { if (File.Exists(AppPaths.CommunityPath)) File.Delete(AppPaths.CommunityPath); }
                catch (Exception ex) { Log.Warn("删除社区词库缓存失败: " + ex.Message); }
                CleanupLegacySourceCaches();
            }
            RaiseChanged();
            return removed;
        }

        public int ImportJson(string path)
        {
            int count = 0;
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                int offset = 0;
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) offset = 3;
                using (MemoryStream ms = new MemoryStream(bytes, offset, bytes.Length - offset))
                {
                    DataContractJsonSerializer fileSer = new DataContractJsonSerializer(typeof(PromptFile));
                    PromptFile file = null;
                    try { file = fileSer.ReadObject(ms) as PromptFile; }
                    catch { }
                    if (file != null && file.Items != null)
                    {
                        for (int i = 0; i < file.Items.Count; i++)
                        {
                            PromptItem item = file.Items[i];
                            if (item == null || string.IsNullOrEmpty(item.Title)) continue;
                            AddImported(item);
                            count++;
                        }
                    }
                }
                if (count == 0)
                {
                    // Also accept a bare JSON array of prompt objects.
                    using (MemoryStream ms = new MemoryStream(bytes, offset, bytes.Length - offset))
                    {
                        DataContractJsonSerializer listSer = new DataContractJsonSerializer(typeof(List<PromptItem>));
                        List<PromptItem> list = listSer.ReadObject(ms) as List<PromptItem>;
                        if (list != null)
                        {
                            for (int i = 0; i < list.Count; i++)
                            {
                                PromptItem item = list[i];
                                if (item == null || string.IsNullOrEmpty(item.Title)) continue;
                                AddImported(item);
                                count++;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("导入提示词失败: " + ex.Message);
            }
            if (count > 0) Save();
            return count;
        }

        public int ImportCsv(string path)
        {
            int count = 0;
            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                List<string[]> rows = Csv.Parse(text);
                if (rows.Count < 2) return 0;
                int titleIndex = -1;
                int bodyIndex = -1;
                for (int i = 0; i < rows[0].Length; i++)
                {
                    string h = (rows[0][i] ?? "").Trim().ToLowerInvariant();
                    if (h == "act" || h == "title") titleIndex = i;
                    if (h == "prompt" || h == "body") bodyIndex = i;
                }
                if (titleIndex < 0) titleIndex = 0;
                if (bodyIndex < 0) bodyIndex = 1;
                for (int r = 1; r < rows.Count; r++)
                {
                    string[] row = rows[r];
                    if (row == null) continue;
                    string title = titleIndex < row.Length ? (row[titleIndex] ?? "").Trim() : "";
                    string body = bodyIndex < row.Length ? (row[bodyIndex] ?? "").Trim() : "";
                    if (title.Length == 0 || body.Length == 0) continue;
                    PromptItem item = new PromptItem();
                    item.Title = title;
                    item.Body = body;
                    item.Source = "local";
                    AddImported(item);
                    count++;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("导入 CSV 失败: " + ex.Message);
            }
            if (count > 0) Save();
            return count;
        }

        /// <summary>Exports the personal library only; the community cache is disposable.</summary>
        public bool ExportJson(string path)
        {
            try
            {
                PromptFile file = new PromptFile();
                file.Version = 2;
                file.Items = Snapshot();
                using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                using (XmlDictionaryWriter writer = JsonReaderWriterFactory.CreateJsonWriter(
                    fs, new UTF8Encoding(false), true, true, "  "))
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(PromptFile));
                    ser.WriteObject(writer, file);
                    writer.Flush();
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("导出提示词失败: " + ex.Message);
                return false;
            }
        }

        public long CommunityDiskBytes
        {
            get { return SafeFileSize(AppPaths.CommunityPath); }
        }

        public long PersonalDiskBytes
        {
            get { return SafeFileSize(AppPaths.PromptsPath); }
        }

        public long LegacyCacheBytes
        {
            get
            {
                long total = 0;
                try
                {
                    if (!Directory.Exists(AppPaths.PromptSourcesDir)) return 0;
                    string[] files = Directory.GetFiles(AppPaths.PromptSourcesDir, "*.cache");
                    for (int i = 0; i < files.Length; i++)
                        total += SafeFileSize(files[i]);
                }
                catch { }
                return total;
            }
        }

        private void AddImported(PromptItem item)
        {
            PromptItem add = item.Clone();
            add.Id = NewLocalId();
            add.Source = "local";
            add.RemoteId = "";
            add.Transient = false;
            add.Favorite = false;
            add.UpdatedAt = DateTime.Now.Ticks;
            add.UseCount = 0;
            add.LastUsedAt = 0;
            NormalizeItem(add);
            lock (_sync)
            {
                _local.Add(add);
                SaveLocalLocked();
            }
        }

        private void ScheduleSaveLocked(bool local, bool community)
        {
            if (local) _localDirty = true;
            if (community) _communityDirty = true;
            if (_saveTimer == null)
            {
                _saveTimer = new Timer(delegate
                {
                    lock (_sync)
                    {
                        if (_saveTimer != null) { _saveTimer.Dispose(); _saveTimer = null; }
                        if (_localDirty) { SaveLocalLocked(); _localDirty = false; }
                        if (_communityDirty) { SaveCommunityLocked(); _communityDirty = false; }
                    }
                }, null, 1800, Timeout.Infinite);
            }
            else
            {
                _saveTimer.Change(1800, Timeout.Infinite);
            }
        }

        private void StopSaveTimerLocked()
        {
            if (_saveTimer != null)
            {
                _saveTimer.Dispose();
                _saveTimer = null;
            }
        }

        private void SaveLocalLocked()
        {
            WriteFile(AppPaths.PromptsPath, _local);
        }

        private void SaveCommunityLocked()
        {
            if (_community.Count == 0)
            {
                try { if (File.Exists(AppPaths.CommunityPath)) File.Delete(AppPaths.CommunityPath); }
                catch { }
                return;
            }
            WriteFile(AppPaths.CommunityPath, _community);
        }

        private static void WriteFile(string path, List<PromptItem> items)
        {
            try
            {
                PromptFile file = new PromptFile();
                file.Version = 2;
                file.Items = items;
                string temp = path + ".tmp";
                using (FileStream fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (XmlDictionaryWriter writer = JsonReaderWriterFactory.CreateJsonWriter(
                    fs, new UTF8Encoding(false), true, false, "  "))
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(PromptFile));
                    ser.WriteObject(writer, file);
                    writer.Flush();
                }
                if (File.Exists(path))
                {
                    try { File.Replace(temp, path, null, true); }
                    catch
                    {
                        File.Copy(temp, path, true);
                        File.Delete(temp);
                    }
                }
                else
                {
                    File.Move(temp, path);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("保存提示词失败: " + ex.Message);
            }
        }

        private static List<PromptItem> ReadFile(string path)
        {
            List<PromptItem> result = new List<PromptItem>();
            byte[] bytes = File.ReadAllBytes(path);
            int offset = 0;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) offset = 3;
            using (MemoryStream ms = new MemoryStream(bytes, offset, bytes.Length - offset))
            {
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(PromptFile));
                PromptFile file = ser.ReadObject(ms) as PromptFile;
                if (file != null && file.Items != null) result = file.Items;
            }
            return result;
        }

        private List<PromptItem> LoadCommunityFileLocked()
        {
            try
            {
                if (!File.Exists(AppPaths.CommunityPath)) return new List<PromptItem>();
                List<PromptItem> items = ReadFile(AppPaths.CommunityPath);
                for (int i = 0; i < items.Count; i++)
                    if (items[i] != null) NormalizeItem(items[i]);
                return items;
            }
            catch (Exception ex)
            {
                Log.Warn("读取社区词库失败: " + ex.Message);
                return new List<PromptItem>();
            }
        }

        private static List<PromptItem> MergeCommunityLists(List<PromptItem> cached, List<PromptItem> old)
        {
            List<PromptItem> result = new List<PromptItem>();
            Dictionary<string, PromptItem> byKey = new Dictionary<string, PromptItem>(StringComparer.OrdinalIgnoreCase);
            if (cached != null)
            {
                for (int i = 0; i < cached.Count; i++)
                {
                    PromptItem item = cached[i];
                    if (item == null) continue;
                    string key = item.Source + ":" + (item.RemoteId ?? item.Id);
                    if (byKey.ContainsKey(key)) continue;
                    byKey[key] = item;
                    result.Add(item);
                }
            }
            if (old != null)
            {
                for (int i = 0; i < old.Count; i++)
                {
                    PromptItem item = old[i];
                    if (item == null) continue;
                    string key = item.Source + ":" + (item.RemoteId ?? item.Id);
                    PromptItem current;
                    if (byKey.TryGetValue(key, out current))
                    {
                        // Keep the newest content from community.json but carry
                        // over the user's favorite/usage metadata.
                        current.Favorite = item.Favorite;
                        current.UseCount = item.UseCount;
                        current.LastUsedAt = item.LastUsedAt;
                        current.Origin = item.Origin;
                        current.OriginId = item.OriginId;
                    }
                    else
                    {
                        byKey[key] = item;
                        result.Add(item);
                    }
                }
            }
            return result;
        }

        private bool NormalizeItem(PromptItem item)
        {
            bool changed = false;
            if (item == null) return false;
            if (string.IsNullOrEmpty(item.Id))
            {
                item.Id = string.IsNullOrEmpty(item.Source) || item.Source == "local"
                    ? NewLocalId() : item.Source + ":" + (item.RemoteId ?? NewLocalId());
                changed = true;
            }
            if (string.IsNullOrEmpty(item.Source)) { item.Source = "local"; changed = true; }
            item.Title = Clean(item.Title, "未命名提示词");
            item.Body = item.Body ?? "";
            if (!item.IsLocal || !string.IsNullOrEmpty(item.Origin))
            {
                string localized = LocalizeCommunityCategory(item.Category);
                if (!string.Equals(localized, item.Category, StringComparison.Ordinal))
                {
                    item.Category = localized;
                    changed = true;
                }
            }
            item.Category = Clean(item.Category, "通用");
            item.Description = Clean(item.Description, "");
            if (item.Tags == null) { item.Tags = new List<string>(); changed = true; }
            item.Trigger = CleanTrigger(item.Trigger);
            if (item.UpdatedAt == 0) { item.UpdatedAt = DateTime.Now.Ticks; changed = true; }
            return changed;
        }

        /// <summary>
        /// ChatGPT-Shortcut tags are English keys. Keep them in tags for
        /// searching, but present a Chinese category in the picker.
        /// Unknown categories are left untouched.
        /// </summary>
        private static string LocalizeCommunityCategory(string value)
        {
            string k = (value ?? "").Trim().ToLowerInvariant();
            switch (k)
            {
                case "contribute": return "其他";
                case "ai": return "人工智能";
                case "write":
                case "writing": return "写作";
                case "tool": return "工具";
                case "code":
                case "coding": return "编程";
                case "company": return "企业";
                case "business": return "商业";
                case "article": return "文章";
                case "language": return "语言";
                case "professional": return "职业";
                case "comments": return "评论";
                case "text": return "文本";
                case "living":
                case "life":
                case "lifestyle": return "生活";
                case "social": return "社交";
                case "academic": return "学术";
                case "interesting": return "趣味";
                case "speech": return "演讲";
                case "philosophy": return "哲学";
                case "interpreter": return "翻译";
                case "doctor": return "医疗";
                case "seo": return "SEO";
                case "games": return "游戏";
                case "music": return "音乐";
                case "finance": return "金融";
                case "mind": return "心理";
                case "pedagogy":
                case "education": return "教育";
                case "marketing": return "营销";
                case "data": return "数据";
                case "productivity": return "效率";
                case "research": return "科研";
                case "health": return "健康";
                case "creative": return "创意";
                case "image": return "图像设计";
                case "roleplay": return "角色扮演";
                case "prompting": return "提示词";
                default: return value;
            }
        }

        private static bool ContainsReference(List<PromptItem> list, PromptItem item)
        {
            for (int i = 0; i < list.Count; i++)
                if (ReferenceEquals(list[i], item)) return true;
            return false;
        }

        private static bool RemoveItemLocked(List<PromptItem> list, PromptItem item)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], item) || (list[i] != null && list[i].Id == item.Id))
                {
                    list.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        private static long SafeFileSize(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return 0;
                return new FileInfo(path).Length;
            }
            catch { return 0; }
        }

        private static void CleanupLegacySourceCaches()
        {
            try
            {
                if (!Directory.Exists(AppPaths.PromptSourcesDir)) return;
                string[] files = Directory.GetFiles(AppPaths.PromptSourcesDir, "*.cache");
                for (int i = 0; i < files.Length; i++)
                {
                    try { File.Delete(files[i]); }
                    catch { }
                }
                try
                {
                    if (Directory.GetFileSystemEntries(AppPaths.PromptSourcesDir).Length == 0)
                        Directory.Delete(AppPaths.PromptSourcesDir);
                }
                catch { }
            }
            catch { }
        }

        private static string NormalizeMode(string mode)
        {
            if (string.Equals(mode, "online", StringComparison.OrdinalIgnoreCase)) return "online";
            if (string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase)) return "off";
            return "local";
        }

        private static string Clean(string s, string fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            s = s.Trim();
            return s.Length == 0 ? fallback : s;
        }

        private static string CleanTrigger(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            while (s.StartsWith(":") || s.StartsWith("/")) s = s.Substring(1).Trim();
            return s;
        }

        private static List<string> CleanTags(List<string> tags)
        {
            List<string> result = new List<string>();
            if (tags == null) return result;
            for (int i = 0; i < tags.Count; i++)
            {
                string t = (tags[i] ?? "").Trim();
                if (t.Length == 0) continue;
                if (!result.Contains(t)) result.Add(t);
            }
            return result;
        }

        private static bool TagsContain(List<string> tags, string query)
        {
            if (tags == null || tags.Count == 0 || string.IsNullOrEmpty(query)) return false;
            for (int i = 0; i < tags.Count; i++)
            {
                string tag = tags[i];
                if (!string.IsNullOrEmpty(tag) &&
                    tag.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static bool Fuzzy(string text, string query)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query)) return false;
            int j = 0;
            for (int i = 0; i < text.Length && j < query.Length; i++)
            {
                if (char.ToLowerInvariant(text[i]) == char.ToLowerInvariant(query[j])) j++;
            }
            return j == query.Length;
        }

        private static string NewLocalId()
        {
            return "local-" + Guid.NewGuid().ToString("N").Substring(0, 12);
        }

        private void RaiseChanged()
        {
            try
            {
                Action a = Changed;
                if (a != null) a();
            }
            catch (Exception ex)
            {
                Log.Warn("提示词库通知失败: " + ex.Message);
            }
        }

        private struct Hit
        {
            public PromptItem Item;
            public int Score;
        }

        private static List<PromptItem> CreateSeedItems()
        {
            List<PromptItem> list = new List<PromptItem>();
            AddSeed(list, "代码审查", "编程", "review", new string[] { "代码", "审查" },
                "请审查下面的代码。先指出会导致错误、数据丢失或安全问题的地方，再给出可读性和可维护性建议。对每个问题说明原因，并给出修改后的代码。\n\n```\n{{粘贴代码}}\n```");
            AddSeed(list, "重构这段代码", "编程", "refactor", new string[] { "代码", "重构" },
                "请在保持外部行为不变的前提下重构下面的代码。拆分过长函数、消除重复、改善命名，并说明每一步的理由。最后给出完整重构结果。\n\n```\n{{粘贴代码}}\n```");
            AddSeed(list, "解释代码", "编程", "explain", new string[] { "代码", "学习" },
                "请逐段解释下面的代码在做什么，重点说明执行流程、关键数据结构和容易误解的地方。最后给出一个最小可运行示例。\n\n```\n{{粘贴代码}}\n```");
            AddSeed(list, "补单元测试", "编程", "tests", new string[] { "测试", "代码" },
                "请为下面的代码编写单元测试，覆盖正常路径、边界条件和异常输入。使用项目现有的测试框架；如果不知道框架，先询问。测试名称要说明被测行为。\n\n```\n{{粘贴代码}}\n```");
            AddSeed(list, "诊断报错", "编程", "debug", new string[] { "排错", "日志" },
                "下面是我遇到的报错和最小复现步骤。请先列出最可能的 3 个原因，再给出按优先级排序的排查方案。不要直接重写整个项目。\n\n报错：\n{{粘贴报错}}\n\n相关代码：\n```\n{{粘贴代码}}\n```");
            AddSeed(list, "优化 SQL", "编程", "sql", new string[] { "数据库", "性能" },
                "请分析下面的 SQL 和表结构，指出可能的性能问题，并给出改写方案与需要的索引。说明每个建议的代价和适用场景。\n\nSQL：\n```sql\n{{粘贴 SQL}}\n```\n\n表结构：\n```\n{{粘贴表结构}}\n```");
            AddSeed(list, "提交信息", "效率", "commit", new string[] { "Git", "写作" },
                "请根据下面的改动生成一条简洁的 Git 提交信息。格式为：第一行不超过 72 个字符的摘要；空行；用要点说明改了什么以及为什么。不要编造没有出现的改动。\n\n{{粘贴 git diff}}");
            AddSeed(list, "翻译并润色", "写作", "translate", new string[] { "翻译", "润色" },
                "请把下面的内容翻译成{{目标语言}}。保留专有名词和代码，语气自然，不要逐字硬译。翻译后列出 2–3 处你调整过的表达。\n\n{{粘贴原文}}");
            AddSeed(list, "总结长文", "写作", "summarize", new string[] { "总结", "阅读" },
                "请用中文总结下面的内容：先用 3–5 句话概括主旨，再列出关键结论和仍然不确定的问题。不要加入原文没有的信息。\n\n{{粘贴内容}}");
            AddSeed(list, "润色文字", "写作", "polish", new string[] { "写作", "编辑" },
                "请润色下面的文字，保持原意和事实不变。让句子更清楚、更自然，删掉空话；如果需要改变结构，请说明原因。输出润色后的完整版本。\n\n{{粘贴文字}}");
            AddSeed(list, "会议纪要", "效率", "meeting", new string[] { "会议", "总结" },
                "请把下面的会议记录整理成纪要，包含：结论、待办事项（负责人/截止时间）、需要进一步确认的问题。没有提到的信息标注“未提及”。\n\n{{粘贴记录}}");
            AddSeed(list, "头脑风暴", "效率", "brainstorm", new string[] { "创意", "方案" },
                "围绕下面的目标做一轮头脑风暴：先给出 10 个方向明显不同的方案，再从中挑出 3 个最值得验证的，说明理由、风险和下一步实验。\n\n目标：{{描述目标}}");
            return list;
        }

        private static void AddSeed(List<PromptItem> list, string title, string category, string trigger,
            string[] tags, string body)
        {
            PromptItem item = new PromptItem();
            item.Id = "seed-" + trigger;
            item.Title = title;
            item.Body = body;
            item.Category = category;
            item.Trigger = trigger;
            item.Source = "local";
            item.Tags = new List<string>(tags);
            item.UpdatedAt = DateTime.Now.Ticks;
            list.Add(item);
        }
    }

    internal static class PromptSyncService
    {
        /// <summary>
        /// Downloads enabled community sources, parses them and merges the
        /// result into the disposable local community cache. Runs on a
        /// background thread.
        /// </summary>
        public static void SyncLocal(PromptConfig config, PromptLibrary library,
            Action<PromptSourceConfig, string> progress, Action<bool, string> done)
        {
            Thread t = new Thread(delegate()
            {
                bool ok = false;
                StringBuilder message = new StringBuilder();
                try
                {
                    ConfigureHttp();
                    if (config == null || config.Sources == null)
                    {
                        if (done != null) done(false, "没有可用的社区来源。");
                        return;
                    }

                    int synced = 0;
                    for (int i = 0; i < config.Sources.Count; i++)
                    {
                        PromptSourceConfig src = config.Sources[i];
                        if (src == null || !src.Enabled) continue;
                        if (progress != null) progress(src, "正在同步 " + src.Name + "…");
                        string text = null;
                        try
                        {
                            text = DownloadSource(src);
                        }
                        catch (Exception ex)
                        {
                            Log.Warn("同步 " + src.Name + " 失败: " + ex.Message);
                        }
                        if (string.IsNullOrEmpty(text))
                        {
                            message.Append(src.Name + " 同步失败；");
                            continue;
                        }

                        List<PromptItem> items = ParseSource(src, text);
                        if (items == null || items.Count == 0)
                        {
                            message.Append(src.Name + " 没有解析到提示词；");
                            continue;
                        }
                        int changed = library.MergeCommunity(src.Id, items);
                        src.ItemCount = items.Count;
                        src.LastSync = DateTime.Now.Ticks;
                        synced++;
                        message.Append(src.Name + " " + items.Count + " 条；");
                    }
                    if (config != null) config.LastSync = DateTime.Now.Ticks;
                    ok = synced > 0;
                    if (done != null) done(ok, message.ToString().TrimEnd('；'));
                }
                catch (Exception ex)
                {
                    Log.Error("同步社区提示词失败", ex);
                    if (done != null) done(false, ex.Message);
                }
            });
            t.IsBackground = true;
            t.Name = Brand.DisplayName + ".PromptSync";
            t.Start();
        }

        /// <summary>
        /// Loads the community sources into memory for this session only. No
        /// prompt content is written to disk; only source metadata on the
        /// caller's config object is updated.
        /// </summary>
        public static void LoadOnline(PromptConfig config,
            Action<PromptSourceConfig, string> progress, Action<List<PromptItem>, bool, string> done)
        {
            Thread t = new Thread(delegate()
            {
                bool ok = false;
                StringBuilder message = new StringBuilder();
                List<PromptItem> all = new List<PromptItem>();
                try
                {
                    ConfigureHttp();
                    if (config == null || config.Sources == null)
                    {
                        if (done != null) done(all, false, "没有可用的社区来源。");
                        return;
                    }

                    int loaded = 0;
                    for (int i = 0; i < config.Sources.Count; i++)
                    {
                        PromptSourceConfig src = config.Sources[i];
                        if (src == null || !src.Enabled) continue;
                        if (progress != null) progress(src, "正在从网络加载 " + src.Name + "…");
                        string text = null;
                        try
                        {
                            text = DownloadSource(src);
                        }
                        catch (Exception ex)
                        {
                            Log.Warn("在线加载 " + src.Name + " 失败: " + ex.Message);
                        }
                        if (string.IsNullOrEmpty(text))
                        {
                            message.Append(src.Name + " 加载失败；");
                            continue;
                        }
                        List<PromptItem> items = ParseSource(src, text);
                        if (items == null || items.Count == 0)
                        {
                            message.Append(src.Name + " 没有解析到提示词；");
                            continue;
                        }
                        all.AddRange(items);
                        src.ItemCount = items.Count;
                        src.LastSync = DateTime.Now.Ticks;
                        loaded++;
                        message.Append(src.Name + " " + items.Count + " 条；");
                    }
                    if (loaded > 0) config.LastSync = DateTime.Now.Ticks;
                    ok = loaded > 0;
                    if (done != null) done(all, ok, message.ToString().TrimEnd('；'));
                }
                catch (Exception ex)
                {
                    Log.Error("在线加载社区提示词失败", ex);
                    if (done != null) done(all, false, ex.Message);
                }
            });
            t.IsBackground = true;
            t.Name = Brand.DisplayName + ".PromptOnline";
            t.Start();
        }

        private static void ConfigureHttp()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                ServicePointManager.Expect100Continue = false;
            }
            catch { }
        }

        private static string DownloadSource(PromptSourceConfig src)
        {
            try
            {
                string text = DownloadText(src.Url);
                if (!string.IsNullOrEmpty(text)) return text;
            }
            catch (Exception ex)
            {
                Log.Warn("下载 " + src.Name + " 失败: " + ex.Message);
            }

            // GitHub raw is slow or unreachable on some networks. jsDelivr is a
            // public CDN mirror of the same repository files, so it is a safe
            // fallback for the two known open-source datasets only.
            string fallback = null;
            if (string.Equals(src.Id, "prompts-chat", StringComparison.OrdinalIgnoreCase))
                fallback = "https://cdn.jsdelivr.net/gh/f/prompts.chat@main/prompts.csv";
            else if (string.Equals(src.Id, "chatgpt-shortcut", StringComparison.OrdinalIgnoreCase))
                fallback = "https://cdn.jsdelivr.net/gh/rockbenben/ChatGPT-Shortcut@main/src/data/prompt.json";
            else if (string.Equals(src.Id, "awesome-ai-research-writing", StringComparison.OrdinalIgnoreCase))
                fallback = "https://cdn.jsdelivr.net/gh/Leey21/awesome-ai-research-writing@main/README.md";
            else if (string.Equals(src.Id, "awesome-prompts", StringComparison.OrdinalIgnoreCase))
                fallback = "https://cdn.jsdelivr.net/gh/ai-boost/awesome-prompts@main/library/prompts.csv";
            if (string.IsNullOrEmpty(fallback)) return null;
            try
            {
                Log.Info("尝试镜像下载: " + src.Name);
                return DownloadText(fallback);
            }
            catch (Exception ex)
            {
                Log.Warn("下载镜像 " + src.Name + " 失败: " + ex.Message);
                return null;
            }
        }

        private static string DownloadText(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = Brand.DisplayName + "/1.0 (prompt library)";
            // The community files are several megabytes and GitHub can be slow
            // on some networks; ask for compressed transfer and allow a longer
            // read window than the default. This runs on a background thread.
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.Timeout = 90000;
            req.ReadWriteTimeout = 90000;
            req.AllowAutoRedirect = true;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (StreamReader reader = new StreamReader(s, Encoding.UTF8, true, 65536))
            {
                return reader.ReadToEnd();
            }
        }

        private static List<PromptItem> ParseSource(PromptSourceConfig src, string text)
        {
            if (string.Equals(src.Format, "prompts-chat-csv", StringComparison.OrdinalIgnoreCase))
                return ParsePromptsChat(text);
            if (string.Equals(src.Format, "chatgpt-shortcut-json", StringComparison.OrdinalIgnoreCase))
                return ParseChatGptShortcut(text);
            if (string.Equals(src.Format, "awesome-ai-research-writing-md", StringComparison.OrdinalIgnoreCase))
                return ParseAwesomeResearchWriting(text);
            if (string.Equals(src.Format, "awesome-prompts-csv", StringComparison.OrdinalIgnoreCase))
                return ParseAwesomePromptsCsv(text);
            return ParseChatGptShortcut(text);
        }

        /// <summary>
        /// ai-boost/awesome-prompts publishes a bilingual catalogue as CSV.
        /// Every row has a Chinese title and prompt, so the app imports that
        /// side and keeps English only as a fallback. The upstream "translated"
        /// column tells us whether the Chinese side was machine translated.
        /// </summary>
        private static List<PromptItem> ParseAwesomePromptsCsv(string text)
        {
            List<PromptItem> result = new List<PromptItem>();
            if (string.IsNullOrEmpty(text)) return result;
            List<string[]> rows = Csv.Parse(text.TrimStart('﻿'));
            if (rows.Count == 0) return result;

            int idIndex = 0;
            int categoryIndex = 1;
            int titleEnIndex = 3;
            int titleZhIndex = 4;
            int promptEnIndex = 5;
            int promptZhIndex = 6;
            int translatedIndex = 7;
            int forDevsIndex = 8;
            int originIndex = 9;
            string[] header = rows[0];
            for (int i = 0; i < header.Length; i++)
            {
                string h = (header[i] ?? "").Trim().ToLowerInvariant();
                if (h == "id") idIndex = i;
                else if (h == "category") categoryIndex = i;
                else if (h == "title_en") titleEnIndex = i;
                else if (h == "title_zh") titleZhIndex = i;
                else if (h == "prompt_en") promptEnIndex = i;
                else if (h == "prompt_zh") promptZhIndex = i;
                else if (h == "translated") translatedIndex = i;
                else if (h == "for_devs") forDevsIndex = i;
                else if (h == "source") originIndex = i;
            }

            for (int r = 1; r < rows.Count; r++)
            {
                string[] row = rows[r];
                if (row == null || row.Length == 0) continue;
                string titleZh = Field(row, titleZhIndex).Trim();
                string promptZh = Field(row, promptZhIndex).Trim();
                string titleEn = Field(row, titleEnIndex).Trim();
                string promptEn = Field(row, promptEnIndex).Trim();
                string title = !string.IsNullOrEmpty(titleZh) ? titleZh : titleEn;
                string prompt = !string.IsNullOrEmpty(promptZh) ? promptZh : promptEn;
                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(prompt)) continue;

                PromptItem item = new PromptItem();
                item.Title = title;
                item.Body = prompt;
                item.Category = Field(row, categoryIndex).Trim();
                item.Tags = new List<string>();
                item.Tags.Add("awesome-prompts");
                if (!string.IsNullOrEmpty(item.Category)) item.Tags.Add(item.Category);
                item.Language = !string.IsNullOrEmpty(promptZh) ? "zh" : "en";
                if (string.Equals(Field(row, translatedIndex).Trim(), "zh", StringComparison.OrdinalIgnoreCase))
                    item.Tags.Add("机器翻译");
                if (string.Equals(Field(row, forDevsIndex).Trim(), "true", StringComparison.OrdinalIgnoreCase))
                    item.Tags.Add("开发");
                string origin = Field(row, originIndex).Trim();
                if (!string.IsNullOrEmpty(origin)) item.Tags.Add(origin);
                item.Source = "awesome-prompts";
                string remoteId = Field(row, idIndex).Trim();
                item.RemoteId = !string.IsNullOrEmpty(remoteId)
                    ? remoteId : StableId("awesome-prompts\n" + title + "\n" + prompt);
                item.SourceUrl = "https://github.com/ai-boost/awesome-prompts";
                item.UpdatedAt = DateTime.Now.Ticks;
                result.Add(item);
            }
            return result;
        }

        private static string Field(string[] row, int index)
        {
            if (row == null || index < 0 || index >= row.Length) return "";
            return row[index] ?? "";
        }

        private static List<PromptItem> ParsePromptsChat(string text)
        {
            List<PromptItem> result = new List<PromptItem>();
            List<string[]> rows = Csv.Parse(text);
            if (rows.Count == 0) return result;
            int actIndex = 0;
            int promptIndex = 1;
            int devIndex = 2;
            int typeIndex = 3;
            int contributorIndex = 4;
            for (int i = 0; i < rows[0].Length; i++)
            {
                string h = (rows[0][i] ?? "").Trim().ToLowerInvariant();
                if (h == "act") actIndex = i;
                else if (h == "prompt") promptIndex = i;
                else if (h == "for_devs") devIndex = i;
                else if (h == "type") typeIndex = i;
                else if (h == "contributor") contributorIndex = i;
            }
            for (int r = 1; r < rows.Count; r++)
            {
                string[] row = rows[r];
                if (row == null) continue;
                string act = actIndex < row.Length ? (row[actIndex] ?? "").Trim() : "";
                string prompt = promptIndex < row.Length ? (row[promptIndex] ?? "").Trim() : "";
                if (act.Length == 0 || prompt.Length == 0) continue;
                bool dev = devIndex < row.Length && string.Equals((row[devIndex] ?? "").Trim(), "TRUE", StringComparison.OrdinalIgnoreCase);
                string type = typeIndex < row.Length ? (row[typeIndex] ?? "").Trim() : "";
                string contributor = contributorIndex < row.Length ? (row[contributorIndex] ?? "").Trim() : "";
                PromptItem item = new PromptItem();
                item.Title = act;
                item.Body = prompt;
                item.Category = dev ? "编程" : "通用";
                item.Tags = new List<string>();
                item.Tags.Add("prompts.chat");
                if (dev) item.Tags.Add("开发");
                if (!string.IsNullOrEmpty(type)) item.Tags.Add(type);
                if (!string.IsNullOrEmpty(contributor)) item.Tags.Add(contributor);
                item.Language = "en";
                item.Source = "prompts-chat";
                item.RemoteId = StableId(act + "\n" + prompt);
                item.SourceUrl = "https://github.com/f/prompts.chat";
                item.UpdatedAt = DateTime.Now.Ticks;
                result.Add(item);
            }
            return result;
        }

#pragma warning disable 0649
        [DataContract]
        private sealed class ShortcutCard
        {
            [DataMember(Name = "id")]
            public int Id;
            [DataMember(Name = "zh")]
            public ShortcutLoc Zh;
            [DataMember(Name = "en")]
            public ShortcutLoc En;
            [DataMember(Name = "tags")]
            public List<string> Tags;
            [DataMember(Name = "website")]
            public string Website;
        }

        [DataContract]
        private sealed class ShortcutLoc
        {
            [DataMember(Name = "title")]
            public string Title;
            [DataMember(Name = "prompt")]
            public string Prompt;
            [DataMember(Name = "description")]
            public string Description;
            [DataMember(Name = "remark")]
            public string Remark;
        }
#pragma warning restore 0649

        private static List<PromptItem> ParseChatGptShortcut(string text)
        {
            List<PromptItem> result = new List<PromptItem>();
            List<ShortcutCard> cards = null;
            try
            {
                using (MemoryStream ms = new MemoryStream(Encoding.UTF8.GetBytes(text)))
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(List<ShortcutCard>));
                    cards = ser.ReadObject(ms) as List<ShortcutCard>;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("解析 ChatGPT-Shortcut 失败: " + ex.Message);
                return result;
            }
            if (cards == null) return result;
            for (int i = 0; i < cards.Count; i++)
            {
                ShortcutCard card = cards[i];
                if (card == null) continue;
                // The app's community UI is Chinese-first. Use the Chinese
                // localization when the upstream card provides one and keep
                // English only as a fallback for untranslated cards; otherwise
                // every card appeared twice and the list was mostly English.
                if (card.Zh != null && !string.IsNullOrEmpty(card.Zh.Title) &&
                    !string.IsNullOrEmpty(card.Zh.Prompt))
                {
                    AddShortcut(result, card, card.Zh, "zh", "中文");
                }
                else
                {
                    AddShortcut(result, card, card.En, "en", "English");
                }
            }
            return result;
        }

        private static void AddShortcut(List<PromptItem> result, ShortcutCard card, ShortcutLoc loc,
            string lang, string langLabel)
        {
            if (loc == null || string.IsNullOrEmpty(loc.Title) || string.IsNullOrEmpty(loc.Prompt)) return;
            PromptItem item = new PromptItem();
            item.Title = loc.Title.Trim();
            item.Body = loc.Prompt;
            item.Description = !string.IsNullOrEmpty(loc.Remark)
                ? loc.Remark.Trim() : (loc.Description ?? "").Trim();
            item.Category = card.Tags != null && card.Tags.Count > 0 ? card.Tags[0] : "通用";
            item.Tags = new List<string>();
            if (card.Tags != null)
            {
                for (int i = 0; i < card.Tags.Count; i++)
                    if (!string.IsNullOrEmpty(card.Tags[i])) item.Tags.Add(card.Tags[i]);
            }
            item.Tags.Add("chatgpt-shortcut");
            item.Tags.Add(langLabel);
            item.Language = lang;
            item.Source = "chatgpt-shortcut";
            item.RemoteId = card.Id + "-" + lang;
            item.SourceUrl = string.IsNullOrEmpty(card.Website)
                ? "https://github.com/rockbenben/ChatGPT-Shortcut" : card.Website;
            item.UpdatedAt = DateTime.Now.Ticks;
            result.Add(item);
        }

        /// <summary>
        /// Reads the Part I prompt collection from the
        /// Leey21/awesome-ai-research-writing README. Prompts live in fenced
        /// code blocks under level-2 headings; headings inside those blocks
        /// (such as "# Role" and "# Task") must never be treated as README
        /// structure. A short prose line between a heading and its fence is
        /// used as the description when no curated text is available.
        /// </summary>
        private static List<PromptItem> ParseAwesomeResearchWriting(string text)
        {
            List<PromptItem> result = new List<PromptItem>();
            if (string.IsNullOrEmpty(text)) return result;
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int partStart = -1;
            int partEnd = lines.Length;
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (partStart < 0 && IsPartHeading(t, "# Part I")) { partStart = i; continue; }
                if (partStart >= 0 && IsPartHeading(t, "# Part II")) { partEnd = i; break; }
            }
            if (partStart < 0) return result;

            int index = partStart + 1;
            while (index < partEnd)
            {
                string trimmed = lines[index].Trim();
                if (!trimmed.StartsWith("## ", StringComparison.Ordinal) ||
                    trimmed.StartsWith("### ", StringComparison.Ordinal))
                {
                    index++;
                    continue;
                }

                string title = trimmed.Substring(3).Trim();
                int sectionEnd = partEnd;
                string openFence = null;
                for (int i = index + 1; i < partEnd; i++)
                {
                    string t = lines[i].Trim();
                    if (openFence == null)
                    {
                        string marker = FenceMarker(t);
                        if (marker != null)
                        {
                            openFence = marker;
                            continue;
                        }
                        if (t.StartsWith("## ", StringComparison.Ordinal) &&
                            !t.StartsWith("### ", StringComparison.Ordinal))
                        {
                            sectionEnd = i;
                            break;
                        }
                    }
                    else if (IsClosingFence(t, openFence))
                    {
                        openFence = null;
                    }
                }

                int fenceLine = -1;
                string fence = null;
                for (int i = index + 1; i < sectionEnd; i++)
                {
                    string marker = FenceMarker(lines[i].Trim());
                    if (marker != null) { fenceLine = i; fence = marker; break; }
                }
                // "## 模型选择" has prose but no prompt fence in Part I.
                if (fenceLine < 0 || string.IsNullOrEmpty(title))
                {
                    index = sectionEnd;
                    continue;
                }

                StringBuilder body = new StringBuilder();
                bool closed = false;
                for (int i = fenceLine + 1; i < sectionEnd; i++)
                {
                    if (IsClosingFence(lines[i].Trim(), fence)) { closed = true; break; }
                    body.AppendLine(lines[i]);
                }
                if (!closed)
                {
                    index = sectionEnd;
                    continue;
                }

                string prompt = TrimBlankLines(body.ToString());
                if (prompt.Length < 20)
                {
                    index = sectionEnd;
                    continue;
                }

                PromptItem item = new PromptItem();
                item.Title = title;
                item.Body = prompt;
                item.Description = ResearchWritingDescription(title,
                    ExtractResearchProse(lines, index + 1, fenceLine));
                item.Category = "科研写作";
                item.Tags = ResearchWritingTags(title);
                item.Language = "zh";
                item.Source = "awesome-ai-research-writing";
                item.RemoteId = StableId("awesome-ai-research-writing\n" + title);
                item.SourceUrl = "https://github.com/Leey21/awesome-ai-research-writing";
                item.UpdatedAt = DateTime.Now.Ticks;
                result.Add(item);
                index = sectionEnd;
            }
            return result;
        }

        private static bool IsPartHeading(string trimmed, string prefix)
        {
            return trimmed.StartsWith(prefix, StringComparison.Ordinal) &&
                (trimmed.Length == prefix.Length || trimmed[prefix.Length] == ':' ||
                 trimmed[prefix.Length] == ' ');
        }

        private static string FenceMarker(string trimmed)
        {
            if (trimmed == null || trimmed.Length < 3 || trimmed[0] != '`') return null;
            int n = 0;
            while (n < trimmed.Length && trimmed[n] == '`') n++;
            return n >= 3 ? new string('`', n) : null;
        }

        private static bool IsClosingFence(string trimmed, string fence)
        {
            if (trimmed == null || fence == null || trimmed.Length < fence.Length) return false;
            if (!trimmed.StartsWith(fence, StringComparison.Ordinal)) return false;
            for (int i = fence.Length; i < trimmed.Length; i++)
                if (trimmed[i] != '`') return false;
            return true;
        }

        private static string TrimBlankLines(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            string[] lines = value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int first = 0;
            int last = lines.Length - 1;
            while (first <= last && lines[first].Trim().Length == 0) first++;
            while (last >= first && lines[last].Trim().Length == 0) last--;
            if (last < first) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = first; i <= last; i++)
            {
                if (i > first) sb.Append('\n');
                sb.Append(lines[i]);
            }
            return sb.ToString();
        }

        private static string ExtractResearchProse(string[] lines, int start, int end)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = start; i < end; i++)
            {
                string t = (lines[i] ?? "").Trim();
                if (t.Length == 0 || t == "---") continue;
                if (t.StartsWith("![", StringComparison.Ordinal)) continue;
                if (t.StartsWith(">", StringComparison.Ordinal)) t = t.TrimStart('>', ' ').Trim();
                if (t.Length == 0) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(t);
                if (sb.Length >= 220) break;
            }
            string prose = StripMarkdownLinks(sb.ToString()).Replace("**", "").Replace("`", "").Trim();
            if (prose.Length > 220) prose = prose.Substring(0, 217).TrimEnd() + "…";
            return prose;
        }

        private static string StripMarkdownLinks(string value)
        {
            if (string.IsNullOrEmpty(value) || value.IndexOf('[') < 0) return value;
            StringBuilder sb = new StringBuilder(value.Length);
            int i = 0;
            while (i < value.Length)
            {
                int open = value.IndexOf('[', i);
                if (open < 0) { sb.Append(value, i, value.Length - i); break; }
                int close = value.IndexOf(']', open + 1);
                if (close < 0 || close + 1 >= value.Length || value[close + 1] != '(')
                {
                    sb.Append(value, i, open - i + 1);
                    i = open + 1;
                    continue;
                }
                int linkEnd = value.IndexOf(')', close + 2);
                if (linkEnd < 0)
                {
                    sb.Append(value, i, value.Length - i);
                    break;
                }
                sb.Append(value, i, open - i);
                sb.Append(value, open + 1, close - open - 1);
                i = linkEnd + 1;
            }
            return sb.ToString();
        }

        private static List<string> ResearchWritingTags(string title)
        {
            List<string> tags = new List<string>();
            tags.Add("科研写作");
            tags.Add("学术写作");
            if (title.IndexOf("译", StringComparison.Ordinal) >= 0) tags.Add("翻译");
            if (title.IndexOf("润色", StringComparison.Ordinal) >= 0) tags.Add("润色");
            if (title.IndexOf("缩写", StringComparison.Ordinal) >= 0 ||
                title.IndexOf("扩写", StringComparison.Ordinal) >= 0) tags.Add("改写");
            if (title.IndexOf("去 AI 味", StringComparison.Ordinal) >= 0) tags.Add("去 AI 味");
            if (title.IndexOf("图", StringComparison.Ordinal) >= 0 ||
                title.IndexOf("表", StringComparison.Ordinal) >= 0) tags.Add("图表");
            if (title.IndexOf("实验", StringComparison.Ordinal) >= 0 ||
                title.IndexOf("分析", StringComparison.Ordinal) >= 0) tags.Add("实验分析");
            if (title.IndexOf("审阅", StringComparison.Ordinal) >= 0 ||
                title.IndexOf("Reviewer", StringComparison.OrdinalIgnoreCase) >= 0) tags.Add("审稿");
            tags.Add("awesome-ai-research-writing");
            return tags;
        }

        private static string ResearchWritingDescription(string title, string fallback)
        {
            switch (title)
            {
                case "中转英-latex":
                    return "把中文 LaTeX 论文片段翻译成可直接投稿的学术英文，保留命令、公式与格式。";
                case "英转中-latex":
                    return "把英文 LaTeX 论文翻译成准确、通顺的中文，保留数学公式与排版命令。";
                case "中转英-word":
                    return "把中文 Word 论文段落翻译成学术英文，输出适合 Word 的纯文本。";
                case "中转中-word":
                    return "按中文论文规范润色 Word 段落，修正语病与逻辑，尊重原意，克制修改。";
                case "缩写":
                    return "压缩冗长段落，删去重复和空话，保留论证链条与关键信息。";
                case "扩写":
                    return "在不注水的前提下补充逻辑与细节，让段落更完整、连贯、可读。";
                case "表达润色（英文论文）":
                    return "以顶级会议标准润色英文 LaTeX，提升严谨性、清晰度和语言质量。";
                case "表达润色（中文论文）":
                    return "按中文核心期刊标准审视并润色，仅在确有语病或逻辑问题时修改。";
                case "逻辑检查":
                    return "检查段落之间的论证链条、前后衔接和潜在逻辑漏洞，并给出修改建议。";
                case "去 AI 味（LaTeX 英文）":
                    return "消除英文 LaTeX 文本里的 AI 腔和模板化表达，让行文更像人类学者。";
                case "去 AI 味（Word 中文）":
                    return "消除中文论文中的 AI 生成痕迹，在保持学术性的同时让表达更自然。";
                case "论文架构图":
                    return "根据论文方法梳理模块与数据流，生成架构图的绘图说明和提示词。";
                case "实验绘图推荐":
                    return "根据实验目的与数据关系推荐图表类型、配色和具体绘图方案。";
                case "生成图的标题":
                    return "为论文插图撰写准确、规范、符合期刊习惯的中英文图标题。";
                case "生成表的标题":
                    return "为论文表格撰写准确、规范、符合期刊习惯的中英文表标题。";
                case "实验分析":
                    return "从实验数据中提炼发现，分析结果、对比基线并总结结论与启示。";
                case "论文整体以 Reviewer 视角进行审阅":
                case "论文整体以 Reviewer 视角进行审视":
                    return "模拟资深审稿人，从创新性、实验设计和表述质量给出评审意见。";
            }
            if (!string.IsNullOrEmpty(fallback)) return fallback;
            return "来自 awesome-ai-research-writing 的科研写作提示词。";
        }

        private static string StableId(string text)
        {
            try
            {
                using (SHA1 sha = SHA1.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                    return sb.ToString().Substring(0, 20);
                }
            }
            catch
            {
                return Guid.NewGuid().ToString("N").Substring(0, 20);
            }
        }
    }

    internal static class Csv
    {
        public static List<string[]> Parse(string text)
        {
            List<string[]> rows = new List<string[]>();
            if (text == null) return rows;
            List<string> row = new List<string>();
            StringBuilder field = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else quoted = false;
                    }
                    else field.Append(c);
                }
                else if (c == '"') quoted = true;
                else if (c == ',')
                {
                    row.Add(field.ToString());
                    field.Length = 0;
                }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    row.Add(field.ToString());
                    field.Length = 0;
                    if (row.Count > 1 || (row[0] ?? "").Length > 0) rows.Add(row.ToArray());
                    row.Clear();
                }
                else field.Append(c);
            }
            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                rows.Add(row.ToArray());
            }
            return rows;
        }
    }
}
