<#
.SYNOPSIS
    采集 B4 亚克力视图的真机 GUI 截图基线（写入 tests/Baselines/Acrylic/）。

.DESCRIPTION
    用途（tasks.md 5.12；design §2.7.7）：为 B4 接入亚克力的主要视图提供视觉基线。
    说明：
    - 本脚本需在具备交互桌面的 Windows 会话中运行；CI/无桌面环境请勿依赖本脚本结果；
    - 仅截取 ImgLib 主窗口矩形区域（不截整屏），保存为 PNG；
    - Headless 无法捕获真实 Backdrop 模糊，真实观感以本脚本产出的桌面截图为人工复核依据。

.PARAMETER OutputDirectory
    截图输出目录，缺省 tests/Baselines/Acrylic。
#>
[CmdletBinding()]
param(
    [Parameter()]
    [string]$OutputDirectory,

    [Parameter()]
    [switch]$UsePrintWindow
)

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repositoryRoot 'tests\Baselines\Acrylic'
}
if (-not [System.IO.Directory]::Exists($OutputDirectory)) {
    [System.IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
}

$exePath = Join-Path $repositoryRoot 'ImgLib.UI\bin\Release\net10.0\ImgLib.UI.exe'
if (-not [System.IO.File]::Exists($exePath)) {
    throw "未找到 Release 主程序：$exePath，请先执行 dotnet build ImgLib.sln -c Release。"
}

Add-Type -AssemblyName System.Drawing

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Win32Capture {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
}
"@

$process = Start-Process -FilePath $exePath -PassThru
try {
    # 等待主窗口句柄就绪（最多约 15 秒）。
    $handle = [IntPtr]::Zero
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            $handle = $process.MainWindowHandle
            break
        }
    }

    if ($handle -eq [IntPtr]::Zero) {
        throw '未获取到主窗口句柄：可能无交互桌面会话，或程序启动失败。'
    }

    [void][Win32Capture]::SetForegroundWindow($handle)
    Start-Sleep -Milliseconds 800

    $rect = New-Object Win32Capture+RECT
    if (-not [Win32Capture]::GetWindowRect($handle, [ref]$rect)) {
        throw 'GetWindowRect 失败，无法确定窗口区域。'
    }

    $width = $rect.Right - $rect.Left
    $height = $rect.Bottom - $rect.Top
    if ($width -le 0 -or $height -le 0) {
        throw "窗口尺寸无效：${width}x${height}"
    }

    $bitmap = New-Object System.Drawing.Bitmap($width, $height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        if ($UsePrintWindow) {
            # PrintWindow 只能拿到客户端绘制内容，无法捕获 DWM 合成后的 Mica/Acrylic 背景，
            # 仅在无需验证真实材质时使用。
            $hdc = $graphics.GetHdc()
            try {
                $printed = [Win32Capture]::PrintWindow($handle, $hdc, 2)
            }
            finally {
                $graphics.ReleaseHdc($hdc)
            }

            if (-not $printed) {
                [void][Win32Capture]::SetForegroundWindow($handle)
                Start-Sleep -Milliseconds 400
                $graphics.CopyFromScreen($rect.Left, $rect.Top, 0, 0, $bitmap.Size)
            }
        }
        else {
            # 默认使用屏幕像素：这是验证亚克力/Mica 真实合成效果的可靠方式。
            # 先临时置顶 + 激活，确保不会被浏览器/终端窗口遮挡；截屏后恢复普通层级。
            [void][Win32Capture]::ShowWindow($handle, 9)
            [void][Win32Capture]::SetWindowPos($handle, [IntPtr](-1), 0, 0, 0, 0, 0x0002 -bor 0x0001 -bor 0x0040)
            $shell = New-Object -ComObject WScript.Shell
            [void]$shell.AppActivate($process.Id)
            [void][Win32Capture]::SetForegroundWindow($handle)
            Start-Sleep -Milliseconds 900
            $graphics.CopyFromScreen($rect.Left, $rect.Top, 0, 0, $bitmap.Size)
            [void][Win32Capture]::SetWindowPos($handle, [IntPtr](-2), 0, 0, 0, 0, 0x0002 -bor 0x0001)
        }
    }
    finally {
        $graphics.Dispose()
    }

    $outputPath = Join-Path $OutputDirectory 'mainwindow-light.png'
    $bitmap.Save($outputPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()

    Write-Host "已保存主窗口截图：$outputPath（${width}x${height}）" -ForegroundColor Green
}
finally {
    if (-not $process.HasExited) {
        $process.Kill()
        $process.WaitForExit(5000) | Out-Null
    }
}
