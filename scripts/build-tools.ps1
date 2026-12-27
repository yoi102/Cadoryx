# Builds every tracked project under tools/ and reports pass or fail for each. None of them is in Cadoryx.slnx.
# It only builds: it runs no probe and opens no window. Runs on Windows PowerShell 5.1 and PowerShell 7.
#   scripts/build-tools.ps1                      all projects, Release
#   scripts/build-tools.ps1 -Filter *Thread*     projects whose path matches
#   scripts/build-tools.ps1 -Locked              restore in locked mode, as a build machine does
#   scripts/build-tools.ps1 -Csv results.csv     also write the results to a file
param([ValidateSet('Debug','Release')][string]$Configuration='Release',[string]$Filter='*',[switch]$Locked,[string]$Csv,[string]$LogDirectory,[string]$ArtifactsPath)
$ErrorActionPreference='Stop'
if($Csv){$Csv=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Csv)}
if($LogDirectory){$LogDirectory=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($LogDirectory);$null=New-Item -ItemType Directory -Force -Path $LogDirectory}
Push-Location (Split-Path -Parent $PSScriptRoot)
try{
    $feed=([xml][IO.File]::ReadAllText((Join-Path (Get-Location) 'NuGet.Config'))).configuration.packageSources.add|Where-Object key -like 'occt-wrapper*'
    if($feed -and !(Test-Path -LiteralPath $feed.value)){throw "The OCCT.Wrapper feed is not reachable: $($feed.value)"}
    $projects=@(git ls-files -- 'tools/*.csproj'|Where-Object{$_ -like $Filter}|Sort-Object)
    if($LASTEXITCODE -ne 0){throw 'git ls-files failed.'}
    if($projects.Count -eq 0){throw "No tracked tools project matches $Filter."}
    $results=@()
    foreach($project in $projects){
        $restore=@('restore',$project,'--nologo','-v','minimal');if($Locked){$restore+='--locked-mode'}
        if($ArtifactsPath){$restore+=@('--artifacts-path',[IO.Path]::GetFullPath($ArtifactsPath))}
        $clock=[Diagnostics.Stopwatch]::StartNew();$errors=0;$warnings=0;$first=''
        $output=@(& dotnet $restore);$code=$LASTEXITCODE
        $build=@('build',$project,'-c',$Configuration,'--no-restore','--nologo','-v','minimal')
        if($ArtifactsPath){$build+=@('--artifacts-path',[IO.Path]::GetFullPath($ArtifactsPath))}
        if($code -eq 0){$output+=@(& dotnet $build);$code=$LASTEXITCODE}
        $errorLines=@($output|Where-Object{$_ -match '(^|[\s:])error [A-Z]+\d*\s*:|: error :'}|Sort-Object -Unique)
        $warningLines=@($output|Where-Object{$_ -match '(^|[\s:])warning [A-Z]+\d*\s*:|: warning :'}|Sort-Object -Unique)
        $errors=$errorLines.Count;$warnings=$warningLines.Count
        if($errors -gt 0){$first=([string]$errorLines[0]).Trim()}elseif($code -ne 0){$first=[string]($output|Select-Object -Last 1)}
        if($LogDirectory){[IO.File]::WriteAllLines((Join-Path $LogDirectory (($project -replace '[\\/]','_')+'.log')),[string[]]@($output|ForEach-Object{[string]$_}))}
        $result=New-Object PSObject -Property @{Project=$project;Passed=($code -eq 0);Errors=$errors;Warnings=$warnings;Seconds=[int]$clock.Elapsed.TotalSeconds;First=$first}
        $results+=$result
        $status='PASS';if(!$result.Passed){$status='FAIL'}
        Write-Output ("{0} {1} ({2} errors, {3} warnings, {4} s)" -f $status,$project,$errors,$warnings,$result.Seconds)
        if(!$result.Passed){Write-Output "     $first"}
    }
    if($Csv){$results|Select-Object Project,Passed,Errors,Warnings,Seconds,First|Export-Csv -LiteralPath $Csv -NoTypeInformation -Encoding UTF8}
    $failed=@($results|Where-Object{!$_.Passed})
    Write-Output ("{0} projects: {1} built, {2} failed." -f $results.Count,($results.Count-$failed.Count),$failed.Count)
    if($failed.Count -gt 0){throw "$($failed.Count) tools projects did not build."}
}
finally{Pop-Location}
