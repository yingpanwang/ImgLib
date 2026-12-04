# =============================================================================
# ImgLib 构建与运行脚本 — 统一入口（build.ps1）
#
# 用途：以「模式 + 意图」抽象一键完成 ImgLib.UI 的构建/发布/运行：
#   - 模式(Mode)：debug / release / aot / singlefile
#   - 意图(Action)：build（构建/发布）或 run（构建后运行，或配合 --no-build 直接运行）
#
# 设计原则：
#   * 单一真实来源：所有 dotnet 参数只在本文件与 _common.ps1 一处定义；
#   * 薄包装脚本（build-debug.ps1 等）仅固定 Mode/Action 后转调本入口；
#   * 不改动任何产品代码、*.csproj、CI 配置或既有 Run-AotSmoke.ps1。
#
# 退出码约定：0 成功/帮助；2 参数错误；3 前置校验失败；4 构建/发布失败；5 产物缺失/运行失败。
# =============================================================================
[CmdletBinding()]
param(
    # 构建模式：debug / release / aot / singlefile（入口必填，可由薄包装预置）。
    [string]$Mode,

    # 意图：build（默认）或 run。
    [string]$Action = 'build',

    # 配置：留空时按模式派生（debug→Debug，其余→Release）。
    [string]$Configuration,

    # 运行时标识符（RID）：留空按平台推断为 win-x64 / osx-arm64；别名 -r。
    [Alias('r')]
    [string]$RuntimeIdentifier = '',

    # 构建/发布前先执行 dotnet clean。
    [switch]$Clean,

    # 跳过构建/发布，直接运行既有产物（与 --clean 互斥）。
    [switch]$NoBuild,

    # 仅 singlefile：切换为自包含（默认框架依赖）。
    [switch]$SelfContained,

    # 仅 aot：发布后以子进程方式联动 tests/Scripts/Run-AotSmoke.ps1。
    [switch]$WithAotSmoke,

    # run：后台启动应用后立即返回（默认前台阻塞并回传退出码）。
    [switch]$Background,

    # 可选超时（分钟），0 表示不限；仅作参考，默认不强制中断。
    [int]$TimeoutMinutes = 0,

    # dry-run：仅打印将要执行的 dotnet 命令与产物路径，不执行、不落盘。
    [switch]$WhatIf,

    # 打印中文帮助并以退出码 0 结束；别名 -h。
    [Alias('h')]
    [switch]$Help,

    # 捕获未能绑定到具名参数的剩余参数，用于 GNU 风格归一化与未知参数报错。
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$RemainingArgs
)

$ErrorActionPreference = 'Stop'

# 加载公共函数库（日志、RID、体检、执行器等）。
. (Join-Path $PSScriptRoot '_common.ps1')

