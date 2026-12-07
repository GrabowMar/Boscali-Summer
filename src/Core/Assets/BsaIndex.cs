using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BoscaliSummer.Core.Assets;

// Reader for .bsa v1 containers (Boscali Summer Asset): a 32-byte header, verbatim 16-aligned payloads, then a TOC.
// Pure C#: no Unity types, so the test suites exercise it directly.
internal sealed class BsaIndex
{
    internal const byte KindBundle = 1;
    private const int HeaderBytes = 32;
    private const int OverlayTrailerBytes = 24;
    private const ulong MinOverlayOffset = 64;
    // kind, flags, offset, length, sha256, nameLength: what a v1 reader needs from each record.
    private const int KnownRecordBytes = 1 + 1 + 8 + 8 + 32 + 2;
    private static readonly byte[] OverlayMagic = { 0x42, 0x53, 0x41, 0x50, 0x41, 0x43, 0x4B, 0x31 }; // "BSAPACK1"

    internal readonly struct Entry
    {
        public readonly string File;
        public readonly long Offset, Length;
        public readonly byte Kind;
        public Entry(string file, long offset, long length, byte kind) { File = file; Offset = offset; Length = length; Kind = kind; }
    }

    private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
    private Action<string> warn;

    public int Containers { get; private set; }
    // Name, size and write time of every mounted container: changes whenever shipped assets do, for caches extracted from them.
    public string Stamp { get; private set; } = "";
    public IEnumerable<string> Names => entries.Keys;

    // Mounts every *.bsa under the directory, in ordinal path order; the first container to carry a name keeps it.
    public void Mount(string directory, Action<string> warning = null)
    {
        warn = warning;
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return;
        string[] files;
        try { files = Directory.GetFiles(directory, "*.bsa", SearchOption.AllDirectories); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            warn?.Invoke(directory + " could not be listed: " + e.Message);
            return;
        }
        Array.Sort(files, StringComparer.Ordinal);
        foreach (string file in files)
        {
            if (!file.EndsWith(".bsa", StringComparison.OrdinalIgnoreCase)) continue;
            List<KeyValuePair<string, Entry>> read;
            try
            {
                read = Read(file, out string problem);
                if (read == null) { warn?.Invoke(file + " skipped: " + problem); continue; }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                warn?.Invoke(file + " skipped: " + e.Message);
                continue;
            }
            RegisterEntries(file, read);
        }
    }

    // Mounts a single v1 .bsa container appended as a 16-aligned PE overlay with a trailing BSAPACK1 footer.
    // Returns false silently when the file does not carry an overlay trailer.
    public bool MountOverlay(string file, Action<string> warning = null)
    {
        warn = warning;
        if (string.IsNullOrEmpty(file) || !File.Exists(file)) return false;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < HeaderBytes + OverlayTrailerBytes) return false;

            var trailer = new byte[OverlayTrailerBytes];
            stream.Seek(stream.Length - OverlayTrailerBytes, SeekOrigin.Begin);
            if (!Fill(stream, trailer)) return false;
            for (int i = 0; i < OverlayMagic.Length; i++)
                if (trailer[16 + i] != OverlayMagic[i]) return false;

            ulong bsaOffset = BitConverter.ToUInt64(trailer, 0);
            ulong bsaLength = BitConverter.ToUInt64(trailer, 8);
            ulong payloadEnd = (ulong)stream.Length - OverlayTrailerBytes;
            if (bsaOffset < MinOverlayOffset || (bsaOffset & 15UL) != 0 || bsaLength < HeaderBytes ||
                bsaOffset > payloadEnd || bsaLength != payloadEnd - bsaOffset)
            {
                warn?.Invoke(file + " skipped: corrupt overlay trailer");
                return false;
            }

            List<KeyValuePair<string, Entry>> read = ReadSlice(stream, file, (long)bsaOffset, bsaLength, out string problem);
            if (read == null)
            {
                warn?.Invoke(file + " skipped: " + problem);
                return false;
            }

