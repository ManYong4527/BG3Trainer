#!/usr/bin/env bash
# 在 Linux / macOS 上跑测试：dotnet 编译 + Mono 运行 NUnit 控制台（.NET Framework 4.8 的 testhost 只能在 Windows 上跑）
# Windows 上直接用：dotnet test BG3Trainer.sln
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet build BG3Trainer.sln -c Release -nologo -v q
RUNNER="${NUNIT_CONSOLE:-$HOME/.nuget/packages/nunit.consolerunner/3.22.0/tools/nunit3-console.exe}"
if [ ! -f "$RUNNER" ]; then
  mkdir -p "$(dirname "$RUNNER")/.."
  curl -sL https://api.nuget.org/v3-flatcontainer/nunit.consolerunner/3.22.0/nunit.consolerunner.3.22.0.nupkg -o /tmp/nunit.consolerunner.nupkg
  unzip -qo /tmp/nunit.consolerunner.nupkg -d "$(dirname "$RUNNER")/.."
fi
mono "$RUNNER" tests/BG3Trainer.Tests/bin/Release/net48/BG3Trainer.Tests.dll --inprocess --noresult --noheader
