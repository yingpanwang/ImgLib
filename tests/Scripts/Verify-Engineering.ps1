[CmdletBinding()]
param(
    [Parameter()]
    [string]$Configuration = 'Release',

    # 默认只做快速的静态配置校验；加 -RunDotnetChecks 额外执行还原、格式、构建和测试。
    [Parameter()]
    [switch]$RunDotnetChecks
)

$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -ne 'Core') {
    throw '请使用 pwsh 运行本脚本；Windows PowerShell 5.x 无法正确加载 .NET 8 项目。'
}

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$failures = [System.Collections.Generic.List[string]]::new()

function Add-Failure {
    param([Parameter(Mandatory)][string]$Message)
    $script:failures.Add($Message)
}

function Test-RequiredFile {
    param([Parameter(Mandatory)][string]$RelativePath)
    $path = Join-Path $repositoryRoot $RelativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        Add-Failure "缺少必需文件：$RelativePath"
        return $null
    }

    return [System.IO.File]::ReadAllText($path)
}

function Test-Contains {
    param(
        [Parameter(Mandatory)][string]$Text,
        [Parameter(Mandatory)][string]$Pattern,
        [Parameter(Mandatory)][string]$Description
    )

    if ($Text -notmatch $Pattern) {
        Add-Failure "未满足：$Description"
    }
}

function Test-NotContains {
    param(
        [Parameter(Mandatory)][string]$Text,
        [Parameter(Mandatory)][string]$Pattern,
        [Parameter(Mandatory)][string]$Description
    )

    if ($Text -match $Pattern) {
        Add-Failure "不应出现但出现了：$Description"
    }
}

# ── 1. .editorconfig 与 Directory.Build.props ──
$editorConfig = Test-RequiredFile '.editorconfig'
if ($null -ne $editorConfig) {
    Test-Contains $editorConfig '(?m)^\s*root\s*=\s*true\s*$' '.editorconfig 必须声明 root = true'
    Test-Contains $editorConfig 'indent_style\s*=\s*space' '.editorconfig 必须声明缩进风格'
    Test-Contains $editorConfig 'indent_size\s*=\s*4' '.editorconfig 必须声明 4 空格缩进'
}

$buildProps = Test-RequiredFile 'Directory.Build.props'
if ($null -ne $buildProps) {
    Test-Contains $buildProps '<TargetFramework>net8\.0</TargetFramework>' 'Directory.Build.props 必须集中 net8.0 目标框架'
    Test-Contains $buildProps '<Nullable>enable</Nullable>' 'Directory.Build.props 必须集中 Nullable=enable'
    Test-Contains $buildProps '<LangVersion>[^<]+</LangVersion>' 'Directory.Build.props 必须集中 LangVersion'
    Test-NotContains $buildProps '<PublishAot>|<TrimMode>|<JsonSerializerIsReflectionEnabledByDefault>' 'Directory.Build.props 不得改变 AOT/裁剪/JSON 发布语义'
}

# ── 2. 项目文件：目标框架集中在 props，RID 仍保留在项目级 ──
$projectFiles = @(
    'ImgLib\ImgLib.csproj',
    'ImgLib.UI\ImgLib.UI.csproj',
    'tests\ImgLib.Tests\ImgLib.Tests.csproj',
    'tests\ImgLib.UI.Tests\ImgLib.UI.Tests.csproj'
)

foreach ($projectFile in $projectFiles) {
    $text = Test-RequiredFile $projectFile
    if ($null -eq $text) {
        continue
    }

    # 若项目自身覆盖 TargetFramework，也必须是 net8.0，避免改变目标框架。
    $frameworkMatches = [System.Text.RegularExpressions.Regex]::Matches(
        $text,
        '<TargetFramework>([^<]+)</TargetFramework>')
    foreach ($match in $frameworkMatches) {
        if ($match.Groups[1].Value -ne 'net8.0') {
            Add-Failure "$projectFile 的 TargetFramework 必须是 net8.0，实际为 $($match.Groups[1].Value)"
        }
    }

    Test-Contains $text '<RuntimeIdentifiers>win-x64;osx-arm64</RuntimeIdentifiers>' "$projectFile 必须保留发布 RID（win-x64;osx-arm64）"
}

