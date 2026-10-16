# Shared, read-only storage checks. Source this file before using the cache.
function Get-CadoryxArtifactStorage {
 param([string]$RepositoryRoot)
 $root=[IO.Path]::GetFullPath($RepositoryRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)
 $config=Get-Content -LiteralPath (Join-Path $root 'artifact-storage.json') -Raw|ConvertFrom-Json
 if($config.schema -ne 1 -or $config.project -cne 'Cadoryx' -or
    $config.repositoryAlias -cne 'artifacts' -or $config.persistentLocalRoot -cne '.local' -or
    ![IO.Path]::IsPathFullyQualified($config.cacheRoot)){throw 'Invalid artifact-storage.json'}
 $cache=[IO.Path]::GetFullPath($config.cacheRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)
 if($cache -match '^\\\\' -or $cache -ieq [IO.Path]::GetPathRoot($cache).TrimEnd('\') -or
    $cache -ieq $root -or $cache.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase) -or
    $root.StartsWith($cache+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Cache must be a dedicated external local directory'}
 [pscustomobject]@{Repository=$root;Cache=$cache;Alias=[IO.Path]::Combine($root,'artifacts');Marker=[IO.Path]::Combine($cache,'.cadoryx-artifact-storage.json')}
}
function Assert-CadoryxOrdinaryAncestors {
 param([string]$Path)
 $node=[IO.Path]::GetFullPath($Path)
 while($node){
  $item=Get-Item -LiteralPath $node -Force -ErrorAction SilentlyContinue
  if($item -and (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint))){throw "Unexpected file or link in storage path: $node"}
  $node=[IO.Path]::GetDirectoryName($node)
 }
}
function Assert-CadoryxStorageMarker {
 param($Storage)
 $item=Get-Item -LiteralPath $Storage.Marker -Force -ErrorAction Stop
 if($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Storage marker must be an ordinary file'}
 $marker=Get-Content -LiteralPath $Storage.Marker -Raw|ConvertFrom-Json
 if($marker.schema -ne 1 -or $marker.project -cne 'Cadoryx' -or $marker.cacheRoot -ine $Storage.Cache -or $marker.repositoryRoot -ine $Storage.Repository){throw 'External storage identity mismatch; each checkout requires its own cache'}
}
function Assert-CadoryxArtifactStorage {
 param([string]$RepositoryRoot,[switch]$DirectPhysical)
 # Check the lock before even reading the old alias's directory attributes.
 if(!$DirectPhysical -and (Test-Path -LiteralPath (Join-Path $RepositoryRoot '.local/artifact-retention/manual-cleanup.lock'))){
  throw 'User manual cleanup is active; legacy storage access is disabled before artifacts inspection'
 }
 $storage=Get-CadoryxArtifactStorage $RepositoryRoot
 if(!(Test-Path -LiteralPath ([IO.Path]::GetPathRoot($storage.Cache)))){throw "Cache volume unavailable: $($storage.Cache). No fallback to C: is allowed."}
 Assert-CadoryxOrdinaryAncestors $storage.Repository
 Assert-CadoryxOrdinaryAncestors $storage.Cache
 Assert-CadoryxStorageMarker $storage
 if($DirectPhysical){return $storage} # Never inspect the alias while the user is deleting it.
 $alias=Get-Item -LiteralPath $storage.Alias -Force -ErrorAction Stop
 if($alias.LinkType -cne 'Junction' -or @($alias.Target).Count -ne 1 -or
    [IO.Path]::GetFullPath([string]$alias.Target).TrimEnd('\') -ine $storage.Cache){throw 'artifacts must be the configured directory junction; initialize storage first'}
 return $storage
}
function Assert-CadoryxDirectWorkAllowed {
 param([string]$RepositoryRoot)
 $lock=Join-Path $RepositoryRoot '.local/artifact-retention/manual-cleanup.lock'
 if(Test-Path -LiteralPath $lock){
  $state=Get-Content -LiteralPath $lock -Raw|ConvertFrom-Json
  if($state.directPhysicalWorkAllowed -isnot [bool] -or !$state.directPhysicalWorkAllowed){throw 'User manual cleanup is active; independent physical work has not been enabled'}
 }
}
