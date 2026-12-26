# 伴译 · Telegram 双语阅读

在独立的 Windows 窗口中使用 Telegram 官方网页版。进入会话后，外语正文下方自动显示简体中文。新消息、编辑和向上翻看的历史消息会陆续翻译。

**[下载完整离线安装包 · Windows x64 · 1.55 GB](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64.msi)**　·　[分卷与校验值](https://github.com/p20030920p/telegram-banyi/releases/tag/v1.1.0)　·　[小型安装程序 · 74 MB](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64-online.exe)　·　[使用说明](docs/使用说明.txt)

![伴译界面，示例消息来自内置试译页](docs/试译预览.png)

## 安装和打开

1. 登录有权限的 GitHub 账号，下载完整离线包 `Banyi-1.1.0-win-x64.msi`，内含本机翻译模型和 .NET 桌面运行时。单文件下载不稳定时可使用[分卷安装](#分卷安装)。GitHub 的源码压缩包只用于开发。
2. 在 64 位 Windows 10 或 11 上双击安装。安装程序使用当前 Windows 用户的个人目录。首次运行前请确认系统已有 [Microsoft Edge WebView2](https://developer.microsoft.com/microsoft-edge/webview2/)。此个人版本没有商业签名，可对照同一版本中附带的 SHA-256 校验值。
3. 从开始菜单或桌面打开「伴译」。登录后进入聊天、群组或频道。点击「自动翻译」或用 `Ctrl + Shift + T` 切换双语显示。「本地试译」无需登录，不使用付费接口。
4. 如果原来用的是便携版，请先退出旧窗口再启动安装版。同一 Windows 用户会沿用原有网页登录会话和翻译设置。卸载可从 Windows 的「已安装的应用」执行，会保留用户数据。若要退出账号及移除已保存的密钥，请在卸载前分别在 Telegram 和伴译中执行。

## 分卷安装

单文件下载中断时，可按需重下个别分卷。合并工具适用于 Windows x64 和 .NET Framework 4.8。

1. 下载 [合并工具](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-Join.exe) 和下方全部 8 个分卷，放在同一个本机文件夹内，保留原始文件名。合并前至少留出 1.56 GB 空间。
2. 双击 `Banyi-1.1.0-Join.exe`。它会离线核对每卷、合并文件，再次校验写入磁盘的 MSI。如果提示某卷损坏，只需重新下载该卷。
3. 看到「校验通过」后，双击同一文件夹里的 `Banyi-1.1.0-win-x64.msi` 安装。已有同名文件时工具不会覆盖。合并工具和分卷可留作备份。

[第 1 卷](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64.msi.001) · [第 2 卷](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64.msi.002) · [第 3 卷](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64.msi.003) · [第 4 卷](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64.msi.004) · [第 5 卷](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64.msi.005) · [第 6 卷](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64.msi.006) · [第 7 卷](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64.msi.007) · [第 8 卷](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64.msi.008)

[分卷及完整包 SHA-256](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/SHA256-OFFLINE.txt) · [合并工具源码与验证方法](packaging/offline/README.md)

也可以使用 [小型安装程序](packaging/online/README.md) 选取已有模型或从 Hugging Face 获取模型。三种方式最终使用相同的完整 MSI。

## 翻译和费用

| 引擎 | 用途 | 数据和费用 |
| --- | --- | --- |
| 本机翻译 | 普通聊天或私密内容 | 默认启用，本地推理，无 API 费 |
| DeepSeek Flash | 日常群聊 | 可见的待译正文提交至 DeepSeek，按量收费 |
| DeepSeek Pro | 术语和难句 | 同样按量收费，单价更高 |

在「引擎与费用」中选择模型和风格，粘贴自己的 [API Key](https://platform.deepseek.com/api_keys)，查询余额并确认授权。勾选记住密钥时使用当前 Windows 用户的 DPAPI 加密。否则密钥仅用于本次运行。「试译一句（计费）」会提交一条内置示例，独立于聊天翻译。

每次响应后根据输入、输出和缓存 Token 更新人民币估算。默认每日预算 1 元，按北京时间分日。预算不足时暂停新增付费请求。最小化后暂停新的云端聊天翻译，已发出的请求可能继续计费。费率为 2026 年 12 月 26 日核对的快照，结算以 [DeepSeek 官方账单](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/) 为准。

![引擎与费用](docs/DeepSeek设置.png)

## 范围和隐私

- 只翻译已打开对话的可见正文和文字说明。不会自动发消息或主动抓取整段历史。图片中的文字、语音和视频不在翻译范围内。
- 云端模式按消息提交，正文可能包含个人信息。敏感内容过滤无法覆盖所有情况。请在进入私密聊天前切回本机或暂停翻译。
- 账号会话、API 配置和费用记录在用户自己的 `%LOCALAPPDATA%\Banyi` 下。仓库和安装包均不包含这些数据。
- 翻译可能失误，时间、数字和专有名词请核对原文。网页结构变化后可能需要更新适配。

## 从源码构建

需要 Windows x64、PowerShell 7.2+、.NET 10 SDK、x86_64 MinGW g++ 和 WebView2。首次构建需要访问 GitHub、Hugging Face 和 NuGet。请先阅读 [本机模型许可](runtime/models/License.txt)，并确认符合使用地域和用途要求。模型许可明确排除欧盟、英国和韩国。

在仓库根目录执行以下命令。下载的运行库和模型会按 [固定清单](packaging/runtime.lock.json) 验证 SHA-256。打包脚本将 WiX 4.0.6 安装到本地构建目录，不需要全局安装。

```powershell
.\packaging\Prepare-Runtime.ps1
.\源码\Build.ps1 -Verify
.\packaging\Make-Installer.ps1
```

若已下载依赖，可向第一步传入 `-LlamaArchive` 和 `-LocalModel` 两个文件路径。第二步的 `-OfflineTest` 选项可替代 `-Verify` 来跳过连接 Telegram。测试使用隔离配置与模拟 DeepSeek 接口，不需要实际账户或余额。安装包和校验值写入 `dist`，不进入 Git 历史。

详见 [开发说明](源码/开发说明.md) 和 [自检记录](源码/tests/window.log)。本仓库为个人私有项目。第三方组件的许可及声明随安装包提供，见 [runtime](runtime)。本应用与 Telegram、腾讯及 DeepSeek 无隶属关系，未获三者赞助或背书。
