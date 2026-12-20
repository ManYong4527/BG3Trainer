using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace BG3Trainer
{
    public class UpdateInfo
    {
        public Version Version;
        public string Tag, Notes, PageUrl, ZipUrl, ZipName, ShaUrl;
    }

    // 通过 GitHub Releases 自动更新：
    //   检查 → https://api.github.com/repos/{Owner}/{Repo}/releases/latest
    //   安装 → 下载 BG3Trainer-vX.Y.Z.zip，核对 .sha256，替换 exe（运行中的 exe 先改名为 .old），重启
    public static class Updater
    {
        public const string Owner = "ManYong4527", Repo = "BG3Trainer";
        public static string RepoUrl { get { return "https://github.com/" + Owner + "/" + Repo; } }
        static string DownloadPrefix { get { return RepoUrl.ToLowerInvariant() + "/releases/download/"; } }

        public static Version Current
        {
            get
            {
                var v = Assembly.GetEntryAssembly().GetName().Version;
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        static string AppDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        static string ExePath { get { return Assembly.GetEntryAssembly().Location; } }

        // ---------------------------------------------------------------- 设置
        static string SettingsDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BG3Trainer"); } }

        public static bool AutoCheck
        {
            get { try { return File.ReadAllText(Path.Combine(SettingsDir, "autoupdate.txt")).Trim() != "0"; } catch { return true; } }
            set { try { Directory.CreateDirectory(SettingsDir); File.WriteAllText(Path.Combine(SettingsDir, "autoupdate.txt"), value ? "1" : "0"); } catch { } }
        }

        public static string SkippedTag
        {
            get { try { return File.ReadAllText(Path.Combine(SettingsDir, "skipversion.txt")).Trim(); } catch { return null; } }
            set { try { Directory.CreateDirectory(SettingsDir); File.WriteAllText(Path.Combine(SettingsDir, "skipversion.txt"), value ?? ""); } catch { } }
        }

        // ---------------------------------------------------------------- 检查
        public static bool NetworkAvailable
        {
            get { try { return NetworkInterface.GetIsNetworkAvailable(); } catch { return true; } }
        }

        // 返回最新 Release；没有 Release 时返回 null；网络错误抛异常
        public static UpdateInfo FetchLatest(int timeoutMs)
        {
            EnableTls12();
            string json;
            try { json = HttpGetString("https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/latest", timeoutMs); }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound) return null;   // 还没有发布过
                throw;
            }

            return Parse(json);
        }

        public static UpdateInfo Parse(string json)
        {
            var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            var info = new UpdateInfo
            {
                Tag = Str(d, "tag_name"),
                Notes = Str(d, "body"),
                PageUrl = Str(d, "html_url"),
            };
            info.Version = ParseVersion(info.Tag);
            // .NET 里 JSON 数组可能是 ArrayList 也可能是 object[]，统一按 IEnumerable 处理
            var assets = d.ContainsKey("assets") ? d["assets"] as IEnumerable : null;
            if (assets != null)
            {
                foreach (var o in assets)
                {
                    var a = o as Dictionary<string, object>;
                    if (a == null) continue;
                    string name = Str(a, "name"), url = Str(a, "browser_download_url");
                    if (url == null || !url.ToLowerInvariant().StartsWith(DownloadPrefix)) continue;   // 只接受本仓库的下载地址
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { info.ZipUrl = url; info.ZipName = name; }
                    else if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)) info.ShaUrl = url;
                }
            }
            return info;
        }

        public static bool IsNewer(UpdateInfo u) { return IsNewer(u, Current); }

        public static bool IsNewer(UpdateInfo u, Version current)
        {
            return u != null && u.Version != null && u.ZipUrl != null && u.Version > current;
        }

        // "v1.3.1" / "1.3.1" / "v1.3.1-beta" → 1.3.1；无法解析返回 null
        public static Version ParseVersion(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            string t = tag.Trim().TrimStart('v', 'V');
            int dash = t.IndexOfAny(new[] { '-', '+' });
            if (dash >= 0) t = t.Substring(0, dash);
            Version v;
            if (!Version.TryParse(t, out v)) return null;
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            object o;
            return d.TryGetValue(k, out o) && o != null ? o.ToString() : null;
        }

        // ---------------------------------------------------------------- 下载与安装
        // progress: 0–100；完成后返回新 exe 的路径（调用方负责重启）
        public static string DownloadAndInstall(UpdateInfo u, Action<int> progress)
        {
            EnableTls12();
            string work = Path.Combine(Path.GetTempPath(), "BG3Trainer-update-" + u.Tag);
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            try
            {
                string zip = Path.Combine(work, u.ZipName);
                HttpDownload(u.ZipUrl, zip, progress);
                string sha = u.ShaUrl != null ? ParseShaFile(HttpGetString(u.ShaUrl, 15000)) : null;
                InstallFromZip(zip, sha, AppDir);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
            return ExePath;
        }

        // 校验 → 解压 → 替换 appDir 里的同名文件（旧文件改名为 .old）。
        // expectedSha 为 null 时跳过校验；校验或解压失败时 appDir 不会被改动。
        public static void InstallFromZip(string zipPath, string expectedSha, string appDir)
        {
            if (expectedSha != null)
            {
                string actual = Sha256OfFile(zipPath);
                if (!string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("下载的更新包校验失败（SHA256 不一致），已取消更新");
            }

            string extract = Path.Combine(Path.GetTempPath(), "BG3Trainer-extract-" + Guid.NewGuid().ToString("N"));
            try
            {
                ZipFile.ExtractToDirectory(zipPath, extract);
                if (!File.Exists(Path.Combine(extract, "BG3Trainer.exe"))) throw new InvalidDataException("更新包里没有 BG3Trainer.exe");

                // 运行中的文件不能覆盖，但可以改名
                foreach (var src in Directory.GetFiles(extract))
                {
                    string dest = Path.Combine(appDir, Path.GetFileName(src));

                    // 默认物品表：已存在就合并（只追加新物品），保留用户自己添加的物品
                    if (string.Equals(Path.GetFileName(src), Core.ItemFileLocator.DefaultFileName, StringComparison.OrdinalIgnoreCase) && File.Exists(dest))
                    {
                        try { MergeItemTable(dest, src); } catch { }   // 合并失败不影响程序本身的更新
                        continue;
                    }

                    if (File.Exists(dest))
                    {
                        string old = dest + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(dest, old);
                    }
                    File.Copy(src, dest);
                }
            }
            finally { try { Directory.Delete(extract, true); } catch { } }
        }

        // 把 newTable 里有、userTable 里没有的物品（按 UUID）追加到 userTable；返回追加的数量
        public static int MergeItemTable(string userTable, string newTable)
        {
            var mine = Core.ItemStore.Load(userTable);
            var incoming = Core.ItemStore.Load(newTable);
            int added = 0;
            foreach (var it in incoming.All)
            {
                if (mine.Find(it.Uuid) != null) continue;
                mine.Add(it.Uuid, it.Name);
                added++;
            }
            return added;
        }

        // ".sha256" 文件内容："<64 位十六进制>  文件名"
        public static string ParseShaFile(string text)
        {
            var first = (text ?? "").Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (first.Length == 0 || first[0].Length != 64) throw new InvalidDataException("校验文件格式不正确");
            return first[0].ToLowerInvariant();
        }

        public static string Sha256OfFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        public static void Restart(string exe)
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = AppDir });
        }

        // 启动时清理上次更新留下的 .old
        public static void CleanupOld() { CleanupOld(AppDir); }

        public static void CleanupOld(string appDir)
        {
            try { foreach (var f in Directory.GetFiles(appDir, "*.old")) try { File.Delete(f); } catch { } } catch { }
        }

        // ---------------------------------------------------------------- HTTP
        static void EnableTls12()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        }

        static HttpWebRequest NewRequest(string url, int timeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "BG3Trainer-Updater/" + Current;
            req.Accept = url.Contains("api.github.com") ? "application/vnd.github+json" : "*/*";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            return req;
        }

        static string HttpGetString(string url, int timeoutMs)
        {
            using (var resp = (HttpWebResponse)NewRequest(url, timeoutMs).GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        static void HttpDownload(string url, string file, Action<int> progress)
        {
            using (var resp = (HttpWebResponse)NewRequest(url, 30000).GetResponse())
            using (var src = resp.GetResponseStream())
            using (var dst = File.Create(file))
            {
                long total = resp.ContentLength, done = 0;
                var buf = new byte[81920];
                int n, last = -1;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n);
                    done += n;
                    if (total > 0 && progress != null)
                    {
                        int pct = (int)(done * 100 / total);
                        if (pct != last) { last = pct; progress(pct); }
                    }
                }
            }
        }
    }
}
