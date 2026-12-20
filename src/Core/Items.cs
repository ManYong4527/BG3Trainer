using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BG3Trainer.Core
{
    public class Item { public string Uuid, Name, Key; }

    // 物品表：以 UUID 为主键；可追加新物品并写回原 txt（保持原编码与换行）
    public class ItemStore
    {
        static readonly Regex UuidRx = new Regex(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$");
        static readonly Regex UuidAny = new Regex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");

        public string FilePath { get; private set; }
        public readonly List<Item> All = new List<Item>();
        readonly Dictionary<string, Item> byUuid = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        Encoding enc;
        string newline = "\r\n";
        bool backedUp;

        public int Count { get { return All.Count; } }

        public static ItemStore Load(string path)
        {
            var st = new ItemStore { FilePath = path, enc = DetectEncoding(path) };
            string text = File.ReadAllText(path, st.enc);
            if (!text.Contains("\r\n") && text.Contains("\n")) st.newline = "\n";
            foreach (var raw in text.Split('\n'))
            {
                string uuid, name;
                if (!TryParseLine(raw, out uuid, out name)) continue;
                if (st.byUuid.ContainsKey(uuid)) continue;      // UUID 为主键：重复的只保留第一条
                st.Put(uuid, name);
            }
            return st;
        }

        Item Put(string uuid, string name)
        {
            var it = new Item { Uuid = uuid, Name = name, Key = (name + " " + uuid).ToLowerInvariant() };
            All.Add(it);
            byUuid[uuid] = it;
            return it;
        }

        public Item Find(string uuid)
        {
            Item it;
            return uuid != null && byUuid.TryGetValue(uuid.Trim(), out it) ? it : null;
        }

        public static bool IsUuid(string s) { return s != null && UuidRx.IsMatch(s.Trim()); }
        public static string NormalizeUuid(string s) { return s.Trim().ToLowerInvariant(); }

        // 解析 "uuid=名称" 或 "名称=uuid"
        public static bool TryParseLine(string line, out string uuid, out string name)
        {
            uuid = name = null;
            if (line == null) return false;
            line = line.Trim();
            int eq = line.IndexOf('=');
            if (eq < 0) return false;
            string a = line.Substring(0, eq).Trim(), b = line.Substring(eq + 1).Trim();
            if (IsUuid(a)) { uuid = NormalizeUuid(a); name = b; }
            else
            {
                int last = line.LastIndexOf('=');
                string a2 = line.Substring(0, last).Trim(), b2 = line.Substring(last + 1).Trim();
                if (!IsUuid(b2)) return false;
                uuid = NormalizeUuid(b2); name = a2;
            }
            if (name.Length == 0) name = "(无名称)";
            return true;
        }

        // 从任意文本里找出第一个 UUID（用于粘贴 / 剪贴板预填）
        public static string ExtractUuid(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var m = UuidAny.Match(text);
            return m.Success ? m.Value.ToLowerInvariant() : null;
        }

        // 追加新物品：UUID 重复时抛出异常；写入失败也抛出异常，内存不变
        public Item Add(string uuid, string name)
        {
            if (!IsUuid(uuid)) throw new ArgumentException("UUID 格式不正确");
            uuid = NormalizeUuid(uuid);
            name = (name ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (name.Length == 0) throw new ArgumentException("物品名称不能为空");
            var exist = Find(uuid);
            if (exist != null) throw new InvalidOperationException("物品表里已有这个 UUID：" + exist.Name);

            if (!backedUp)
            {
                string bak = FilePath + ".bak";
                if (!File.Exists(bak)) File.Copy(FilePath, bak);
                backedUp = true;
            }

            string line = (EndsWithNewline() ? "" : newline) + uuid + "=" + name + newline;
            var bytes = enc.GetBytes(line);   // GetBytes 不含 BOM，追加安全
            using (var fs = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.Read))
                fs.Write(bytes, 0, bytes.Length);
            return Put(uuid, name);
        }

        bool EndsWithNewline()
        {
            var nl = enc.GetBytes("\n");
            int pre = enc.GetPreamble().Length;
            using (var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (fs.Length <= pre) return true;              // 空文件：不需要先换行
                if (fs.Length < nl.Length) return false;
                fs.Seek(-nl.Length, SeekOrigin.End);
                var tail = new byte[nl.Length];
                fs.Read(tail, 0, tail.Length);
                return tail.SequenceEqual(nl);
            }
        }

        static Encoding DetectEncoding(string path)
        {
            var head = new byte[4];
            int n;
            using (var f = File.OpenRead(path)) n = f.Read(head, 0, 4);
            if (n >= 2 && head[0] == 0xFF && head[1] == 0xFE) return new UnicodeEncoding(false, true);
            if (n >= 2 && head[0] == 0xFE && head[1] == 0xFF) return new UnicodeEncoding(true, true);
            if (n >= 4 && head[1] == 0 && head[3] == 0) return new UnicodeEncoding(false, false);
            if (n >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return new UTF8Encoding(true);
            return new UTF8Encoding(false);
        }

        public static List<Item> Search(IEnumerable<Item> src, string q)
        {
            var terms = (q ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length == 0) return src.ToList();
            return src.Where(it => terms.All(t => it.Key.Contains(t))).ToList();
        }
    }

    // 收藏：只存 UUID，一行一个。FavoriteSet 可指定文件（便于测试），
    // Favorites 是程序使用的默认实例：%APPDATA%\BG3Trainer\favorites.txt
    public class FavoriteSet
    {
        readonly HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly string FilePath;

        public FavoriteSet(string filePath) { FilePath = filePath; }

        public int Count { get { return set.Count; } }
        public bool Has(string uuid) { return uuid != null && set.Contains(uuid.Trim()); }

        public void Load()
        {
            set.Clear();
            if (!File.Exists(FilePath)) return;
            foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                if (ItemStore.IsUuid(l)) set.Add(ItemStore.NormalizeUuid(l));
        }

        public void Set(string uuid, bool on)
        {
            if (!ItemStore.IsUuid(uuid)) return;
            uuid = ItemStore.NormalizeUuid(uuid);
            if (on) set.Add(uuid); else set.Remove(uuid);
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllLines(FilePath, set.OrderBy(x => x).ToArray(), new UTF8Encoding(false));
        }
    }

    public static class Favorites
    {
        static readonly FavoriteSet Default = new FavoriteSet(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BG3Trainer", "favorites.txt"));

        public static int Count { get { return Default.Count; } }
        public static bool Has(string uuid) { return Default.Has(uuid); }
        public static void Set(string uuid, bool on) { Default.Set(uuid, on); }
        public static void Save() { Default.Save(); }
        public static void Load() { try { Default.Load(); } catch { } }
    }
}
