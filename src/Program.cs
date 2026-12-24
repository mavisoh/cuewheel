using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;

namespace CopilotRadial
{
    internal static class Program
    {
        private const string AppTitle = Brand.DisplayName;

        [STAThread]
        private static void Main(string[] args)
        {
            // WPF on .NET Framework is system-DPI aware by default even when
            // the manifest declares PerMonitorV2. Opt into monitor-based DPI
            // scaling before the first WPF type is loaded; otherwise windows
            // moved to a 150%/175% monitor keep 96-DPI content and look tiny.
            try { AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false); }
            catch { }
            try { System.Windows.Forms.Application.EnableVisualStyles(); } catch { }
            string configDir = null;
            bool portable = false;
            bool showSettings = false;
            bool showRing = false;
            bool showPlaza = false;
            bool showPrompt = false;
            bool showDiscover = false;
            bool diagnose = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                if (a.Equals("--portable", StringComparison.OrdinalIgnoreCase)) portable = true;
                else if (a.Equals("--settings", StringComparison.OrdinalIgnoreCase)) showSettings = true;
                else if (a.Equals("--ring", StringComparison.OrdinalIgnoreCase) || a.Equals("--demo", StringComparison.OrdinalIgnoreCase)) showRing = true;
                else if (a.Equals("--plaza", StringComparison.OrdinalIgnoreCase)) showPlaza = true;
                else if (a.Equals("--prompt", StringComparison.OrdinalIgnoreCase)) showPrompt = true;
                else if (a.Equals("--discover", StringComparison.OrdinalIgnoreCase)) showDiscover = true;
                else if (a.Equals("--diagnose", StringComparison.OrdinalIgnoreCase)) diagnose = true;
                else if (a.Equals("--config", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    configDir = args[++i];
                }
                else if (a.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
                {
                    configDir = a.Substring("--config=".Length);
                }
            }

            AppPaths.Initialize(configDir, portable);
            Log.Info("==============================");
            Log.Info(AppTitle + " 启动 · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Log.Info("配置目录: " + AppPaths.BaseDir);
            Log.Info("命令行: " + string.Join(" ", args));

            if (diagnose)
            {
                RunDiagnose();
                return;
            }

            // One instance per Windows session, regardless of configuration directory.
            // A second launch only asks the running instance to show its settings.
            const string instanceKey = "Local\\CopilotRadial.SingleInstance";
            string mutexName = instanceKey + ".mutex";
            string eventName = instanceKey + ".show";

            bool createdNew = false;
            Mutex mutex = new Mutex(true, mutexName, out createdNew);
            bool owner = createdNew;
            if (!createdNew)
            {
                try { owner = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { owner = true; }
            }

            if (!owner)
            {
                SignalExistingInstance(eventName);
                try { mutex.Dispose(); } catch { }
                return;
            }

            EventWaitHandle showEvent = null;
            try
            {
                bool createdEvent;
                showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName, out createdEvent);
            }
            catch (Exception ex)
            {
                Log.Warn("创建单实例事件失败: " + ex.Message);
            }

            bool existed;
            AppConfig config = ConfigStore.Load(out existed);
            if (config.Agents.Count > 0)
                AgentPipeline.RefreshAvailability(config);
            Log.Info("载入配置: " + config.Agents.Count + " 个智能体, 默认=" + config.DefaultAgentId);
            Perf.Mark("program loaded");

            // Ensure the configuration is materialised on first launch so users can
            // find and edit it even before adding anything.
            if (!existed) ConfigStore.Save(config);

            try
            {
                RadialApp app = new RadialApp(config, !existed, showSettings, showRing, showPlaza, showPrompt,
                    showDiscover, showEvent == null ? null : eventName);
                app.Run();
            }
            catch (Exception ex)
            {
                Log.Error("应用崩溃", ex);
                try
                {
                    MessageBox.Show(Brand.DisplayName + " 遇到错误：\n" + ex.Message +
                        "\n\n详细信息已写入：\n" + Path.Combine(AppPaths.LogsDir, "app.log"),
                        AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                }
                catch { }
            }
            finally
            {
                if (showEvent != null)
                {
                    try { showEvent.Close(); } catch { }
                }
                try
                {
                    if (owner) mutex.ReleaseMutex();
                }
                catch { }
                try { mutex.Dispose(); } catch { }
                Log.Info(AppTitle + " 退出");
            }
        }

        private static void SignalExistingInstance(string eventName)
        {
            try
            {
                EventWaitHandle ev = null;
                for (int i = 0; i < 20 && ev == null; i++)
                {
                    if (EventWaitHandle.TryOpenExisting(eventName, out ev)) break;
                    Thread.Sleep(80);
                }
                if (ev != null)
                {
                    ev.Set();
                    ev.Close();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("通知已有实例失败: " + ex.Message);
            }
        }

        private static void RunDiagnose()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(Brand.DisplayName + " 诊断报告");
            sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("版本: " + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version);
            sb.AppendLine("配置目录: " + AppPaths.BaseDir);
            sb.AppendLine("可执行文件: " + System.Reflection.Assembly.GetExecutingAssembly().Location);
            sb.AppendLine("系统: " + Environment.OSVersion.VersionString + " / " + CultureInfo.CurrentCulture.Name);
            sb.AppendLine();

            bool existed;
            AppConfig cfg = ConfigStore.Load(out existed);
            sb.AppendLine("配置存在: " + existed);
            sb.AppendLine("默认智能体: " + (cfg.DefaultAgent == null ? "(无)" : cfg.DefaultAgent.Name));
            sb.AppendLine();

            DiscoveryResult scan = null;
            try
            {
                scan = AgentDiscovery.Scan(false);
            }
            catch (Exception ex)
            {
                sb.AppendLine("扫描失败: " + ex);
            }

            if (scan != null)
            {
                sb.AppendLine("扫描: " + (scan.Success ? "成功" : "失败") + " · " + scan.Message + " · 检查 " + scan.Inspected + " 项");
                sb.AppendLine("发现 " + scan.Agents.Count + " 个智能体:");
                for (int i = 0; i < scan.Agents.Count; i++)
                {
                    AgentConfig a = scan.Agents[i];
                    sb.AppendLine(string.Format("  [{0}] {1} | {2} | {3} | {4}",
                        i + 1, a.Name, a.Category, a.TargetType, a.Target));
                    sb.AppendLine("      icon: " + (a.IconFile ?? "(none)") + (File.Exists(a.IconFile ?? "") ? " [ok]" : " [missing]"));
                    if (!string.IsNullOrEmpty(a.Aumid)) sb.AppendLine("      aumid: " + a.Aumid);
                    if (a.ProcessHints != null && a.ProcessHints.Count > 0)
                        sb.AppendLine("      hints: " + string.Join(", ", a.ProcessHints.ToArray()));
                }
            }
            sb.AppendLine();
            sb.AppendLine("配置中的智能体 (" + cfg.Agents.Count + "):");
            for (int i = 0; i < cfg.Agents.Count; i++)
            {
                AgentConfig a = cfg.Agents[i];
                sb.AppendLine(string.Format("  [{0}] {1} | {2} | {3} | enabled={4} | default={5} | icon={6}",
                    i + 1, a.Name, a.Category, a.Target, a.Enabled,
                    a.Id == cfg.DefaultAgentId, a.IconFile));
            }

            string path = Path.Combine(AppPaths.BaseDir, "diagnose.txt");
            try
            {
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                Log.Info("诊断报告已写入 " + path);
            }
            catch (Exception ex)
            {
                Log.Error("写入诊断报告失败", ex);
            }
        }
    }
}
