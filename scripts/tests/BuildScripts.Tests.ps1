# =============================================================================
# ImgLib 构建与运行脚本 — 自动化测试（任务 5.1 / 5.2）
#
# 运行方式：
#   pwsh -NoProfile -File scripts/tests/BuildScripts.Tests.ps1
#
# 覆盖范围：
#   5.1 参数矩阵 dry-run：Mode {debug,release,aot,singlefile} × Action {build,run}
#       × 开关（-Clean/-NoBuild/-SelfContained/-WithAotSmoke/-Background/-r/
#       -Configuration），全部通过 -WhatIf 断言生成的 dotnet 命令与产物路径；
#       并断言 --help 退出码 0 且含全部模式/参数关键字（AC-PARAM-1~5）。
#   5.2 失败注入与退出码：桩化 dotnet 返回非零以断言入口退出码 4 且不进入运行阶段；
#       未知参数/非法模式/非法 RID/--no-build+--clean 矛盾 → 退出码 2；
#       跨平台 AOT → 退出码 3；产物缺失 → 退出码 5；所有失败均非零（AC-FAIL-1~3）。
#
# 测试框架说明：
#   本机仅提供 Pester 3.4.0（旧版）。该版本直接运行 Describe/It 时失败不会反映到
#   进程退出码，Invoke-Pester 的统计结果在 pwsh 7 下亦不稳定，无法作为可靠门禁。
#   为保证「失败即非零退出、全绿才通过」的确定性，此处采用自包含断言框架：
#   零外部依赖、秒级执行，且全部用例只做 -WhatIf 预演或桩化 dotnet，不触发真实
#   长耗时发布。
# =============================================================================
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

# ── 路径与平台基线 ──────────────────────────────────────────────────────
# scripts/tests 的上一级为 scripts，再上一级为仓库根；禁止硬编码绝对路径。
$script:ScriptsDir = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$script:BuildScript = Join-Path $script:ScriptsDir 'build.ps1'
$script:PwshPath = (Get-Command pwsh -ErrorAction Stop).Source
$script:ExeName = if ($IsWindows) { 'ImgLib.UI.exe' } else { 'ImgLib.UI' }

# 动态解析项目有效目标框架（与 build.ps1 共用同一真源 Get-TargetFramework），
# 使断言路径不再硬编码具体 TFM；TFM 变化时测试自动跟随。
$script:RepoRoot = [System.IO.Path]::GetFullPath((Join-Path $script:ScriptsDir '..'))
. (Join-Path $script:ScriptsDir '_common.ps1')
$script:TargetFramework = Get-TargetFramework -ProjectPath (Join-Path $script:RepoRoot 'ImgLib.UI\ImgLib.UI.csproj') -RepositoryRoot $script:RepoRoot

# RID 基线：Windows→win-x64，macOS→osx-arm64；其它平台仅跳过 RID 相关用例。
$script:ExpectedRid = if ($IsWindows) { 'win-x64' } elseif ($IsMacOS) { 'osx-arm64' } else { $null }
$script:OppositeRid = if ($IsWindows) { 'osx-arm64' } elseif ($IsMacOS) { 'win-x64' } else { $null }

# 期望产物相对后缀（用平台分隔符组合，保证 Windows / macOS 均可断言）。
function Join-Parts {
    param([Parameter(Mandatory)][string[]]$Parts)
    return [System.IO.Path]::Combine($Parts)
}

$script:DebugExeTail = Join-Parts -Parts @('ImgLib.UI', 'bin', 'Debug', $script:TargetFramework, $script:ExeName)
$script:ReleaseExeTail = Join-Parts -Parts @('ImgLib.UI', 'bin', 'Release', $script:TargetFramework, $script:ExeName)
$script:AotPublishTail = if ($script:ExpectedRid) {
    Join-Parts -Parts @('ImgLib.UI', 'bin', 'Release', $script:TargetFramework, $script:ExpectedRid, 'publish', $script:ExeName)
} else { $null }

