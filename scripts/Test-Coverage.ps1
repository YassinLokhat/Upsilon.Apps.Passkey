<#
.SYNOPSIS
  Merges the Cobertura reports of a test run and enforces the line-coverage gate.

.DESCRIPTION
  `dotnet test <solution> --collect:"Code Coverage"` writes one Cobertura report
  per test project. Each one only measures what that project exercised, so the
  gate must not read a single report: a line counts as covered when any report
  covers it. Branch coverage is merged the same way (best covered count per line).

  The threshold applies to every measured assembly (Cobertura package) on its
  own, so a well-tested assembly cannot hide a poorly tested one.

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

# Per package, keyed by "<file>|<line>": hit flag / best covered conditions.
$packages = @{}

foreach ($report in $reports) {
   [xml]$coverage = Get-Content -LiteralPath $report.FullName -Raw
   foreach ($package in $coverage.SelectNodes("//packages/package")) {
      $name = [string]$package.name
      if (-not $packages.ContainsKey($name)) {
         $packages[$name] = @{ Lines = @{}; BranchTotals = @{}; BranchCovered = @{} }
      }
      $stats = $packages[$name]

      foreach ($class in $package.SelectNodes("classes/class")) {
         $file = [string]$class.filename
         foreach ($line in $class.SelectNodes("lines/line")) {
            $key = "$file|$($line.number)"
            $hit = [long]$line.hits -gt 0
            $stats.Lines[$key] = ($stats.Lines.ContainsKey($key) -and $stats.Lines[$key]) -or $hit

            $condition = $line.GetAttribute("condition-coverage")
            if ($condition -match '\((\d+)/(\d+)\)') {
               $covered = [int]$Matches[1]
               $total = [int]$Matches[2]
               $stats.BranchTotals[$key] = [Math]::Max($(if ($stats.BranchTotals.ContainsKey($key)) { $stats.BranchTotals[$key] } else { 0 }), $total)
               $stats.BranchCovered[$key] = [Math]::Max($(if ($stats.BranchCovered.ContainsKey($key)) { $stats.BranchCovered[$key] } else { 0 }), $covered)
            }
         }
      }
   }
}

$measured = @($packages.Keys | Where-Object { $packages[$_].Lines.Count -gt 0 } | Sort-Object)
if ($measured.Count -eq 0) {
   Write-Summary "The coverage reports hold no measured lines."
   Write-Error "The coverage reports hold no measured lines; cannot enforce the coverage threshold."
   exit 1
}

$inv = [Globalization.CultureInfo]::InvariantCulture
Write-Summary "## Code coverage"
Write-Summary ""
Write-Summary ("- Reports merged: {0}" -f $reports.Count)
Write-Summary ([string]::Format($inv, "- Required line coverage (per assembly): {0:P2}", $MinimumLineCoverage))
Write-Summary ""
Write-Summary "| Assembly | Line coverage | Lines | Branch coverage | Result |"
Write-Summary "| --- | ---: | ---: | ---: | --- |"

$failed = @()
foreach ($name in $measured) {
   $stats = $packages[$name]
   $coveredLines = @($stats.Lines.Values | Where-Object { $_ }).Count
   $lineRate = $coveredLines / $stats.Lines.Count
   $totalBranches = ($stats.BranchTotals.Values | Measure-Object -Sum).Sum
   $branchRate = if ($totalBranches -gt 0) { ($stats.BranchCovered.Values | Measure-Object -Sum).Sum / $totalBranches } else { 1 }
   $passed = $lineRate -ge $MinimumLineCoverage
   if (-not $passed) {
      $failed += [string]::Format($inv, "{0} ({1:P2})", $name, $lineRate)
   }

   Write-Summary ([string]::Format($inv, "| {0} | {1:P2} | {2}/{3} | {4:P2} | {5} |",
         $name, $lineRate, $coveredLines, $stats.Lines.Count, $branchRate, $(if ($passed) { "passed" } else { "FAILED" })))
}

Write-Summary ""
if ($failed.Count -gt 0) {
   Write-Summary "- Result: FAILED (line coverage below the required threshold)"
   Write-Error ([string]::Format($inv, "Line coverage below the required {0:P2}: {1}.", $MinimumLineCoverage, ($failed -join ", ")))
   exit 1
}

Write-Summary "- Result: passed"
