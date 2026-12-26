# 伴译 1.1.0 · 离线安装包

[直接下载 MSI](https://github.com/p20030920p/telegram-banyi/releases/download/v1.1.0/Banyi-1.1.0-win-x64.msi) · [分卷下载和使用说明](../../README.md#分卷安装)

Windows 完整包有 1,550,688,256 字节。8 个分卷按原文件顺序切分，前七卷各 201,326,592 字节，最后一卷为 141,402,112 字节。单文件、分卷合并以及小型安装程序还原的 MSI 应当有相同的 SHA-256。

```text
4b78bda4bc731fc957b6418032ecf2509570fe023fac8d02b4652ce9d8d52cb1  Banyi-1.1.0-win-x64.msi
ec725eadeeb6f6d14c34dc7cbb4823576fc5153908a1346de8aa1b14fce2e66e  Banyi-1.1.0-Join.exe
```

如果电脑上已有 7-Zip，也可以在包含全部分卷的文件夹中运行下面的 PowerShell 命令。第二条命令输出的哈希应与上方的 MSI 一致。

```powershell
& "$env:ProgramFiles\7-Zip\7z.exe" x -tsplit .\Banyi-1.1.0-win-x64.msi.001 -aos
Get-FileHash -LiteralPath .\Banyi-1.1.0-win-x64.msi -Algorithm SHA256
```

## 合并工具

从仓库根目录编译合并工具。需要 Windows x64 和 .NET Framework 4.8。自检只读分卷，不启动安装程序。重新编译后的程序哈希可能与上方发布文件不同。

```powershell
.\packaging\offline\Build-Join.ps1 -Icon .\源码\app\Assets\Banyi.ico -OutputDirectory .\dist\offline
$test = Start-Process -FilePath .\dist\offline\Banyi-1.1.0-Join.exe -ArgumentList '--self-test' -WindowStyle Hidden -PassThru -Wait
$test.ExitCode
```

退出码 0 表示成功，3 表示缺卷，4 表示分卷大小或属性异常，5 表示分卷校验不通过，6 表示完整文件校验不通过。双击运行会在工具所在目录生成 MSI，拒绝覆盖已有目标，保留原始分卷。

## 发布过程

本目录还保留了针对 1.1.0 固定版本的还原脚本和手动发布配置样例。脚本使用 Python 3.11 以上版本。还原程序只读取已校验的安装程序内嵌数据，全程不执行该 Windows 程序。发布前先验证仓库身份和私有状态，再核对已有小型安装程序、腾讯官方模型与分卷清单。完成后将每项文件的 SHA-256 与 GitHub 返回的摘要比较。配置样例存放在本目录，不会自行触发工作流。
