param(
    [Parameter(Mandatory = $true)]
    [string]$ProjectPath,

    [Parameter(Mandatory = $true)]
    [string]$ExpectedPath
)

$ErrorActionPreference = "Stop"
$repositoryRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "../../..")).Path
$testProjectPath = Join-Path $repositoryRoot "tests/CodeGraphExtractor.Tests/CodeGraphExtractor.Tests.csproj"
$resolvedProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path
$resolvedExpectedPath = (Resolve-Path -LiteralPath $ExpectedPath).Path
$previousProjectPath = $env:CODE_GRAPH_PROJECT_PATH
$previousExpectedPath = $env:CODE_GRAPH_EXPECTED_PATH

Write-Host "Project: $resolvedProjectPath"
Write-Host "Expected: $resolvedExpectedPath"
try {
    $env:CODE_GRAPH_PROJECT_PATH = $resolvedProjectPath
    $env:CODE_GRAPH_EXPECTED_PATH = $resolvedExpectedPath
    dotnet test --project $testProjectPath -- --filter "FullyQualifiedName~CodeGraphIntegration_MatchesExpectedGraph"
    $testExitCode = $LASTEXITCODE
} finally {
    $env:CODE_GRAPH_PROJECT_PATH = $previousProjectPath
    $env:CODE_GRAPH_EXPECTED_PATH = $previousExpectedPath
}

if ($testExitCode -ne 0) {
    Write-Host "VALIDATION FAILED"
    exit $testExitCode
}
Write-Host "VALIDATION PASSED"