# AOT 11 项发布参数（与 .github/workflows/build.yml:223-240 逐项对齐）。
$script:AotParameters = @(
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

# 框架依赖单文件 3 项发布参数（与 build.yml:218-220 逐项对齐）。
$script:SingleFileParameters = @(
    '-p:SelfContained=false',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true'
)

# ── 自包含断言框架 ──────────────────────────────────────────────────────
$script:Total = 0
$script:Passed = 0
$script:Failed = 0
$script:FailureMessages = New-Object 'System.Collections.Generic.List[string]'
$script:FailureCodes = New-Object 'System.Collections.Generic.List[int]'

# 断言失败统一抛异常，由 Test-Case 捕获并计入失败。
function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw [System.Exception]::new($Message) }
}

function Assert-Equal {
    param($Expected, $Actual, [string]$Message)
    if ($Expected -ne $Actual) {
        throw [System.Exception]::new("$Message（期望 [$Expected]，实际 [$Actual]）")
    }
}

# 字面包含（忽略大小写），避免正则转义带来的脆弱性。
function Assert-Contains {
    param([string]$Text, [string]$Expected, [string]$Message)
    if ($Text.IndexOf($Expected, [System.StringComparison]::OrdinalIgnoreCase) -lt 0) {
        $snippet = if ($Text.Length -gt 4000) { $Text.Substring(0, 4000) + '...（已截断）' } else { $Text }
        throw [System.Exception]::new("$Message`n未包含：[$Expected]`n实际输出：`n$snippet")
    }
}

function Assert-NotContains {
    param([string]$Text, [string]$Unexpected, [string]$Message)
    if ($Text.IndexOf($Unexpected, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw [System.Exception]::new("$Message`n不应包含：[$Unexpected]")
    }
}

# 断言 First 在 Second 之前出现（用于 --clean 必须先于 build）。
function Assert-Order {
    param([string]$Text, [string]$First, [string]$Second, [string]$Message)
    $firstIndex = $Text.IndexOf($First, [System.StringComparison]::OrdinalIgnoreCase)
    $secondIndex = $Text.IndexOf($Second, [System.StringComparison]::OrdinalIgnoreCase)
    Assert-True ($firstIndex -ge 0) "$Message（未找到 [$First]）"
    Assert-True ($secondIndex -ge 0) "$Message（未找到 [$Second]）"
    Assert-True ($firstIndex -lt $secondIndex) "$Message（[$First] 未出现在 [$Second] 之前）"
}

# 单个测试用例：成功/失败分别计数并输出中文结果。
function Test-Case {
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][scriptblock]$Body)
    $script:Total++
    try {
        & $Body
        $script:Passed++
        Write-Host "[通过] $Name" -ForegroundColor Green
    }
    catch {
        $script:Failed++
        $script:FailureMessages.Add("[失败] $Name`n    $($_.Exception.Message)")
        Write-Host "[失败] $Name" -ForegroundColor Red
    }
}

# 以独立 pwsh 子进程执行目标脚本，捕获合并输出与退出码。
function Invoke-Script {
    param(
        [Parameter(Mandatory)][string]$ScriptPath,
        [Parameter(Mandatory)][string[]]$ScriptArgs
    )
    $pwshArgs = @('-NoProfile', '-NonInteractive', '-File', $ScriptPath) + $ScriptArgs
    $raw = & $script:PwshPath @pwshArgs 2>&1
    $exitCode = $LASTEXITCODE
    $text = ($raw | ForEach-Object { [string]$_ }) -join "`n"
    return [pscustomobject]@{ ExitCode = $exitCode; Output = $text }
}

