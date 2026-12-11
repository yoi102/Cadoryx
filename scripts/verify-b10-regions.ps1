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
Set-CadProcessArguments -StartInfo $cadStart -Arguments @('--b10-region-offset-smoke',$cadOutput)
Set-CadProcessEnvironment -StartInfo $cadStart -Name 'CADORYX_SMOKE_BUTTON_INPUT' -Value 'automation-invoke'
Set-CadProcessEnvironment -StartInfo $cadStart -Name 'PATH' -Value "$env:WINDIR\System32;$env:WINDIR;$env:ProgramFiles\dotnet"
Remove-CadProcessEnvironmentPattern -StartInfo $cadStart -Pattern '^(CSF_|CASROOT|OCCT)'
$cadRun=[Diagnostics.Process]::Start($cadStart)
try {
    $cadDeadline=[DateTimeOffset]::UtcNow.AddMinutes(4)
    while(!$cadRun.WaitForExit(1000)){if([DateTimeOffset]::UtcNow -gt $cadDeadline){Stop-CadProcessTree $cadRun;throw 'B10 production region offset timed out.'}}
    $cadText=Get-Content -LiteralPath (Join-Path $cadOutput 'result.txt') -Raw
    Write-Output $cadText
    if($cadRun.ExitCode -ne 0 -or !$cadText.StartsWith('PASS:')){throw 'B10 production region offset failed.'}
    if((Get-Item -LiteralPath (Join-Path $cadOutput 'bindings.log')).Length -ne 0){throw 'B10 WPF binding errors.'}
    foreach($cadLanguage in @('en-US','zh-CN','ja-JP')){
        foreach($cadName in @('reject','offset','native')){
            if(!(Test-Path -LiteralPath (Join-Path $cadOutput "$cadName-$cadLanguage.png"))){throw "Missing B10 screenshot: $cadName-$cadLanguage"}
        }
        if(!(Test-Path -LiteralPath (Join-Path $cadOutput "accepted-$cadLanguage.cadoryx"))){throw "Missing B10 saved document: $cadLanguage"}
    }
}finally{$cadRun.Dispose()}