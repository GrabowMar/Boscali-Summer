using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace BoscaliSummer.Core.Assets;

// Reader for .bsa v1 and v2 containers (Boscali Summer Asset).
// v1: 32-byte header, verbatim 16-aligned payloads, uncompressed TOC.
// v2: 32-byte header (optional Deflate TOC), per-entry codecs (Store/Deflate/T16+Deflate/LZMA1/unwrapped UnityFS), payload dedup.
// Pure C#: no Unity types, so the test suites exercise it directly.
internal sealed class BsaIndex : IDisposable
{
    internal const byte KindBundle = 1;
    internal const byte CodecStore = 0;
    internal const byte CodecDeflate = 1;
    internal const byte CodecT16Deflate = 2;
    internal const byte CodecLzma1 = 3;
    internal const byte CodecUnityUnwrappedLzma1 = 4;
    internal const byte CodecUnityUnwrappedDeflate = 5;

    private const int HeaderBytes = 32;
    private const int OverlayTrailerBytes = 24;
    private const ulong MinOverlayOffset = 64;
    private const int KnownRecordBytesV1 = 1 + 1 + 8 + 8 + 32 + 2;
    private const int KnownRecordBytesV2 = 1 + 1 + 8 + 8 + 32 + 8 + 8 + 2;
    private const int MinRecordBytesV1 = 2 + KnownRecordBytesV1 + 1;
    private const int MinRecordBytesV2 = 2 + KnownRecordBytesV2 + 1;
    private const uint MaxUnpackedTocBytes = 64u * 1024 * 1024;
    private const long StreamPoolReadCap = 4L * 1024 * 1024;
    private static readonly byte[] OverlayMagic = { 0x42, 0x53, 0x41, 0x50, 0x41, 0x43, 0x4B, 0x31 }; // "BSAPACK1"
    private static readonly char[] PathSeparators = { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, Path.VolumeSeparatorChar };
    private static readonly List<KeyValuePair<string, Entry>> EmptyEntries = new List<KeyValuePair<string, Entry>>(0);

    internal readonly struct Entry
    {
        public readonly string File;
        public readonly long Offset, Length, StoredLength, OutputLength;
        public readonly byte Kind, Codec;
        public readonly byte[] Sha256;

        public Entry(string file, long offset, long length, byte kind)
            : this(file, offset, length, kind, CodecStore, length, length, null) { }

        public Entry(string file, long offset, long length, byte kind, byte codec, long storedLength, long outputLength, byte[] sha256)
        {
            File = file;
            Offset = offset;
            Length = length;
            Kind = kind;
            Codec = codec;
            StoredLength = storedLength;
            OutputLength = outputLength;
            Sha256 = sha256;
        }
    }

