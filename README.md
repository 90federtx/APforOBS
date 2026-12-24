# APforOBS

**APforOBS** è un tool leggero in C# (.NET 8) per Windows che cattura **esclusivamente l'audio di Apple Music** utilizzando l'API nativa **WASAPI Process Loopback** (Windows 10 2004+ / Windows 11) e lo reindirizza a un dispositivo audio a tua scelta per usarlo facilmente su **OBS Studio**.

## Perché usarlo?
Su Windows, Apple Music spesso non viene catturato correttamente da OBS Studio (nemmeno con Cattura schermo o Cattura audio applicazione). **APforOBS** isola l'albero dei processi di Apple Music (`AppleMusic.exe` / `AMPLibraryAgent.exe` / `iTunes.exe`) e inoltra solo quell'audio in tempo reale con bassissima latenza.

## Funzionalità
- **Cattura isolata**: prende solo l'audio di Apple Music tramite `AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK`.
- **Rilevamento automatico**: rileva automaticamente Apple Music e si riconnette se lo chiudi e lo riapri.
- **Scelta dispositivo di uscita**: seleziona qualsiasi dispositivo audio (rileva e preseleziona automaticamente cavi virtuali come **VB-Cable** o **VoiceMeeter**).
- **Controllo Volume (0% - 200%)** e **VU Meter** in tempo reale.
- **Minimizzazione nella System Tray**: resta discreto nell'area di notifica mentre streami.

## Come configurarlo con OBS Studio

### Metodo consigliato (con VB-Cable — zero audio doppio)
1. Installa [VB-Audio Virtual Cable](https://vb-audio.com/Cable/) (gratuito).
2. Apri **Apple Music** e avvia **APforOBS**.
3. In APforOBS seleziona **`[Virtuale] CABLE Input (VB-Audio Virtual Cable)`** come dispositivo di uscita e clicca **Avvia Cattura Audio**.
4. In **OBS Studio**, aggiungi una fonte **Cattura audio in ingresso** (Audio Input Capture) e seleziona **`CABLE Output (VB-Audio Virtual Cable)`**.

### Metodo alternativo (senza cavi virtuali)
1. In APforOBS seleziona un dispositivo di uscita secondario inutilizzato (es. l'audio HDMI di un monitor con volume a 0).
2. In **OBS Studio**, aggiungi **Cattura audio in uscita** su quel dispositivo oppure **Cattura audio applicazione** selezionando `APforOBS.exe`.

## Requisiti
- Windows 10 (build 19041 / versione 2004 o successiva) o Windows 11
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (o .NET 8 SDK per compilare da sorgente)

## Compilazione da sorgente
```powershell
dotnet build -c Release
```
Oppure per generare un singolo eseguibile pronto all'uso:
```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```