# ── 帮助输出 ──────────────────────────────────────────────────────────
function Show-Help {
    Write-Host '============================================================' -ForegroundColor Cyan
    Write-Host ' ImgLib 构建与运行脚本 — 帮助' -ForegroundColor Cyan
    Write-Host '============================================================' -ForegroundColor Cyan
    Write-Host ''
    Write-Host '用法：' -ForegroundColor Green
    Write-Host '  pwsh -File scripts/build.ps1 -Mode <debug|release|aot|singlefile> [-Action <build|run>] [选项]'
    Write-Host '  或使用薄包装：scripts/build-debug.ps1 / run-release.ps1 / run-aot.ps1 ...'
    Write-Host ''
    Write-Host '模式（-Mode）：' -ForegroundColor Green
    Write-Host '  debug       常规 Debug 构建，产物 ImgLib.UI/bin/Debug/<TFM>/'
    Write-Host '  release     常规 Release 构建，产物 ImgLib.UI/bin/Release/<TFM>/'
    Write-Host '  aot         Native AOT 发布（11 项参数对齐 CI），产物 .../<TFM>/<RID>/publish/'
    Write-Host '  singlefile  框架依赖单文件发布（默认 SelfContained=false），产物 .../<TFM>/<RID>/publish/'
    Write-Host ''
    Write-Host '意图（-Action）：' -ForegroundColor Green
    Write-Host '  build       仅构建/发布（默认）'
    Write-Host '  run         构建/发布后启动应用（配合 --no-build 可直接运行既有产物）'
    Write-Host ''
    Write-Host '参数：' -ForegroundColor Green
    Write-Host '  -Configuration <Cfg>   配置，默认 debug→Debug，其余→Release'
    Write-Host '  -RuntimeIdentifier/-r  RID，默认按平台推断；仅支持 win-x64 / osx-arm64'
    Write-Host '  -Clean/--clean         构建/发布前先清理'
    Write-Host '  -NoBuild/--no-build    跳过构建直接运行（与 --clean 互斥）'
    Write-Host '  -SelfContained         仅 singlefile：切换为自包含发布'
    Write-Host '  -WithAotSmoke          仅 aot：发布后联动 Run-AotSmoke.ps1 冒烟'
    Write-Host '  -Background            运行：后台启动即返回（默认前台阻塞回传退出码）'
    Write-Host '  -TimeoutMinutes <n>    可选超时（分钟），默认 0=不限'
    Write-Host '  -WhatIf/--what-if      dry-run：仅打印命令与产物路径，不执行、不落盘'
    Write-Host '  -Help/-h/--help        打印本帮助并退出（退出码 0）'
    Write-Host ''
    Write-Host '示例：' -ForegroundColor Green
    Write-Host '  pwsh -File scripts/build.ps1 -Mode debug -Action build'
    Write-Host '  pwsh -File scripts/build.ps1 -Mode release -Action run --clean'
    Write-Host '  pwsh -File scripts/build.ps1 -Mode aot -Action build -r win-x64 -WithAotSmoke'
    Write-Host '  pwsh -File scripts/build.ps1 -Mode singlefile -Action build -SelfContained'
    Write-Host '  pwsh -File scripts/build.ps1 -Mode aot -Action build -WhatIf'
    Write-Host ''
    Write-Host '平台限制：' -ForegroundColor Green
    Write-Host '  * 需要 pwsh 7+（PowerShell Core）；Windows PowerShell 5.x 不受支持。'
    Write-Host '  * RID 仅支持 win-x64 / osx-arm64（Linux 未验证/不支持）。'
    Write-Host '  * Native AOT 必须在目标平台本机构建：Windows 使用 MSVC(vswhere)，macOS 使用 Xcode/Clang；不支持跨平台 AOT。'
    Write-Host '  * singlefile 默认框架依赖，目标机需安装匹配目标 TFM 的运行时；可用 -SelfContained 切换自包含。'
    Write-Host '  * ImgLib.UI 为桌面程序，运行需图形环境；无桌面环境时构建可成功但界面无法显示。'
    Write-Host ''
    Write-Host '退出码：0 成功/帮助；2 参数错误；3 前置校验失败；4 构建/发布失败；5 产物缺失/运行失败。' -ForegroundColor Green
}

# ── 产物路径推导 ──────────────────────────────────────────────────────
# 基于脚本自身位置推导仓库根，禁止硬编码绝对路径（NFR-SEC-001）。
function Get-UiPaths {
    param(
        [Parameter(Mandatory)][string]$Mode,
        [Parameter(Mandatory)][string]$Configuration,
        [Parameter(Mandatory)][string]$RuntimeIdentifier
    )

    $repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    $projectPath = [System.IO.Path]::Combine([string[]]@($repoRoot, 'ImgLib.UI', 'ImgLib.UI.csproj'))
    $executableName = if ($IsWindows) { 'ImgLib.UI.exe' } else { 'ImgLib.UI' }

    # 动态解析项目有效目标框架（单一真源），产物路径随 TFM 变化，禁止硬编码具体版本。
    $targetFramework = Get-TargetFramework -ProjectPath $projectPath -RepositoryRoot $repoRoot

    if ($Mode -eq 'aot' -or $Mode -eq 'singlefile') {
        $outputDir = [System.IO.Path]::Combine([string[]]@($repoRoot, 'ImgLib.UI', 'bin', $Configuration, $targetFramework, $RuntimeIdentifier, 'publish'))
    }
    else {
        $outputDir = [System.IO.Path]::Combine([string[]]@($repoRoot, 'ImgLib.UI', 'bin', $Configuration, $targetFramework))
    }

    return [pscustomobject]@{
        RepoRoot       = $repoRoot
        ProjectPath    = $projectPath
        ExecutableName = $executableName
        OutputDir      = $outputDir
        ExecutablePath = [System.IO.Path]::Combine([string[]]@($outputDir, $executableName))
    }
}

