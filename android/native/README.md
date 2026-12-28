# Android 本地 Qwen 推理库

`libbanyi.so` 在 Android 进程中用 CPU 加载本地 Qwen3 GGUF。模型以只读内存映射方式加载。库中没有网络请求、下载器、云端回退或工具执行功能。初次取得模型、校验文件和切换引擎由应用层负责。

## 接入

应用类为 `com.banyi.reader.QwenEngine`，先调用 `System.loadLibrary("banyi")`。如果开启了 R8，请保留类名和以下四个静态 native 方法名。

```java
static native long openModel(String modelPath, int threads);
static native String translate(long handle, String text, int variant);
static native void cancel(long handle);
static native void closeModel(long handle);
```

- 在工作线程上用应用私有目录内已完成校验的绝对路径打开模型。不要向原生模型解析器传入任意来源的文件。使用 1 至 4 个线程。打开失败返回 0。
- 同一模型串行处理。模式 0 对应 Qwen3-1.7B，1 对应 Qwen3-4B-Instruct-2507，2 对应 Qwen3-0.6B。0 和 2 预填空思考块。1 直接生成译文。切换模型时关闭旧句柄并打开另一文件。
- 每段使用 2048 个 token 的上下文，输入上限 900 个 token，建议应用按句子切分为每段不超过 700 个 UTF-8 字节。拒绝过长输入，取消、失败和输出截断均返回空字符串。只缓存固定系统前缀，不把之前的聊天内容带入后续翻译。
- 消息正文按普通文本分词，不能插入 ChatML 控制标记。译文仍是模型生成的文本，可能误译或偏离指令。展示端请按纯文本处理，避免将生成内容当作 HTML 或命令执行。
- 可从另一线程调用 `cancel`。切换引擎时也需在 Java 层丢弃上一轮已返回但尚未展示的译文。`closeModel` 对已关闭的句柄无操作。进行中的原生调用持有自己的模型引用，结束后释放。
- 将 `android/jniLibs/<ABI>/libbanyi.so` 打包为 `lib/<ABI>/libbanyi.so`。编译目标为 Android API 26，支持 arm64-v8a、x86_64。ELF LOAD 段按 16 KiB 对齐。APK 中直接映射未压缩库时还需用 `zipalign -P 16` 处理，并检查最终 APK。将 `licenses/` 中的声明随应用分发。

## 在 Windows 构建

安装 PowerShell 7、CMake 3.22 或更高版本和 curl.exe。建议安装 7-Zip，未安装时通过 CMake 解压。在当前目录执行以下命令。

```powershell
pwsh -File .\build.ps1
```

首次在独立缓存目录下载并检查 SHA-256。默认目录为 `%LOCALAPPDATA%\BanyiBuild\Qwen-native-b13718`。可用 `-WorkDir` 指定本机可信的短路径。构建脚本复用已经解压的目录，重做干净构建可指定全新的空目录。仅构建手机版时用 `-Abis arm64-v8a`。脚本会覆盖所选 ABI 的输出，去除调试符号并检查导出、动态依赖及页对齐。

| 构建组件 | 固定版本 |
| --- | --- |
| [Android NDK](https://github.com/android/ndk/wiki/Unsupported-Downloads) | r28c，28.2.13676358 |
| [Ninja](https://github.com/ninja-build/ninja/releases/tag/v1.13.2) | 1.13.2 Windows x64 |
| [llama.cpp](https://github.com/ggml-org/llama.cpp/tree/5595b906da7fe0e9b60bdfa70ad657db6ca9e230) | b13718，提交 5595b906da7fe0e9b60bdfa70ad657db6ca9e230 |

上游 ZIP 没有 Git 元数据。CMake 配置期间上游脚本可能输出 `not a git repository`，构建使用固定版本号。静态链接 llama.cpp、ggml CPU 后端和 libc++。构建不依赖桌面 GPU，也不需要模型文件。

## JNI 功能测试

完成构建后，在 Windows 上用 JDK 17、MinGW-w64 g++ 和项目 `runtime/engine` 内匹配的 b13718 CPU DLL 运行。测试脚本把同一份 C++ 源码编译成单独的 Windows JNI 库，用 JVM 检查字符串转换、句柄、模型加载、消息隔离及取消后恢复。测试只使用固定的合成消息，无需 Telegram 登录。Android 设备仍需单独验证运行速度与内存。

```powershell
pwsh -File .\tests\smoke.ps1
pwsh -File .\tests\smoke.ps1 -ModelPath 'C:\models\Qwen3-1.7B-Q4_K_M.gguf' -Variant 0
```

如为构建指定了 `-WorkDir`，测试使用相同参数。不指定模型时仅验证无效文件、错误模型类型及无效句柄。测试用的 Java 类为 `tests/QwenEngine.java.in`，不应编入应用。
