using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace BG3Trainer.Core
{
    public class Mem : IDisposable
    {
        public readonly IntPtr H;
        public readonly Process Proc;
        public readonly long ModBase;
        public readonly int ModSize;

        public Mem(Process p)
        {
            Proc = p;
            H = Native.OpenProcess(Native.PROCESS_ALL_ACCESS, false, p.Id);
            if (H == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "打开游戏进程失败（试试右键→以管理员身份运行）");
            ModBase = p.MainModule.BaseAddress.ToInt64();
            ModSize = p.MainModule.ModuleMemorySize;
        }

        public byte[] Read(long addr, int size)
        {
            var buf = new byte[size];
            IntPtr r;
            if (!Native.ReadProcessMemory(H, new IntPtr(addr), buf, new IntPtr(size), out r) || r.ToInt64() != size) return null;
            return buf;
        }
        public long ReadPtr(long addr) { var b = Read(addr, 8); return b == null ? 0 : BitConverter.ToInt64(b, 0); }
        public int ReadInt(long addr) { var b = Read(addr, 4); return b == null ? 0 : BitConverter.ToInt32(b, 0); }
        public string ReadCString(long addr, int max = 256)
        {
            if (addr == 0) return null;
            var b = Read(addr, max);
            if (b == null)
            {
                // 可能跨页不可读，逐步缩短
                for (int n = max / 2; n >= 16 && b == null; n /= 2) b = Read(addr, n);
                if (b == null) return null;
            }
            int len = Array.IndexOf(b, (byte)0);
            if (len < 0) len = b.Length;
            return Encoding.UTF8.GetString(b, 0, len);
        }

        public bool Write(long addr, byte[] data)
        {
            IntPtr w;
            if (Native.WriteProcessMemory(H, new IntPtr(addr), data, new IntPtr(data.Length), out w)) return true;
            uint old;
            Native.VirtualProtectEx(H, new IntPtr(addr), new IntPtr(data.Length), Native.PAGE_EXECUTE_READWRITE, out old);
            bool ok = Native.WriteProcessMemory(H, new IntPtr(addr), data, new IntPtr(data.Length), out w);
            Native.VirtualProtectEx(H, new IntPtr(addr), new IntPtr(data.Length), old, out old);
            Native.FlushInstructionCache(H, new IntPtr(addr), new IntPtr(data.Length));
            return ok;
        }
        public bool WritePtr(long addr, long v) { return Write(addr, BitConverter.GetBytes(v)); }

        public long Alloc(int size, long near = 0)
        {
            if (near == 0)
            {
                var p = Native.VirtualAllocEx(H, IntPtr.Zero, new IntPtr(size), Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_EXECUTE_READWRITE);
                return p.ToInt64();
            }
            // 在 near ±1.5GB 内找空闲块（5 字节 jmp 需要）
            const long step = 0x10000, range = 0x60000000;
            long lo = Math.Max(0x10000, near - range), hi = near + range;
            for (long a = (near & ~(step - 1)) - step; a > lo; a -= step)
            {
                var p = Native.VirtualAllocEx(H, new IntPtr(a), new IntPtr(size), Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_EXECUTE_READWRITE);
                if (p != IntPtr.Zero) return p.ToInt64();
            }
            for (long a = ((ModBase + ModSize) & ~(step - 1)) + step; a < hi; a += step)
            {
                var p = Native.VirtualAllocEx(H, new IntPtr(a), new IntPtr(size), Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_EXECUTE_READWRITE);
                if (p != IntPtr.Zero) return p.ToInt64();
            }
            return 0;
        }

        // 读取整个主模块（跳过不可读的页）
        public byte[] DumpModule()
        {
            var img = new byte[ModSize];
            long a = ModBase, end = ModBase + ModSize;
            while (a < end)
            {
                Native.MEMORY_BASIC_INFORMATION mbi;
                if (Native.VirtualQueryEx(H, new IntPtr(a), out mbi, new IntPtr(Marshal.SizeOf(typeof(Native.MEMORY_BASIC_INFORMATION)))) == IntPtr.Zero) break;
                long regEnd = Math.Min(end, (long)mbi.BaseAddress + (long)mbi.RegionSize);
                if (mbi.State == Native.MEM_COMMIT && (mbi.Protect & 0x101) == 0) // 非 NOACCESS / GUARD
                {
                    for (long c = a; c < regEnd; c += 0x100000)
                    {
                        int n = (int)Math.Min(0x100000, regEnd - c);
                        var b = Read(c, n);
                        if (b != null) Buffer.BlockCopy(b, 0, img, (int)(c - ModBase), n);
                    }
                }
                a = regEnd;
            }
            return img;
        }

        public void Dispose() { Native.CloseHandle(H); }
    }
}
