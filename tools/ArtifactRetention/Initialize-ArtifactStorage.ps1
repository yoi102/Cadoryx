#requires -Version 7.4
[CmdletBinding()]
param([ValidateSet('Plan','Verify','Apply')][string]$Mode='Plan',[switch]$DirectPhysical)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ArtifactStorage.ps1')
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if(!(Test-Path -LiteralPath (Join-Path $taskRoot 'Cadoryx.slnx'))){throw 'Run from a Cadoryx checkout'}
$storage=Get-CadoryxArtifactStorage $taskRoot
if($DirectPhysical){
 # This mode owns only the physical cache. No Test-Path/Get-Item on artifacts,
 # no junction creation, and no deletion/move of the user's old directory.
 Assert-CadoryxDirectWorkAllowed $taskRoot
 if($Mode -ceq 'Verify'){
  $null=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical
  [pscustomobject]@{Verified=$true;Access='DirectPhysical';PhysicalRoot=$storage.Cache}
  return
 }
 if(!(Test-Path -LiteralPath ([IO.Path]::GetPathRoot($storage.Cache)))){throw 'Cache volume unavailable; no fallback is allowed'}
 Assert-CadoryxOrdinaryAncestors $taskRoot
 Assert-CadoryxOrdinaryAncestors $storage.Cache
 if(Test-Path -LiteralPath $storage.Marker){Assert-CadoryxStorageMarker $storage}
 elseif((Test-Path -LiteralPath $storage.Cache) -and @(Get-ChildItem -LiteralPath $storage.Cache -Force).Count){throw 'Existing nonempty cache without ownership marker; preserve it for review'}
 if($Mode -ceq 'Plan'){
  [pscustomobject]@{Action='Initialize owned physical cache only; artifacts alias untouched';PhysicalRoot=$storage.Cache}
  return
 }
 if(!(Test-Path -LiteralPath $storage.Cache)){New-Item -ItemType Directory -Path $storage.Cache|Out-Null}
 Assert-CadoryxOrdinaryAncestors $storage.Cache
 if(!(Test-Path -LiteralPath $storage.Marker)){
  if(@(Get-ChildItem -LiteralPath $storage.Cache -Force).Count){throw 'Cache contents changed; preserve for review'}
  $stream=[IO.File]::Open($storage.Marker,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
  try{
   $bytes=[Text.Encoding]::UTF8.GetBytes((@{schema=1;project='Cadoryx';cacheRoot=$storage.Cache;repositoryRoot=$taskRoot}|ConvertTo-Json))
   $stream.Write($bytes,0,$bytes.Length)
  }finally{$stream.Dispose()}
 }
 $null=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical
 [pscustomobject]@{Initialized=$true;Access='DirectPhysical';PhysicalRoot=$storage.Cache}
 return
}
if($Mode -ceq 'Verify'){
 $null=Assert-CadoryxArtifactStorage $taskRoot
 [pscustomobject]@{Verified=$true;Alias=$storage.Alias;PhysicalRoot=$storage.Cache}
 return
}
if(!(Test-Path -LiteralPath ([IO.Path]::GetPathRoot($storage.Cache)))){throw "Cache volume unavailable: $($storage.Cache). No fallback to C: is allowed."}
Assert-CadoryxOrdinaryAncestors $taskRoot
Assert-CadoryxOrdinaryAncestors $storage.Cache
$alias=Get-Item -LiteralPath $storage.Alias -Force -ErrorAction SilentlyContinue
if($alias){
 if($alias.LinkType -cne 'Junction' -or @($alias.Target).Count -ne 1 -or [IO.Path]::GetFullPath([string]$alias.Target).TrimEnd('\') -ine $storage.Cache){throw 'Existing artifacts directory or wrong junction must be preserved; review it manually'}
 $null=Assert-CadoryxArtifactStorage $taskRoot
 [pscustomobject]@{Initialized=$true;Action='None';Alias=$storage.Alias;PhysicalRoot=$storage.Cache}
 return
}
if(Test-Path -LiteralPath $storage.Marker){Assert-CadoryxStorageMarker $storage}
elseif((Test-Path -LiteralPath $storage.Cache) -and @(Get-ChildItem -LiteralPath $storage.Cache -Force).Count){throw 'Existing nonempty cache without ownership marker; preserve it for review'}
if($Mode -ceq 'Plan'){
 [pscustomobject]@{Initialized=$false;Action='Create owned cache and artifacts junction; no move or deletion';Alias=$storage.Alias;PhysicalRoot=$storage.Cache}
 return
}
if(Test-Path -LiteralPath (Join-Path $taskRoot '.local/artifact-retention/manual-cleanup.lock')){throw 'Manual deletion is in progress; initialization is deferred'}
$jobs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -match '^(dotnet|testhost|MSBuild|VBCSCompiler|Cadoryx.*|OcctSharp.*)\.exe$'})
if($jobs.Count){throw 'Storage initialization requires idle build/application consumers'}
# Never move, unlink or replace an existing artifacts entry, including an empty directory.
Assert-CadoryxOrdinaryAncestors $storage.Cache
if(Get-Item -LiteralPath $storage.Alias -Force -ErrorAction SilentlyContinue){throw 'artifacts appeared during initialization; preserve it'}
if(!(Test-Path -LiteralPath $storage.Cache)){New-Item -ItemType Directory -Path $storage.Cache|Out-Null}
if(!(Test-Path -LiteralPath $storage.Marker)){
 if(@(Get-ChildItem -LiteralPath $storage.Cache -Force).Count){throw 'Cache contents changed; preserve for review'}
 $stream=[IO.File]::Open($storage.Marker,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
 try{
  $bytes=[Text.Encoding]::UTF8.GetBytes((@{schema=1;project='Cadoryx';cacheRoot=$storage.Cache;repositoryRoot=$taskRoot}|ConvertTo-Json))
  $stream.Write($bytes,0,$bytes.Length)
 }finally{$stream.Dispose()}
}
Assert-CadoryxStorageMarker $storage
Assert-CadoryxOrdinaryAncestors $storage.Cache
New-Item -ItemType Junction -Path $storage.Alias -Target $storage.Cache|Out-Null
$null=Assert-CadoryxArtifactStorage $taskRoot
[pscustomobject]@{Initialized=$true;Alias=$storage.Alias;PhysicalRoot=$storage.Cache}
