[CmdletBinding()]
param(
    # 待解析的 TRX 位置。三者都支持：
    #   1) 目录：递归查找其下所有 *.trx；
    #   2) 单个 .trx 文件；
    #   3) 含通配符的路径（如 artifacts/**/*.trx）。
    # 默认取当前工作目录下的 TestResults。
    [Parameter()]
    [string[]]$TestResultsPath = @('TestResults'),

    # 允许的最少测试总数；默认 1，意味着“零测试”一律判定为失败（REQ-QUALITY-001）。
    [Parameter()]
    [ValidateRange(0, [int]::MaxValue)]
    [int]$MinimumTestCount = 1
)

$ErrorActionPreference = 'Stop'

# 本脚本依赖 PowerShell 7+ 的跨平台行为与操作符，需用 pwsh 运行。
if ($PSVersionTable.PSEdition -ne 'Core') {
    throw '请使用 pwsh 运行本脚本；Windows PowerShell 5.x 不支持跨平台的 TRX 验证流程。'
}

# “失败类”计数：任意一项大于 0 都必须判定失败（REQ-QUALITY-002）。
$failureCounterNames = @('failed', 'error', 'timeout', 'aborted')
# 仅用于日志展示、不单独构成失败的计数。
$informationalCounterNames = @(
    'passed', 'executed', 'inconclusive', 'notExecuted',
    'notRunnable', 'disconnected', 'warning'
)

<#
.SYNOPSIS
    读取 TRX 中 ResultSummary/Counters 的某个整型属性；缺失或无法解析时按 0 处理。
.DESCRIPTION
    不同测试运行器对 Counters 的属性集合可能不完全一致，因此对缺失属性退化为 0，
    避免因可选属性缺省而误报。
#>
function Get-CounterValue {
    param(
        [Parameter(Mandatory)][System.Xml.XmlElement]$Counters,
        [Parameter(Mandatory)][string]$Name
    )

    $attribute = $Counters.Attributes[$Name]
    if ($null -eq $attribute) {
        return 0
    }

    $value = 0
    if ([int]::TryParse($attribute.Value, [ref]$value)) {
        return $value
    }

    return 0
}

# ── 1. 收集所有待解析的 TRX 文件（去重、排序，保证输出稳定）──
$trxFiles = [System.Collections.Generic.List[string]]::new()
$missingInputs = [System.Collections.Generic.List[string]]::new()

foreach ($inputPath in $TestResultsPath) {
    if ([string]::IsNullOrWhiteSpace($inputPath)) {
        continue
    }

    if (Test-Path -LiteralPath $inputPath -PathType Container) {
        $found = Get-ChildItem -LiteralPath $inputPath -Recurse -File -Filter '*.trx' -ErrorAction SilentlyContinue
        foreach ($file in $found) {
            $trxFiles.Add($file.FullName)
        }
        continue
    }

    if (Test-Path -LiteralPath $inputPath -PathType Leaf) {
        $trxFiles.Add((Resolve-Path -LiteralPath $inputPath).Path)
        continue
    }

    if ($inputPath -match '[*?]') {
        $found = Get-ChildItem -Path $inputPath -File -ErrorAction SilentlyContinue
        foreach ($file in $found) {
            $trxFiles.Add($file.FullName)
        }
        continue
    }

    $missingInputs.Add($inputPath)
}

$uniqueTrx = @($trxFiles | Sort-Object -Unique)

$problems = [System.Collections.Generic.List[string]]::new()

foreach ($missing in $missingInputs) {
    $problems.Add("测试结果路径不存在：$missing")
}

if ($uniqueTrx.Count -eq 0) {
    Write-Host "[失败] 未找到任何 TRX 测试结果文件：$($TestResultsPath -join ', ')" -ForegroundColor Red
    Write-Host '提示：请先运行 dotnet test --logger "trx;LogFileName=<名称>.trx" --results-directory <目录>。' -ForegroundColor Yellow
    exit 1
}

# ── 2. 逐个解析 TRX，累计总数并收集失败/错误 ──
$totalSum = 0
$failureSum = 0
$resultFailureSum = 0

