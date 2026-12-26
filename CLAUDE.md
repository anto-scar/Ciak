# Ciak: note di lavoro

La specifica completa è in `Ciak-PROMPT.md`: rileggerla prima di cambiare fase. Qui solo stato, decisioni e scoperte.

## Stato

- Fase 0 (ambiente): chiusa il 26/12/2026, elenco dei download approvato dall'utente.
- Fase 1 (motore senza app): chiusa il 26/12/2026, misure in `MISURE.md`. 832x480 e 1280x704 corretti.
- Fase 2 (nucleo): chiusa il 26/12/2026. Test e selftest riusciti.
- Fase 3 (interfaccia): chiusa il 26/12/2026, schermate guardate con l'app aperta.
- Fase 4 (video lunghi, coda, cronologia): chiusa il 26/12/2026. Fase 5 (exe unico): chiusa il 26/12/2026, nove verifiche del punto 9 riuscite con `dist\Ciak.exe`.

## Comandi

Compilazione, test automatici (senza scheda video) e selftest (circa 35 s, usa la scheda):

```powershell
dotnet build C:\Claude\Ciak\src\Ciak.slnx
```

```powershell
dotnet test C:\Claude\Ciak\src\Ciak.Tests
```

```powershell
Start-Process C:\Claude\Ciak\src\Ciak.App\bin\Debug\net10.0-windows\Ciak.exe --selftest -Wait
```

