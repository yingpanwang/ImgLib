# 薄包装：build-singlefile.ps1
# 用途：固定 Mode=singlefile、Action=build，透传其余参数至统一入口 build.ps1（单文件发布）。
# 防漂移：薄包装已固定 -Mode/-Action，若透传参数中再次出现则报错拒绝，避免语义被覆盖。
[CmdletBinding()]
param(
    # 除固定项外的其余参数，原样转交给 build.ps1。
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$PassthroughArgs
)

$ErrorActionPreference = 'Stop'

foreach ($item in $PassthroughArgs) {
    if ($item -match '^-{1,2}(mode|action)(=|$)') {
        Write-Host "[错误] 薄包装脚本已固定 -Mode/-Action，禁止额外传入：$item" -ForegroundColor Red
        exit 2
    }
}

& (Join-Path $PSScriptRoot 'build.ps1') -Mode singlefile -Action build -RemainingArgs $PassthroughArgs
exit $LASTEXITCODE
