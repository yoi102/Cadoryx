param([Parameter(Mandatory=$true)][string]$Publish,[Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'process-compat.ps1')
$cadPublish=[IO.Path]::GetFullPath($Publish)
$cadOutput=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $cadOutput){throw "Evidence already exists: $cadOutput"}
$cadStart=[Diagnostics.ProcessStartInfo]::new()
$cadStart.FileName=Join-Path $cadPublish 'Cadoryx.wpf.exe'
$cadStart.WorkingDirectory=$cadPublish
$cadStart.UseShellExecute=$false
$cadStart.CreateNoWindow=$true
$cadStart.WindowStyle='Hidden'
Set-CadProcessArguments -StartInfo $cadStart -Arguments @('--b11-native-projection-smoke',$cadOutput)
Set-CadProcessEnvironment -StartInfo $cadStart -Name 'CADORYX_SMOKE_BUTTON_INPUT' -Value 'automation-invoke'
Set-CadProcessEnvironment -StartInfo $cadStart -Name 'PATH' -Value "$env:WINDIR\System32;$env:WINDIR;$env:ProgramFiles\dotnet"
Remove-CadProcessEnvironmentPattern -StartInfo $cadStart -Pattern '^(CSF_|CASROOT|OCCT)'
$cadRun=[Diagnostics.Process]::Start($cadStart)
try {
    $cadDeadline=[DateTimeOffset]::UtcNow.AddMinutes(6)
    while(!$cadRun.WaitForExit(1000)){if([DateTimeOffset]::UtcNow -gt $cadDeadline){Stop-CadProcessTree $cadRun;throw 'B11 production native projection timed out.'}}
    $cadText=Get-Content -LiteralPath (Join-Path $cadOutput 'result.txt') -Raw
    Write-Output $cadText
    if($cadRun.ExitCode -ne 0 -or !$cadText.StartsWith('PASS:')){throw 'B11 production native projection failed.'}
    if((Get-Item -LiteralPath (Join-Path $cadOutput 'bindings.log')).Length -ne 0){throw 'B11 WPF binding errors.'}
    foreach($cadLanguage in @('en-US','zh-CN','ja-JP')){
        foreach($cadName in @('picker','edge','reject','conic','native')){
            if(!(Test-Path -LiteralPath (Join-Path $cadOutput "$cadName-$cadLanguage.png"))){throw "Missing B11 screenshot: $cadName-$cadLanguage"}
        }
        if(!(Test-Path -LiteralPath (Join-Path $cadOutput "accepted-$cadLanguage.cadoryx"))){throw "Missing B11 saved document: $cadLanguage"}
        foreach($cadKind in 0..2){
            foreach($cadName in @('freeform-edge','freeform-editor')){
                if(!(Test-Path -LiteralPath (Join-Path $cadOutput "$cadName-$cadKind-$cadLanguage.png"))){throw "Missing B11 freeform screenshot: $cadName-$cadKind-$cadLanguage"}
            }
            if(!(Test-Path -LiteralPath (Join-Path $cadOutput "freeform-$cadKind-$cadLanguage.cadoryx"))){throw "Missing B11 freeform saved document: $cadKind-$cadLanguage"}
        }
    }
}finally{$cadRun.Dispose()}
