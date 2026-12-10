$ErrorActionPreference = 'Stop'

$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$publishDirectory = [System.IO.Path]::GetFullPath((Join-Path $projectRoot 'publish-latest'))
$publishParent = [System.IO.Path]::GetDirectoryName($publishDirectory)
$publishName = [System.IO.Path]::GetFileName($publishDirectory)

if (-not [string]::Equals($publishParent, $projectRoot, [System.StringComparison]::OrdinalIgnoreCase) -or $publishName -ne 'publish-latest') {
    throw "Refusing to publish outside the expected output directory: $publishDirectory"
}

if (Test-Path -LiteralPath $publishDirectory) {
    Remove-Item -LiteralPath $publishDirectory -Recurse -Force
}

& dotnet publish (Join-Path $projectRoot 'XCapture.csproj') `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $publishDirectory

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$appExecutable = Join-Path $publishDirectory 'XCapture.exe'
if (-not (Test-Path -LiteralPath $appExecutable)) {
    throw 'The self-contained publish did not produce XCapture.exe.'
}

$frameworkDependentFiles = @(
    (Join-Path $publishDirectory 'XCapture.dll'),
    (Join-Path $publishDirectory 'XCapture.deps.json'),
    (Join-Path $publishDirectory 'XCapture.runtimeconfig.json')
)
$remainingFrameworkFiles = $frameworkDependentFiles | Where-Object { Test-Path -LiteralPath $_ }
if ($remainingFrameworkFiles.Count -gt 0) {
    throw "Framework-dependent files remain in the publish output: $($remainingFrameworkFiles -join ', ')"
}

Write-Host "Self-contained single-file publish verified: $appExecutable ($((Get-Item -LiteralPath $appExecutable).Length) bytes)"