# 生成桩 dotnet：--version 返回 0（通过前置体检），其余构建命令返回指定非零退出码。
# Windows 使用 dotnet.cmd（PATHEXT 可被 Get-Command 发现），其它平台使用可执行 shell。
function New-DotnetStub {
    param([int]$BuildExitCode = 1)
    $stubDir = Join-Path ([System.IO.Path]::GetTempPath()) ('imglib-dotnet-stub-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stubDir -Force | Out-Null

    if ($IsWindows) {
        $content = "@echo off`r`nif /I `"%1`"==`"--version`" exit /b 0`r`nif /I `"%1`"==`"--info`" exit /b 0`r`nexit /b $BuildExitCode`r`n"
        Set-Content -LiteralPath (Join-Path $stubDir 'dotnet.cmd') -Value $content -Encoding ASCII
    }
    else {
        $content = "#!/bin/sh`nif [ `"`$1`" = `"--version`" ]; then exit 0; fi`nif [ `"`$1`" = `"--info`" ]; then exit 0; fi`nexit $BuildExitCode`n"
        $stubPath = Join-Path $stubDir 'dotnet'
        Set-Content -LiteralPath $stubPath -Value $content -Encoding UTF8
        & chmod +x $stubPath
    }
    return $stubDir
}

function Remove-DotnetStub {
    param([string]$Path)
    if ($Path -and (Test-Path -LiteralPath $Path)) {
        Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# 在桩 PATH 环境下执行目标脚本，并在结束后恢复 PATH、删除临时目录。
function Invoke-ScriptWithDotnetStub {
    param(
        [Parameter(Mandatory)][string]$ScriptPath,
        [Parameter(Mandatory)][string[]]$ScriptArgs,
        [int]$BuildExitCode = 1
    )
    $stubDir = New-DotnetStub -BuildExitCode $BuildExitCode
    $originalPath = $env:PATH
    try {
        $env:PATH = "$stubDir$([System.IO.Path]::PathSeparator)$originalPath"
        return (Invoke-Script -ScriptPath $ScriptPath -ScriptArgs $ScriptArgs)
    }
    finally {
        $env:PATH = $originalPath
        Remove-DotnetStub -Path $stubDir
    }
}

# =============================================================================
# 任务 5.1：参数矩阵 dry-run（全部 -WhatIf，不触发真实构建/发布）
# =============================================================================

Test-Case 'AC-PARAM-5 --help 退出码 0 且含全部模式/参数关键字' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('--help')
    Assert-Equal 0 $result.ExitCode '--help 退出码应为 0'
    $keywords = @(
        'debug', 'release', 'aot', 'singlefile',
        'Configuration', 'RuntimeIdentifier', 'Clean', 'NoBuild',
        'SelfContained', 'WithAotSmoke', 'Background', 'TimeoutMinutes',
        'WhatIf', 'Help', '退出码'
    )
    foreach ($keyword in $keywords) {
        Assert-Contains $result.Output $keyword "--help 输出缺少关键字 $keyword"
    }
}

Test-Case 'debug build dry-run 生成 dotnet build -c Debug 与 Debug 产物路径' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'debug', '-Action', 'build', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'debug build dry-run 退出码'
    Assert-Contains $result.Output 'dotnet build' '缺少 dotnet build 命令'
    Assert-Contains $result.Output '-c Debug' '缺少 -c Debug'
    Assert-Contains $result.Output $script:DebugExeTail 'Debug 产物路径不正确'
}

Test-Case 'debug run dry-run 打印 Debug 可执行文件启动命令' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'debug', '-Action', 'run', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'debug run dry-run 退出码'
    Assert-Contains $result.Output '[命令] 启动' '缺少启动命令'
    Assert-Contains $result.Output $script:DebugExeTail '启动目标路径不正确'
}

Test-Case 'release build dry-run 生成 dotnet build -c Release 与 Release 产物路径' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'release', '-Action', 'build', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'release build dry-run 退出码'
    Assert-Contains $result.Output 'dotnet build' '缺少 dotnet build 命令'
    Assert-Contains $result.Output '-c Release' '缺少 -c Release'
    Assert-Contains $result.Output $script:ReleaseExeTail 'Release 产物路径不正确'
}

Test-Case 'release run --clean dry-run 先 clean 后 build（AC-PARAM-1）' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'release', '-Action', 'run', '--clean', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'release run --clean 退出码'
    Assert-Order $result.Output 'dotnet clean' 'dotnet build' '--clean 必须先于 build'
    Assert-Contains $result.Output '-c Release' 'clean/build 缺少 -c Release'
    Assert-Contains $result.Output '[命令] 启动' '缺少启动命令'
}

