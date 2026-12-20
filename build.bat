@echo off
rem 不需要任何 SDK：用 Windows 自带的 C# 编译器
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 ^
  /win32manifest:src\app.manifest /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  /out:BG3Trainer.exe src\*.cs src\Core\*.cs
if %errorlevel%==0 (copy /y App.config BG3Trainer.exe.config >nul & copy /y data\items.txt items.txt >nul & echo 编译成功：BG3Trainer.exe + BG3Trainer.exe.config) else (echo 编译失败)
pause
