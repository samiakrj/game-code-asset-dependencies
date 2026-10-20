param(
    [Parameter(Mandatory = $true)]
    [string]$ProjectPath,

    [Parameter(Mandatory = $true)]
    [string]$ExpectedPath
)

$ErrorActionPreference = "Stop"

$repoRoot = Resolve-Path(
    Join-Path $PSScriptRoot "..\..\.."
)

$testProject = Join-Path `
    $repoRoot `
    "tests\CodeGraphExtractor.Tests\CodeGraphExtractor.Tests.csproj"

$resolvedProjectPath = (
    Resolve-Path $ProjectPath
).Path

$resolvedExpectedPath = (
    Resolve-Path $ExpectedPath
).Path

Write-Host ""
Write-Host "========================================"
Write-Host " Code Graph Integration Validation"
Write-Host "========================================"
Write-Host ""
Write-Host "Project:"
Write-Host "  $resolvedProjectPath"
Write-Host ""
Write-Host "Expected:"
Write-Host "  $resolvedExpectedPath"
Write-Host ""

$previousProjectPath =
    $env:CODE_GRAPH_PROJECT_PATH

$previousExpectedPath =
    $env:CODE_GRAPH_EXPECTED_PATH

try
{
    $env:CODE_GRAPH_PROJECT_PATH =
        $resolvedProjectPath

    $env:CODE_GRAPH_EXPECTED_PATH =
        $resolvedExpectedPath

    dotnet test --project `
        $testProject `
        --filter "FullyQualifiedName~CodeGraphIntegration_MatchesExpectedGraph"

    if ($LASTEXITCODE -ne 0)
    {
        Write-Host ""
        Write-Host "VALIDATION FAILED"
        exit $LASTEXITCODE
    }

    Write-Host ""
    Write-Host "VALIDATION PASSED"
}
finally
{
    $env:CODE_GRAPH_PROJECT_PATH =
        $previousProjectPath

    $env:CODE_GRAPH_EXPECTED_PATH =
        $previousExpectedPath
}
