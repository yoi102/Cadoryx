function Resolve-FinalStableDotnet([string]$TaskRoot,[switch]$DirectPhysical) {
    if($DirectPhysical){
        . (Join-Path $TaskRoot 'tools/ArtifactRetention/ArtifactStorage.ps1')
        Assert-CadoryxDirectWorkAllowed $TaskRoot
        $taskStorage=Assert-CadoryxArtifactStorage $TaskRoot -DirectPhysical
        $taskQualifiedPath=Join-Path $taskStorage.Cache 'persistent/toolchains/dotnet10-401/qualification.json'
        $taskExpected=[IO.Path]::GetFullPath((Join-Path $taskStorage.Cache 'persistent/toolchains/dotnet10-401/runtime/dotnet.exe'))
        Assert-CadoryxOrdinaryAncestors ([IO.Path]::GetDirectoryName($taskExpected))
        if(!(Test-Path -LiteralPath $taskQualifiedPath)){throw 'Restore the fixed stable SDK into the physical cache first'}
    }else{
        $taskQualifiedPath=Join-Path $TaskRoot 'artifacts/toolchains/dotnet10-401-1/qualification.json'
        $taskExpected=[IO.Path]::GetFullPath((Join-Path $TaskRoot 'artifacts/toolchains/dotnet10-401-1/runtime/dotnet.exe'))
    }
    $taskQualification=$null
    if(Test-Path -LiteralPath $taskQualifiedPath){
        $taskQualification=Get-Content -LiteralPath $taskQualifiedPath -Raw|ConvertFrom-Json
        if($taskQualification.state -cne 'OFFICIAL_STABLE_SDK_ARCHIVE_SHA512_VERIFIED_ISOLATED_INSTALL' -or $taskQualification.version -cne '10.0.401'){
            throw 'Isolated SDK qualification is not the fixed stable toolchain'
        }
        if([IO.Path]::GetFullPath($taskQualification.dotnet) -cne $taskExpected){throw 'Unexpected isolated compiler path'}
        $taskDotnet=$taskExpected
        if($DirectPhysical -and (Get-FileHash -LiteralPath $taskDotnet).Hash -cne $taskQualification.dotnetSha256){throw 'Fixed compiler executable changed'}
    }else{
        $taskDotnet=(Get-Command dotnet -ErrorAction Stop).Source
    }
    $taskVersion=& $taskDotnet --version
    if($LASTEXITCODE -ne 0 -or ($taskVersion|Out-String).Trim() -cne '10.0.401'){
        throw 'Fixed stable .NET10.0.401 SDK required; do not substitute a preview compiler'
    }
    return @{path=$taskDotnet;version='10.0.401';sha256=(Get-FileHash -LiteralPath $taskDotnet).Hash;
        qualification=$taskQualifiedPath;isolated=($null -ne $taskQualification)}
}
