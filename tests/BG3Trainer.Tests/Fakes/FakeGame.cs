using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BG3Trainer.Tests.Fakes
{
    // 按真实 bg3.exe 的字节布局搭一个"假游戏"：控制台代码、全局指针、命令表。
    //
    //   RVA 0x1000:  4C 8B 2D <disp32>            mov r13,[rip+disp]   → 全局变量（RVA 0x8000）
    //                4D 8B F0 C1 EA 03 81 E2 FF FF FF 01 4C 89 6C 24 40
    //                49 8B 45 08                   mov rax,[r13+08]
    //   注入点:      3B 50 2C 73 0A                cmp edx,[rax+2C] / jae
    //                48 8B 40 20 48 8B 3C D0       ← CE 在这 8 字节上挂钩
    //
    //   [全局] → 控制台对象；[对象+8] → 命令表；命令表 +0x20 数组、+0x2C 数量；
    //   每条命令 +0x08 名称指针、+0x40 self、+0x48 函数地址
    public class FakeGame
    {
        public const long Base = 0x140000000;
        public const int CodeRva = 0x1000;
        public const int GlobalRva = 0x8000;

        public static readonly byte[] Prologue = { 0x4D, 0x8B, 0xF0, 0xC1, 0xEA, 0x03, 0x81, 0xE2, 0xFF, 0xFF, 0xFF, 0x01, 0x4C, 0x89, 0x6C, 0x24, 0x40 };
        public static readonly byte[] MovRaxR13 = { 0x49, 0x8B, 0x45, 0x08 };
        public static readonly byte[] CmpJae = { 0x3B, 0x50, 0x2C, 0x73, 0x0A };
        public static readonly byte[] Original8 = { 0x48, 0x8B, 0x40, 0x20, 0x48, 0x8B, 0x3C, 0xD0 };

        public readonly FakeMemory Mem;
        public readonly long SiteAddr;          // 被挂钩的 8 字节的地址（cmp/jae 之后）
        public long ConsoleObj, CommandList, CommandArray;
        public readonly Dictionary<string, long> Fn = new Dictionary<string, long>();
        public readonly Dictionary<string, long> Self = new Dictionary<string, long>();

        public FakeGame(bool withGlobalLoad = true)
        {
            var img = new byte[0x10000];
            int at = CodeRva;
            if (withGlobalLoad)
            {
                img[at] = 0x4C; img[at + 1] = 0x8B; img[at + 2] = 0x2D;
                BitConverter.GetBytes(GlobalRva - (at + 7)).CopyTo(img, at + 3);
            }
            else
            {
                for (int i = 0; i < 7; i++) img[at + i] = 0x90;    // 没有 mov r13,[rip+x]：只能走钩子模式
            }
            at += 7;
            Prologue.CopyTo(img, at); at += Prologue.Length;
            MovRaxR13.CopyTo(img, at); at += 4;
            CmpJae.CopyTo(img, at); at += 5;
            SiteAddr = Base + at;
            Original8.CopyTo(img, at); at += 8;
            img[at] = 0xEB; img[at + 1] = 0x02;                   // 后续代码（不影响特征码）

            Mem = new FakeMemory(Base, img);
        }

        public int SiteOffset { get { return (int)(SiteAddr - Base); } }

        // 模拟"游戏已加载存档"：建立控制台对象和命令表
        public void LoadSave(params string[] commandNames)
        {
            ConsoleObj = Mem.Alloc(0x100, 0);
            CommandList = Mem.Alloc(0x100, 0);
            CommandArray = Mem.Alloc(Math.Max(8, commandNames.Length * 8), 0);
            Mem.WriteLong(Base + GlobalRva, ConsoleObj);
            Mem.WriteLong(ConsoleObj + 8, CommandList);
            Mem.WriteLong(CommandList + 0x20, CommandArray);
            Mem.WriteInt(CommandList + 0x2C, commandNames.Length);
            for (int i = 0; i < commandNames.Length; i++)
            {
                long e = Mem.Alloc(0x100, 0);
                long fn = 0x150000000 + i * 0x100, self = 0x160000000 + i * 0x100;
                Mem.WriteLong(e + 0x08, Mem.Str(commandNames[i]));
                Mem.WriteLong(e + 0x40, self);
                Mem.WriteLong(e + 0x48, fn);
                Mem.WriteLong(CommandArray + i * 8, e);
                Fn[commandNames[i]] = fn;
                Self[commandNames[i]] = self;
            }
        }

        // 模拟"回到主菜单"：命令表清空
        public void UnloadSave()
        {
            if (CommandList != 0) Mem.WriteInt(CommandList + 0x2C, 0);
        }

        // 模拟 CE 留下的钩子：注入点改成 jmp stub；stub 结构与 CT 表一致（push rcx / mov rcx,imm64 / mov [rcx],rax / pop rcx / 原 8 字节 / jmp 回去）
        public long InstallCeHook()
        {
            long stub = Mem.Alloc(0x1000, SiteAddr);
            long slot = stub + 0x100;
            var s = new List<byte> { 0x51, 0x48, 0xB9 };
            s.AddRange(BitConverter.GetBytes(slot));
            s.AddRange(new byte[] { 0x48, 0x89, 0x01, 0x59 });
            s.AddRange(Original8);
            s.Add(0xE9); s.AddRange(BitConverter.GetBytes((int)(SiteAddr + 8 - (stub + s.Count + 4))));
            Mem.Write(stub, s.ToArray());
            WriteJmpAtSite(stub);
            return stub;
        }

        // 注入点改成 jmp 到一段"看不懂"的代码（模拟别的工具留下的钩子），只能靠磁盘原始字节还原
        public void InstallUnknownHook()
        {
            long stub = Mem.Alloc(0x1000, SiteAddr);
            var junk = Enumerable.Repeat((byte)0xCC, 0x40).ToArray();
            Mem.Write(stub, junk);
            WriteJmpAtSite(stub);
        }

        void WriteJmpAtSite(long target)
        {
            var patch = new byte[8];
            patch[0] = 0xE9;
            BitConverter.GetBytes((int)(target - (SiteAddr + 5))).CopyTo(patch, 1);
            patch[5] = patch[6] = patch[7] = 0x90;
            Mem.Write(SiteAddr, patch);
        }

        public byte[] SiteBytes() { return Mem.Read(SiteAddr, 8); }

        // 写一个最小的 PE 文件到磁盘，.text 节的原始数据 = 未被修改的模块代码（用于"磁盘对照还原"）
        public string WritePristineExe(string dir)
        {
            var clean = new FakeGame(true);           // 同样布局、未挂钩
            var text = clean.Mem.Read(Base + 0x1000, 0x1000);
            var pe = new byte[0x400 + 0x1000];
            pe[0] = (byte)'M'; pe[1] = (byte)'Z';
            BitConverter.GetBytes(0x80).CopyTo(pe, 0x3C);
            pe[0x80] = (byte)'P'; pe[0x81] = (byte)'E';
            BitConverter.GetBytes((ushort)1).CopyTo(pe, 0x80 + 6);       // NumberOfSections
            BitConverter.GetBytes((ushort)0).CopyTo(pe, 0x80 + 20);      // SizeOfOptionalHeader
            int sec = 0x80 + 24;
            System.Text.Encoding.ASCII.GetBytes(".text").CopyTo(pe, sec);
            BitConverter.GetBytes(0x1000).CopyTo(pe, sec + 8);            // VirtualSize
            BitConverter.GetBytes(0x1000).CopyTo(pe, sec + 12);           // VirtualAddress
            BitConverter.GetBytes(0x1000).CopyTo(pe, sec + 16);           // SizeOfRawData
            BitConverter.GetBytes(0x400).CopyTo(pe, sec + 20);            // PointerToRawData
            text.CopyTo(pe, 0x400);
            string path = Path.Combine(dir, "bg3.exe");
            File.WriteAllBytes(path, pe);
            Mem.ModulePath = path;
            return path;
        }
    }
}