Write-Host '===== TRX 测试结果校验 =====' -ForegroundColor Cyan

foreach ($trx in $uniqueTrx) {
    $relative = [System.IO.Path]::GetFileName($trx)

    try {
        # 使用 XmlDocument.LoadXml 读取字符串，规避不同 BOM/编码导致的 [xml] 强制转换差异。
        $xml = [System.Xml.XmlDocument]::new()
        $xml.LoadXml([System.IO.File]::ReadAllText($trx))
    }
    catch {
        $problems.Add("无法解析 TRX：$relative（$($_.Exception.Message)）")
        Write-Host "  [失败] $relative 解析异常" -ForegroundColor Red
        continue
    }

    # 用 local-name() 选择节点，兼容带/不带默认命名空间的 TRX。
    $countersNode = $xml.SelectSingleNode('/*[local-name()="TestRun"]/*[local-name()="ResultSummary"]/*[local-name()="Counters"]')
    $resultNodes = @($xml.SelectNodes('/*[local-name()="TestRun"]/*[local-name()="Results"]/*[local-name()="UnitTestResult"]'))

    # 以计数器 total 为主；若计数器缺失但存在逐条结果，则以逐条结果数量作为总数兜底。
    $counterTotal = 0
    $counterFailures = 0
    if ($null -ne $countersNode) {
        $counterTotal = Get-CounterValue -Counters $countersNode -Name 'total'
        foreach ($name in $failureCounterNames) {
            $counterFailures += Get-CounterValue -Counters $countersNode -Name $name
        }
    }

    # 额外从逐条 UnitTestResult 的 outcome 统计失败，作为计数器的交叉校验。
    $resultFailures = 0
    foreach ($result in $resultNodes) {
        $outcome = $result.GetAttribute('outcome')
        if ($outcome -in @('Failed', 'Error', 'Aborted', 'Timeout')) {
            $resultFailures++
        }
    }

    $fileTotal = [Math]::Max($counterTotal, $resultNodes.Count)
    $fileFailures = [Math]::Max($counterFailures, $resultFailures)

    $totalSum += $fileTotal
    $failureSum += $fileFailures
    $resultFailureSum += $resultFailures

    # 逐文件日志：展示总数与各类计数，便于 CI 排障。
    $detailParts = @("总数=$fileTotal", "失败类=$fileFailures")
    if ($null -ne $countersNode) {
        foreach ($name in $informationalCounterNames) {
            $detailParts += "$name=$(Get-CounterValue -Counters $countersNode -Name $name)"
        }
    }
    Write-Host ("  {0}: {1}" -f $relative, ($detailParts -join ', '))

    # 单个文件零测试同样视为异常：很可能是测试发现失败而非“真的没有测试”。
    if ($fileTotal -eq 0) {
        $problems.Add("TRX 未包含任何测试（total=0）：$relative")
    }

    if ($fileFailures -gt 0) {
        $problems.Add("TRX 存在失败/错误（失败类=$fileFailures）：$relative")
    }
}

Write-Host '-----------------------------' -ForegroundColor Cyan
Write-Host ("汇总：测试总数={0}，失败类合计={1}（逐条结果失败={2}）" -f $totalSum, $failureSum, $resultFailureSum)

# ── 3. 全局断言：总数必须达标且失败/错误为零 ──
if ($totalSum -lt $MinimumTestCount) {
    $problems.Add("测试总数 $totalSum 小于要求的最小值 $MinimumTestCount（零测试或测试发现失败）")
}

if ($failureSum -gt 0) {
    $problems.Add("测试存在失败或错误，合计 $failureSum 项")
}

if ($problems.Count -gt 0) {
    Write-Host '测试结果校验失败：' -ForegroundColor Red
    foreach ($problem in $problems) {
        Write-Host " - $problem" -ForegroundColor Red
    }
    exit 1
}

Write-Host "测试结果校验通过：共 $totalSum 个测试，失败/错误 0。" -ForegroundColor Green
exit 0
