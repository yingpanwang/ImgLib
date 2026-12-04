<#
.SYNOPSIS
    亚克力表面静态门禁：校验「强亚克力同屏 ≤3」「内容层视图禁止 acrylic-*」「禁止玻璃叠玻璃（嵌套）」三条规则。

.DESCRIPTION
    验收依据（tasks.md 5.12；spec §4.1.4 / §5.4.1 / AC8 / AC12；design §2.4.6）：
    1) 强表面预算：按「视图文件 + 同屏归属组」统计元素级 acrylic-strong，每组 ≤3；
    2) 内容层禁入：预览画布/缩略图内容/直方图图元/预设列表等内容层视图文件中不得出现任何 acrylic-* 样式类；
    3) 玻璃不叠玻璃：任一挂 acrylic-* 的元素，其 XAML 子元素不得再出现 acrylic-*（静态结构层面）。

    说明：
    - 本脚本只解析视图层 XAML 的「元素 Classes 属性」，不把样式选择器字符串（如 Styles/Acrylic.axaml
      中的 `Border.acrylic-strong`）误判为表面，避免与样式定义混淆；
    - 静态扫描是运行时预算（AcrylicSurfaceBudget）与真机视觉复核之外的第三重保障，三者互补；
    - 「同屏归属组」表示在正常使用中可同时出现在同一屏幕的视图集合（如主窗口外壳 + Toast + 进度卡）。

.PARAMETER Root
    仓库根目录，缺省根据脚本位置向上两级推断，避免硬编码盘符，保证 win/mac 跨平台。

.PARAMETER MaxStrongPerGroup
    每组允许的最大强亚克力表面数量，默认 3（design §2.4.6）。

.NOTES
    退出码：0 = 通过；1 = 违规。
#>
[CmdletBinding()]
param(
    [Parameter()]
    [string]$Root,

    [Parameter()]
    [ValidateRange(1, 99)]
    [int]$MaxStrongPerGroup = 3
)

$ErrorActionPreference = 'Stop'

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

# ── 强亚克力前缀/类名常量 ──
$acrylicPrefix = 'acrylic-'
$strongClass = 'acrylic-strong'

# ── 同屏归属组：文件（相对仓库根，正斜杠）→ 组名。未列出的文件按自身路径独立成组。──
# 分组含义：正常使用时可同时出现在同一屏幕的视图集合（用于「强表面同屏 ≤3」统计）。
$fileToScreenGroup = @{
    'ImgLib.UI/MainWindow.axaml'                     = '主窗口默认屏'
    'ImgLib.UI/Views/ToastView.axaml'                = '主窗口默认屏'
    'ImgLib.UI/Views/Export/ExportProgressView.axaml' = '主窗口默认屏'
    'ImgLib.UI/Views/Export/ExportDialog.axaml'      = '导出对话框'
    'ImgLib.UI/Views/SettingsWindow.axaml'           = '设置窗口'
    'ImgLib.UI/Views/FolderPickerDialog.axaml'       = '文件夹选择'
    'ImgLib.UI/Views/WatermarkPresetsWindow.axaml'   = '水印预设'
    'ImgLib.UI/Views/HistogramView.axaml'            = '直方图'
}

# ── 内容层视图（禁止出现任何 acrylic-*）：预览画布/缩略图内容/直方图图元/预设列表 ──
# 依据 design §2.5 通用约束 2 与 tasks.md 5.5「内容层排除清单」。
$contentLayerFiles = @(
    'ImgLib.UI/Views/GalleryView.axaml',
    'ImgLib.UI/Views/WatermarkDesignView.axaml',
    'ImgLib.UI/Views/ImgListBoxView.axaml',
    'ImgLib.UI/Views/ImgListBoxItemViewCompat.axaml',
    'ImgLib.UI/Views/HistogramView.axaml',
    'ImgLib.UI/Views/WatermarkSettingListView.axaml'
)

function Get-NormalizedRelativePath {
    param([Parameter(Mandatory)][string]$FullPath)
    $relative = [System.IO.Path]::GetRelativePath($repositoryRoot, $FullPath)
    return $relative.Replace('\', '/')
}

# 读取元素上 Classes 属性中的样式类集合（仅精确匹配 local name = Classes，忽略 Classes.selected 等附加属性）。
function Get-ElementClasses {
    param([Parameter(Mandatory)][System.Xml.XmlElement]$Element)
    $result = [System.Collections.Generic.List[string]]::new()
    foreach ($attribute in $Element.Attributes) {
        if ($attribute.LocalName -eq 'Classes') {
            foreach ($token in ($attribute.Value -split '\s+')) {
                if (-not [string]::IsNullOrWhiteSpace($token)) {
                    $result.Add($token)
                }
            }
        }
    }
    return $result
}

function Test-HasAcrylicClass {
    param([Parameter(Mandatory)][System.Xml.XmlElement]$Element)
    foreach ($class in (Get-ElementClasses -Element $Element)) {
        if ($class.StartsWith($acrylicPrefix, [System.StringComparison]::Ordinal)) {
            return $true
        }
    }
    return $false
}

# ── 收集待扫描视图：MainWindow.axaml + Views/**（排除 Styles/Themes 样式定义）──
$viewFiles = [System.Collections.Generic.List[System.IO.FileInfo]]::new()
$mainWindowPath = Join-Path $uiRoot 'MainWindow.axaml'
if ([System.IO.File]::Exists($mainWindowPath)) {
    $viewFiles.Add([System.IO.FileInfo]::new($mainWindowPath))
}
$viewsDirectory = Join-Path $uiRoot 'Views'
if ([System.IO.Directory]::Exists($viewsDirectory)) {
    foreach ($file in (Get-ChildItem -LiteralPath $viewsDirectory -Recurse -File -Filter '*.axaml' |
            Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } | Sort-Object FullName)) {
        $viewFiles.Add($file)
    }
}

