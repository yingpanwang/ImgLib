# =============================================================================
# ImgLib 构建与运行脚本 — 公共函数库（_common.ps1）
#
# 用途：为统一入口 build.ps1 提供可复用的公共能力，包含：
#   1. 结构化日志与配色（ScriptLogger：Section/Info/Warn/Error/Elapsed）；
#   2. 计时辅助（Start-Stopwatch / Show-Elapsed）；
#   3. GNU 风格参数归一化（--clean / --no-build / --help 等）；
#   4. RID 推断与合法性校验（win-x64 / osx-arm64）；
#   5. 前置体检（PSEdition、dotnet、AOT 原生工具链、平台×RID 匹配）；
#   6. 命令组装与执行器（数组 splatting 调用 dotnet / 前台运行可执行文件）。
#
# 说明：本文件由 build.ps1 以 dot-source 方式加载，函数间无全局副作用，
#       不硬编码任何个人绝对路径，仓库根统一由 $PSScriptRoot 推导。
# =============================================================================
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

# ── 日志与配色（对应设计中的 ScriptLogger）─────────────────────────────
# 前缀与配色约定：Cyan/Yellow/Red/DarkGray，前缀 [模式]/[步骤]/[错误]/[环境]。
function Write-Section {
    param([Parameter(Mandatory)][string]$Text)
    Write-Host "[步骤] $Text" -ForegroundColor Cyan
}

function Write-Info {
    param([Parameter(Mandatory)][string]$Text)
    Write-Host "[模式] $Text" -ForegroundColor Cyan
}

function Write-Warn {
    param([Parameter(Mandatory)][string]$Text)
    Write-Host "[环境] $Text" -ForegroundColor Yellow
}

function Write-ErrorLog {
    param([Parameter(Mandatory)][string]$Text)
    Write-Host "[错误] $Text" -ForegroundColor Red
}

function Write-Env {
    param([Parameter(Mandatory)][string]$Text)
    Write-Host "[环境] $Text" -ForegroundColor DarkGray
}

# ── 计时辅助 ──────────────────────────────────────────────────────────
function Start-Stopwatch {
    return [System.Diagnostics.Stopwatch]::StartNew()
}

function Show-Elapsed {
    param([Parameter(Mandatory)][System.Diagnostics.Stopwatch]$Stopwatch)
    $Stopwatch.Stop()
    Write-Host ("[耗时] 总耗时 {0:N2} 秒" -f $Stopwatch.Elapsed.TotalSeconds) -ForegroundColor DarkGray
}

# ── GNU 风格参数归一化 ────────────────────────────────────────────────
# PowerShell 原生参数绑定可识别单字参数（如 --clean/--help），但无法把
# 带连字符的多词参数（如 --no-build/--self-contained）映射到驼峰命名，
# 这些会落入 RemainingArgs。此处把剩余参数统一归一化为规范名。
# 返回对象：Flags（开关集合）、Values（取值集合）、Unknown（无法识别项）。
function Resolve-GnuArguments {
    param([string[]]$Arguments)

    $flags = @{}
    $values = @{}
    $unknown = New-Object System.Collections.Generic.List[string]

    $flagMap = @{
        'clean'          = 'Clean'
        'nobuild'        = 'NoBuild'
        'selfcontained'  = 'SelfContained'
        'withaotsmoke'   = 'WithAotSmoke'
        'background'     = 'Background'
        'whatif'         = 'WhatIf'
        'help'           = 'Help'
        'h'              = 'Help'
    }
    $valueMap = @{
        'mode'              = 'Mode'
        'action'            = 'Action'
        'configuration'     = 'Configuration'
        'runtimeidentifier' = 'RuntimeIdentifier'
        'rid'               = 'RuntimeIdentifier'
        'r'                 = 'RuntimeIdentifier'
        'timeoutminutes'    = 'TimeoutMinutes'
    }

    if (-not $Arguments -or $Arguments.Count -eq 0) {
        return [pscustomobject]@{ Flags = $flags; Values = $values; Unknown = @() }
    }

    $i = 0
    while ($i -lt $Arguments.Count) {
        $token = $Arguments[$i]
        if ([string]::IsNullOrWhiteSpace($token) -or -not $token.StartsWith('-')) {
            $unknown.Add($token)
            $i++
            continue
        }

        $key = $null
        $inlineValue = $null
        if ($token -match '^--?([^=]+)=(.*)$') {
            $key = $Matches[1]
            $inlineValue = $Matches[2]
        }
        else {
            $key = ($token -replace '^-+', '')
        }

        $normalized = ($key -replace '-', '').ToLowerInvariant()

        if ($flagMap.ContainsKey($normalized)) {
            $flags[$flagMap[$normalized]] = $true
            $i++
            continue
        }

        if ($valueMap.ContainsKey($normalized)) {
            $canonical = $valueMap[$normalized]
            if ($null -ne $inlineValue) {
                $values[$canonical] = $inlineValue
                $i++
            }
            else {
                if ($i + 1 -ge $Arguments.Count) {
                    $unknown.Add("$token（缺少取值）")
                    $i++
                }
                else {
                    $values[$canonical] = $Arguments[$i + 1]
                    $i += 2
                }
            }
            continue
        }

        $unknown.Add($token)
        $i++
    }

    return [pscustomobject]@{ Flags = $flags; Values = $values; Unknown = @($unknown) }
}

