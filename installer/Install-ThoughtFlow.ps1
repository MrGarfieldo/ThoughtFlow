<#
.SYNOPSIS
  Installs ThoughtFlow for the current user (no admin rights needed).

.DESCRIPTION
  Copies ThoughtFlow.exe to %LOCALAPPDATA%\Programs\ThoughtFlow, adds a Start menu shortcut
  (and optionally a desktop one), and registers it under Settings > Apps so it can be
  uninstalled normally. Existing chats are never overwritten: if the install folder has
  no chats yet and the source folder has some, they are copied (not moved).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\installer\Install-ThoughtFlow.ps1
  powershell -ExecutionPolicy Bypass -File .\installer\Install-ThoughtFlow.ps1 -DesktopShortcut
#>
[CmdletBinding()]
param(
    [string]$SourceExe,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\ThoughtFlow'),
    [switch]$DesktopShortcut
)
$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 leaves $PSScriptRoot empty in parameter defaults, so resolve paths here.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $SourceExe) { $SourceExe = Join-Path $here '..\publish-chats\ThoughtFlow.exe' }

$SourceExe = (Resolve-Path $SourceExe).Path
if (Get-Process ThoughtFlow -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $InstallDir 'ThoughtFlow.exe') }) {
    throw 'ThoughtFlow is running from the install folder. Close it, then run the installer again.'
}

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item $SourceExe (Join-Path $InstallDir 'ThoughtFlow.exe') -Force
Copy-Item (Join-Path $here 'Uninstall-ThoughtFlow.ps1') (Join-Path $InstallDir 'Uninstall-ThoughtFlow.ps1') -Force

# Bring existing chats along the first time (copy only; the originals stay where they are).
$sourceChats = Join-Path (Split-Path $SourceExe) 'Chats\conversations.json'
$targetChats = Join-Path $InstallDir 'Chats\conversations.json'
if ((Test-Path $sourceChats) -and -not (Test-Path $targetChats)) {
    New-Item -ItemType Directory -Force -Path (Split-Path $targetChats) | Out-Null
    Copy-Item $sourceChats $targetChats
    Write-Host "Copied your existing chats to $targetChats"
}

$exe = Join-Path $InstallDir 'ThoughtFlow.exe'
$shell = New-Object -ComObject WScript.Shell
function New-Shortcut([string]$Path) {
    $link = $shell.CreateShortcut($Path)
    $link.TargetPath = $exe
    $link.WorkingDirectory = $InstallDir
    $link.IconLocation = "$exe,0"
    $link.Description = 'ThoughtFlow - a calm local thinking companion'
    $link.Save()
}
New-Shortcut (Join-Path ([Environment]::GetFolderPath('Programs')) 'ThoughtFlow.lnk')
if ($DesktopShortcut) { New-Shortcut (Join-Path ([Environment]::GetFolderPath('Desktop')) 'ThoughtFlow.lnk') }

# Per-user entry in Settings > Apps > Installed apps.
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ThoughtFlow'
New-Item -Path $key -Force | Out-Null
$version = (Get-Item $exe).VersionInfo.ProductVersion
$uninstall = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $InstallDir 'Uninstall-ThoughtFlow.ps1')`""
$values = @{
    DisplayName = 'ThoughtFlow'; DisplayVersion = "$version"; Publisher = 'ThoughtFlow'
    DisplayIcon = "$exe,0"; InstallLocation = $InstallDir; UninstallString = $uninstall
    NoModify = 1; NoRepair = 1
}
foreach ($name in $values.Keys) {
    $type = if ($values[$name] -is [int]) { 'DWord' } else { 'String' }
    New-ItemProperty -Path $key -Name $name -Value $values[$name] -PropertyType $type -Force | Out-Null
}
$size = [int]((Get-ChildItem $InstallDir -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
New-ItemProperty -Path $key -Name EstimatedSize -Value $size -PropertyType DWord -Force | Out-Null

Write-Host "ThoughtFlow $version installed to $InstallDir"
Write-Host 'Open it from the Start menu. Chats are kept in the Chats folder next to the app.'
