#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$WorkRoot,
      [Parameter(Mandatory)][string]$BuildRoot,
      [Parameter(Mandatory)][string]$Version)
$ErrorActionPreference='Stop'
$intro=@"
伴译 $Version  ·  Telegram 双语阅读

安装到当前 Windows 用户，在桌面和开始菜单创建「伴译」。
程序默认使用随附的 HY 本地模型（约 1.47 GB）。如需 Qwen，可在「引擎与费用」中单独导入约 2.50 GB 的 GGUF 文件。使用 Telegram 需联网，并需要 Microsoft Edge WebView2 运行时。
选择 DeepSeek 并启用后，可见的待译正文会发送给该服务，并使用你自己的 API 账户结算。阅读私密聊天时请用本机翻译。
此应用由 p20030920p 个人维护。Telegram、腾讯及 DeepSeek 未参与、赞助或背书本工具。
本地模型适用以下许可。协议明确排除欧盟、英国和韩国。安装前请阅读并确认适用于你所在地区。

"@
$terms=$intro + [Environment]::NewLine + (Get-Content -Raw -LiteralPath (Join-Path $WorkRoot 'runtime\models\License.txt'))
$rtf=[Text.StringBuilder]::new('{\rtf1\ansi\ansicpg936\deff0{\fonttbl{\f0\fnil\fcharset134 Microsoft YaHei;}{\f1\fnil\fcharset0 Segoe UI;}}\uc1\viewkind4\f0\fs18\sl280\slmult1 ')
foreach ($c in $terms.ToCharArray()) {
    $i=[int]$c
    if ($i -eq 10) { [void]$rtf.Append('\par ') }
    elseif ($i -eq 9) { [void]$rtf.Append('  ') }
    elseif ($i -in 92,123,125) { [void]$rtf.Append('\'+$c) }
    elseif ($i -ge 127) {
        if ($i -gt 32767) { $i-=65536 }
        [void]$rtf.Append('\u'+$i+'?')
    } elseif ($i -ge 32) { [void]$rtf.Append($c) }
}
[void]$rtf.Append('}')
[IO.File]::WriteAllText((Join-Path $BuildRoot 'Terms.rtf'),$rtf.ToString(),[Text.Encoding]::ASCII)

# Draw the setup chrome using the same app mark as the WPF window.
Add-Type -AssemblyName System.Drawing
$mark=[Drawing.Image]::FromFile((Join-Path $WorkRoot '源码\app\Assets\mark.png'))
function Write-BanyiBitmap([string]$Name,[int]$Width,[int]$Height) {
    $image=[Drawing.Bitmap]::new($Width,$Height,[Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $graphics=[Drawing.Graphics]::FromImage($image)
    $graphics.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
    try {
        $graphics.Clear([Drawing.Color]::White)
        if ($Height -gt 100) {
            $box=[Drawing.Rectangle]::new(0,0,153,$Height)
            $panel=[Drawing.Drawing2D.LinearGradientBrush]::new($box,[Drawing.Color]::FromArgb(226,243,255),[Drawing.Color]::FromArgb(214,247,240),70.0)
            $graphics.FillRectangle($panel,$box)
            $panel.Dispose()
            $graphics.DrawImage($mark,37,89,79,79)
            $ink=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(23,55,82))
            $font=[Drawing.Font]::new('Microsoft YaHei UI',22,[Drawing.FontStyle]::Bold,[Drawing.GraphicsUnit]::Pixel)
            $graphics.DrawString('伴译',$font,$ink,50,176)
            $ink.Dispose(); $font.Dispose()
        } else { $graphics.DrawImage($mark,$Width-51,8,41,41) }
        $image.Save((Join-Path $BuildRoot $Name),[Drawing.Imaging.ImageFormat]::Bmp)
    } finally { $graphics.Dispose(); $image.Dispose() }
}
try {
    Write-BanyiBitmap 'Dialog.bmp' 493 312
    Write-BanyiBitmap 'Banner.bmp' 493 58
} finally { $mark.Dispose() }
