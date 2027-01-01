# VideoEnhancerLocal

Local Windows video enhancement and upscaling with C#, .NET 10, WPF, FFmpeg and optional Real-ESRGAN. Turkish interface; processing stays on your device.

## Download

[Download the Windows x64 executable](https://github.com/hakanberat/VideoEnhancerLocal/releases/latest). Portable, self-contained and unsigned; no separate .NET runtime installation or installer is needed. The release includes a checksum.

Install [FFmpeg](https://ffmpeg.org/download.html#build-windows) (including ffprobe and libx264) separately. For AI mode also download [Real-ESRGAN NCNN/Vulkan](https://github.com/xinntao/Real-ESRGAN/releases/tag/v0.2.5.0) with model files and a compatible GPU/driver. Select the local tool paths in **Ayarlar** (Settings).

## Features

- Standard denoising, Lanczos resizing, mild sharpening and MP4/H.264 output.
- Optional AI super-resolution for photos/video and animation.
- 2x enlargement, Full HD or 4K bounds, preserving aspect ratio.
- Ten-second preview, progress, cancellation and configurable quality.
- Retains the first audio stream as AAC, aligns audio to video start, and protects existing files from overwrite.

## Build and test

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows. Run `Start.cmd` from the extracted source, or `Publish.cmd` for the portable EXE at `artifacts/win-x64/VideoEnhancerLocal.exe`.

Run the smoke tests (FFmpeg required):

```powershell
dotnet run --project tests/VideoEnhancer.Smoke -- "C:\path\to\ffmpeg.exe"
```

Pass a Real-ESRGAN executable as a second argument to optionally check AI processing.

**Verified:** .NET 10 Release build, FFmpeg standard conversion, portrait and preview output, delayed-video audio synchronization, overwrite protection, cancellation and cleanup. The Windows UI and actual Vulkan GPU processing have not been independently tested on a physical Windows PC.
