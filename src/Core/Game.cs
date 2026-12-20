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
    public class Command { public string Name; public long Fn; public long Self; }

    // ------------------------------------------------------------------ 游戏控制台
    public class Game : IDisposable
    {
        readonly Mem m;
        long globalPtr;          // [[globalPtr]+8] = 命令表（静态模式）
        long hookSite, hookStub, hookSlot; byte[] hookOrig;   // 钩子模式
        long code, args, slotFn, slotSelf, strBase;           // 远程调用区
        Dictionary<string, Command> cmds = new Dictionary<string, Command>(StringComparer.Ordinal);
        public string Mode = "";

        const string SITE_ORIG = "3B ?? 2C 73 ?? 48 8B ?? ?? 48 8B";
        const string SITE_HOOKED = "3B ?? 2C 73 ?? E9 ?? ?? ?? ?? ?? ?? ?? 48 8B";

        public Action<string> Log = s => { };
        public readonly Process Proc;
        public Game(Process p) { Proc = p; m = new Mem(p); }
        public bool Alive { get { try { return !Proc.HasExited; } catch { return false; } } }
        public int CommandsRegistered { get { return cmds.Count; } }

        public void Init()
        {
            Log("正在扫描游戏代码…");
            var img = m.DumpModule();

            // 1) 清除 CE/CT 表上次残留的钩子（这就是"关了 CE 必须重启游戏"的原因）
            foreach (int off in Aob.FindAll(img, SITE_HOOKED))
            {
                long site = m.ModBase + off + 5;
                int rel = BitConverter.ToInt32(img, off + 6);
                long stub = site + 5 + rel;
                var b = m.Read(stub, 0x40);
                if (b == null) continue;
                for (int i = 0; i + 9 <= b.Length; i++)
                {
                    if (b[i] == 0x48 && b[i + 1] == 0x8B && b[i + 4] == 0x48 && b[i + 5] == 0x8B && b[i + 8] == 0xE9)
                    {
                        var orig = new byte[8];
                        Array.Copy(b, i, orig, 0, 8);
                        if (m.Write(site, orig))
                        {
                            Array.Copy(orig, 0, img, off + 5, 8);
                            Log(string.Format("已清除 CE 残留的控制台钩子 @ bg3.exe+{0:X}", site - m.ModBase));
                        }
                        break;
                    }
                }
            }

            // 2) 找注入点；前面应是 mov rax,[r13+08]，再往前有 mov r13,[rip+xx]
            var sites = Aob.FindAll(img, SITE_ORIG);
            Log(string.Format("模块基址 {0:X}，大小 {1:X}，内存命中 {2} 处", m.ModBase, m.ModSize, sites.Count));
            if (!sites.Any(o => Aob.Match(img, o - 4, "49 8B 45 08")))
            {
                // 内存里找不到原始代码：用磁盘上的 bg3.exe 对照定位，并把被改动的字节还原
                int rva = LocateFromDisk(img);
                if (rva > 0) sites = new List<int> { rva };
            }
            if (sites.Count == 0) throw new Exception("没找到控制台代码特征码，游戏版本可能已更新");
            int chosen = -1;
            foreach (int off in sites)
            {
                if (!Aob.Match(img, off - 4, "49 8B 45 08")) continue;
                chosen = off;
                for (int k = off - 4 - 7; k >= off - 0x60 && k >= 0; k--)
                {
                    if (Aob.Match(img, k, "4C 8B 2D"))
                    {
                        int disp = BitConverter.ToInt32(img, k + 3);
                        globalPtr = m.ModBase + k + 7 + disp;
                        break;
                    }
                }
                break;
            }
            if (chosen < 0) chosen = sites[0];

            // 3) 远程调用区：代码 + 参数 + 字符串缓冲
            long blk = m.Alloc(0x2000);
            if (blk == 0) throw new Exception("申请游戏内存失败");
            code = blk; args = blk + 0x100; slotFn = blk + 0x1C0; slotSelf = blk + 0x1C8; strBase = blk + 0x400;
            var sc = new List<byte>();
            sc.AddRange(new byte[] { 0x48, 0x83, 0xEC, 0x38 });                        // sub rsp,38
            sc.AddRange(new byte[] { 0x48, 0xBA }); sc.AddRange(BitConverter.GetBytes(args));     // mov rdx,args
            sc.AddRange(new byte[] { 0x48, 0xB8 }); sc.AddRange(BitConverter.GetBytes(slotFn));   // mov rax,slotFn
            sc.AddRange(new byte[] { 0x48, 0xB9 }); sc.AddRange(BitConverter.GetBytes(slotSelf)); // mov rcx,slotSelf
            sc.AddRange(new byte[] { 0x48, 0x8B, 0x09 });                              // mov rcx,[rcx]
            sc.AddRange(new byte[] { 0xFF, 0x10 });                                    // call [rax]
            sc.AddRange(new byte[] { 0x48, 0x83, 0xC4, 0x38 });                        // add rsp,38
            sc.AddRange(new byte[] { 0x0F, 0xB6, 0xC0 });                              // movzx eax,al
            sc.Add(0xC3);                                                              // ret
            m.Write(code, sc.ToArray());

            if (globalPtr != 0)
            {
                Mode = "静态读取（不挂钩）";
            }
            else
            {
                InstallHook(m.ModBase + chosen + 5);
                Mode = "钩子模式（退出时自动还原）";
            }
        }

        // 在磁盘 exe 里找注入点 → 换算成 RVA → 对比内存，若被改过就用磁盘字节还原
        int LocateFromDisk(byte[] img)
        {
            string path = m.Proc.MainModule.FileName;
            Log(string.Format("内存中未找到原始代码，改用磁盘文件对照：{0}", path));
            byte[] f = File.ReadAllBytes(path);
            int foff = -1;
            foreach (int o in Aob.FindAll(f, SITE_ORIG))
                if (Aob.Match(f, o - 4, "49 8B 45 08")) { foff = o; break; }
            if (foff < 0) { Log("磁盘文件里也没找到特征码"); return -1; }

            int e = BitConverter.ToInt32(f, 0x3C);
            int ns = BitConverter.ToUInt16(f, e + 6), so = BitConverter.ToUInt16(f, e + 20);
            int st = e + 24 + so, rva = -1;
            for (int i = 0; i < ns; i++)
            {
                int sec = st + i * 40;
                int va = BitConverter.ToInt32(f, sec + 12), rs = BitConverter.ToInt32(f, sec + 16), rp = BitConverter.ToInt32(f, sec + 20);
                if (foff >= rp && foff < rp + rs) { rva = foff - rp + va; break; }
            }
            if (rva < 0 || rva + 13 > img.Length) { Log("无法换算地址"); return -1; }

            Log(string.Format("  预期位置 bg3.exe+{0:X}", rva));
            Log(string.Format("  磁盘字节：{0}", BitConverter.ToString(f, foff - 4, 17).Replace("-", " ")));
            Log(string.Format("  内存字节：{0}", BitConverter.ToString(img, rva - 4, 17).Replace("-", " ")));

            // 前 5 字节（cmp/jae）必须一致，后面 8 字节不一致就还原
            for (int k = -4; k < 5; k++)
                if (img[rva + k] != f[foff + k]) { Log("  前置代码不一致，放弃还原"); return -1; }
            bool changed = false;
            for (int k = 5; k < 13; k++) if (img[rva + k] != f[foff + k]) changed = true;
            if (changed)
            {
                if (img[rva + 5] == 0xE9)
                {
                    long site = m.ModBase + rva + 5;
                    long stub = site + 5 + BitConverter.ToInt32(img, rva + 6);
                    var sb = m.Read(stub, 0x30);
                    if (sb != null) Log(string.Format("  钩子目标 {0:X}：{1}", stub, BitConverter.ToString(sb).Replace("-", " ")));
                }
                var orig = new byte[8];
                Array.Copy(f, foff + 5, orig, 0, 8);
                if (!m.Write(m.ModBase + rva + 5, orig)) { Log("  还原失败"); return -1; }
                Array.Copy(orig, 0, img, rva + 5, 8);
                Log("  已用磁盘原始字节还原被改动的代码");
            }

            // 静态全局：往前找 mov r13,[rip+disp]
            for (int k = foff - 11; k >= foff - 0x60; k--)
            {
                if (Aob.Match(f, k, "4C 8B 2D"))
                {
                    int disp = BitConverter.ToInt32(f, k + 3);
                    int instrRva = rva - (foff - k);
                    globalPtr = m.ModBase + instrRva + 7 + disp;
                    break;
                }
            }
            return rva;
        }

        void InstallHook(long site)
        {
            var orig = m.Read(site, 8);
            if (orig == null || orig[0] != 0x48 || orig[1] != 0x8B || orig[4] != 0x48 || orig[5] != 0x8B)
                throw new Exception("注入点字节不符，无法挂钩");
            long stub = m.Alloc(0x1000, site);
            if (stub == 0) throw new Exception("无法在游戏附近申请内存");
            hookSlot = stub + 0x100;
            var s = new List<byte>();
            s.Add(0x51);                                                               // push rcx
            s.AddRange(new byte[] { 0x48, 0xB9 }); s.AddRange(BitConverter.GetBytes(hookSlot)); // mov rcx,slot
            s.AddRange(new byte[] { 0x48, 0x89, 0x01 });                               // mov [rcx],rax
            s.Add(0x59);                                                               // pop rcx
            s.AddRange(orig);                                                          // 原始 8 字节
            long jmpAt = stub + s.Count;
            s.Add(0xE9); s.AddRange(BitConverter.GetBytes((int)(site + 8 - (jmpAt + 5))));
            m.Write(stub, s.ToArray());
            var patch = new byte[8];
            patch[0] = 0xE9;
            BitConverter.GetBytes((int)(stub - (site + 5))).CopyTo(patch, 1);
            patch[5] = patch[6] = patch[7] = 0x90;
            hookOrig = orig; hookSite = site; hookStub = stub;
            m.Write(site, patch);
        }

        public void Unhook()
        {
            if (hookSite != 0 && hookOrig != null)
            {
                m.Write(hookSite, hookOrig);
                hookSite = 0;
                Log("已还原游戏代码。");
            }
        }

        long CmdList()
        {
            if (globalPtr != 0)
            {
                long r13 = m.ReadPtr(globalPtr);
                return r13 == 0 ? 0 : m.ReadPtr(r13 + 8);
            }
            return hookSlot == 0 ? 0 : m.ReadPtr(hookSlot);
        }

        public int CommandCount()
        {
            long l = CmdList();
            return l == 0 ? 0 : m.ReadInt(l + 0x2C);
        }

        // 对应 CT 表的「注册命令」
        public bool Register()
        {
            long list = CmdList();
            if (list == 0) return false;
            int size = m.ReadInt(list + 0x2C);
            if (size <= 0) return false;
            if (size > 3000) size = 3000;
            long arr = m.ReadPtr(list + 0x20);
            if (arr == 0) return false;
            var tbl = m.Read(arr, size * 8);
            if (tbl == null) return false;
            cmds.Clear();
            for (int i = 0; i < size; i++)
            {
                long e = BitConverter.ToInt64(tbl, i * 8);
                if (e == 0) continue;
                string name = m.ReadCString(m.ReadPtr(e + 8));
                if (string.IsNullOrEmpty(name)) continue;
                long self = m.ReadPtr(e + 0x40), fn = m.ReadPtr(e + 0x48);
                if (fn > 0x1000) cmds[name] = new Command { Name = name, Fn = fn, Self = self };
            }
            bool ok = cmds.ContainsKey("TemplateAddTo") && cmds.ContainsKey("GetHostCharacter");
            if (!ok) cmds.Clear();              // 缺关键命令就当没注册，免得界面误判为就绪
            RegisteredAtCount = ok ? size : 0;
            return ok;
        }

        // 注册时命令表里的命令数；之后数量变化（换存档 / 回主菜单）说明需要重新注册
        public int RegisteredAtCount { get; private set; }

        public void ResetRegistration()
        {
            cmds.Clear();
            RegisteredAtCount = 0;
        }

        public bool Registered { get { return cmds.Count > 0; } }

        // ---- 参数区：每个参数 16 字节，值在 +8
        long ArgAt(int i) { return args + 0x10 * i + 0x08; }
        void SetLong(int i, long v) { m.WritePtr(ArgAt(i), v); }
        void SetString(int i, string s)
        {
            var b = Encoding.UTF8.GetBytes(s + "\0");
            long buf = strBase + i * 0x200;
            m.Write(buf, b);
            m.WritePtr(ArgAt(i), buf);
        }
        string GetString(int i) { return m.ReadCString(m.ReadPtr(ArgAt(i))); }

        int Call(string name)
        {
            Command c;
            if (!cmds.TryGetValue(name, out c)) throw new Exception("命令未注册：" + name);
            m.WritePtr(slotFn, c.Fn);
            m.WritePtr(slotSelf, c.Self);
            uint tid;
            var th = Native.CreateRemoteThread(m.H, IntPtr.Zero, IntPtr.Zero, new IntPtr(code), IntPtr.Zero, 0, out tid);
            if (th == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "创建远程线程失败");
            try
            {
                if (Native.WaitForSingleObject(th, 10000) != 0) throw new Exception("调用超时：" + name);
                uint ec; Native.GetExitCodeThread(th, out ec);
                return (int)(ec & 0xFF);
            }
            finally { Native.CloseHandle(th); }
        }

        public string GetHostCharacter()
        {
            SetLong(0, 0);
            Call("GetHostCharacter");
            return GetString(0);
        }

        public bool TemplateAddToPlayer(string uuid, int count)
        {
            string player = GetHostCharacter();
            if (string.IsNullOrEmpty(player)) throw new Exception("拿不到当前角色，请确认已进入游戏");
            SetString(0, uuid);
            SetString(1, player);
            SetLong(2, count);
            SetLong(3, 1);   // 显示获得提示
            return Call("TemplateAddTo") == 1;
        }

        public void Dispose() { try { Unhook(); } catch { } m.Dispose(); }
    }
}
