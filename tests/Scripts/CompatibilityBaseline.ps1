[CmdletBinding()]
param(
    [Parameter()]
    [ValidateSet('Generate', 'Verify')]
    [string]$Mode = 'Verify',

    [Parameter()]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -ne 'Core') {
    throw '请使用 pwsh 运行本脚本；Windows PowerShell 5.x 无法加载本项目程序集。'
}

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))

# 复用脚本层 TFM 动态解析器：程序集搜索目录随“项目有效目标框架”变化，禁止硬编码具体版本。
. (Join-Path (Join-Path $repositoryRoot 'scripts') '_common.ps1')
$targetFramework = Get-TargetFramework -ProjectPath (Join-Path (Join-Path $repositoryRoot 'ImgLib.UI') 'ImgLib.UI.csproj') -RepositoryRoot $repositoryRoot

$apiDirectory = Join-Path $repositoryRoot 'tests\Baselines\PublicApi'
$xamlBaselinePath = Join-Path $repositoryRoot 'tests\Baselines\Xaml\compiled-bindings.txt'
$utf8WithoutBom = [System.Text.UTF8Encoding]::new($false)

function Format-TypeName {
    param([Parameter(Mandatory)][System.Type]$Type)

    if ($Type.IsGenericParameter) {
        return $Type.Name
    }

    if ($Type.IsByRef) {
        return "$(Format-TypeName $Type.GetElementType())&"
    }

    if ($Type.IsPointer) {
        return "$(Format-TypeName $Type.GetElementType())*"
    }

    if ($Type.IsArray) {
        return "$(Format-TypeName $Type.GetElementType())[$([string]::new(',', $Type.GetArrayRank() - 1))]"
    }

    if ($Type.IsGenericType) {
        $definitionName = $Type.GetGenericTypeDefinition().FullName.Replace('+', '.')
        $tickIndex = $definitionName.IndexOf('`')
        if ($tickIndex -ge 0) {
            $definitionName = $definitionName.Substring(0, $tickIndex)
        }

        $arguments = $Type.GetGenericArguments() | ForEach-Object { Format-TypeName $_ }
        return "$definitionName<$($arguments -join ', ')>"
    }

    return ($Type.FullName ?? $Type.Name).Replace('+', '.')
}

function Test-PublicType {
    param([Parameter(Mandatory)][System.Type]$Type)

    if ($Type.IsNested) {
        return $Type.IsNestedPublic -and (Test-PublicType $Type.DeclaringType)
    }

    return $Type.IsPublic
}

function Get-Visibility {
    param([Parameter(Mandatory)][System.Reflection.MethodBase]$Method)

    if ($Method.IsPublic) {
        return 'public'
    }

    if ($Method.IsFamilyOrAssembly) {
        return 'protected internal'
    }

    return 'protected'
}

function Test-VisibleMethod {
    param([System.Reflection.MethodBase]$Method)

    return $null -ne $Method -and ($Method.IsPublic -or $Method.IsFamily -or $Method.IsFamilyOrAssembly)
}

