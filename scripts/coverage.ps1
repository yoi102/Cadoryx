param([string[]]$ReportPath)

$ErrorActionPreference = 'Stop'
$cadRoot = Split-Path -Parent $PSScriptRoot
$cadTestProjects = @('Cadoryx.Tests.Unit', 'Cadoryx.Tests.Integration', 'Cadoryx.Tests.UI')
$cadResults = $null

if (-not $ReportPath) {
    # Results live under the artifacts junction (G: storage). Never create a plain artifacts directory here.
    $cadArtifacts = Join-Path $cadRoot 'artifacts'
    $cadArtifactsItem = Get-Item -LiteralPath $cadArtifacts -Force -ErrorAction SilentlyContinue
    if (-not $cadArtifactsItem -or -not ($cadArtifactsItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Repository artifacts junction is missing; establish it with tools/ArtifactRetention/Initialize-ArtifactStorage.ps1 (Plan/Apply/Verify) first."
    }
    $cadStamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $cadResults = Join-Path $cadArtifacts "coverage-$cadStamp"
    Push-Location $cadRoot
    try {
        $ReportPath = foreach ($cadProject in $cadTestProjects) {
            $cadProjectResults = Join-Path $cadResults $cadProject
            dotnet test "$cadProject/$cadProject.csproj" -c Release --no-restore --nologo -v:q `
                --collect 'Code Coverage;Format=cobertura' --results-directory $cadProjectResults
            if ($LASTEXITCODE -ne 0) { throw "Coverage test run failed: $cadProject." }
            $cadReports = @(Get-ChildItem -LiteralPath $cadProjectResults -Recurse -Filter '*.cobertura.xml')
            if ($cadReports.Count -ne 1) { throw "Expected one Cobertura report for $cadProject; found $($cadReports.Count)." }
            $cadReports[0].FullName
        }
    }
    finally { Pop-Location }
}

$ReportPath = @($ReportPath | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
if (-not $cadResults) { $cadResults = Split-Path -Parent $ReportPath[0] }

# Merge reports: a method line counts once per (assembly, class, file, method, line, occurrence) and is covered when any
# report hit it. A branch line keeps the best covered/valid pair seen; this is a lower bound because Cobertura only
# stores counts, not which branches were taken. Occurrence indexes keep a single report's totals unchanged.
$cadLines = @{}
$cadBranches = @{}
foreach ($cadReport in $ReportPath) {
    [xml]$cadXml = Get-Content -LiteralPath $cadReport -Raw
    $cadSeen = @{}
    $cadRawLineValid = 0; $cadRawBranchValid = 0
    foreach ($cadPackage in $cadXml.coverage.packages.package) {
        $cadAssembly = [string]$cadPackage.name
        foreach ($cadClass in $cadPackage.classes.class) {
            $cadClassKey = "$cadAssembly|$($cadClass.name)|$($cadClass.filename)"
            # Cobertura's line-rate uses method lines, including multiple methods on one source line.
            foreach ($cadMethod in $cadClass.methods.method) {
                foreach ($cadLine in $cadMethod.lines.line) {
                    $cadRawLineValid++
                    $cadBase = "$cadClassKey|$($cadMethod.name)|$($cadMethod.signature)|$($cadLine.number)"
                    $cadSeen[$cadBase] = 1 + [int]$cadSeen[$cadBase]
                    $cadKey = "$cadBase|$($cadSeen[$cadBase])"
                    $cadCovered = [int]$cadLine.hits -gt 0
                    if ($cadLines.ContainsKey($cadKey)) { $cadLines[$cadKey].Covered = $cadLines[$cadKey].Covered -or $cadCovered }
                    else { $cadLines[$cadKey] = @{ Assembly = $cadAssembly; Covered = $cadCovered } }
                }
            }
            foreach ($cadLine in $cadClass.lines.line) {
                $cadCondition = $cadLine.GetAttribute('condition-coverage')
                if ($cadCondition -match '\((\d+)/(\d+)\)') {
                    $cadRawBranchValid += [int]$Matches[2]
                    $cadBase = "$cadClassKey|branch|$($cadLine.number)"
                    $cadSeen[$cadBase] = 1 + [int]$cadSeen[$cadBase]
                    $cadKey = "$cadBase|$($cadSeen[$cadBase])"
                    $cadPair = @{ Assembly = $cadAssembly; Covered = [int]$Matches[1]; Valid = [int]$Matches[2] }
                    if (-not $cadBranches.ContainsKey($cadKey) -or $cadPair.Covered -gt $cadBranches[$cadKey].Covered) { $cadBranches[$cadKey] = $cadPair }
                }
            }
        }
    }
    if ($cadRawLineValid -ne [int]$cadXml.coverage.'lines-valid' -or $cadRawBranchValid -ne [int]$cadXml.coverage.'branches-valid') {
        throw "Cobertura package totals do not match the report root: $cadReport"
    }
}

$cadTotals = @{}
function Get-CadTotal($cadAssembly) {
    if (-not $cadTotals.ContainsKey($cadAssembly)) { $cadTotals[$cadAssembly] = @{ LineValid = 0; LineCovered = 0; BranchValid = 0; BranchCovered = 0 } }
    $cadTotals[$cadAssembly]
}
foreach ($cadEntry in $cadLines.Values) {
    $cadTotal = Get-CadTotal $cadEntry.Assembly
    $cadTotal.LineValid++
    if ($cadEntry.Covered) { $cadTotal.LineCovered++ }
}
foreach ($cadEntry in $cadBranches.Values) {
    $cadTotal = Get-CadTotal $cadEntry.Assembly
    $cadTotal.BranchValid += $cadEntry.Valid
    $cadTotal.BranchCovered += $cadEntry.Covered
}
$cadRows = foreach ($cadAssembly in ($cadTotals.Keys | Sort-Object)) {
    $cadTotal = $cadTotals[$cadAssembly]
    $cadLineValid = $cadTotal.LineValid; $cadLineCovered = $cadTotal.LineCovered
    $cadBranchValid = $cadTotal.BranchValid; $cadBranchCovered = $cadTotal.BranchCovered
    [pscustomobject]@{
        Assembly = $cadAssembly
        LinesCovered = $cadLineCovered
        LinesValid = $cadLineValid
        BranchesCovered = $cadBranchCovered
        BranchesValid = $cadBranchValid
        LinePercent = if ($cadLineValid) { [math]::Round(100 * $cadLineCovered / $cadLineValid, 1) } else { 0 }
        BranchPercent = if ($cadBranchValid) { [math]::Round(100 * $cadBranchCovered / $cadBranchValid, 1) } else { 0 }
    }
}

function Get-CadSummary($cadName, $cadItems) {
    $cadLineValid = ($cadItems | Measure-Object LinesValid -Sum).Sum
    $cadLineCovered = ($cadItems | Measure-Object LinesCovered -Sum).Sum
    $cadBranchValid = ($cadItems | Measure-Object BranchesValid -Sum).Sum
    $cadBranchCovered = ($cadItems | Measure-Object BranchesCovered -Sum).Sum
    [pscustomobject]@{
        Scope = $cadName
        LinesCovered = $cadLineCovered
        LinesValid = $cadLineValid
        LinePercent = [math]::Round(100 * $cadLineCovered / $cadLineValid, 1)
        BranchesCovered = $cadBranchCovered
        BranchesValid = $cadBranchValid
        BranchPercent = [math]::Round(100 * $cadBranchCovered / $cadBranchValid, 1)
    }
}

$cadProduction = @($cadRows | Where-Object { $_.Assembly -like 'Cadoryx.*' -and $_.Assembly -notlike 'Cadoryx.Tests*' })
$cadHandwritten = @($cadProduction | Where-Object { $_.Assembly -ne 'Cadoryx.Lang' })
$cadSummary = @(
    Get-CadSummary 'Merged Cobertura reports' $cadRows
    Get-CadSummary 'Cadoryx production assemblies' $cadProduction
    Get-CadSummary 'Cadoryx excluding generated localization' $cadHandwritten
)

$cadResult = [pscustomobject]@{
    Reports = $ReportPath
    ScopeNote = 'xUnit-loaded managed assemblies only, merged across the Unit, Integration and UI test processes; WPF executable, native OCCT and desktop smoke are excluded. Merged branch coverage is a lower bound.'
    Summary = $cadSummary
    Assemblies = @($cadProduction | Sort-Object Assembly)
}
$cadSummary | Format-Table -AutoSize | Out-String | Write-Output
$cadResult.Assemblies | Format-Table Assembly, LinePercent, BranchPercent, LinesCovered, LinesValid -AutoSize | Out-String | Write-Output
$cadJson = Join-Path $cadResults 'summary.json'
$cadResult | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $cadJson -Encoding utf8
foreach ($cadReport in $ReportPath) { Write-Output "Cobertura: $cadReport" }
Write-Output "Summary: $cadJson"
