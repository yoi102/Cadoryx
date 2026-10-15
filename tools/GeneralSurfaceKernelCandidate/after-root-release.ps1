[CmdletBinding()]
param([Parameter(Mandatory)][int]$PreviousTestHostId)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
$taskStage=Join-Path $taskRoot 'artifacts/d8-root-combined-debug1'
if(Test-Path $taskStage){throw 'Preserve existing Debug attempt'}
$taskPrevious=Get-Process -Id $PreviousTestHostId -ErrorAction Stop
if($taskPrevious.Path -cne (Join-Path $taskRoot 'Cadoryx.Tests/bin/Release/net10.0/testhost.exe')){throw 'Unexpected preceding testhost'}
$null=New-Item -ItemType Directory -Path $taskStage
$taskSources=@(& git -C $taskRoot ls-files --cached --others --exclude-standard)|Sort-Object -Unique|
 Where-Object {$_ -match '\.(cs|csproj|props|targets|resx|json|slnx)$' -and $_ -notmatch '^(docs|capability-evidence)/'}|
 ForEach-Object {@{path=$_;sha256=(Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash}}
@{previousPid=$taskPrevious.Id;previousStarted=$taskPrevious.StartTime.ToUniversalTime().ToString('o');
 sources=$taskSources;AFComplete=$false}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskStage 'start.json')
while(!$taskPrevious.WaitForExit(1000)){}
& $taskPython (Join-Path $PSScriptRoot 'audit-root.py') d8-root-finite-related-release1
if($LASTEXITCODE -ne 0){throw 'Original Release regression must pass before Debug'}
foreach($taskSource in $taskSources){if((Get-FileHash -LiteralPath (Join-Path $taskRoot $taskSource.path)).Hash -cne $taskSource.sha256){throw 'Queued source changed'}}
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
$taskBuildLog=Join-Path $taskStage 'build.log'
& $taskCompiler.path build (Join-Path $taskRoot 'Cadoryx.slnx') -c Debug -p:RestoreLockedMode=true -p:UseSharedCompilation=false --disable-build-servers -m:1 -v:minimal *> $taskBuildLog
if($LASTEXITCODE -ne 0){throw 'Debug build failed'}
$taskBuildText=Get-Content $taskBuildLog -Raw
if($taskBuildText -cnotmatch '0 Warning\(s\)' -or $taskBuildText -cnotmatch '0 Error\(s\)'){throw 'Debug build must have zero warnings/errors'}
foreach($taskSource in $taskSources){if((Get-FileHash -LiteralPath (Join-Path $taskRoot $taskSource.path)).Hash -cne $taskSource.sha256){throw 'Build source changed'}}
. (Join-Path $taskRoot 'artifacts/a5-native-binding-helper-1.ps1')
$taskFreeze=Get-Content (Join-Path $taskRoot 'artifacts/af-final87-11/freeze.json') -Raw|ConvertFrom-Json
$taskPayload=Join-Path $taskRoot 'Cadoryx.Tests/bin/Debug/net10.0'
$taskInfo=[Diagnostics.ProcessStartInfo]::new($taskCompiler.path)
$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
foreach($taskArg in @('vstest',(Join-Path $taskPayload 'Cadoryx.Tests.dll'),'/TestCaseFilter:FullyQualifiedName~Cadoryx.Tests.FiniteSurface|FullyQualifiedName~Cadoryx.Tests.GeneralFiniteSurfaceProductTests','/Logger:trx;LogFileName=runtime.trx',('/ResultsDirectory:'+$taskStage))){$taskInfo.ArgumentList.Add($taskArg)}
$taskProcess=[Diagnostics.Process]::Start($taskInfo)
$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync()
try{
 while(!$taskProcess.WaitForExit(1000)){
  if(!(Test-Path (Join-Path $taskStage 'loaded-native.json'))){
   foreach($taskHost in @(Get-Process testhost -ErrorAction SilentlyContinue)){
    if($taskHost.Path -ceq (Join-Path $taskPayload 'testhost.exe')){
     $null=Save-A5NativeBinding -ProcessId $taskHost.Id -NativeDirectory (Join-Path $taskPayload 'occt') -Expected $taskFreeze.native62 -OutputPath (Join-Path $taskStage 'loaded-native.json')
    }
   }
  }
 }
 $taskOut.GetAwaiter().GetResult()|Set-Content (Join-Path $taskStage 'stdout.log')
 $taskErr.GetAwaiter().GetResult()|Set-Content (Join-Path $taskStage 'stderr.log')
 @{exitCode=$taskProcess.ExitCode;finishedUtc=[DateTimeOffset]::UtcNow.ToString('o');AFComplete=$false}|ConvertTo-Json|Set-Content (Join-Path $taskStage 'exit.json')
 if($taskProcess.ExitCode -ne 0){throw 'Current Debug regression failed; preserve failure'}
 & $taskPython (Join-Path $PSScriptRoot 'audit-root.py') d8-root-combined-debug1
 if($LASTEXITCODE -ne 0){throw 'Debug exact-name/native audit failed'}
}finally{$taskProcess.Dispose()}
