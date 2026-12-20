using System;
using System.IO;
using System.Linq;
using System.Text;
using BG3Trainer.Core;
using NUnit.Framework;

namespace BG3Trainer.Tests
{
    [TestFixture]
    public class ItemStoreTests
    {
        const string U1 = "e6490cc8-7f81-4aac-95e8-a58ce5e88a31";
        const string U2 = "01985597-fceb-47d1-93ae-9cc9928ed9e7";
        const string U3 = "9047c28f-7eee-4268-94e0-9144a4864175";

        TempDir tmp;
        [SetUp] public void SetUp() { tmp = new TempDir(); }
        [TearDown] public void TearDown() { tmp.Dispose(); }

        string Write(string name, string content, Encoding enc)
        {
            string p = tmp.File(name);
            File.WriteAllText(p, content, enc);
            return p;
        }

        // ------------------------------------------------------------ 读取

        [Test]
        public void Load_Utf16WithBom_LikeTheOriginalTable()
        {
            string p = Write("t.txt", U1 + "=▷云巨人力量灵药\r\n\r\n" + U2 + "=▷收缩油\r\n标题行\r\n", new UnicodeEncoding(false, true));
            var st = ItemStore.Load(p);
            Assert.That(st.Count, Is.EqualTo(2));
            Assert.That(st.Find(U1).Name, Is.EqualTo("▷云巨人力量灵药"));
            Assert.That(st.Find(U2).Name, Is.EqualTo("▷收缩油"));
        }

        [TestCase("utf8")]
        [TestCase("utf8bom")]
        [TestCase("utf16-nobom")]
        public void Load_DetectsEncoding(string kind)
        {
            Encoding enc = kind == "utf8" ? new UTF8Encoding(false) : kind == "utf8bom" ? new UTF8Encoding(true) : (Encoding)new UnicodeEncoding(false, false);
            var st = ItemStore.Load(Write("t.txt", U1 + "=云巨人力量灵药\n", enc));
            Assert.That(st.Find(U1).Name, Is.EqualTo("云巨人力量灵药"));
        }

        [Test]
        public void Load_AcceptsNameEqualsUuid_AndNormalizesCase()
        {
            var st = ItemStore.Load(Write("t.txt", "云巨人力量灵药 = " + U1.ToUpperInvariant() + "\n", new UTF8Encoding(false)));
            Assert.That(st.All.Single().Uuid, Is.EqualTo(U1));
            Assert.That(st.All.Single().Name, Is.EqualTo("云巨人力量灵药"));
        }

        [Test]
        public void Load_UuidIsPrimaryKey_FirstWins()
        {
            var st = ItemStore.Load(Write("t.txt", U1 + "=甲\n" + U1.ToUpperInvariant() + "=乙\n", new UTF8Encoding(false)));
            Assert.That(st.Count, Is.EqualTo(1));
            Assert.That(st.Find(U1).Name, Is.EqualTo("甲"));
        }

        [Test]
        public void Load_EmptyName_GetsPlaceholder_AndGarbageIsSkipped()
        {
            var st = ItemStore.Load(Write("t.txt", U1 + "=\nnot-a-uuid=名字\n# 注释\n=\n", new UTF8Encoding(false)));
            Assert.That(st.Count, Is.EqualTo(1));
            Assert.That(st.Find(U1).Name, Is.EqualTo("(无名称)"));
        }

        [TestCase(U1 + "=名称", U1, "名称")]
        [TestCase("  名称 = " + U1 + "  ", U1, "名称")]
        [TestCase("E6490CC8-7F81-4AAC-95E8-A58CE5E88A31=名=字", U1, "名=字")]
        public void TryParseLine_Valid(string line, string uuid, string name)
        {
            string u, n;
            Assert.That(ItemStore.TryParseLine(line, out u, out n), Is.True);
            Assert.That(u, Is.EqualTo(uuid));
            Assert.That(n, Is.EqualTo(name));
        }

