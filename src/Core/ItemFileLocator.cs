using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BG3Trainer.Core
{
    // 决定启动时载入哪个物品表
    public static class ItemFileLocator
    {
        // 随程序发布的默认物品表（与 exe 放在一起）
        public const string DefaultFileName = "items.txt";

        // 顺序：用户手动选过的 → exe 旁边的默认物品表 → 各目录里文件名带 "uuid" 的 txt
        public static string Find(string savedPath, string exeDir, IEnumerable<string> searchDirs)
        {
            if (!string.IsNullOrEmpty(savedPath) && File.Exists(savedPath)) return savedPath;

            if (!string.IsNullOrEmpty(exeDir))
            {
                string def = Path.Combine(exeDir, DefaultFileName);
                if (File.Exists(def)) return def;
            }

            foreach (var d in (searchDirs ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var f = Directory.GetFiles(d, "*.txt")
                        .Where(x => Path.GetFileName(x).IndexOf("uuid", StringComparison.OrdinalIgnoreCase) >= 0)
                        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault();
                    if (f != null) return f;
                }
                catch { }
            }
            return null;
        }
    }
}
