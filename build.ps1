# Build ProxyGate for Windows x64 (single self-contained exe).
# Requires .NET SDK 8: https://dotnet.microsoft.com/download/dotnet/8.0
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
dotnet run --project tests\CoreCheck -c Release
if ($LASTEXITCODE -ne 0) { throw "Core checks failed" }
dotnet publish src\ProxyGate.App -c Release -r win-x64 -o dist -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:PublishTrimmed=false -p:PublishReadyToRun=false -p:EnableWindowsTargeting=true
if ($LASTEXITCODE -ne 0) { throw "Publish failed" }
Write-Host "Done: $PSScriptRoot\dist\ProxyGate.exe"
