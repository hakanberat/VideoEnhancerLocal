using System.Buffers.Binary;

namespace VideoEnhancer.Core;

public static class PngFrameReader
{
    private static readonly byte[] Signature = [137,80,78,71,13,10,26,10];
    // FFmpeg emits a sequence of complete PNGs. Read one at a time without buffering a video in memory.
    public static async Task<bool> CopyNextAsync(Stream input, Stream output, CancellationToken token)
    {
        var header = new byte[8];
        var n = await input.ReadAsync(header.AsMemory(0,1),token).ConfigureAwait(false);
        if (n == 0) return false;
        await input.ReadExactlyAsync(header.AsMemory(1),token).ConfigureAwait(false);
        if (!header.AsSpan().SequenceEqual(Signature)) throw new InvalidDataException("PNG imzası geçersiz.");
        await output.WriteAsync(header,token).ConfigureAwait(false);
        var buffer = new byte[64 * 1024];
        long total = 8;
        while (true)
        {
            await input.ReadExactlyAsync(header,token).ConfigureAwait(false);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(header);
            bool end = header.AsSpan(4,4).SequenceEqual("IEND"u8);
            total += length + 12L;
            if (length > 128 * 1024 * 1024 || total > 512L * 1024 * 1024 || (end && length != 0))
                throw new InvalidDataException("PNG parçası geçersiz veya çok büyük.");
            await output.WriteAsync(header,token).ConfigureAwait(false);
            long remaining = length + 4L; // data and CRC
            while (remaining > 0)
            {
                int size = (int)Math.Min(remaining,buffer.Length);
                await input.ReadExactlyAsync(buffer.AsMemory(0,size),token).ConfigureAwait(false);
                await output.WriteAsync(buffer.AsMemory(0,size),token).ConfigureAwait(false);
                remaining -= size;
            }
            if (end) return true;
        }
    }
}
