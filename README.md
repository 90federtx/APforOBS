# APforOBS

**APforOBS** è un tool leggero in C# (.NET 8) per Windows che cattura **esclusivamente l'audio di Apple Music** utilizzando l'API nativa **WASAPI Process Loopback** (Windows 10 2004+ / Windows 11) e lo reindirizza a un dispositivo audio a tua scelta per usarlo facilmente su **OBS Studio**.

## Installazione automatica (consigliata)
Fai doppio clic su **`installer\Install.bat`** (oppure esegui `installer\Install-APforOBS.ps1`).

L'installer fa tutto in automatico:
1. Compila l'eseguibile **autonomo (self-contained)** così non serve avere .NET installato.
2. Installa automaticamente **VB-Audio Virtual Cable** (via `winget`, se non è già presente).
3. Installa `APforOBS.exe` in `C:\Program Files\APforOBS\`.
4. Crea le scorciatoie sul **Desktop** e nel **Menu Start**.
5. Registra l'app in **Impostazioni → App installate** di Windows con il relativo **Uninstaller**.

## Disinstallazione
Puoi disinstallare **APforOBS** in qualsiasi momento in uno di questi modi:
- Da **Impostazioni di Windows → App → App installate → APforOBS → Disinstalla**
- Dal **Menu Start → APforOBS → Disinstalla APforOBS**
- Facendo doppio clic su **`installer\Uninstall.bat`** (o `C:\Program Files\APforOBS\Uninstall.bat`)

L'uninstaller chiude l'app, rimuove file, scorciatoie e chiavi di registro, e ti chiede se vuoi disinstallare anche **VB-Audio Virtual Cable**.

## Come configurarlo con OBS Studio

### Metodo consigliato (con VB-Cable — zero audio doppio)
1. Apri **Apple Music** e avvia **APforOBS**.
2. In APforOBS seleziona **`[Virtuale] CABLE Input (VB-Audio Virtual Cable)`** (viene già preselezionato automaticamente) e clicca **Avvia Cattura Audio**.
3. In **OBS Studio**, aggiungi una fonte **Cattura audio in ingresso** (Audio Input Capture) e seleziona **`CABLE Output (VB-Audio Virtual Cable)`**.

### Metodo alternativo (senza cavi virtuali)
1. In APforOBS seleziona un dispositivo di uscita secondario inutilizzato (es. l'audio HDMI di un monitor con volume a 0).
2. In **OBS Studio**, aggiungi **Cattura audio in uscita** su quel dispositivo oppure **Cattura audio applicazione** selezionando `APforOBS.exe`.

## Funzionalità
- **Cattura isolata**: prende solo l'audio di Apple Music tramite `AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK`.
- **Rilevamento automatico**: rileva automaticamente Apple Music e si riconnette se lo chiudi e lo riapri.
- **Scelta dispositivo di uscita**: rileva e preseleziona automaticamente cavi virtuali come **VB-Cable** o **VoiceMeeter**.
- **Controllo Volume (0% - 200%)** e **VU Meter** in tempo reale.
- **Minimizzazione nella System Tray**: resta discreto nell'area di notifica mentre streami.

## Requisiti
- Windows 10 (build 19041 / versione 2004 o successiva) o Windows 11
