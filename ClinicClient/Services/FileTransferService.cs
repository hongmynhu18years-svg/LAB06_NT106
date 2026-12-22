using System.Security.Cryptography;

namespace ClinicClient.Services;

public sealed class FileTransferService
{
    public async Task<(string Sha256Hex, long BytesSent)> SendImageChunkedAsync(
        Stream networkStream,
        string filePath,
        IProgress<int>? progress,
        CancellationToken ct)
    {
        byte[] allBytes = await File.ReadAllBytesAsync(filePath, ct);
        string sha256Hex = Convert.ToHexString(SHA256.HashData(allBytes));

        const int chunkSize = 64 * 1024;
        long offset = 0;

        while (offset < allBytes.Length)
        {
            int size = (int)Math.Min(chunkSize, allBytes.Length - offset);
            await networkStream.WriteAsync(allBytes.AsMemory((int)offset, size), ct);
            offset += size;

            int percent = (int)(offset * 100 / allBytes.Length);
            progress?.Report(percent);
        }

        return (sha256Hex, allBytes.Length);
    }
}