# ── RID 推断与合法性校验 ──────────────────────────────────────────────
# 留空时按当前平台推断；仅接受 win-x64 / osx-arm64；其他值明确报错。
function Get-RuntimeIdentifier {
    param([string]$RuntimeIdentifier)

    if ([string]::IsNullOrWhiteSpace($RuntimeIdentifier)) {
        if ($IsWindows) {
            return 'win-x64'
        }
        elseif ($IsMacOS) {
            return 'osx-arm64'
        }
        else {
            throw '当前平台无法自动推断 RID（本仓库仅验证 win-x64 / osx-arm64），请显式指定受支持的 RID。'
        }
    }

    $valid = @('win-x64', 'osx-arm64')
    if ($valid -notcontains $RuntimeIdentifier) {
        throw "不支持的 RID：$RuntimeIdentifier。仅支持 win-x64 / osx-arm64（Linux 未验证/不支持）。"
    }

    return $RuntimeIdentifier
}

# ── 目标框架（TFM）动态解析 ────────────────────────────────────────────
# 单一真源：脚本不再硬编码任何具体 TFM，而是在运行时解析
# “项目有效目标框架”，以适配 Directory.Build.props 的升级与项目级覆盖。
# 解析优先级（对应 design §2.3.1）：
#   1. dotnet msbuild <csproj> -getProperty:TargetFramework（最可靠，含 props/条件属性）；
#   2. 回退解析仓库根 Directory.Build.props 的 <TargetFramework>；
#   3. 若两者均存在且不一致，或均为空 → 抛出可读中文错误，防止“props 与项目覆盖不一致”。
# 返回：非空 TFM 字符串（如 net10.0）；失败抛出中文异常。
function Get-TargetFramework {
    param(
        [Parameter(Mandatory)][string]$ProjectPath,
        [Parameter(Mandatory)][string]$RepositoryRoot
    )

    if (-not (Test-Path -LiteralPath $ProjectPath -PathType Leaf)) {
        throw "无法解析目标框架：找不到项目文件 $ProjectPath。"
    }

    # 1) 优先通过 dotnet msbuild 解析项目有效 TFM。
    $msbuildTfm = $null
    $dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($dotnetCommand) {
        # -getProperty 仅输出属性值；stderr 丢弃，stdout 逐行提取形如 net10.0 的 TFM。
        $rawLines = & dotnet msbuild $ProjectPath -getProperty:TargetFramework -nologo 2>$null
        if ($LASTEXITCODE -eq 0 -and $rawLines) {
            $candidateLine = @($rawLines) |
                ForEach-Object { ([string]$_).Trim() } |
                Where-Object { $_ -match '^net[0-9]+(\.[0-9]+)?(-[A-Za-z0-9]+)?$' } |
                Select-Object -Last 1
            if ($candidateLine) { $msbuildTfm = $candidateLine }
        }
    }

    # 2) 解析 Directory.Build.props 作为回退与交叉校验来源。
    $propsTfm = $null
    $propsPath = Join-Path $RepositoryRoot 'Directory.Build.props'
    if (Test-Path -LiteralPath $propsPath -PathType Leaf) {
        $propsText = [System.IO.File]::ReadAllText($propsPath)
        $propsMatch = [System.Text.RegularExpressions.Regex]::Match(
            $propsText,
            '<TargetFramework>\s*([^<]+?)\s*</TargetFramework>')
        if ($propsMatch.Success -and -not [string]::IsNullOrWhiteSpace($propsMatch.Groups[1].Value)) {
            $propsTfm = $propsMatch.Groups[1].Value.Trim()
        }
    }

    # 3) 冲突检测：msbuild 与 props 都解析到值但彼此不一致 → 拒绝继续（防不一致）。
    if ($msbuildTfm -and $propsTfm -and ($msbuildTfm -ne $propsTfm)) {
        throw "目标框架不一致：dotnet msbuild 解析为 '$msbuildTfm'，而 Directory.Build.props 声明为 '$propsTfm'。请修正项目级 TargetFramework 覆盖，保持单一真源。"
    }

    $tfm = if ($msbuildTfm) { $msbuildTfm } elseif ($propsTfm) { $propsTfm } else { $null }
    if ([string]::IsNullOrWhiteSpace($tfm)) {
        throw '无法解析目标框架：dotnet msbuild 与 Directory.Build.props 均未能提供有效的 TargetFramework。'
    }

    return $tfm
}

