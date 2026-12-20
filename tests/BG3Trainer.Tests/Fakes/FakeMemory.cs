using System;
using System.Collections.Generic;
using System.Text;
using BG3Trainer.Core;

namespace BG3Trainer.Tests.Fakes
{
    // 稀疏的假进程内存：若干段 [起始地址, 字节数组]。读写跨出已映射范围时失败，行为与真实进程一致。
    public class FakeMemory : IProcessMemory
    {
        class Seg { public long Base; public byte[] Data; }
        readonly List<Seg> segs = new List<Seg>();
        long nextAlloc = 0x7FF000000000L;

        public long ModBase { get; private set; }
        public int ModSize { get; private set; }
        public string ModulePath { get; set; }
        public bool Disposed { get; private set; }

        // 测试设置：游戏里执行远程调用时的行为（参数：入口地址，返回：线程退出码）
        public Func<long, int> OnRemoteCall = entry => 0;
        public readonly List<long> RemoteCalls = new List<long>();
        public readonly List<long> Allocations = new List<long>();

        public FakeMemory(long modBase, byte[] moduleImage)
        {
            ModBase = modBase;
            ModSize = moduleImage.Length;
            Map(modBase, moduleImage);
        }

        public void Map(long addr, byte[] data) { segs.Add(new Seg { Base = addr, Data = data }); }

        public void Map(long addr, int size) { Map(addr, new byte[size]); }

        Seg Find(long addr, int size)
        {
            foreach (var s in segs)
                if (addr >= s.Base && addr + size <= s.Base + s.Data.Length) return s;
            return null;
        }

        public byte[] Read(long addr, int size)
        {
            var s = Find(addr, size);
            if (s == null) return null;
            var r = new byte[size];
            Buffer.BlockCopy(s.Data, (int)(addr - s.Base), r, 0, size);
            return r;
        }

        public bool Write(long addr, byte[] data)
        {
            var s = Find(addr, data.Length);
            if (s == null) return false;
            Buffer.BlockCopy(data, 0, s.Data, (int)(addr - s.Base), data.Length);
            return true;
        }

        public long Alloc(int size, long near)
        {
            size = (size + 0xFFF) & ~0xFFF;      // 和真实进程一样按 4KB 页分配
            long addr;
            if (near != 0) addr = (near & ~0xFFFFL) - 0x01000000 - Allocations.Count * 0x100000L;   // 在 near 附近（rel32 可达）
            else { addr = nextAlloc; nextAlloc += Math.Max(0x10000, size); }
            Map(addr, new byte[size]);
            Allocations.Add(addr);
            return addr;
        }

        public byte[] DumpModule() { return Read(ModBase, ModSize); }

        public int RemoteCall(long entry, uint timeoutMs)
        {
            RemoteCalls.Add(entry);
            return OnRemoteCall(entry);
        }

        public void Dispose() { Disposed = true; }

        // ---------------- 便捷方法
        public void WriteLong(long addr, long v) { if (!Write(addr, BitConverter.GetBytes(v))) throw new InvalidOperationException("未映射地址 " + addr.ToString("X")); }
        public void WriteInt(long addr, int v) { if (!Write(addr, BitConverter.GetBytes(v))) throw new InvalidOperationException("未映射地址 " + addr.ToString("X")); }

        public long Str(string s)
        {
            var b = Encoding.UTF8.GetBytes(s + "\0");
            long a = Alloc(Math.Max(16, b.Length), 0);
            Write(a, b);
            return a;
        }
    }
}
