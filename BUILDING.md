# 从源码构建 Mobius

[返回首页](README.md) · [使用指南](GUIDE.md) · [第三方组件](THIRD_PARTY.md)

## 构建环境

建议在新的 Windows x64 测试环境下工作。路径过长会影响解压和原生编译，请将源码放在较短路径，避免在同步盘中构建。将命令行工具加入 PATH。以下是本版本验证时使用的工具组合。

| 工具 | 用途 |
|---|---|
| PowerShell 7.2 或更高 | 执行构建与测试脚本，使用 pwsh |
| .NET 10 SDK x64，验证版 10.0.405 | WPF 桌面宿主与测试，编译输出需要 .NET 10 Desktop Runtime |
| [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) | 内嵌管理页面与桌面验证 |
| Go 1.26.8 和 Zig 0.14.1 | 以 CGO 构建 Windows amd64 共享库 |
| Node.js 24，验证版 24.22.1 | 读取固定版本的 TypeScript 预设 |
| Python 3 和 py 启动器、curl.exe | 归档、上游源码及 Go 许可核验 |
| NSIS 3，按需安装 | 仅构建安装器和测试升级时需要 |

## 先编译，再选用测试或打包

从仓库根目录运行。构建会校验 [Magpie](pins/magpie.json)、[CC Switch](pins/cc-switch.json) 和 [mihomo](pins/mihomo.json) 的固定摘要，生成原生引擎、预设及许可清单。初次获取依赖需要访问 GitHub、Go 模块源和 NuGet。请先检查代理设置与磁盘空间。

~~~powershell
pwsh -NoProfile -File ./build.ps1 -BuildOnly
~~~

成功后，桌面程序在 `src/bin/Release/net10.0-windows/`。若需移动，复制整个目录。检查失败时修复下载或工具问题后重新运行，不要手动清除引擎构建未完成标记。源码及缓存都位于本机，运行前确认应用使用测试工作区。

使用带桌面会话的测试账户运行。下面的完整构建入口会运行悬停、更新、资源、性能和内嵌页面检查。测试可能打开窗口和启动回环服务。

~~~powershell
pwsh -NoProfile -File ./build.ps1 -CheckOnly
~~~

要从最新的成功编译结果生成自包含程序，可以单独运行以下命令。它会运行两次单文件自检，输出到 dist 目录。也可以直接运行不带参数的 build.ps1 完成编译、基础测试与打包。

~~~powershell
pwsh -NoProfile -File ./publish.ps1
~~~

### 老电脑兼容包

在 Windows 10 1809（内部版本 17763）及以上的 x64 系统上，完成上面的 BuildOnly 后运行以下命令。

~~~powershell
pwsh -NoProfile -File ./publish-compat.ps1
~~~

脚本生成独立目录版，在单文件解压路径不可用的条件下运行隐藏窗口自检，通过后写出 `dist/Mobius-3.1.1-Compat-x64.zip` 和 SHA-256 文件。兼容版自带 .NET，使用软件渲染、减少动效，保留更新检查，升级需完整解压新版。内嵌网页仍需 WebView2。请勿将目录版的 Mobius.exe 单独用于安装器或更新服务。

在目标电脑完整解压后，双击“启动自检.cmd”。代码 2 表示文件不全，3 表示系统不满足要求，16 表示找不到 WebView2，17 表示网页环境初始化或目录检查失败，18 表示自检临时目录不可用。自检通过后先从托盘退出旧版，再打开兼容版。

可选的本地安装器使用以下命令构建。它会写出本地校验清单。该清单没有发布者签名，无法作为官方自动更新包。重新分发任何可执行程序前请阅读 [第三方说明](THIRD_PARTY.md)。

~~~powershell
pwsh -NoProfile -File ./installer/build.ps1 -Compiler makensis.exe
~~~

## 专项检查

在独立的 Windows 账户或虚拟机内运行。测试使用合成项目、脚本化客户端和回环服务。为避免窗口抢占焦点，请串行执行，核对进程退出码与输出末项。若需完全阻断外网，请在虚拟机中使用仅允许回环的网络环境。环境变量只能限制遵守代理设置的程序。

~~~powershell
$env:MAGPIE_PARTNERS = 'off'
$env:HTTP_PROXY = $env:HTTPS_PROXY = $env:ALL_PROXY = 'http://127.0.0.1:1'
$env:NO_PROXY = '127.0.0.1,localhost'
$checks = 'tests/bin/Release/net10.0-windows/MobiusChecks.dll'
foreach ($flow in 'home','shell','trend','cost','allowance','timeline','privacy') {
    dotnet $checks "--$flow"
    if ($LASTEXITCODE) { throw "Failed $flow" }
}
~~~

测试命令分派见 [Program.cs](tests/Program.cs)。[安装升级测试](tests/InstallerUpgrade.ps1) 需要传入 OldRelease 与 NewRelease 两个目录，分别包含受信任的 3.1.0 和 3.1.1 程序、安装器与签名清单。历史安装模板位于 [测试夹具](tests/fixtures/setup-3.1.0.nsi)，无需访问维护者的 Git 历史。脚本将目录、快捷方式和卸载登记重定向到测试位置。

## 维护和复用

- 原生适配位于 [native](native/)，通过 Go overlay 叠加到校验后的上游文件。仅改 C# 不会重新生成 Go 引擎。修改原生文件后请运行完整构建。
- NuGet 依赖在 [桌面项目](src/Mobius.csproj) 中。Go 模块由固定的 Magpie 源码锁定。设置 GOMODCACHE 时，许可收集器优先读取本地模块缓存并核验摘要。
- [更新源](src/UpdateSource.txt) 和 [更新公钥](src/UpdateKey.pem) 指向原项目。自行发行分支时应使用自己的仓库、更新身份和签名流程，同时更新根目录公钥。请勿在仓库中存放签名私钥。
- 此源码快照按源码发布准备。未包含维护者的发布凭据、本机发布自动化或已编译组件，不保证不同环境下生成逐字节一致的文件。
