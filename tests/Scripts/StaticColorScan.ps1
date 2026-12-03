<#
.SYNOPSIS
    硬编码颜色静态扫描：递归扫描 ImgLib.UI 下的 *.axaml，检测
    Foreground / Background / BorderBrush 属性中直接写死的裸 #RRGGBB / #AARRGGBB。

.DESCRIPTION
    验收依据（tasks.md 1.1 / spec §4.4.1、§5.2.5、§7.6 / design §2.2.4、§2.7.1）：
    视图禁止把裸十六进制颜色用于前景/背景/边框，颜色必须引用语义令牌。

    白名单与例外（本脚本的“信任边界”，改动需评审）：
      1) 令牌定义目录 `ImgLib.UI/Themes/**`：这里就是语义令牌的“单一数值真源”，
         必须允许出现字面 hex，否则令牌无从定义。
      2) 数据可视化色白名单：直方图 RGB 图例/路径等属于“数据可视化专用色组”
         （design §2.4.4 风险④：一色一义，不混入 UI signal 语义）。这些颜色
         语义上不是 UI 主题色，故按“文件 + 允许的 hex 集合”精确放行；
         同一文件里其它裸色（如加载指示背景/文字）仍按违规处理，督促后续迁移。

    退出码语义：
      - 默认严格模式：发现任何非白名单裸色 → 退出码 1；否则 0。
      - 基线回归模式（-BaselinePath）：仅当出现“基线之外的新增裸色”才退出码 1；
        基线中已消除的条目只做提示，不判失败（用于“逐批下降至 0”的灰度迁移）。
      - 生成基线（-UpdateBaselinePath）：把当前全部违规写入基线文件并退出 0。

.PARAMETER Root
    仓库根目录，缺省根据脚本位置向上两级推断，避免硬编码盘符，保证 win/mac 跨平台。

.PARAMETER BaselinePath
    基线文件路径（相对/绝对均可）。提供时进入“基线回归模式”。

.PARAMETER UpdateBaselinePath
    将当前违规清单写入该文件（生成/更新基线），写完退出 0。
#>
[CmdletBinding()]
param(
    [Parameter()]
    [string]$Root,

    [Parameter()]
    [string]$BaselinePath,

    [Parameter()]
    [string]$UpdateBaselinePath
)

$ErrorActionPreference = 'Stop'

# 脚本可能被 Windows PowerShell 5.x 直接调用，统一要求 Core 版本以保证跨平台与 .NET 8 支持。
if ($PSVersionTable.PSEdition -ne 'Core') {
    throw '请使用 pwsh（PowerShell 7+）运行本脚本。'
}

# ── 路径解析：全部基于 $PSScriptRoot，避免硬编码盘符 ──
if ([string]::IsNullOrWhiteSpace($Root)) {
    $repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
}
else {
    $repositoryRoot = [System.IO.Path]::GetFullPath($Root)
}

$uiRoot = Join-Path $repositoryRoot 'ImgLib.UI'
if (-not [System.IO.Directory]::Exists($uiRoot)) {
    throw "未找到 ImgLib.UI 目录：$uiRoot"
}

# ── 白名单 1：令牌定义目录（相对仓库根，正斜杠归一化后前缀匹配）──
$tokenDirectoryPrefix = 'ImgLib.UI/Themes/'

# ── 白名单 2：数据可视化色（文件相对路径 → 允许出现的 hex 集合，小写）──
# 仅放行直方图 RGB 图例/路径使用的三个数据色；该文件其它裸色仍应迁移。
$dataVizWhitelist = @{
    'ImgLib.UI/Views/HistogramView.axaml' = @('#ff5252', '#69f0ae', '#448aff')
}

# 匹配 Foreground / Background / BorderBrush 后紧跟的裸 6/8 位十六进制颜色。
$colorAttributeRegex = [regex]'(?<attr>Foreground|Background|BorderBrush)\s*=\s*"(?<color>#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6}))"'

