using System;
using System.IO;

namespace BG3Trainer.Tests
{
    // 每个测试一个临时目录，测试结束删除
    public sealed class TempDir : IDisposable
    {
        public readonly string Path;
        public TempDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bg3t-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }
        public string File(string name) { return System.IO.Path.Combine(Path, name); }
        public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
    }
}
