param(
    [string]$Configuration = "Release",
    [string]$OutputDirectory = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $root "dist/MiniFaner"
}

$serviceOut = Join-Path $root "dist/_service"
$appOut = Join-Path $root "dist/_app"
$signPfx = Join-Path $root "keys/CodeSignKey.pfx"
$signPasswordFile = Join-Path $root "keys/signing.password"

if (-not [string]::IsNullOrWhiteSpace($env:MINIFANER_PFX_PASSWORD)) {
    $signPassword = $env:MINIFANER_PFX_PASSWORD
} elseif (Test-Path $signPasswordFile) {
    $signPassword = (Get-Content $signPasswordFile -Raw).Trim()
} else {
    $signPassword = "12345"
}

function Invoke-ReleaseSigning {
    param([string[]]$Files)
    if (-not (Test-Path $signPfx)) { throw "Code signing certificate not found: $signPfx" }
    $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($signPfx, $signPassword)
    if (-not $certificate.HasPrivateKey) { throw "Code signing certificate has no private key: $signPfx" }
    $timestampServers = @("https://timestamp.digicert.com", "http://timestamp.digicert.com")
    foreach ($file in $Files) {
        if (-not (Test-Path $file)) { throw "Signing target not found: $file" }
        $signed = $false
        foreach ($server in $timestampServers) {
            try {
                $result = Set-AuthenticodeSignature -FilePath $file -Certificate $certificate -HashAlgorithm SHA256 -TimestampServer $server
                if ($null -ne $result.SignerCertificate -and $null -ne $result.TimeStamperCertificate) {
                    $signed = $true
                    break
                }
                Write-Warning ("Timestamp from {0} was not applied to {1}: {2}" -f $server, (Split-Path $file -Leaf), $result.StatusMessage)
            } catch {
                Write-Warning ("Signing with timestamp server {0} failed for {1}: {2}" -f $server, (Split-Path $file -Leaf), $_.Exception.Message)
            }
        }
        if (-not $signed) { throw "Code signing failed: $file" }
        $check = Get-AuthenticodeSignature -FilePath $file
        Write-Host ("Signed: {0} | Subject: {1} | Status: {2}" -f (Split-Path $file -Leaf), $check.SignerCertificate.Subject, $check.Status)
        if ($null -eq $check.TimeStamperCertificate) { throw "Missing RFC3161 timestamp: $file" }
        if ($check.Status -ne "Valid") {
            $chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
            [void]$chain.Build($check.SignerCertificate)
            $otherStatuses = @($chain.ChainStatus | Where-Object { $_.Status -ne "UntrustedRoot" })
            if ($check.Status -eq "UnknownError" -and $chain.ChainStatus.Count -gt 0 -and $otherStatuses.Count -eq 0) {
                Write-Warning ("Certificate chain is untrusted on this machine: {0}" -f $check.StatusMessage)
            } else {
                throw ("Signature is not valid: {0} ({1})" -f $check.Status, $check.StatusMessage)
            }
        }
    }
}

Remove-Item $serviceOut -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $appOut -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $OutputDirectory -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "Publishing MiniFanerSvc..."
dotnet publish (Join-Path $root "src/MiniFaner.Service/MiniFaner.Service.csproj") -c $Configuration -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:InvariantGlobalization=true -p:IncludeNativeLibrariesForSelfExtract=true -p:ServerGarbageCollection=false -p:TieredPGO=true -p:DebugType=None -o $serviceOut
if ($LASTEXITCODE -ne 0) { throw "Service publish failed" }

Write-Host "Publishing MiniFaner UI..."
dotnet publish (Join-Path $root "src/MiniFaner.App/MiniFaner.App.csproj") -c $Configuration -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:IncludeNativeLibrariesForSelfExtract=true -p:ServerGarbageCollection=false -p:TieredPGO=true -p:DebugType=None -o $appOut
if ($LASTEXITCODE -ne 0) { throw "UI publish failed" }

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $OutputDirectory "modules") | Out-Null
Copy-Item (Join-Path $serviceOut "MiniFanerSvc.exe") $OutputDirectory
Copy-Item (Join-Path $appOut "MiniFaner.exe") $OutputDirectory
Write-Host "Signing shipped binaries..."
Invoke-ReleaseSigning -Files @((Join-Path $OutputDirectory "MiniFaner.exe"), (Join-Path $OutputDirectory "MiniFanerSvc.exe"))
Copy-Item (Join-Path $root "README.md") $OutputDirectory
Copy-Item (Join-Path $root "modules/LpcIO.bin") (Join-Path $OutputDirectory "modules/LpcIO.bin")
New-Item -ItemType Directory -Force -Path (Join-Path $OutputDirectory "diagnostics") | Out-Null
Copy-Item (Join-Path $root "build/package/diagnostics/README.txt") (Join-Path $OutputDirectory "diagnostics/README.txt")
$docsOut = Join-Path $OutputDirectory "docs"
New-Item -ItemType Directory -Force -Path $docsOut | Out-Null
Copy-Item (Join-Path $root "README.md") $docsOut
Copy-Item (Join-Path $root "README.en.md") $docsOut
Copy-Item (Join-Path $root "docs/*.md") $docsOut
Copy-Item (Join-Path $root "docs/screenshots") $docsOut -Recurse -Force

Get-ChildItem $OutputDirectory -File | ForEach-Object {
    Write-Host ("  {0,-18} {1,8:N0} KB" -f $_.Name, ($_.Length / 1KB))
}

$props = [xml](Get-Content (Join-Path $root "Directory.Build.props"))
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version

$portableZip = Join-Path $root ("dist/MiniFaner-{0}.zip" -f $version)
Remove-Item $portableZip -Force -ErrorAction SilentlyContinue
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($OutputDirectory, $portableZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Write-Host ("Portable: {0} ({1:N0} B)" -f $portableZip, (Get-Item $portableZip).Length)

function Resolve-Iscc {
    $candidates = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($env:INNO_SETUP_DIR)) {
        $candidates.Add((Join-Path $env:INNO_SETUP_DIR "ISCC.exe"))
    }
    if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        $candidates.Add((Join-Path $env:LOCALAPPDATA "Programs/Inno Setup 6/ISCC.exe"))
    }
    if (-not [string]::IsNullOrWhiteSpace(${env:ProgramFiles(x86)})) {
        $candidates.Add((Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6/ISCC.exe"))
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ProgramFiles)) {
        $candidates.Add((Join-Path $env:ProgramFiles "Inno Setup 6/ISCC.exe"))
    }
    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) { return $candidate }
    }
    throw ("ISCC.exe not found. Install Inno Setup 6.4 or newer, or point INNO_SETUP_DIR at its folder. Checked: {0}" -f ($candidates -join "; "))
}

$iscc = Resolve-Iscc
$installerScript = Join-Path $root "installer/MiniFaner.iss"
Write-Host ("Compiling installer with {0}..." -f $iscc)
& $iscc ("/DMyAppVersion={0}" -f $version) $installerScript
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compile failed: $installerScript" }

$setupExe = Join-Path $root ("dist/MiniFanerSetup-{0}.exe" -f $version)
if (-not (Test-Path $setupExe)) { throw "Installer not produced: $setupExe" }
Invoke-ReleaseSigning -Files @($setupExe)
$setupFile = Get-Item $setupExe
Write-Host ("Setup: {0} ({1:N0} B)" -f $setupFile.Name, $setupFile.Length)
Write-Host ("SHA256: {0}" -f (Get-FileHash $setupExe -Algorithm SHA256).Hash)
Write-Host "Done: $OutputDirectory"
