using System;
using System.Collections.Generic;
using System.IO;

namespace MyImageHelper
{
    public static class ImageScanner
    {
        public static IEnumerable<string> EnumerateImages(string root, IEnumerable<string> extensions)
        {
            var extSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in extensions) extSet.Add(e.StartsWith(".") ? e : "." + e);

            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();

                string[] subs;
                try { subs = Directory.GetDirectories(dir); }
                catch { continue; }
                foreach (var s in subs) stack.Push(s);

                string[] files;
                try { files = Directory.GetFiles(dir); }
                catch { continue; }

                foreach (var f in files)
                {
                    string ext;
                    try { ext = Path.GetExtension(f); }
                    catch { continue; }

                    if (extSet.Contains(ext))
                        yield return f;
                }
            }
        }
    }
}
