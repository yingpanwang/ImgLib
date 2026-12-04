[CmdletBinding()]
param(
    [Parameter()]
    [string]$Configuration = 'Release',

    # 目标 RID；留空时按当前平台自动选择 win-x64 / osx-arm64。
    [Parameter()]
    [string]$RuntimeIdentifier = '',

    # 仅做框架依赖运行以验证 Smoke 逻辑（明确区别于 Native AOT 实机验证）。
    [Parameter()]
    [switch]$FrameworkOnly
)

$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -ne 'Core') {
    throw '请使用 pwsh 运行本脚本；Windows PowerShell 5.x 无法正确加载本项目。'
}

# Native AOT 的链接步骤需要 vswhere.exe 在 PATH 中定位 MSVC 工具链。
# 某些环境（git-bash / 精简 PATH）未包含 VS Installer 目录，会复现历史 MSB3073 / 退出码 123。
# 这里在发布前尽力把已知位置的 vswhere.exe 所在目录加入 PATH，避免把"PATH 缺失"误判为"工具链缺失"。
function Add-VswhereToPath {
    $installerRoots = @()
    if (${env:ProgramFiles(x86)}) {
        $installerRoots += (Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer')
    }
    if ($env:ProgramFiles) {
        $installerRoots += (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\Installer')
    }

    foreach ($dir in $installerRoots) {
        $vswhere = Join-Path $dir 'vswhere.exe'
        if ((Test-Path -LiteralPath $vswhere) -and ($env:PATH -notlike "*$dir*")) {
            $env:PATH = "$dir;$env:PATH"
            Write-Host "[环境] 检测到 vswhere，已加入 PATH：$dir" -ForegroundColor DarkGray
        }
    }
}

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$projectPath = Join-Path $repositoryRoot 'tests\ImgLib.AotSmoke\ImgLib.AotSmoke.csproj'

# 复用脚本层 TFM 动态解析器：发布目录随“项目有效目标框架”变化，禁止硬编码具体版本。
. (Join-Path (Join-Path $repositoryRoot 'scripts') '_common.ps1')
$targetFramework = Get-TargetFramework -ProjectPath $projectPath -RepositoryRoot $repositoryRoot

if ([string]::IsNullOrWhiteSpace($RuntimeIdentifier)) {
    if ($IsWindows) {
        $RuntimeIdentifier = 'win-x64'
    }
    elseif ($IsMacOS) {
        $RuntimeIdentifier = 'osx-arm64'
    }
    else {
        throw '当前平台无法自动推断 RID，请通过 -RuntimeIdentifier 显式指定（如 linux-x64）。'
    }
}

$publishDirectory = Join-Path $repositoryRoot "tests\ImgLib.AotSmoke\bin\$Configuration\$targetFramework\$RuntimeIdentifier\publish"
$executableName = if ($IsWindows) { 'ImgLib.AotSmoke.exe' } else { 'ImgLib.AotSmoke' }

Write-Host "===== ImgLib AOT Smoke 执行器 =====" -ForegroundColor Cyan
Write-Host "仓库根目录 : $repositoryRoot"
Write-Host "项目文件   : $projectPath"
Write-Host "配置       : $Configuration"
Write-Host "目标 RID   : $RuntimeIdentifier"
Write-Host "模式       : $(if ($FrameworkOnly) { '框架依赖（仅验证逻辑）' } else { 'Native AOT 发布 + 运行' })"
Write-Host "===================================" -ForegroundColor Cyan

# ── 框架依赖模式：只验证 Smoke 逻辑，结果不得表述为 AOT 实机验证通过。 ──
if ($FrameworkOnly) {
    Write-Host '== 以框架依赖 Release 运行 Smoke（非 AOT） ==' -ForegroundColor Yellow
    dotnet run --project $projectPath -c $Configuration --no-launch-profile
    $exitCode = $LASTEXITCODE
    Write-Host "框架依赖 Smoke 退出码: $exitCode"
    exit $exitCode
}

# ── Native AOT 发布参数与 CI 保持一致（build.yml 的 AOT 矩阵参数）。 ──
$publishArguments = @(
    'publish', $projectPath,
    '-c', $Configuration,
    '-r', $RuntimeIdentifier,
    '-p:PublishAot=true',
    '-p:PublishTrimmed=true',
    '-p:TrimMode=partial',
    '-p:IsAotCompatible=true',
    '-p:PublishReadyToRun=false',
    '-p:InvariantGlobalization=true',
    '-p:DebugType=none',
    '-p:DebugSymbols=false',
    '-p:EventSourceSupport=false',
    '-p:EnableUnsafeBinaryFormatterSerialization=false',
    '-p:JsonSerializerIsReflectionEnabledByDefault=false'
)

try {
    Add-VswhereToPath
    Write-Host "== Native AOT 发布（$RuntimeIdentifier） ==" -ForegroundColor Cyan
    dotnet @publishArguments
    if ($LASTEXITCODE -ne 0) {
        throw "AOT 发布失败，退出码 $LASTEXITCODE"
    }
}
catch {
    # 不伪造通过：真实记录 AOT 失败，并提示可退回到框架依赖逻辑验证。
    Write-Host "[失败] Native AOT 发布未成功：$($_.Exception.Message)" -ForegroundColor Red
    Write-Host '如本机缺少原生链接工具链（如 vswhere.exe/VS C++ 生成工具），可运行：' -ForegroundColor Yellow
    Write-Host '  pwsh tests/Scripts/Run-AotSmoke.ps1 -FrameworkOnly' -ForegroundColor Yellow
    Write-Host '注意：框架依赖运行仅验证 Smoke 逻辑，不能替代双 RID Native AOT 实机验收。' -ForegroundColor Yellow
    exit 1
}

$executablePath = Join-Path $publishDirectory $executableName
if (-not (Test-Path -LiteralPath $executablePath -PathType Leaf)) {
    Write-Host "[失败] 未找到 AOT 产物：$executablePath" -ForegroundColor Red
    exit 1
}

Write-Host '== 运行 Native AOT 产物 ==' -ForegroundColor Cyan
& $executablePath
$exitCode = $LASTEXITCODE
Write-Host "Native AOT Smoke 退出码: $exitCode"
exit $exitCode