            RegisterEntries(file, read);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            warn?.Invoke(file + " skipped: " + e.Message);
            return false;
        }
    }

    private void RegisterEntries(string file, List<KeyValuePair<string, Entry>> read)
    {
        Containers++;
        var info = new FileInfo(file);
        Stamp += info.Name + ":" + info.Length + ":" + info.LastWriteTimeUtc.Ticks + ";";
        int duplicates = 0;
        string firstDuplicate = null;
        foreach (KeyValuePair<string, Entry> entry in read)
        {
            if (!entries.ContainsKey(entry.Key)) { entries.Add(entry.Key, entry.Value); continue; }
            if (duplicates++ == 0) firstDuplicate = entry.Key;
        }
        if (duplicates > 0)
            warn?.Invoke(file + ": " + duplicates + " name(s) already mounted from an earlier container were ignored, first " + firstDuplicate);
    }

    public bool TryGet(string name, out Entry entry)
    {
        if (!string.IsNullOrEmpty(name)) return entries.TryGetValue(name, out entry);
        entry = default;
        return false;
    }

    // Null when the name is unknown, empty, larger than maxBytes or unreadable.
    public byte[] ReadBytes(string name, int maxBytes)
    {
        if (!TryGet(name, out Entry entry) || entry.Length <= 0 || entry.Length > maxBytes) return null;
        try
        {
            using var stream = new FileStream(entry.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            stream.Seek(entry.Offset, SeekOrigin.Begin);
            var data = new byte[(int)entry.Length];
            return Fill(stream, data) ? data : null;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            warn?.Invoke(name + ": " + e.Message);
            return null;
        }
    }

    // shortcut: the whole entry is buffered, fine for the gzip meshes and tables read this way; return a bounded
    // FileStream view when an entry over ~64 MB has to be streamed.
    public Stream Open(string name)
    {
        byte[] data = ReadBytes(name, int.MaxValue);
        return data != null ? new MemoryStream(data, false) : null;
    }

    private static List<KeyValuePair<string, Entry>> Read(string file, out string problem)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ReadSlice(stream, file, 0, (ulong)stream.Length, out problem);
    }

    private static List<KeyValuePair<string, Entry>> ReadSlice(FileStream stream, string file, long baseOffset, ulong sliceLength, out string problem)
    {
        if (sliceLength < HeaderBytes)
        {
            problem = "not a .bsa container";
            return null;
        }
        stream.Seek(baseOffset, SeekOrigin.Begin);
        var header = new byte[HeaderBytes];
        if (!Fill(stream, header) || header[0] != 0x42 || header[1] != 0x53 || header[2] != 0x41 || header[3] != 0)
        {
            problem = "not a .bsa container";
            return null;
        }
        int major = BitConverter.ToUInt16(header, 4);
        if (major != 1)
        {
            problem = "format " + major + " needs a newer mod build";
            return null;
        }
        ulong tocOffset = BitConverter.ToUInt64(header, 8);
        uint tocLength = BitConverter.ToUInt32(header, 16), count = BitConverter.ToUInt32(header, 20);
        // Checked by subtraction so a hostile tocOffset cannot wrap the sum.
        if (tocOffset < HeaderBytes || tocOffset > sliceLength || sliceLength - tocOffset != tocLength || tocLength > int.MaxValue)
        {
            problem = "table of contents does not match the file size (truncated download?)";
            return null;
        }

        var toc = new byte[tocLength];
        stream.Seek(baseOffset + (long)tocOffset, SeekOrigin.Begin);
        problem = "corrupt table of contents";
        if (!Fill(stream, toc)) return null;
        var read = new List<KeyValuePair<string, Entry>>();
        long at = 0;
        for (uint i = 0; i < count; i++)
        {
            if (at + 2 > toc.Length) return null;
            int recordLength = BitConverter.ToUInt16(toc, (int)at);
            long body = at + 2;
            if (recordLength < KnownRecordBytes || body + recordLength > toc.Length) return null;
            byte kind = toc[body];
            ulong offset = BitConverter.ToUInt64(toc, (int)body + 2), length = BitConverter.ToUInt64(toc, (int)body + 10);
            int nameLength = BitConverter.ToUInt16(toc, (int)body + 50);
            if (nameLength == 0 || KnownRecordBytes + nameLength > recordLength) return null;
            if (offset < HeaderBytes || offset > tocOffset || length > tocOffset - offset)
            {
                problem = "entry " + i + " lies outside the payload area";
                return null;
            }
            string name = Encoding.UTF8.GetString(toc, (int)body + KnownRecordBytes, nameLength);
            read.Add(new KeyValuePair<string, Entry>(name, new Entry(file, baseOffset + (long)offset, (long)length, kind)));
            at = body + recordLength;
        }
        problem = null;
        return read;
    }

    private static bool Fill(Stream stream, byte[] data)
    {
        for (int read = 0; read < data.Length;)
        {
            int count = stream.Read(data, read, data.Length - read);
            if (count <= 0) return false;
            read += count;
        }
        return true;
    }
}
