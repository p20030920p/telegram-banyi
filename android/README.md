# 伴译 Android 1.2.0

在手机独立窗口中使用 Telegram 官方网页版，原文字下方自动显示简体中文。支持 Android 8.0 及以上的 arm64-v8a 或 x86_64 设备。请保持 Android 系统 WebView 为较新版本。此工具独立于 Telegram 官方客户端，适合阅读文字消息。

## 选择一个 APK

| 安装文件 | 适合场景 |
| --- | --- |
| [双模型版，约 1.52 GB](https://github.com/p20030920p/telegram-banyi/releases/download/v1.2.0/Banyi-1.2.0-Android.apk) | 推荐。内置 Qwen3 1.7B 和 0.6B，安装后不用下载权重 |
| [省空间版，约 408 MB](https://github.com/p20030920p/telegram-banyi/releases/download/v1.2.0/Banyi-1.2.0-Android-0.6B.apk) | 内置 Qwen3 0.6B，可另外导入 1.7B |
| [手动导入版，约 11 MB](https://github.com/p20030920p/telegram-banyi/releases/download/v1.2.0/Banyi-1.2.0-Android-Import.apk) | 不含模型，适合已有 GGUF 文件或只使用 DeepSeek 的用户 |

三个版本共用包名和签名，只需安装一个。安装文件可按[发布清单](https://github.com/p20030920p/telegram-banyi/releases/download/v1.2.0/Banyi-1.2.0-SHA256.txt)核对。Android 安装程序可能会要求允许当前文件管理器安装应用。

## 首次使用

1. 在手机上打开 APK 完成安装。模型首次使用时从 APK 复制到应用私有目录并验证 SHA-256。双模型版建议在下载前预留约 5 GB 存储空间。两个模型分别占约 1.11 GB 和 397 MB，按需准备。
2. 打开伴译，先看「试译对话」。这里使用内置例句，断网可用。双模型版在系统报告总内存不超过 4 GiB 时优先选 0.6B，其他情况默认 1.7B。手动选择的模型会记住。
3. 点右上角「进入聊天」，在 Telegram 官方网页完成登录。收发消息需要联网。右上角「选项」可以切换 Telegram A / K。部分旧版 WebView 在 Web K 上会出现兼容性提示，可切回 A。
4. 保持顶部自动翻译开关开启。查看已加载的聊天正文，向上滚动时会继续翻译。不会代发消息。图片内文字、语音、视频、隐藏剧透和代码不翻译。对时间、金额、俚语和复杂否定句请核对原文。
5. 点顶部模型名切换。手机本地 Qwen 通过 llama.cpp 在 CPU 上运行，不需要电脑、千问 API 或其他推理服务器。速度取决于手机性能，首次加载可能较慢。应用进入后台后暂停新翻译。退出 Telegram 账号请在 Telegram 网页内操作或用已有客户端的「设备」终止此会话。

<img src="../docs/安卓试译.png" width="300" alt="断网时本机试译"> <img src="../docs/安卓模型.png" width="300" alt="切换引擎">

## 可选的联网翻译

点顶部模型名，选「DeepSeek」，填写自己的 API Key，选 Flash 或 Pro，设置每日预算并确认后启用。启用后才会把可见的待译正文提交给 DeepSeek。常见验证码和密钥会被过滤，但无法识别所有敏感消息，私密聊天请切回 Qwen。首次默认预算为每天 1 元。每次响应按实际用量更新预估，按北京时间分日。已发出的请求仍可能计费，结算以 [DeepSeek 账单](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/) 为准。可选用 Android Keystore 加密保存密钥，未勾选时只在本次运行使用。离线试译始终使用本机模型，不会触发付费接口。

## 手动导入

点顶部模型名，选择「导入 GGUF」旁的模型，按提示在系统文件选择器中选取对应文件。4B 占用较多内存，建议优先试用 1.7B。只有以下固定版本能通过校验。

- [Qwen3 1.7B Q4_K_M](https://huggingface.co/unsloth/Qwen3-1.7B-GGUF/resolve/d7f544eead698dbd1f15126ef60b45a1e1933222/Qwen3-1.7B-Q4_K_M.gguf)
- [Qwen3 0.6B Q4_K_M](https://huggingface.co/unsloth/Qwen3-0.6B-GGUF/resolve/50968a4468ef4233ed78cd7c3de230dd1d61a56b/Qwen3-0.6B-Q4_K_M.gguf)
- [Qwen3 4B Instruct 2507 Q4_K_M](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/a06e946bb6b655725eafa393f4a9745d460374c9/Qwen3-4B-Instruct-2507-Q4_K_M.gguf)

## 开发与验证

使用 Windows、PowerShell 7.2+、JDK 17、Python 3.12 和 [原生模块工具链](native/README.md)。按 Android SDK 的标准目录安装 API 36 和 Build Tools 36.0.0，或将官方压缩包解压到同一目录。先构建原生库，再执行以下命令。

```powershell
.\native\build.ps1
.\build.ps1 -SdkRoot C:\sdk -Output C:\out\Banyi.apk -ModelPath 'C:\models\Qwen3-1.7B-Q4_K_M.gguf','C:\models\Qwen3-0.6B-Q4_K_M.gguf'
```

省略 `-ModelPath` 可构建手动导入版。签名材料只保存在本机 `%LOCALAPPDATA%\BanyiSigning`，由当前 Windows 用户的 DPAPI 保护。自行构建将使用自己的签名。不要上传私钥或加密口令文件。

在 Android 14 x86_64 模拟器上断网测试了双模型版的冷启动、模型切换和气泡译文。联网测试到 Telegram 登录页为止。未使用私人对话、真实 DeepSeek 密钥或真机。原生库通过双架构 16 KB 对齐检查，打包后验证 v2/v3 签名、文件哈希和模型对齐。
