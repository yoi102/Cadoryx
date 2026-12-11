param([Parameter(Mandatory=$true)][string]$DocumentPath,[string]$OutputPath,[string]$ArtifactsPath)
$ErrorActionPreference='Stop'
$cadRoot=Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'process-compat.ps1')
$cadDocument=[IO.Path]::GetFullPath($DocumentPath)
if(!$OutputPath){
    $cadArtifacts=Assert-CadArtifactsJunction -RepoRoot $cadRoot
    $OutputPath=Join-Path $cadArtifacts ('sketch-probe-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'.json')
}
$cadProject=Join-Path $cadRoot 'tools/SketchProbe/SketchProbe.csproj'
$cadArtArgs=if($ArtifactsPath){@('--artifacts-path',[IO.Path]::GetFullPath($ArtifactsPath))}else{@()}
dotnet restore $cadProject --locked-mode @cadArtArgs --nologo -v minimal
if($LASTEXITCODE -ne 0){throw 'Sketch consumer locked restore failed.'}
dotnet build $cadProject -c Release --no-restore @cadArtArgs --nologo -v minimal
if($LASTEXITCODE -ne 0){throw 'Sketch consumer build failed.'}
$cadDll=if($ArtifactsPath){Join-Path ([IO.Path]::GetFullPath($ArtifactsPath)) 'bin/SketchProbe/release/SketchProbe.dll'}else{Join-Path $cadRoot 'tools/SketchProbe/bin/Release/net11.0/SketchProbe.dll'}
dotnet $cadDll $cadDocument ([IO.Path]::GetFullPath($OutputPath))
if($LASTEXITCODE -ne 0){throw 'Sketch consumer failed.'}
Write-Output "Sketch consumer evidence: $OutputPath"
