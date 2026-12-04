<#
.SYNOPSIS
    导出像素隔离静态断言：导出服务不得引用 UI 主题、亚克力服务或 TopLevel 透明 API。

.DESCRIPTION
    验收依据（tasks.md 6.4；spec §5.7.4 / §7.10 / AC10；design §2.6.4）：
    导出管线必须与 UI 材质/窗口透明完全隔离，保证「亚克力开/关」不会改变导出位图。
    本脚本扫描 ImgLib.UI/Services/Export/**/*.cs，禁止出现：
      - Themes/ 目录引用
      - Services.Acrylic 命名空间（亚克力服务）
      - TopLevel / TransparencyLevel / BackdropEffect（窗口透明 API）
      - Avalonia.Controls / Avalonia.Media（UI 控件/渲染类型）

.PARAMETER Root
    仓库根目录，缺省根据脚本位置向上两级推断。

.NOTES
    退出码：0 = 通过；1 = 违规。
#>
[CmdletBinding()]
param(
    [Parameter()]
    [string]$Root
)

$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -ne 'Core') {
    throw '请使用 pwsh（PowerShell 7+）运行本脚本。'
}

if ([string]::IsNullOrWhiteSpace($Root)) {
    $repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
}
else {
    $repositoryRoot = [System.IO.Path]::GetFullPath($Root)
}

$exportRoot = Join-Path $repositoryRoot 'ImgLib.UI\Services\Export'
if (-not [System.IO.Directory]::Exists($exportRoot)) {
    throw "未找到导出服务目录：$exportRoot"
}

# 禁止引用模式（正则，大小写不敏感）。这些命名/类型一旦出现在导出层，即意味着 UI 材质耦合。
$forbiddenPatterns = @(
    @{ Pattern = 'Themes[\\/]'; Description = '主题目录引用（Themes/）' },
    @{ Pattern = 'Services\.Acrylic'; Description = '亚克力服务命名空间（Services.Acrylic）' },
    @{ Pattern = '\bTopLevel\b'; Description = 'TopLevel 类型' },
    @{ Pattern = 'TransparencyLevel'; Description = 'TransparencyLevel 透明 API' },
    @{ Pattern = 'BackdropEffect'; Description = 'BackdropEffect 模糊 API' },
    @{ Pattern = 'Avalonia\.Controls'; Description = 'Avalonia.Controls 控件类型' },
    @{ Pattern = 'Avalonia\.Media'; Description = 'Avalonia.Media 渲染类型' }
)

$failures = [System.Collections.Generic.List[string]]::new()
$files = Get-ChildItem -LiteralPath $exportRoot -Recurse -File -Filter '*.cs' |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }

if (-not $files -or @($files).Count -eq 0) {
    Write-Host "未在 $exportRoot 找到导出服务源文件。" -ForegroundColor Red
    exit 1
}

foreach ($file in $files) {
    $relative = [System.IO.Path]::GetRelativePath($repositoryRoot, $file.FullName).Replace('\', '/')
    $content = [System.IO.File]::ReadAllText($file.FullName)
    foreach ($rule in $forbiddenPatterns) {
        if ($content -match $rule.Pattern) {
            $failures.Add("$relative 引用了禁止项：$($rule.Description)（匹配 $($rule.Pattern)）")
        }
    }
}

Write-Host '导出像素隔离静态断言（Services/Export 禁止 UI/亚克力/TopLevel 引用）：' -ForegroundColor Cyan
Write-Host ("  扫描文件 {0} 个" -f @($files).Count)

if ($failures.Count -gt 0) {
    Write-Host '导出像素隔离断言失败：' -ForegroundColor Red
    foreach ($failure in $failures) {
        Write-Host " - $failure" -ForegroundColor Red
    }
    exit 1
}

Write-Host '导出像素隔离断言通过：导出服务未引用 Themes/、Services.Acrylic、TopLevel/TransparencyLevel/BackdropEffect 及 Avalonia UI 类型。' -ForegroundColor Green
exit 0
