using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Lekki odczyt pól nagłówka LAS/LAZ (System Identifier + Generating Software)
/// bez pełnego dekodowania punktów — do detekcji skanera 3D.
/// </summary>
public static class LasScanMetadata
{
    public sealed class HeaderInfo
    {
        public string SystemIdentifier { get; init; } = "";
        public string GeneratingSoftware { get; init; } = "";
        public string FileSourceId { get; init; } = "";
        public bool IsValid { get; init; }
    }

    public static async Task<HeaderInfo> TryReadAsync(string path, CancellationToken ct = default)
    {
        try
        {
            await using var fs = File.OpenRead(path);
            var buf = new byte[128];
            int n = await fs.ReadAsync(buf.AsMemory(0, 128), ct).ConfigureAwait(false);
            if (n < 122) return new HeaderInfo();
            if (buf[0] != (byte)'L' || buf[1] != (byte)'A' || buf[2] != (byte)'S' || buf[3] != (byte)'F')
                return new HeaderInfo();

            string systemId = ReadAscii(buf.AsSpan(26, 32));
            string software = ReadAscii(buf.AsSpan(90, 32));
            ushort fileSource = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(20, 2));
            return new HeaderInfo
            {
                SystemIdentifier = systemId,
                GeneratingSoftware = software,
                FileSourceId = fileSource.ToString(),
                IsValid = true
            };
        }
        catch
        {
            return new HeaderInfo();
        }
    }

    public static HeaderInfo TryRead(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[128];
            int n = fs.Read(buf, 0, 128);
            if (n < 122) return new HeaderInfo();
            if (buf[0] != (byte)'L' || buf[1] != (byte)'A' || buf[2] != (byte)'S' || buf[3] != (byte)'F')
                return new HeaderInfo();

            return new HeaderInfo
            {
                SystemIdentifier = ReadAscii(buf.AsSpan(26, 32)),
                GeneratingSoftware = ReadAscii(buf.AsSpan(90, 32)),
                FileSourceId = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(20, 2)).ToString(),
                IsValid = true
            };
        }
        catch
        {
            return new HeaderInfo();
        }
    }

    private static string ReadAscii(ReadOnlySpan<byte> span)
    {
        int end = span.Length;
        for (int i = 0; i < span.Length; i++)
        {
            if (span[i] == 0)
            {
                end = i;
                break;
            }
        }
        return Encoding.ASCII.GetString(span[..end]).Trim();
    }
}
