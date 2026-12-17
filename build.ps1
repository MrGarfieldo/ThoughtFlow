<#
.SYNOPSIS
  Tests, publishes and (optionally) signs ThoughtFlow.

.DESCRIPTION
  1. Runs the unit tests.
  2. Publishes a self-contained single-file ThoughtFlow.exe to .\publish-chats (chats there are untouched).
  3. Signs the exe when a code-signing certificate is supplied, so Windows SmartScreen
     stops warning once the certificate has built up reputation.

  Signing needs a code-signing certificate from a certificate authority (or Azure Trusted
  Signing) and signtool.exe from the Windows SDK. Without -CertificatePath the exe is left unsigned.

.EXAMPLE
  .\build.ps1
  .\build.ps1 -CertificatePath C:\certs\thoughtflow.pfx   # prompts for the certificate password
#>
[CmdletBinding()]
param(
    [string]$Output,
    [string]$CertificatePath,
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 leaves $PSScriptRoot empty in parameter defaults, so resolve paths here.
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Output) { $Output = Join-Path $root 'publish-chats' }
Set-Location $root

if (-not $SkipTests) {
    dotnet test .\tests\ThoughtFlow.Tests\ThoughtFlow.Tests.csproj
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed; nothing was published.' }
}

dotnet publish .\ThoughtFlow.csproj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $Output
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
$exe = Join-Path $Output 'ThoughtFlow.exe'

if ($CertificatePath) {
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $signtool) { throw 'signtool.exe not found. Install the Windows SDK (Signing Tools for Desktop Apps).' }
    $password = Read-Host 'Certificate password' -AsSecureString
    $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($password))
    & $signtool.FullName sign /f $CertificatePath /p $plain /fd SHA256 /tr $TimestampUrl /td SHA256 /d 'ThoughtFlow' $exe
    if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }
    Write-Host 'Signed.'
} else {
    Write-Host 'Unsigned build (pass -CertificatePath to sign).'
}
Write-Host "Built $exe"
