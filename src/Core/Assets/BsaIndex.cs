using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BoscaliSummer.Core.Assets;

// Reader for .bsa v1 containers (Boscali Summer Asset): a 32-byte header, verbatim 16-aligned payloads, then a TOC.
// Pure C#: no Unity types, so the test suites exercise it directly.
internal sealed class BsaIndex : IDisposable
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
    private readonly Dictionary<string, FileStream> openStreams = new Dictionary<string, FileStream>(StringComparer.Ordinal);
    private readonly object streamGate = new object();
    private readonly StringBuilder stampBuilder = new StringBuilder();
    private readonly bool keepStreamsOpen;
    private string[] sortedNames = Array.Empty<string>();
    private bool namesDirty;
    private Action<string> warn;

    public BsaIndex() : this(false) { }

    public BsaIndex(bool keepStreamsOpen)
    {
        this.keepStreamsOpen = keepStreamsOpen;
    }

    public int Containers { get; private set; }
    // Name, size and write time of every mounted container: changes whenever shipped assets do, for caches extracted from them.
    public string Stamp { get; private set; } = "";
    public IEnumerable<string> Names => EnsureSortedNames();
    public ReadOnlySpan<string> SortedNames => EnsureSortedNames();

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
            FileStream stream = null;
            List<KeyValuePair<string, Entry>> read;
            try
            {
                stream = OpenReadStream(file);
                read = ReadSlice(stream, file, 0, (ulong)stream.Length, out string problem);
                if (read == null)
                {
                    stream.Dispose();
                    warn?.Invoke(file + " skipped: " + problem);
                    continue;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                stream?.Dispose();
                warn?.Invoke(file + " skipped: " + e.Message);
                continue;
            }
            int added = RegisterEntries(file, read);
            RetainOrDisposeStream(file, stream, added > 0);
        }
    }

    // Mounts a single v1 .bsa container appended as a 16-aligned PE overlay with a trailing BSAPACK1 footer.
    // Returns false silently when the file does not carry an overlay trailer.
    public bool MountOverlay(string file, Action<string> warning = null)
    {
        warn = warning;
        if (string.IsNullOrEmpty(file) || !File.Exists(file)) return false;
        FileStream stream = null;
        try
        {
            stream = OpenReadStream(file);
            if (stream.Length < HeaderBytes + OverlayTrailerBytes)
            {
                stream.Dispose();
                return false;
            }

            Span<byte> trailer = stackalloc byte[OverlayTrailerBytes];
            stream.Seek(stream.Length - OverlayTrailerBytes, SeekOrigin.Begin);
            if (!Fill(stream, trailer))
            {
                stream.Dispose();
                return false;
            }
            for (int i = 0; i < OverlayMagic.Length; i++)
            {
                if (trailer[16 + i] != OverlayMagic[i])
                {
                    stream.Dispose();
                    return false;
                }
            }

            ulong bsaOffset = BitConverter.ToUInt64(trailer.Slice(0, 8));
            ulong bsaLength = BitConverter.ToUInt64(trailer.Slice(8, 8));
            ulong payloadEnd = (ulong)stream.Length - OverlayTrailerBytes;
            if (bsaOffset < MinOverlayOffset || (bsaOffset & 15UL) != 0 || bsaLength < HeaderBytes ||
                bsaOffset > payloadEnd || bsaLength != payloadEnd - bsaOffset)
            {
                stream.Dispose();
                warn?.Invoke(file + " skipped: corrupt overlay trailer");
                return false;
            }

            List<KeyValuePair<string, Entry>> read = ReadSlice(stream, file, (long)bsaOffset, bsaLength, out string problem);
            if (read == null)
            {
                stream.Dispose();
                warn?.Invoke(file + " skipped: " + problem);
                return false;
            }

            int added = RegisterEntries(file, read);
            RetainOrDisposeStream(file, stream, added > 0);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            stream?.Dispose();
            warn?.Invoke(file + " skipped: " + e.Message);
            return false;
        }
    }

    private int RegisterEntries(string file, List<KeyValuePair<string, Entry>> read)
    {
        Containers++;
        var info = new FileInfo(file);
        stampBuilder.Append(info.Name).Append(':').Append(info.Length).Append(':').Append(info.LastWriteTimeUtc.Ticks).Append(';');
        Stamp = stampBuilder.ToString();

        int added = 0;
        int duplicates = 0;
        string firstDuplicate = null;
        foreach (KeyValuePair<string, Entry> entry in read)
        {
            if (!entries.ContainsKey(entry.Key))
            {
                entries.Add(entry.Key, entry.Value);
                added++;
                continue;
            }
            if (duplicates++ == 0) firstDuplicate = entry.Key;
        }
        if (added > 0) namesDirty = true;
        if (duplicates > 0)
            warn?.Invoke(file + ": " + duplicates + " name(s) already mounted from an earlier container were ignored, first " + firstDuplicate);
        return added;
    }

    public bool TryGet(string name, out Entry entry)
    {
        if (!string.IsNullOrEmpty(name)) return entries.TryGetValue(name, out entry);
        entry = default;
        return false;
    }

    // Zero-allocation ordinal binary-search slice over the sorted TOC names matching prefix.
    public ArraySegment<string> WithPrefix(string prefix)
    {
        if (prefix == null) return ArraySegment<string>.Empty;
        string[] names = EnsureSortedNames();
        if (names.Length == 0) return ArraySegment<string>.Empty;
        if (prefix.Length == 0) return new ArraySegment<string>(names, 0, names.Length);

        int lo = 0, hi = names.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (string.CompareOrdinal(names[mid], prefix) < 0) lo = mid + 1;
            else hi = mid;
        }
        int start = lo;
        hi = names.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (names[mid].StartsWith(prefix, StringComparison.Ordinal)) lo = mid + 1;
            else hi = mid;
        }
        return start < lo ? new ArraySegment<string>(names, start, lo - start) : ArraySegment<string>.Empty;
    }

    // Null when the name is unknown, empty, larger than maxBytes or unreadable.
    public byte[] ReadBytes(string name, int maxBytes)
    {
        if (!TryGet(name, out Entry entry) || entry.Length <= 0 || entry.Length > maxBytes) return null;
        var data = new byte[(int)entry.Length];
        try
        {
            if (keepStreamsOpen)
            {
                lock (streamGate)
                {
                    if (!openStreams.TryGetValue(entry.File, out FileStream cached) || cached == null)
                    {
                        cached = OpenReadStream(entry.File);
                        openStreams[entry.File] = cached;
                    }
                    cached.Seek(entry.Offset, SeekOrigin.Begin);
                    return Fill(cached, data.AsSpan()) ? data : null;
                }
            }

            using FileStream stream = OpenReadStream(entry.File);
            stream.Seek(entry.Offset, SeekOrigin.Begin);
            return Fill(stream, data.AsSpan()) ? data : null;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ObjectDisposedException)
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

    public void Dispose()
    {
        lock (streamGate)
        {
            foreach (FileStream stream in openStreams.Values)
            {
                try { stream?.Dispose(); }
                catch (IOException e) { warn?.Invoke("close: " + e.Message); }
            }
            openStreams.Clear();
        }
    }

    private string[] EnsureSortedNames()
    {
        if (!namesDirty) return sortedNames;
        if (entries.Count == 0)
        {
            sortedNames = Array.Empty<string>();
            namesDirty = false;
            return sortedNames;
        }

        var arr = new string[entries.Count];
        int idx = 0;
        bool alreadySorted = true;
        string prev = null;
        foreach (string key in entries.Keys)
        {
            if (prev != null && string.CompareOrdinal(prev, key) > 0) alreadySorted = false;
            arr[idx++] = key;
            prev = key;
        }
        if (!alreadySorted) Array.Sort(arr, StringComparer.Ordinal);
        sortedNames = arr;
        namesDirty = false;
        return sortedNames;
    }

    private void RetainOrDisposeStream(string file, FileStream stream, bool hasEntries)
    {
        if (stream == null) return;
        if (!keepStreamsOpen || !hasEntries)
        {
            stream.Dispose();
            return;
        }

        lock (streamGate)
        {
            if (openStreams.ContainsKey(file))
                stream.Dispose();
            else
                openStreams[file] = stream;
        }
    }

    private static FileStream OpenReadStream(string file) =>
        new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static List<KeyValuePair<string, Entry>> ReadSlice(FileStream stream, string file, long baseOffset, ulong sliceLength, out string problem)
    {
        if (sliceLength < HeaderBytes)
        {
            problem = "not a .bsa container";
            return null;
        }
        stream.Seek(baseOffset, SeekOrigin.Begin);
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (!Fill(stream, header) || header[0] != 0x42 || header[1] != 0x53 || header[2] != 0x41 || header[3] != 0)
        {
            problem = "not a .bsa container";
            return null;
        }
        int major = BitConverter.ToUInt16(header.Slice(4, 2));
        if (major != 1)
        {
            problem = "format " + major + " needs a newer mod build";
            return null;
        }
        ulong tocOffset = BitConverter.ToUInt64(header.Slice(8, 8));
        uint tocLength = BitConverter.ToUInt32(header.Slice(16, 4));
        uint count = BitConverter.ToUInt32(header.Slice(20, 4));
        // Checked by subtraction so a hostile tocOffset cannot wrap the sum.
        if (tocOffset < HeaderBytes || tocOffset > sliceLength || sliceLength - tocOffset != tocLength || tocLength > int.MaxValue)
        {
            problem = "table of contents does not match the file size (truncated download?)";
            return null;
        }

        int tocBytes = (int)tocLength;
        byte[] rented = ArrayPool<byte>.Shared.Rent(System.Math.Max(1, tocBytes));
        try
        {
            Span<byte> toc = rented.AsSpan(0, tocBytes);
            stream.Seek(baseOffset + (long)tocOffset, SeekOrigin.Begin);
            problem = "corrupt table of contents";
            if (tocBytes > 0 && !Fill(stream, toc)) return null;

            var read = new List<KeyValuePair<string, Entry>>((int)System.Math.Min(count, 4096u));
            long at = 0;
            for (uint i = 0; i < count; i++)
            {
                if (at + 2 > tocBytes) return null;
                int recordLength = BitConverter.ToUInt16(toc.Slice((int)at, 2));
                long body = at + 2;
                if (recordLength < KnownRecordBytes || body + recordLength > tocBytes) return null;
                int bodyPos = (int)body;
                byte kind = toc[bodyPos];
                ulong offset = BitConverter.ToUInt64(toc.Slice(bodyPos + 2, 8));
                ulong length = BitConverter.ToUInt64(toc.Slice(bodyPos + 10, 8));
                int nameLength = BitConverter.ToUInt16(toc.Slice(bodyPos + 50, 2));
                if (nameLength == 0 || KnownRecordBytes + nameLength > recordLength) return null;
                if (offset < HeaderBytes || offset > tocOffset || length > tocOffset - offset)
                {
                    problem = "entry " + i + " lies outside the payload area";
                    return null;
                }
                string name = Encoding.UTF8.GetString(toc.Slice(bodyPos + KnownRecordBytes, nameLength));
                read.Add(new KeyValuePair<string, Entry>(name, new Entry(file, baseOffset + (long)offset, (long)length, kind)));
                at = body + recordLength;
            }
            problem = null;
            return read;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static bool Fill(Stream stream, Span<byte> data)
    {
        for (int read = 0; read < data.Length;)
        {
            int count = stream.Read(data.Slice(read));
            if (count <= 0) return false;
            read += count;
        }
        return true;
    }
}
