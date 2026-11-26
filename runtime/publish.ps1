$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$cliProjectPath = Join-Path $scriptDir "src\InterFacer.Cli\InterFacer.Cli.csproj"
$inspectorProjectPath = Join-Path $scriptDir "src\InterFacer.Inspector\InterFacer.Inspector.csproj"
$outputDir = Join-Path $scriptDir "dist"

Write-Host "Publishing InterFacer.Cli and InterFacer.Inspector to $outputDir ..."

dotnet publish $cliProjectPath `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:PublishSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $outputDir

dotnet publish $inspectorProjectPath `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:PublishSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $outputDir

Write-Host ""
Write-Host "Publish complete:"
Write-Host "  - $(Join-Path $outputDir 'InterFacer.Cli.exe')"
Write-Host "  - $(Join-Path $outputDir 'InterFacer.Inspector.exe')"
