[CmdletBinding()]
param(
 [ValidateSet('Plan','Verify','Apply')][string]$Mode='Plan',
 [Parameter(Mandatory)][string]$PlanPath,
 [ValidateRange(4,100)][int]$KeepNewest=4,
 [int[]]$Candidate=@(),
 [string]$RetainedPackageIndex='artifacts/cleanup-20261015-1/plan.json',
 [string]$PlanSha256
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskArtifacts=Join-Path $taskRoot 'artifacts'
if(Test-Path -LiteralPath (Join-Path $taskRoot '.local/artifact-retention/manual-cleanup.lock')){throw 'User manual cleanup is active; do not scan or remove artifact folders'}
function Assert-Contained([string]$Path){
 $resolved=[IO.Path]::GetFullPath($Path)
 if(!$resolved.StartsWith($taskArtifacts+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "Outside artifacts: $resolved"}
 $node=$resolved
 while($node -and $node -cne $taskRoot){
  if(Test-Path -LiteralPath $node){
   if((Get-Item -LiteralPath $node -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Link/junction rejected: $node"}
  }
  $node=[IO.Path]::GetDirectoryName($node)
 }
 return $resolved
}
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash}
function Get-Candidates {
 @(Get-ChildItem -LiteralPath $taskArtifacts -Directory | Where-Object {$_.Name -cmatch '^af-final87-[1-9][0-9]*$'} | ForEach-Object {
  [pscustomobject]@{number=[int]($_.Name -replace '^af-final87-','');path=$_.FullName}
 } | Sort-Object number -Descending)
}
function Assert-Target([string]$Path,[int]$Number,[int[]]$Protected){
 $resolved=Assert-Contained $Path
 if($Number -in $Protected){throw "Protected candidate: $Number"}
 $workspace=Join-Path $taskArtifacts "af-final87-$Number/workspace"
 if(!$resolved.StartsWith($workspace+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or
  [IO.Path]::GetFileName($resolved) -cne 'occt' -or
  !($resolved.Substring($workspace.Length) -match '[\\/]bin[\\/]')){throw "Only old workspace bin/.../occt folders allowed: $resolved"}
 $children=@(Get-ChildItem -LiteralPath $resolved -Force)
 if($children.Count -ne 62 -or @($children|Where-Object {$_.PSIsContainer -or $_.Extension -ine '.dll' -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)}).Count){throw "Expected exactly 62 regular DLLs: $resolved"}
 return $children
}
function Read-NativeArchive($Archive){
 $archivePath=Assert-Contained $Archive.path
 if((Hash $archivePath) -cne $Archive.sha256){throw "Retained archive changed: $archivePath"}
 $zip=[IO.Compression.ZipFile]::OpenRead($archivePath)
 try{
  $map=@{}
  foreach($entry in $zip.Entries){
   if($entry.FullName -cmatch '^buildTransitive/win-x64/occt/([^/]+\.dll)$'){
    $name=$Matches[1]
    if($map.ContainsKey($name)){throw 'Duplicate archive DLL'}
    $stream=$entry.Open()
    try{$digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))}finally{$stream.Dispose()}
    $map[$name]=[pscustomobject]@{name=$name;bytes=$entry.Length;sha256=$digest}
   }
  }
  if($map.Count -ne 62){throw 'Retained package must contain the complete native62'}
  return $map
 }finally{$zip.Dispose()}
}
$taskPlan=Assert-Contained ([IO.Path]::GetFullPath($PlanPath,$taskRoot))
$taskCandidates=Get-Candidates
if($taskCandidates.Count -le $KeepNewest){throw 'No superseded candidates outside protected newest set'}
$taskProtected=@($taskCandidates|Select-Object -First $KeepNewest|ForEach-Object {$_.number})
if($Mode -ceq 'Plan'){
 if(Test-Path -LiteralPath $taskPlan){throw 'Preserve the earlier plan'}
 $indexPath=Assert-Contained ([IO.Path]::GetFullPath($RetainedPackageIndex,$taskRoot))
 $index=Get-Content -LiteralPath $indexPath -Raw|ConvertFrom-Json
 $archiveRows=@($index.retainedPackages|Where-Object {[IO.Path]::GetFileName($_.path) -imatch '^occtsharp\.native\.win-x64\..+\.nupkg$'})
 $archiveMaps=@{};$archives=@{};$targets=@();$skipped=@()
 foreach($candidateRow in $taskCandidates){
  if($candidateRow.number -in $taskProtected -or ($Candidate.Count -and $candidateRow.number -notin $Candidate)){continue}
  $reception=Join-Path $candidateRow.path 'sdk-reception.json'
  if(!(Test-Path -LiteralPath $reception)){continue}
  $sdk=Get-Content -LiteralPath $reception -Raw|ConvertFrom-Json
  $package=@($sdk.packages|Where-Object {$_.name -imatch '^OcctSharp\.Native\.win-x64\.'})
  if($package.Count -ne 1){continue}
  $archive=@($archiveRows|Where-Object {$_.sha256 -ieq $package[0].sha256}|Select-Object -First 1)
  if(!$archive.Count){$skipped+=@{candidate=$candidateRow.number;reason='No independently retained exact package'};continue}
  $key=$archive[0].sha256.ToUpperInvariant()
  if(!$archiveMaps.ContainsKey($key)){
   $archives[$key]=@{path=$archive[0].path;sha256=$key}
   $archiveMaps[$key]=Read-NativeArchive $archives[$key]
  }
  $workspace=Join-Path $candidateRow.path 'workspace'
  if(!(Test-Path -LiteralPath $workspace)){continue}
  foreach($folder in Get-ChildItem -LiteralPath $workspace -Directory -Filter 'occt' -Recurse){
   if(!($folder.FullName -match '[\\/]bin[\\/]')){continue}
   try{
    $files=Assert-Target $folder.FullName $candidateRow.number $taskProtected
    $manifest=@()
    foreach($file in $files){
     $expected=$archiveMaps[$key][$file.Name]
     if(!$expected -or $file.Length -ne $expected.bytes -or (Hash $file.FullName) -cne $expected.sha256){throw "Unique or changed DLL: $($file.Name)"}
     $manifest+=@{name=$file.Name;bytes=$file.Length;sha256=$expected.sha256}
    }
    $targets+=@{path=$folder.FullName;candidate=$candidateRow.number;archiveSha256=$key;files=$manifest;bytes=($files|Measure-Object Length -Sum).Sum}
   }catch{$skipped+=@{path=$folder.FullName;reason=$_.Exception.Message}}
  }
 }
 $record=@{schemaVersion=1;root=$taskRoot;createdUtc=[DateTime]::UtcNow.ToString('o');keepNewest=$KeepNewest;protectedCandidates=$taskProtected;
  scope='Only exact duplicate native62 folders in superseded candidate workspace/bin; retain complete hashed nupkg; no obj/cache/source/evidence/feed deletion';
  retainedIndex=@{path=$indexPath;sha256=(Hash $indexPath)};archives=@($archives.Values);targets=$targets;skipped=$skipped;
  plannedBytes=($targets|Measure-Object bytes -Sum).Sum;deletionExecuted=$false}
 $parent=[IO.Path]::GetDirectoryName($taskPlan)
 if(!(Test-Path -LiteralPath $parent)){New-Item -ItemType Directory -Path $parent|Out-Null}
 $record|ConvertTo-Json -Depth 12|Set-Content -LiteralPath $taskPlan -Encoding utf8
 [pscustomobject]@{Plan=$taskPlan;Sha256=(Hash $taskPlan);Folders=$targets.Count;Bytes=$record.plannedBytes;Deleted=0}
 return
}
if(!$PlanSha256 -or (Hash $taskPlan) -cne $PlanSha256){throw 'Exact reviewed plan SHA256 required for Verify/Apply'}
$plan=Get-Content -LiteralPath $taskPlan -Raw|ConvertFrom-Json
if($plan.schemaVersion -ne 1 -or $plan.root -cne $taskRoot){throw 'Wrong repository or plan schema'}
$taskProtected=@($taskCandidates|Select-Object -First ([Math]::Max(4,[int]$plan.keepNewest))|ForEach-Object {$_.number})
$maps=@{}
foreach($archive in $plan.archives){$maps[$archive.sha256]=Read-NativeArchive $archive}
foreach($target in $plan.targets){
 $files=Assert-Target $target.path $target.candidate $taskProtected
 if(!$maps.ContainsKey($target.archiveSha256) -or @($target.files).Count -ne 62){throw 'Missing archive or manifest'}
 foreach($file in $files){
  $expected=$maps[$target.archiveSha256][$file.Name]
  $listed=@($target.files|Where-Object {$_.name -ceq $file.Name})
  if(!$expected -or $listed.Count -ne 1 -or $listed[0].sha256 -cne $expected.sha256 -or $file.Length -ne $expected.bytes -or (Hash $file.FullName) -cne $expected.sha256){throw "Preflight changed: $($file.FullName)"}
 }
}
if($Mode -ceq 'Verify'){[pscustomobject]@{VerifiedFolders=@($plan.targets).Count;Deleted=0};return}
# Apply is a separate explicit action, subject to the host's deletion policy.
# Never invoke this mode as a workaround for a rejected deletion.
$jobs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -match '^(dotnet|testhost|MSBuild|VBCSCompiler|Cadoryx.*|OcctSharp.*)\.exe$'})
if($jobs.Count){throw 'Compilation/native/application consumers are running; keep every output'}
$receipt=$taskPlan+'.applied.json'
if(Test-Path -LiteralPath $receipt){throw 'Preserve the earlier deletion receipt'}
$deleted=@();$failure=$null
try{
 foreach($target in $plan.targets){
  $null=Assert-Target $target.path $target.candidate $taskProtected
  Remove-Item -LiteralPath $target.path -Recurse -Force -ErrorAction Stop
  if(Test-Path -LiteralPath $target.path){throw 'Directory still exists after removal'}
  $deleted+=@{path=$target.path;bytes=$target.bytes;files=62;archiveSha256=$target.archiveSha256}
 }
}catch{$failure=$_.Exception.Message;throw}
finally{
 @{recordedUtc=[DateTime]::UtcNow.ToString('o');planSha256=$PlanSha256;deleted=$deleted;failure=$failure;
   deletedBytes=($deleted|Measure-Object bytes -Sum).Sum;sourceEvidencePackagesPreserved=$true}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $receipt -Encoding utf8
}
