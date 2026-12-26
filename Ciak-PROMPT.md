# Ciak: app Windows per generare video con modelli locali

Costruisci un'applicazione Windows, `Ciak.exe`, con cui carico modelli video open source dal mio disco, scelgo qualità e durata nelle impostazioni, scrivo una descrizione e ottengo un MP4. Tutto gira sul mio PC, senza servizi online e senza account. L'interfaccia è in italiano.

Non sono esperto di modelli video: l'app deve dirmi da sola quali file mancano, quali non vanno bene e perché.

"Ciak" è un nome provvisorio: tienilo in una sola costante, così lo cambio facilmente.

## 1. Il PC su cui deve girare

- Windows 11 Pro, Ryzen 7 7700X, 32 GB di RAM, SSD da 1 TB.
- Radeon RX 9060 XT con **8 GB di VRAM**. Niente CUDA.
- Il 7700X ha anche una GPU integrata, quindi il motore può vedere due schede. Scegli la Radeon dedicata in base al nome, mai in base all'indice.
- Cartella del progetto: `C:\Claude\Ciak`. Fuori da lì puoi usare solo `%LOCALAPPDATA%\Ciak` per impostazioni e log, e installare gli strumenti che ti approvo nella fase 0.

```text
C:\Claude\Ciak\
  Ciak-PROMPT.md
  CLAUDE.md        lo crei tu
  MISURE.md        lo crei tu nella fase 1
  src\             codice e test
  engine\          sd-server.exe, le sue DLL, ffmpeg.exe, ffprobe.exe
  models\          diffusion_models\  text_encoders\  vae\
  video\           video generati
  dist\Ciak.exe    risultato finale
```

## 2. Scelte già fatte

