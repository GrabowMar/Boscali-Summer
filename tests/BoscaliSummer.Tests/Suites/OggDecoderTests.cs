using System;
using System.Threading.Tasks;
using Hebron.Runtime;
using StbVorbisSharp;

namespace BoscaliSummer.Tests.Suites;

internal static unsafe class OggDecoderTests
{
    // 0.25s 440 Hz mono sine wave at 22050 Hz, encoded locally with libvorbis (3,780 bytes).
    private const string ValidSineOggBase64 =
        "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";

    private const int MaxChannels = 8;
    private const int MinSampleRate = 4000;
    private const int MaxSampleRate = 96000;

    public static void Run()
    {
        TestRunner.BeginSuite("OggDecoder (StbVorbisSharp)");

        byte[] validOgg = Convert.FromBase64String(ValidSineOggBase64);

        TestRunner.Run("Decodes valid Ogg Vorbis sine payload to finite non-zero float PCM without native leaks", () =>
        {
            int allocsBefore = StbVorbis.NativeAllocations;
            bool ok = TryDecode(validOgg, out float[] samples, out int sampleRate, out int channels);
            int allocsAfter = StbVorbis.NativeAllocations;

            TestRunner.Assert(ok, "valid Ogg Vorbis decodes");
            TestRunner.AssertEqual(22050, sampleRate, "sample rate");
            TestRunner.AssertEqual(1, channels, "channel count");
            TestRunner.Assert(samples != null && samples.Length >= 4000 && samples.Length <= 7000,
                "expected ~5512 decoded mono frames, got " + (samples?.Length ?? 0));

            double energy = 0.0;
            for (int i = 0; i < samples.Length; i++)
            {
                float s = samples[i];
                TestRunner.Assert(float.IsFinite(s) && Math.Abs(s) <= 1.5f, "finite bounded sample at " + i);
                energy += s * s;
            }
            double rms = Math.Sqrt(energy / samples.Length);
            TestRunner.Assert(rms > 0.01, "expected audible sine RMS, got " + rms.ToString("F4"));
            TestRunner.AssertEqual(allocsBefore, allocsAfter, "zero native heap leaks");
        });

        TestRunner.Run("Seek and seek_start reproduce identical initial frames", () =>
        {
            int allocsBefore = StbVorbis.NativeAllocations;
            StbVorbis.stb_vorbis vorbis = null;
            try
            {
                fixed (byte* src = validOgg)
                {
                    int err = 0;
                    vorbis = StbVorbis.stb_vorbis_open_memory(src, validOgg.Length, &err);
                    TestRunner.Assert(vorbis != null && err == 0, "open succeeds");

                    var first = new float[256];
                    var second = new float[256];
                    int got1;
                    fixed (float* dst = first)
                        got1 = StbVorbis.stb_vorbis_get_samples_float_interleaved(vorbis, 1, dst, first.Length);
                    TestRunner.AssertEqual(256, got1, "first read count");

                    TestRunner.Assert(StbVorbis.stb_vorbis_seek_start(vorbis) != 0, "seek_start succeeds");
                    int got2;
                    fixed (float* dst = second)
                        got2 = StbVorbis.stb_vorbis_get_samples_float_interleaved(vorbis, 1, dst, second.Length);
                    TestRunner.AssertEqual(256, got2, "second read count");

                    float maxDiff = 0f;
                    for (int i = 0; i < 256; i++)
                    {
                        float d = Math.Abs(first[i] - second[i]);
                        if (d > maxDiff) maxDiff = d;
                    }
                    TestRunner.Assert(maxDiff < 1e-4f, "seek_start matches initial samples (maxDiff=" + maxDiff + ")");

                    TestRunner.Assert(StbVorbis.stb_vorbis_seek(vorbis, 1024) != 0, "seek(1024) succeeds");
                }
            }
            finally
            {
                if (vorbis != null) StbVorbis.stb_vorbis_close(vorbis);
            }
            TestRunner.AssertEqual(allocsBefore, StbVorbis.NativeAllocations, "zero native leaks after seeking");
        });

        TestRunner.Run("Rejects null, empty, too-short, wrong-magic, truncated, and corrupted payloads cleanly", () =>
        {
            int allocsBefore = StbVorbis.NativeAllocations;

            TestRunner.Assert(!TryDecode(null, out _, out _, out _), "rejects null");
            TestRunner.Assert(!TryDecode(Array.Empty<byte>(), out _, out _, out _), "rejects empty");
            TestRunner.Assert(!TryDecode(new byte[12], out _, out _, out _), "rejects short zeros");

            byte[] riff = { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'A', (byte)'V', (byte)'E' };
            TestRunner.Assert(!TryDecode(riff, out _, out _, out _), "rejects RIFF/WAVE");

            var fakeOgg = new byte[64];
            fakeOgg[0] = 0x4F;
            fakeOgg[1] = 0x67;
            fakeOgg[2] = 0x67;
            fakeOgg[3] = 0x53;
            TestRunner.Assert(!TryDecode(fakeOgg, out _, out _, out _), "rejects bogus OggS header");

            int[] cuts = { 16, 64, 256, 1024 };
            foreach (int cut in cuts)
            {
                var truncated = new byte[cut];
                Array.Copy(validOgg, truncated, cut);
                TestRunner.Assert(!TryDecode(truncated, out _, out _, out _, requireCleanEofCheck: true),
                    "rejects truncated header/stream of " + cut + " bytes");
            }

            var corruptHeader = (byte[])validOgg.Clone();
            corruptHeader[30] ^= 0xFF;
            TestRunner.Assert(!TryDecode(corruptHeader, out _, out _, out _), "rejects corrupted Vorbis ID header");

            var corruptVersion = (byte[])validOgg.Clone();
            corruptVersion[4] = 1;
            TestRunner.Assert(!TryDecode(corruptVersion, out _, out _, out _), "rejects invalid Ogg structure version");

            TestRunner.AssertEqual(allocsBefore, StbVorbis.NativeAllocations, "zero native leaks across error paths");
        });

        TestRunner.Run("Enforces sample cap and CRuntime allocation bounds against oversized/malformed requests", () =>
        {
            int allocsBefore = StbVorbis.NativeAllocations;
            TestRunner.Assert(!TryDecode(validOgg, out _, out _, out _, maxDecodedSamples: 512),
                "rejects stream exceeding maxDecodedSamples cap");
            TestRunner.Assert(CRuntime.malloc(-1L) == null, "CRuntime.malloc rejects negative size");
            TestRunner.Assert(CRuntime.malloc(0L) == null, "CRuntime.malloc rejects zero size");
            TestRunner.Assert(CRuntime.malloc(512L * 1024L * 1024L) == null, "CRuntime.malloc rejects >256 MiB");
            TestRunner.AssertEqual(allocsBefore, StbVorbis.NativeAllocations, "zero native leaks after cap rejection");
        });

        TestRunner.Run("Concurrent background decodes stay race-free and leak-free", () =>
        {
            int allocsBefore = StbVorbis.NativeAllocations;
            TestRunner.Assert(TryDecode(validOgg, out float[] reference, out _, out _), "reference decode");

            var jobs = new Task<(bool Ok, int SampleRate, int Channels, float[] Pcm)>[4];
            for (int t = 0; t < jobs.Length; t++)
            {
                jobs[t] = Task.Run(() =>
                {
                    bool ok = TryDecode(validOgg, out float[] pcm, out int sr, out int ch);
                    return (ok, sr, ch, pcm);
                });
            }
            Task.WaitAll(jobs);

            for (int t = 0; t < jobs.Length; t++)
            {
                var r = jobs[t].Result;
                TestRunner.Assert(r.Ok, "worker decode " + t);
                TestRunner.AssertEqual(22050, r.SampleRate, "worker sample rate " + t);
                TestRunner.AssertEqual(1, r.Channels, "worker channels " + t);
                TestRunner.AssertEqual(reference.Length, r.Pcm.Length, "worker sample count parity " + t);
                for (int i = 0; i < reference.Length; i++)
                    TestRunner.AssertEqual(reference[i], r.Pcm[i], "worker sample bit parity at " + i);
            }
            TestRunner.AssertEqual(allocsBefore, StbVorbis.NativeAllocations, "zero native leaks after parallel decode");
        });
    }

