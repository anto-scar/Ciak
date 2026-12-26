# Ciak: note di lavoro

La specifica completa è in `Ciak-PROMPT.md`: rileggerla prima di cambiare fase. Qui solo stato, decisioni e scoperte.

## Stato

- Fase 0 (ambiente): chiusa il 26/12/2026, elenco dei download approvato dall'utente.
- Fase 1 (motore senza app): chiusa il 26/12/2026, misure in `MISURE.md`. 832x480 e 1280x704 corretti.
- Fase 2 (nucleo): in corso. Fasi 3-5: da fare.

## Comandi

Nessun codice ancora. Pubblicazione prevista (fase 5):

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
