#Requires -Version 7.4
#Requires -PSEdition Core

[CmdletBinding()]
param()

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

if (-not $IsWindows) { throw 'Windows is required for the Authenticode rehearsal.' }

$repo = Split-Path (Split-Path (Split-Path $PSScriptRoot))
$work = [IO.Directory]::CreateTempSubdirectory('tesserafin-w6-').FullName
$trustStore = 'Cert:\LocalMachine\Root'
$thumbprint = $null

try {
    $signTool = Get-ChildItem -Path "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -File |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending |
        Select-Object -ExpandProperty FullName -First 1
    if (-not $signTool) { throw 'The Windows SDK SignTool was not found.' }

    # Use the real WiX authoring with a local synthetic executable and a tiny
    # stage. This exercises the two Authenticode formats without signing a
    # release build or acquiring any production input.
    $project = Join-Path $work 'project'
    $stage = Join-Path $work 'stage'
    & dotnet new console --name tesserafin --framework net10.0 --output $project --no-restore
    & dotnet publish (Join-Path $project 'tesserafin.csproj') --output $stage --configuration Release
    $web = New-Item -ItemType Directory -Path (Join-Path $stage 'web')
    'Windows signing rehearsal' | Set-Content -Path (Join-Path $web.FullName 'index.html')
    $ffmpeg = New-Item -ItemType Directory -Path (Join-Path $stage 'ffmpeg/bin') -Force
    Copy-Item -LiteralPath (Join-Path $stage 'tesserafin.exe') -Destination (Join-Path $ffmpeg.FullName 'ffmpeg.exe')
    $unsignedMsi = Join-Path $work 'unsigned.msi'
    & {
        # W4 handles the native installer exit codes and verifies the tools by version.
        $PSNativeCommandUseErrorActionPreference = $false
        $env:PATH = "$(Join-Path $env:USERPROFILE '.dotnet/tools');$env:PATH"
        & (Join-Path $repo 'ci/windows/w4/build-msi.ps1') -RepoRoot $repo -StageRoot $stage `
            -HarvestRoot (Join-Path $work 'harvest') -OutPath $unsignedMsi
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $unsignedMsi -PathType Leaf)) {
            throw 'The WiX rehearsal MSI was not built.'
        }
    }

    Write-Host 'Creating the disposable Authenticode certificate'
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=Tesserafin Authenticode Rehearsal' `
        -CertStoreLocation 'Cert:\CurrentUser\My' -HashAlgorithm SHA256 -NotAfter (Get-Date).AddHours(2)
    $thumbprint = $cert.Thumbprint
    $certificateFile = Join-Path $work 'rehearsal.cer'
    Export-Certificate -Cert $cert -FilePath $certificateFile | Out-Null
    # The runner can trust the disposable certificate in the machine store without
    # the interactive confirmation associated with adding a user trusted root.
    Write-Host 'Trusting the disposable certificate on the Windows runner'
    Import-Certificate -FilePath $certificateFile -CertStoreLocation $trustStore | Out-Null

    $unsignedExe = Join-Path $stage 'tesserafin.exe'
    foreach ($source in @($unsignedExe, $unsignedMsi)) {
        $extension = [IO.Path]::GetExtension($source)
        Write-Host "Checking unsigned $extension"
        $unsignedHash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
        if ((Get-AuthenticodeSignature -LiteralPath $source).Status -ne 'NotSigned') {
            throw "Expected an unsigned rehearsal input: $source"
        }

        $signed = Join-Path $work "signed$extension"
        Copy-Item -LiteralPath $source -Destination $signed
        Write-Host "Signing and verifying $extension"
        & $signTool sign /fd SHA256 /sha1 $thumbprint $signed
        & $signTool verify /pa /v $signed

        $signature = Get-AuthenticodeSignature -LiteralPath $signed
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $thumbprint) {
            throw "Signature verification or signer identity failed for $extension"
        }
        $signedHash = (Get-FileHash -LiteralPath $signed -Algorithm SHA256).Hash
        if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $unsignedHash -or
            $signedHash -eq $unsignedHash) {
            throw "Unsigned input or signing output digest is incorrect for $extension"
        }
        Write-Host "Verified $extension, unsigned SHA-256 $unsignedHash, signed SHA-256 $signedHash"
    }
} finally {
    if ($thumbprint) {
        Remove-Item -LiteralPath (Join-Path $trustStore $thumbprint) -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath "Cert:\CurrentUser\My\$thumbprint" -DeleteKey -Force -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath $work -Recurse -Force
}
