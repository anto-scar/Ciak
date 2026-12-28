<img src="src/Ciak.App/Assets/logo.svg" width="96" alt="Ciak logo">

# Ciak

**Generate short videos from a text description, entirely on your Windows PC.**

No account, no Python and no online service. Ciak goes online only when you ask it to: to download models from Hugging Face or to update the engine from GitHub. Your descriptions and videos stay on your computer.

Ciak is a friendly window on top of [stable-diffusion.cpp](https://github.com/leejet/stable-diffusion.cpp). It uses the Vulkan build, so it works on AMD cards without ROCm.

[**Download the latest release**](https://github.com/anto-scar/Ciak/releases/latest)

![The Generate page](docs/screenshots/generate.png)

## Contents

[Features](#features) · [Requirements](#requirements-and-compatibility) · [Install](#install) · [First video](#your-first-video) · [Settings](#settings) · [Models](#models) · [Files and command line](#files-and-command-line) · [Build](#build-from-source) · [Troubleshooting](#troubleshooting) · [Known limits](#known-limits) · [Credits and license](#credits-and-license)

## Features

**Generating**
- Text to video, from 1 to 30 seconds. Videos longer than one part (about 5 seconds) are made of several parts, each continuing from the last frame of the one before, and joined automatically.
- Four quality levels, three aspect ratios, MP4 (H.264) or WebM.
- Live preview, current stage, elapsed time and an estimate of the time left, with a notice when a video needs more than 10 minutes.
- A queue: add more videos while one is being made. You can cancel the current one at any time.
- **New variation** repeats a video with a new seed; **Same seed** repeats the seed with the description and settings now on screen.

**Models**
- One-click download of a recommended set. Interrupted downloads resume, and every file is checked against its SHA-256 fingerprint.
- Import your own `.gguf` and `.safetensors` files, with the button or by dragging them onto the page. Many files are recognised from their contents; for the others, Ciak asks which model they belong to.
- Files on the same NTFS drive are linked instead of copied, so they take no extra space.

**Staying in control**
- History of the last 500 videos, with thumbnails. **Reuse everything** brings back the description, settings and seed.
- Video memory in use is always visible. Ciak warns you before starting if other programs are using too much of it, or if free RAM is low.
- When memory runs out, the driver restarts or the picture comes out blank, Ciak tries again with lighter settings and remembers what worked.
- Advanced sampling options, kept separately for each model.
- Manual engine updates, with a way back to the previous version.
- Light and dark mode, following Windows.

## Requirements and compatibility

| | |
|---|---|
| Windows | 10 (1809 or later) or 11, 64-bit |
| Graphics card | Vulkan drivers and about 8 GB of VRAM |
| RAM | 32 GB is what it was tested with. The engine used up to about 13 GB with the recommended set |
| Disk | About 15 GB for the app and the recommended set, plus 5.4 GB for the optional "Maximum" model |

**Tested on one PC only:** Radeon RX 9060 XT 8 GB, Ryzen 7 7700X, 32 GB of RAM, Windows 11. Other cards with Vulkan support, including NVIDIA and Intel, may work but have not been tried.

## Install

1. Download `Ciak-Setup-1.1.0.exe` from the [latest release](https://github.com/anto-scar/Ciak/releases/latest) and run it. It installs for your user only and doesn't need administrator rights.
2. The setup is not digitally signed, so Windows SmartScreen may show a warning: choose **More info → Run anyway**. The SHA-256 of the file is on the release page if you want to check it.
3. Open **Ciak** from the Start menu.

**To update,** close Ciak and run the new setup: models, settings and history are kept.

**To uninstall,** use Windows Settings → Apps. The uninstaller asks whether to also delete the settings, the history and the models in Ciak's own folder. It never deletes your videos.

## Your first video

1. Open **Models** and press **Download the recommended set**: FastWan 2.2 5B with its text encoder and VAE, about 12.9 GB.
2. Open **Generate** and describe the subject, setting, light and camera movement. English usually gives better results. For example: `A sailing boat on a calm lake at dawn, mist, slow pan`.
3. Click the small clapperboard to open **Settings**. For a quick test choose **Draft** and 1 second.
4. Press **Generate**. When the video is ready it plays in the window and is saved in your video folder.
5. Find it again in **History**, where you can open it or reuse its settings.

Total times measured on the PC above with FastWan 2.2 5B, one run each:

| Quality | Video | Time |
|---|---|---|
| Draft, 640×352 | 1 second | about 30 seconds |
| Fast, 832×480 | 5 seconds | about 3 minutes |
| High, 1280×704 | 5 seconds | about 7 and a half minutes |

## Settings

Settings are saved automatically and apply to every new video.

![The Settings page](docs/screenshots/settings.png)

| Setting | Choices | Default |
|---|---|---|
| Quality | Draft, Fast, High, Maximum | High |
| Duration | 1 to 30 seconds (up to 5 for models that can't join parts) | 5 seconds |
| Aspect ratio | 16:9 landscape, 9:16 portrait, 1:1 square | 16:9 |
| Frames per second | The model's native rate, 16 or 24. Some models have a fixed rate | Native |
| Seed | Random or fixed | Random |
| What to avoid | Free text. It has no effect with fast models, which work at CFG 1 | Empty |
| Video folder | Any folder | `Videos\Ciak` when installed |
| File format | MP4 (H.264) or WebM | MP4 |
| Model folders | One or more | `models` in Ciak's folder |
| Graphics card | Any card found by the engine | Chosen automatically |
| Memory | Automatic, or Saver (slower, leaves about 1 GB of VRAM free) | Automatic |
| Engine version | Update, or go back to the previous version | |

With Wan 2.2 5B, including FastWan, the sizes are:

| Quality | Landscape | Portrait | Square |
|---|---|---|---|
| Draft | 640×352 | 352×640 | 480×480 |
| Fast | 832×480 | 480×832 | 640×640 |
| High and Maximum | 1280×704 | 704×1280 | 960×960 |

**Maximum** has the same size as High but uses the slower Wan 2.2 5B base model, an optional 5.4 GB download. Other model families have their own sizes, shown on the page.

**Advanced** holds steps, CFG, sampler, scheduler and flow shift. Empty fields use the right values for the chosen model. With fast models such as FastWan, other values can ruin the video without giving any error: **Restore profile values** brings everything back.

## Models

![The Models page](docs/screenshots/models.png)

FastWan 2.2 5B is the recommended model and the one Ciak was built around. Ciak also lists the text-to-video families its engine supports:

- Wan 2.1 T2V, Wan 2.1 VACE, Wan 2.2 TI2V 5B, Wan 2.2 T2V A14B
- LTX 2.3 dev, LTX 2.3 Distilled 1.1, LTX 2.5 dev
- HunyuanVideo 1.5 T2V
- MiniMax H3 FL2VA, HyperFlow H3 Flash FL2VA
- LingBot Video Dense 1.3B, LingBot Video MoE 30B A3B

**Of these, only Wan 2.2 TI2V 5B, with the FastWan file, has been used to make complete videos during development.** MiniMax H3 was recognised and started, but the test runs were cancelled after a few steps. The rest are untested. Large models are moved in pieces between RAM and the graphics card, so they can be very slow on an 8 GB card.

To add your own files, press **Add files** on the **Models** page. A model usually needs three parts: the diffusion model, a text encoder and a VAE. Ciak shows **Ready** when it has them all, or tells you what is missing. LoRA files and models that only work from an image are not supported.

## Files and command line

| What | Where |
|---|---|
| App | `%LOCALAPPDATA%\Programs\Ciak` |
| Settings, history and logs | `%LOCALAPPDATA%\Ciak` (logs in the `log` folder) |
| Models | `models` in the app folder, unless you choose others |
| Videos | `Videos\Ciak`, unless you choose another folder |

There is one command-line option. `--selftest` makes a 1-second Draft video with your card, checks the result and exits with code 0 if everything passed. It needs the recommended set:

```powershell
Start-Process "$env:LOCALAPPDATA\Programs\Ciak\Ciak.exe" --selftest -Wait
Get-Content "$env:LOCALAPPDATA\Ciak\log\selftest.txt"
```

To force a theme while testing the interface, set the environment variable `CIAK_THEME` to `light` or `dark`.

## Build from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Run the commands from the root of the repository.

**Compile and test.** The automatic tests don't need a graphics card, the engine or any model:

```powershell
dotnet build src\Ciak.slnx
dotnet test src\Ciak.Tests
```

**Add the engine.** It is not in this repository, and the app needs it to run:

1. Extract `sd-master-0a45f1e-bin-win-vulkan-x64.zip` from the [`master-1307-0a45f1e` release](https://github.com/leejet/stable-diffusion.cpp/releases/tag/master-1307-0a45f1e) of stable-diffusion.cpp into `engine\`.
2. Copy `ffmpeg.exe` and `ffprobe.exe` from the [gyan.dev](https://www.gyan.dev/ffmpeg/builds/) full build into `engine\`.

**Create the single-file app** in `dist\`:

```powershell
dotnet publish src\Ciak.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

**Create the setup** in `setup\output\`. Install [Inno Setup 6](https://jrsoftware.org/isinfo.php), copy the x64 Visual C++ runtime files (`msvcp140.dll`, `msvcp140_codecvt_ids.dll`, `vcruntime140.dll`, `vcruntime140_1.dll`, `vcomp140.dll`) into `setup\runtime\`, then run its compiler with its full path if it is not in your PATH:

```powershell
ISCC.exe setup\Ciak.iss
```

| Folder | Contents |
|---|---|
| `src\Ciak.Core` | Engine process, downloads, model recognition, video generation. No interface |
| `src\Ciak.App` | WPF interface and `--selftest` |
| `src\Ciak.Tests` | Automatic tests (xUnit) |
| `setup` | Inno Setup script and third-party licenses |

Code comments and the engine measurements in [`MISURE.md`](MISURE.md) are in Italian.

## Troubleshooting

| Problem | What to try |
|---|---|
| SmartScreen blocks the setup | **More info → Run anyway**. The setup is not signed |
| "Engine not available" | Update the graphics drivers, then press **Try again**. **Open log** shows the engine's messages |
| "The graphics card memory is in use" | Close other programs that use the card, and unload any model open in LM Studio or similar apps |
| "Low free RAM" | Close other programs, or choose a smaller model |
| Generation is very slow | Lower the quality or the duration. The first estimate is often too high, because the first step includes loading the model |
| "Resolution too high" | Accept the lower quality Ciak proposes, or set **Memory** to Saver |
| Poor picture after changing **Advanced** | Press **Restore profile values** |
| A download stops | Start it again: it resumes from where it stopped |
| A model is not "Ready" | Read which part is missing. If a file was not recognised, press **Assign** next to it |
| Cancelling takes a while | With large models the engine finishes the current step first. After 20 seconds Ciak closes it |

If something else goes wrong, [open an issue](https://github.com/anto-scar/Ciak/issues) with the message you see and the last lines of the log. Read the log before posting it: it can contain folder names from your PC.

## Known limits

- It starts from text only: no images or videos as input, and no LoRA.
- In long videos, colours and subject may change after a few parts.
- The interface is in English only.
- **Not tested on real hardware yet:** other PCs and graphics cards, "Maximum" quality, engine updates from inside the app, dragging files onto the Models page, and the automatic retries after memory or driver errors. Engine updates and retries are covered by automatic tests only.
- A MiniMax H3 file of the Ref2VA kind can't be told apart from the supported FL2VA kind if it has been renamed.

## Credits and license

Ciak's own code is released under the [MIT License](LICENSE). It was written with Claude Code.

It relies on the work of others, each under its own license:

- [stable-diffusion.cpp](https://github.com/leejet/stable-diffusion.cpp) by leejet and contributors, with [ggml](https://github.com/ggml-org/ggml): the engine (MIT)
- [FFmpeg](https://ffmpeg.org), "full" build by [gyan.dev](https://www.gyan.dev/ffmpeg/builds/): a separate, unmodified program (GPL v3)
- [.NET and WPF](https://github.com/dotnet) (MIT) and the Microsoft Visual C++ runtime

The MIT License does not cover these components. Versions, sources and license texts are in [setup/THIRD-PARTY.txt](setup/THIRD-PARTY.txt) and [setup/licenses](setup/licenses).

Models are not included. Each has its own license, so read it before using or sharing what you make. The recommended files come from [Green-Sky](https://huggingface.co/Green-Sky/FastWan2.2-TI2V-5B-FullAttn-GGUF), [city96](https://huggingface.co/city96/umt5-xxl-encoder-gguf) and [Comfy-Org](https://huggingface.co/Comfy-Org/Wan-2.2) on Hugging Face; the optional "Maximum" model comes from [QuantStack](https://huggingface.co/QuantStack/Wan2.2-TI2V-5B-GGUF).
