using System.IO;
using System.Linq;
using BG3Trainer.Core;
using NUnit.Framework;

namespace BG3Trainer.Tests
{
    [TestFixture]
    public class ItemFileLocatorTests
    {
        TempDir tmp;
        string exeDir, downloads;

        [SetUp]
        public void SetUp()
        {
            tmp = new TempDir();
            exeDir = Path.Combine(tmp.Path, "app"); Directory.CreateDirectory(exeDir);
            downloads = Path.Combine(tmp.Path, "Downloads"); Directory.CreateDirectory(downloads);
        }
        [TearDown] public void TearDown() { tmp.Dispose(); }

        string Touch(string dir, string name) { string p = Path.Combine(dir, name); File.WriteAllText(p, ""); return p; }

        [Test]
        public void UserChosenFile_WinsOverEverything()
        {
            string chosen = Touch(tmp.Path, "我的物品表.txt");
            Touch(exeDir, "items.txt");
            Touch(downloads, "物品uuid对照表.txt");
            Assert.That(ItemFileLocator.Find(chosen, exeDir, new[] { downloads }), Is.EqualTo(chosen));
        }

        [Test]
        public void BundledTable_IsUsed_WhenNothingChosen()
        {
            string def = Touch(exeDir, "items.txt");
            Touch(downloads, "物品uuid对照表.txt");
            Assert.That(ItemFileLocator.Find(null, exeDir, new[] { downloads }), Is.EqualTo(def));
        }

        [Test]
        public void ChosenFileDeleted_FallsBackToBundled()
        {
            string def = Touch(exeDir, "items.txt");
            Assert.That(ItemFileLocator.Find(Path.Combine(tmp.Path, "已删除.txt"), exeDir, new string[0]), Is.EqualTo(def));
        }

        [Test]
        public void WithoutBundledTable_SearchesFoldersForUuidFiles()
        {
            Touch(downloads, "其他.txt");
            string found = Touch(downloads, "博德之门3所有物品UUID和中文名对照表.txt");
            Assert.That(ItemFileLocator.Find(null, exeDir, new[] { exeDir, downloads }), Is.EqualTo(found));
        }

        [Test]
        public void NothingFound_ReturnsNull_AndMissingFoldersAreIgnored()
        {
            Assert.That(ItemFileLocator.Find(null, exeDir, new[] { Path.Combine(tmp.Path, "不存在"), downloads }), Is.Null);
        }
    }

    // 随程序发布的默认物品表（data/items.txt）的数据检查
    [TestFixture]
    public class DefaultItemTableTests
    {
        static string BundledPath { get { return Path.Combine(TestContext.CurrentContext.TestDirectory, "items.txt"); } }

        [Test]
        public void LoadsAllItems_WithUniqueUuids()
        {
            var st = ItemStore.Load(BundledPath);
            Assert.That(st.Count, Is.GreaterThanOrEqualTo(5000));
            Assert.That(st.All.Select(x => x.Uuid).Distinct().Count(), Is.EqualTo(st.Count), "UUID 必须唯一");
            Assert.That(st.All.All(x => x.Name.Length > 0), Is.True);
        }

        [Test]
        public void ContainsKnownItem()
        {
            var it = ItemStore.Load(BundledPath).Find("e6490cc8-7f81-4aac-95e8-a58ce5e88a31");
            Assert.That(it, Is.Not.Null);
            Assert.That(it.Name, Does.Contain("云巨人力量灵药"));
        }

        [Test]
        public void IsUtf8WithBom_SoNotepadShowsChinese()
        {
            var head = new byte[3];
            using (var f = File.OpenRead(BundledPath)) f.Read(head, 0, 3);
            Assert.That(head, Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }));
        }
    }
}