    private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
    private readonly Dictionary<string, FileStream> openStreams = new Dictionary<string, FileStream>(StringComparer.Ordinal);
    private readonly HashSet<string> mountedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> stampTokens = new List<string>();
    private readonly object streamGate = new object();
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
        Volatile.Write(ref warn, warning);
        if (string.IsNullOrEmpty(directory)) return;
        string[] files;
        try { files = Directory.GetFiles(directory, "*.bsa", SearchOption.AllDirectories); }
        catch (DirectoryNotFoundException) { return; }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            warn?.Invoke(directory + " could not be listed: " + e.Message);
            return;
        }
        Array.Sort(files, StringComparer.Ordinal);
        int containersBefore = Containers;
        foreach (string file in files)
        {
            if (!file.EndsWith(".bsa", StringComparison.OrdinalIgnoreCase)) continue;
            if (mountedFiles.Contains(CanonicalPath(file))) continue;
            FileStream stream = null;
            long fileLength;
            List<KeyValuePair<string, Entry>> read;
            try
            {
                stream = OpenReadStream(file);
                fileLength = stream.Length;
                read = ReadSlice(stream, file, 0, (ulong)fileLength, out string problem);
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
            int added = RegisterEntries(file, fileLength, read, updateStamp: false);
            RetainOrDisposeStream(file, stream, added > 0);
        }
        if (Containers != containersBefore)
            RebuildStamp();
    }

    // Mounts a single v1/v2 .bsa container appended as a 16-aligned PE overlay with a trailing BSAPACK1 footer.
    // Returns false silently when the file does not carry an overlay trailer.
    // Idempotent for already-mounted files (canonical path dedup).
    public bool MountOverlay(string file, Action<string> warning = null)
    {
        Volatile.Write(ref warn, warning);
        if (string.IsNullOrEmpty(file)) return false;
        if (mountedFiles.Contains(CanonicalPath(file))) return true;
        FileStream stream = null;
        try
        {
            stream = OpenReadStream(file);
            long fileLength = stream.Length;
            if (fileLength < HeaderBytes + OverlayTrailerBytes)
            {
                stream.Dispose();
                return false;
            }

            Span<byte> trailer = stackalloc byte[OverlayTrailerBytes];
            stream.Seek(fileLength - OverlayTrailerBytes, SeekOrigin.Begin);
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
            ulong payloadEnd = (ulong)fileLength - OverlayTrailerBytes;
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

            int added = RegisterEntries(file, fileLength, read, updateStamp: true);
            RetainOrDisposeStream(file, stream, added > 0);
            return true;
        }
        catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException)
        {
            stream?.Dispose();
            return false;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            stream?.Dispose();
            warn?.Invoke(file + " skipped: " + e.Message);
            return false;
        }
    }

    private int RegisterEntries(string file, long fileLength, List<KeyValuePair<string, Entry>> read, bool updateStamp)
    {
        mountedFiles.Add(CanonicalPath(file));
        Containers++;
        int sep = file.LastIndexOfAny(PathSeparators);
        string fileName = sep >= 0 ? file.Substring(sep + 1) : file;
        stampTokens.Add(fileName + ":" + fileLength + ":" + File.GetLastWriteTimeUtc(file).Ticks);
        if (updateStamp) RebuildStamp();

        if (read.Count > 0) entries.EnsureCapacity(entries.Count + read.Count);
        int added = 0;
        int duplicates = 0;
        string firstDuplicate = null;
        for (int i = 0; i < read.Count; i++)
        {
            KeyValuePair<string, Entry> entry = read[i];
            if (entries.TryAdd(entry.Key, entry.Value))
            {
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
        if (!TryGet(name, out Entry entry) || entry.Length <= 0 || entry.Length > maxBytes || entry.OutputLength <= 0 || entry.OutputLength > maxBytes)
            return null;
        try
        {
            if (entry.Codec == CodecStore)
            {
                var data = new byte[(int)entry.OutputLength];
                return ReadRawSlice(entry, data.AsSpan()) ? data : null;
            }

            if (entry.StoredLength <= StreamPoolReadCap && keepStreamsOpen)
            {
                byte[] packed = ArrayPool<byte>.Shared.Rent((int)entry.StoredLength);
                try
                {
                    Span<byte> slice = packed.AsSpan(0, (int)entry.StoredLength);
                    if (!ReadRawSlice(entry, slice)) return null;
                    using var inMs = new MemoryStream(packed, 0, (int)entry.StoredLength, writable: false);
                    using var outMs = new MemoryStream((int)entry.OutputLength);
                    DecodeStream(inMs, entry.Codec, entry.OutputLength, outMs);
                    return outMs.Length == entry.OutputLength ? outMs.ToArray() : null;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(packed);
                }
            }

            using FileStream fs = OpenReadStream(entry.File);
            using var sub = new SubStream(fs, entry.Offset, entry.StoredLength);
            using var decoded = new MemoryStream((int)entry.OutputLength);
            DecodeStream(sub, entry.Codec, entry.OutputLength, decoded);
            return decoded.Length == entry.OutputLength ? decoded.ToArray() : null;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ObjectDisposedException || e is InvalidDataException)
        {
            warn?.Invoke(name + ": " + e.Message);
            return null;
        }
    }

    // Streams an entry's decoded bytes straight to destPath with constant memory (reuses LzmaDecoder's bounded pool).
    // Safe for concurrent off-thread calls: opens a dedicated short-lived read-only FileStream and reads warn atomically.
    internal bool ExtractEntryToFile(Entry entry, string destPath, bool verifySha256 = true)
    {
        if (string.IsNullOrEmpty(entry.File) || string.IsNullOrEmpty(destPath) || entry.OutputLength < 0 || entry.StoredLength < 0)
            return false;

        Action<string> onWarn = Volatile.Read(ref warn);
        try
        {
            using (FileStream fs = OpenReadStream(entry.File))
            using (var sub = new SubStream(fs, entry.Offset, entry.StoredLength))
            using (var outFs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024))
            using (var hasher = verifySha256 && entry.Sha256 != null && entry.Sha256.Length == 32 ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null)
            using (var sink = new HashWriteStream(outFs, hasher))
            {
                DecodeStream(sub, entry.Codec, entry.OutputLength, sink);
                sink.Flush();
                if (sink.BytesWritten != entry.OutputLength)
                    throw new InvalidDataException("Decoded entry byte count mismatch.");
                if (hasher != null)
                {
                    byte[] digest = hasher.GetHashAndReset();
                    for (int i = 0; i < 32; i++)
                    {
                        if (digest[i] != entry.Sha256[i])
                            throw new InvalidDataException("Decoded entry SHA-256 mismatch.");
                    }
                }
            }
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ObjectDisposedException || e is InvalidDataException)
        {
            try
            {
                if (File.Exists(destPath)) File.Delete(destPath);
            }
            catch (Exception delErr) when (delErr is IOException || delErr is UnauthorizedAccessException)
            {
                onWarn?.Invoke("cleanup " + destPath + ": " + delErr.Message);
            }
            onWarn?.Invoke(destPath + ": " + e.Message);
            return false;
        }
    }

    private bool ReadRawSlice(Entry entry, Span<byte> dest)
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
                return Fill(cached, dest);
            }
        }

        using FileStream stream = OpenReadStream(entry.File);
        stream.Seek(entry.Offset, SeekOrigin.Begin);
        return Fill(stream, dest);
    }

    private static void DecodeStream(Stream input, byte codec, long outputLength, Stream output)
    {
        switch (codec)
        {
            case CodecStore:
                CopyExact(input, output, outputLength);
                return;
            case CodecDeflate:
            case CodecUnityUnwrappedDeflate:
                using (var ds = new DeflateStream(input, CompressionMode.Decompress, leaveOpen: true))
                    CopyExact(ds, output, outputLength);
                return;
            case CodecT16Deflate:
                DecodeT16Deflate(input, outputLength, output);
                return;
            case CodecLzma1:
            case CodecUnityUnwrappedLzma1:
                LzmaDecoder.Decode(input, output, outputLength);
                return;
            default:
                throw new InvalidDataException("Unsupported .bsa codec " + codec);
        }
    }

    private static void DecodeT16Deflate(Stream input, long outputLength, Stream output)
    {
        if (outputLength < 16 || outputLength > int.MaxValue || ((outputLength - 16) & 15L) != 0)
            throw new InvalidDataException("Invalid T16+Deflate output length.");
        int len = (int)outputLength;
        byte[] transposed = LzmaDecoder.RentBuffer(len);
        byte[] raw = null;
        try
        {
            using (var ds = new DeflateStream(input, CompressionMode.Decompress, leaveOpen: true))
            {
                if (!Fill(ds, transposed.AsSpan(0, len)))
                    throw new InvalidDataException("Truncated T16+Deflate stream.");
            }
            raw = LzmaDecoder.RentBuffer(len);
            Buffer.BlockCopy(transposed, 0, raw, 0, 16);
            int planes = (len - 16) >> 4;
            for (int p = 0; p < 16; p++)
            {
                int srcBase = 16 + p * planes;
                for (int i = 0; i < planes; i++)
                    raw[16 + (i << 4) + p] = transposed[srcBase + i];
            }
            output.Write(raw, 0, len);
        }
        finally
        {
            LzmaDecoder.ReturnBuffer(raw);
            LzmaDecoder.ReturnBuffer(transposed);
        }
    }

    private static void CopyExact(Stream input, Stream output, long expectedBytes)
    {
        byte[] buf = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long remaining = expectedBytes;
            while (remaining > 0)
            {
                int want = remaining < buf.Length ? (int)remaining : buf.Length;
                int n = input.Read(buf, 0, want);
                if (n <= 0) throw new InvalidDataException("Unexpected EOF while decoding .bsa entry.");
                output.Write(buf, 0, n);
                remaining -= n;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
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

    private void RebuildStamp()
    {
        stampTokens.Sort(StringComparer.Ordinal);
        var sb = new StringBuilder(stampTokens.Count * 40);
        for (int i = 0; i < stampTokens.Count; i++)
            sb.Append(stampTokens[i]).Append(';');
        Stamp = sb.ToString();
    }

    private static string CanonicalPath(string file)
    {
        try { return Path.GetFullPath(file); }
        catch (Exception e) when (e is ArgumentException || e is IOException || e is NotSupportedException || e is UnauthorizedAccessException)
        {
            return file;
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
        if (major != 1 && major != 2)
        {
            problem = "format " + major + " needs a newer mod build";
            return null;
        }
        ulong tocOffset = BitConverter.ToUInt64(header.Slice(8, 8));
        uint tocLength = BitConverter.ToUInt32(header.Slice(16, 4));
        uint count = BitConverter.ToUInt32(header.Slice(20, 4));
        uint tocUnpacked = major == 2 ? BitConverter.ToUInt32(header.Slice(24, 4)) : 0u;
        uint headerFlags = major == 2 ? BitConverter.ToUInt32(header.Slice(28, 4)) : 0u;
        if (major == 2 && (headerFlags != 0 || tocUnpacked > MaxUnpackedTocBytes))
        {
            problem = "unsupported .bsa v2 header flags or TOC size";
            return null;
        }
        // Checked by subtraction so a hostile tocOffset cannot wrap the sum.
        if (tocOffset < HeaderBytes || tocOffset > sliceLength || sliceLength - tocOffset != tocLength || tocLength > int.MaxValue)
        {
            problem = "table of contents does not match the file size (truncated download?)";
            return null;
        }

        int tocStoredBytes = (int)tocLength;
        if (tocStoredBytes == 0)
        {
            if (count == 0 && tocUnpacked == 0) { problem = null; return EmptyEntries; }
            problem = "corrupt table of contents";
            return null;
        }
        if (count == 0)
        {
            problem = null;
            return EmptyEntries;
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(tocStoredBytes);
        byte[] inflatedToc = null;
        try
        {
            stream.Seek(baseOffset + (long)tocOffset, SeekOrigin.Begin);
            problem = "corrupt table of contents";
            if (!Fill(stream, rented.AsSpan(0, tocStoredBytes))) return null;

            Span<byte> toc;
            if (tocUnpacked > 0)
            {
                inflatedToc = ArrayPool<byte>.Shared.Rent((int)tocUnpacked);
                try
                {
                    using var ms = new MemoryStream(rented, 0, tocStoredBytes, writable: false);
                    using var ds = new DeflateStream(ms, CompressionMode.Decompress);
                    if (!Fill(ds, inflatedToc.AsSpan(0, (int)tocUnpacked))) return null;
                }
                catch (InvalidDataException)
                {
                    return null;
                }
                toc = inflatedToc.AsSpan(0, (int)tocUnpacked);
            }
            else
            {
                toc = rented.AsSpan(0, tocStoredBytes);
            }

            int tocBytes = toc.Length;
            int minRecordBytes = major == 2 ? MinRecordBytesV2 : MinRecordBytesV1;
            int knownBytes = major == 2 ? KnownRecordBytesV2 : KnownRecordBytesV1;
            uint maxRecords = (uint)(tocBytes / minRecordBytes);
            if (count > maxRecords) return null;

            var read = new List<KeyValuePair<string, Entry>>((int)count);
            long at = 0;
            for (uint i = 0; i < count; i++)
            {
                if (at + 2 > tocBytes) return null;
                int recordLength = BitConverter.ToUInt16(toc.Slice((int)at, 2));
                long body = at + 2;
                if (recordLength < knownBytes || body + recordLength > tocBytes) return null;
                int bodyPos = (int)body;
                byte kind = toc[bodyPos];
                byte codec = major == 2 ? toc[bodyPos + 1] : CodecStore;
                if (codec > CodecUnityUnwrappedDeflate) return null;

                ulong offset = BitConverter.ToUInt64(toc.Slice(bodyPos + 2, 8));
                ulong logicalLength = BitConverter.ToUInt64(toc.Slice(bodyPos + 10, 8));
                byte[] sha = toc.Slice(bodyPos + 18, 32).ToArray();
                ulong storedLength = major == 2 ? BitConverter.ToUInt64(toc.Slice(bodyPos + 50, 8)) : logicalLength;
                ulong outputLength = major == 2 ? BitConverter.ToUInt64(toc.Slice(bodyPos + 58, 8)) : logicalLength;
                int nameLength = BitConverter.ToUInt16(toc.Slice(bodyPos + (major == 2 ? 66 : 50), 2));
                if (nameLength == 0 || knownBytes + nameLength > recordLength) return null;
                if (offset < HeaderBytes || offset > tocOffset || storedLength > tocOffset - offset)
                {
                    problem = "entry " + i + " lies outside the payload area";
                    return null;
                }
                if (logicalLength > long.MaxValue || storedLength > long.MaxValue || outputLength > long.MaxValue) return null;
                if (codec == CodecStore && (storedLength != outputLength || outputLength != logicalLength)) return null;
                if (codec == CodecT16Deflate && (outputLength < 16 || ((outputLength - 16) & 15UL) != 0)) return null;

                string name = Encoding.UTF8.GetString(toc.Slice(bodyPos + knownBytes, nameLength));
                read.Add(new KeyValuePair<string, Entry>(
                    name,
                    new Entry(file, baseOffset + (long)offset, (long)logicalLength, kind, codec, (long)storedLength, (long)outputLength, sha)));
                at = body + recordLength;
            }
            problem = null;
            return read;
        }
        finally
        {
            if (inflatedToc != null) ArrayPool<byte>.Shared.Return(inflatedToc);
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private sealed class SubStream : Stream
    {
        private readonly FileStream inner;
        private readonly long length;
        private long pos;

        public SubStream(FileStream inner, long offset, long length)
        {
            this.inner = inner;
            this.length = length;
            inner.Seek(offset, SeekOrigin.Begin);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            long left = length - pos;
            if (left <= 0 || count <= 0) return 0;
            int want = count < left ? count : (int)left;
            int read = inner.Read(buffer, offset, want);
            pos += read;
            return read;
        }
    }

    private sealed class HashWriteStream : Stream
    {
        private readonly Stream inner;
        private readonly IncrementalHash hasher;
        public long BytesWritten { get; private set; }

        public HashWriteStream(Stream inner, IncrementalHash hasher)
        {
            this.inner = inner;
            this.hasher = hasher;
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => BytesWritten;
        public override long Position { get => BytesWritten; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count <= 0) return;
            inner.Write(buffer, offset, count);
            hasher?.AppendData(buffer, offset, count);
            BytesWritten += count;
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
