# Mobius · Windows x64

Mobius 是一款桌面 AI 工作台。用它管理本机项目、AI 客户端、模型、官方订阅、技能、MCP 服务和子代理。

[下载最新版](https://github.com/mobiusj/Mobius/releases/latest) · [直接下载单文件版](https://github.com/mobiusj/Mobius/releases/latest/download/Mobius.exe) · **[使用说明](GUIDE.md)** · [场景模板](templates/)

第一次使用？从 [添加第一个项目](GUIDE.md#添加第一个项目) 开始，或先看 [配置账号和模型](GUIDE.md#配置账号和模型)。遇到启动、登录或工具问题时，查看 [常见问题](GUIDE.md#常见问题)。

## Mobius 3.0.0 · Windows x64

从最近项目回到上一次工作。选择项目后，可以在启动前核对目录、客户端、账号和工具，在完成后分别查看模型回复、工具结果与任务验收记录。

### 下载与升级

- **安装版**　下载 `Mobius-3.0.0-Setup-x64.exe`，升级时选择原安装目录。
- **单文件版**　下载 `Mobius.exe`，放到可写目录运行。手动替换前请保存工作，并在托盘菜单中退出旧版。
- 使用 2.2.4 的用户可在「设置 → 关于 Mobius」检查更新。更新源为 `mobiusj/Mobius`。首次迁移时，请核对要导入的设置和客户端接入范围。

支持 Windows 10 1809 及以上 x64 系统，需要 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。程序包含 .NET 桌面运行时。更新清单使用 RSA-PSS 和 SHA-256 签名。两个 EXE 均未加 Windows 发布者签名。

### 主要变化

- 在 Home 添加 Codex 或 Claude Code 项目，按项目保存工作场景、查看环境差异和恢复点。
- 查看订阅额度、重置时间和月费，按客户端分配技能、MCP 服务和子代理。
- 从托盘继续项目、切换隐私模式。在网关查看近期请求、并发、首字响应和故障切换。
- 插件市场、MCP 推荐及技能库保留 Magpie 社区、资源名和仓库的原始署名，方便核对来源。
- 内置独立运行的 mihomo v1.19.35，支持订阅、线路选择和单节点测速。

### 校验和第三方许可

校验文件为 `SHA256SUMS.txt` 和 `SHA256SUMS.txt.sig`，公钥见 [UpdateKey.pem](https://github.com/mobiusj/Mobius/blob/main/UpdateKey.pem)。Mobius 自有程序以闭源二进制分发。原有 MIT 代码与第三方组件保留各自的授权和版权声明，详见 [Third-Party-Notices.zip](https://github.com/mobiusj/Mobius/releases/download/v3.0.0/Third-Party-Notices.zip)。

mihomo 按 GPLv3 分发。请同时下载 [对应源码](https://github.com/mobiusj/Mobius/releases/download/v3.0.0/mihomo-v1.19.35.zip) 和 [依赖源码及构建材料](https://github.com/mobiusj/Mobius/releases/download/v3.0.0/mihomo-v1.19.35-build.zip)。构建说明见构建材料内的 README.md。

### 第一次继续项目

1. 确认能在终端启动 Codex 或 Claude Code。打开「Home → 最近项目 → 添加项目」，选择客户端，点击「选择目录 → 保存项目」。
2. 点击「继续项目」，在打开的终端确认工作目录并提交任务。使用官方订阅或自定义 API 时，可按需[配置账号和模型](GUIDE.md#配置账号和模型)。
3. 回到 Home 查看「本次任务」。核实回复和交付物后，点击「验收任务 → 确认完成」。[跟着示例完成第一次验收](GUIDE.md#完成第一次任务验收)

程序默认在启动时和运行期间每 12 小时向 GitHub 查询正式版本，可在「设置 → 关于 Mobius」关闭。分享资源前请检查名称、正文和附件中涉及的个人信息。

[组件清单](licenses/Components.txt) · [许可目录](licenses/) · [更新验证公钥](UpdateKey.pem)