$failures = [System.Collections.Generic.List[string]]::new()
$strongCountByFile = @{}
$strongFilesByGroup = @{}

foreach ($file in $viewFiles) {
    $relativePath = Get-NormalizedRelativePath -FullPath $file.FullName

    $document = [System.Xml.XmlDocument]::new()
    $document.PreserveWhitespace = $false
    try {
        $document.Load($file.FullName)
    }
    catch {
        $failures.Add("XAML 解析失败，无法进行亚克力门禁校验：$relativePath（$($_.Exception.Message)）")
        continue
    }

    $elements = $document.SelectNodes('//*')

    # 统计本文件的 acrylic-* 元素与 acrylic-strong 元素；并做嵌套检查。
    $strongCount = 0
    $isContentLayer = $contentLayerFiles -contains $relativePath

    foreach ($element in $elements) {
        if ($element -isnot [System.Xml.XmlElement]) { continue }
        if (-not (Test-HasAcrylicClass -Element $element)) { continue }

        $classes = Get-ElementClasses -Element $element
        $tag = $element.LocalName

        if ($classes -contains $strongClass) {
            $strongCount++
        }

        # 内容层视图禁止出现任何 acrylic-*。
        if ($isContentLayer) {
            $failures.Add("内容层视图禁止亚克力样式：$relativePath 的 <$tag> 含 [$($classes -join ' ')]")
        }

        # 玻璃不叠玻璃：任一 acrylic 元素的后代不得再含 acrylic。
        $descendantAcrylic = $element.SelectNodes('.//*') | Where-Object {
            $_ -is [System.Xml.XmlElement] -and (Test-HasAcrylicClass -Element $_)
        }
        if ($null -ne $descendantAcrylic -and @($descendantAcrylic).Count -gt 0) {
            $child = @($descendantAcrylic)[0]
            $childClasses = Get-ElementClasses -Element $child
            $failures.Add("禁止亚克力嵌套：$relativePath 的 <$tag> 挂载亚克力后，子元素 <$($child.LocalName)> 又含 [$($childClasses -join ' ')]")
        }
    }

    $strongCountByFile[$relativePath] = $strongCount

    $groupName = '文件:' + $relativePath
    if ($fileToScreenGroup.ContainsKey($relativePath)) {
        $groupName = $fileToScreenGroup[$relativePath]
    }
    if (-not $strongFilesByGroup.ContainsKey($groupName)) {
        $strongFilesByGroup[$groupName] = [System.Collections.Generic.List[string]]::new()
    }
    for ($i = 0; $i -lt $strongCount; $i++) {
        $strongFilesByGroup[$groupName].Add($relativePath)
    }
}

# ── 规则 1：强表面同屏 ≤ MaxStrongPerGroup ──
foreach ($groupName in ($strongFilesByGroup.Keys | Sort-Object)) {
    $count = $strongFilesByGroup[$groupName].Count
    if ($count -gt $MaxStrongPerGroup) {
        $detail = ($strongFilesByGroup[$groupName] | Sort-Object -Unique) -join ', '
        $failures.Add("强亚克力超预算：同屏组「$groupName」共 $count 个强表面（上限 $MaxStrongPerGroup），涉及文件：$detail")
    }
}

# ── 汇总输出 ──
Write-Host '亚克力表面静态扫描（强表面同屏/内容层/嵌套）：' -ForegroundColor Cyan
foreach ($groupName in ($strongFilesByGroup.Keys | Sort-Object)) {
    $count = $strongFilesByGroup[$groupName].Count
    Write-Host ("  组「{0}」acrylic-strong = {1}（上限 {2}）" -f $groupName, $count, $MaxStrongPerGroup)
}

if ($failures.Count -gt 0) {
    Write-Host '亚克力表面静态门禁失败：' -ForegroundColor Red
    foreach ($failure in $failures) {
        Write-Host " - $failure" -ForegroundColor Red
    }
    exit 1
}

Write-Host "亚克力表面静态门禁通过：强表面每组 ≤$MaxStrongPerGroup，内容层无 acrylic-*，无嵌套亚克力。" -ForegroundColor Green
exit 0
