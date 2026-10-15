#requires -Version 7.4
[CmdletBinding()]
param()
# Recover exact locked packages from the global NuGet cache, never old artifacts.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $PSScriptRoot 'ArtifactStorage.ps1')
Assert-CadoryxDirectWorkAllowed $taskRoot
$lock=Get-Content -LiteralPath (Join-Path $taskRoot 'Cadoryx.Kernel.Occt/packages.lock.json') -Raw|ConvertFrom-Json -AsHashtable
$feed=Join-Path $taskRoot '.local/nuget/occtsharp'
Assert-CadoryxOrdinaryAncestors $feed
$rows=@(foreach($package in $lock.dependencies['net10.0'].GetEnumerator()|Sort-Object Key){
 if($package.Key -notlike 'OcctSharp*'){continue}
 $id=$package.Key.ToLowerInvariant();$version=$package.Value.resolved
 if($version -cne '8.0.1-preview.91'){throw 'Recovery requires the qualified local91 family'}
 $file="$id.$version.nupkg"
 $path=Join-Path $env:USERPROFILE ".nuget/packages/$id/$version/$file"
 Assert-CadoryxOrdinaryAncestors ([IO.Path]::GetDirectoryName($path))
 $item=Get-Item -LiteralPath $path -Force
 if($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Package must be an ordinary file'}
 $stream=[IO.File]::OpenRead($path)
 try{$hash=[Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($stream))}finally{$stream.Dispose()}
 if($hash -cne $package.Value.contentHash){throw "Locked content hash mismatch: $id"}
 $zip=[IO.Compression.ZipFile]::OpenRead($path)
 try{
  $specs=@($zip.Entries|Where-Object {$_.FullName -match '^[^/]+\.nuspec$'})
  if($specs.Count -ne 1){throw 'Package identity missing or ambiguous'}
  $reader=[IO.StreamReader]::new($specs[0].Open())
  try{[xml]$spec=$reader.ReadToEnd()}finally{$reader.Dispose()}
  if($spec.package.metadata.id -ine $package.Key -or $spec.package.metadata.version -cne $version){throw 'NuGet identity mismatch'}
  if($id -ceq 'occtsharp.native.win-x64'){
   $native=$zip.GetEntry('buildTransitive/win-x64/occt/OcctSharp.Native.dll')
   $nativeStream=$native.Open()
   try{$nativeHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($nativeStream))}finally{$nativeStream.Dispose()}
   $baseline=Get-Content -LiteralPath (Join-Path $taskRoot 'Cadoryx.wpf/runtime-baseline.json') -Raw|ConvertFrom-Json
   if($nativeHash -ine $baseline.nativeSha256){throw 'Native bridge differs from runtime baseline'}
  }
 }finally{$zip.Dispose()}
 $destination=Join-Path $feed $file
 if((Test-Path -LiteralPath $destination) -and (Get-FileHash -LiteralPath $destination).Hash -cne (Get-FileHash -LiteralPath $path).Hash){throw 'Existing feed package differs; preserve it'}
 [pscustomobject]@{id=$package.Key;version=$version;source=$path;destination=$destination;sha512=$hash;sha256=(Get-FileHash -LiteralPath $path).Hash}
})
if($rows.Count -ne 14){throw 'Expected all 14 locked SDK packages'}
if(!(Test-Path -LiteralPath $feed)){New-Item -ItemType Directory -Path $feed|Out-Null}
foreach($row in $rows){
 if(!(Test-Path -LiteralPath $row.destination)){Copy-Item -LiteralPath $row.source -Destination $row.destination}
 if((Get-FileHash -LiteralPath $row.destination).Hash -cne $row.sha256){throw 'Recovered feed hash mismatch'}
}
$receipt=Join-Path $feed ('recovery-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N')+'.json')
@{schema=1;packages=$rows;nativeSha256=$nativeHash;source='global NuGet cache; verified against committed lock and runtime baseline';utc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $receipt
[pscustomobject]@{Feed=$feed;Packages=$rows.Count;Receipt=$receipt;NativeSha256=$nativeHash}
