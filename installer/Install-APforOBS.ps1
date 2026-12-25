#Requires -Version 5.1
<#
.SYNOPSIS
    Installer automatico per APforOBS (include requisiti: VB-Audio Virtual Cable, .NET se da sorgente, scorciatoie e uninstaller in Windows).
#>

$ErrorActionPreference = "Stop"

# Auto-elevazione come Amministratore
$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "Richiesta permessi di Amministratore..." -ForegroundColor Yellow
    $argsList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    Start-Process powershell.exe -ArgumentList $argsList -Verb RunAs
    exit 0
}

$AppName = "APforOBS"
$AppVersion = "1.0.2"
$InstallDir = Join-Path $env:ProgramFiles $AppName
$ScriptDir = Split-Path -Parent $PSCommandPath
$RepoRoot = Split-Path -Parent $ScriptDir

Write-Host "=============================================" -ForegroundColor Magenta
Write-Host "   Installazione automatica di $AppName $AppVersion" -ForegroundColor White
Write-Host "=============================================" -ForegroundColor Magenta
Write-Host ""

# 1. Chiudi eventuali istanze in esecuzione
$running = Get-Process -Name $AppName -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "[1/5] Chiusura di $AppName in esecuzione..." -ForegroundColor Cyan
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 500
}

# 2. Trova o compila l'eseguibile self-contained (non richiede .NET Runtime sul PC)
Write-Host "[2/5] Preparazione eseguibile $AppName.exe..." -ForegroundColor Cyan
$ExeSource = $null
$candidatePaths = @(
    (Join-Path $ScriptDir "$AppName.exe"),
    (Join-Path $RepoRoot "publish\$AppName.exe"),
    (Join-Path $RepoRoot "bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\$AppName.exe")
)

foreach ($path in $candidatePaths) {
    if (Test-Path $path) {
        $ExeSource = $path
        break
    }
}

if (-not $ExeSource) {
    $csproj = Join-Path $RepoRoot "$AppName.csproj"
    if (-not (Test-Path $csproj)) {
        Write-Host "ERRORE: Impossibile trovare $AppName.exe o $AppName.csproj." -ForegroundColor Red
        Read-Host "Premi Invio per uscire"
        exit 1
    }

    # Verifica se dotnet SDK è installato; se manca, installalo automaticamente via winget
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        Write-Host "      .NET 8 SDK non trovato. Installazione automatica tramite winget..." -ForegroundColor Yellow
        if (Get-Command winget -ErrorAction SilentlyContinue) {
            winget install -e --id Microsoft.DotNet.SDK.8 --accept-package-agreements --accept-source-agreements --silent
            # Aggiorna PATH nella sessione corrente
            $env:Path = [System.Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [System.Environment]::GetEnvironmentVariable("Path", "User")
        } else {
            Write-Host "ERRORE: Né dotnet SDK né winget sono disponibili." -ForegroundColor Red
            Read-Host "Premi Invio per uscire"
            exit 1
        }
    }

    Write-Host "      Compilazione eseguibile autonomo (self-contained) in corso..." -ForegroundColor Gray
    $publishDir = Join-Path $RepoRoot "publish"
    & dotnet publish $csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $publishDir
    if ($LASTEXITCODE -ne 0) {
        Write-Host "ERRORE durante la compilazione di $AppName." -ForegroundColor Red
        Read-Host "Premi Invio per uscire"
        exit 1
    }
    $ExeSource = Join-Path $publishDir "$AppName.exe"
}

# 3. Installazione VB-Audio Virtual Cable (se non già presente)
Write-Host "[3/5] Controllo requisito: VB-Audio Virtual Cable..." -ForegroundColor Cyan
$vbCableInstalled = Get-PnpDevice -FriendlyName "*VB-Audio Virtual Cable*" -ErrorAction SilentlyContinue
if ($vbCableInstalled) {
    Write-Host "      VB-Audio Virtual Cable è già installato." -ForegroundColor Green
} else {
    Write-Host "      Installazione automatica di VB-Audio Virtual Cable in corso..." -ForegroundColor Yellow
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        winget install -e --id VB-Audio.Cable --accept-package-agreements --accept-source-agreements --silent
        if ($LASTEXITCODE -eq 0) {
            Write-Host "      VB-Audio Virtual Cable installato con successo!" -ForegroundColor Green
        } else {
            Write-Host "      Avviso: winget ha restituito codice $LASTEXITCODE. Puoi installare VB-Cable manualmente da https://vb-audio.com/Cable/" -ForegroundColor Yellow
        }
    } else {
        Write-Host "      Avviso: winget non trovato. Scarica VB-Cable da https://vb-audio.com/Cable/" -ForegroundColor Yellow
    }
}

