# The checks a build machine runs. It needs the local OCCT.Wrapper feed of NuGet.Config, so a hosted machine without that drive cannot restore.
# -Quick leaves out the integration tests, which take well over an hour. Runs on Windows PowerShell 5.1 and PowerShell 7.
param(
    [ValidateSet('Debug','Release')][string]$Configuration='Release',
    [switch]$Quick,
    [string]$ArtifactsPath,
    [switch]$PublishAvalonia,
    [switch]$BuildTools
)
$ErrorActionPreference='Stop'
$cadRoot = Split-Path -Parent $PSScriptRoot
Push-Location $cadRoot
try{
    $feed=([xml][IO.File]::ReadAllText((Join-Path (Get-Location) 'NuGet.Config'))).configuration.packageSources.add|Where-Object key -like 'occt-wrapper*'
    if(!(Test-Path -LiteralPath $feed.value)){throw "The OCCT.Wrapper feed is not reachable: $($feed.value)"}
    $artArgs = @()
    $noticeArgs = @{ Check = $true }
    if($ArtifactsPath){
        $ArtifactsPath = [IO.Path]::GetFullPath($ArtifactsPath)
        $artArgs = @('--artifacts-path', $ArtifactsPath)
        $noticeArgs.ArtifactsPath = $ArtifactsPath
    }
    dotnet restore Cadoryx.slnx --locked-mode @artArgs --nologo -v minimal
    if($LASTEXITCODE -ne 0){throw 'Locked restore failed.'}
    dotnet build Cadoryx.slnx -c $Configuration --no-restore @artArgs --nologo -v minimal -warnaserror
    if($LASTEXITCODE -ne 0){throw 'Build failed.'}
    & (Join-Path $PSScriptRoot 'update-third-party-notices.ps1') @noticeArgs
    & (Join-Path $PSScriptRoot 'update-third-party-notices.ps1') -Application Cadoryx.Avalonia @noticeArgs
    $projects=@('Cadoryx.Tests.Unit','Cadoryx.Tests.UI','Cadoryx.Tests.Window','Cadoryx.Tests.Avalonia')
    if(!$Quick){$projects+='Cadoryx.Tests.Integration'}
    foreach($project in $projects){
        # A test host that crashes in native code leaves a dump and the test it was running.
        dotnet test $project -c $Configuration --no-build @artArgs --nologo --blame-crash --blame-crash-dump-type mini
        if($LASTEXITCODE -ne 0){throw "$project failed."}
    }
    if($PublishAvalonia){
        if(!$ArtifactsPath){throw '-PublishAvalonia requires -ArtifactsPath so NativeAOT outputs stay off the C: repo tree.'}
        $avaOut = Join-Path $ArtifactsPath 'publish-avalonia'
        dotnet publish Cadoryx.Avalonia/Cadoryx.Avalonia.csproj -c $Configuration -r win-x64 --artifacts-path $ArtifactsPath -o $avaOut --nologo -v minimal
        if($LASTEXITCODE -ne 0){throw 'Avalonia NativeAOT publish failed.'}
    }
    if($BuildTools){
        $toolArgs = @{ Configuration = $Configuration; Locked = $true }
        if($ArtifactsPath){ $toolArgs.ArtifactsPath = $ArtifactsPath }
        & (Join-Path $PSScriptRoot 'build-tools.ps1') @toolArgs
    }
    Write-Output "PASS: $Configuration build, WPF+Avalonia notices, and $($projects -join ', ')."
}
finally{Pop-Location}
