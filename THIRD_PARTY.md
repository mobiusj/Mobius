# 授权和第三方组件

[MIT 许可](LICENSE) 保留原始版权声明。依赖、第三方清单及其所含的引用代码受各自许可约束。项目的开源许可不替代其他权利人的授权。

| 来源 | 在 Mobius 中的用途 | 许可与版本 |
|---|---|---|
| [Magpie](https://github.com/yetone/magpie/tree/v0.1.6649) | 工作区内核与内嵌资源，构建时应用本地适配 | [MIT](licenses/magpie.txt) · [依赖](licenses/Magpie-Dependencies.txt) |
| [CC Switch](https://github.com/farion1231/cc-switch/tree/v4.0.56) | 构建时生成客户端预设 | [MIT](licenses/cc-switch.txt) |
| [mihomo](https://github.com/MetaCubeX/mihomo/tree/v1.19.35) | 单独进程运行的线路组件 | [GPLv3](licenses/mihomo.txt) |
| Go 及模块 | 原生引擎 | [工具链](licenses/Go.txt) · [模块](licenses/Go-Modules.txt) · [声明](licenses/Go-Notices.txt) · [附加许可](licenses/Additional-Notices.txt) |
| [YamlDotNet](https://github.com/aaubry/YamlDotNet) | YAML 读写 | [许可](licenses/YamlDotNet.txt) |
| .NET Desktop、WebView2、NSIS | 桌面、内嵌网页、安装器 | [构建组件](licenses/Components.txt) · [NSIS](licenses/NSIS.txt) · [运行时声明](docs/runtime-notices/) |

## 源码发布范围

此快照含桌面、原生适配层、安装脚本、测试和构建工具，不包含上述独立程序、供应商的用户配置或签名私钥。上游版本、提交和摘要在 [pins](pins/) 中。首次构建会下载相应依赖。运行时和部分构建工具的声明由本地打包脚本一并收集。

## 分发构建产物前

请针对实际发布的文件核对版权声明、修改情况、源码提供方式以及构建和安装所需的材料。仅发布本项目源代码不会自动解决第三方二进制的分发要求。

- mihomo 的二进制分发需要考虑对应源码、必要的依赖和构建材料，并核对 GPLv3 的适用条件。
- [Wintun](https://www.wintun.net/) 的预编译 DLL 和源代码适用不同许可。请核对实际版本的预编译许可第 3(d) 条及其他条件。
- [EasyTier](https://github.com/EasyTier/EasyTier/pull/2754) 的公开合并源树和嵌入 WASM 可以对照。构建记录引用的原始提交尚未取得，分发包含该组件的二进制前需进一步核实完整对应源码。不可将原始和合并后的提交直接视为同一版本。
- [chacha](https://github.com/MetaCubeX/chacha/commit/7b981d42c3baca5a004e7b0ecfb9b67ee20e583a) 后续补充了 MIT 声明，子目录保留各自声明。
