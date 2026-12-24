using System;
using System.IO;
using System.Text;

namespace CopilotRadial
{
    internal static class AppPaths
    {
        public static string BaseDir;
        public static string ConfigPath;
        public static string IconsDir;
        public static string LogsDir;
        public static string CacheDir;
        public static string ToolsDir;
        public static string PromptSourcesDir;
        public static string PromptsPath;
        public static string CommunityPath;
        public static string ExeDir;
        public static string AssetsDir;
        public static bool Portable;
        public static string CustomDir;

        public static void Initialize(string customDir, bool portable)
        {
            ExeDir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            AssetsDir = Path.Combine(ExeDir, "assets");
            CustomDir = string.IsNullOrEmpty(customDir) ? null : Path.GetFullPath(customDir);
            Portable = portable;

            if (!string.IsNullOrEmpty(customDir))
            {
                BaseDir = Path.GetFullPath(customDir);
            }
            else if (portable || File.Exists(Path.Combine(ExeDir, "portable.ini")))
            {
                BaseDir = Path.Combine(ExeDir, "data");
            }
            else
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                BaseDir = Path.Combine(appData, "CopilotRadial");
            }

            IconsDir = Path.Combine(BaseDir, "icons");
            LogsDir = Path.Combine(BaseDir, "logs");
            CacheDir = Path.Combine(BaseDir, "cache");
            ToolsDir = Path.Combine(BaseDir, "tools");
            PromptSourcesDir = Path.Combine(BaseDir, "prompts", "sources");
            PromptsPath = Path.Combine(BaseDir, "prompts.json");
            CommunityPath = Path.Combine(BaseDir, "community.json");
            ConfigPath = Path.Combine(BaseDir, "config.json");

            EnsureDir(BaseDir);
            EnsureDir(IconsDir);
            EnsureDir(LogsDir);
            EnsureDir(CacheDir);
            EnsureDir(ToolsDir);
        }

        private static void EnsureDir(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch
            {
            }
        }
    }

    internal static class Log
    {
        private static readonly object Sync = new object();

        public static void Info(string message)
        {
            Write("INFO", message, null);
        }

        public static void Warn(string message)
        {
            Write("WARN", message, null);
        }

        public static void Error(string message, Exception ex)
        {
            Write("ERROR", message, ex);
        }

        private static void Write(string level, string message, Exception ex)
        {
            try
            {
                lock (Sync)
                {
                    string path = Path.Combine(AppPaths.LogsDir, "app.log");
                    RotateIfNeeded(path);
                    StringBuilder sb = new StringBuilder();
                    sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
                    sb.Append(" [");
                    sb.Append(level);
                    sb.Append("] ");
                    sb.Append(message);
                    if (ex != null)
                    {
                        sb.AppendLine();
                        sb.Append(ex.ToString());
                    }
                    sb.AppendLine();
                    File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
                }
            }
            catch
            {
            }
        }

        private static void RotateIfNeeded(string path)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 1024 * 1024)
                {
                    string old = path + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
            }
            catch
            {
            }
        }
    }
}