| Cosa | Scelta | Perché |
|---|---|---|
| Motore | [stable-diffusion.cpp](https://github.com/leejet/stable-diffusion.cpp), build Vulkan per Windows | Funziona su AMD, non richiede Python, supporta Wan, LTX, HunyuanVideo e MiniMax-H3 |
| Come usarlo | `sd-server.exe`, avviato in background dall'app e usato via HTTP su 127.0.0.1 | Fornisce avanzamento, anteprima e annullamento già pronti |
| App | C#, .NET 10, WPF, MVVM | Un solo SDK da installare e un solo exe da consegnare |
| MP4 | FFmpeg per Windows con libx264 | Il motore lo usa per creare gli MP4, l'app per unire e controllare i video |

Se una di queste scelte si rivela impraticabile, fermati e spiegami il problema prima di cambiarla.

**Versione del motore.** Parti dalla release `master-1307-0a45f1e` (24 dicembre 2026) o da una più recente. Il pacchetto giusto ha un nome che termina con `bin-win-vulkan-x64.zip`. Annota la versione e non aggiornarla da sola: sulle schede AMD con Vulkan alcune build passate hanno introdotto un rallentamento di circa 5 volte (progetto AmuseAI, issue 94, su RX 9060 XT) o errori di memoria nei video (stable-diffusion.cpp, issue 1976). Nelle impostazioni dell'app "Aggiorna motore" è un'azione manuale, che conserva la versione precedente e permette di tornare indietro. Dopo l'aggiornamento l'app rilegge le ricette e mi elenca i modelli che prima non c'erano.

**Documentazione.** Le opzioni cambiano tra una release e l'altra. Prima di scrivere codice leggi, al tag della release scaricata: `examples/server/api.md`, `examples/server/README.md`, `docs/models/wan.md`, `docs/guides/performance.md`, `docs/troubleshooting.md`. Se qualcosa in questo file non coincide, vale la documentazione del tag.

## 3. Come si parla con il motore

Avvio (l'app lo fa da codice, senza finestra della console):

```powershell
$env:SD_FFMPEG_PATH = "C:\Claude\Ciak\engine\ffmpeg.exe"
.\sd-server.exe --listen-ip 127.0.0.1 --listen-port <porta libera> --model-dir "C:\Claude\Ciak\models" --backend <scheda> --weight-residency-ttl 120 -v
```

`<scheda>` è il nome che `sd-server.exe --list-devices` stampa per la RX 9060 XT (una riga per scheda: nome, tabulazione, descrizione). `--weight-residency-ttl 120` libera RAM e VRAM dopo due minuti di inattività.

| Metodo | Percorso | A cosa serve |
|---|---|---|
| GET | `/sdcpp/v1/capabilities` | 200 vuol dire server pronto. `output_formats_by_mode.vid_gen` deve contenere `mp4` |
| GET | `/sdcpp/v1/recipes` | Ricette dei modelli. Quelle video hanno `defaults.video_frames` |
| GET | `/sdcpp/v1/model-files` | File trovati, con `id` e `category` |
| POST | `/sdcpp/v1/models/refresh` | Da chiamare dopo aver aggiunto o tolto file |
| POST | `/sdcpp/v1/vid_gen` | Avvia un video, risponde 202 con `id` |
| GET | `/sdcpp/v1/jobs/{id}` | Stato, avanzamento, anteprima e risultato |
| POST | `/sdcpp/v1/jobs/{id}/cancel` | Annulla |

Richiesta di esempio, con FastWan:

```json
{
  "model": {
    "recipe": "wan22-ti2v-5b",
    "models": {
      "diffusion_model": "diffusion_models/FastWan2.2-TI2V-5B-q8_0.gguf",
      "t5xxl": "text_encoders/umt5-xxl-encoder-Q8_0.gguf",
      "vae": "vae/wan2.2_vae.safetensors"
    }
  },
  "prompt": "A red fox walks through fresh snow in a pine forest, soft morning light, slow tracking shot",
  "negative_prompt": "",
  "width": 832,
  "height": 480,
  "video_frames": 121,
  "fps": 24,
  "seed": 1234,
  "sample_params": {
    "sample_method": "lcm",
    "sample_steps": 3,
    "custom_sigmas": [1.0, 0.757, 0.522, 0.0],
    "guidance": { "txt_cfg": 1.0 }
  },
  "vae_tiling_params": { "enabled": true, "tile_size_w": 256, "tile_size_h": 256 },
  "preview": "proj",
  "output_format": "mp4",
  "output_compression": 100
}
```

Per il modello base Wan 2.2 5B cambia solo `sample_params`:

```json
{
  "sample_method": "euler",
  "sample_steps": 30,
  "flow_shift": 5.0,
  "guidance": { "txt_cfg": 5.0 }
}
```

Dettagli che fanno perdere tempo se non si sanno:

- `model` accetta solo `recipe` e `models`. I valori sono gli `id` restituiti da `model-files`, non percorsi di Windows.
- Gli stati sono `queued`, `generating`, `completed`, `failed`, `cancelled`. `progress.completed` e `progress.total` riguardano il passaggio in corso, non tutto il lavoro: finito `sampling` mancano ancora `vae_decode` ed `encoding`, quindi non mostrare 100% in quel momento.
- Il video finito arriva in base64 in `result.b64_json`, insieme a `mime_type`, `fps` e `frame_count`. Resta disponibile per 600 secondi.
- L'MP4 del server è frammentato. Prima di salvarlo sistemalo con `ffmpeg -i in.mp4 -c copy -movflags +faststart out.mp4`, altrimenti alcuni programmi non riescono a scorrerlo.
- Il seme usato non è un campo a sé: è scritto dentro il testo di `result.generation_info`. È più semplice generarlo nell'app, inviarlo e salvarlo nella cronologia.
- Invia sempre `fps`: la ricetta `wan22-ti2v-5b` non lo dichiara, e il suo valore nativo è 24. Per le altre usa `fps` o `fixed_fps` della ricetta e, se mancano, 24.
- Larghezza e altezza devono essere multipli di `size_multiple` della ricetta (32 per Wan 2.2 5B).
- `preview: "proj"` dà un'anteprima PNG a ogni passo in `preview.b64_json`, senza modelli aggiuntivi.
- Usa `%LOCALAPPDATA%\Ciak` come cartella di lavoro del processo, perché il server può scriverci.
- Metti il server in un Job Object di Windows con chiusura automatica, così non resta attivo se l'app si chiude o va in crash.

## 4. Modelli

Un modello video non è un file solo: servono modello di diffusione, codificatore di testo e VAE compatibili tra loro. L'app ragiona per **set** e per ogni set dice "pronto" oppure "manca il VAE".

### Set consigliato per la mia scheda

| File | Cartella | Peso | Scarica da |
|---|---|---|---|
| `FastWan2.2-TI2V-5B-q8_0.gguf` | `diffusion_models` | 5,41 GB | https://huggingface.co/Green-Sky/FastWan2.2-TI2V-5B-FullAttn-GGUF/resolve/main/FastWan2.2-TI2V-5B-q8_0.gguf |
| `umt5-xxl-encoder-Q8_0.gguf` | `text_encoders` | 6,04 GB | https://huggingface.co/city96/umt5-xxl-encoder-gguf/resolve/main/umt5-xxl-encoder-Q8_0.gguf |
| `wan2.2_vae.safetensors` | `vae` | 1,41 GB | https://huggingface.co/Comfy-Org/Wan-2.2/resolve/main/split_files/vae/wan2.2_vae.safetensors |

Totale 12,86 GB. Facoltativo, solo per la qualità "Massima", altri 5,4 GB in `diffusion_models`: https://huggingface.co/QuantStack/Wan2.2-TI2V-5B-GGUF/resolve/main/Wan2.2-TI2V-5B-Q8_0.gguf

- **Perché FastWan.** È la versione distillata di Wan 2.2 5B: 3 passi senza CFG, cioè 3 calcoli del modello contro i 60 di 30 passi con CFG. Vuole esattamente i `sample_params` dell'esempio al punto 3. Con CFG 1 il testo "cosa evitare" non ha effetto: disattiva quel campo e spiegalo.
- **Codificatore di testo.** Usa la Q8_0. Con la Q5_K_M su un'altra scheda AMD in Vulkan è stato segnalato un errore di allocazione che con la Q8_0 non si presentava.
- **SHA-256 del VAE:** `e40321bd36b9709991dae2530eb4ac303dd168276980d3e9bc4b6e2b75fed156`. Per gli altri file leggilo dall'API di Hugging Face (`https://huggingface.co/api/models/<repo>/tree/main?recursive=true`, campo `lfs.oid`).

### Pagina "Modelli"

- **Aggiungi file:** selezione multipla e trascinamento di `.gguf` e `.safetensors`.
- **Importazione.** Il server legge solo i file dentro le sottocartelle di `--model-dir` e rifiuta i collegamenti simbolici che puntano fuori. Se il file è sullo stesso disco crea un hard link (`CreateHardLinkW`): è immediato e non occupa altro spazio. Se è su un altro disco chiedimi se copiarlo o spostarlo e mostra l'avanzamento.
- **Scarica il set consigliato:** controllo dello spazio libero, avanzamento, ripresa dopo un'interruzione, verifica dello SHA-256.
- **Rimuovi:** toglie il file dalla cartella dell'app dopo una conferma.
- **Aggiorna elenco:** rilegge file e ricette con `models/refresh`.

### Riconoscere i file

Leggi l'intestazione del file (JSON iniziale nei `.safetensors`, metadati e tensori nei `.gguf`) senza caricarlo in memoria. Il nome del file è solo un indizio in più.

| Cosa trovi | Che cos'è |
|---|---|
| GGUF con `general.architecture` di un modello linguistico (`llama`, `qwen3`, `gemma3`, `mistral` e simili) | Un modello di testo, per esempio preso da LM Studio. Non genera video: dimmelo chiaramente. Accettalo solo per una ricetta che ha uno slot `llm` |
| `patch_embedding.weight` con 48 canali in ingresso | Wan 2.2 5B, base o FastWan |
| `patch_embedding.weight` con 16 canali | Wan T2V, 2.1 oppure 2.2 A14B |
| `patch_embedding.weight` con 36 canali | Wan I2V: richiede un'immagine di partenza, quindi qui non si può usare |
| `decoder.conv1.weight` con 48 canali latenti | VAE Wan 2.2, solo per il modello 5B |
| `decoder.conv1.weight` con 16 canali latenti | VAE Wan 2.1, per tutti gli altri Wan |
| `shared.weight` (nei GGUF `token_embd.weight`) con 256384 voci | Codificatore UMT5-XXL, quello giusto per tutti i Wan |
| Lo stesso tensore con 32128 voci | T5-XXL normale: non va bene per i Wan |

Nei GGUF le dimensioni sono al massimo 4 e in ordine inverso, quindi in `patch_embedding.weight` canali e larghezza risultano moltiplicati: 147456 (48 × 3072) è il Wan 2.2 5B, 184320 (36 × 5120) è l'I2V A14B.

Se non riconosci un file non rifiutarlo e non concludere che sia un modello di testo: potrebbe essere una famiglia nuova. Chiedimi a quale ricetta e a quale slot appartiene, e mettilo in una delle cartelle `categories` che il server indica per quello slot.

FastWan e Wan 2.2 5B base hanno gli stessi tensori. Distinguili dal nome (`fastwan`, `turbo`, `distill`, `lightning`) e lasciami correggere con una casella "modello veloce": con i parametri sbagliati il video viene rovinato senza alcun messaggio di errore.

### Altri modelli, anche futuri

Prendi slot, valori predefiniti e vincoli dalle ricette del server, senza riscriverli nel codice. Rileggile a ogni avvio e dopo ogni aggiornamento del motore: un modello nuovo deve comparire nell'app senza ricompilarla. Un set è completo quando ci sono tutti gli slot `required` e almeno uno per ogni gruppo di `required_any`.

Dividi le ricette video (quelle con `defaults.video_frames`) in tre gruppi:

| Gruppo | Ricette | Nell'app |
|---|---|---|
| Partono dal testo | `wan22-ti2v-5b`, `wan22-t2v`, `wan21-t2v`, `wan21-vace`, `ltx25-dev`, `ltx23-distilled`, `ltx23-dev`, `hunyuan-video-15-t2v`, `minimax-h3-fl2va`, `hyperflow-h3-flash-fl2va`, `lingbot-video-dense`, `lingbot-video-moe` | Visibili |
| Richiedono un'immagine, un video o un audio | `wan22-i2v`, `wan22-s2v`, `wan21-i2v`, `wan21-flf2v`, `hunyuan-video-15-i2v`, `minimax-h3-ref2va`, `hyperflow-h3-flash-ref2va` | Nascoste |
| Tutte le altre, cioè quelle uscite dopo questo elenco | nessun elenco da mantenere | Visibili con l'etichetta "Nuovo, non ancora provato" |

I primi due elenchi stanno in un file di dati, non sparsi nel codice. Quello che cambio io (provato, nascosto) si salva con le impostazioni.

Per le ricette nuove:

- Mostra `name`, `description` e il link `model_url`, così so che cos'è e dove cercare i file.
- In `sample_params` invia solo ciò che cambio io, per esempio i passi della qualità "Massima". Ai campi omessi il server applica i valori della ricetta, che sono quelli giusti per quel modello.
- Dopo il primo video riuscito togli l'etichetta. Se fallisce perché serve un'immagine di partenza, spiegamelo e proponimi di nascondere quel modello.

I modelli grandi (LTX, MiniMax-H3, Wan A14B) con 8 GB di VRAM vengono spostati a pezzi tra RAM e scheda: possono funzionare, ma lentamente. Se i file di un set pesano più della RAM libera, avvisami prima di usarlo.

## 5. Impostazioni

Valgono per ogni nuovo video e restano salvate in `%LOCALAPPDATA%\Ciak\settings.json`.

| Impostazione | Valori | Predefinito | Dove finisce |
|---|---|---|---|
| Qualità | Bozza, Veloce, Alta, Massima | Veloce | modello, `width`, `height`, `sample_params` |
| Durata | da 1 a 30 secondi | 5 | `video_frames` |
| Formato | 16:9, 9:16, 1:1 | 16:9 | `width`, `height` |
| Fotogrammi al secondo | nativo del modello, 16, 24 | nativo | `fps` |
| Seme | casuale, fisso | casuale | `seed` |
| Cosa evitare | testo | vuoto | `negative_prompt` |
| Cartella dei video | percorso | `C:\Claude\Ciak\video` | salvataggio |
| Formato del file | MP4, WebM | MP4 | `output_format` |
| Cartelle dei modelli | una o più | `C:\Claude\Ciak\models` | `--model-dir` |
| Scheda video | elenco dal motore | RX 9060 XT | `--backend` |
| Memoria | automatica, risparmio | automatica | argomenti di avvio (punto 7) |
| Avanzate | passi, CFG, campionatore, scheduler, flow shift | dal profilo | `sample_params` |

### Qualità, per Wan 2.2 5B

| Qualità | Modello | 16:9 | 9:16 | 1:1 | Passi |
|---|---|---|---|---|---|
| Bozza | FastWan | 640×352 | 352×640 | 480×480 | 3 |
| Veloce | FastWan | 832×480 | 480×832 | 640×640 | 3 |
| Alta | FastWan | 1280×704 | 704×1280 | 960×960 | 3 |
| Massima | Wan 2.2 5B base | 1280×704 | 704×1280 | 960×960 | 30 |

FastWan è addestrato a 1280×704 con 121 fotogrammi e ad altre risoluzioni può perdere qualità. Se nella fase 1 "Alta" impiega meno di 10 minuti per 5 secondi di video, rendila predefinita. Se il modello base non c'è, "Massima" resta visibile e propone di scaricarlo.

Per gli altri modelli parti dai `defaults` della ricetta, che corrispondono alla qualità "Alta". "Bozza" e "Veloce" riducono la risoluzione, "Massima" aumenta i passi del 50%. Nei modelli distillati (CFG 1 o `custom_sigmas` nella ricetta) i passi non si toccano.

### Durata

Fotogrammi = secondi × fps, portati a un valore valido secondo `video_constraints` della ricetta: `frame_step` × n + `frame_offset`, arrotondando come indica `frame_rounding` ed entro `min_frames` e `max_frames`, se ci sono. Per i modelli di oggi l'arrotondamento è per eccesso. Usa questi valori come test:

| Durata a 24 fps | Wan (4n+1) | LTX (8n+1) | MiniMax-H3 (17n+5) |
|---|---|---|---|
| 2 s | 49 | 49 | 56 |
| 3 s | 73 | 73 | 73 |
| 5 s | 121 | 121 | 124 |

Wan 2.2 5B è pensato per clip fino a 121 fotogrammi. Per durate maggiori concatena gli spezzoni: il primo parte dal testo, ognuno dei successivi usa come `init_image` l'ultimo fotogramma del precedente con lo stesso prompt. Dal secondo spezzone in poi scarta il primo fotogramma, che è un doppione, e unisci tutto con FFmpeg: 10 secondi sono 2 spezzoni e 241 fotogrammi. Avvisami nell'interfaccia che dopo alcuni spezzoni colori e soggetto possono cambiare.

Per gli altri modelli considera 5 secondi la lunghezza massima di uno spezzone. Se la ricetta non ha `init_image` tra le `features` non si può concatenare, quindi limita la durata a 5 secondi.

## 6. Schermate

**Genera** (schermata iniziale)

- Riquadro per la descrizione, con il suggerimento che in inglese il risultato è di solito migliore.
- Riepilogo cliccabile delle impostazioni, per esempio "Veloce · 5 s · 16:9 · 24 fps", che apre la pagina giusta.
- Scelta del set, limitata a quelli pronti. Se non ce n'è nessuno, al suo posto un invito ad aggiungere o scaricare i modelli.
- Pulsante Genera, che durante il lavoro diventa Annulla.
- Avanzamento con nomi comprensibili: "Leggo la descrizione", "Genero, passo 2 di 3", "Creo i fotogrammi", "Salvo il video". Tempo trascorso sempre visibile. Tempo rimanente solo se esiste già una misura per la stessa combinazione di modello, risoluzione e durata.
- Anteprima che si aggiorna a ogni passo, poi il video finito in riproduzione continua dentro l'app, con "Apri cartella", "Stesso seme" e "Nuova variante".
- Coda: posso aggiungere altre descrizioni mentre un video è in lavorazione.
- VRAM usata e totale (contatori di Windows "GPU Adapter Memory" e "GPU Process Memory"). Se prima di generare altri programmi ne occupano più di 2 GB, avvisami e dimmi quali: di solito sarà LM Studio con un modello caricato.

**Modelli:** punto 4. **Impostazioni:** punto 5.

**Cronologia:** miniatura, descrizione, impostazioni, seme e tempo impiegato, con un pulsante per riutilizzare tutto.

Usa il tema Fluent di WPF, chiaro o scuro secondo Windows, leggibile anche con lo schermo al 150%. L'interfaccia non deve mai bloccarsi mentre il motore lavora.

## 7. Errori e recupero

| Sintomo | Primo rimedio | Secondo rimedio |
|---|---|---|
| Errore di memoria o server caduto in `conditioning` | riavvio con `--backend all=<scheda>,te=cpu` | fermati e mostra il log |
| Errore di memoria o server caduto in `sampling` | riavvio con `--offload-to-cpu --max-vram -1` (è anche il profilo "risparmio") | proponimi una risoluzione più bassa |
| Errore di memoria o server caduto in `vae_decode` | riquadri da 128 e `temporal_tiling: true` in `vae_tiling_params` | riavvio con `--backend all=<scheda>,vae=cpu` |
| Driver video che si riavvia ("device lost") | riavvio con `--segmented-compute on` | proponimi una risoluzione più bassa |
| Video tutto nero o tutto bianco | riavvio con `--linear-scale 0.0078125 --attn-scale 0.0078125` | gli stessi con `0.00390625` |

Fai un solo tentativo automatico per rimedio e scrivi nell'interfaccia che cosa stai provando. Ricorda la combinazione che ha funzionato per quel modello e quella risoluzione. Non abbassare mai la qualità senza chiedermelo.

Se l'annullamento non si completa entro 20 secondi, chiudi e riavvia il server. Ogni errore ha una spiegazione in italiano e un pulsante "Apri log".

## 8. Ordine di lavoro

Procedi da solo da una fase all'altra, tranne dove scrivo di fermarti. Alla fine di ogni fase fai un commit git locale.

**Fase 0. Ambiente.** Controlla SDK .NET, driver AMD e spazio libero (servono almeno 25 GB). Dammi un elenco unico di ciò che vuoi installare e scaricare, con i pesi, e aspetta il mio ok.

**Fase 1. Motore, senza app.** Scarica motore, FFmpeg e set consigliato. Avvia il server a mano e genera con FastWan, nell'ordine: 640×352 con 25 fotogrammi, 832×480 con 121, 1280×704 con 121. Per ogni video controlla con `ffprobe` codec, dimensioni, fps e numero di fotogrammi, poi estrai tre fotogrammi e guardali. Scrivi in `MISURE.md` versione del motore, opzioni usate, tempi e picco di VRAM. **Se a 832×480 non esce un video corretto, fermati:** l'interfaccia non serve finché il motore non funziona.

**Fase 2. Nucleo.** Libreria senza interfaccia: gestione del processo, client HTTP, riconoscimento dei file, set, calcolo dei fotogrammi, download, recupero dagli errori. Test automatici per tutto ciò che non richiede la scheda video, più `Ciak.exe --selftest` che genera un video breve da 640×352 e ne controlla il risultato.

**Fase 3. Interfaccia.** Le quattro schermate, collegate al nucleo. Avviala davvero e guarda le schermate prima di considerarla finita.

**Fase 4. Video lunghi, coda e cronologia.**

**Fase 5. Exe.** Un solo file, che funziona anche su un PC senza .NET:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o C:\Claude\Ciak\dist
```

## 9. Quando è finita

Verifica questi punti con `dist\Ciak.exe`, non con la versione di sviluppo, e dimmi l'esito di ognuno.

1. Con la cartella dei modelli vuota, l'app spiega che cosa manca e offre il download.
2. Se aggiungo un modello di testo, mi spiega perché non può generare video e non va in errore.
3. Con il set consigliato, una descrizione produce un MP4 H.264 con risoluzione, fps e durata scelti.
4. Cambio qualità, durata e formato, chiudo e riapro l'app: le scelte sono rimaste e il video successivo le rispetta.
5. Annullo a metà e genero subito un altro video senza riavviare l'app.
6. Chiudo l'app durante una generazione: nessun `sd-server.exe` resta attivo.
7. Una richiesta da 10 secondi dà un solo file da circa 10 secondi.
8. Lo stesso seme con le stesse impostazioni ridà un video uguale a vista d'occhio.
9. Un modello mai visto compare senza ricompilare. Per provarlo copia `examples/server/recipes/wan22-ti2v-5b.json` dal repository del motore in `models\recipes\`, cambia `id` e `name` e scrivi in `defaults` i valori di FastWan (`sampling_method` `lcm`, `steps` 3, `cfg_scale` 1, `custom_sigmas` `[1.0, 0.757, 0.522, 0.0]`, `fps` 24). Premi "Aggiorna elenco": deve apparire come "Nuovo, non ancora provato" e generare un video corretto con i file di FastWan già presenti. Alla fine togli la ricetta di prova. Parti dal file del repository, non dalla risposta di `/sdcpp/v1/recipes`, che contiene campi in più e verrebbe rifiutata.

## 10. Regole

- Consegnami i sorgenti e l'exe. Niente zip e niente `.bat`.
- Come prima cosa crea `CLAUDE.md` con comandi di compilazione e test, versione del motore, scelte fatte e problemi scoperti, e tienilo aggiornato: il lavoro continuerà in più sessioni.
- Se qualcosa non funziona sulla mia scheda, dimmelo mostrandomi il log. Non simulare risultati e non sostituire il motore con uno finto, tranne che nei test automatici.
- Non aggiungere funzioni che non sono scritte qui. In particolare niente caricamento di foto o video: questa versione parte solo dal testo e `init_image` serve solo per i fotogrammi creati dall'app stessa.
