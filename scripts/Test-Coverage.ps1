<#
.SYNOPSIS
  Merges the Cobertura reports of a test run and enforces the line-coverage gate.

.DESCRIPTION
  `dotnet test <solution> --collect:"Code Coverage"` writes one Cobertura report
  per test project. Each one only measures what that project exercised, so the
  gate must not read a single report: a line counts as covered when any report
  covers it. Branch coverage is merged the same way (best covered count per line).

  Writes a summary to $env:GITHUB_STEP_SUMMARY when it is set.

.PARAMETER ResultsDir
  Folder searched recursively for *.cobertura.xml (default: _testResult).

.PARAMETER MinimumLineCoverage
  Required line coverage between 0.0 and 1.0 (default: $env:MINIMUM_LINE_COVERAGE, else 0).

.EXAMPLE
  .\scripts\Test-Coverage.ps1 -ResultsDir _testResult -MinimumLineCoverage 0.90
#>
[CmdletBinding()]
param(
   [string]$ResultsDir = "_testResult",
   [double]$MinimumLineCoverage = $(if ($env:MINIMUM_LINE_COVERAGE) { [double]::Parse($env:MINIMUM_LINE_COVERAGE, [Globalization.CultureInfo]::InvariantCulture) } else { 0 })
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Write-Summary([string]$Line) {
   Write-Host $Line
   if ($env:GITHUB_STEP_SUMMARY) {
      $Line | Add-Content -Path $env:GITHUB_STEP_SUMMARY
   }
}

$reports = @(Get-ChildItem -Path $ResultsDir -Recurse -Filter *.cobertura.xml -ErrorAction SilentlyContinue)
if ($reports.Count -eq 0) {
   Write-Summary "No coverage report was produced."
   Write-Error "No coverage report was produced; cannot enforce the coverage threshold."
   exit 1
}

# Key: "<file>|<line>" -> hit flag / best covered conditions.
$lineHits = @{}
$branchTotals = @{}
$branchCovered = @{}

foreach ($report in $reports) {
   [xml]$coverage = Get-Content -LiteralPath $report.FullName -Raw
   foreach ($class in $coverage.SelectNodes("//classes/class")) {
      $file = [string]$class.filename
      foreach ($line in $class.SelectNodes("lines/line")) {
         $key = "$file|$($line.number)"
         $hit = [long]$line.hits -gt 0
         $lineHits[$key] = ($lineHits.ContainsKey($key) -and $lineHits[$key]) -or $hit

         $condition = $line.GetAttribute("condition-coverage")
         if ($condition -match '\((\d+)/(\d+)\)') {
            $covered = [int]$Matches[1]
            $total = [int]$Matches[2]
            $branchTotals[$key] = [Math]::Max($(if ($branchTotals.ContainsKey($key)) { $branchTotals[$key] } else { 0 }), $total)
            $branchCovered[$key] = [Math]::Max($(if ($branchCovered.ContainsKey($key)) { $branchCovered[$key] } else { 0 }), $covered)
         }
      }
   }
}

if ($lineHits.Count -eq 0) {
   Write-Summary "The coverage reports hold no measured lines."
   Write-Error "The coverage reports hold no measured lines; cannot enforce the coverage threshold."
   exit 1
}

$coveredLines = @($lineHits.Values | Where-Object { $_ }).Count
$lineRate = $coveredLines / $lineHits.Count
$totalBranches = ($branchTotals.Values | Measure-Object -Sum).Sum
$branchRate = if ($totalBranches -gt 0) { ($branchCovered.Values | Measure-Object -Sum).Sum / $totalBranches } else { 1 }

$inv = [Globalization.CultureInfo]::InvariantCulture
Write-Summary "## Code coverage"
Write-Summary ""
Write-Summary ("- Reports merged: {0}" -f $reports.Count)
Write-Summary ([string]::Format($inv, "- Line coverage: {0:P2} ({1}/{2})", $lineRate, $coveredLines, $lineHits.Count))
Write-Summary ([string]::Format($inv, "- Branch coverage: {0:P2}", $branchRate))
Write-Summary ([string]::Format($inv, "- Required line coverage: {0:P2}", $MinimumLineCoverage))

if ($lineRate -lt $MinimumLineCoverage) {
   Write-Summary "- Result: FAILED (line coverage below the required threshold)"
   Write-Error ([string]::Format($inv, "Line coverage {0:P2} is below the required {1:P2}.", $lineRate, $MinimumLineCoverage))
   exit 1
}

Write-Summary "- Result: passed"
