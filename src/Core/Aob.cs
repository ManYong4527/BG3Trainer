using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace BG3Trainer.Core
{
    public static class Aob
    {
        public static int[] Parse(string pat)
        {
            return pat.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                      .Select(t => t.Contains("?") ? -1 : Convert.ToInt32(t, 16)).ToArray();
        }
        public static List<int> FindAll(byte[] data, string pattern, int max = 100)
        {
            var p = Parse(pattern);
            var res = new List<int>();
            int first = p[0];
            for (int i = 0; i <= data.Length - p.Length; i++)
            {
                if (first >= 0 && data[i] != first) continue;
                bool ok = true;
                for (int j = 1; j < p.Length; j++)
                    if (p[j] >= 0 && data[i + j] != p[j]) { ok = false; break; }
                if (ok) { res.Add(i); if (res.Count >= max) break; }
            }
            return res;
        }
        public static bool Match(byte[] data, int at, string pattern)
        {
            var p = Parse(pattern);
            if (at < 0 || at + p.Length > data.Length) return false;
            for (int j = 0; j < p.Length; j++) if (p[j] >= 0 && data[at + j] != p[j]) return false;
            return true;
        }
    }

}