        [TestCase("")]
        [TestCase("没有等号")]
        [TestCase("abc=def")]
        [TestCase(null)]
        public void TryParseLine_Invalid(string line)
        {
            string u, n;
            Assert.That(ItemStore.TryParseLine(line, out u, out n), Is.False);
        }

        [Test]
        public void ExtractUuid_FindsUuidInsideText()
        {
            Assert.That(ItemStore.ExtractUuid("物品：" + U1.ToUpperInvariant() + "（复制的）"), Is.EqualTo(U1));
            Assert.That(ItemStore.ExtractUuid("没有 uuid"), Is.Null);
            Assert.That(ItemStore.ExtractUuid(null), Is.Null);
        }

        // ------------------------------------------------------------ 搜索

        [Test]
        public void Search_AllTermsMustMatch_CaseInsensitive()
        {
            var st = ItemStore.Load(Write("t.txt", U1 + "=▷云巨人力量灵药\n" + U2 + "=山丘巨人力量灵药\n" + U3 + "=云巨人指甲盐\n", new UTF8Encoding(false)));
            Assert.That(ItemStore.Search(st.All, "巨人 力量").Count, Is.EqualTo(2));
            Assert.That(ItemStore.Search(st.All, "云巨人 力量").Count, Is.EqualTo(1));
            Assert.That(ItemStore.Search(st.All, "E6490CC8").Count, Is.EqualTo(1), "UUID 也能搜，不分大小写");
            Assert.That(ItemStore.Search(st.All, "   ").Count, Is.EqualTo(3), "空关键词返回全部");
            Assert.That(ItemStore.Search(st.All, "不存在").Count, Is.EqualTo(0));
        }

        // ------------------------------------------------------------ 追加写回

        [Test]
        public void Add_AppendsWithoutChangingExistingBytes_KeepsUtf16AndCrlf()
        {
            string p = Write("t.txt", U1 + "=云巨人力量灵药\r\n", new UnicodeEncoding(false, true));
            var before = File.ReadAllBytes(p);
            var st = ItemStore.Load(p);

            var it = st.Add(U2, "新物品 +1");

            var after = File.ReadAllBytes(p);
            Assert.That(after.Take(before.Length).ToArray(), Is.EqualTo(before), "原有内容必须一字不改");
            Assert.That(Encoding.Unicode.GetString(after, before.Length, after.Length - before.Length), Is.EqualTo(U2 + "=新物品 +1\r\n"));
            Assert.That(CountBom(after), Is.EqualTo(1), "只能有一个 BOM");
            Assert.That(it.Uuid, Is.EqualTo(U2));
            Assert.That(ItemStore.Load(p).Count, Is.EqualTo(2), "重新读取能读到新物品");
        }

        [Test]
        public void Add_KeepsLfNewlines()
        {
            string p = Write("t.txt", U1 + "=甲\n", new UTF8Encoding(false));
            ItemStore.Load(p).Add(U2, "乙");
            Assert.That(File.ReadAllText(p), Is.EqualTo(U1 + "=甲\n" + U2 + "=乙\n"));
        }

        [Test]
        public void Add_FileWithoutTrailingNewline_GetsSeparatedLine()
        {
            string p = Write("t.txt", U1 + "=甲", new UTF8Encoding(false));
            ItemStore.Load(p).Add(U2, "乙");
            var st = ItemStore.Load(p);
            Assert.That(st.Find(U1).Name, Is.EqualTo("甲"), "不能和上一行粘在一起");
            Assert.That(st.Find(U2).Name, Is.EqualTo("乙"));
        }

        [Test]
        public void Add_CreatesBackupOnce()
        {
            string p = Write("t.txt", U1 + "=甲\n", new UTF8Encoding(false));
            var original = File.ReadAllBytes(p);
            var st = ItemStore.Load(p);
            st.Add(U2, "乙");
            st.Add(U3, "丙");
            Assert.That(File.ReadAllBytes(p + ".bak"), Is.EqualTo(original), "备份是第一次修改前的原文件");
        }

