#Requires -Version 5.1
param([string]$NativeRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path -LiteralPath $NativeRoot).Path
$artifacts = Join-Path $root "artifacts"
$output = Join-Path $artifacts "release-artvault-win-x64"
$project = Join-Path $root "src\ArtVault.Desktop\ArtVault.Desktop.csproj"

foreach ($directory in @($artifacts, $output)) {
    if (Test-Path -LiteralPath $directory) {
        $entry = Get-Item -LiteralPath $directory -Force
        if ($entry.FullName -ne $directory -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected release directory: $directory"
        }
    }
}

if (Test-Path -LiteralPath $output) {
    Remove-Item -LiteralPath $output -Recurse -Force
}

$publishArgs = @($project, "-c", "Release", "-r", "win-x64", "--self-contained", "true",
    "-p:PublishSingleFile=false", "-p:DebugType=None", "-p:DebugSymbols=false", "-o", $output, "--nologo")
& dotnet publish @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed: $project" }

Write-Host "ArtVault payload: $output"
