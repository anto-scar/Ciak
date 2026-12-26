<img src="src/Ciak.App/Assets/logo.svg" width="96" alt="Ciak logo">

# Ciak

A Windows app that generates short videos from a text description, entirely on your PC. No account and no online service: the only downloads are the video models, and only when you ask for them.

Ciak is a friendly window on top of [stable-diffusion.cpp](https://github.com/leejet/stable-diffusion.cpp), using its Vulkan build, so it works on AMD cards without Python or ROCm.

## Install

1. Download `Ciak-Setup-1.1.0.exe` from the [latest release](https://github.com/anto-scar/Ciak/releases/latest) and run it. It doesn't need administrator rights.
2. The setup is not digitally signed, so Windows SmartScreen may show a warning: choose **More info → Run anyway**.
3. Open Ciak, go to **Models** and press **Download the recommended set** (FastWan 2.2 5B, about 12.9 GB).
4. Go to **Generate**, describe your video and press **Generate**. English usually gives better results.

## Requirements

- Windows 10 (1809 or later) or Windows 11, 64-bit
- A graphics card with Vulkan drivers and about 8 GB of VRAM
- About 15 GB of free disk space for the app and the recommended models

It was developed and tested on one PC only: Radeon RX 9060 XT 8 GB, 32 GB of RAM, Windows 11. Other cards may work but have not been tried.

## What it does

- Four quality levels, from Draft (640×352) to High and Maximum (1280×704)
- Videos from 1 to 30 seconds: longer ones are made of parts joined together
- Queue, history with "Reuse everything", fixed or random seed, MP4 or WebM
- Your own `.gguf` and `.safetensors` models, for the video families the engine supports
- Automatic retries with lighter settings when video memory runs out

Times measured on the PC above with FastWan 2.2 5B: about 30 seconds for a 1-second Draft, about 7 minutes for a 5-second High video.

This version starts from text only: it can't load images or videos.

## Build from source

You need the .NET 10 SDK. The engine and FFmpeg are not in this repository:

1. Extract `sd-master-0a45f1e-bin-win-vulkan-x64.zip` from the [stable-diffusion.cpp releases](https://github.com/leejet/stable-diffusion.cpp/releases) into `engine\`.
2. Copy `ffmpeg.exe` and `ffprobe.exe` ([gyan.dev](https://www.gyan.dev/ffmpeg/builds/) full build) into `engine\`.

```powershell
dotnet test src\Ciak.Tests
dotnet publish src\Ciak.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

To build the setup, install [Inno Setup 6](https://jrsoftware.org/isinfo.php), copy the x64 Visual C++ runtime files (`msvcp140.dll`, `msvcp140_codecvt_ids.dll`, `vcruntime140.dll`, `vcruntime140_1.dll`, `vcomp140.dll`) into `setup\runtime\`, then:

```powershell
ISCC.exe setup\Ciak.iss
```

Code comments and working notes (`CLAUDE.md`, `MISURE.md`, `Ciak-PROMPT.md`) are in Italian. The app was written with Claude Code.

## Third-party software

The setup includes stable-diffusion.cpp (MIT), FFmpeg (GPL v3), the .NET runtime (MIT) and the Visual C++ runtime. See [setup/THIRD-PARTY.txt](setup/THIRD-PARTY.txt). Models have their own licenses.