function Format-Constant {
    param([object]$Value)

    if ($null -eq $Value) {
        return 'null'
    }

    if ($Value -is [string]) {
        return '"' + $Value.Replace('\', '\\').Replace('"', '\"') + '"'
    }

    if ($Value -is [char]) {
        return "'$Value'"
    }

    if ($Value -is [bool]) {
        return $Value.ToString().ToLowerInvariant()
    }

    if ($Value -is [System.Enum]) {
        return "$(Format-TypeName $Value.GetType()).$Value"
    }

    return [System.Convert]::ToString($Value, [System.Globalization.CultureInfo]::InvariantCulture)
}

function Format-Parameter {
    param([Parameter(Mandatory)][System.Reflection.ParameterInfo]$Parameter)

    $defaultValue = ''
    if ($Parameter.HasDefaultValue) {
        $defaultValue = " = $(Format-Constant $Parameter.DefaultValue)"
    }

    return "$(Format-TypeName $Parameter.ParameterType) $($Parameter.Name)$defaultValue"
}

function Get-TypeKind {
    param([Parameter(Mandatory)][System.Type]$Type)

    $cloneMethod = $Type.GetMethod('<Clone>$', [System.Reflection.BindingFlags]'Instance,Public,NonPublic')
    $recordPrefix = if ($null -ne $cloneMethod) { 'record ' } else { '' }

    if ($Type.IsInterface) {
        return 'interface'
    }

    if ($Type.IsEnum) {
        return 'enum'
    }

    if ($Type.IsValueType) {
        return "${recordPrefix}struct"
    }

    if ($Type.IsAbstract -and $Type.IsSealed) {
        return 'static class'
    }

    if ($Type.IsAbstract) {
        return "abstract ${recordPrefix}class"
    }

    if ($Type.IsSealed) {
        return "sealed ${recordPrefix}class"
    }

    return "${recordPrefix}class"
}

function Get-PublicApiLines {
    param([Parameter(Mandatory)][System.Reflection.Assembly]$Assembly)

    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Instance,Static,DeclaredOnly'
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("# $($Assembly.GetName().Name) public API baseline v1")

    $types = $Assembly.GetTypes() | Where-Object { Test-PublicType $_ } | Sort-Object FullName
    foreach ($type in $types) {
        $typeName = Format-TypeName $type
        $kind = Get-TypeKind $type
        $inherited = [System.Collections.Generic.List[string]]::new()

        if ($null -ne $type.BaseType -and $type.BaseType -notin @([object], [System.ValueType], [System.Enum])) {
            $inherited.Add((Format-TypeName $type.BaseType))
        }

        $type.GetInterfaces() |
            ForEach-Object { Format-TypeName $_ } |
            Sort-Object -Unique |
            ForEach-Object { $inherited.Add($_) }

        $inheritance = if ($inherited.Count -gt 0) { " : $($inherited -join ', ')" } else { '' }
        $lines.Add("public $kind $typeName$inheritance")

        foreach ($field in ($type.GetFields($flags) | Sort-Object Name)) {
            if (-not ($field.IsPublic -or $field.IsFamily -or $field.IsFamilyOrAssembly)) {
                continue
            }

            $visibility = if ($field.IsPublic) { 'public' } elseif ($field.IsFamily) { 'protected' } else { 'protected internal' }
            $modifier = if ($field.IsLiteral) { ' const' } elseif ($field.IsStatic -and $field.IsInitOnly) { ' static readonly' } elseif ($field.IsStatic) { ' static' } elseif ($field.IsInitOnly) { ' readonly' } else { '' }
            $value = if ($field.IsLiteral) { " = $(Format-Constant $field.GetRawConstantValue())" } else { '' }
            $lines.Add("  $visibility$modifier $(Format-TypeName $field.FieldType) $($field.Name)$value")
        }

        foreach ($constructor in ($type.GetConstructors($flags) | Where-Object { Test-VisibleMethod $_ })) {
            $parameters = ($constructor.GetParameters() | ForEach-Object { Format-Parameter $_ }) -join ', '
            $staticPrefix = if ($constructor.IsStatic) { 'static ' } else { '' }
            $lines.Add("  $(Get-Visibility $constructor) $staticPrefix$typeName($parameters)")
        }

        foreach ($property in ($type.GetProperties($flags) | Sort-Object Name)) {
            $getter = $property.GetMethod
            $setter = $property.SetMethod
            $visibleAccessor = @($getter, $setter) | Where-Object { Test-VisibleMethod $_ } | Select-Object -First 1
            if ($null -eq $visibleAccessor) {
                continue
            }

            $accessors = @()
            if (Test-VisibleMethod $getter) {
                $accessors += "$(Get-Visibility $getter) get;"
            }
            if (Test-VisibleMethod $setter) {
                $accessors += "$(Get-Visibility $setter) set;"
            }

            $indexParameters = $property.GetIndexParameters()
            $indexer = if ($indexParameters.Count -gt 0) {
                "[$(($indexParameters | ForEach-Object { Format-Parameter $_ }) -join ', ')]"
            } else {
                ''
            }
            $staticPrefix = if ($visibleAccessor.IsStatic) { 'static ' } else { '' }
            $virtualSuffix = if ($visibleAccessor.IsVirtual -and -not $visibleAccessor.IsFinal) { ' virtual' } else { '' }
            $lines.Add("  $(Get-Visibility $visibleAccessor) $staticPrefix$(Format-TypeName $property.PropertyType) $($property.Name)$indexer$virtualSuffix { $($accessors -join ' ') }")
        }

        foreach ($event in ($type.GetEvents($flags) | Sort-Object Name)) {
            $adder = $event.AddMethod
            if (-not (Test-VisibleMethod $adder)) {
                continue
            }

            $lines.Add("  $(Get-Visibility $adder) event $(Format-TypeName $event.EventHandlerType) $($event.Name)")
        }

        $methods = $type.GetMethods($flags) |
            Where-Object {
                (Test-VisibleMethod $_) -and
                ((-not $_.IsSpecialName) -or $_.Name.StartsWith('op_'))
            } |
            Sort-Object Name, ToString

        foreach ($method in $methods) {
            $genericArguments = ''
            if ($method.IsGenericMethod) {
                $genericArguments = "<$(($method.GetGenericArguments() | ForEach-Object { $_.Name }) -join ', ')>"
            }

            $parameters = ($method.GetParameters() | ForEach-Object { Format-Parameter $_ }) -join ', '
            $staticPrefix = if ($method.IsStatic) { 'static ' } else { '' }
            $virtualSuffix = if ($method.IsVirtual -and -not $method.IsFinal) { ' virtual' } else { '' }
            $lines.Add("  $(Get-Visibility $method) $staticPrefix$(Format-TypeName $method.ReturnType) $($method.Name)$genericArguments($parameters)$virtualSuffix")
        }

        $lines.Add('')
    }

    return $lines
}

function Get-XamlBaselineLines {
    $uiRoot = Join-Path $repositoryRoot 'ImgLib.UI'
    $files = Get-ChildItem -Path $uiRoot -Recurse -Filter '*.axaml' | Sort-Object FullName
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('# ImgLib.UI XAML compiled-binding baseline v1')
    $lines.Add('REQUIRED-TYPE ImgLib.UI.ViewModels.Design.Deisgn_MainWindowViewModel')
    # 当前视图使用正确拼写的新命令；旧拼写命令由独立夹具保证编译绑定仍有效。
    $lines.Add('REQUIRED-BINDING ImgLib.UI/Views/WatermarkSettingsView.axaml SaveWatermarkSettingsCommand')
    $lines.Add('REQUIRED-BINDING ImgLib.UI/Views/Compatibility/LegacyWatermarkSaveBindings.axaml SaveWartermarkSettingsCommand')

    foreach ($file in $files) {
        $relativePath = [System.IO.Path]::GetRelativePath($repositoryRoot, $file.FullName).Replace('\', '/')
        $normalizedText = [System.IO.File]::ReadAllText($file.FullName).Replace("`r`n", "`n").Replace("`r", "`n")
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try {
            $hash = [System.BitConverter]::ToString($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($normalizedText))).Replace('-', '')
        }
        finally {
            $sha.Dispose()
        }
        $lines.Add("FILE $hash $relativePath")

        $textLines = $normalizedText -split "`n"
        for ($index = 0; $index -lt $textLines.Count; $index++) {
            $bindingMatches = [System.Text.RegularExpressions.Regex]::Matches(
                $textLines[$index],
                '(?<name>[\w:.-]+)\s*=\s*"(?<value>\{Binding[^"]*\})"')
            foreach ($match in $bindingMatches) {
                $lines.Add("BINDING ${relativePath}:$($index + 1): $($match.Groups['name'].Value)=$($match.Groups['value'].Value)")
            }

            $dataTypeMatches = [System.Text.RegularExpressions.Regex]::Matches(
                $textLines[$index],
                'x:DataType\s*=\s*"([^"]+)"')
            foreach ($match in $dataTypeMatches) {
                $lines.Add("BINDING ${relativePath}:$($index + 1): x:DataType=$($match.Groups[1].Value)")
            }
        }
    }

    # 当前视图必须绑定新拼写命令，防止误退回旧名。
    $mainXaml = Join-Path $uiRoot 'Views\WatermarkSettingsView.axaml'
    if (-not [System.IO.File]::ReadAllText($mainXaml).Contains('SaveWatermarkSettingsCommand')) {
        throw '当前视图未使用正确拼写的新保存命令。'
    }

    # 旧拼写命令的 XAML 编译绑定必须持续可编译，由专用夹具承担校验。
    $legacyFixture = Join-Path $uiRoot 'Views\Compatibility\LegacyWatermarkSaveBindings.axaml'
    if (-not [System.IO.File]::Exists($legacyFixture)) {
        throw '缺少旧拼写保存命令的 XAML 编译绑定夹具。'
    }
    if (-not [System.IO.File]::ReadAllText($legacyFixture).Contains('SaveWartermarkSettingsCommand')) {
        throw '旧拼写保存命令的 XAML 绑定入口已丢失。'
    }

    return $lines
}

function Write-OrVerifyBaseline {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter()][object[]]$Lines
    )

    $content = ($Lines -join "`n") + "`n"
    if ($Mode -eq 'Generate') {
        $parent = Split-Path -Parent $Path
        [System.IO.Directory]::CreateDirectory($parent) | Out-Null
        [System.IO.File]::WriteAllText($Path, $content, $utf8WithoutBom)
        Write-Host "已生成：$Path"
        return
    }

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "基线不存在：$Path。请先以 -Mode Generate 生成并审查基线。"
    }

    $expected = [System.IO.File]::ReadAllText($Path).Replace("`r`n", "`n").Replace("`r", "`n")
    if ($expected -cne $content) {
        $actualPath = "$Path.actual"
        [System.IO.File]::WriteAllText($actualPath, $content, $utf8WithoutBom)
        throw "基线不一致：$Path。实际结果已写入 $actualPath，请审查后显式更新基线。"
    }

    Write-Host "已校验：$Path"
}