# ── debug / release 通用构建逻辑 ──────────────────────────────────────
function Invoke-SimpleBuildMode {
    param(
        [Parameter(Mandatory)][pscustomobject]$Paths,
        [Parameter(Mandatory)][string]$Configuration,
        [Parameter(Mandatory)][string]$Label,
        [bool]$Clean = $false,
        [bool]$NoBuild = $false,
        [bool]$WhatIf = $false
    )

    Write-Section "$Label 构建"
    if ($Clean) {
        $cleanArguments = New-CleanArguments -ProjectPath $Paths.ProjectPath -Configuration $Configuration
        Invoke-Dotnet -Arguments $cleanArguments -WhatIf:$WhatIf
    }
    if ($NoBuild) {
        Write-Info '已指定 --no-build，跳过构建。'
    }
    else {
        $buildArguments = @('build', $Paths.ProjectPath, '-c', $Configuration)
        Invoke-Dotnet -Arguments $buildArguments -WhatIf:$WhatIf
    }
    Write-Info "产物路径：$($Paths.ExecutablePath)"
}

function Invoke-DebugMode {
    param(
        [Parameter(Mandatory)][pscustomobject]$Paths,
        [Parameter(Mandatory)][string]$Configuration,
        [bool]$Clean = $false,
        [bool]$NoBuild = $false,
        [bool]$WhatIf = $false
    )
    Invoke-SimpleBuildMode -Paths $Paths -Configuration $Configuration -Label 'debug' -Clean:$Clean -NoBuild:$NoBuild -WhatIf:$WhatIf
}

function Invoke-ReleaseMode {
    param(
        [Parameter(Mandatory)][pscustomobject]$Paths,
        [Parameter(Mandatory)][string]$Configuration,
        [bool]$Clean = $false,
        [bool]$NoBuild = $false,
        [bool]$WhatIf = $false
    )
    Invoke-SimpleBuildMode -Paths $Paths -Configuration $Configuration -Label 'release' -Clean:$Clean -NoBuild:$NoBuild -WhatIf:$WhatIf
}

