using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using WpfImaging = System.Windows.Interop.Imaging;

namespace CopilotRadial
{
    internal sealed class DiscoveryResult
    {
        public List<AgentConfig> Agents = new List<AgentConfig>();
        public bool Success;
        public string Message = "";
        public int Inspected;
    }

    internal static class IconExtractor
    {
        public static string CachePathFor(string signature)
        {
            string hash = Sha1(signature);
            return Path.Combine(AppPaths.IconsDir, hash.Substring(0, 16) + ".png");
        }

        public static string EnsureIcon(string signature, string parsingName, string displayName, string accent, bool force)
        {
            string path = CachePathFor(signature);
            try
            {
                if (!force && File.Exists(path) && new FileInfo(path).Length > 0) return path;
                if (string.IsNullOrEmpty(parsingName)) return CreateFallback(path, displayName, accent);
                if (TryShellImage(parsingName, 256, path)) return path;
                if (TryFileIcon(parsingName, path)) return path;
            }
            catch (Exception ex)
            {
                Log.Warn("提取图标失败: " + displayName + " / " + ex.Message);
            }
            return CreateFallback(path, displayName, accent);
        }

        private static bool TryShellImage(string parsingName, int size, string outputPath)
        {
            IntPtr ptr = IntPtr.Zero;
            object com = null;
            try
            {
                Guid iid = typeof(Nat.IShellItemImageFactory).GUID;
                int hr = Nat.SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out ptr);
                if (hr != 0 || ptr == IntPtr.Zero) return false;
                com = Marshal.GetObjectForIUnknown(ptr);
                Nat.IShellItemImageFactory factory = com as Nat.IShellItemImageFactory;
                if (factory == null) return false;
                IntPtr hbm;
                hr = factory.GetImage(new Nat.SIZE(size, size), Nat.SIIGBF_RESIZETOFIT | Nat.SIIGBF_BIGGERSIZEOK, out hbm);
                if (hr != 0 || hbm == IntPtr.Zero) return false;
                try
                {
                    BitmapSource src = WpfImaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    SavePng(src, outputPath);
                    return true;
                }
                finally
                {
                    Nat.DeleteObject(hbm);
                }
            }
            catch
            {
                return false;
            }
            finally
            {
                if (com != null)
                {
                    try { Marshal.ReleaseComObject(com); }
                    catch { }
                }
                if (ptr != IntPtr.Zero)
                {
                    try { Marshal.Release(ptr); }
                    catch { }
                }
            }
        }

