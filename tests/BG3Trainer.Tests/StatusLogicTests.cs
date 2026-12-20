using BG3Trainer.Core;
using NUnit.Framework;

namespace BG3Trainer.Tests
{
    [TestFixture]
    public class StatusLogicTests
    {
        // 参数：命令数, 已注册, 注册时命令数, 上次失败时命令数 → 状态, 作废注册, 需要注册, 命令表变化
        [TestCase(0, false, 0, 0, GameState.WaitingForSave, false, false, false, TestName = "没读档")]
        [TestCase(0, true, 1303, 0, GameState.WaitingForSave, true, false, false, TestName = "回到主菜单：作废注册")]
        [TestCase(1303, false, 0, 0, GameState.Registering, false, true, false, TestName = "刚读档：去注册")]
        [TestCase(1303, false, 0, 1303, GameState.RegisterFailed, false, false, false, TestName = "同一命令表失败过：不自动重试")]
        [TestCase(1310, false, 0, 1303, GameState.Registering, false, true, false, TestName = "命令表变了：再试一次")]
        [TestCase(1303, true, 1303, 0, GameState.Ready, false, false, false, TestName = "已就绪")]
        [TestCase(1310, true, 1303, 0, GameState.Registering, false, true, true, TestName = "换存档：重新注册")]
        public void Decide(int count, bool registered, int regAt, int failedAt,
                           GameState state, bool reset, bool register, bool changed)
        {
            var d = StatusLogic.Decide(count, registered, regAt, failedAt);
            Assert.That(d.State, Is.EqualTo(state));
            Assert.That(d.ResetRegistration, Is.EqualTo(reset), "ResetRegistration");
            Assert.That(d.Register, Is.EqualTo(register), "Register");
            Assert.That(d.CommandTableChanged, Is.EqualTo(changed), "CommandTableChanged");
        }

        [Test]
        public void OnlyReadyAllowsSpawning()
        {
            foreach (GameState s in System.Enum.GetValues(typeof(GameState)))
                Assert.That(StatusLogic.CanSpawn(s), Is.EqualTo(s == GameState.Ready), s.ToString());
        }

        [Test]
        public void RegisteringAndFailed_AreClickable()
        {
            Assert.That(StatusLogic.IsActionable(GameState.Registering), Is.True);
            Assert.That(StatusLogic.IsActionable(GameState.RegisterFailed), Is.True);
            Assert.That(StatusLogic.IsActionable(GameState.Ready), Is.False);
            Assert.That(StatusLogic.IsActionable(GameState.WaitingForSave), Is.False);
            Assert.That(StatusLogic.IsActionable(GameState.NoGame), Is.False);
        }

        [Test]
        public void EveryStateHasAMessage()
        {
            foreach (GameState s in System.Enum.GetValues(typeof(GameState)))
                Assert.That(StatusLogic.Message(s, 10), Is.Not.Empty, s.ToString());
            Assert.That(StatusLogic.Message(GameState.WaitingForSave, 0), Does.Contain("读档"));
            Assert.That(StatusLogic.Message(GameState.RegisterFailed, 0), Does.Contain("F5"));
            Assert.That(StatusLogic.Message(GameState.Ready, 1303), Does.Contain("1303"));
        }
    }
}
