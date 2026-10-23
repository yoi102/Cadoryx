[CmdletBinding()]
param([Parameter(Mandatory)][string]$Record)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
if(Test-Path -LiteralPath $Record){throw 'Preserve metadata fixtures'}
if(![IO.Path]::GetFullPath($Record).StartsWith('G:\proCache\Cadoryx\persistent\',[StringComparison]::OrdinalIgnoreCase)){throw 'Owned persistent G record required'}
$null=New-Item -ItemType Directory -Path $Record
$taskStub=Join-Path $Record 'MetadataStub.dll'
Add-Type -TypeDefinition 'namespace OcctSharp { public static class ShapeFactory { public static void CreateCompound(){} } public class SketchExpressionRegion2d { public void CreateShape(){} } }' -OutputAssembly $taskStub
$taskRows=@()
foreach($taskCase in @(
    @{name='clean';source='public static class Client { public static void Run(){} }';expected=0;member=$null},
    @{name='factory';source='public static class Client { public static void Run(){OcctSharp.ShapeFactory.CreateCompound();} }';expected=1;member='CreateCompound'},
    @{name='region';source='public static class Client { public static void Run(){new OcctSharp.SketchExpressionRegion2d().CreateShape();} }';expected=1;member='CreateShape'}
)){
    $taskDll=Join-Path $Record ($taskCase.name+'.dll')
    Add-Type -TypeDefinition $taskCase.source -ReferencedAssemblies $taskStub -OutputAssembly $taskDll
    $taskManifest=Join-Path $Record ($taskCase.name+'-manifest.json')
    @((1..55)|ForEach-Object {$taskDll})|ConvertTo-Json|Set-Content -LiteralPath $taskManifest -Encoding utf8
    $taskOutput=Join-Path $Record ($taskCase.name+'-result.json')
    & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -File (Join-Path $PSScriptRoot 'audit-compiled.ps1') -Manifest $taskManifest -Output $taskOutput -IncludeConstructionFactories *> (Join-Path $Record ($taskCase.name+'.log'))
    $taskCode=$LASTEXITCODE
    if(($taskCode -eq 0) -ne ($taskCase.expected -eq 0)){throw 'Wrong metadata audit outcome'}
    $taskResult=Get-Content -LiteralPath $taskOutput -Raw|ConvertFrom-Json
    if($taskResult.assemblies.Count -ne 55 -or $taskResult.sdkOrNativeLoaded){throw 'Metadata-only fixture contract changed'}
    if($taskCase.expected -ne 0){
        if($taskResult.retiredFactoryReferences.Count -ne 55 -or @($taskResult.retiredFactoryReferences|Where-Object member -ne $taskCase.member).Count){throw 'Wrong retired member detection'}
    }
    $taskRows+=@{name=$taskCase.name;exitCode=$taskCode;expected=$taskCase.expected;result=$taskOutput;sha256=(Get-FileHash -LiteralPath $taskOutput).Hash}
}
@{state='METADATA_FIXTURES_PASS_NOT_APP_QUALIFICATION';cases=$taskRows;SDKOrNativeLoaded=$false;deleted=0}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $Record 'audit.json') -Encoding utf8
'Metadata fixtures clean/factory/region PASS; no SDK or native load'