        private static bool TryFileIcon(string path, string outputPath)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (!path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                try { if (!File.Exists(path)) return false; }
                catch { return false; }
            }
            IntPtr hIcon = IntPtr.Zero;
            Nat.SHFILEINFO info = new Nat.SHFILEINFO();
            try
            {
                IntPtr ret = Nat.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(typeof(Nat.SHFILEINFO)), Nat.SHGFI_ICON | Nat.SHGFI_LARGEICON);
                if (ret == IntPtr.Zero || info.hIcon == IntPtr.Zero) return false;
                hIcon = info.hIcon;
                BitmapSource src = WpfImaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                SavePng(src, outputPath);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (hIcon != IntPtr.Zero) Nat.DestroyIcon(hIcon);
            }
        }

        private static void SavePng(BitmapSource src, string path)
        {
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            string temp = path + ".tmp";
            using (FileStream fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                enc.Save(fs);
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }

        public static string ImportIconFile(string sourcePath, string displayName, string accent)
        {
            try
            {
                if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath)) return null;
                string sig = "custom:" + sourcePath.ToLowerInvariant() + "|" + File.GetLastWriteTimeUtc(sourcePath).Ticks;
                string path = CachePathFor(sig);
                if (File.Exists(path) && new FileInfo(path).Length > 0) return path;

                BitmapFrame best = null;
                using (FileStream fs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    BitmapDecoder dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    for (int i = 0; i < dec.Frames.Count; i++)
                    {
                        BitmapFrame frame = dec.Frames[i];
                        if (best == null || frame.PixelWidth * frame.PixelHeight > best.PixelWidth * best.PixelHeight)
                            best = frame;
                    }
                }
                if (best == null) return null;

                BitmapSource src = best;
                int maxSide = Math.Max(src.PixelWidth, src.PixelHeight);
                if (maxSide > 256)
                {
                    double k = 256.0 / maxSide;
                    TransformedBitmap scaled = new TransformedBitmap(src,
                        new System.Windows.Media.ScaleTransform(k, k));
                    scaled.Freeze();
                    src = scaled;
                }
                SavePng(src, path);
                return path;
            }
            catch (Exception ex)
            {
                Log.Warn("导入自定义图标失败: " + ex.Message);
                return null;
            }
        }

        public static string EnsureResourceIcon(string signature, string resourceName, bool force)
        {
            string path = CachePathFor(signature);
            try
            {
                byte[] data = ReadResourceBytes(resourceName);
                if (data == null || data.Length == 0) return null;
                bool write = force || !File.Exists(path);
                if (!write)
                {
                    try
                    {
                        byte[] existing = File.ReadAllBytes(path);
                        if (existing.Length != data.Length) write = true;
                        else
                        {
                            for (int i = 0; i < data.Length; i++)
                            {
                                if (existing[i] != data[i]) { write = true; break; }
                            }
                        }
                    }
                    catch
                    {
                        write = true;
                    }
                }
                if (write)
                {
                    string temp = path + ".tmp";
                    File.WriteAllBytes(temp, data);
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(temp, path);
                }
                return path;
            }
            catch (Exception ex)
            {
                Log.Warn("写入内置图标失败: " + resourceName + " / " + ex.Message);
                return null;
            }
        }

        private static byte[] ReadResourceBytes(string name)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(name))
                {
                    if (s != null)
                    {
                        using (MemoryStream ms = new MemoryStream())
                        {
                            byte[] buffer = new byte[8192];
                            int read;
                            while ((read = s.Read(buffer, 0, buffer.Length)) > 0)
                                ms.Write(buffer, 0, read);
                            return ms.ToArray();
                        }
                    }
                }
                string fallback = Path.Combine(Path.Combine(AppPaths.ExeDir, "assets"), name);
                if (File.Exists(fallback)) return File.ReadAllBytes(fallback);
            }
            catch (Exception ex)
            {
                Log.Warn("读取内置图标失败: " + name + " / " + ex.Message);
            }
            return null;
        }

        public static string CreateFallback(string path, string displayName, string accent)
        {
            try
            {
                if (File.Exists(path)) return path;
                int size = 256;
                using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        g.Clear(Color.Transparent);

                        Color accentColor = ColorTranslator.FromHtml("#" + (string.IsNullOrEmpty(accent) ? "64D2FF" : accent.TrimStart('#')));
                        Color light = Blend(accentColor, Color.White, 0.26);
                        Color dark = Blend(accentColor, Color.Black, 0.24);

                        using (GraphicsPath gp = RoundedRect(new RectangleF(12, 12, size - 24, size - 24), 62))
                        using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 0, size, size), light, dark, 55f))
                        {
                            g.FillPath(lb, gp);
                            using (Pen pen = new Pen(Color.FromArgb(90, 255, 255, 255), 2f))
                                g.DrawPath(pen, gp);
                        }

                        using (LinearGradientBrush gloss = new LinearGradientBrush(new Rectangle(22, 20, size - 44, 112), Color.FromArgb(85, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                        using (GraphicsPath top = RoundedRect(new RectangleF(22, 20, size - 44, 100), 34))
                            g.FillPath(gloss, top);

                        string initial = Initial(displayName);
                        using (Font font = new Font("Microsoft YaHei UI", initial.Length > 1 ? 82f : 104f, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel))
                        using (StringFormat sf = new StringFormat())
                        {
                            sf.Alignment = StringAlignment.Center;
                            sf.LineAlignment = StringAlignment.Center;
                            RectangleF rect = new RectangleF(0, 4, size, size);
                            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(65, 0, 0, 0)))
                                g.DrawString(initial, font, shadow, new RectangleF(0, 9, size, size), sf);
                            using (SolidBrush text = new SolidBrush(Color.White))
                                g.DrawString(initial, font, text, rect, sf);
                        }

                        using (Pen edge = new Pen(Color.FromArgb(55, 255, 255, 255), 1.2f))
                        using (GraphicsPath gp2 = RoundedRect(new RectangleF(12, 12, size - 24, size - 24), 62))
                            g.DrawPath(edge, gp2);
                    }
                    string temp = path + ".tmp";
                    bmp.Save(temp, ImageFormat.Png);
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(temp, path);
                }
                return path;
            }
            catch (Exception ex)
            {
                Log.Warn("生成占位图标失败: " + ex.Message);
                return null;
            }
        }

        private static string Initial(string name)
        {
            if (string.IsNullOrEmpty(name)) return "AI";
            name = name.Trim();
            if (name.Length == 0) return "AI";
            char c = name[0];
            if (char.IsLetterOrDigit(c) && c < 128)
            {
                if (name.Length >= 2 && char.IsUpper(name[0]) && char.IsUpper(name[1]))
                    return name.Substring(0, 2);
                return char.ToUpperInvariant(c).ToString();
            }
            return c.ToString();
        }

        private static Color Blend(Color a, Color b, double t)
        {
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        private static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static string Sha1(string text)
        {
            using (SHA1Managed sha = new SHA1Managed())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
                StringBuilder sb = new StringBuilder(bytes.Length * 2);
                for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }

    internal static class AgentDiscovery
    {
        public static DiscoveryResult Scan(bool forceIcons)
        {
            DiscoveryResult result = new DiscoveryResult();
            try
            {
                ScanAppsFolder(result, forceIcons);
                result.Success = true;
                result.Message = result.Agents.Count == 0 ? "没有发现可用的智能体" : "已发现 " + result.Agents.Count + " 个智能体";
            }
            catch (Exception ex)
            {
                Log.Error("扫描智能体失败", ex);
                result.Success = false;
                result.Message = "扫描失败：" + ex.Message;
            }
            if (result.Agents.Count == 0)
            {
                try
                {
                    ScanStartMenu(result, forceIcons);
                    result.Success = true;
                    if (result.Agents.Count > 0)
                        result.Message = "已发现 " + result.Agents.Count + " 个智能体";
                }
                catch (Exception ex)
                {
                    Log.Warn("开始菜单备用扫描失败: " + ex.Message);
                }
            }
            try
            {
                List<AgentConfig> cli = CliSupport.Discover(forceIcons);
                for (int i = 0; i < cli.Count; i++) result.Agents.Add(cli[i]);
                if (result.Agents.Count > 0)
                    result.Message = "已发现 " + result.Agents.Count + " 个智能体";
            }
            catch (Exception ex)
            {
                Log.Warn("扫描命令行智能体失败: " + ex.Message);
            }
            result.Agents.Sort(delegate(AgentConfig a, AgentConfig b)
            {
                int ca = a.Category == "assistant" ? 0 : (a.Category == "ide" ? 1 : 2);
                int cb = b.Category == "assistant" ? 0 : (b.Category == "ide" ? 1 : 2);
                if (ca != cb) return ca.CompareTo(cb);
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return result;
        }

        private static void ScanAppsFolder(DiscoveryResult result, bool forceIcons)
        {
            Type shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) throw new InvalidOperationException("无法创建 Shell.Application");
            object shellObj = Activator.CreateInstance(shellType);
            dynamic shell = shellObj;
            object folderObj = null;
            try
            {
                folderObj = shell.NameSpace("shell:AppsFolder");
                if (folderObj == null) return;
                dynamic folder = folderObj;
                dynamic items = folder.Items();
                if (items == null) return;

                HashSet<string> signatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (dynamic item in items)
                {
                    try
                    {
                        bool isFolder = false;
                        try { isFolder = (bool)item.IsFolder; }
                        catch { }
                        if (isFolder) continue;

                        string display = SafeString(item.Name);
                        if (string.IsNullOrEmpty(display)) continue;
                        KnownApp known = AppCatalog.Match(display);
                        if (known == null) continue;

                        result.Inspected++;
                        string aumid = GetExtended(item, "System.AppUserModel.ID");
                        string target = GetExtended(item, "System.Link.TargetParsingPath");
                        string itemPath = SafeString(item.Path);

                        if (string.IsNullOrEmpty(aumid) && LooksLikeAumid(itemPath)) aumid = itemPath;
                        if (string.IsNullOrEmpty(target) && LooksLikeFilePath(itemPath)) target = itemPath;
                        if (AppCatalog.IsSelf(target) || AppCatalog.IsSelf(aumid)) continue;

                        string type;
                        if (!string.IsNullOrEmpty(target) && (File.Exists(target) || target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)))
                        {
                            type = TargetTypes.App;
                        }
                        else if (!string.IsNullOrEmpty(target) && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            type = TargetTypes.App;
                        }
                        else if (!string.IsNullOrEmpty(aumid))
                        {
                            type = TargetTypes.Aumid;
                            target = aumid;
                        }
                        else
                        {
                            continue;
                        }

                        string name = AppCatalog.CanonicalName(display);
                        string category = AppCatalog.CategoryFor(display);
                        string sig = type == TargetTypes.Aumid ? "aumid:" + aumid.ToLowerInvariant() : "app:" + target.ToLowerInvariant();
                        string nameKey = name.ToLowerInvariant() + "|" + category;
                        if (!signatures.Add(sig)) continue;
                        if (!names.Add(nameKey)) continue;

                        AgentConfig a = new AgentConfig();
                        a.Id = "auto-" + IconExtractor.Sha1(sig).Substring(0, 12);
                        a.Name = name;
                        a.ShortName = AppCatalog.ShortNameFor(name);
                        a.Category = category;
                        a.TargetType = type;
                        a.Target = target;
                        a.Aumid = aumid;
                        a.Accent = AppCatalog.AccentFor(display);
                        a.Source = AgentSources.Auto;
                        a.Enabled = true;
                        a.AddedAt = DateTime.Now.Ticks;
                        a.ProcessHints = AppCatalog.HintsFor(display, target, aumid);
                        a.RuntimeAvailable = true;
                        a.RuntimeNote = "";

                        string parsing = !string.IsNullOrEmpty(aumid) ? "shell:AppsFolder\\" + aumid : target;
                        a.IconFile = IconExtractor.EnsureIcon(sig, parsing, name, a.Accent, forceIcons);
                        result.Agents.Add(a);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("读取商店应用条目失败: " + ex.Message);
                    }
                }
            }
            finally
            {
                if (folderObj != null) { try { Marshal.ReleaseComObject(folderObj); } catch { } }
                if (shellObj != null) { try { Marshal.ReleaseComObject(shellObj); } catch { } }
            }
        }

        private static void ScanStartMenu(DiscoveryResult result, bool forceIcons)
        {
            List<string> dirs = new List<string>();
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
            string user = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
            if (!string.IsNullOrEmpty(common)) dirs.Add(Path.Combine(common, "Programs"));
            if (!string.IsNullOrEmpty(user)) dirs.Add(Path.Combine(user, "Programs"));

            Type wshType = Type.GetTypeFromProgID("WScript.Shell");
            object wshObj = wshType == null ? null : Activator.CreateInstance(wshType);
            dynamic wsh = wshObj;
            HashSet<string> signatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                for (int d = 0; d < dirs.Count; d++)
                {
                    if (!Directory.Exists(dirs[d])) continue;
                    string[] files;
                    try { files = Directory.GetFiles(dirs[d], "*.lnk", SearchOption.AllDirectories); }
                    catch { continue; }
                    for (int i = 0; i < files.Length; i++)
                    {
                        try
                        {
                            string lnk = files[i];
                            string display = Path.GetFileNameWithoutExtension(lnk);
                            KnownApp known = AppCatalog.Match(display);
                            string target = null;
                            if (known == null && wsh != null)
                            {
                                dynamic sc = wsh.CreateShortcut(lnk);
                                string desc = SafeString(sc.Description);
                                if (!string.IsNullOrEmpty(desc) && AppCatalog.Match(desc) != null)
                                {
                                    display = desc;
                                    known = AppCatalog.Match(desc);
                                }
                            }
                            if (known == null) continue;

                            if (wsh != null)
                            {
                                dynamic sc = wsh.CreateShortcut(lnk);
                                target = SafeString(sc.TargetPath);
                            }
                            if (string.IsNullOrEmpty(target) || !File.Exists(target) || AppCatalog.IsSelf(target)) continue;

                            string sig = "app:" + target.ToLowerInvariant();
                            string name = AppCatalog.CanonicalName(display);
                            string category = AppCatalog.CategoryFor(display);
                            string nameKey = name.ToLowerInvariant() + "|" + category;
                            if (!signatures.Add(sig)) continue;
                            if (!names.Add(nameKey)) continue;

                            AgentConfig a = new AgentConfig();
                            a.Id = "auto-" + IconExtractor.Sha1(sig).Substring(0, 12);
                            a.Name = name;
                            a.ShortName = AppCatalog.ShortNameFor(name);
                            a.Category = category;
                            a.TargetType = TargetTypes.App;
                            a.Target = target;
                            a.Aumid = "";
                            a.Accent = AppCatalog.AccentFor(display);
                            a.Source = AgentSources.Auto;
                            a.Enabled = true;
                            a.AddedAt = DateTime.Now.Ticks;
                            a.ProcessHints = AppCatalog.HintsFor(display, target, "");
                            a.RuntimeAvailable = true;
                            a.IconFile = IconExtractor.EnsureIcon(sig, lnk, name, a.Accent, forceIcons);
                            result.Agents.Add(a);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            finally
            {
                if (wshObj != null) { try { Marshal.ReleaseComObject(wshObj); } catch { } }
            }
        }

        private static string GetExtended(dynamic item, string property)
        {
            try
            {
                object v = item.ExtendedProperty(property);
                return SafeString(v);
            }
            catch
            {
                return "";
            }
        }

        private static string SafeString(object value)
        {
            if (value == null) return "";
            try { return Convert.ToString(value); }
            catch { return ""; }
        }

        private static bool LooksLikeFilePath(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (s.IndexOf('\\') >= 0 || s.IndexOf('/') >= 0) return true;
            return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
        }

        private static bool LooksLikeAumid(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (LooksLikeFilePath(s)) return false;
            if (s.IndexOf(':') >= 0) return false;
            return s.IndexOf('!') >= 0 || s.IndexOf('.') > 0;
        }
    }

    internal static class AgentPipeline
    {
        public static void RefreshAvailability(AppConfig cfg)
        {
            if (cfg == null || cfg.Agents == null) return;
            for (int i = 0; i < cfg.Agents.Count; i++)
            {
                AgentConfig a = cfg.Agents[i];
                if (a == null) continue;
                a.RuntimeAvailable = a.IsTargetValid();
                if (!a.RuntimeAvailable) a.RuntimeNote = "未找到应用";
                else if (!a.Enabled) a.RuntimeNote = "已从轮盘关闭";
                else a.RuntimeNote = "";
            }
        }

        public static void Merge(AppConfig cfg, DiscoveryResult scan, bool forceIcons)
        {
            if (cfg == null || scan == null) return;
            if (cfg.Agents == null) cfg.Agents = new List<AgentConfig>();
            if (cfg.IgnoredSignatures == null) cfg.IgnoredSignatures = new List<string>();

            // Earlier scans could add this app itself as "Copilot".
            cfg.Agents.RemoveAll(delegate(AgentConfig a)
            {
                return a != null && a.IsAuto && AppCatalog.IsSelf(a.Target);
            });

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < cfg.IgnoredSignatures.Count; i++) ignored.Add(cfg.IgnoredSignatures[i]);

            Dictionary<string, AgentConfig> bySig = new Dictionary<string, AgentConfig>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, AgentConfig> byName = new Dictionary<string, AgentConfig>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < cfg.Agents.Count; i++)
            {
                AgentConfig a = cfg.Agents[i];
                if (a == null) continue;
                if (!bySig.ContainsKey(a.Signature)) bySig[a.Signature] = a;
                string nk = AppCatalog.NormalizeToken(a.Name) + "|" + a.Category;
                if (!byName.ContainsKey(nk)) byName[nk] = a;
            }

            for (int i = 0; i < scan.Agents.Count; i++)
            {
                AgentConfig d = scan.Agents[i];
                if (d == null) continue;
                string sig = d.Signature;
                seen.Add(sig);
                if (ignored.Contains(sig)) continue;

                AgentConfig existing;
                if (!bySig.TryGetValue(sig, out existing))
                {
                    string nk = AppCatalog.NormalizeToken(d.Name) + "|" + d.Category;
                    byName.TryGetValue(nk, out existing);
                }

                if (existing != null)
                {
                    existing.RuntimeAvailable = true;
                    existing.RuntimeNote = "";
                    if (existing.IsAuto)
                    {
                        existing.Name = d.Name;
                        existing.ShortName = d.ShortName;
                        existing.Category = d.Category;
                        existing.TargetType = d.TargetType;
                        existing.Target = d.Target;
                        existing.CliKind = d.CliKind;
                        existing.Aumid = d.Aumid;
                        existing.ProcessHints = d.ProcessHints;
                        existing.Accent = d.Accent;
                        if (!string.IsNullOrEmpty(d.IconFile) && (forceIcons || string.IsNullOrEmpty(existing.IconFile) || !File.Exists(existing.IconFile)))
                            existing.IconFile = d.IconFile;
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(existing.IconFile) && !string.IsNullOrEmpty(d.IconFile))
                            existing.IconFile = d.IconFile;
                    }
                    bySig[existing.Signature] = existing;
                }
                else
                {
                    cfg.Agents.Add(d);
                    bySig[sig] = d;
                    string nk2 = AppCatalog.NormalizeToken(d.Name) + "|" + d.Category;
                    if (!byName.ContainsKey(nk2)) byName[nk2] = d;
                }
            }

            for (int i = 0; i < cfg.Agents.Count; i++)
            {
                AgentConfig a = cfg.Agents[i];
                if (a == null) continue;
                if (a.IsAuto && !seen.Contains(a.Signature))
                {
                    if (a.TargetType == TargetTypes.Cli)
                    {
                        a.RuntimeAvailable = CliSupport.IsAvailable(a.CliKind);
                        a.RuntimeNote = a.RuntimeAvailable ? "" : "未找到 " + CliSupport.CommandFor(a.CliKind);
                    }
                    else if (a.TargetType == TargetTypes.App && !string.IsNullOrEmpty(a.Target) && File.Exists(a.Target))
                    {
                        a.RuntimeAvailable = true;
                        a.RuntimeNote = "";
                    }
                    else
                    {
                        a.RuntimeAvailable = false;
                        a.RuntimeNote = "本次扫描未发现";
                    }
                }
                else if (!a.IsAuto)
                {
                    a.RuntimeAvailable = a.IsTargetValid();
                    if (!a.RuntimeAvailable) a.RuntimeNote = "未找到应用";
                }
                if (!a.Enabled && a.RuntimeAvailable) a.RuntimeNote = "已从轮盘关闭";
            }

            if (!string.IsNullOrEmpty(cfg.DefaultAgentId))
            {
                AgentConfig def = cfg.FindAgent(cfg.DefaultAgentId);
                if (def == null || !def.IsUsable())
                {
                    AgentConfig replacement = PickDefault(cfg);
                    cfg.DefaultAgentId = replacement == null ? "" : replacement.Id;
                }
            }
            if (string.IsNullOrEmpty(cfg.DefaultAgentId))
            {
                AgentConfig replacement = PickDefault(cfg);
                cfg.DefaultAgentId = replacement == null ? "" : replacement.Id;
            }
        }

        public static AgentConfig PickDefault(AppConfig cfg)
        {
            if (cfg == null || cfg.Agents == null) return null;
            string[] preferred = new string[] { "chatgpt", "claude", "qoder", "antigravity", "gemini", "workbuddy", "copilot" };
            for (int p = 0; p < preferred.Length; p++)
            {
                for (int i = 0; i < cfg.Agents.Count; i++)
                {
                    AgentConfig a = cfg.Agents[i];
                    if (a != null && a.IsUsable() && AppCatalog.NormalizeToken(a.Name).IndexOf(preferred[p], StringComparison.OrdinalIgnoreCase) >= 0)
                        return a;
                }
            }
            for (int i = 0; i < cfg.Agents.Count; i++)
                if (cfg.Agents[i] != null && cfg.Agents[i].IsUsable()) return cfg.Agents[i];
            return null;
        }
    }
}
