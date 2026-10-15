#requires -Version 7.4
[CmdletBinding()]
param(
 [ValidateSet('Start','Complete','Plan','Verify','Apply')][string]$Mode='Plan',
 [string]$RunId,
 [string]$Family='cadoryx',
 [ValidateSet('Passed','Failed')][string]$Outcome='Passed',
 [string]$QualificationReceipt,
 [ValidateRange(4,100)][int]$KeepNewest=4,
 [string]$PlanPath,
 [string]$PlanSha256,
 [switch]$Pinned,
 [switch]$DirectPhysical
)
$ErrorActionPreference='Stop'
$Outcome=if($Outcome -ieq 'Passed'){'Passed'}else{'Failed'}
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if(!(Test-Path -LiteralPath (Join-Path $taskRoot 'Cadoryx.slnx'))){throw 'Run from a Cadoryx checkout'}
. (Join-Path $PSScriptRoot 'ArtifactStorage.ps1')
$taskStorage=Get-CadoryxArtifactStorage $taskRoot
$taskPhysicalRoot=$taskStorage.Cache
$taskCacheRoot=Join-Path $taskPhysicalRoot 'runs'
$taskStateRoot=Join-Path $taskRoot '.local/artifact-retention'
$taskEvidenceRoot=Join-Path $taskRoot '.local/evidence'
if($PlanPath){$PlanPath=[IO.Path]::GetFullPath($PlanPath,$taskRoot)}
if(Test-Path -LiteralPath (Join-Path $taskStateRoot 'manual-cleanup.lock')){
 if(!$DirectPhysical -or $Mode -cnotin @('Start','Complete')){throw 'User manual cleanup is active; do not create alias runs or prune runs'}
 Assert-CadoryxDirectWorkAllowed $taskRoot
}
$null=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical:$DirectPhysical