    private static bool TryDecode(
        byte[] raw,
        out float[] samples,
        out int sampleRate,
        out int channels,
        int maxDecodedSamples = 48_000 * 2 * 300,
        bool requireCleanEofCheck = false)
    {
        samples = null;
        sampleRate = 0;
        channels = 0;
        if (raw == null || raw.Length < 28 || maxDecodedSamples <= 0) return false;
        if (raw[0] != 0x4F || raw[1] != 0x67 || raw[2] != 0x67 || raw[3] != 0x53) return false;

        StbVorbis.stb_vorbis vorbis = null;
        try
        {
            fixed (byte* src = raw)
            {
                int err = 0;
                vorbis = StbVorbis.stb_vorbis_open_memory(src, raw.Length, &err);
                if (vorbis == null || err != 0) return false;

                StbVorbis.stb_vorbis_info info = StbVorbis.stb_vorbis_get_info(vorbis);
                if (info.channels < 1 || info.channels > MaxChannels ||
                    info.sample_rate < MinSampleRate || info.sample_rate > MaxSampleRate)
                    return false;

                uint estFrames = StbVorbis.stb_vorbis_stream_length_in_samples(vorbis);
                if (requireCleanEofCheck && estFrames == 0) return false;
                if (estFrames > 0 && (ulong)estFrames * (ulong)info.channels > (ulong)maxDecodedSamples)
                    return false;

                int ch = info.channels;
                int cap = (int)Math.Min(maxDecodedSamples, Math.Max(ch * 4096L, estFrames > 0 ? (long)estFrames * ch : ch * 4096L));
                float[] pcm = new float[cap];
                int total = 0;
                float* probe = stackalloc float[MaxChannels];

                while (true)
                {
                    int remaining = pcm.Length - total;
                    if (remaining < ch)
                    {
                        if (StbVorbis.stb_vorbis_get_samples_float_interleaved(vorbis, ch, probe, ch) <= 0) break;
                        if (total > maxDecodedSamples - ch) return false;
                        Array.Resize(ref pcm, (int)Math.Min(maxDecodedSamples, Math.Max((long)pcm.Length * 2L, total + ch * 4096L)));
                        for (int i = 0; i < ch; i++) pcm[total + i] = probe[i];
                        total += ch;
                        continue;
                    }
                    int got;
                    fixed (float* dst = pcm)
                        got = StbVorbis.stb_vorbis_get_samples_float_interleaved(vorbis, ch, dst + total, remaining);
                    if (got <= 0) break;
                    total += got * ch;
                }

                if (total <= 0) return false;
                if (total != pcm.Length) Array.Resize(ref pcm, total);
                samples = pcm;
                sampleRate = (int)info.sample_rate;
                channels = ch;
                return true;
            }
        }
        finally
        {
            if (vorbis != null) StbVorbis.stb_vorbis_close(vorbis);
        }
    }
}