# 将绝对路径转为仓库内相对路径，并统一使用正斜杠，保证跨平台指纹一致。
function Get-NormalizedRelativePath {
    param([Parameter(Mandatory)][string]$FullPath)

    $relative = [System.IO.Path]::GetRelativePath($repositoryRoot, $FullPath)
    return $relative.Replace('\', '/')
}

function Test-IsTokenFile {
    param([Parameter(Mandatory)][string]$RelativePath)
    return $RelativePath.StartsWith($tokenDirectoryPrefix, [System.StringComparison]::OrdinalIgnoreCase)
}

function Test-IsWhitelistedDataVizColor {
    param(
        [Parameter(Mandatory)][string]$RelativePath,
        [Parameter(Mandatory)][string]$Color
    )

    if (-not $dataVizWhitelist.ContainsKey($RelativePath)) {
        return $false
    }

    return $dataVizWhitelist[$RelativePath] -contains $Color.ToLowerInvariant()
}

# ── 扫描：收集违规（保留行号用于报告）与基线指纹（忽略行号，避免行漂移误判）──
$violations = [System.Collections.Generic.List[object]]::new()
$axamlFiles = Get-ChildItem -LiteralPath $uiRoot -Recurse -File -Filter '*.axaml' |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
    Sort-Object FullName

foreach ($file in $axamlFiles) {
    $relativePath = Get-NormalizedRelativePath -FullPath $file.FullName

    if (Test-IsTokenFile -RelativePath $relativePath) {
        continue
    }

    $lines = [System.IO.File]::ReadAllLines($file.FullName)
    for ($index = 0; $index -lt $lines.Length; $index++) {
        $line = $lines[$index]
        foreach ($match in $colorAttributeRegex.Matches($line)) {
            $attribute = $match.Groups['attr'].Value
            $color = $match.Groups['color'].Value

            if (Test-IsWhitelistedDataVizColor -RelativePath $relativePath -Color $color) {
                continue
            }

            $violations.Add([pscustomobject]@{
                    Path      = $relativePath
                    Line      = $index + 1
                    Attribute = $attribute
                    Color     = $color
                    # 指纹不含行号：文件内部调整行序不应被误判为“新增”，只关心“属性+颜色”这一语义组合。
                    Fingerprint = ('{0}|{1}|{2}' -f $relativePath, $attribute, $color.ToLowerInvariant())
                })
        }
    }
}

# 生成基线：写出全部指纹（重复计数由重复行自然体现），并附加说明性注释。
if (-not [string]::IsNullOrWhiteSpace($UpdateBaselinePath)) {
    $updatePath = [System.IO.Path]::GetFullPath($UpdateBaselinePath, $repositoryRoot)
    $updateDirectory = [System.IO.Path]::GetDirectoryName($updatePath)
    if (-not [string]::IsNullOrEmpty($updateDirectory) -and -not [System.IO.Directory]::Exists($updateDirectory)) {
        [System.IO.Directory]::CreateDirectory($updateDirectory) | Out-Null
    }

    $header = @(
        '# 硬编码颜色存量基线（StaticColorScan.ps1）',
        '# 每行一个违规指纹：相对路径|属性|小写hex。改造前记录的历史存量，逐批迁移后应逐步清空。',
        '# 本文件仅用于 StaticColorScan.ps1 的“基线回归模式”，请勿手工随意增删。'
    )
    $fingerprints = $violations | ForEach-Object { $_.Fingerprint } | Sort-Object
    $content = ($header + $fingerprints) -join [System.Environment]::NewLine
    [System.IO.File]::WriteAllText($updatePath, $content + [System.Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))

    Write-Host "已写入存量基线：$updatePath（共 $($violations.Count) 条）" -ForegroundColor Green
    exit 0
}

# 汇总输出（无论哪种模式都打印当前存量，便于人工核对）。
if ($violations.Count -gt 0) {
    Write-Host '硬编码颜色扫描发现以下裸色（文件:行 属性=颜色）：' -ForegroundColor Yellow
    foreach ($violation in $violations) {
        Write-Host ("  {0}:{1}  {2}={3}" -f $violation.Path, $violation.Line, $violation.Attribute, $violation.Color)
    }
}
else {
    Write-Host '硬编码颜色扫描：未发现非白名单裸色。' -ForegroundColor Green
}

# 基线回归模式：只对“超出基线的增量”判失败，实现“存量容忍、新增阻断”。
if (-not [string]::IsNullOrWhiteSpace($BaselinePath)) {
    $resolvedBaseline = [System.IO.Path]::GetFullPath($BaselinePath, $repositoryRoot)
    if (-not [System.IO.File]::Exists($resolvedBaseline)) {
        Write-Host "未找到基线文件：$resolvedBaseline，按严格模式判定。" -ForegroundColor Yellow
    }
    else {
        # 读取基线指纹（过滤注释与空行）。
        $baselineCounts = @{}
        foreach ($baselineLine in [System.IO.File]::ReadAllLines($resolvedBaseline)) {
            $trimmed = $baselineLine.Trim()
            if ([string]::IsNullOrWhiteSpace($trimmed) -or $trimmed.StartsWith('#')) {
                continue
            }
            if ($baselineCounts.ContainsKey($trimmed)) {
                $baselineCounts[$trimmed]++
            }
            else {
                $baselineCounts[$trimmed] = 1
            }
        }

        # 计算当前指纹多重集。
        $currentCounts = @{}
        foreach ($violation in $violations) {
            $key = $violation.Fingerprint
            if ($currentCounts.ContainsKey($key)) {
                $currentCounts[$key]++
            }
            else {
                $currentCounts[$key] = 1
            }
        }

        # 新增 = 当前计数超过基线计数的部分。
        $newOffenders = [System.Collections.Generic.List[string]]::new()
        foreach ($key in $currentCounts.Keys) {
            $allowed = 0
            if ($baselineCounts.ContainsKey($key)) { $allowed = $baselineCounts[$key] }
            if ($currentCounts[$key] -gt $allowed) {
                $newOffenders.Add(('{0}（新增 {1} 处）' -f $key, ($currentCounts[$key] - $allowed)))
            }
        }

        # 已消除 = 基线中存在但当前不足的部分（仅提示，不判失败）。
        $resolved = [System.Collections.Generic.List[string]]::new()
        foreach ($key in $baselineCounts.Keys) {
            $current = 0
            if ($currentCounts.ContainsKey($key)) { $current = $currentCounts[$key] }
            if ($baselineCounts[$key] -gt $current) {
                $resolved.Add(('{0}（已减少 {1} 处）' -f $key, ($baselineCounts[$key] - $current)))
            }
        }

        if ($resolved.Count -gt 0) {
            Write-Host '基线中已有条目被消除（可收紧基线）：' -ForegroundColor Cyan
            foreach ($item in $resolved) { Write-Host "  $item" -ForegroundColor Cyan }
        }

        if ($newOffenders.Count -gt 0) {
            Write-Host '检测到基线之外的新增裸色：' -ForegroundColor Red
            foreach ($item in $newOffenders) { Write-Host "  $item" -ForegroundColor Red }
            exit 1
        }

        Write-Host "硬编码颜色扫描通过：无新增裸色（当前存量 $($violations.Count) 条，均在基线内）。" -ForegroundColor Green
        exit 0
    }
}

# 严格模式：有任何非白名单裸色即失败。
if ($violations.Count -gt 0) {
    Write-Host "硬编码颜色扫描失败：共发现 $($violations.Count) 处非白名单裸色，请迁移为语义令牌。" -ForegroundColor Red
    exit 1
}

exit 0