Esito del selftest in `%LOCALAPPDATA%\Ciak\log\selftest.txt`. Pubblicazione (fase 5):

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o C:\Claude\Ciak\dist
```

## Motore

- stable-diffusion.cpp `master-1307-0a45f1e` (24/12/2026), pacchetto `sd-master-0a45f1e-bin-win-vulkan-x64.zip`, 32.977.078 byte
- SHA-256 dello zip: `c5243240d92027d2b59e835e8e863d83bfad5494b2ba551707189767ef56b8f8`
- Non aggiornarlo da soli: è un'azione manuale dell'utente.

## File dei modelli (peso e SHA-256 letti da Hugging Face il 26/12/2026)

| File | Byte | SHA-256 |
|---|---|---|
| `FastWan2.2-TI2V-5B-q8_0.gguf` | 5412844128 | `b62f50ff87c4dfa2910c6883d45015e05b709366581698b302e259e7f25c9208` |
| `umt5-xxl-encoder-Q8_0.gguf` | 6043068256 | `2521d4de0bf9e1cc6549866463ceae85e4ec3239bc6063f7488810be39033bbc` |
| `wan2.2_vae.safetensors` | 1409400960 | `e40321bd36b9709991dae2530eb4ac303dd168276980d3e9bc4b6e2b75fed156` |
| `Wan2.2-TI2V-5B-Q8_0.gguf` (facoltativo) | 5400179040 | `57bece983817ab2f957546683bb670f13be7d99022d45674840cd999a050ea8f` |

## PC, verificato

- RX 9060 XT 7,95 GB, driver Adrenalin 26.10.44. GPU integrata "AMD Radeon(TM) Graphics", driver 25.10.30.02.
- SDK .NET 10.0.401 già installato. FFmpeg 9.1 full (gyan.dev, winget) già installato, con libx264 e libvpx-vp9.
- 268 GB liberi su C: (NTFS). E: è exFAT: niente hard link da lì, solo copia o spostamento.

## Scoperte

- `vulkaninfo` elenca la RX 9060 XT **due volte** (due driver Vulkan registrati, API 1.4.349 e 1.4.315) più la GPU integrata. `sd-server.exe --list-devices` invece la elenca una volta sola: `Vulkan0` è la RX 9060 XT, `Vulkan1` l'integrata. Le righe utili sono quelle con la tabulazione; prima stampa anche righe di log.
- A riposo Windows occupa già circa 1 GB di VRAM (soprattutto `dwm`).
- `--list-devices` e `SD_FFMPEG_PATH` non compaiono nei cinque documenti citati dal prompt, ma esistono nel sorgente del tag (`examples/common/common.cpp`, `src/dgl/ops/ffmpeg_process.cpp`).
- Tutte le 19 ricette video elencate nel prompt esistono al tag. `wan22-ti2v-5b` non dichiara `fps`, come previsto, e di suo vale 33 fotogrammi e 20 passi.
- Il server ha `--completed-ttl-seconds` per la durata dei risultati finiti.
- Se la memoria non basta, il motore riprova già da solo la decodifica VAE con riquadri più piccoli (`docs/guides/performance.md`).
- **Argomenti di avvio scelti** (motivi in `MISURE.md`): `--conv-direct auto,vae=on --offload-to-cpu` anche nel profilo "automatica". Il profilo "risparmio" aggiunge `--max-vram -1`.
- Riquadri VAE: 256×256 con `target_overlap` 0,25.
- "Alta" (1280×704) impiega 7 min 24 s: è la qualità predefinita.
- `progress.stage` assume anche i valori `loading` e `tiling`, non elencati in `api.md`. Il VAE si vede come `tiling` con riquadri fatti/totali, non come `vae_decode`: accettare entrambi.
- Il pacchetto del motore contiene `start-server.bat` e `.sh`: tolti da `engine\`.

## Codice (`src\`)

- `Ciak.Core`: nucleo senza interfaccia. `AppInfo.Name` è l'unico posto con il nome dell'app.
  - `Data\gruppi-ricette.json`: i due elenchi di ricette. `Data\download.json`: file da scaricare con SHA-256.
  - `EngineServer` (processo, Job Object, log), `EngineClient` (HTTP), `VideoGenerator` (un video dall'inizio alla fine, rimedi compresi), `Recovery` (tabella degli errori), `ModelInspector` e `ModelLibrary` (file e set), `Frames` e `Profiles`.
- `Ciak.App`: WPF e `--selftest`. `Ciak.Tests`: xunit, con le risposte vere del server in `Dati\`.
- I GGUF di FastWan non hanno metadati: si riconoscono solo dai tensori.
- Gli spezzoni lunghi hanno durata simile tra loro (6 s = 73 + 73 fotogrammi), per non lasciarne uno finale troppo corto. Il seme aumenta di 1 a ogni spezzone.
- `tasklist` può mostrare `sd-server.exe` ancora per un attimo dopo la chiusura: Windows sta liberando la VRAM.
- **WPF su questo PC**: le finestre disegnate dalla scheda restano bianche, anche una app minima con un pulsante (tier 2, causa non accertata). Per questo `App` impone il rendering software.
- **Interfaccia in inglese** dal 26/12/2026, su richiesta dell'utente (il prompt diceva italiano): testi, errori, log dell'app e selftest. Commenti e note restano in italiano. `LinguaTest` fallisce se nei testi torna una frase italiana.
- I nomi degli enum salvati su disco (`Bozza`, `Orizzontale`, `Risparmio`...) e i file interni (`cronologia.json`, `lavoro`, `motore-*.log`) restano in italiano per non perdere impostazioni e cronologia. Il nome mostrato della qualità è `Quality.Label()`.
- La cultura (`en-GB`) va impostata nel costruttore di `App`: dentro `OnStartup`, che è `async`, si perde.
- La somma di "GPU Process Memory" supera l'uso reale della scheda (superfici condivise contate più volte): `GpuUsage.OthersThan` la limita al totale.
- I comandi WPF non si riabilitano da soli dopo un lavoro in background: serve `CommandManager.InvalidateRequerySuggested()`.
- `progress.pass` vale 0 finché il campionamento non è iniziato: `StageTracker` lo usa per riconoscere il passo 1 (coperto subito da `loading`) e per distinguere i riquadri che leggono il fotogramma di partenza da quelli del video.
- Prova dall'interfaccia: 10 s in Bozza = 121 + 121 fotogrammi uniti in 241, 10,04 s, fatto in 4 min 22 s, giunzione continua. Annullamento durante la generazione: 0,8 s, senza riavviare il motore.
- Un `ComboBox` azzera `SelectedItem` quando l'elenco viene ricostruito: `SelectedSet` ignora il null finché ci sono set pronti.
- Il motore acceso tiene i pesi in RAM (12,7 GB con FastWan): l'avviso "Poca RAM" li conta come disponibili (`FreeRamWith`).
- Le cartelle in `%LOCALAPPDATA%` create dalle prove lanciate da Claude sono una copia privata dell'app Claude: aprendo `dist\Ciak.exe` da Esplora file si parte con impostazioni e cronologia vuote.
- `MediaElement` non riproduce i WebM (il motore li crea in VP8): l'app riproduce una copia MP4 in `%LOCALAPPDATA%\Ciak\lavoro`, svuotata a ogni avvio.

## Versione 1.0.1 (26/12/2026)

- **Valori avanzati per modello**: `Settings.AdvancedByModel`, chiave `ModelSet.OptionsKey` (ricetta e file di diffusione, quindi FastWan e il modello base sono separati). Leggerli con `AdvancedFor` e scriverli con `SetAdvanced`. `Settings.Advanced` serve solo a leggere i file della 1.0.0: `MigrateAdvanced` lo assegna all'ultimo modello usato e poi lo svuota.
- **MiniMax H3** riconosciuto dall'intestazione (`ModelInspector.ClassifyH3`). FL2VA e Ref2VA hanno intestazioni identiche: li distingue solo il nome del file, quindi un Ref2VA rinominato passa per FL2VA e il testo mostrato lo dice.
- P-H3 per immagini ha `adaln_t_table` 4097×16 invece di 1025×8, e il suo VAE ha l'uscita da 768 invece di 3072.
- **Stima** (`TimeEstimator`): dal primo passo completato. Il primo comprende il caricamento, quindi la stima iniziale è alta (6 min 44 s, poi 3 min 31 s al passo dopo). Oltre 10 minuti compare un avviso, che sparisce se la stima scende.
- MiniMax H3 sulla scheda, Bozza: 1 s di video circa 10 s a passo, 5 s circa 40 s a passo. Annullarlo richiede 10-20 s, perché il motore finisce prima il passo in corso.

## Aspetto (1.1.0, 26/12/2026)

- Logo: un ciak aperto visto di lato che forma una "C". `Assets\logo.svg` e `Ciak.ico` (a 16 e 20 px ha un disegno semplificato); gli stessi tracciati sono in `App.xaml` (`LogoShape`, `LogoPlay`): se cambia uno vanno cambiati tutti.
- `Theme.cs` mette i colori di Ciak sopra il tema Fluent, che resta chiaro o scuro secondo Windows. Fluent copia l'accento di Windows in decine di colori: vengono cercati per valore e sostituiti. Con il contrasto elevato restano i colori di sistema.
- Per guardare l'altro tema senza toccare Windows: variabile d'ambiente `CIAK_THEME` = `light` o `dark`.
- Stili comuni in `App.xaml`: `Card`, `Row` (riga delle impostazioni), `Tile` (scelte affiancate), `WithIcon` (icona in `Tag`, testo in `Content`). Un `ControlTemplate` scritto a mano parte con il testo nero: va impostato `Foreground`.
- L'ordine del menu è in `MainViewModel.Pages`; il numero di pagina non è la posizione.

## Setup e GitHub

- Repository pubblico: https://github.com/anto-scar/Ciak. I commit usano l'indirizzo noreply di GitHub (`git config` locale): non rimettere la Gmail.
- `setup\Ciak.iss` (Inno Setup 6.7.3): installa per utente, senza amministratore, in `%LOCALAPPDATA%\Programs\Ciak`. Prima serve `dotnet publish`. Compilarlo da PowerShell: Git Bash altera l'opzione `/Q`. Circa 2 min 30 s, 124 MB.
- `setup\runtime\` (fuori da git): librerie Visual C++ 14.44 per i PC che non le hanno, prese dai Build Tools di Visual Studio 2022. Installate in `runtime\`, che `AppInfo.AddRuntimeToPath` mette in fondo al PATH.
- Installata (c'è `unins000.exe` accanto all'exe), l'app salva i video in `Video\Ciak`. Le impostazioni in `%LOCALAPPDATA%\Ciak` sono le stesse di `dist\Ciak.exe`.
- Per una versione nuova cambiare il numero in `Directory.Build.props`, `setup\Ciak.iss` e `README.md`.

## Non provato davvero

- Aggiornamento del motore da GitHub: solo test automatici con pacchetti finti (la versione non va cambiata senza l'utente).
- Trascinamento dei file nella pagina Modelli: usa la stessa importazione di "Aggiungi file", provata con un file vero.
- Qualità "Massima" (modello base non scaricato), modelli diversi da Wan 2.2 5B, rimedi del punto 7 sulla scheda (solo test automatici).
- `Ciak.exe` e il setup su un altro PC, senza .NET né librerie Visual C++.
