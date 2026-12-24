using System;
using System.Diagnostics;

namespace CopilotRadial
{
    /// <summary>
    /// Opt-in memory diagnostics. Start the app with CUEWHEEL_MEMLOG=1 to
    /// append process and managed-heap snapshots to app.log. It stays off in
    /// normal use, so it adds no measurable cost to startup or summoning.
    /// </summary>
    internal static class Perf
    {
        public static readonly bool MemoryLog = string.Equals(
            Environment.GetEnvironmentVariable("CUEWHEEL_MEMLOG"), "1",
            StringComparison.OrdinalIgnoreCase);

        public static readonly bool TimingLog = string.Equals(
            Environment.GetEnvironmentVariable("CUEWHEEL_PERFLOG"), "1",
            StringComparison.OrdinalIgnoreCase);

        public static double MsSince(long timestamp)
        {
            return (Stopwatch.GetTimestamp() - timestamp) * 1000.0 / Stopwatch.Frequency;
        }

        public static void Mark(string stage)
        {
            if (!MemoryLog) return;
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    p.Refresh();
                    Log.Info(string.Format(
                        "MEM {0}: WS={1:F1}MB Priv={2:F1}MB Managed={3:F1}MB GC={4}/{5}/{6}",
                        stage,
                        p.WorkingSet64 / 1048576.0,
                        p.PrivateMemorySize64 / 1048576.0,
                        GC.GetTotalMemory(false) / 1048576.0,
                        GC.CollectionCount(0),
                        GC.CollectionCount(1),
                        GC.CollectionCount(2)));
                }
            }
            catch { }
        }
    }
}
