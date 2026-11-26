# Compares static studies and machining programs with the programs of an installed FreeCAD, without opening a window
# (docs/CAE_LINEAR_STATIC.md and docs/CAM_2_5_AXIS.md, sections of 2026-11-26):
#   CAE: CalculiX (ccx) solves our own ten-node mesh with the same fixtures and loads; Gmsh meshes the body written as STEP and ccx solves that mesh;
#        cantilever, Lame thick cylinder, plate with a hole, tension bar.
#   CAM: FreeCAD's Path module reads our G-code, Part builds the swept tool volume, removed / gouged / remaining material against the finished part.
# FreeCAD's settings and temporary files go to freecad-home folders inside -Folder, never to the user profile.
# Needs a Release build of Cadoryx.Tests.Integration (dotnet build Cadoryx.slnx -c Release). Runs on Windows PowerShell 5.1 and PowerShell 7.
#   scripts/compare-freecad.ps1 -Folder <empty folder> [-FreeCad 'C:\Program Files\FreeCAD 1.1']
param([Parameter(Mandatory)][string]$Folder,[string]$FreeCad='C:\Program Files\FreeCAD 1.1')
$ErrorActionPreference='Stop'
$Folder=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Folder)
foreach($exe in 'ccx.exe','gmsh.exe','freecadcmd.exe'){if(!(Test-Path -LiteralPath (Join-Path $FreeCad "bin\$exe"))){throw "Not found: $FreeCad\bin\$exe"}}
if((Test-Path -LiteralPath $Folder) -and @(Get-ChildItem -LiteralPath $Folder -Force).Count){throw "The folder must be empty: $Folder"}
$null=New-Item -ItemType Directory -Force -Path $Folder
$repo=Split-Path -Parent $PSScriptRoot
$profileFolder=Join-Path $env:APPDATA 'FreeCAD'
function Get-Newest{if(Test-Path -LiteralPath $profileFolder){(Get-ChildItem -LiteralPath $profileFolder -Recurse -Force|Measure-Object -Property LastWriteTimeUtc -Maximum).Maximum}}
$before=Get-Newest
$env:CADORYX_FREECAD=$FreeCad;$env:CADORYX_FREECAD_OUT=$Folder
try{
    & dotnet test (Join-Path $repo 'Cadoryx.Tests.Integration') -c Release --no-build --nologo --filter 'FullyQualifiedName~CalculixComparisonTests|FullyQualifiedName~FreeCadCamComparisonTests' --logger 'console;verbosity=normal'
    $failed=$LASTEXITCODE -ne 0
}finally{$env:CADORYX_FREECAD=$null;$env:CADORYX_FREECAD_OUT=$null}
if((Get-Newest) -ne $before){Write-Warning "Something under $profileFolder changed while the comparison ran."}

function Format-Value($v){if($v -is [double] -or $v -is [decimal] -or $v -is [int] -or $v -is [long]){return ([double]$v).ToString('G7',[Globalization.CultureInfo]::InvariantCulture)};return "$v"}
function Write-Summary($name,$s){
    $r=@($s.reactionN|ForEach-Object{Format-Value $_}) -join ' '
    Write-Output ("  {0,-34} volume error {1}, largest u {2} mm, peak nodal von Mises {3} MPa, reaction [{4}] N" -f $name,(Format-Value $s.volumeError),(Format-Value $s.largestDisplacementMm),(Format-Value $s.peakNodalVonMisesMPa),$r)
    foreach($p in $s.PSObject.Properties){if($p.Value -is [pscustomobject] -and $null -ne $p.Value.closedForm){Write-Output ("      {0}: {1} (closed form {2}, relative {3})" -f $p.Name,(Format-Value $p.Value.value),(Format-Value $p.Value.closedForm),(Format-Value $p.Value.relative))}}
}
foreach($file in @(Get-ChildItem -LiteralPath (Join-Path $Folder 'cae') -Recurse -Filter 'summary.json' -ErrorAction SilentlyContinue|Sort-Object FullName)){
    $j=Get-Content -LiteralPath $file.FullName -Raw|ConvertFrom-Json
    Write-Output "CAE $($j.case)"
    Write-Summary 'Cadoryx' $j.ours
    foreach($k in 'same-mesh','same-mesh-ccx-face-loads','same-mesh-three-point-forces'){
        if($null -eq $j.$k){continue}
        $m=$j.$k
        Write-Output ("  {0}: largest displacement difference {1} of the largest, element stress {2} and nodal stress {3} of the peak von Mises, nodal stress with our averaging {4}, reaction {5} of the load" -f $k,(Format-Value $m.largestDisplacementDifferenceOverLargest),(Format-Value $m.elementMeanStressDifferenceOverPeakVonMises),(Format-Value $m.nodalStressDifferenceOverPeakVonMises),(Format-Value $m.oursAgainstCcxPointsVolumeWeightedOverPeak),(Format-Value $m.reactionDifferenceOverApplied))
    }
    foreach($g in $j.gmsh){
        Write-Summary "Gmsh -clmax $($g.clmax) ($($g.elements) elements)" $g
        Write-Summary '  our solver on that mesh' $g.oursOnThisMesh
        Write-Output ("      displacement difference to ccx on that mesh: {0} of the largest" -f (Format-Value $g.oursOnThisMesh.largestDisplacementDifferenceToCcxOverLargest))
        Write-Summary '  our own mesh of that size' $g.oursOwnMeshOfThisSize
    }
}
$cam=Join-Path $Folder 'cam\result.json'
if(Test-Path -LiteralPath $cam){
    $c=Get-Content -LiteralPath $cam -Raw|ConvertFrom-Json
    Write-Output ("CAM in FreeCAD {0}: {1}; cut length {2} mm, stock {3}, part {4}, to remove {5}, removed {6}, in the part {7}, left {8} mm3 in {9} pieces" -f $c.freecad,$c.status,(Format-Value $c.cutLengthMm),(Format-Value $c.stockVolume),(Format-Value $c.partVolume),(Format-Value $c.targetVolume),(Format-Value $c.removedVolume),(Format-Value $c.gougeVolume),(Format-Value $c.restVolume),@($c.rest).Count)
    foreach($p in $c.rest){Write-Output ("  left {0} mm3 in X {1}..{2} Y {3}..{4} Z {5}..{6}" -f (Format-Value $p.volume),(Format-Value $p.min[0]),(Format-Value $p.max[0]),(Format-Value $p.min[1]),(Format-Value $p.max[1]),(Format-Value $p.min[2]),(Format-Value $p.max[2]))}
}
if($failed){throw 'A comparison failed; see the test output above.'}
