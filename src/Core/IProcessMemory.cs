using System;
using System.Text;

namespace BG3Trainer.Core
{
    // 游戏进程内存的抽象。真实实现是 Mem（Win32 API）；测试里用假内存替换，
    // 这样定位命令表、清除残留钩子、注册命令、写调用参数都能在没有游戏的情况下验证。
    public interface IProcessMemory : IDisposable
    {
        long ModBase { get; }
        int ModSize { get; }
        string ModulePath { get; }                 // 主模块 exe 在磁盘上的路径（用于对照原始字节）

        byte[] Read(long addr, int size);          // 读失败返回 null
        bool Write(long addr, byte[] data);
        long Alloc(int size, long near);           // near=0：任意位置；否则在 near ±1.5GB 内
        byte[] DumpModule();                       // 读取整个主模块（不可读的页填 0）
        int RemoteCall(long entry, uint timeoutMs); // 在游戏里执行 entry 处的代码，返回线程退出码
    }

    public static class ProcessMemoryExtensions
    {
        public static long ReadPtr(this IProcessMemory m, long addr)
        {
            var b = m.Read(addr, 8);
            return b == null ? 0 : BitConverter.ToInt64(b, 0);
        }

        public static int ReadInt(this IProcessMemory m, long addr)
        {
            var b = m.Read(addr, 4);
            return b == null ? 0 : BitConverter.ToInt32(b, 0);
        }

        public static bool WritePtr(this IProcessMemory m, long addr, long v)
        {
            return m.Write(addr, BitConverter.GetBytes(v));
        }

        // 按 4KB 页分段读取，直到遇到 '\0' 或读满 max 字节。
        // 字符串紧贴可读页末尾时，也能读出完整内容（不会因为整段读失败而截断）。
        public static string ReadCString(this IProcessMemory m, long addr, int max = 256)
        {
            if (addr == 0) return null;
            var bytes = new System.Collections.Generic.List<byte>();
            long a = addr;
            while (bytes.Count < max)
            {
                int chunk = (int)Math.Min(max - bytes.Count, 0x1000 - (a & 0xFFF));
                var b = m.Read(a, chunk);
                if (b == null) break;
                int z = Array.IndexOf(b, (byte)0);
                if (z >= 0) { for (int i = 0; i < z; i++) bytes.Add(b[i]); return Encoding.UTF8.GetString(bytes.ToArray()); }
                bytes.AddRange(b);
                a += chunk;
            }
            return bytes.Count > 0 ? Encoding.UTF8.GetString(bytes.ToArray()) : null;
        }
    }
}
