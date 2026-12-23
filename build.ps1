# Build ProxyGate for Windows x64 (single self-contained exe, without compression).
# Requires .NET SDK 8: https://dotnet.microsoft.com/download/dotnet/8.0
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
dotnet run --project tests\CoreCheck -c Release
if ($LASTEXITCODE -ne 0) { throw "Core checks failed" }
dotnet publish src\ProxyGate.App -c Release -r win-x64 -o dist -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false -p:PublishTrimmed=false -p:PublishReadyToRun=false -p:EnableWindowsTargeting=true
if ($LASTEXITCODE -ne 0) { throw "Publish failed" }

# Authenticode signing (optional but recommended).
# A code-signed exe gets more leeway from antivirus heuristics than an unsigned
# one, especially for a single-file bundle. Set one of:
#   $env:PROXYGATE_SIGN_PFX        = path to a .pfx code-signing certificate
#   $env:PROXYGATE_SIGN_PASSWORD   = password for the .pfx (optional)
#   $env:PROXYGATE_SIGN_THUMBPRINT = SHA-1 thumbprint of a cert in CurrentUser\My
# signtool.exe must be on PATH or installed with the Windows SDK.
$exe = Join-Path $PSScriptRoot "dist\ProxyGate.exe"
$signPfx = $env:PROXYGATE_SIGN_PFX
$signThumb = $env:PROXYGATE_SIGN_THUMBPRINT
$signPassword = $env:PROXYGATE_SIGN_PASSWORD
if ($signPfx -or $signThumb) {
    $signtool = $null
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { $signtool = $cmd.Source }
    if (-not $signtool) {
        $sdkRoots = @(
            "${env:ProgramFiles(x86)}\Windows Kits\10\bin",
            "$env:ProgramFiles\Windows Kits\10\bin"
        )
        foreach ($root in $sdkRoots) {
            if (Test-Path $root) {
                $found = Get-ChildItem $root -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue | Select-Object -First 1
                if ($found) { $signtool = $found.FullName; break }
            }
        }
    }
    if (-not $signtool) {
        throw "signtool.exe not found; cannot sign. Install the Windows SDK or add signtool to PATH."
    }
    $signArgs = @("sign", "/fd", "sha256", "/tr", "http://timestamp.digicert.com", "/td", "sha256")
    if ($signPfx) {
        $signArgs += @("/f", $signPfx)
        if ($signPassword) { $signArgs += @("/p", $signPassword) }
    } else {
        $signArgs += @("/sha1", $signThumb, "/s", "My")
    }
    $signArgs += $exe
    & $signtool @signArgs
    if ($LASTEXITCODE -ne 0) { throw "Signing failed" }
    Write-Host "Signed: $exe"
} else {
    Write-Host "Signing skipped: set PROXYGATE_SIGN_PFX or PROXYGATE_SIGN_THUMBPRINT to sign the exe. An unsigned exe gets less AV leeway."
}

Write-Host "Done: $PSScriptRoot\dist\ProxyGate.exe"
