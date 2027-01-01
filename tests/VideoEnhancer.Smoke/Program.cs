using System.Diagnostics;
using VideoEnhancer.Core;

if (args.Length != 1 && args.Length != 2)
{
    Console.Error.WriteLine("Usage: dotnet run --project tests/VideoEnhancer.Smoke -- <ffmpeg.exe> [realesrgan-ncnn-vulkan.exe]");
    return 2;
}
var tools = ToolPaths.FromExecutables(args[0],args.Length == 2 ? args[1] : "");
var folder = Path.Combine(Path.GetTempPath(),"VideoEnhancerSmoke-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
try
{
    // Boundary check uses a complete minimal known PNG, repeated twice in one stream.
    byte[] png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNwuHIQAAMtAdZYPTxGAAAAAElFTkSuQmCC");
    using(var sequence=new MemoryStream(png.Concat(png).ToArray()))
    {
        for(int i=0;i<2;i++)
        {
            using var frame=new MemoryStream();
            if(!await PngFrameReader.CopyNextAsync(sequence,frame,CancellationToken.None)||!frame.ToArray().SequenceEqual(png)) throw new Exception("PNG boundary test failed.");
        }
        using var last=new MemoryStream();
        if(await PngFrameReader.CopyNextAsync(sequence,last,CancellationToken.None)) throw new Exception("PNG EOF test failed.");
    }
    using(var broken=new MemoryStream(png[..^3]))
    using(var frame=new MemoryStream())
    {
        try { await PngFrameReader.CopyNextAsync(broken,frame,CancellationToken.None); throw new Exception("Truncated PNG accepted."); } catch(EndOfStreamException) { }
    }
    Console.WriteLine("PASS PNG sequence boundaries and truncated stream rejection");
    string source = Path.Combine(folder,"input sample.mp4");
    var start = new ProcessStartInfo { FileName=Path.GetFullPath(tools.Ffmpeg),UseShellExecute=false,CreateNoWindow=true };
    foreach(var a in new[]{"-hide_banner","-loglevel","error","-f","lavfi","-i","testsrc2=size=160x90:rate=12","-f","lavfi","-i","sine=frequency=440:sample_rate=48000","-t","1","-c:v","libx264","-pix_fmt","yuv420p","-c:a","aac",source}) start.ArgumentList.Add(a);
    using(var p = Process.Start(start)!) { await p.WaitForExitAsync(); if(p.ExitCode!=0) throw new Exception("Test input generation failed."); }
    var pipeline = new VideoPipeline();
    foreach(var mode in args.Length==2 ? new[]{ProcessingMode.Standard,ProcessingMode.Ai}:new[]{ProcessingMode.Standard})
    {
        string output=Path.Combine(folder,$"output-{mode}.mp4");
        var result=await pipeline.RunAsync(new(source,output,tools,mode,OutputSize.Double,20,BatchSize:3,WorkFolder:folder),null);
        if(result.Width!=320||result.Height!=180||!result.HasAudio||Math.Abs(result.Duration-1)>0.3) throw new Exception($"Unexpected output: {result}");
        Console.WriteLine($"PASS {mode}: {result.Width}x{result.Height}, audio, duration {result.Duration:0.00}s");
    }
    // Exercise the same public pipeline with a silent portrait clip and a long audio preview.
    async Task MakeSample(string path, string size, int seconds, bool audio)
    {
        var psi = new ProcessStartInfo { FileName=Path.GetFullPath(tools.Ffmpeg),UseShellExecute=false,CreateNoWindow=true };
        var options = new List<string>{"-hide_banner","-loglevel","error","-f","lavfi","-i",$"testsrc2=size={size}:rate=12"};
        if (audio) options.AddRange(["-f","lavfi","-i","sine=frequency=440:sample_rate=48000"]);
        options.AddRange(["-t",seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),"-c:v","libx264","-pix_fmt","yuv420p"]);
        if (audio) options.AddRange(["-c:a","aac"]);
        options.Add(path);
        foreach (var a in options) psi.ArgumentList.Add(a);
        using var sample=Process.Start(psi)!; await sample.WaitForExitAsync();
        if (sample.ExitCode != 0) throw new Exception("Test sample generation failed.");
    }
    var portrait=Path.Combine(folder,"portrait.mp4");
    await MakeSample(portrait,"90x160",1,false);
    var portraitOutput=Path.Combine(folder,"portrait out.mp4");
    var portraitResult=await pipeline.RunAsync(new(portrait,portraitOutput,tools,ProcessingMode.Standard,OutputSize.Double,20,BatchSize:3,WorkFolder:folder),null);
    if(portraitResult.Width!=180||portraitResult.Height!=320||portraitResult.HasAudio||Math.Abs(portraitResult.Duration-1)>0.3)
        throw new Exception($"Unexpected portrait output: {portraitResult}");
    Console.WriteLine("PASS silent portrait orientation and duration");

    var previewSource=Path.Combine(folder,"long sample.mp4");
    await MakeSample(previewSource,"160x90",11,true);
    var previewOutput=Path.Combine(folder,"preview.mp4");
    var previewResult=await pipeline.RunAsync(new(previewSource,previewOutput,tools,ProcessingMode.Standard,OutputSize.Double,20,Preview:true,BatchSize:3,WorkFolder:folder),null);
    if(previewResult.Width!=320||previewResult.Height!=180||!previewResult.HasAudio||Math.Abs(previewResult.Duration-10)>0.35)
        throw new Exception($"Unexpected preview output: {previewResult}");
    Console.WriteLine("PASS ten-second preview including audio");

    // The first presented video frame starts one second into the container.
    // The output starts at that video frame, not at the earlier silent audio.
    string shifted=Path.Combine(folder,"video delayed.mp4");
    var shiftedArgs=new[]{"-hide_banner","-loglevel","error","-itsoffset","1","-f","lavfi","-i","testsrc2=size=160x90:rate=12:duration=2","-f","lavfi","-i","sine=frequency=440:sample_rate=48000:duration=2","-af","adelay=1000:all=1","-c:v","libx264","-pix_fmt","yuv420p","-c:a","aac",shifted};
    var shiftedStart=new ProcessStartInfo {FileName=Path.GetFullPath(tools.Ffmpeg),UseShellExecute=false,CreateNoWindow=true};
    foreach(var a in shiftedArgs)shiftedStart.ArgumentList.Add(a);
    using(var p=Process.Start(shiftedStart)!) {await p.WaitForExitAsync(); if(p.ExitCode!=0) throw new Exception("Shifted source generation failed.");}
    string shiftedOutput=Path.Combine(folder,"shifted output.mp4");
    await pipeline.RunAsync(new(shifted,shiftedOutput,tools,ProcessingMode.Standard,OutputSize.Double,20,BatchSize:3,WorkFolder:folder),null);
    var amplitude=new ProcessStartInfo {FileName=Path.GetFullPath(tools.Ffmpeg),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
    foreach(var a in new[]{"-hide_banner","-loglevel","error","-i",shiftedOutput,"-map","0:a:0","-t","0.25","-f","s16le","pipe:1"})amplitude.ArgumentList.Add(a);
    using(var p=Process.Start(amplitude)!)
    {
        using var pcm=new MemoryStream(); await p.StandardOutput.BaseStream.CopyToAsync(pcm);
        await p.WaitForExitAsync(); if(p.ExitCode!=0)throw new Exception(await p.StandardError.ReadToEndAsync());
        byte[] samples=pcm.ToArray(); short peak=0;
        for(int i=0;i+1<samples.Length;i+=2)peak=(short)Math.Max(peak,Math.Min(short.MaxValue,Math.Abs((int)System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(samples.AsSpan(i,2)))));
        if(peak < 500)throw new Exception($"First output audio is silent despite the first video frame being at the original tone: peak={peak}.");
    }
    Console.WriteLine("PASS delayed video start audio synchronization");

    byte[] before=await File.ReadAllBytesAsync(portraitOutput);
    try { await pipeline.RunAsync(new(portrait,portraitOutput,tools,ProcessingMode.Standard,OutputSize.Double,20),null); throw new Exception("Existing output overwrite accepted."); }
    catch(IOException) { byte[] after=await File.ReadAllBytesAsync(portraitOutput); if (!before.SequenceEqual(after)) throw; }
    Console.WriteLine("PASS existing output preserved");

    using (var runningCts=new CancellationTokenSource())
    {
        string cancelledOutput=Path.Combine(folder,"cancelled while running.mp4");
        var reporter=new InlineProgress<JobProgress>(p=>{if(p.Frames>0) runningCts.Cancel();});
        try { await pipeline.RunAsync(new(previewSource,cancelledOutput,tools,ProcessingMode.Standard,OutputSize.Double,20,BatchSize:3,WorkFolder:folder),reporter,runningCts.Token); throw new Exception("Cancellation during processing was ignored."); }
        catch(OperationCanceledException) { }
        if(File.Exists(cancelledOutput)||Directory.EnumerateDirectories(folder,"VideoEnhancer-*").Any()||Directory.EnumerateFiles(folder,".VideoEnhancer-*.mp4").Any()) throw new Exception("Cancellation left temporary output.");
    }
    Console.WriteLine("PASS in-progress cancellation and cleanup");
    try { new JobOptions(source,source,tools,ProcessingMode.Standard,OutputSize.Double,20).Validate(); throw new Exception("Overwrite validation failed"); } catch(ArgumentException) { Console.WriteLine("PASS source overwrite guard"); }
    using var cts = new CancellationTokenSource(); cts.Cancel();
    try { await pipeline.RunAsync(new(source,Path.Combine(folder,"cancelled.mp4"),tools,ProcessingMode.Standard,OutputSize.Double,20),null,cts.Token); throw new Exception("Cancellation failed"); } catch(OperationCanceledException) { Console.WriteLine("PASS cancellation"); }
    return 0;
}
finally { Directory.Delete(folder,true); }

sealed class InlineProgress<T>(Action<T> report) : IProgress<T> { public void Report(T value) => report(value); }