        [Test]
        public void Add_RejectsDuplicateUuid_CaseInsensitive()
        {
            string p = Write("t.txt", U1 + "=甲\n", new UTF8Encoding(false));
            var st = ItemStore.Load(p);
            var before = File.ReadAllText(p);

            var ex = Assert.Throws<InvalidOperationException>(() => st.Add(U1.ToUpperInvariant(), "重复"));
            Assert.That(ex.Message, Does.Contain("甲"), "提示里要说出已有物品的名字");
            Assert.That(File.ReadAllText(p), Is.EqualTo(before), "拒绝时不能写文件");
        }

        [TestCase("not-a-uuid", "名字")]
        [TestCase(U2, "")]
        [TestCase(U2, "   ")]
        public void Add_RejectsInvalidInput(string uuid, string name)
        {
            string p = Write("t.txt", U1 + "=甲\n", new UTF8Encoding(false));
            var st = ItemStore.Load(p);
            Assert.Throws<ArgumentException>(() => st.Add(uuid, name));
            Assert.That(st.Count, Is.EqualTo(1));
        }

        [Test]
        public void Add_NewlinesInName_AreFlattened()
        {
            string p = Write("t.txt", U1 + "=甲\n", new UTF8Encoding(false));
            ItemStore.Load(p).Add(U2, "第一行\r\n第二行");
            var st = ItemStore.Load(p);
            Assert.That(st.Count, Is.EqualTo(2), "名称里的换行不能拆出新行");
            Assert.That(st.Find(U2).Name, Is.EqualTo("第一行  第二行"));
        }

        static int CountBom(byte[] b)
        {
            int n = 0;
            for (int i = 0; i + 1 < b.Length; i += 2) if (b[i] == 0xFF && b[i + 1] == 0xFE) n++;
            return n;
        }
    }

    [TestFixture]
    public class FavoriteSetTests
    {
        const string U1 = "e6490cc8-7f81-4aac-95e8-a58ce5e88a31";
        const string U2 = "01985597-fceb-47d1-93ae-9cc9928ed9e7";

        TempDir tmp;
        [SetUp] public void SetUp() { tmp = new TempDir(); }
        [TearDown] public void TearDown() { tmp.Dispose(); }

        [Test]
        public void SaveAndLoad_RoundTrip()
        {
            string p = Path.Combine(tmp.Path, "sub", "favorites.txt");   // 目录不存在时自动创建
            var a = new FavoriteSet(p);
            a.Set(U1, true);
            a.Set(U2.ToUpperInvariant(), true);
            a.Save();

            var b = new FavoriteSet(p);
            b.Load();
            Assert.That(b.Count, Is.EqualTo(2));
            Assert.That(b.Has(U1.ToUpperInvariant()), Is.True, "不分大小写");
            Assert.That(b.Has(U2), Is.True);
        }

        [Test]
        public void Unset_Removes()
        {
            var f = new FavoriteSet(tmp.File("f.txt"));
            f.Set(U1, true);
            f.Set(U1, false);
            Assert.That(f.Has(U1), Is.False);
            Assert.That(f.Count, Is.EqualTo(0));
        }

        [Test]
        public void Load_IgnoresInvalidLines_AndMissingFile()
        {
            string p = tmp.File("f.txt");
            var f = new FavoriteSet(p);
            f.Load();                                     // 文件不存在：不报错
            Assert.That(f.Count, Is.EqualTo(0));

            File.WriteAllLines(p, new[] { U1, "垃圾", "", "  " + U2 + "  " });
            f.Load();
            Assert.That(f.Count, Is.EqualTo(2));
        }

        [Test]
        public void Set_IgnoresInvalidUuid()
        {
            var f = new FavoriteSet(tmp.File("f.txt"));
            f.Set("abc", true);
            Assert.That(f.Count, Is.EqualTo(0));
        }
    }
}
