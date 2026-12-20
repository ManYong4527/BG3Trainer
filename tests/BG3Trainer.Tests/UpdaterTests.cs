using System;
using System.IO;
using System.IO.Compression;
using NUnit.Framework;

namespace BG3Trainer.Tests
{
    [TestFixture]
    public class UpdaterTests
    {
        const string Dl = "https://github.com/ManYong4527/BG3Trainer/releases/download/";

        static string ReleaseJson(string tag, string assetsJson)
        {
            return "{\"tag_name\":\"" + tag + "\",\"html_url\":\"https://github.com/ManYong4527/BG3Trainer/releases/tag/" + tag + "\"," +
                   "\"body\":\"- 修复\\n- 新功能\",\"assets\":[" + assetsJson + "]}";
        }

        static string Asset(string name, string url)
        {
            return "{\"name\":\"" + name + "\",\"browser_download_url\":\"" + url + "\"}";
        }

        static string StandardAssets(string tag)
        {
            return Asset("BG3Trainer-" + tag + ".zip", Dl + tag + "/BG3Trainer-" + tag + ".zip") + "," +
                   Asset("BG3Trainer-" + tag + ".zip.sha256", Dl + tag + "/BG3Trainer-" + tag + ".zip.sha256");
        }

        // ------------------------------------------------------------ 解析 Release

        [Test]
        public void Parse_ReadsTagNotesAndAssets()
        {
            var u = Updater.Parse(ReleaseJson("v1.3.1", StandardAssets("v1.3.1")));
            Assert.That(u.Version, Is.EqualTo(new Version(1, 3, 1)));
            Assert.That(u.Tag, Is.EqualTo("v1.3.1"));
            Assert.That(u.ZipName, Is.EqualTo("BG3Trainer-v1.3.1.zip"));
            Assert.That(u.ZipUrl, Is.EqualTo(Dl + "v1.3.1/BG3Trainer-v1.3.1.zip"));
            Assert.That(u.ShaUrl, Is.Not.Null);
            Assert.That(u.Notes, Does.Contain("新功能"));
        }

        [Test]
        public void Parse_IgnoresDownloadsFromOtherSites()
        {
            var u = Updater.Parse(ReleaseJson("v9.0.0", Asset("x.zip", "https://evil.example.com/x.zip")));
            Assert.That(u.ZipUrl, Is.Null);
            Assert.That(Updater.IsNewer(u, new Version(1, 0, 0)), Is.False, "没有可信的下载地址就不提示更新");
        }

        [Test]
        public void Parse_ReleaseWithoutAssets_IsNotOffered()
        {
            var u = Updater.Parse(ReleaseJson("v2.0.0", ""));
            Assert.That(Updater.IsNewer(u, new Version(1, 0, 0)), Is.False);
        }

        [TestCase("v1.3.1", 1, 3, 1)]
        [TestCase("1.3.1", 1, 3, 1)]
        [TestCase("V2.0", 2, 0, 0)]
        [TestCase("v1.4.0-beta.1", 1, 4, 0)]
        public void ParseVersion_Valid(string tag, int a, int b, int c)
        {
            Assert.That(Updater.ParseVersion(tag), Is.EqualTo(new Version(a, b, c)));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("latest")]
        public void ParseVersion_Invalid(string tag)
        {
            Assert.That(Updater.ParseVersion(tag), Is.Null);
        }

        [TestCase("v1.3.1", "1.3.0", true)]
        [TestCase("v1.3.0", "1.3.0", false)]
        [TestCase("v1.2.9", "1.3.0", false)]
        [TestCase("v1.10.0", "1.9.0", true)]
        public void IsNewer_ComparesVersionsNumerically(string tag, string current, bool expected)
        {
            var u = Updater.Parse(ReleaseJson(tag, StandardAssets(tag)));
            Assert.That(Updater.IsNewer(u, new Version(current)), Is.EqualTo(expected));
        }

        [Test]
        public void ParseShaFile_AcceptsSha256sumFormat()
        {
            string h = new string('a', 64);
            Assert.That(Updater.ParseShaFile(h.ToUpperInvariant() + "  BG3Trainer-v1.3.1.zip\r\n"), Is.EqualTo(h));
            Assert.Throws<InvalidDataException>(() => Updater.ParseShaFile("abc  file.zip"));
            Assert.Throws<InvalidDataException>(() => Updater.ParseShaFile(""));
        }

        // ------------------------------------------------------------ 安装

        TempDir tmp;
        string appDir;
        [SetUp] public void SetUp() { tmp = new TempDir(); appDir = Path.Combine(tmp.Path, "app"); Directory.CreateDirectory(appDir); }
        [TearDown] public void TearDown() { tmp.Dispose(); }

        const string UA = "aaaaaaaa-0000-0000-0000-000000000001";
        const string UB = "bbbbbbbb-0000-0000-0000-000000000002";
        const string UMine = "cccccccc-0000-0000-0000-000000000003";

