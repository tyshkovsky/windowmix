using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace WindowMix;

internal static class SamplerFileDropCheck
{
    private const short CfHdrop = 15;

    internal static bool Matches(DataObject data, SampleWave take, SampleRange range) =>
        MatchesFile(data, ".wav", path => MatchesWav(path, take, range));

    internal static bool MatchesFile(DataObject data, string extension, Func<string,bool> check)
    {
        var format = new FORMATETC
        {
            cfFormat = CfHdrop,
            dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = -1,
            tymed = TYMED.TYMED_HGLOBAL
        };

        try
        {
            ((ComDataObject)data).GetData(ref format, out var medium);
            try
            {
                if (medium.tymed != TYMED.TYMED_HGLOBAL || medium.unionmember == IntPtr.Zero ||
                    DragQueryFileW(medium.unionmember, uint.MaxValue, null, 0) != 1)
                    return false;

                var nameLength = DragQueryFileW(medium.unionmember, 0, null, 0);
                if (nameLength == 0) return false;
                var file = new StringBuilder(checked((int)nameLength + 1));
                if (DragQueryFileW(medium.unionmember, 0, file, (uint)file.Capacity) != nameLength)
                    return false;

                var path = file.ToString();
                return Path.IsPathFullyQualified(path) &&
                    Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase) &&
                    check(path);
            }
            finally { ReleaseStgMedium(ref medium); }
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
        { return false; }
    }

    private static bool MatchesWav(string path, SampleWave take, SampleRange range)
    {
        using var expected = take.OpenPcmStream(range);
        using var actual = File.OpenRead(path);
        Span<byte> header = stackalloc byte[44];
        if (actual.Length != header.Length + expected.Length) return false;
        actual.ReadExactly(header);

        var blockAlign = take.Channels * sizeof(short);
        if (!header[..4].SequenceEqual("RIFF"u8) ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) != actual.Length - 8 ||
            !header[8..16].SequenceEqual("WAVEfmt "u8) ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[16..]) != 16 ||
            BinaryPrimitives.ReadUInt16LittleEndian(header[20..]) != 1 ||
            BinaryPrimitives.ReadUInt16LittleEndian(header[22..]) != take.Channels ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[24..]) != take.SampleRate ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[28..]) != take.SampleRate * blockAlign ||
            BinaryPrimitives.ReadUInt16LittleEndian(header[32..]) != blockAlign ||
            BinaryPrimitives.ReadUInt16LittleEndian(header[34..]) != SampleWave.BitsPerSample ||
            !header[36..40].SequenceEqual("data"u8) ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[40..]) != expected.Length)
            return false;

        Span<byte> expectedBlock = stackalloc byte[4096];
        Span<byte> actualBlock = stackalloc byte[4096];
        int size;
        while ((size = expected.Read(expectedBlock)) != 0)
        {
            actual.ReadExactly(actualBlock[..size]);
            if (!actualBlock[..size].SequenceEqual(expectedBlock[..size])) return false;
        }
        return true;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint DragQueryFileW(IntPtr drop, uint index, [Out] StringBuilder? path, uint pathCapacity);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
}
