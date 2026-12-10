param(
    [Parameter(Mandatory = $true)]
    [string]$OutputDirectory,
    [Parameter(Mandatory = $true)]
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\ShellExtension\XCaptureContextMenu.cs'
$source = [System.IO.Path]::GetFullPath($source)
$outputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
$output = Join-Path $outputDirectory "XCaptureShellExtension-$Version.dll"
$candidates = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
$compiler = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $compiler) {
    throw 'The .NET Framework C# compiler was not found.'
}

New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$arguments = @(
    '/nologo',
    '/target:library',
    '/optimize+',
    "/out:$output",
    '/reference:System.dll',
    '/reference:System.Drawing.dll',
    $source
)
& $compiler @arguments
if ($LASTEXITCODE -ne 0) {
    throw "Shell extension compilation failed with exit code $LASTEXITCODE."
}
