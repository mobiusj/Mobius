# Mobius

Windows x64 上的 AI 工作台。你可以用同一份项目配置切换 Codex 和 Claude Code，查看请求耗时、Token 用量和订阅余量，再从上一次中断的地方继续工作。

[使用指南](GUIDE.md) · [从源码构建](BUILDING.md) · [更新日志](CHANGELOG.md) · [场景模板](templates/) · [贡献指南](CONTRIBUTING.md) · [许可证](LICENSE)

![Mobius 首页，左侧为请求趋势，右侧为工作空间和额度，下方是最近项目与资源数量](images/home.png)

## Mobius 3.1.2

资源库推荐卡片显示项目图标，离线时使用内置图标或分类图形。内嵌页面采用圆角边框。在线插件目录默认开启，保留已保存的开关状态，可在「设置 → 外部访问」更改。详见[更新日志](CHANGELOG.md)。

在 [GitHub Releases](https://github.com/mobiusj/Mobius/releases) 选择 Windows x64 版本。通常下载安装包，免安装可选单文件 Mobius.exe。遇到单文件启动失败或白屏，可试用兼容包，全部解压后双击目录内的 Mobius.exe，保留其余文件。兼容版升级需要重新下载完整 ZIP。

最低系统版本为 Windows 10 1809（内部版本 17763）。内嵌网页需要 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。

## 从源码构建

本次提供可自行编译的项目源码和示例。下载仓库的 ZIP，解压到较短的本地路径，按 [构建说明](BUILDING.md) 准备工具。PowerShell 7 终端中，从仓库根目录运行以下命令。

~~~powershell
pwsh -NoProfile -File ./build.ps1 -BuildOnly
~~~

构建成功后，在独立的 Windows 测试环境中打开 `src/bin/Release/net10.0-windows/Mobius.exe`。首次构建会下载固定版本的上游代码、编译依赖和线路组件。源码 ZIP 内不附带预编译程序。无需发布者私钥即可编译和本地运行。

## 在工作台里

| 要做的事 | 从这里开始 |
|---|---|
| 继续项目 | 在 Home 选择最近项目，或到「项目 → 项目空间」绑定目录和客户端。|
| 检查中断 | 打开任务时间线，分别查看回复、工具结果和任务验收。|
| 核对费用 | 在「用量」选择趋势点查看请求，在「费用日历」查看缓存与未计价记录。|
| 查看额度 | 打开「官方订阅」，按账户和计费窗口核对剩余额度、预测和重置时间。|
| 管理资源 | 首页卡片列出 MCP、技能和子代理数量。点击卡片进入资源库。|
| 控制联网 | 在「设置 → 外部访问」选择更新检查，或撤回项目外发和主动测试权限。|

「工作空间」中的蓝紫流体球随时间转动。最小化或离开首页时暂停，可在「设置 → 桌面外观」开启「减少动效」。图中项目、账号和统计来自隔离的演示工作区。

## 数据和隐私

普通启动会读取本机配置并运行本机服务。不同目录的副本仍可能共享同一个 Windows 账户的数据。首次试用请使用测试账户或虚拟机，勿直接接管日常客户端。模型调用、测速和第三方工具可能发送数据或产生费用。屏幕共享前也要检查外部终端、通知和剪贴板。

## 许可与组件

仓库根目录的 [MIT 许可](LICENSE) 适用于本项目中有权按该许可提供的代码。各第三方材料保留原始声明，见 [组件清单](licenses/Components.txt) 与 [第三方说明](THIRD_PARTY.md)。独立线路程序 mihomo 采用 GPLv3。重新分发包含该程序的构建时，需要另行履行对应的许可义务。

[安全报告](SECURITY.md) · [领域术语](GLOSSARY.md) · [设计决策](docs/adr/)
