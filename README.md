# Mobius · Windows x64

Mobius 是一款桌面 AI 工作台，用于管理客户端、模型、订阅额度、Skills、MCP 服务和子代理。此仓库提供 Windows 安装包、更新和第三方许可资料。

## 下载和更新

打开[最新正式版](https://github.com/mobiusj/Mobius/releases/latest)，在 Assets 中选择文件名含 Setup-x64 的安装程序，或下载单文件版 [Mobius.exe](https://github.com/mobiusj/Mobius/releases/latest/download/Mobius.exe)。系统需要 Windows 10 1809 或更高版本和 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。

Mobius 2.2.4 已预置本仓库作为更新源。程序默认在启动时及运行期间每 12 小时向 GitHub 查询最新正式版。可在「设置 → 关于 Mobius」手动检查或关闭自动检查。如果此前更改过更新源，请在同一页面将地址设为 `mobiusj/Mobius` 并保存。

收到托盘提醒后，保存工作，点击「下载并更新」。程序会验证发布签名、文件哈希和版本号，退出并重启。使用管理员权限或安装目录无法写入时，请退出托盘程序后运行新版安装包。也可登录 GitHub，选择 **Watch → Custom → Releases** 订阅通知。

## 可选线路功能

需要线路功能时，在「Clash 线路」打开上游下载页，下载 [mihomo v1.19.33](https://github.com/MetaCubeX/mihomo/releases/tag/v1.19.33) 的 mihomo-windows-amd64-v1-v1.19.33.zip。解压后点击「选择内核」，选择其中的 EXE。升级自 2.2.3 的用户也需完成此步骤。

## 版权和许可

Mobius 以二进制形式分发。第三方组件和原有代码的许可与版权声明分别适用于其覆盖的部分。详见[组件清单](licenses/Components.txt)、[许可目录](licenses/)和每个版本的 Third-Party-Notices.zip。软件内也可通过「设置 → 关于 Mobius → 第三方开源许可」查阅。

[更新验证公钥](UpdateKey.pem)用于校验 SHA256SUMS.txt.sig。发布签名采用 RSA-PSS 和 SHA-256。
