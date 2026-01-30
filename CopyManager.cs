using System;
using System.IO;

namespace MyImageHelper
{
    public static class CopyManager
    {
        public static string CopySingleWithIndex(string sourcePath, string targetFolder, string targetName, int requestedIndex, out int usedIndex)
        {
            if (!Directory.Exists(targetFolder))
                throw new DirectoryNotFoundException(targetFolder);

            int index = Math.Max(1, requestedIndex);
            int padding = 2;
            string sanitizedTargetName = SanitizeFileName(targetName);

            string ext = Path.GetExtension(sourcePath);
            string dest;
            while (true)
            {
                if (index > 99 && padding == 2) padding = 3;
                string candidate = $"{sanitizedTargetName} IDX-{index.ToString($"D{padding}")}{ext}";
                dest = Path.Combine(targetFolder, candidate);
                if (!File.Exists(dest))
                    break;
                index++;
            }

            File.Copy(sourcePath, dest);

            try
            {
                var c = File.GetCreationTime(sourcePath);
                var m = File.GetLastWriteTime(sourcePath);
                File.SetCreationTime(dest, c);
                File.SetLastWriteTime(dest, m);
            }
            catch
            {
                // ignore
            }

            usedIndex = index;
            return dest;
        }

        private static string SanitizeFileName(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '-');
            return name;
        }
    }
}
