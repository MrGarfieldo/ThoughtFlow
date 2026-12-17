<#
.SYNOPSIS
  Removes ThoughtFlow for the current user.

.DESCRIPTION
  Removes the app, its shortcuts and its Settings > Apps entry. Your chats and settings
  are KEPT unless you pass -RemoveData (chats beside the app, plus %LOCALAPPDATA%\ThoughtFlow).
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\ThoughtFlow'),
    [switch]$RemoveData
)
$ErrorActionPreference = 'Stop'

if (Get-Process ThoughtFlow -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $InstallDir 'ThoughtFlow.exe') }) {
    throw 'ThoughtFlow is still running. Close it, then uninstall again.'
}

foreach ($link in @(
    (Join-Path ([Environment]::GetFolderPath('Programs')) 'ThoughtFlow.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Desktop')) 'ThoughtFlow.lnk'))) {
    if (Test-Path $link) { Remove-Item $link -Force }
}
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ThoughtFlow' -Recurse -Force -ErrorAction SilentlyContinue

foreach ($file in 'ThoughtFlow.exe', 'Uninstall-ThoughtFlow.ps1') {
    $path = Join-Path $InstallDir $file
    if (Test-Path $path) { Remove-Item $path -Force }
}

if ($RemoveData) {
    Remove-Item (Join-Path $InstallDir 'Chats') -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $env:LOCALAPPDATA 'ThoughtFlow') -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'ThoughtFlow and its data were removed.'
} else {
    Write-Host "ThoughtFlow was removed. Your chats are still in $(Join-Path $InstallDir 'Chats')."
}
if ((Test-Path $InstallDir) -and -not (Get-ChildItem $InstallDir -Force)) { Remove-Item $InstallDir -Force }