function Assert-Id([string]$Value){
 if($Value -cnotmatch '^[a-z0-9][a-z0-9-]{0,79}$' -or $Value -imatch '^(con|prn|aux|nul|com[0-9]|lpt[0-9])$'){throw 'Invalid run/family id'}
}
function Assert-Path([string]$Value,[string]$Base){
 $path=[IO.Path]::GetFullPath($Value,$taskRoot)
 $basePath=[IO.Path]::GetFullPath($Base)
 if(!$path.StartsWith($basePath+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Path outside allowed root'}
 $node=$path
 while($node -and $node -ine $taskRoot){
  if(Test-Path -LiteralPath $node){
   if((Get-Item -LiteralPath $node -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Links/junctions are not allowed'}
  }
  $node=[IO.Path]::GetDirectoryName($node)
 }
 return $path
}
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash}
function Save-Json([string]$Path,$Value,[switch]$New){
 $null=Assert-Path $Path $taskStateRoot
 if($New -and (Test-Path -LiteralPath $Path)){throw 'Preserve existing record'}
 $parent=[IO.Path]::GetDirectoryName($Path)
 if(!(Test-Path -LiteralPath $parent)){New-Item -ItemType Directory -Path $parent|Out-Null}
 $temporary=$Path+'.tmp-'+[Guid]::NewGuid().ToString('N')
 $Value|ConvertTo-Json -Depth 14|Set-Content -LiteralPath $temporary -Encoding utf8
 Move-Item -LiteralPath $temporary -Destination $Path -Force
}
function Record-Path([string]$Id){Assert-Id $Id;Join-Path $taskStateRoot ('runs/'+$Id+'.json')}
function Build-Path([string]$Id){Assert-Id $Id;Assert-Path (Join-Path $taskCacheRoot ($Id+'/build')) $taskCacheRoot}
function Write-CacheMarker([string]$Id){
 $build=Build-Path $Id
 if(!(Test-Path -LiteralPath $build)){throw 'Never recreate a manually removed build folder'}
 @{schema=1;root=$taskRoot;id=$Id;kind='rebuildable-output-only'}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $build '.cadoryx-build-cache.json')
}
function Read-Run([string]$Id){
 $path=Record-Path $Id;$null=Assert-Path $path $taskStateRoot
 $run=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
 if($run.schema -ne 1 -or $run.root -ine $taskRoot -or $run.id -cne $Id -or $run.build -ine (Build-Path $Id)){throw 'Run registry identity mismatch'}
 Assert-Id $run.family
 if($run.state -cnotin @('Active','Completed','Cleaned')){throw 'Unknown run state'}
 if($run.pinned -isnot [bool] -or ($run.state -cne 'Active' -and $run.outcome -cnotin @('Passed','Failed'))){throw 'Invalid registry outcome or pin'}
 return $run
}
function Read-AllRuns {
 $folder=Join-Path $taskStateRoot 'runs'
 if(!(Test-Path -LiteralPath $folder)){return @()}
 @(Get-ChildItem -LiteralPath $folder -File -Filter '*.json'|ForEach-Object {Read-Run $_.BaseName})
}
function Protected-Ids {
 $runs=@(Read-AllRuns);$ids=@($runs|Where-Object {$_.state -ceq 'Active' -or $_.pinned}|ForEach-Object {$_.id})
 foreach($group in $runs|Group-Object family){
  $completed=@($group.Group|Where-Object {$_.state -ceq 'Completed'}|Sort-Object {[DateTimeOffset]::Parse($_.completedUtc)} -Descending)
  $ids+=@($completed|Select-Object -First $KeepNewest|ForEach-Object {$_.id})
  $ids+=@($completed|Where-Object {$_.outcome -ceq 'Passed'}|Select-Object -First 1|ForEach-Object {$_.id})
 }
 @($ids|Sort-Object -Unique)
}
function Assert-Receipt($Run){
 if(!$Run.qualification -or !$Run.qualification.path){throw 'Completion receipt missing'}
 $path=Assert-Path $Run.qualification.path (Join-Path $taskEvidenceRoot $Run.id)
 if((Hash $path) -cne $Run.qualification.sha256){throw 'Retained evidence receipt changed'}
 $receipt=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
 if($receipt.schema -ne 1 -or $receipt.runId -cne $Run.id -or $receipt.outcome -cne $Run.outcome -or
    !$receipt.replay.command -or !@($receipt.replay.inputs).Count){throw 'Receipt must describe outcome, replay command and retained replay inputs'}
 foreach($inputFile in $receipt.replay.inputs){
  $inputPath=Assert-Path $inputFile.path $taskRoot
  if((Hash $inputPath) -cne $inputFile.sha256){throw 'Retained replay input missing or changed'}
 }
}
function Snapshot([string]$Id){
 $build=Build-Path $Id
 $marker=Join-Path $build '.cadoryx-build-cache.json'
 $null=Assert-Path $marker $build
 $metadata=Get-Content -LiteralPath $marker -Raw|ConvertFrom-Json
 if($metadata.schema -ne 1 -or $metadata.id -cne $Id -or $metadata.root -ine $taskRoot -or $metadata.kind -cne 'rebuildable-output-only'){throw 'Build cache marker mismatch'}
 $files=[Collections.Generic.List[object]]::new();$stack=[Collections.Generic.Stack[string]]::new();$stack.Push($build)
 while($stack.Count){
  foreach($item in Get-ChildItem -LiteralPath $stack.Pop() -Force){
   if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $item.Name -ieq '.git'){throw 'Links or Git checkouts cannot be pruned'}
   if($item.PSIsContainer){$stack.Push($item.FullName)}else{
    $files.Add([pscustomobject]@{path=[IO.Path]::GetRelativePath($build,$item.FullName);bytes=[long]$item.Length;mtimeTicks=$item.LastWriteTimeUtc.Ticks})
   }
  }
 }
 $sorted=@($files|Sort-Object path)
 $json=ConvertTo-Json -InputObject $sorted -Compress -Depth 4
 $digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($json)))
 [pscustomobject]@{fingerprint=$digest;files=$files.Count;bytes=[long](($files|Measure-Object bytes -Sum).Sum)}
}
function New-Plan {
 if(!$PlanPath){$script:PlanPath=Join-Path $taskStateRoot ('plans/'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N')+'.json')}
 $path=Assert-Path $PlanPath (Join-Path $taskStateRoot 'plans')
 if(Test-Path -LiteralPath $path){throw 'Preserve existing plan'}
 $protected=@(Protected-Ids);$targets=@();$absent=@()
 foreach($run in @(Read-AllRuns)){
  if($run.state -cne 'Completed' -or $run.id -in $protected){continue}
  if(!(Test-Path -LiteralPath (Build-Path $run.id))){$absent+=@($run.id);continue}
  Assert-Receipt $run
  $targets+=@{id=$run.id;build=$run.build;registrySha256=(Hash (Record-Path $run.id));snapshot=(Snapshot $run.id)}
 }
 $plan=@{schema=1;root=$taskRoot;createdUtc=[DateTime]::UtcNow.ToString('o');keepNewest=$KeepNewest;protected=$protected;targets=$targets;alreadyAbsent=$absent;scope='Whole registered rebuildable build folders only; evidence, source, packages and unregistered legacy folders excluded'}
 Save-Json $path $plan -New
 [pscustomobject]@{PlanPath=$path;Sha256=(Hash $path);Folders=$targets.Count;LogicalBytes=[long](($targets|ForEach-Object {$_.snapshot.bytes}|Measure-Object -Sum).Sum)}
}
function Validate-Plan {
 if(!$PlanPath -or !$PlanSha256){throw 'Plan path and exact SHA256 required'}
 $path=Assert-Path $PlanPath (Join-Path $taskStateRoot 'plans')
 if((Hash $path) -cne $PlanSha256){throw 'Plan SHA256 mismatch'}
 $plan=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
 if($plan.schema -ne 1 -or $plan.root -ine $taskRoot -or $plan.keepNewest -lt 4){throw 'Plan identity mismatch'}
 $script:KeepNewest=[Math]::Max($KeepNewest,[int]$plan.keepNewest)
 $protected=@(Protected-Ids);$seen=@{}
 foreach($target in $plan.targets){
  Assert-Id $target.id
  if($seen.ContainsKey($target.id)){throw 'Duplicate plan target'};$seen[$target.id]=$true
  $run=Read-Run $target.id
  if($run.state -cne 'Completed' -or $run.id -in $protected -or $target.build -ine (Build-Path $run.id) -or (Hash (Record-Path $run.id)) -cne $target.registrySha256){throw 'Run changed or is protected'}
  Assert-Receipt $run
  $actual=Snapshot $run.id
  if($actual.fingerprint -cne $target.snapshot.fingerprint -or $actual.bytes -ne $target.snapshot.bytes -or $actual.files -ne $target.snapshot.files){throw 'Build folder changed since plan'}
 }
 return $plan
}
function Assert-Idle {
 if(Test-Path -LiteralPath (Join-Path $taskStateRoot 'manual-cleanup.lock')){throw 'User manual cleanup is active; stop between folders'}
 $null=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical:$DirectPhysical
 $jobs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -match '^(dotnet|testhost|MSBuild|VBCSCompiler|Cadoryx.*|OcctSharp.*)\.exe$'})
 if($jobs.Count){throw 'Build/native/application consumers are running'}
}
function Apply-Plan {
 Assert-Idle
 $plan=Validate-Plan
 $result=$PlanPath+'.result.json';$journal=$PlanPath+'.journal.jsonl'
 if((Test-Path -LiteralPath $result) -or (Test-Path -LiteralPath $journal)){throw 'Previous apply exists; preserve it and generate a fresh plan'}
 $done=@();$failure=$null
 New-Item -ItemType File -Path $journal|Out-Null
 try{
  foreach($target in $plan.targets){
   Assert-Idle
   if($target.id -in @(Protected-Ids)){throw 'Run became protected during apply'}
   $run=Read-Run $target.id;Assert-Receipt $run
   if($run.state -cne 'Completed' -or (Hash (Record-Path $run.id)) -cne $target.registrySha256){throw 'Registry changed during apply'}
   if((Snapshot $target.id).fingerprint -cne $target.snapshot.fingerprint){throw 'Folder changed during apply'}
   $build=Build-Path $target.id
   @{event='delete-start';id=$target.id;path=$build;utc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json -Compress|Add-Content -LiteralPath $journal
   try{Remove-Item -LiteralPath $build -Recurse -Force -ErrorAction Stop}
   catch{
    # Restore only the trusted marker in an existing partial cache so a new
    # plan can measure its actual remaining files. Never recreate the folder.
    if((Test-Path -LiteralPath $build) -and !(Test-Path -LiteralPath (Join-Path $build '.cadoryx-build-cache.json'))){Write-CacheMarker $target.id}
    throw
   }
   if(Test-Path -LiteralPath $build){throw 'Build folder still exists'}
   $entry=@{event='delete-complete';id=$target.id;path=$build;files=$target.snapshot.files;logicalBytes=$target.snapshot.bytes;utc=[DateTime]::UtcNow.ToString('o')}
   $entry|ConvertTo-Json -Compress|Add-Content -LiteralPath $journal
   $done+=@($entry)
   $run.state='Cleaned';$run|Add-Member -NotePropertyName cleanedUtc -NotePropertyValue $entry.utc -Force
   Save-Json (Record-Path $run.id) $run
  }
 }catch{$failure=$_.Exception.Message;throw}
 finally{Save-Json $result @{schema=1;planSha256=$PlanSha256;completed=$done;failure=$failure;removedLogicalBytes=[long](($done|Measure-Object logicalBytes -Sum).Sum);onlyCompleteFoldersCounted=$true} -New}
}

# Serialize registry/plan changes between invocations. Consumers must still obey idle guards.
$null=Assert-Path (Join-Path $taskStateRoot 'operation.lock') $taskStateRoot
if(!(Test-Path -LiteralPath $taskStateRoot)){New-Item -ItemType Directory -Path $taskStateRoot|Out-Null}
$taskOperationLock=[IO.File]::Open((Join-Path $taskStateRoot 'operation.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
try { switch($Mode){
 'Start'{
  Assert-Id $RunId;Assert-Id $Family
  $record=Record-Path $RunId;$build=Build-Path $RunId
  if((Test-Path -LiteralPath $record) -or (Test-Path -LiteralPath ([IO.Path]::GetDirectoryName($build))) -or (Test-Path -LiteralPath (Join-Path $taskEvidenceRoot $RunId))){throw 'Run id already exists'}
  $evidence=Assert-Path (Join-Path $taskEvidenceRoot $RunId) $taskEvidenceRoot
  $null=New-Item -ItemType Directory -Path $build,$evidence
  Write-CacheMarker $RunId
  Save-Json $record @{schema=1;root=$taskRoot;id=$RunId;family=$Family;state='Active';pinned=[bool]$Pinned;build=$build;evidence=$evidence;startedUtc=[DateTime]::UtcNow.ToString('o')} -New
  [pscustomobject]@{RunId=$RunId;Build=$build;Evidence=$evidence;Registry=$record}
 }
 'Complete'{
  $run=Read-Run $RunId
  if($run.state -cne 'Active'){throw 'Only an active run can be completed'}
  $receipt=Assert-Path $QualificationReceipt (Join-Path $taskEvidenceRoot $RunId)
  $run.state='Completed'
  $run|Add-Member -NotePropertyName outcome -NotePropertyValue $Outcome -Force
  $run|Add-Member -NotePropertyName completedUtc -NotePropertyValue ([DateTime]::UtcNow.ToString('o')) -Force
  $run|Add-Member -NotePropertyName qualification -NotePropertyValue (@{path=$receipt;sha256=(Hash $receipt)}) -Force
  Assert-Receipt $run
  Save-Json (Record-Path $RunId) $run
  $run
 }
 'Plan'{New-Plan}
 'Verify'{$plan=Validate-Plan;[pscustomobject]@{VerifiedFolders=@($plan.targets).Count;Deleted=0}}
 'Apply'{Apply-Plan}
}} finally { $taskOperationLock.Dispose() }
