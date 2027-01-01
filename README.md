# VideoEnhancerLocal

A Windows desktop application for local video enhancement and upscaling using FFmpeg and Real-ESRGAN. It is built with C#, .NET 10 and WPF. The desktop interface is in Turkish. Video processing runs locally; there is no cloud-processing service.

## Download for Windows

**[Download VideoEnhancerLocal.exe (Windows x64)](https://github.com/hakanberat/VideoEnhancerLocal/releases/download/v3.1.0/VideoEnhancerLocal.exe)**

This is a portable, self-contained single-file application, not an installer. The .NET runtime is included; the SDK is needed only to build from source. Download the executable from [Releases](https://github.com/hakanberat/VideoEnhancerLocal/releases), place it in a folder and open it. This executable is not Authenticode-signed; review the release checksum and use your organization's download policy.

FFmpeg is required for processing. Real-ESRGAN and its model files are required only for AI mode. Download them separately using the links below, then select their paths under **Ayarlar** (Settings).

## Features

- Standard mode: FFmpeg-based denoising, Lanczos resizing, mild sharpening and H.264/MP4 output.
- AI mode: Real-ESRGAN (NCNN/Vulkan) super-resolution, with photographic and animation model choices.
- 2x enlargement, Full HD and 4K output bounds, while preserving aspect ratio.
- Optional first-ten-second preview, progress reporting, cancellation and configurable quality.
- Batched frame processing and temporary-file cleanup; input files are never intentionally overwritten.
- Retains the first audio stream, when present, as AAC.

## Requirements

- Windows x64, with a compatible [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build from source.
- [FFmpeg Windows builds](https://ffmpeg.org/download.html#build-windows) including `ffmpeg.exe` and `ffprobe.exe`, and the libx264 encoder.
- Optional for AI mode: [Real-ESRGAN NCNN/Vulkan Windows release](https://github.com/xinntao/Real-ESRGAN/releases/tag/v0.2.5.0), matching model files and Vulkan-capable GPU/driver.

Third-party executables and models are not bundled. Follow the upstream projects' terms and licenses.

## Run from source

Clone or download this repository, open the project folder in Windows, and double-click `Start.cmd`. Alternatively:

```powershell
dotnet run --project src/VideoEnhancer.App/VideoEnhancer.App.csproj -c Release
```

Open **Ayarlar** (Settings), select your local FFmpeg executable and, for AI mode, the Real-ESRGAN executable and model directory. Select an input video, choose a new output file and an output size, and start processing. A preview is recommended before processing long videos.

Optional auto-detection layout:

```
tools/
  ffmpeg/bin/ffmpeg.exe
  ffmpeg/bin/ffprobe.exe
  realesrgan/realesrgan-ncnn-vulkan.exe
  realesrgan/models/...
```

## Publish for Windows

Double-click `Publish.cmd` to build a self-contained win-x64 executable. The output is `artifacts/win-x64/VideoEnhancerLocal.exe`. The external video tools and model files remain separate.

## Project structure

- `src/VideoEnhancer.App`: WPF UI, local settings, process progress and cancellation.
- `src/VideoEnhancer.Core`: video inspection, frame batching, external process execution and output validation.
- `tests/VideoEnhancer.Smoke`: executable smoke checks for PNG stream parsing, standard video processing, output size/audio/duration, overwrite protection and cancellation; optional AI check.

Run smoke checks with a local FFmpeg executable:

```powershell
dotnet run --project tests/VideoEnhancer.Smoke -- "C:\path\to\ffmpeg.exe"
```

To also test AI mode, provide the Real-ESRGAN executable as a second argument. Actual output quality and GPU compatibility depend on the input media, model, tools and device.

## Verification status

- .NET 10.0.405 Release build of the solution (including WPF Windows target): 0 warnings, 0 errors.
- Standard FFmpeg smoke checks passed on Linux: stream boundaries, truncated PNG rejection, 160x90 to 320x180 conversion with audio and duration retained, overwrite guard and cancellation.
- The WPF interface and Real-ESRGAN/Vulkan processing have not been independently run or verified on a physical Windows PC or GPU.
