#Requires -Version 5.1
<#
.SYNOPSIS
    Uninstaller automatico per APforOBS.
#>

$ErrorActionPreference = "SilentlyContinue"

# Auto-elevazione come Amministratore
$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "Richiesta permessi di Amministratore per la disinstallazione..." -ForegroundColor Yellow
    $argsList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    Start-Process powershell.exe -ArgumentList $argsList -Verb RunAs
    exit 0
}

$AppName = "APforOBS"
$InstallDir = Join-Path $env:ProgramFiles $AppName

Write-Host "=============================================" -ForegroundColor Red
Write-Host "   Disinstallazione di $AppName" -ForegroundColor White
Write-Host "=============================================" -ForegroundColor Red
Write-Host ""

$confirm = Read-Host "Sei sicuro di voler disinstallare $AppName? (S/N)"
if ($confirm -notmatch "^[sSyY]") {
    Write-Host "Disinstallazione annullata." -ForegroundColor Gray
    exit 0
}

# 1. Chiudi APforOBS se in esecuzione
Write-Host "[1/4] Chiusura di $AppName..." -ForegroundColor Cyan
Get-Process -Name $AppName -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

# 2. Rimuovi scorciatoie
Write-Host "[2/4] Rimozione scorciatoie (Desktop e Menu Start)..." -ForegroundColor Cyan
$DesktopLink = Join-Path ([Environment]::GetFolderPath("Desktop")) "$AppName.lnk"
if (Test-Path $DesktopLink) { Remove-Item $DesktopLink -Force }

$StartMenuDir = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\$AppName"
if (Test-Path $StartMenuDir) { Remove-Item $StartMenuDir -Recurse -Force }

# 3. Rimuovi voce dal Registro (App installate di Windows)
Write-Host "[3/4] Rimozione registrazione da Windows..." -ForegroundColor Cyan
$UninstallRegPath = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$AppName"
if (Test-Path $UninstallRegPath) { Remove-Item $UninstallRegPath -Recurse -Force }

# 4. Opzionale: rimozione VB-Audio Virtual Cable
$removeVb = Read-Host "Vuoi disinstallare anche VB-Audio Virtual Cable? (S/N)"
if ($removeVb -match "^[sSyY]") {
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        Write-Host "      Disinstallazione di VB-Audio Virtual Cable..." -ForegroundColor Yellow
        winget uninstall -e --id VB-Audio.Cable --silent
    } else {
        Write-Host "      winget non disponibile: rimuovi VB-Cable da Impostazioni -> App installate." -ForegroundColor Yellow
    }
}

# 5. Rimozione cartella di installazione (differita se lo script gira da dentro InstallDir)
Write-Host "[4/4] Rimozione file di $AppName..." -ForegroundColor Cyan
if (Test-Path $InstallDir) {
    Start-Process cmd.exe -ArgumentList "/c timeout /t 2 /nobreak >nul & rmdir /s /q `"$InstallDir`"" -WindowStyle Hidden
}

Write-Host ""
Write-Host "=============================================" -ForegroundColor Green
Write-Host "   $AppName disinstallato correttamente!" -ForegroundColor Green
Write-Host "=============================================" -ForegroundColor Green
Start-Sleep -Seconds 2
