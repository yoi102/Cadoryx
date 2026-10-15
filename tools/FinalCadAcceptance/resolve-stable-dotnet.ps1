function Resolve-FinalStableDotnet([string]$TaskRoot) {
    $taskQualifiedPath=Join-Path $TaskRoot 'artifacts/toolchains/dotnet10-401-1/qualification.json'
    $taskQualification=$null
    if(Test-Path -LiteralPath $taskQualifiedPath){
        $taskQualification=Get-Content -LiteralPath $taskQualifiedPath -Raw|ConvertFrom-Json
        if($taskQualification.state -cne 'OFFICIAL_STABLE_SDK_ARCHIVE_SHA512_VERIFIED_ISOLATED_INSTALL' -or $taskQualification.version -cne '10.0.401'){
            throw 'Isolated SDK qualification is not the fixed stable toolchain'
        }
        $taskExpected=[IO.Path]::GetFullPath((Join-Path $TaskRoot 'artifacts/toolchains/dotnet10-401-1/runtime/dotnet.exe'))
        if([IO.Path]::GetFullPath($taskQualification.dotnet) -cne $taskExpected){throw 'Unexpected isolated compiler path'}
        $taskDotnet=$taskExpected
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