# ── 3. CI 四发布参数保持不变（不修改 workflow，只校验） ──
$workflow = Test-RequiredFile '.github\workflows\build.yml'
if ($null -ne $workflow) {
    foreach ($matrixName in @('win-x64-framework', 'osx-arm64-framework', 'win-x64-aot', 'osx-arm64-aot')) {
        $matrixPattern = [System.Text.RegularExpressions.Regex]::Escape($matrixName)
        Test-Contains $workflow $matrixPattern "CI 发布矩阵必须保留 $matrixName"
    }

    Test-Contains $workflow 'PublishAot=true' 'CI AOT 发布必须保留 PublishAot=true'
    Test-Contains $workflow 'TrimMode=partial' 'CI AOT 发布必须保留 TrimMode=partial'
    Test-Contains $workflow 'JsonSerializerIsReflectionEnabledByDefault=false' 'CI 必须保持 AOT 不启用反射式 JSON'
}

# ── 4. 仓库不得残留具体开发者本机绝对路径 ──
$sourceRoots = @('ImgLib', 'ImgLib.UI', 'tests')
foreach ($sourceRoot in $sourceRoots) {
    $absoluteRoot = Join-Path $repositoryRoot $sourceRoot
    if (-not [System.IO.Directory]::Exists($absoluteRoot)) {
        continue
    }

    $files = Get-ChildItem -LiteralPath $absoluteRoot -Recurse -File -Include '*.cs', '*.axaml', '*.ps1', '*.json', '*.props', '*.csproj'
    foreach ($file in $files) {
        $relative = [System.IO.Path]::GetRelativePath($repositoryRoot, $file.FullName)
        if ($relative -match '[\\/](bin|obj)[\\/]') {
            continue
        }

        $content = [System.IO.File]::ReadAllText($file.FullName)
        if ($content -match 'Users[\\/]Administrator') {
            Add-Failure "发现具体开发者本机绝对路径：$relative"
        }
    }
}

# ── 5. 硬编码颜色静态扫描（基线回归门禁）──
# 说明：改造前存在历史存量裸色，故这里以“基线回归模式”接入——只对超出已知基线的
# 新增裸色判失败，允许存量随各批次逐步迁移清零；基线文件见 tests/Baselines/StaticColor。
$colorScanScript = Join-Path $PSScriptRoot 'StaticColorScan.ps1'
$colorScanBaseline = Join-Path $repositoryRoot 'tests\Baselines\StaticColor\known-violations.txt'
if (Test-Path -LiteralPath $colorScanScript -PathType Leaf) {
    if (Test-Path -LiteralPath $colorScanBaseline -PathType Leaf) {
        # 以子进程运行，避免脚本内部的 exit 影响本校验进程；-File 保证跨平台一致。
        & pwsh -NoProfile -File $colorScanScript -BaselinePath $colorScanBaseline
        if ($LASTEXITCODE -ne 0) {
            Add-Failure 'StaticColorScan.ps1 检测到基线之外的新增裸色（请改为引用语义令牌，或经评审更新基线）'
        }
    }
    else {
        # 无基线时按严格模式判定，任何裸色都视为失败。
        & pwsh -NoProfile -File $colorScanScript
        if ($LASTEXITCODE -ne 0) {
            Add-Failure 'StaticColorScan.ps1 检测到裸色（未找到基线文件，按严格模式判定）'
        }
    }
}

# ── 6. 可选的重量级校验：还原、格式、构建、测试 ──
if ($RunDotnetChecks) {
    $solution = Join-Path $repositoryRoot 'ImgLib.sln'

    & dotnet restore $solution
    if ($LASTEXITCODE -ne 0) {
        Add-Failure 'dotnet restore ImgLib.sln 失败'
    }

    & dotnet format $solution --verify-no-changes
    if ($LASTEXITCODE -ne 0) {
        Add-Failure 'dotnet format --verify-no-changes 失败'
    }

    & dotnet build $solution -c $Configuration
    if ($LASTEXITCODE -ne 0) {
        Add-Failure "dotnet build -c $Configuration 失败"
    }

    & dotnet test $solution -c $Configuration --no-build
    if ($LASTEXITCODE -ne 0) {
        Add-Failure "dotnet test -c $Configuration 失败"
    }
}

# ── 汇总 ──
if ($failures.Count -gt 0) {
    Write-Host '工程规范校验失败：' -ForegroundColor Red
    foreach ($failure in $failures) {
        Write-Host " - $failure" -ForegroundColor Red
    }

    exit 1
}

Write-Host '工程规范校验通过：目标框架仍为 .NET 8，RID 与四发布参数不变，无开发者本机绝对路径。' -ForegroundColor Green
