using System;
using System.Collections.Generic;
using System.IO;
using BG3Trainer.Core;
using BG3Trainer.Tests.Fakes;
using NUnit.Framework;

namespace BG3Trainer.Tests
{
    [TestFixture]
    public class GameTests
    {
        static readonly string[] Commands = { "GetHostCharacter", "TemplateAddTo", "AddPassive", "GetPosition" };

        FakeGame fg;
        Game game;
        string tempDir;

        [SetUp]
        public void SetUp()
        {
            fg = new FakeGame();
            game = new Game(fg.Mem, 1234, () => true);
            tempDir = Path.Combine(Path.GetTempPath(), "bg3t-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }

        // ------------------------------------------------------------ 定位命令表

        [Test]
        public void Init_FindsGlobalPointer_WithoutTouchingGameCode()
        {
            game.Init();

            Assert.That(game.GlobalPointerAddress, Is.EqualTo(FakeGame.Base + FakeGame.GlobalRva));
            Assert.That(game.Mode, Does.Contain("静态"));
            Assert.That(fg.SiteBytes(), Is.EqualTo(FakeGame.Original8), "静态模式不应修改游戏代码");
        }

        [Test]
        public void Init_RemovesLeftoverCeHook()
        {
            fg.InstallCeHook();
            Assert.That(fg.SiteBytes()[0], Is.EqualTo(0xE9), "前置条件：注入点已被 CE 改成 jmp");

            game.Init();

            Assert.That(fg.SiteBytes(), Is.EqualTo(FakeGame.Original8), "应从 CE 钩子里取回原始字节并写回");
            Assert.That(game.GlobalPointerAddress, Is.EqualTo(FakeGame.Base + FakeGame.GlobalRva));
        }

        [Test]
        public void Init_UnknownHook_RestoresFromDiskExe()
        {
            fg.InstallUnknownHook();
            fg.WritePristineExe(tempDir);

            game.Init();

            Assert.That(fg.SiteBytes(), Is.EqualTo(FakeGame.Original8), "应按磁盘 exe 的原始字节还原");
            Assert.That(game.GlobalPointerAddress, Is.EqualTo(FakeGame.Base + FakeGame.GlobalRva));
        }

        [Test]
        public void Init_UnknownHook_AndNoDiskExe_Throws()
        {
            fg.InstallUnknownHook();
            fg.Mem.ModulePath = Path.Combine(tempDir, "missing.exe");

            Assert.Catch(() => game.Init());
        }

        [Test]
        public void Init_WithoutGlobalLoad_UsesTemporaryHook_AndRestoresOnDispose()
        {
            var noGlobal = new FakeGame(withGlobalLoad: false);
            var g = new Game(noGlobal.Mem, 1, () => true);

            g.Init();

            Assert.That(g.Mode, Does.Contain("钩子"));
            Assert.That(g.GlobalPointerAddress, Is.EqualTo(0L));
            var patched = noGlobal.SiteBytes();
            Assert.That(patched[0], Is.EqualTo(0xE9), "应在注入点写入 jmp");

            // 模拟游戏执行到被挂钩的代码：钩子把 rax（命令表）写进 slot
            long stub = noGlobal.SiteAddr + 5 + BitConverter.ToInt32(patched, 1);
            long slot = noGlobal.Mem.ReadPtr(stub + 3);          // push rcx(1) + 48 B9 → imm64
            noGlobal.LoadSave(Commands);
            noGlobal.Mem.WriteLong(slot, noGlobal.CommandList);
            Assert.That(g.CommandCount(), Is.EqualTo(Commands.Length));

            g.Dispose();
            Assert.That(noGlobal.SiteBytes(), Is.EqualTo(FakeGame.Original8), "退出时应还原游戏代码");
            Assert.That(noGlobal.Mem.Disposed, Is.True);
        }

        // ------------------------------------------------------------ 注册命令

        [Test]
        public void CommandCount_IsZeroBeforeSaveIsLoaded()
        {
            game.Init();
            Assert.That(game.CommandCount(), Is.EqualTo(0));
            Assert.That(game.Register(), Is.False);
        }

        [Test]
        public void Register_ReadsCommandTable()
        {
            game.Init();
            fg.LoadSave(Commands);

            Assert.That(game.CommandCount(), Is.EqualTo(Commands.Length));
            Assert.That(game.Register(), Is.True);
            Assert.That(game.Registered, Is.True);
            Assert.That(game.CommandsRegistered, Is.EqualTo(Commands.Length));
            Assert.That(game.RegisteredAtCount, Is.EqualTo(Commands.Length));
        }

        [Test]
        public void Register_WithoutSpawnCommand_FailsAndLeavesNothingRegistered()
        {
            game.Init();
            fg.LoadSave("GetHostCharacter", "AddPassive");

            Assert.That(game.Register(), Is.False);
            Assert.That(game.Registered, Is.False, "缺少 TemplateAddTo 时不能显示为已注册");
            Assert.That(game.RegisteredAtCount, Is.EqualTo(0));
        }

        [Test]
        public void ResetRegistration_ClearsCommands()
        {
            game.Init();
            fg.LoadSave(Commands);
            game.Register();

            game.ResetRegistration();

            Assert.That(game.Registered, Is.False);
            Assert.That(game.RegisteredAtCount, Is.EqualTo(0));
        }

        [Test]
        public void CommandCount_DropsToZero_WhenSaveIsUnloaded()
        {
            game.Init();
            fg.LoadSave(Commands);
            fg.UnloadSave();
            Assert.That(game.CommandCount(), Is.EqualTo(0));
        }

        // ------------------------------------------------------------ 生成物品（远程调用）

        class Captured { public string Uuid, Holder; public long Count, Notify, Self; }

        // 解析 Game 写入的调用代码：sub rsp / mov rdx,args / mov rax,slotFn / mov rcx,slotSelf …
        Captured HookRemoteCalls(int templateResult)
        {
            var cap = new Captured();
            var m = fg.Mem;
            m.OnRemoteCall = entry =>
            {
                var code = m.Read(entry, 4);
                Assert.That(code, Is.EqualTo(new byte[] { 0x48, 0x83, 0xEC, 0x38 }), "调用代码应以 sub rsp,38 开头");
                long args = m.ReadPtr(entry + 6), slotFn = m.ReadPtr(entry + 16), slotSelf = m.ReadPtr(entry + 26);
                long fn = m.ReadPtr(slotFn), self = m.ReadPtr(slotSelf);
                if (fn == fg.Fn["GetHostCharacter"])
                {
                    Assert.That(self, Is.EqualTo(fg.Self["GetHostCharacter"]));
                    m.WriteLong(args + 0x08, m.Str("S_Player_Tav_1234"));
                    return 1;
                }
                if (fn == fg.Fn["TemplateAddTo"])
                {
                    cap.Uuid = m.ReadCString(m.ReadPtr(args + 0x08));
                    cap.Holder = m.ReadCString(m.ReadPtr(args + 0x18));
                    cap.Count = m.ReadPtr(args + 0x28);
                    cap.Notify = m.ReadPtr(args + 0x38);
                    cap.Self = self;
                    return templateResult;
                }
                Assert.Fail("调用了未预期的函数 " + fn.ToString("X"));
                return 0;
            };
            return cap;
        }

        [Test]
        public void TemplateAddToPlayer_PassesUuidPlayerCountAndNotification()
        {
            game.Init();
            fg.LoadSave(Commands);
            game.Register();
            var cap = HookRemoteCalls(1);

            bool ok = game.TemplateAddToPlayer("e6490cc8-7f81-4aac-95e8-a58ce5e88a31", 40);

            Assert.That(ok, Is.True);
            Assert.That(cap.Uuid, Is.EqualTo("e6490cc8-7f81-4aac-95e8-a58ce5e88a31"));
            Assert.That(cap.Holder, Is.EqualTo("S_Player_Tav_1234"), "物品应加给当前角色");
            Assert.That(cap.Count, Is.EqualTo(40));
            Assert.That(cap.Notify, Is.EqualTo(1), "应显示获得提示");
            Assert.That(cap.Self, Is.EqualTo(fg.Self["TemplateAddTo"]));
            Assert.That(fg.Mem.RemoteCalls.Count, Is.EqualTo(2), "先取角色，再加物品");
        }

        [Test]
        public void TemplateAddToPlayer_ReturnsFalse_WhenGameRejects()
        {
            game.Init();
            fg.LoadSave(Commands);
            game.Register();
            HookRemoteCalls(0);

            Assert.That(game.TemplateAddToPlayer("00000000-0000-0000-0000-000000000000", 1), Is.False);
        }

        [Test]
        public void TemplateAddToPlayer_BeforeRegistering_Throws()
        {
            game.Init();
            fg.LoadSave(Commands);

            var ex = Assert.Catch(() => game.TemplateAddToPlayer("e6490cc8-7f81-4aac-95e8-a58ce5e88a31", 1));
            Assert.That(ex.Message, Does.Contain("未注册"));
            Assert.That(fg.Mem.RemoteCalls.Count, Is.EqualTo(0), "没注册时不应调用游戏");
        }

        [Test]
        public void TemplateAddToPlayer_NoCharacter_Throws()
        {
            game.Init();
            fg.LoadSave(Commands);
            game.Register();
            fg.Mem.OnRemoteCall = entry => 1;      // GetHostCharacter 没有写回角色

            Assert.Catch(() => game.TemplateAddToPlayer("e6490cc8-7f81-4aac-95e8-a58ce5e88a31", 1));
        }
    }
}

namespace BG3Trainer.Tests
{
    [TestFixture]
    public class ProcessMemoryTests
    {
        [Test]
        public void ReadCString_StringEndingRightAtPageBoundary_IsNotTruncated()
        {
            var m = new Fakes.FakeMemory(0x140000000, new byte[0x1000]);
            m.Map(0x200000000, new byte[0x1000]);                  // 只有一页可读，后面是不可读区域
            var s = System.Text.Encoding.UTF8.GetBytes("S_Player_Tav_1234\0");
            long at = 0x200000000 + 0x1000 - s.Length;            // 紧贴页末尾
            m.Write(at, s);
            Assert.That(BG3Trainer.Core.ProcessMemoryExtensions.ReadCString(m, at), Is.EqualTo("S_Player_Tav_1234"));
        }

        [Test]
        public void ReadCString_SpanningTwoPages()
        {
            var m = new Fakes.FakeMemory(0x140000000, new byte[0x1000]);
            m.Map(0x200000000, new byte[0x2000]);
            var s = System.Text.Encoding.UTF8.GetBytes("跨页的中文字符串\0");
            long at = 0x200000000 + 0x1000 - 5;
            m.Write(at, s);
            Assert.That(BG3Trainer.Core.ProcessMemoryExtensions.ReadCString(m, at), Is.EqualTo("跨页的中文字符串"));
        }

        [Test]
        public void ReadCString_UnreadableAddress_ReturnsNull()
        {
            var m = new Fakes.FakeMemory(0x140000000, new byte[0x1000]);
            Assert.That(BG3Trainer.Core.ProcessMemoryExtensions.ReadCString(m, 0x999000000), Is.Null);
            Assert.That(BG3Trainer.Core.ProcessMemoryExtensions.ReadCString(m, 0), Is.Null);
        }
    }
}
