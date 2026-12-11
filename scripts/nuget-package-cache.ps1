# Resolve the archive that actually supplied a locked restore. This works with
# the global cache or an isolated NUGET_PACKAGES directory; no SDK checkout is needed.
# Runs on Windows PowerShell 5.1 and PowerShell 7+.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
. (Join-Path $PSScriptRoot 'process-compat.ps1')
function Get-CadoryxLockedPackageArchive {
    param(
        [Parameter(Mandatory)][string]$AssetsPath,
        [Parameter(Mandatory)][string]$LockPath,
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][string]$Version
    )
    if ($PackageId -notmatch '^[A-Za-z0-9_.-]+$' -or $Version -notmatch '^[A-Za-z0-9.+-]+$') {
        throw 'Invalid locked package identity.'
    }
    $cadAssets = Get-Content -LiteralPath $AssetsPath -Raw | ConvertFrom-Json
    $cadLock = Get-Content -LiteralPath $LockPath -Raw | ConvertFrom-Json
    $cadLocked = @($cadLock.dependencies.PSObject.Properties | ForEach-Object {
        $_.Value.PSObject.Properties | Where-Object Name -IEQ $PackageId
    })
    if (!$cadLocked.Count -or @($cadLocked | Where-Object { $_.Value.resolved -cne $Version -or !$_.Value.contentHash }).Count) {
        throw 'Package version or content hash differs from the requested lock.'
    }
    $cadHashes = @($cadLocked | ForEach-Object { $_.Value.contentHash } | Sort-Object -Unique -CaseSensitive)
    if ($cadHashes.Count -ne 1) { throw 'Locked framework package hashes differ.' }
    $cadKey = $PackageId + '/' + $Version
    $cadLibraries = @($cadAssets.libraries.PSObject.Properties | Where-Object Name -IEQ $cadKey)
    if ($cadLibraries.Count -ne 1 -or $cadLibraries[0].Value.type -cne 'package') {
        throw 'Requested package is not the exact restored package library.'
    }
    $cadLibrary = $cadLibraries[0].Value
    $cadAssetHash = [string]$cadLibrary.sha512
    if ($cadAssetHash.StartsWith('sha512-',[StringComparison]::Ordinal)) { $cadAssetHash=$cadAssetHash.Substring(7) }
    if ($cadAssetHash -cne $cadHashes[0]) { throw 'Restored package content hash differs from its lock.' }
    $cadExpectedRelative = $PackageId.ToLowerInvariant() + '/' + $Version.ToLowerInvariant()
    if ([string]$cadLibrary.path -cne $cadExpectedRelative) { throw 'Restored package cache path differs from its identity.' }
    $cadArchiveName = $PackageId.ToLowerInvariant() + '.' + $Version.ToLowerInvariant() + '.nupkg'
    $cadFound = @()
    foreach ($cadFolder in $cadAssets.packageFolders.PSObject.Properties) {
        $cadCacheRoot = [IO.Path]::GetFullPath($cadFolder.Name).TrimEnd([char[]]@('\','/')) + [IO.Path]::DirectorySeparatorChar
        $cadArchivePath = [IO.Path]::GetFullPath((Join-Path $cadCacheRoot ($cadExpectedRelative + '/' + $cadArchiveName)))
        if (!$cadArchivePath.StartsWith($cadCacheRoot,[StringComparison]::OrdinalIgnoreCase)) { throw 'Restored archive escapes its cache root.' }
        if (!(Test-Path -LiteralPath $cadArchivePath -PathType Leaf)) { continue }
        $cadActualHash = Get-CadSha512Base64 -FilePath $cadArchivePath
        $cadContentHash=$cadActualHash
        $cadRepositorySignatureVerified=$false
        if ($cadActualHash -cne $cadHashes[0]) {
            # NuGet lock files use the package content hash. Repository signing
            # changes the ZIP bytes while preserving this authenticated hash.
            $cadZip=[IO.Compression.ZipFile]::OpenRead($cadArchivePath)
            try{$cadSignatures=@($cadZip.Entries|Where-Object FullName -CEQ '.signature.p7s')}
            finally{$cadZip.Dispose()}
            if($cadSignatures.Count -ne 1){throw 'Cached nupkg bytes differ from the locked content hash.'}
            $cadPreviousLanguage=$env:DOTNET_CLI_UI_LANGUAGE
            try{
                $env:DOTNET_CLI_UI_LANGUAGE='en'
                $cadVerification=@(& dotnet nuget verify $cadArchivePath --all --verbosity normal 2>&1)
                $cadVerificationExit=$LASTEXITCODE
            }finally{$env:DOTNET_CLI_UI_LANGUAGE=$cadPreviousLanguage}
            if($cadVerificationExit -ne 0){throw 'Cached nupkg signature verification failed.'}
            $cadContentHashes=@([regex]::Matches(($cadVerification|Out-String),'(?m)^Content hash:\s*([A-Za-z0-9+/]+=*)\s*$')|ForEach-Object {$_.Groups[1].Value}|Sort-Object -Unique -CaseSensitive)
            if($cadContentHashes.Count -ne 1 -or $cadContentHashes[0] -cne $cadHashes[0]){throw 'Cached nupkg signed content differs from the locked content hash.'}
            $cadContentHash=$cadContentHashes[0]
            $cadRepositorySignatureVerified=$true
        }
        $cadFound += @([pscustomobject]@{packageId=$PackageId;version=$Version;archivePath=$cadArchivePath;contentHash=$cadContentHash;archiveSha512=$cadActualHash;signatureVerified=$cadRepositorySignatureVerified})
    }
    if (!$cadFound.Count) { throw 'Locked nupkg archive missing from restored caches; perform a fresh locked restore.' }
    # Identical locked bytes in several caches are equivalent, not a fallback
    # to a differently built package from a sibling repository.
    return $cadFound[0]
}

