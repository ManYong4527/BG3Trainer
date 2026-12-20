namespace BG3Trainer.Core
{
    public enum GameState
    {
        NoGame,           // 没有检测到游戏进程
        Connecting,       // 正在连接
        ConnectFailed,    // 连接失败（特征码找不到等）
        WaitingForSave,   // 已连接，但还没加载存档（命令表为空）
        Registering,      // 存档已加载，正在 / 即将注册命令
        RegisterFailed,   // 存档已加载，但注册失败（缺少生成物品的命令）
        Ready             // 已注册，可以生成物品
    }

    public struct StatusDecision
    {
        public GameState State;
        public bool ResetRegistration;   // 存档被卸载：作废之前的注册
        public bool Register;            // 需要（重新）注册命令
        public bool CommandTableChanged; // 已注册后命令数变化（换存档等）
    }

    // 已连接游戏时，每次轮询根据命令表状况决定当前状态和要做的事。纯函数，便于测试。
    public static class StatusLogic
    {
        // commandCount：游戏里命令表当前的命令数（0 = 还没加载存档）
        // registered：是否已注册；registeredAtCount：注册时的命令数
        // failedAtCount：上次注册失败时的命令数（同一份命令表失败过就不自动重试，等用户手动）
        public static StatusDecision Decide(int commandCount, bool registered, int registeredAtCount, int failedAtCount)
        {
            var d = new StatusDecision();
            if (commandCount <= 0)
            {
                d.State = GameState.WaitingForSave;
                d.ResetRegistration = registered;
                return d;
            }
            if (!registered)
            {
                if (failedAtCount == commandCount) { d.State = GameState.RegisterFailed; return d; }
                d.State = GameState.Registering;
                d.Register = true;
                return d;
            }
            if (commandCount != registeredAtCount)
            {
                d.State = GameState.Registering;
                d.Register = true;
                d.CommandTableChanged = true;
                return d;
            }
            d.State = GameState.Ready;
            return d;
        }

        // 状态栏文字
        public static string Message(GameState s, int commandsRegistered)
        {
            switch (s)
            {
                case GameState.NoGame: return "没有检测到游戏，启动博德之门3 后会自动连接";
                case GameState.Connecting: return "正在连接游戏…";
                case GameState.ConnectFailed: return "连接游戏失败，详情见下方日志";
                case GameState.WaitingForSave: return "已连接游戏，还没加载存档：请在游戏里读档";
                case GameState.Registering: return "存档已加载，正在注册命令…（点这里或按 F5 立即注册）";
                case GameState.RegisterFailed: return "存档已加载，但注册命令失败：点这里或按 F5 重试";
                default: return string.Format("已就绪，可以生成物品（{0} 条命令）", commandsRegistered);
            }
        }

        // 状态文字可点击（点了立即注册）
        public static bool IsActionable(GameState s)
        {
            return s == GameState.Registering || s == GameState.RegisterFailed;
        }

        public static bool CanSpawn(GameState s) { return s == GameState.Ready; }
    }
}
