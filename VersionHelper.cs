using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace MyImageHelper
{
    /// <summary>
    /// Helper to read the build AppVersion embedded into assembly metadata or a runtime version file,
    /// and normalize it to the required display format "##.##.###".
    /// Behaviors:
    ///  - If a file named "version.txt" exists in AppDomain.CurrentDomain.BaseDirectory, prefer that value.
    ///  - Otherwise try AssemblyInformationalVersion, FileVersionInfo, etc.
    /// </summary>
    public static class VersionHelper
    {
        // Returns normalized form "##.##.###" (major.config.build, padded)
        public static string GetNormalizedVersion()
        {
            // 1) If a version.txt exists next to the running app (works for single-file publishes too),
            // prefer it because single-file EXE metadata may not be readable via reflection.
            try
            {
                var baseDir = AppDomain.CurrentDomain.BaseDirectory ?? AppContext.BaseDirectory;
                var txtPath = Path.Combine(baseDir, "version.txt");
                if (File.Exists(txtPath))
                {
                    var fromFile = File.ReadAllText(txtPath).Trim();
                    if (!string.IsNullOrEmpty(fromFile))
                    {
                        if (fromFile.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                            fromFile = fromFile.Substring(1);
                        return Normalize(fromFile);
                    }
                }
            }
            catch
            {
                // Ignore and fall back to assembly metadata
            }

            // 2) Fallback: read assembly metadata (informational version or file version)
            var asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();

            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            string? raw = info;

            if (string.IsNullOrEmpty(raw))
            {
                try
                {
                    var fvi = FileVersionInfo.GetVersionInfo(asm.Location);
                    raw = fvi.ProductVersion ?? fvi.FileVersion;
                }
                catch
                {
                    raw = null;
                }
            }

            if (!string.IsNullOrEmpty(raw) && raw.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                raw = raw.Substring(1);

            return Normalize(raw);
        }

        private static string Normalize(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "00.00.000";

            // Accept inputs like "10.1.3", "10.01.003", "10.01.003.0" and ignore trailing components.
            var parts = raw.Split(new[] { '.', '-' }, StringSplitOptions.RemoveEmptyEntries);

            string major = parts.Length > 0 ? parts[0].PadLeft(2, '0') : "00";
            string config = parts.Length > 1 ? parts[1].PadLeft(2, '0') : "00";
            string build = parts.Length > 2 ? parts[2].PadLeft(3, '0') : "000";

            return $"{major}.{config}.{build}";
        }
    }
}