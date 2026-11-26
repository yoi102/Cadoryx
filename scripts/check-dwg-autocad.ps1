# Checks DWG exchange against AutoCAD without opening a window (docs/DWG.md):
#   1. our drawing sheets are written, AutoCAD's console audits them, counts entities, layers and labels, and saves them again;
#   2. AutoCAD draws known entities and saves them as R14, 2000, 2004, 2007, 2010, 2013 and 2018; our sketch import must read them exactly.
# Needs a licensed AutoCAD (accoreconsole.exe) and a Release build of Cadoryx.Tests.Integration. Runs on Windows PowerShell 5.1 and PowerShell 7.
#   scripts/check-dwg-autocad.ps1 -Folder <empty folder>
param([Parameter(Mandatory)][string]$Folder,[string]$AutoCad='C:\Program Files\Autodesk\AutoCAD 2026\accoreconsole.exe',[int]$TimeoutSeconds=240)
$ErrorActionPreference='Stop'
$Folder=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Folder)
if(!(Test-Path -LiteralPath $AutoCad)){throw "AutoCAD console not found: $AutoCad"}
if((Test-Path -LiteralPath $Folder) -and @(Get-ChildItem -LiteralPath $Folder -Force).Count){throw "The folder must be empty: $Folder"}
$out=Join-Path $Folder 'out';$in=Join-Path $Folder 'in';$null=New-Item -ItemType Directory -Force -Path $out,$in
$w=$Folder.Replace('\','/')
$repo=Split-Path -Parent $PSScriptRoot
function Invoke-Tests([string]$filter){
    & dotnet test (Join-Path $repo 'Cadoryx.Tests.Integration') -c Release --no-build --nologo --filter $filter
    if($LASTEXITCODE -ne 0){throw "Tests failed: $filter"}
}
function Invoke-AutoCad([string[]]$arguments,[string]$log){
    $p=Start-Process -FilePath $AutoCad -ArgumentList $arguments -RedirectStandardOutput $log -NoNewWindow -PassThru
    if(!$p.WaitForExit($TimeoutSeconds*1000)){$p.Kill();throw "AutoCAD console did not finish: $log"}
}
$env:CADORYX_DWG_OUT=$out;try{Invoke-Tests 'FullyQualifiedName~DwgExternalTests.SheetsAreWrittenForAnotherProgram'}finally{$env:CADORYX_DWG_OUT=$null}

$check=@"
(setvar "CMDECHO" 1)
_.AUDIT
_N
(defun cnt (typ / ss) (setq ss (ssget "X" (list (cons 0 typ)))) (if ss (sslength ss) 0))
(setq f (open "$w/out/report-sheets.txt" "w"))
(write-line (strcat "LINE " (itoa (cnt "LINE"))) f)
(write-line (strcat "TEXT " (itoa (cnt "TEXT"))) f)
(write-line (strcat "MODEL " (itoa (sslength (ssget "X" (list (cons 410 "Model")))))) f)
(setq l (tblnext "LAYER" T))
(while l (write-line (strcat "LAYER " (cdr (assoc 2 l))) f) (setq l (tblnext "LAYER")))
(setq ss (ssget "X" '((0 . "TEXT"))) i 0)
(if ss (while (< i (sslength ss)) (write-line (strcat "LABEL " (cdr (assoc 1 (entget (ssname ss i))))) f) (setq i (1+ i))))
(close f)
(command "_.SAVEAS" "2018" "$w/in/cadoryx-sheets-resaved.dwg")
_.QUIT
_Y
"@
$create=@"
(setvar "CMDECHO" 1)
(setvar "INSUNITS" 4)
(entmake '((0 . "LINE") (10 0.0 0.0 0.0) (11 100.0 0.0 0.0)))
(entmake '((0 . "CIRCLE") (10 50.0 50.0 0.0) (40 . 20.0)))
(entmake (list '(0 . "ARC") '(10 0.0 0.0 0.0) '(40 . 30.0) '(50 . 0.0) (cons 51 (/ pi 2))))
(entmake '((0 . "LWPOLYLINE") (100 . "AcDbEntity") (100 . "AcDbPolyline") (90 . 4) (70 . 1) (10 0.0 200.0) (42 . 0.0) (10 40.0 200.0) (42 . 1.0) (10 40.0 240.0) (42 . 0.0) (10 0.0 240.0) (42 . 0.0)))
(entmake '((0 . "ELLIPSE") (100 . "AcDbEntity") (100 . "AcDbEllipse") (10 200.0 0.0 0.0) (11 50.0 0.0 0.0) (210 0.0 0.0 1.0) (40 . 0.5) (41 . 0.0) (42 . 6.283185307179586)))
(entmake '((0 . "POINT") (10 7.0 8.0 0.0)))
(entmake '((0 . "SPLINE") (100 . "AcDbEntity") (100 . "AcDbSpline") (210 0.0 0.0 1.0) (70 . 8) (71 . 3) (72 . 8) (73 . 4) (74 . 0) (42 . 1e-10) (43 . 1e-10) (40 . 0.0) (40 . 0.0) (40 . 0.0) (40 . 0.0) (40 . 1.0) (40 . 1.0) (40 . 1.0) (40 . 1.0) (10 300.0 0.0 0.0) (10 310.0 20.0 0.0) (10 330.0 20.0 0.0) (10 340.0 0.0 0.0)))
(entmake '((0 . "TEXT") (10 0.0 300.0 0.0) (40 . 5.0) (1 . "external")))
$((('2018','2018'),('2013','2013'),('2010','2010'),('2007','2007'),('2004','2004'),('2000','2000'),('R14','r14')|ForEach-Object{"(command `"_.SAVEAS`" `"$($_[0])`" `"$w/in/external-$($_[1]).dwg`")"}) -join "`n")
_.QUIT
_Y
"@
# LF only, ending in a line break: a carriage return answers the QUIT prompt with its default (No), and without the last break the console waits.
[IO.File]::WriteAllText((Join-Path $Folder "check.scr"),(($check -replace "`r`n","`n")+"`n"));[IO.File]::WriteAllText((Join-Path $Folder "create.scr"),(($create -replace "`r`n","`n")+"`n"))
Invoke-AutoCad @('/i',"`"$out\cadoryx-sheets.dwg`"",'/s',"`"$Folder\check.scr`"",'/l','en-US') (Join-Path $Folder 'check.log')
Invoke-AutoCad @('/s',"`"$Folder\create.scr`"",'/l','en-US') (Join-Path $Folder 'create.log')
$audit=([Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes((Join-Path $Folder 'check.log'))) -replace "`0",'')
$errorsWord=-join[char[]](0x4E2A,0x9519,0x8BEF);$foundWord=-join[char[]](0x5171,0x53D1,0x73B0)
$auditLine=@($audit -split "`n"|Where-Object{$_ -match "(\d+) ($errorsWord|errors? found)"})
if(!$auditLine.Count){throw 'AUDIT printed no result.'}
Write-Output ("AutoCAD audit: "+$auditLine[-1].Trim())

# AutoLISP writes labels outside the console code page as \U+XXXX.
$report=[IO.File]::ReadAllLines((Join-Path $out 'report-sheets.txt'),[Text.Encoding]::Default)
$expected=Get-Content -LiteralPath (Join-Path $out 'cadoryx-sheets.expected.json') -Raw -Encoding UTF8|ConvertFrom-Json
function Get-Count([string]$name){[int](($report|Where-Object{$_ -like "$name *"}|Select-Object -First 1) -split ' ')[1]}
$labels=@($report|Where-Object{$_ -like 'LABEL *'}|ForEach-Object{[regex]::Replace($_.Substring(6),'\\U\+([0-9A-Fa-f]{4})',{param($m)[string][char][Convert]::ToInt32($m.Groups[1].Value,16)})})
$layers=@($report|Where-Object{$_ -like 'LAYER *'}|ForEach-Object{$_.Substring(6)})
$problems=@()
if((Get-Count 'LINE') -ne $expected.lines){$problems+="lines $(Get-Count 'LINE') <> $($expected.lines)"}
if((Get-Count 'TEXT') -ne $expected.texts){$problems+="texts $(Get-Count 'TEXT') <> $($expected.texts)"}
if((Get-Count 'MODEL') -ne $expected.entities){$problems+="model entities $(Get-Count 'MODEL') <> $($expected.entities)"}
if(@(Compare-Object @($expected.layers) $layers -CaseSensitive).Count){$problems+='layers differ'}
if(@(Compare-Object @($expected.labels) $labels -CaseSensitive).Count){$problems+='labels differ'}
if($auditLine[-1] -notmatch "($foundWord 0 $errorsWord|0 errors found)"){$problems+='audit found errors'}
if($problems.Count){throw ('AutoCAD saw something else: '+($problems -join '; '))}
Write-Output "AutoCAD read $($expected.lines) lines, $($expected.texts) labels and $($layers.Count) layers as written."
Copy-Item -LiteralPath (Join-Path $out 'cadoryx-sheets.expected.json') -Destination $in
$env:CADORYX_DWG_IN=$in;try{Invoke-Tests 'FullyQualifiedName~DwgExternalTests.EntitiesDrawnByAnotherProgramAreReadExactly'}finally{$env:CADORYX_DWG_IN=$null}
Write-Output "Files written by AutoCAD were read exactly: $(@(Get-ChildItem -LiteralPath $in -Filter 'external-*.dwg').Count) versions."