Test-Case 'debug run --clean dry-run 先 clean 后 build（AC-PARAM-1）' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'debug', '-Action', 'run', '--clean', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'debug run --clean 退出码'
    Assert-Order $result.Output 'dotnet clean' 'dotnet build' '--clean 必须先于 build'
    Assert-Contains $result.Output '-c Debug' 'debug clean/build 缺少 -c Debug'
    Assert-NotContains $result.Output '-r win-x64' 'debug 清理不应携带 RID'
    Assert-Contains $result.Output '[命令] 启动' '缺少启动命令'
}

Test-Case 'debug --configuration Release 覆盖配置与产物目录（AC-PARAM-3）' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'debug', '-Action', 'build', '-Configuration', 'Release', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'debug --configuration Release 退出码'
    Assert-Contains $result.Output '-c Release' '未使用覆盖后的 Release 配置'
    Assert-Contains $result.Output $script:ReleaseExeTail '产物未落入 Release 目录'
    Assert-NotContains $result.Output $script:DebugExeTail '不应仍指向 Debug 产物目录'
}

Test-Case 'aot build dry-run 生成 publish 与 11 项 CI 对齐参数（AC-PARAM-4）' {
    if (-not $script:ExpectedRid) { return }
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'aot', '-Action', 'build', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'aot build dry-run 退出码'
    Assert-Contains $result.Output 'dotnet publish' '缺少 dotnet publish 命令'
    Assert-Contains $result.Output "-r $($script:ExpectedRid)" 'AOT 缺少自动推断的 RID'
    foreach ($parameter in $script:AotParameters) {
        Assert-Contains $result.Output $parameter "AOT 参数缺失：$parameter"
    }
    Assert-Contains $result.Output $script:AotPublishTail 'AOT publish 产物路径不正确'
}

Test-Case 'aot run -r <rid> dry-run 打印 publish 原生可执行文件启动命令' {
    if (-not $script:ExpectedRid) { return }
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'aot', '-Action', 'run', '-r', $script:ExpectedRid, '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'aot run dry-run 退出码'
    Assert-Contains $result.Output "-r $($script:ExpectedRid)" 'AOT 未使用显式 RID'
    Assert-Contains $result.Output '[命令] 启动' '缺少启动命令'
    Assert-Contains $result.Output $script:AotPublishTail 'AOT 启动目标路径不正确'
}

Test-Case 'aot --with-aot-smoke dry-run 联动 Run-AotSmoke.ps1' {
    if (-not $script:ExpectedRid) { return }
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'aot', '-Action', 'build', '--with-aot-smoke', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'aot --with-aot-smoke dry-run 退出码'
    Assert-Contains $result.Output 'Run-AotSmoke.ps1' '缺少 Run-AotSmoke.ps1 联动命令'
    Assert-Contains $result.Output "-Configuration Release -RuntimeIdentifier $($script:ExpectedRid)" '冒烟联动参数不正确'
}

Test-Case 'aot build --clean dry-run clean 携带 RID 且先于 publish（AC-PARAM-1）' {
    if (-not $script:ExpectedRid) { return }
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'aot', '-Action', 'build', '--clean', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'aot --clean 退出码'
    Assert-Order $result.Output 'dotnet clean' 'dotnet publish' '--clean 必须先于 publish'
    Assert-Contains $result.Output "-c Release -r $($script:ExpectedRid)" 'aot clean 缺少配置/RID'
}

Test-Case 'aot run --no-build dry-run 跳过发布并打印启动命令（AC-PARAM-2）' {
    if (-not $script:ExpectedRid) { return }
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'aot', '-Action', 'run', '--no-build', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'aot run --no-build 退出码'
    Assert-Contains $result.Output '已指定 --no-build，跳过发布' '缺少跳过发布提示'
    Assert-NotContains $result.Output 'dotnet publish' '--no-build 不应执行发布'
    Assert-Contains $result.Output '[命令] 启动' '缺少启动命令'
}

