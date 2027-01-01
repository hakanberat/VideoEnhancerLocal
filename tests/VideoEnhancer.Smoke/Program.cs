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
    try { new JobOptions(source,source,tools,ProcessingMode.Standard,OutputSize.Double,20).Validate(); throw new Exception("Overwrite validation failed"); } catch(ArgumentException) { Console.WriteLine("PASS source overwrite guard"); }
    using var cts = new CancellationTokenSource(); cts.Cancel();
    try { await pipeline.RunAsync(new(source,Path.Combine(folder,"cancelled.mp4"),tools,ProcessingMode.Standard,OutputSize.Double,20),null,cts.Token); throw new Exception("Cancellation failed"); } catch(OperationCanceledException) { Console.WriteLine("PASS cancellation"); }
    return 0;
}
finally { Directory.Delete(folder,true); }
