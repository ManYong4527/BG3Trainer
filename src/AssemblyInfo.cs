// dotnet build（SDK 项目）会自动生成这些特性，版本号取 BG3Trainer.csproj 的 <Version>（发布时由标签覆盖）；
// 只有用 build.bat / mcs 直接编译时才用这里的值。改版本时两处保持一致。
// 没有 TargetFramework 标记的话，WinForms 会把程序当成旧版，App.config 里的 PerMonitorV2 不生效 → 界面被拉伸发糊。
#if !NETFRAMEWORK
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: System.Reflection.AssemblyTitle("BG3Trainer")]
[assembly: System.Reflection.AssemblyVersion("1.3.3.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.3.3.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.3.3")]
#endif