Test-Case 'singlefile build dry-run 默认框架依赖并含 3 项 CI 对齐参数' {
    if (-not $script:ExpectedRid) { return }
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'singlefile', '-Action', 'build', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'singlefile build dry-run 退出码'
    Assert-Contains $result.Output 'dotnet publish' '缺少 dotnet publish 命令'
    foreach ($parameter in $script:SingleFileParameters) {
        Assert-Contains $result.Output $parameter "singlefile 参数缺失：$parameter"
    }
    Assert-Contains $result.Output '框架依赖单文件' '缺少默认框架依赖提示'
    Assert-Contains $result.Output $script:AotPublishTail 'singlefile publish 产物路径不正确'
}

Test-Case 'singlefile -SelfContained dry-run 切换 SelfContained=true' {
    if (-not $script:ExpectedRid) { return }
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'singlefile', '-Action', 'build', '-SelfContained', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'singlefile -SelfContained dry-run 退出码'
    Assert-Contains $result.Output '-p:SelfContained=true' '自包含开关未生效'
    Assert-NotContains $result.Output '-p:SelfContained=false' '自包含时不应仍为 false'
    Assert-Contains $result.Output '自包含单文件' '缺少自包含提示'
}

Test-Case 'singlefile run --clean dry-run clean 携带 RID 且先于 publish（AC-PARAM-1）' {
    if (-not $script:ExpectedRid) { return }
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'singlefile', '-Action', 'run', '--clean', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'singlefile --clean 退出码'
    Assert-Order $result.Output 'dotnet clean' 'dotnet publish' '--clean 必须先于 publish'
    Assert-Contains $result.Output "-c Release -r $($script:ExpectedRid)" 'singlefile clean 缺少配置/RID'
    Assert-Contains $result.Output '[命令] 启动' '缺少启动命令'
}

Test-Case 'singlefile run dry-run 打印 publish 单文件启动命令' {
    if (-not $script:ExpectedRid) { return }
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'singlefile', '-Action', 'run', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'singlefile run dry-run 退出码'
    Assert-Contains $result.Output '[命令] 启动' '缺少启动命令'
    Assert-Contains $result.Output $script:AotPublishTail 'singlefile 启动目标路径不正确'
}

Test-Case 'debug run --no-build dry-run 跳过构建并打印启动命令（AC-PARAM-2）' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'debug', '-Action', 'run', '--no-build', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'debug run --no-build dry-run 退出码'
    Assert-Contains $result.Output '已指定 --no-build，跳过构建' '缺少跳过构建提示'
    Assert-NotContains $result.Output 'dotnet build' '--no-build 不应执行构建'
    Assert-Contains $result.Output '[命令] 启动' '缺少启动命令'
}

Test-Case 'debug run -Background 参数被接受并打印启动命令' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'debug', '-Action', 'run', '-Background', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'debug run -Background dry-run 退出码'
    Assert-Contains $result.Output '[命令] 启动' '缺少启动命令'
}

Test-Case '薄包装 run-debug 透传 -WhatIf 到 debug/run' {
    $wrapper = Join-Path $script:ScriptsDir 'run-debug.ps1'
    $result = Invoke-Script -ScriptPath $wrapper -ScriptArgs @('-WhatIf')
    Assert-Equal 0 $result.ExitCode 'run-debug -WhatIf 退出码'
    Assert-Contains $result.Output '模式：debug，动作：run' '包装未固定 debug/run'
    Assert-Contains $result.Output $script:DebugExeTail '调试启动路径不正确'
}