# ── 前置体检 ──────────────────────────────────────────────────────────
function Assert-PowerShellCore {
    if ($PSVersionTable.PSEdition -ne 'Core') {
        throw '请改用 pwsh（PowerShell 7+）运行本脚本；Windows PowerShell 5.x 无法正确加载本项目。'
    }
}

function Assert-RidPlatformMatch {
    param([Parameter(Mandatory)][string]$RuntimeIdentifier)

    $expected = $null
    if ($IsWindows) { $expected = 'win-x64' }
    elseif ($IsMacOS) { $expected = 'osx-arm64' }

    if (-not $expected) {
        throw 'Native AOT 仅在 Windows（win-x64）/ macOS（osx-arm64）本机受支持。'
    }
    if ($RuntimeIdentifier -ne $expected) {
        throw "Native AOT 需目标平台本机构建：当前平台仅支持 $expected，请求为 $RuntimeIdentifier。请在目标平台本机执行。"
    }
}

function Test-DotnetAvailable {
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $command) {
        throw '未找到 dotnet 命令，请安装匹配目标 TFM 的 SDK 并确保其位于 PATH 中。'
    }
    & dotnet --version *> $null
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet 命令不可用（dotnet --version 退出码 $LASTEXITCODE），请检查 .NET SDK 安装。"
    }
    return $command.Source
}