# 4. Copia file in Program Files + Uninstaller
Write-Host "[4/5] Installazione file in $InstallDir..." -ForegroundColor Cyan
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Copy-Item -Path $ExeSource -Destination (Join-Path $InstallDir "$AppName.exe") -Force
Copy-Item -Path (Join-Path $ScriptDir "Uninstall-APforOBS.ps1") -Destination (Join-Path $InstallDir "Uninstall-APforOBS.ps1") -Force
Copy-Item -Path (Join-Path $ScriptDir "Uninstall.bat") -Destination (Join-Path $InstallDir "Uninstall.bat") -Force

# 5. Crea scorciatoie (Desktop e Menu Start) + voce in "App installate" di Windows
Write-Host "[5/5] Creazione scorciatoie e registrazione Uninstaller in Windows..." -ForegroundColor Cyan
$WshShell = New-Object -ComObject WScript.Shell
$TargetExe = Join-Path $InstallDir "$AppName.exe"
$UninstallScript = Join-Path $InstallDir "Uninstall-APforOBS.ps1"

# Scorciatoia Desktop
$DesktopShortcut = $WshShell.CreateShortcut((Join-Path ([Environment]::GetFolderPath("Desktop")) "$AppName.lnk"))
$DesktopShortcut.TargetPath = $TargetExe
$DesktopShortcut.WorkingDirectory = $InstallDir
$DesktopShortcut.Description = "Cattura audio Apple Music per OBS Studio"
$DesktopShortcut.Save()

# Scorciatoie Menu Start
$StartMenuDir = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\$AppName"
New-Item -ItemType Directory -Path $StartMenuDir -Force | Out-Null

$StartShortcut = $WshShell.CreateShortcut((Join-Path $StartMenuDir "$AppName.lnk"))
$StartShortcut.TargetPath = $TargetExe
$StartShortcut.WorkingDirectory = $InstallDir
$StartShortcut.Description = "Cattura audio Apple Music per OBS Studio"
$StartShortcut.Save()

$UninstallShortcut = $WshShell.CreateShortcut((Join-Path $StartMenuDir "Disinstalla $AppName.lnk"))
$UninstallShortcut.TargetPath = "powershell.exe"
$UninstallShortcut.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$UninstallScript`""
$UninstallShortcut.WorkingDirectory = $InstallDir
$UninstallShortcut.Description = "Disinstalla $AppName"
$UninstallShortcut.Save()

# Registrazione in Impostazioni -> App installate (Pannello di controllo)
$UninstallRegPath = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$AppName"
New-Item -Path $UninstallRegPath -Force | Out-Null
Set-ItemProperty -Path $UninstallRegPath -Name "DisplayName" -Value "$AppName - Apple Music Audio per OBS"
Set-ItemProperty -Path $UninstallRegPath -Name "DisplayVersion" -Value $AppVersion
Set-ItemProperty -Path $UninstallRegPath -Name "Publisher" -Value "90federtx"
Set-ItemProperty -Path $UninstallRegPath -Name "InstallLocation" -Value $InstallDir
Set-ItemProperty -Path $UninstallRegPath -Name "DisplayIcon" -Value $TargetExe
Set-ItemProperty -Path $UninstallRegPath -Name "UninstallString" -Value "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$UninstallScript`""
Set-ItemProperty -Path $UninstallRegPath -Name "NoModify" -Value 1 -Type DWord
Set-ItemProperty -Path $UninstallRegPath -Name "NoRepair" -Value 1 -Type DWord

Write-Host ""
Write-Host "=============================================" -ForegroundColor Green
Write-Host "   Installazione completata con successo!" -ForegroundColor Green
Write-Host "=============================================" -ForegroundColor Green
Write-Host "Puoi avviare $AppName dal Desktop o dal Menu Start." -ForegroundColor White
Write-Host "Per disinstallarlo: Impostazioni -> App installate -> $AppName" -ForegroundColor Gray
Write-Host ""
$launch = Read-Host "Vuoi avviare $AppName adesso? (S/N)"
if ($launch -match "^[sSyY]") {
    Start-Process $TargetExe
}