Test-Case '薄包装 build-aot 透传 -r 到 aot/build' {
    if (-not $script:ExpectedRid) { return }
    $wrapper = Join-Path $script:ScriptsDir 'build-aot.ps1'
    $result = Invoke-Script -ScriptPath $wrapper -ScriptArgs @('-r', $script:ExpectedRid, '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'build-aot -WhatIf 退出码'
    Assert-Contains $result.Output '模式：aot，动作：build' '包装未固定 aot/build'
    Assert-Contains $result.Output "-r $($script:ExpectedRid)" '包装未透传 -r'
    foreach ($parameter in $script:AotParameters) {
        Assert-Contains $result.Output $parameter "AOT 参数缺失：$parameter"
    }
}

Test-Case '薄包装 run-singlefile 透传 -SelfContained 到 singlefile/run' {
    if (-not $script:ExpectedRid) { return }
    $wrapper = Join-Path $script:ScriptsDir 'run-singlefile.ps1'
    $result = Invoke-Script -ScriptPath $wrapper -ScriptArgs @('-SelfContained', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'run-singlefile -SelfContained -WhatIf 退出码'
    Assert-Contains $result.Output '模式：singlefile，动作：run' '包装未固定 singlefile/run'
    Assert-Contains $result.Output '-p:SelfContained=true' '包装未透传 -SelfContained'
    Assert-Contains $result.Output '[命令] 启动' '缺少启动命令'
}

Test-Case '薄包装 run-release 透传 --clean 到 release/run' {
    $wrapper = Join-Path $script:ScriptsDir 'run-release.ps1'
    $result = Invoke-Script -ScriptPath $wrapper -ScriptArgs @('--clean', '-WhatIf')
    Assert-Equal 0 $result.ExitCode 'run-release --clean -WhatIf 退出码'
    Assert-Contains $result.Output '模式：release，动作：run' '包装未固定 release/run'
    Assert-Order $result.Output 'dotnet clean' 'dotnet build' '包装 --clean 未先于 build'
}

# =============================================================================
# 任务 2.3：脚本/CI 目标框架无残留检查
# =============================================================================

Test-Case '仓库脚本/CI 不得残留旧目标框架' {
    # 通过字符拼接构造旧 TFM，避免断言字符串自身被扫描命中而误报。
    $legacyTfm = 'net' + '8.0'
    $scanRoots = @(
        (Join-Path $script:RepoRoot 'scripts'),
        (Join-Path $script:RepoRoot 'tests\Scripts'),
        (Join-Path $script:RepoRoot '.github')
    )
    $extensions = @('.ps1', '.psm1', '.cmd', '.sh', '.yml', '.yaml')
    $offenders = New-Object 'System.Collections.Generic.List[string]'
    foreach ($root in $scanRoots) {
        if (-not (Test-Path -LiteralPath $root -PathType Container)) { continue }
        $files = Get-ChildItem -LiteralPath $root -Recurse -File -ErrorAction SilentlyContinue
        foreach ($file in $files) {
            if ($extensions -notcontains $file.Extension.ToLowerInvariant()) { continue }
            $relative = [System.IO.Path]::GetRelativePath($script:RepoRoot, $file.FullName)
            if ($relative -match '[\\/](bin|obj)[\\/]') { continue }
            $content = [System.IO.File]::ReadAllText($file.FullName)
            if ($content.IndexOf($legacyTfm, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $offenders.Add($relative)
            }
        }
    }
    Assert-True ($offenders.Count -eq 0) ("以下脚本/CI 仍残留旧目标框架 [$legacyTfm]：" + ($offenders -join '，'))
}

# =============================================================================
# 任务 5.2：失败注入与退出码断言
# =============================================================================

Test-Case 'AC-FAIL-1 桩 dotnet 构建失败 → 退出码 4 且不进入运行阶段' {
    $result = Invoke-ScriptWithDotnetStub -ScriptPath $script:BuildScript `
        -ScriptArgs @('-Mode', 'debug', '-Action', 'run') -BuildExitCode 1
    $script:FailureCodes.Add($result.ExitCode)
    Assert-Equal 4 $result.ExitCode '构建失败应映射为退出码 4'
    Assert-Contains $result.Output 'dotnet 命令执行失败' '缺少构建失败错误信息'
    Assert-NotContains $result.Output '[命令] 启动' '构建失败后不应进入运行阶段'
    Assert-NotContains $result.Output '已在后台启动' '构建失败后不应启动应用'
}

Test-Case '未知参数 → 退出码 2' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'debug', '--bogus')
    $script:FailureCodes.Add($result.ExitCode)
    Assert-Equal 2 $result.ExitCode '未知参数应退出码 2'
    Assert-Contains $result.Output '未知参数' '缺少未知参数中文提示'
}

Test-Case '非法模式 → 退出码 2' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'bogus')
    $script:FailureCodes.Add($result.ExitCode)
    Assert-Equal 2 $result.ExitCode '非法模式应退出码 2'
    Assert-Contains $result.Output '非法模式' '缺少非法模式中文提示'
    Assert-Contains $result.Output 'debug' '缺少可用模式提示'
}

Test-Case '非法 RID → 退出码 2' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'debug', '-r', 'linux-x64', '-WhatIf')
    $script:FailureCodes.Add($result.ExitCode)
    Assert-Equal 2 $result.ExitCode '非法 RID 应退出码 2'
    Assert-Contains $result.Output '不支持的 RID' '缺少非法 RID 中文提示'
}

Test-Case '--no-build 与 --clean 矛盾 → 退出码 2' {
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'debug', '-Action', 'run', '--no-build', '--clean')
    $script:FailureCodes.Add($result.ExitCode)
    Assert-Equal 2 $result.ExitCode '矛盾参数应退出码 2'
    Assert-Contains $result.Output '参数矛盾' '缺少矛盾参数中文提示'
}

Test-Case 'AC-FAIL-2 跨平台 AOT 请求 → 退出码 3' {
    if (-not $script:OppositeRid) { return }
    $result = Invoke-Script -ScriptPath $script:BuildScript -ScriptArgs @('-Mode', 'aot', '-Action', 'build', '-r', $script:OppositeRid, '-WhatIf')
    $script:FailureCodes.Add($result.ExitCode)
    Assert-Equal 3 $result.ExitCode '跨平台 AOT 应退出码 3'
    Assert-Contains $result.Output 'Native AOT 需目标平台本机构建' '缺少跨平台 AOT 中文提示'
    Assert-NotContains $result.Output 'dotnet publish' '跨平台拒绝后不应执行发布'
}

Test-Case 'AC-PARAM-2 --no-build 且产物缺失 → 退出码 5' {
    $result = Invoke-Script -ScriptPath $script:BuildScript `
        -ScriptArgs @('-Mode', 'debug', '-Action', 'run', '--no-build', '-Configuration', '__ImgLibNoSuchConfig__')
    $script:FailureCodes.Add($result.ExitCode)
    Assert-Equal 5 $result.ExitCode '产物缺失应退出码 5'
    Assert-Contains $result.Output '未找到可执行产物' '缺少产物缺失中文提示'
    Assert-Contains $result.Output '--no-build' '缺少 --no-build 修复提示'
}

Test-Case '薄包装防漂移：额外传入 -Mode → 退出码 2' {
    $wrapper = Join-Path $script:ScriptsDir 'run-debug.ps1'
    $result = Invoke-Script -ScriptPath $wrapper -ScriptArgs @('-Mode', 'release')
    $script:FailureCodes.Add($result.ExitCode)
    Assert-Equal 2 $result.ExitCode '包装覆盖 -Mode 应退出码 2'
    Assert-Contains $result.Output '已固定 -Mode/-Action' '缺少防漂移中文提示'
}

Test-Case 'AC-FAIL-3 所有失败路径退出码均非零且落在 {2,3,4,5}' {
    Assert-True ($script:FailureCodes.Count -gt 0) '未收集到任何失败路径退出码'
    foreach ($code in $script:FailureCodes) {
        Assert-True ($code -ne 0) '存在以退出码 0 结束的假成功失败路径'
        Assert-True (@(2, 3, 4, 5) -contains $code) "退出码 $code 不在约定集合 {2,3,4,5}"
    }
}

# ── 汇总与门禁 ──────────────────────────────────────────────────────────
Write-Host ''
foreach ($message in $script:FailureMessages) {
    Write-Host $message -ForegroundColor Red
}
Write-Host ('测试汇总：总数 {0}，通过 {1}，失败 {2}' -f $script:Total, $script:Passed, $script:Failed) -ForegroundColor Cyan

if ($script:Failed -gt 0) { exit 1 }
exit 0