# AOT 原生工具链探测：Windows 探测 vswhere/MSVC（复用 Add-VswhereToPath 思路），
# macOS 探测 xcode-select 与 clang。缺失时给出可操作的安装/PATH 建议。
function Test-AotToolchain {
    if ($IsWindows) {
        $installerRoots = @()
        if (${env:ProgramFiles(x86)}) {
            $installerRoots += (Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer')
        }
        if ($env:ProgramFiles) {
            $installerRoots += (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\Installer')
        }

        $vswherePath = $null
        foreach ($dir in $installerRoots) {
            $candidate = Join-Path $dir 'vswhere.exe'
            if (Test-Path -LiteralPath $candidate) {
                if ($env:PATH -notlike "*$dir*") {
                    $env:PATH = "$dir;$env:PATH"
                }
                Write-Env "检测到 vswhere，已加入 PATH：$dir"
                $vswherePath = $candidate
                break
            }
        }
        if (-not $vswherePath) {
            $cmd = Get-Command vswhere.exe -ErrorAction SilentlyContinue
            if ($cmd) { $vswherePath = $cmd.Source }
        }
        if (-not $vswherePath) {
            throw '未检测到 vswhere.exe / Visual Studio 生成工具，Native AOT 需要 MSVC 工具链。请安装 Visual Studio 2022 的“使用 C++ 的桌面开发”工作负载，或确保 vswhere.exe 位于 PATH 中。'
        }
        return
    }
    elseif ($IsMacOS) {
        $xcode = Get-Command xcode-select -ErrorAction SilentlyContinue
        if (-not $xcode) {
            throw '未检测到 xcode-select，Native AOT 需要 Xcode 命令行工具。请运行：xcode-select --install。'
        }
        & xcode-select -p *> $null
        if ($LASTEXITCODE -ne 0) {
            throw '未检测到有效的 Xcode 路径，请运行：xcode-select --install 后重试。'
        }
        $clang = Get-Command clang -ErrorAction SilentlyContinue
        if (-not $clang) {
            throw '未检测到 clang，Native AOT 需要 Clang 编译器。请安装 Xcode 命令行工具。'
        }
        return
    }
    else {
        throw 'Native AOT 仅支持 Windows / macOS 平台。'
    }
}

# 综合前置体检：PSEdition、dotnet 始终校验；AOT 额外校验平台×RID 与原生工具链。
# -SkipAotToolchain：dry-run(-WhatIf) 时跳过原生工具链探测，但仍保留平台×RID 匹配校验，
# 以便在任意机器上仅检查发布命令，同时仍能拒绝跨平台 AOT 请求。
function Invoke-Preflight {
    param(
        [Parameter(Mandatory)][string]$Mode,
        [Parameter(Mandatory)][string]$RuntimeIdentifier,
        [switch]$SkipAotToolchain
    )

    Assert-PowerShellCore
    Test-DotnetAvailable | Out-Null

    if ($Mode -eq 'aot') {
        Assert-RidPlatformMatch -RuntimeIdentifier $RuntimeIdentifier
        if (-not $SkipAotToolchain) {
            Test-AotToolchain
        }
    }
}

# ── 命令组装（与 CI build.yml 逐项对齐，单一真实来源）──────────────────
# 清理命令：debug/release 仅 -c；aot/singlefile 追加 -r <RID>。
function New-CleanArguments {
    param(
        [Parameter(Mandatory)][string]$ProjectPath,
        [Parameter(Mandatory)][string]$Configuration,
        [string]$RuntimeIdentifier = ''
    )
    $cmdArgs = @('clean', $ProjectPath, '-c', $Configuration)
    if (-not [string]::IsNullOrWhiteSpace($RuntimeIdentifier)) {
        $cmdArgs += @('-r', $RuntimeIdentifier)
    }
    return $cmdArgs
}

# Native AOT 发布参数：11 项 -p 参数逐项对齐 .github/workflows/build.yml:223-240。
# 注意：不额外追加 -p:SelfContained（PublishAot 默认自包含，与 CI 保持一致）。
function New-AotPublishArguments {
    param(
        [Parameter(Mandatory)][string]$ProjectPath,
        [Parameter(Mandatory)][string]$Configuration,
        [Parameter(Mandatory)][string]$RuntimeIdentifier
    )
    return @(
        'publish', $ProjectPath,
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
}

# 框架依赖单文件发布参数：3 项 -p 参数逐项对齐 .github/workflows/build.yml:211-220。
# 默认 SelfContained=false；传入 -SelfContained 时改 true；不叠加 AOT。
function New-SingleFilePublishArguments {
    param(
        [Parameter(Mandatory)][string]$ProjectPath,
        [Parameter(Mandatory)][string]$Configuration,
        [Parameter(Mandatory)][string]$RuntimeIdentifier,
        [bool]$SelfContained = $false
    )
    $selfContainedValue = if ($SelfContained) { 'true' } else { 'false' }
    return @(
        'publish', $ProjectPath,
        '-c', $Configuration,
        '-r', $RuntimeIdentifier,
        "-p:SelfContained=$selfContainedValue",
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true'
    )
}

# ── 执行器与退出码收敛 ────────────────────────────────────────────────
# 构造带退出码的异常，供入口统一映射（构建失败→4，运行失败→5）。
function New-ExitException {
    param(
        [Parameter(Mandatory)][int]$Code,
        [Parameter(Mandatory)][string]$Message
    )
    $exception = [System.Exception]::new($Message)
    $exception.Data['ExitCode'] = $Code
    return $exception
}

# 以数组 splatting 方式执行 dotnet（不拼接裸命令，避免注入）。
# 失败即抛出携带退出码 4 的异常，由入口捕获退出，绝不“假成功”。
function Invoke-Dotnet {
    param(
        [Parameter(Mandatory)][string[]]$Arguments,
        [switch]$WhatIf
    )

    $display = 'dotnet ' + ($Arguments -join ' ')
    Write-Host "[命令] $display" -ForegroundColor DarkGray

    if ($WhatIf) {
        return
    }

    & dotnet @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) {
        $code = $LASTEXITCODE
        throw (New-ExitException -Code 4 -Message "dotnet 命令执行失败（退出码 $code）：$display")
    }
}

# 启动目标可执行文件：前台阻塞回传退出码；-Background 后台启动即返回。
# 产物缺失或启动失败抛出携带退出码 5 的异常。
function Invoke-Executable {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [switch]$Background
    )

    if (-not (Test-Path -LiteralPath $FilePath -PathType Leaf)) {
        throw (New-ExitException -Code 5 -Message "未找到可执行产物：$FilePath")
    }

    if ($Background) {
        try {
            Start-Process -FilePath $FilePath | Out-Null
        }
        catch {
            throw (New-ExitException -Code 5 -Message "后台启动失败：$($_.Exception.Message)")
        }
        Write-Info "已在后台启动：$FilePath"
        return 0
    }

    try {
        & $FilePath | Out-Host
        $runExitCode = $LASTEXITCODE
    }
    catch {
        throw (New-ExitException -Code 5 -Message "启动失败：$($_.Exception.Message)")
    }

    if ($null -eq $runExitCode) { $runExitCode = 0 }
    if ($runExitCode -ne 0) {
        Write-Warn "应用已退出，退出码：$runExitCode"
    }
    return $runExitCode
}
