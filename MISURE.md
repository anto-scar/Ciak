# Misure del motore

26/12/2026 · RX 9060 XT 8 GB, driver 26.10.44 · Ryzen 7 7700X, 32 GB · motore `master-1307-0a45f1e` Vulkan · FFmpeg 9.1

Modelli: FastWan 2.2 5B Q8_0, UMT5-XXL Q8_0, VAE Wan 2.2. Parametri: `lcm`, 3 passi, CFG 1, sigma `1.0, 0.757, 0.522, 0.0`, 24 fps, seme 1234, riquadri VAE 256×256 con sovrapposizione 0,25.

## Configurazione scelta

```text
--backend Vulkan0 --weight-residency-ttl 120 --conv-direct auto,vae=on --offload-to-cpu -v
```

| Video | Tempo totale | Testo | Modello | VAE | Picco VRAM scheda | Picco VRAM motore | Picco RAM motore |
|---|---|---|---|---|---|---|---|
| 640×352, 25 fotogrammi | 27,8 s | 1,2 s | 3,3 s | 23,1 s | 7.085 MB | 6.130 MB | 12.697 MB |
| 832×480, 121 fotogrammi | 176,3 s (2 min 56 s) | 4,1 s | 24,4 s | 146,6 s | 7.111 MB | 6.153 MB | 12.861 MB |
| 1280×704, 121 fotogrammi | 443,7 s (7 min 24 s) | 1,9 s | 110,7 s | 329,6 s | 7.420 MB | 6.470 MB | 13.347 MB |

Il picco della scheda comprende circa 1 GB usato da Windows. Una sola misura per video. Nel 640×352 e nel 1280×704 il server aveva già lavorato, nell'832×480 era appena avviato.

`ffprobe`: tutti H.264 High, yuv420p, 24 fps, dimensioni e numero di fotogrammi esatti. Tre fotogrammi per video guardati a occhio: immagine corretta, nessun fotogramma nero, soggetto stabile.

**1280×704 sta sotto i 10 minuti, quindi "Alta" è la qualità predefinita** (regola al punto 5 della specifica).

## Perché queste opzioni

| 832×480, 121 fotogrammi | Totale | VAE |
|---|---|---|
| `--conv-direct auto,vae=on` | 353,4 s | 320,3 s |
| lo stesso con `--offload-to-cpu` | 176,3 s | 146,6 s |

I due video sono identici (SSIM 1,000000).

- **`--offload-to-cpu`**: senza, i pesi spostati dalla VRAM finiscono nella memoria condivisa della scheda (2-3 GB) e il VAE rallenta di circa 2 volte. Con l'opzione la memoria condivisa resta sotto 50 MB.
- **`--conv-direct auto,vae=on`**: con `auto` il motore sceglie con un micro-test quasi in pareggio, e il risultato è cambiato da un avvio all'altro. "Direct" usa 1,4 GB di lavoro contro 3,4 GB di "im2col" (13 fotogrammi), con video identico.
- **Sovrapposizione 0,25** invece di 0,5: 6 riquadri invece di 8 a 640×352, VAE da 16,0 a 12,1 s. SSIM 0,985, nessuna giuntura visibile.
- **Scartata** la decodifica temporale a gruppi (`temporal_decode_frames` 2 o 4): con `--offload-to-cpu` è più lenta (21,4 e 26,0 s contro 18,8 s a riquadro).
