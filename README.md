# BG3Trainer

博德之门3 独立修改器（WinForms，.NET Framework 4.8，Win10/11 自带运行时）。

## 使用
1. 进游戏读档
2. 以管理员身份运行 `BG3Trainer.exe`（会自动弹出 UAC 提示）
3. 状态栏变绿「就绪」后：搜索 → 选中（可 Ctrl/Shift 多选）→ 填数量 → 「生成到背包」或双击 / 回车

UUID 对照表会自动在 exe 所在目录、当前目录、`Downloads` 里找文件名含 `uuid` 的 txt；
也可以点「UUID 表…」手动选，路径记在 `%APPDATA%\BG3Trainer\uuidfile.txt`。

### 收藏
点列表最左边的 ♡ 收藏，或选中物品后按 Ctrl+D / 右键「收藏」（支持多选）。
勾选「只看收藏」只显示收藏的物品；搜索时收藏的物品排在前面。
收藏只记 UUID，保存在 `%APPDATA%\BG3Trainer\favorites.txt`，换物品表也不会丢。

### 添加物品
点搜索框右边的「+」、菜单「文件 → 添加物品…」或按 Ctrl+N，填物品名称和 UUID；UUID 框可以直接粘贴整行 `uuid=名称`。
- 以 UUID 为主键查重：已存在时会显示已有的名称并禁止添加
- 搜索框或剪贴板里有物品表中不存在的 UUID 时会自动预填
- 新物品按原文件的编码和换行追加到当前物品表 txt 末尾；第一次写入前自动备份为 `原文件名.txt.bak`

### 深色模式
菜单「视图 → 界面主题」选择跟随系统 / 深色 / 浅色，选择保存在 `%APPDATA%\BG3Trainer\theme.txt`。
跟随系统时，Windows 切换浅色/深色会立即同步。标题栏、滚动条、表头、右键菜单都会一起变深（Win10 1809+）。

### 自动更新
启动约 4 秒后，若网络可用会在后台检查 [Releases](https://github.com/ManYong4527/BG3Trainer/releases) 的最新版本；
发现新版本时询问「立即更新 / 跳过这个版本 / 以后再说」。也可以在「帮助 → 检查更新…」手动检查，或在同一菜单关闭自动检查。

更新过程：下载 `BG3Trainer-vX.Y.Z.zip` → 核对同名 `.sha256` → 替换 exe 与配置文件（运行中的旧文件先改名为 `.old`，下次启动时清理）→ 自动重启。
只接受本仓库 Release 的下载地址；收藏、主题等设置在 `%APPDATA%\BG3Trainer`，不受影响。

## 发布新版本
1. 修改 `BG3Trainer.csproj` 的 `<Version>` 和 `src/AssemblyInfo.cs` 里的版本号（两处一致）并提交
2. 打标签推送：`git tag v1.3.1 && git push origin v1.3.1`；或在网页 Actions → Release → Run workflow 填版本号 `1.3.1`
3. GitHub Actions（`.github/workflows/release.yml`）会在 Windows 上编译、打包 zip、生成 sha256 并创建 Release，已安装的修改器随后会提示更新

### 快捷键
| 按键 | 作用 |
|---|---|
| Ctrl+F | 搜索 |
| 回车 / ↓（搜索框里） | 跳到列表第一项 |
| 回车 / 双击（列表里） | 生成到背包 |
| Ctrl+D | 收藏 / 取消收藏 |
| Ctrl+N | 添加物品 |
| Ctrl+O | 换物品表 |
| Ctrl+Shift+F | 只看收藏 |
| F5 | 重新注册命令 |
| Ctrl+A / Ctrl+C | 全选 / 复制 UUID |
| Esc | 清空搜索 |

## 高分屏 / 多显示器
`BG3Trainer.exe.config` 开启了 WinForms 的 PerMonitorV2：在不同缩放比例的屏幕间拖动窗口会自动重排、保持清晰。
**请把它和 exe 放在同一目录**；缺了它程序会退回系统级 DPI 感知（主屏清晰，副屏缩放不同时可能略糊）。

## 编译
- `dotnet build -c Release`（VS Code / Rider 直接打开文件夹即可）
- 或双击 `build.bat`（只用 Windows 自带的 csc.exe，不需要 SDK）

## 测试
测试在 `tests/BG3Trainer.Tests`（NUnit 4），不需要游戏也能跑：游戏内存由 `Fakes/FakeMemory` 和 `Fakes/FakeGame` 模拟，
按真实 bg3.exe 的字节布局搭出控制台代码、全局指针和命令表。

- Windows：`dotnet test BG3Trainer.sln`（VS Code 装 C# Dev Kit 后可在「测试」面板里运行）
- Linux / macOS：`tests/run-tests.sh`（dotnet 编译 + Mono 运行 NUnit 控制台）
- GitHub Actions：每次推送自动运行（`.github/workflows/ci.yml`）；发布流程也会先跑测试，不通过不发布

覆盖范围：命令表定位（静态全局 / 临时钩子）、清除 CE 残留钩子、按磁盘 exe 还原、注册命令、生成物品的参数、
游戏状态判断、物品表读取与追加写回（编码 / 换行 / 查重 / 备份）、收藏、特征码、更新包解析 / 校验 / 安装。

## 代码结构
| 文件 | 作用 |
|---|---|
| `src/Core/Native.cs` | Win32 API 声明 |
| `src/Core/IProcessMemory.cs` | 进程内存接口（真实实现 Mem，测试用 FakeMemory） |
| `src/Core/StatusLogic.cs` | 游戏状态判断（未读档 / 已读档未注册 / 注册失败 / 就绪） |
| `src/Core/Mem.cs` | 进程内存读写、申请内存、读取模块 |
| `src/Core/Aob.cs` | 特征码搜索 |
| `src/Core/Game.cs` | 定位控制台命令表、注册命令、远程调用（GetHostCharacter / TemplateAddTo） |
| `src/Core/Items.cs` | 物品表（UUID 主键、读取/追加写回、自动识别编码）、搜索、收藏 |
| `src/AddItemDialog.cs` | 添加物品对话框（实时校验与查重） |
| `src/MainForm.cs` | 界面、后台线程、自动连接与注册 |
| `src/Updater.cs` / `src/UpdateDialog.cs` | 通过 GitHub Releases 检查、下载、校验并安装更新 |
| `src/Theme.cs` | 浅色/深色配色、按角色给控件上色、深色标题栏/滚动条/表头/菜单 |

## 原理
与 CE 表相同：游戏内置一张控制台命令表（`[[bg3.exe+全局]+8]`，+0x20 为数组、+0x2C 为数量，
每条命令 +0x08 名称、+0x40 self、+0x48 函数地址）。修改器在游戏里放一段小代码，
用 CreateRemoteThread 以 `fn(self, args)` 方式调用命令。

与 CT 表不同：优先**直接读取全局指针，不在游戏代码里挂钩**，因此关掉修改器无需重启游戏；
启动时若发现 CE 残留钩子，会用磁盘上的 bg3.exe 原始字节自动还原。
游戏更新后若失效，先看日志里的「磁盘字节 / 内存字节」对照。