# ── aot 发布（11 项参数对齐 CI，含可选冒烟联动）─────────────────────────
function Invoke-AotMode {
    param(
        [Parameter(Mandatory)][pscustomobject]$Paths,
        [Parameter(Mandatory)][string]$Configuration,
        [Parameter(Mandatory)][string]$RuntimeIdentifier,
        [bool]$Clean = $false,
        [bool]$NoBuild = $false,
        [bool]$WithAotSmoke = $false,
        [bool]$WhatIf = $false
    )

    Write-Section 'aot 发布'
    if ($Clean) {
        $cleanArguments = New-CleanArguments -ProjectPath $Paths.ProjectPath -Configuration $Configuration -RuntimeIdentifier $RuntimeIdentifier
        Invoke-Dotnet -Arguments $cleanArguments -WhatIf:$WhatIf
    }
    if ($NoBuild) {
        Write-Info '已指定 --no-build，跳过发布。'
    }
    else {
        $publishArguments = New-AotPublishArguments -ProjectPath $Paths.ProjectPath -Configuration $Configuration -RuntimeIdentifier $RuntimeIdentifier
        Invoke-Dotnet -Arguments $publishArguments -WhatIf:$WhatIf
    }

    if ($WithAotSmoke) {
        $smokePath = [System.IO.Path]::Combine([string[]]@($Paths.RepoRoot, 'tests', 'Scripts', 'Run-AotSmoke.ps1'))
        Write-Host "[命令] pwsh -NoProfile -File `"$smokePath`" -Configuration $Configuration -RuntimeIdentifier $RuntimeIdentifier" -ForegroundColor DarkGray
        if (-not $WhatIf) {
            & pwsh -NoProfile -File $smokePath -Configuration $Configuration -RuntimeIdentifier $RuntimeIdentifier | Out-Host
            if ($LASTEXITCODE -ne 0) {
                throw (New-ExitException -Code 4 -Message "AOT 冒烟失败（退出码 $LASTEXITCODE）。")
            }
        }
    }

    Write-Info "产物路径：$($Paths.ExecutablePath)"
}

# ── singlefile 发布（3 项参数对齐 CI，默认框架依赖，不叠加 AOT）─────────
function Invoke-SingleFileMode {
    param(
        [Parameter(Mandatory)][pscustomobject]$Paths,
        [Parameter(Mandatory)][string]$Configuration,
        [Parameter(Mandatory)][string]$RuntimeIdentifier,
        [bool]$Clean = $false,
        [bool]$NoBuild = $false,
        [bool]$SelfContained = $false,
        [bool]$WhatIf = $false
    )

    Write-Section 'singlefile 发布'
    if ($Clean) {
        $cleanArguments = New-CleanArguments -ProjectPath $Paths.ProjectPath -Configuration $Configuration -RuntimeIdentifier $RuntimeIdentifier
        Invoke-Dotnet -Arguments $cleanArguments -WhatIf:$WhatIf
    }
    if ($NoBuild) {
        Write-Info '已指定 --no-build，跳过发布。'
    }
    else {
        $publishArguments = New-SingleFilePublishArguments -ProjectPath $Paths.ProjectPath -Configuration $Configuration -RuntimeIdentifier $RuntimeIdentifier -SelfContained $SelfContained
        Invoke-Dotnet -Arguments $publishArguments -WhatIf:$WhatIf
    }

    if ($SelfContained) {
        Write-Info '自包含单文件：目标机无需预装 .NET 运行时。'
    }
    else {
        Write-Info '框架依赖单文件：目标机需安装匹配目标 TFM 的运行时（可用 -SelfContained 切换）。'
    }
    Write-Info "产物路径：$($Paths.ExecutablePath)"
}

# =============================================================================
# 主流程
# =============================================================================

# 1) GNU 风格参数归一化（把 --no-build 等落入剩余参数的项收敛为规范名）。
$gnu = Resolve-GnuArguments -Arguments $RemainingArgs

# 2) --help 最高优先级：命中即打印帮助并退出 0，不执行任何构建。
if ($Help -or $gnu.Flags.ContainsKey('Help')) {
    Show-Help
    exit 0
}

# 3) 合并归一化结果到本地参数。
if ($gnu.Flags.ContainsKey('Clean')) { $Clean = $true }
if ($gnu.Flags.ContainsKey('NoBuild')) { $NoBuild = $true }
if ($gnu.Flags.ContainsKey('SelfContained')) { $SelfContained = $true }
if ($gnu.Flags.ContainsKey('WithAotSmoke')) { $WithAotSmoke = $true }
if ($gnu.Flags.ContainsKey('Background')) { $Background = $true }
if ($gnu.Flags.ContainsKey('WhatIf')) { $WhatIf = $true }
if ($gnu.Values.ContainsKey('Mode')) { $Mode = $gnu.Values['Mode'] }
if ($gnu.Values.ContainsKey('Action')) { $Action = $gnu.Values['Action'] }
if ($gnu.Values.ContainsKey('Configuration')) { $Configuration = $gnu.Values['Configuration'] }
if ($gnu.Values.ContainsKey('RuntimeIdentifier')) { $RuntimeIdentifier = $gnu.Values['RuntimeIdentifier'] }
if ($gnu.Values.ContainsKey('TimeoutMinutes')) { $TimeoutMinutes = [int]$gnu.Values['TimeoutMinutes'] }

# 4) 严格参数校验（退出码 2）。
if ($gnu.Unknown.Count -gt 0) {
    Write-ErrorLog ("未知参数：" + ($gnu.Unknown -join ' '))
    Write-Warn '使用 --help 查看可用参数与用法。'
    exit 2
}

$validModes = @('debug', 'release', 'aot', 'singlefile')
$validActions = @('build', 'run')

if ([string]::IsNullOrWhiteSpace($Mode)) {
    Write-ErrorLog '缺少必填参数 -Mode。可用模式：debug、release、aot、singlefile。'
    Write-Warn '示例：pwsh -File scripts/build.ps1 -Mode debug -Action run'
    exit 2
}
$Mode = $Mode.ToLowerInvariant()
if ($validModes -notcontains $Mode) {
    Write-ErrorLog "非法模式：$Mode。可用模式：debug、release、aot、singlefile。"
    exit 2
}

if ([string]::IsNullOrWhiteSpace($Action)) { $Action = 'build' }
$Action = $Action.ToLowerInvariant()
if ($validActions -notcontains $Action) {
    Write-ErrorLog "非法动作：$Action。可用动作：build、run。"
    exit 2
}

if ($NoBuild -and $Clean) {
    Write-ErrorLog '参数矛盾：--no-build 与 --clean 不能同时使用。'
    exit 2
}

# 5) 配置默认派生：debug→Debug，其余→Release。
if ([string]::IsNullOrWhiteSpace($Configuration)) {
    $Configuration = if ($Mode -eq 'debug') { 'Debug' } else { 'Release' }
}

# 6) 基础前置校验：PSEdition 必须为 Core（退出码 3）。
try {
    Assert-PowerShellCore
}
catch {
    Write-ErrorLog $_.Exception.Message
    exit 3
}

# 7) RID 推断与合法性校验（非法/未知平台 → 退出码 2）。
try {
    $RuntimeIdentifier = Get-RuntimeIdentifier -RuntimeIdentifier $RuntimeIdentifier
}
catch {
    Write-ErrorLog $_.Exception.Message
    exit 2
}

# 8) 综合前置体检：dotnet 可用性；AOT 额外校验平台×RID 与原生工具链（退出码 3）。
try {
    Invoke-Preflight -Mode $Mode -RuntimeIdentifier $RuntimeIdentifier -SkipAotToolchain:$WhatIf
}
catch {
    Write-ErrorLog $_.Exception.Message
    exit 3
}

# 9) 概览与计时。
$stopwatch = Start-Stopwatch
Write-Section 'ImgLib 构建/运行'
Write-Info "模式：$Mode，动作：$Action，配置：$Configuration，RID：$RuntimeIdentifier"
if ($TimeoutMinutes -gt 0) {
    Write-Env "提示：可选超时参考值 $TimeoutMinutes 分钟（本脚本不强制中断）。"
}
if ($WhatIf) {
    Write-Warn '当前为 --WhatIf 预演模式：仅打印将要执行的 dotnet 命令与产物路径，不执行、不落盘。'
}

$paths = Get-UiPaths -Mode $Mode -Configuration $Configuration -RuntimeIdentifier $RuntimeIdentifier

$finalCode = 0
try {
    # 10) 按模式分派构建/发布。
    switch ($Mode) {
        'debug' {
            Invoke-DebugMode -Paths $paths -Configuration $Configuration -Clean:$Clean -NoBuild:$NoBuild -WhatIf:$WhatIf
        }
        'release' {
            Invoke-ReleaseMode -Paths $paths -Configuration $Configuration -Clean:$Clean -NoBuild:$NoBuild -WhatIf:$WhatIf
        }
        'aot' {
            Invoke-AotMode -Paths $paths -Configuration $Configuration -RuntimeIdentifier $RuntimeIdentifier -Clean:$Clean -NoBuild:$NoBuild -WithAotSmoke:$WithAotSmoke -WhatIf:$WhatIf
        }
        'singlefile' {
            Invoke-SingleFileMode -Paths $paths -Configuration $Configuration -RuntimeIdentifier $RuntimeIdentifier -Clean:$Clean -NoBuild:$NoBuild -SelfContained:$SelfContained -WhatIf:$WhatIf
        }
    }

    # 11) 运行意图：校验产物存在后启动应用。
    if ($Action -eq 'run') {
        if ($WhatIf) {
            Write-Host "[命令] 启动 $($paths.ExecutablePath)" -ForegroundColor DarkGray
        }
        else {
            if (-not (Test-Path -LiteralPath $paths.ExecutablePath -PathType Leaf)) {
                $hint = if ($NoBuild) { '已指定 --no-build：请先构建产物，或去除 --no-build。' } else { '构建/发布未生成预期产物，请检查上面的构建日志。' }
                Write-ErrorLog "未找到可执行产物：$($paths.ExecutablePath)"
                Write-Warn $hint
                exit 5
            }
            $finalCode = Invoke-Executable -FilePath $paths.ExecutablePath -Background:$Background
        }
    }
}
catch {
    $exitCode = 1
    if ($_.Exception -and $_.Exception.Data -and $_.Exception.Data.Contains('ExitCode')) {
        $exitCode = [int]$_.Exception.Data['ExitCode']
    }
    Write-ErrorLog $_.Exception.Message
    exit $exitCode
}

# 12) 回显总耗时并退出。
Show-Elapsed -Stopwatch $stopwatch
exit $finalCode
