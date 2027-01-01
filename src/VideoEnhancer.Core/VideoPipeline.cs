using System.Globalization;

namespace VideoEnhancer.Core;

public sealed class VideoPipeline
{
    public async Task<VideoInfo> InspectAsync(ToolPaths tools, string path, CancellationToken token = default)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Kaynak video bulunamadı.", path);
        var json = await RunningProcess.CaptureAsync(tools.Ffprobe,["-v","error","-show_streams","-show_format","-of","json",Path.GetFullPath(path)],token).ConfigureAwait(false);
        return VideoInfo.Parse(json);
    }

    public static string DecodeFilter(string rate, ProcessingMode mode)
    {
        // FFmpeg autorotates the input; normalize non-square pixels, then cap AI input at 1080p.
        int longEdge = mode == ProcessingMode.Ai ? 1920 : 3840;
        int shortEdge = mode == ProcessingMode.Ai ? 1080 : 2160;
        var cap = $"scale=w='min(iw,if(gte(iw,ih),{longEdge},{shortEdge}))':h='min(ih,if(gte(iw,ih),{shortEdge},{longEdge}))':force_original_aspect_ratio=decrease:force_divisible_by=2";
        return $"fps={rate},scale=w='max(2,trunc(iw*if(gt(sar,0),sar,1)/2)*2)':h='max(2,trunc(ih/2)*2)',setsar=1,{cap},setsar=1" +
            (mode == ProcessingMode.Standard ? ",hqdn3d=1.5:1.5:3:3" : "");
    }
    public static string EncodeFilter(OutputSize size, ProcessingMode mode)
    {
        // AI model always outputs x4; output sizing is an independent final Lanczos pass.
        int maxLong = size == OutputSize.FullHd ? 1920 : 3840;
        int maxShort = size == OutputSize.FullHd ? 1080 : 2160;
        string scale = mode == ProcessingMode.Ai
            ? (size == OutputSize.Double ? "/2" : "")
            : size switch { OutputSize.Double => "*2", OutputSize.Quadruple => "*4", _ => "*4" };
        string w = $"min(iw{scale},if(gte(iw,ih),{maxLong},{maxShort}))";
        string h = $"min(ih{scale},if(gte(iw,ih),{maxShort},{maxLong}))";
        return $"scale=w='{w}':h='{h}':force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos,setsar=1" +
            (mode == ProcessingMode.Standard ? ",unsharp=5:5:0.35:5:5:0" : "");
    }

    public async Task<VideoInfo> RunAsync(JobOptions options, IProgress<JobProgress>? progress, CancellationToken token = default)
    {
        options.Validate(); token.ThrowIfCancellationRequested();
        var input = Path.GetFullPath(options.Input); var output = Path.GetFullPath(options.Output);
        var outputDir = Path.GetDirectoryName(output)!;
        if (!Directory.Exists(outputDir)) throw new DirectoryNotFoundException("Çıktı klasörü mevcut değil.");
        var workBase = string.IsNullOrWhiteSpace(options.WorkFolder) ? Path.GetTempPath() : Path.GetFullPath(options.WorkFolder);
        if (!Directory.Exists(workBase)) throw new DirectoryNotFoundException("Geçici çalışma klasörü mevcut değil.");
        string id = Guid.NewGuid().ToString("N");
        var work = Path.Combine(workBase,"VideoEnhancer-" + id);
        var tempOutput = Path.Combine(outputDir,".VideoEnhancer-" + id + ".mp4");
        var rawDir = Path.Combine(work,"input"); var aiDir = Path.Combine(work,"enhanced");
        long done = 0;
        try
        {
            Directory.CreateDirectory(rawDir); Directory.CreateDirectory(aiDir);
            progress?.Report(new(0,"Video bilgileri okunuyor…"));
            var info = await InspectAsync(options.Tools,input,token).ConfigureAwait(false);
            double duration = options.Preview ? (info.Duration > 0 ? Math.Min(10,info.Duration) : 10) : info.Duration;
            long? expected = duration > 0 ? Math.Max(1L,(long)Math.Round(duration * info.Fps)) : null;
            var decodeArgs = new List<string> { "-hide_banner","-loglevel","error","-nostdin","-i",input,"-map","0:V:0","-an","-sn","-dn" };
            if (options.Preview) decodeArgs.AddRange(["-t","10"]);
            decodeArgs.AddRange(["-vf",DecodeFilter(info.Rate,options.Mode),"-pix_fmt","rgb24","-c:v","png","-threads","1","-f","image2pipe","pipe:1"]);
            var encodeArgs = new List<string> { "-hide_banner","-loglevel","error","-n","-nostdin","-f","image2pipe","-framerate",info.Rate,"-vcodec","png","-i","pipe:0" };
            if (info.HasAudio)
            {
                if (info.VideoStartOffset > 0)
                    encodeArgs.AddRange(["-ss",info.VideoStartOffset.ToString("0.######",CultureInfo.InvariantCulture)]);
                encodeArgs.AddRange(["-i",input]);
            }
            encodeArgs.AddRange(["-map","0:v:0"]);
            if (info.HasAudio) encodeArgs.AddRange(["-map","1:a:0","-af","apad","-c:a","aac","-b:a","192k","-shortest"]);
            encodeArgs.AddRange(["-vf",EncodeFilter(options.Size,options.Mode),"-c:v","libx264","-preset","medium","-crf",options.Quality.ToString(CultureInfo.InvariantCulture),"-pix_fmt","yuv420p","-map_metadata","-1","-map_chapters","-1","-movflags","+faststart",tempOutput]);
            progress?.Report(new(1,$"{info.Width}×{info.Height} • {info.Fps:0.##} FPS • " + (options.Mode == ProcessingMode.Ai ? "AI hazırlanıyor" : "FFmpeg hazırlanıyor"),0,expected));
            // Two long-lived FFmpeg processes and flow-controlled PNG batches preserve frame order and bound temporary disk usage.
            await using (var decoder = RunningProcess.Start(options.Tools.Ffmpeg,decodeArgs,token))
            await using (var encoder = RunningProcess.Start(options.Tools.Ffmpeg,encodeArgs,token,stdin:true))
            {
                var encodeStdout = encoder.Process.StandardOutput.ReadToEndAsync(token);
                Stream decoded = decoder.Process.StandardOutput.BaseStream;
                Stream encoded = encoder.Process.StandardInput.BaseStream;
                bool eof = false;
                while (!eof)
                {
                    token.ThrowIfCancellationRequested();
                    var batch = new List<string>(options.BatchSize);
                    for (int i = 0; i < options.BatchSize; i++)
                    {
                        string name = $"frame-{done+i:D10}.png";
                        string path = Path.Combine(rawDir,name);
                        bool hasFrame;
                        await using (var destination = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                            hasFrame = await PngFrameReader.CopyNextAsync(decoded,destination,token).ConfigureAwait(false);
                        if (!hasFrame) { File.Delete(path); eof = true; break; }
                        batch.Add(name);
                    }
                    if (batch.Count == 0) break;
                    if (options.Mode == ProcessingMode.Ai)
                    {
                        progress?.Report(new(Percent(done,expected),$"AI kareleri iyileştiriyor ({done+1}–{done+batch.Count})…",done,expected));
                        var ai = new List<string> { "-i",rawDir,"-o",aiDir,"-m",Path.GetFullPath(options.Tools.Models),"-n",options.Model,"-s","4","-t",options.Tile.ToString(CultureInfo.InvariantCulture),"-j","1:1:1","-f","png" };
                        await RunningProcess.CaptureAsync(options.Tools.RealEsrgan,ai,token,Path.GetDirectoryName(Path.GetFullPath(options.Tools.RealEsrgan))).ConfigureAwait(false);
                    }
                    var frameDir = options.Mode == ProcessingMode.Ai ? aiDir : rawDir;
                    foreach (var name in batch)
                    {
                        string frame = Path.Combine(frameDir,name);
                        if (!File.Exists(frame) || new FileInfo(frame).Length == 0) throw new InvalidDataException("İşlenen kare eksik: " + name);
                        try
                        {
                            await using var fs = new FileStream(frame,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
                            await fs.CopyToAsync(encoded,65536,token).ConfigureAwait(false);
                        }
                        catch (IOException) when (!token.IsCancellationRequested && encoder.Process.HasExited)
                        { await encoder.EnsureSuccessAsync(token).ConfigureAwait(false); throw; }
                        File.Delete(Path.Combine(rawDir,name));
                        if (options.Mode == ProcessingMode.Ai) File.Delete(frame);
                        done++;
                    }
                    await encoded.FlushAsync(token).ConfigureAwait(false);
                    progress?.Report(new(Percent(done,expected),$"{done:N0} kare işlendi",done,expected));
                }
                await decoder.EnsureSuccessAsync(token).ConfigureAwait(false);
                if (done == 0) throw new InvalidDataException("Kaynak videodan hiçbir kare okunamadı.");
                progress?.Report(new(97,"MP4 ve ses tamamlanıyor…",done,expected));
                await encoded.FlushAsync(token).ConfigureAwait(false);
                encoder.Process.StandardInput.Close();
                await encoder.EnsureSuccessAsync(token).ConfigureAwait(false);
                await encodeStdout.ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            if (!File.Exists(tempOutput) || new FileInfo(tempOutput).Length == 0) throw new InvalidDataException("Çıktı video oluşturulamadı.");
            var result = await InspectAsync(options.Tools,tempOutput,token).ConfigureAwait(false);
            if (info.HasAudio && !result.HasAudio) throw new InvalidDataException("Çıktı ses akışı eksik.");
            double expectedSeconds = done / info.Fps;
            if (result.Duration > 0 && Math.Abs(expectedSeconds - result.Duration) > Math.Max(0.35, 3 / info.Fps))
                throw new InvalidDataException($"Çıktı süresi beklenen süreyle eşleşmiyor ({result.Duration:0.00} / {expectedSeconds:0.00} sn).");
            token.ThrowIfCancellationRequested();
            File.Move(tempOutput,output,overwrite:false);
            progress?.Report(new(100,$"Tamamlandı • {result.Width}×{result.Height}",done,done));
            return result;
        }
        finally
        {
            try { if (File.Exists(tempOutput)) File.Delete(tempOutput); } catch { progress?.Report(new(null,"Geçici MP4 silinemedi: " + tempOutput)); }
            try { if (Directory.Exists(work)) Directory.Delete(work,true); } catch { progress?.Report(new(null,"Geçici klasör silinemedi: " + work)); }
        }
    }
    private static double? Percent(long done, long? expected) => expected is > 0 ? Math.Clamp(1+95.0*done/expected.Value,1,96) : null;
}
