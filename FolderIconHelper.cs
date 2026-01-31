using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MyImageHelper
{
    /// <summary>
    /// Helper class for assigning and removing custom icons for folders.
    /// Writes desktop.ini files and sets appropriate file/folder attributes.
    /// </summary>
    public static class FolderIconHelper
    {
        // Shell32.dll imports for notifying Explorer of changes
        [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        private const uint SHCNE_ASSOCCHANGED = 0x08000000;
        private const uint SHCNF_IDLIST = 0x0000;

        /// <summary>
        /// Assigns a custom icon to the specified folder.
        /// </summary>
        /// <param name="folderPath">The full path to the folder.</param>
        /// <param name="iconPath">The full path to the .ico file.</param>
        public static void AssignIcon(string folderPath, string iconPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
                throw new ArgumentException("Folder path cannot be null or empty.", nameof(folderPath));

            if (!Directory.Exists(folderPath))
                throw new DirectoryNotFoundException($"Folder not found: {folderPath}");

            if (string.IsNullOrWhiteSpace(iconPath))
                throw new ArgumentException("Icon path cannot be null or empty.", nameof(iconPath));

            if (!File.Exists(iconPath))
                throw new FileNotFoundException($"Icon file not found: {iconPath}", iconPath);

            var desktopIniPath = Path.Combine(folderPath, "desktop.ini");

            // Backup existing desktop.ini if present
            if (File.Exists(desktopIniPath))
            {
                var backupPath = desktopIniPath + ".backup";
                try
                {
                    // Remove readonly/hidden/system attributes to allow backup
                    var attrs = File.GetAttributes(desktopIniPath);
                    if ((attrs & FileAttributes.ReadOnly) == FileAttributes.ReadOnly ||
                        (attrs & FileAttributes.Hidden) == FileAttributes.Hidden ||
                        (attrs & FileAttributes.System) == FileAttributes.System)
                    {
                        File.SetAttributes(desktopIniPath, FileAttributes.Normal);
                    }

                    File.Copy(desktopIniPath, backupPath, overwrite: true);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Failed to backup existing desktop.ini: {ex.Message}", ex);
                }
            }

            // Write desktop.ini with ASCII encoding
            var iniContent = new StringBuilder();
            iniContent.AppendLine("[.ShellClassInfo]");
            iniContent.AppendLine($"IconResource={iconPath},0");

            try
            {
                // Ensure the file can be written (remove attributes if it exists)
                if (File.Exists(desktopIniPath))
                {
                    File.SetAttributes(desktopIniPath, FileAttributes.Normal);
                }

                // Write with ASCII encoding
                File.WriteAllText(desktopIniPath, iniContent.ToString(), Encoding.ASCII);

                // Set desktop.ini attributes: Hidden + System
                File.SetAttributes(desktopIniPath, FileAttributes.Hidden | FileAttributes.System);

                // Set folder attributes to System (required for custom icons)
                var folderAttrs = File.GetAttributes(folderPath);
                if ((folderAttrs & FileAttributes.System) != FileAttributes.System)
                {
                    File.SetAttributes(folderPath, folderAttrs | FileAttributes.System);
                }

                // Notify Explorer to refresh
                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to assign icon to folder: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Removes the custom icon from the specified folder.
        /// </summary>
        /// <param name="folderPath">The full path to the folder.</param>
        public static void RemoveIcon(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
                throw new ArgumentException("Folder path cannot be null or empty.", nameof(folderPath));

            if (!Directory.Exists(folderPath))
                throw new DirectoryNotFoundException($"Folder not found: {folderPath}");

            var desktopIniPath = Path.Combine(folderPath, "desktop.ini");

            if (!File.Exists(desktopIniPath))
                return; // Nothing to remove

            try
            {
                // Remove attributes to allow deletion
                File.SetAttributes(desktopIniPath, FileAttributes.Normal);
                File.Delete(desktopIniPath);

                // Remove System attribute from folder
                var folderAttrs = File.GetAttributes(folderPath);
                if ((folderAttrs & FileAttributes.System) == FileAttributes.System)
                {
                    File.SetAttributes(folderPath, folderAttrs & ~FileAttributes.System);
                }

                // Notify Explorer to refresh
                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to remove icon from folder: {ex.Message}", ex);
            }
        }
    }
}