        string MakeZip(bool includeExe, string itemsContent = null)
        {
            string src = Path.Combine(tmp.Path, "pkg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(src);
            if (includeExe) File.WriteAllText(Path.Combine(src, "BG3Trainer.exe"), "NEW EXE");
            if (itemsContent != null) File.WriteAllText(Path.Combine(src, "items.txt"), itemsContent, new System.Text.UTF8Encoding(true));
            File.WriteAllText(Path.Combine(src, "BG3Trainer.exe.config"), "<configuration><!--new--></configuration>");
            string zip = Path.Combine(tmp.Path, Guid.NewGuid().ToString("N") + ".zip");
            ZipFile.CreateFromDirectory(src, zip);
            return zip;
        }

        void InstallOldVersion()
        {
            File.WriteAllText(Path.Combine(appDir, "BG3Trainer.exe"), "OLD EXE");
            File.WriteAllText(Path.Combine(appDir, "BG3Trainer.exe.config"), "<configuration><!--old--></configuration>");
        }

        string Read(string name) { return File.ReadAllText(Path.Combine(appDir, name)); }

        [Test]
        public void InstallFromZip_ReplacesFiles_AndKeepsOldOnesAsDotOld()
        {
            InstallOldVersion();
            string zip = MakeZip(true);

            Updater.InstallFromZip(zip, Updater.Sha256OfFile(zip), appDir);

            Assert.That(Read("BG3Trainer.exe"), Is.EqualTo("NEW EXE"));
            Assert.That(Read("BG3Trainer.exe.config"), Does.Contain("new"));
            Assert.That(Read("BG3Trainer.exe.old"), Is.EqualTo("OLD EXE"), "运行中的旧 exe 改名保留，下次启动再删");
        }

        [Test]
        public void InstallFromZip_WrongChecksum_ChangesNothing()
        {
            InstallOldVersion();
            string zip = MakeZip(true);

            Assert.Throws<InvalidDataException>(() => Updater.InstallFromZip(zip, new string('0', 64), appDir));

            Assert.That(Read("BG3Trainer.exe"), Is.EqualTo("OLD EXE"));
            Assert.That(Read("BG3Trainer.exe.config"), Does.Contain("old"));
            Assert.That(File.Exists(Path.Combine(appDir, "BG3Trainer.exe.old")), Is.False);
        }

        [Test]
        public void InstallFromZip_PackageWithoutExe_ChangesNothing()
        {
            InstallOldVersion();
            string zip = MakeZip(false);

            Assert.Throws<InvalidDataException>(() => Updater.InstallFromZip(zip, null, appDir));

            Assert.That(Read("BG3Trainer.exe"), Is.EqualTo("OLD EXE"));
            Assert.That(Read("BG3Trainer.exe.config"), Does.Contain("old"));
        }

        [Test]
        public void InstallFromZip_Twice_OverwritesPreviousDotOld()
        {
            InstallOldVersion();
            Updater.InstallFromZip(MakeZip(true), null, appDir);
            Assert.DoesNotThrow(() => Updater.InstallFromZip(MakeZip(true), null, appDir), "上次留下的 .old 不能挡住下一次更新");
        }

        [Test]
        public void InstallFromZip_FreshInstall_CopiesBundledItemTable()
        {
            InstallOldVersion();
            Updater.InstallFromZip(MakeZip(true, UA + "=甲\r\n"), null, appDir);

            var st = BG3Trainer.Core.ItemStore.Load(Path.Combine(appDir, "items.txt"));
            Assert.That(st.Count, Is.EqualTo(1));
        }

        [Test]
        public void InstallFromZip_ExistingItemTable_IsMerged_UserItemsKept()
        {
            InstallOldVersion();
            string mine = Path.Combine(appDir, "items.txt");
            File.WriteAllText(mine, UA + "=甲（我改过的名字）\r\n" + UMine + "=我自己加的\r\n", new System.Text.UTF8Encoding(true));

            Updater.InstallFromZip(MakeZip(true, UA + "=甲\r\n" + UB + "=新版本的新物品\r\n"), null, appDir);

            var st = BG3Trainer.Core.ItemStore.Load(mine);
            Assert.That(st.Count, Is.EqualTo(3), "不能有重复，也不能丢东西");
            Assert.That(st.Find(UMine).Name, Is.EqualTo("我自己加的"), "用户自己加的物品必须保留");
            Assert.That(st.Find(UA).Name, Is.EqualTo("甲（我改过的名字）"), "已有物品不被覆盖");
            Assert.That(st.Find(UB).Name, Is.EqualTo("新版本的新物品"), "新物品要合并进来");
            Assert.That(File.Exists(mine + ".old"), Is.False, "物品表不走改名替换");
            Assert.That(Read("BG3Trainer.exe"), Is.EqualTo("NEW EXE"), "程序本身照常更新");
        }

        [Test]
        public void MergeItemTable_ReturnsAddedCount_AndIsIdempotent()
        {
            string mine = Path.Combine(appDir, "items.txt"), incoming = Path.Combine(tmp.Path, "new.txt");
            File.WriteAllText(mine, UA + "=甲\r\n");
            File.WriteAllText(incoming, UA + "=甲\r\n" + UB + "=乙\r\n");

            Assert.That(Updater.MergeItemTable(mine, incoming), Is.EqualTo(1));
            Assert.That(Updater.MergeItemTable(mine, incoming), Is.EqualTo(0), "再合并一次不应重复添加");
        }

        [Test]
        public void CleanupOld_DeletesOnlyDotOldFiles()
        {
            InstallOldVersion();
            File.WriteAllText(Path.Combine(appDir, "BG3Trainer.exe.old"), "x");
            File.WriteAllText(Path.Combine(appDir, "notes.txt"), "keep");

            Updater.CleanupOld(appDir);

            Assert.That(File.Exists(Path.Combine(appDir, "BG3Trainer.exe.old")), Is.False);
            Assert.That(File.Exists(Path.Combine(appDir, "BG3Trainer.exe")), Is.True);
            Assert.That(File.Exists(Path.Combine(appDir, "notes.txt")), Is.True);
        }
    }
}
