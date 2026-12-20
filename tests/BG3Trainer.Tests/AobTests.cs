using BG3Trainer.Core;
using NUnit.Framework;

namespace BG3Trainer.Tests
{
    [TestFixture]
    public class AobTests
    {
        [Test]
        public void Parse_WildcardsBecomeMinusOne()
        {
            Assert.That(Aob.Parse("3B ?? 2C ?"), Is.EqualTo(new[] { 0x3B, -1, 0x2C, -1 }));
        }

        [Test]
        public void FindAll_FindsEveryMatch()
        {
            var data = new byte[] { 0x00, 0x3B, 0x50, 0x2C, 0x00, 0x3B, 0x51, 0x2C, 0x3B };
            Assert.That(Aob.FindAll(data, "3B ?? 2C"), Is.EqualTo(new[] { 1, 5 }));
        }

        [Test]
        public void FindAll_RespectsMax_AndEnd()
        {
            var data = new byte[] { 0xAA, 0xAA, 0xAA, 0xAA };
            Assert.That(Aob.FindAll(data, "AA AA", 2).Count, Is.EqualTo(2));
            Assert.That(Aob.FindAll(new byte[] { 0x3B, 0x50 }, "3B ?? 2C").Count, Is.EqualTo(0), "不能越过数组末尾");
        }

        [Test]
        public void Match_ChecksBounds()
        {
            var data = new byte[] { 0x49, 0x8B, 0x45, 0x08 };
            Assert.That(Aob.Match(data, 0, "49 8B 45 08"), Is.True);
            Assert.That(Aob.Match(data, 1, "49 8B 45 08"), Is.False);
            Assert.That(Aob.Match(data, -1, "49"), Is.False);
        }

        [Test]
        public void RealConsolePattern_MatchesOnlyTheRightSite()
        {
            // 真实 bg3.exe 里有两处相似代码，只有前面是 mov rax,[r13+08] 的才是控制台
            var fg = new Fakes.FakeGame();
            var img = fg.Mem.DumpModule();
            var hits = Aob.FindAll(img, "3B ?? 2C 73 ?? 48 8B ?? ?? 48 8B");
            Assert.That(hits.Count, Is.EqualTo(1));
            Assert.That(Aob.Match(img, hits[0] - 4, "49 8B 45 08"), Is.True);
        }
    }
}