$searchDirectories = @(
    [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot "ImgLib\bin\$Configuration\$targetFramework")),
    [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot "ImgLib.UI\bin\$Configuration\$targetFramework"))
)

foreach ($directory in $searchDirectories) {
    if (-not [System.IO.Directory]::Exists($directory)) {
        throw "找不到编译输出目录：$directory。请先执行 dotnet build ImgLib.sln -c $Configuration。"
    }
}

$assemblyResolver = [System.ResolveEventHandler] {
    param($sender, $eventArgs)

    $fileName = [System.Reflection.AssemblyName]::new($eventArgs.Name).Name + '.dll'
    foreach ($directory in $searchDirectories) {
        $candidate = Join-Path $directory $fileName
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return [System.Reflection.Assembly]::LoadFrom($candidate)
        }
    }

    return $null
}

[System.AppDomain]::CurrentDomain.add_AssemblyResolve($assemblyResolver)
try {
    $assemblyPaths = @(
        (Join-Path $searchDirectories[0] 'ImgLib.dll'),
        (Join-Path $searchDirectories[1] 'ImgLib.UI.dll')
    )
    $allApiText = [System.Text.StringBuilder]::new()

    foreach ($assemblyPath in $assemblyPaths) {
        if (-not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
            throw "找不到程序集：$assemblyPath"
        }

        $assembly = [System.Reflection.Assembly]::LoadFrom($assemblyPath)
        $apiLines = Get-PublicApiLines $assembly
        [void]$allApiText.AppendLine(($apiLines -join "`n"))
        Write-OrVerifyBaseline -Path (Join-Path $apiDirectory "$($assembly.GetName().Name).public-api.txt") -Lines $apiLines
    }

    $requiredContracts = @(
        'ImgLib.ImageService',
        'ImgLib.Models.ImageFile',
        'ImgLib.Models.RAWFile',
        'ImgLib.Models.JpegFile',
        'ImgLib.Models.PngFile',
        'ImgLib.Models.ExifInfo',
        'ImgLib.Models.NikonExifInfo',
        'ImgLib.Models.VirtualFile',
        'ImgLib.ImageGenService',
        'SaveWartermarkSettingsCommand',
        'ImgLib.UI.ViewModels.Design.Deisgn_MainWindowViewModel'
    )
    $apiText = $allApiText.ToString()
    foreach ($contract in $requiredContracts) {
        if (-not $apiText.Contains($contract)) {
            throw "必需公共兼容契约未进入基线：$contract"
        }
    }

    $xamlLines = Get-XamlBaselineLines
    Write-OrVerifyBaseline -Path $xamlBaselinePath -Lines $xamlLines
    Write-Host "B0 公共 API 与 XAML 基线 $Mode 完成。"
}
finally {
    [System.AppDomain]::CurrentDomain.remove_AssemblyResolve($assemblyResolver)
}
