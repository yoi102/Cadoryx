# The checks a build machine runs. It needs the local OCCT.Wrapper feed of NuGet.Config, so a hosted machine without that drive cannot restore.
# -Quick leaves out the integration tests, which take well over an hour. Runs on Windows PowerShell 5.1 and PowerShell 7.
param([ValidateSet('Debug','Release')][string]$Configuration='Release',[switch]$Quick)
$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try{
    $feed=([xml][IO.File]::ReadAllText((Join-Path (Get-Location) 'NuGet.Config'))).configuration.packageSources.add|Where-Object key -like 'occt-wrapper*'
    if(!(Test-Path -LiteralPath $feed.value)){throw "The OCCT.Wrapper feed is not reachable: $($feed.value)"}
    dotnet restore Cadoryx.slnx --locked-mode --nologo -v minimal
    if($LASTEXITCODE -ne 0){throw 'Locked restore failed.'}
    dotnet build Cadoryx.slnx -c $Configuration --no-restore --nologo -v minimal -warnaserror
    if($LASTEXITCODE -ne 0){throw 'Build failed.'}
    & (Join-Path $PSScriptRoot 'update-third-party-notices.ps1') -Check
    $projects=@('Cadoryx.Tests.Unit','Cadoryx.Tests.UI','Cadoryx.Tests.Window')
    if(!$Quick){$projects+='Cadoryx.Tests.Integration'}
    foreach($project in $projects){
        dotnet test $project -c $Configuration --no-build --nologo
        if($LASTEXITCODE -ne 0){throw "$project failed."}
    }
    Write-Output "PASS: $Configuration build and $($projects -join ', ')."
}
finally{Pop-Location}
