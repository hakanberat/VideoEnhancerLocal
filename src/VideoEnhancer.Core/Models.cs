using System.Globalization;
using System.Text.Json;

namespace VideoEnhancer.Core;

public enum OutputSize { Double, Quadruple, FullHd, UltraHd }
public enum ProcessingMode { Ai, Standard }
public sealed record ToolPaths(string Ffmpeg, string Ffprobe, string RealEsrgan, string Models)
{
    public static ToolPaths FromExecutables(string ffmpeg, string ai, string? models = null)
    {
        var probe = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ffmpeg))!,
            OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
        models = !string.IsNullOrWhiteSpace(models) ? models : string.IsNullOrWhiteSpace(ai)
            ? "" : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ai))!, "models");
        return new(ffmpeg, probe, ai, models);
    }
    public void Validate(ProcessingMode mode, string model)
    {
        if (!File.Exists(Ffmpeg)) throw new FileNotFoundException("ffmpeg.exe bulunamadı.", Ffmpeg);
        if (!File.Exists(Ffprobe)) throw new FileNotFoundException("ffprobe.exe FFmpeg ile aynı bin klasöründe olmalı.", Ffprobe);
        if (mode != ProcessingMode.Ai) return;
        if (!File.Exists(RealEsrgan)) throw new FileNotFoundException("Real-ESRGAN çalıştırılabilir dosyası bulunamadı.", RealEsrgan);
        if (!File.Exists(Path.Combine(Models, model + ".param")) || !File.Exists(Path.Combine(Models, model + ".bin")))
            throw new InvalidOperationException($"Model klasöründe {model}.param ve {model}.bin bulunmalı.");
    }
}
public sealed record JobOptions(string Input, string Output, ToolPaths Tools, ProcessingMode Mode,
    OutputSize Size, int Quality, string Model = "realesrgan-x4plus", int Tile = 0, bool Preview = false,
    string? WorkFolder = null, int BatchSize = 12)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Input) || !File.Exists(Input)) throw new FileNotFoundException("Kaynak videoyu seçin.", Input);
        if (string.IsNullOrWhiteSpace(Output)) throw new ArgumentException("Çıktı dosyasını seçin.");
        if (Path.GetFullPath(Input).Equals(Path.GetFullPath(Output), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new ArgumentException("Çıktı kaynak videonun üzerine yazılamaz.");
        if (File.Exists(Output) || Directory.Exists(Output)) throw new IOException("Çıktı zaten mevcut. Başka bir dosya adı seçin.");
        if (!Path.GetExtension(Output).Equals(".mp4", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Çıktı MP4 olmalı.");
        if (Quality is < 15 or > 28 || Tile is not (0 or 32 or 64 or 128 or 256) || BatchSize is < 1 or > 64)
            throw new ArgumentException("Geçersiz kalite, tile veya grup boyutu.");
        if (!Enum.IsDefined(Mode) || !Enum.IsDefined(Size)) throw new ArgumentException("Geçersiz işlem seçeneği.");
        if (Model is not ("realesrgan-x4plus" or "realesrgan-x4plus-anime")) throw new ArgumentException("Desteklenmeyen model.");
        Tools.Validate(Mode, Model);
    }
}
public sealed record VideoInfo(int Width, int Height, string Rate, double Fps, double Duration, bool HasAudio, double VideoStartOffset = 0)
{
    public static VideoInfo Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var streams = root.GetProperty("streams").EnumerateArray().ToArray();
        static string Str(JsonElement item, string key) => item.TryGetProperty(key, out var value) ? value.ToString() : "";
        var stream = streams.FirstOrDefault(x => Str(x,"codec_type") == "video" &&
            !(x.TryGetProperty("disposition", out var d) && Str(d,"attached_pic") == "1"));
        if (stream.ValueKind == JsonValueKind.Undefined) throw new InvalidDataException("Video akışı bulunamadı.");
        var rate = Str(stream,"avg_frame_rate");
        static double FpsOf(string r) { var p = r.Split('/'); return p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b > 0 ? a / b : 0; }
        var fps = FpsOf(rate);
        if (fps <= 0 || !double.IsFinite(fps)) { rate = Str(stream,"r_frame_rate"); fps = FpsOf(rate); }
        if (fps <= 0 || !double.IsFinite(fps) || fps > 240) throw new InvalidDataException("Geçerli video kare hızı okunamadı.");
        static double Seconds(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v > 0 ? v : 0;
        var duration = Seconds(Str(stream,"duration"));
        if (duration == 0 && root.TryGetProperty("format",out var format)) duration = Seconds(Str(format,"duration"));
        var width = stream.GetProperty("width").GetInt32(); var height = stream.GetProperty("height").GetInt32();
        if (width < 2 || height < 2) throw new InvalidDataException("Geçersiz video boyutu.");
        // The PNG pipe drops source timestamps. Trim the audio to the first
        // actual video presentation time when the video stream starts later.
        static double? Timestamp(string s) => double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out var t) && double.IsFinite(t) ? t : null;
        var videoStart = Timestamp(Str(stream,"start_time"));
        double? formatStart = root.TryGetProperty("format",out var fmt) ? Timestamp(Str(fmt,"start_time")) : null;
        var streamStarts = streams.Select(x=>Timestamp(Str(x,"start_time"))).OfType<double>().ToArray();
        double sourceStart = formatStart ?? (streamStarts.Length > 0 ? streamStarts.Min() : 0);
        double offset = videoStart.HasValue ? Math.Max(0,videoStart.Value-sourceStart) : 0;
        return new(width,height,rate,fps,duration,streams.Any(x => Str(x,"codec_type") == "audio"),offset);
    }
}
public sealed record JobProgress(double? Percent, string Message, long Frames = 0, long? Total = null);
