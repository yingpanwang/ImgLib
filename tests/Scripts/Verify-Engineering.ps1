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
    throw '请使用 pwsh 运行本脚本；Windows PowerShell 5.x 无法正确加载本项目。'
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

# ── 期望目标框架：复用脚本层解析器（单一真源），供后续一致性校验比对 ──
# 解析失败时记账并保持为 $null，后续 TFM 相关校验据此跳过，避免误判。
$expectedTfm = $null
try {
    . (Join-Path (Join-Path $repositoryRoot 'scripts') '_common.ps1')
    $expectedTfm = Get-TargetFramework -ProjectPath (Join-Path (Join-Path $repositoryRoot 'ImgLib.UI') 'ImgLib.UI.csproj') -RepositoryRoot $repositoryRoot
}
catch {
    Add-Failure "无法解析期望目标框架：$($_.Exception.Message)"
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
    # 不再硬断言具体 TFM：改为校验 props 的 TFM 与动态解析的期望 TFM 一致（单一真源）。
    if ($null -ne $expectedTfm) {
        $escapedTfm = [System.Text.RegularExpressions.Regex]::Escape($expectedTfm)
        Test-Contains $buildProps "<TargetFramework>\s*$escapedTfm\s*</TargetFramework>" "Directory.Build.props 的 TargetFramework 必须等于期望 TFM（$expectedTfm）"
    }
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

    # 项目自身若覆盖 TargetFramework，必须与期望 TFM 一致（单一真源），不得漂移到其它 TFM。
    if ($null -ne $expectedTfm) {
        $frameworkMatches = [System.Text.RegularExpressions.Regex]::Matches(
            $text,
            '<TargetFramework>\s*([^<]+?)\s*</TargetFramework>')
        foreach ($match in $frameworkMatches) {
            if ($match.Groups[1].Value -ne $expectedTfm) {
                Add-Failure "$projectFile 的 TargetFramework 必须等于期望 TFM（$expectedTfm），实际为 $($match.Groups[1].Value)"
            }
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

# ── 3b. Avalonia 包族一致性、Diagnostics 移除与旧 TFM 无残留 ──
$uiProject = Test-RequiredFile 'ImgLib.UI\ImgLib.UI.csproj'
if ($null -ne $uiProject) {
    # 官方 Avalonia 主包族必须统一为 12.2.1（与 design §2.2.1 版本矩阵一致）。
    foreach ($packageName in @('Avalonia', 'Avalonia.Desktop', 'Avalonia.Themes.Fluent', 'Avalonia.Fonts.Inter')) {
        $escapedPackage = [System.Text.RegularExpressions.Regex]::Escape($packageName)
        Test-Contains $uiProject "Include=`"$escapedPackage`"\s+Version=`"12\.2\.1`"" "ImgLib.UI.csproj 中 $packageName 必须为 12.2.1"
    }
    # Avalonia.Diagnostics 无 12.x 版本且本仓库未使用，必须已移除。
    Test-NotContains $uiProject 'Include="Avalonia\.Diagnostics"' 'ImgLib.UI.csproj 不得再引用 Avalonia.Diagnostics（12.x 已移除）'
}

$uiTestProject = Test-RequiredFile 'tests\ImgLib.UI.Tests\ImgLib.UI.Tests.csproj'
if ($null -ne $uiTestProject) {
    Test-Contains $uiTestProject 'Include="Avalonia\.Headless\.XUnit"\s+Version="12\.2\.1"' 'tests/ImgLib.UI.Tests 的 Avalonia.Headless.XUnit 必须为 12.2.1'
    Test-NotContains $uiTestProject 'Include="Avalonia\.Diagnostics"' 'tests/ImgLib.UI.Tests 不得引用 Avalonia.Diagnostics'
}

# 仓库脚本/CI 不得残留旧目标框架；历史文档（.codeartsdoer/**、docs/**）不在扫描范围。
# 通过字符拼接构造旧 TFM，避免本校验代码（自身位于 tests/Scripts）被扫描误报。
$legacyTfm = 'net' + '8.0'
$scriptScanRoots = @(
    (Join-Path $repositoryRoot 'scripts'),
    (Join-Path $repositoryRoot 'tests\Scripts'),
    (Join-Path $repositoryRoot '.github')
)
$scriptExtensions = @('.ps1', '.psm1', '.cmd', '.sh', '.yml', '.yaml')
foreach ($scanRoot in $scriptScanRoots) {
    if (-not (Test-Path -LiteralPath $scanRoot -PathType Container)) { continue }
    $scanFiles = Get-ChildItem -LiteralPath $scanRoot -Recurse -File -ErrorAction SilentlyContinue
    foreach ($scanFile in $scanFiles) {
        if ($scriptExtensions -notcontains $scanFile.Extension.ToLowerInvariant()) { continue }
        $relativeScanPath = [System.IO.Path]::GetRelativePath($repositoryRoot, $scanFile.FullName)
        if ($relativeScanPath -match '[\\/](bin|obj)[\\/]') { continue }
        $scanContent = [System.IO.File]::ReadAllText($scanFile.FullName)
        if ($scanContent.IndexOf($legacyTfm, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            Add-Failure "脚本/CI 仍残留旧目标框架 [$legacyTfm]：$relativeScanPath"
        }
    }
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

# ── 5b. 亚克力表面静态门禁（强表面同屏 ≤3 / 内容层禁止 acrylic-* / 禁止亚克力嵌套）──
# 依据 tasks.md 5.12、design §2.4.6：与运行时 AcrylicSurfaceBudget、真机视觉复核形成三重保障。
$acrylicScanScript = Join-Path $PSScriptRoot 'AcrylicSurfaceScan.ps1'
if (Test-Path -LiteralPath $acrylicScanScript -PathType Leaf) {
    & pwsh -NoProfile -File $acrylicScanScript -Root $repositoryRoot
    if ($LASTEXITCODE -ne 0) {
        Add-Failure 'AcrylicSurfaceScan.ps1 亚克力表面门禁未通过（强表面同屏>3 / 内容层出现 acrylic-* / 嵌套亚克力）'
    }
}

# ── 5c. 导出像素隔离静态断言（tasks.md 6.4；spec §7.10 / AC10）──
# 导出服务不得引用 Themes/、Services/Acrylic、TopLevel 透明 API 或 Avalonia UI 类型，保证亚克力开/关不影响导出位图。
$exportScanScript = Join-Path $PSScriptRoot 'ExportIsolationScan.ps1'
if (Test-Path -LiteralPath $exportScanScript -PathType Leaf) {
    & pwsh -NoProfile -File $exportScanScript -Root $repositoryRoot
    if ($LASTEXITCODE -ne 0) {
        Add-Failure 'ExportIsolationScan.ps1 导出服务引用了 UI/亚克力/TopLevel（违反导出像素隔离）'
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

$tfmDisplay = if ($null -ne $expectedTfm) { $expectedTfm } else { '（未解析）' }
Write-Host "工程规范校验通过：目标框架为 $tfmDisplay 且 props/项目一致，Avalonia 包族为 12.2.1，RID 与四发布参数不变，无开发者本机绝对路径。" -ForegroundColor Green
