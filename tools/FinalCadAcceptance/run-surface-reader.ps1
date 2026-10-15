[CmdletBinding()]
param([ValidateRange(1,100)][int]$CandidateIteration=11,[ValidateRange(1,100)][int]$Iteration=1)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
& $taskPython (Join-Path $PSScriptRoot 'require-followup-runtime.py') $CandidateIteration
if($LASTEXITCODE -ne 0){throw 'Current full/model/recovery terminal evidence required'}
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/require-current-return.ps1')
Assert-CurrentSdkNativeReturn -TaskRoot $taskRoot
. (Join-Path $taskRoot 'artifacts/assert-cad-native-consumers-idle-2.ps1')
$taskUnrelated=@(Assert-CadNativeConsumersIdle)
. (Join-Path $PSScriptRoot 'resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
. (Join-Path $taskRoot 'artifacts/a5-native-binding-helper-1.ps1')
$taskSource=Join-Path $taskRoot 'artifacts/d8-general-surface-1/api-probe2'
$taskQualification=Get-Content (Join-Path $taskSource 'qualification1.json') -Raw|ConvertFrom-Json -DateKind String
foreach($taskRow in $taskQualification.sources){
 if((Get-FileHash $taskRow.original).Hash -cne $taskRow.sha256 -or (Get-FileHash $taskRow.immutable).Hash -cne $taskRow.sha256){throw 'Original reader source drift'}
}
$taskFreezePath=Join-Path $taskRoot ('artifacts/af-final87-'+$CandidateIteration+'/freeze.json')
$taskFreeze=Get-Content $taskFreezePath -Raw|ConvertFrom-Json -DateKind String
if($taskFreeze.version -cne '8.0.1-preview.88'){throw 'Reader requires exact SDK88'}
$taskStage=Join-Path $taskRoot ('artifacts/d8-general-surface-1/native-reader-'+$Iteration)
if(Test-Path $taskStage){throw 'Preserve original surface reader attempt'}
$null=New-Item -ItemType Directory -Path $taskStage
$taskRows=@()
$taskInputs=@($taskQualification.sources | ForEach-Object {@{path=$_.original;sha256=$_.sha256}})
$taskInputs+=@{path=(Join-Path $taskSource 'packages.lock.json');sha256=(Get-FileHash (Join-Path $taskSource 'packages.lock.json')).Hash}
try{
 foreach($taskConfig in @('Release','Debug')){
  $taskOutput=Join-Path $taskStage $taskConfig
  $taskLog=Join-Path $taskStage ($taskConfig+'-build.log')
  & $taskCompiler.path publish (Join-Path $taskSource 'SurfaceApiProbe.csproj') -c $taskConfig -o $taskOutput --disable-build-servers -p:RestoreLockedMode=true -p:UseSharedCompilation=false *> $taskLog
  if($LASTEXITCODE -ne 0){throw 'Reader build failed; preserve log'}
  foreach($taskRow in $taskInputs){if((Get-FileHash $taskRow.path).Hash -cne $taskRow.sha256){throw 'Reader input changed during compilation'}}
  foreach($taskRow in $taskFreeze.managed13){if((Get-FileHash (Join-Path $taskOutput $taskRow.name)).Hash -cne $taskRow.sha256){throw 'Managed SDK payload mismatch'}}
  foreach($taskRow in $taskFreeze.native62){if((Get-FileHash (Join-Path $taskOutput ('occt/'+$taskRow.name))).Hash -cne $taskRow.sha256){throw 'Native SDK payload mismatch'}}
  $taskPayload=@(Get-ChildItem $taskOutput -File -Recurse | ForEach-Object {@{path=$_.FullName;sha256=(Get-FileHash $_.FullName).Hash}})
  $null=Assert-CadNativeConsumersIdle
  $taskResult=Join-Path $taskStage ($taskConfig+'-result')
  $taskBinding=Join-Path $taskStage ($taskConfig+'-loaded-native.json')
  $taskInfo=[Diagnostics.ProcessStartInfo]::new($taskCompiler.path)
  $taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.WindowStyle='Hidden'
  $taskInfo.WorkingDirectory=$taskOutput
  $taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
  foreach($taskArg in @((Join-Path $taskOutput 'SurfaceApiProbe.dll'),'--native-read',$taskResult)){$taskInfo.ArgumentList.Add($taskArg)}
  $taskInfo.Environment['PATH']="$env:WINDIR\System32;$env:WINDIR"
  foreach($taskKey in @($taskInfo.Environment.Keys)){if($taskKey -match '^(CSF_|CASROOT|OCCT|OCCTSHARP)' -or $taskKey -eq 'DOTNET_STARTUP_HOOKS'){$null=$taskInfo.Environment.Remove($taskKey)}}
  $taskProcess=[Diagnostics.Process]::Start($taskInfo)
  $taskStart=[DateTimeOffset]::UtcNow
  $taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync()
  try{
   while(!$taskProcess.WaitForExit(10)){
    if(!(Test-Path $taskBinding)){$null=Save-A5NativeBinding -ProcessId $taskProcess.Id -NativeDirectory (Join-Path $taskOutput 'occt') -Expected $taskFreeze.native62 -OutputPath $taskBinding}
    if(([DateTimeOffset]::UtcNow-$taskStart).TotalSeconds -gt 120){throw 'Reader runtime timed out'}
   }
   $taskExit=$taskProcess.ExitCode
   $taskRows+=@{configuration=$taskConfig;pid=$taskProcess.Id;exitCode=$taskExit;payload=$taskPayload;binding=$taskBinding;result=$taskResult}
  }finally{
   if(!$taskProcess.HasExited){$taskProcess.Kill();$taskProcess.WaitForExit()}
   $taskOut.GetAwaiter().GetResult()|Set-Content (Join-Path $taskStage ($taskConfig+'-stdout.log'))
   $taskErr.GetAwaiter().GetResult()|Set-Content (Join-Path $taskStage ($taskConfig+'-stderr.log'))
   $taskProcess.Dispose()
  }
  if($taskExit -ne 0){throw 'Actual reader failure; retain original fixtures and output'}
  if(!(Test-Path $taskBinding)){throw 'Actual62 modules were not observed; do not infer them from disk'}
  foreach($taskRow in $taskPayload){if((Get-FileHash $taskRow.path).Hash -cne $taskRow.sha256){throw 'Reader runtime payload drift'}}
  $taskActual=Get-Content (Join-Path $taskResult 'result.json') -Raw|ConvertFrom-Json
  if($taskActual.passed -ne 13 -or !$taskActual.nativeReaderExecuted -or $taskActual.applicationFeatureAccepted){throw 'Original13 reader result mismatch'}
 }
 $taskState='BOTH13_NATIVE_READER_PASS_PENDING_INDEPENDENT_AUDIT_NOT_FEATURE_ACCEPTANCE'
}catch{$taskState='FAIL';$taskFailure=$_.Exception.Message;throw}
finally{
 @{state=$taskState;error=$taskFailure;completed=[DateTimeOffset]::UtcNow.ToString('o');compiler=$taskCompiler;inputs=$taskInputs;qualificationSha256=(Get-FileHash (Join-Path $taskSource 'qualification1.json')).Hash;applicationFreeze=@{path=$taskFreezePath;sha256=(Get-FileHash $taskFreezePath).Hash};configurations=$taskRows;unrelatedPreserved=$taskUnrelated;AFComplete=$false}|ConvertTo-Json -Depth 10|Set-Content (Join-Path $taskStage 'terminal.json')
}
