# 伴译 1.1.0 小型安装引导程序

使用 64 位 Windows 和 .NET Framework 4.8。程序不会在启动时联网。可选择以下任一方式。

- 点击「选择本机文件并安装」，选择官方原始的 `HY-MT1.5-1.8B-Q6_K.gguf`。已有便携版的用户可在 `runtime\models` 找到。
- 点击「从 Hugging Face 下载并安装」才会下载约 1.47 GB 的模型。请先确认 [模型许可](https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF/blob/265b2e615a7dc9b06c435dc878829ad99a512ba2/License.txt) 的地域和使用要求。网络不通时请选择本机文件。

程序将模型和内嵌安装资源还原为完整 Windows MSI，逐次检验模型和 MSI 的 SHA-256。通过后才启动 Windows Installer。准备阶段按当前用户在 `%LOCALAPPDATA%\BanyiInstaller\1.1.0` 下创建唯一的临时目录。会保留还原完成的 MSI 供修复使用，不改动用户选择的 GGUF。未对程序做商业代码签名。

## 构建

需要 64 位 Python 3、Windows .NET Framework 4.8 C# 编译器与 PowerShell 7.2+。将本目录中的 `Bootstrap.cs`、`Window.cs`、`make_patch.py`、`Build-Online.ps1` 放入同一目录。在仓库根目录下将路径按实际位置调整后执行。

```powershell
.\packaging\online\Build-Online.ps1 -Installer '.\dist\Banyi-1.1.0-win-x64.msi' -Model '.\runtime\models\HY-MT1.5-1.8B-Q6_K.gguf' -Icon '.\源码\app\Assets\Banyi.ico'
```

构建脚本读取经过核准的完整 MSI，解析复合文档扇区及未压缩模型 CAB，将模型内容提取为引用，压缩其他安装数据。新版本或重新打包后，原 MSI 的元数据和哈希可能改变。请复核新的 MSI 与模型，再同步更新脚本和 C# 中锁定的 SHA-256 及长度。产物 `package.gz` 为构建中间文件，请勿提交源码仓库。

## 离线检查

```powershell
$process = Start-Process -FilePath '.\Banyi-1.1.0-win-x64-online.exe' -ArgumentList '--self-test "D:\Models\HY-MT1.5-1.8B-Q6_K.gguf" "D:\Temp\restored.msi"' -WindowStyle Hidden -Wait -PassThru
$process.ExitCode
```

自检时不连接网络、不打开安装向导。可省略生成文件路径以仅在内存中校验。指定路径时使用 CreateNew，拒绝覆盖现有文件。退出码 0 表示校验通过，2 表示参数有误，3 表示模型或安装数据不匹配，4 表示文件读写失败，5 表示其他异常。若要核对生成文件，请使用 `Get-FileHash`。

- 原始 MSI 的 SHA-256 为 `4b78bda4bc731fc957b6418032ecf2509570fe023fac8d02b4652ce9d8d52cb1`。
- 模型的 SHA-256 为 `c3819200ab9a79cb29b9a05ce8920e2eb01ae7ce520094fc5b57356494f3c641`。
