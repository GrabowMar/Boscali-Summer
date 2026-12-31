// Minimal netstandard2.1 adaptation of Cysharp/ZString (MIT License).
// Upstream: https://github.com/Cysharp/ZString
// Tag: 2.6.0, Commit: 3156134075b89a162fe95350a2e92a4c85ccca59
// Copyright (c) 2020 Cysharp, Inc.
// Pure C# ArrayPool<char>-backed implementation; zero external NuGet / Unsafe package deps.
#pragma warning disable

using System;
using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Cysharp.Text
{
    public static class ZString
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Utf16ValueStringBuilder CreateStringBuilder()
        {
            return new Utf16ValueStringBuilder(false);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Utf16ValueStringBuilder CreateStringBuilder(bool notNested)
        {
            return new Utf16ValueStringBuilder(notNested);
        }
    }

    public struct Utf16ValueStringBuilder : IDisposable
    {
        private const int DefaultBufferSize = 1024;
        private const int ThreadStaticBufferSize = 31111;
        private const int MaxArrayLength = 0x7FEFFFFF;

        [ThreadStatic]
        private static char[] scratchBuffer;

        [ThreadStatic]
        private static bool scratchBufferUsed;

        private char[] buffer;
        private int index;
        private bool holdsScratch;

        public Utf16ValueStringBuilder(bool notNested)
        {
            index = 0;
            if (notNested)
            {
                if (scratchBufferUsed)
                {
                    ThrowNestedException();
                }

                char[] scratch = scratchBuffer;
                if (scratch == null)
                {
                    scratch = new char[ThreadStaticBufferSize];
                    scratchBuffer = scratch;
                }

                scratchBufferUsed = true;
                holdsScratch = true;
                buffer = scratch;
            }
            else
            {
                holdsScratch = false;
                buffer = ArrayPool<char>.Shared.Rent(DefaultBufferSize);
            }
        }

        public readonly int Length => index;

        public readonly int Capacity => buffer != null ? buffer.Length : 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly ReadOnlySpan<char> AsSpan()
        {
            return buffer != null ? new ReadOnlySpan<char>(buffer, 0, index) : ReadOnlySpan<char>.Empty;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly ReadOnlyMemory<char> AsMemory()
        {
            return buffer != null ? new ReadOnlyMemory<char>(buffer, 0, index) : ReadOnlyMemory<char>.Empty;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly ArraySegment<char> AsArraySegment()
        {
            return buffer != null
                ? new ArraySegment<char>(buffer, 0, index)
                : new ArraySegment<char>(Array.Empty<char>(), 0, 0);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Clear()
        {
            index = 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void EnsureCapacity(int sizeHint)
        {
            if (sizeHint < 0)
            {
                ThrowNegativeSizeHint(sizeHint);
            }

            if (buffer == null || sizeHint > buffer.Length - index)
            {
                Grow(sizeHint);
            }
        }

        public readonly bool TryCopyTo(Span<char> destination, out int charsWritten)
        {
            if (destination.Length < index)
            {
                charsWritten = 0;
                return false;
            }

            if (index > 0 && buffer != null)
            {
                buffer.AsSpan(0, index).CopyTo(destination);
            }

            charsWritten = index;
            return true;
        }

        public readonly void CopyTo(StringBuilder destination)
        {
            if (destination == null || index == 0 || buffer == null) return;
            destination.Append(buffer, 0, index);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(char value)
        {
            EnsureCapacity(1);
            buffer[index++] = value;
        }

        public void Append(char value, int repeatCount)
        {
            if (repeatCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(repeatCount));
            }
            if (repeatCount == 0) return;

            EnsureCapacity(repeatCount);
            buffer.AsSpan(index, repeatCount).Fill(value);
            index += repeatCount;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            int len = value.Length;
            EnsureCapacity(len);
            value.AsSpan().CopyTo(buffer.AsSpan(index, len));
            index += len;
        }

        public void Append(string value, int startIndex, int count)
        {
            if (value == null) return;
            if (startIndex < 0 || count < 0 || count > value.Length - startIndex)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }
            if (count == 0) return;

            EnsureCapacity(count);
            value.AsSpan(startIndex, count).CopyTo(buffer.AsSpan(index, count));
            index += count;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(ReadOnlySpan<char> value)
        {
            int len = value.Length;
            if (len == 0) return;
            EnsureCapacity(len);
            value.CopyTo(buffer.AsSpan(index, len));
            index += len;
        }

        public void Append(char[] value, int startIndex, int count)
        {
            if (value == null) return;
            if (startIndex < 0 || count < 0 || count > value.Length - startIndex)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }
            if (count == 0) return;

            EnsureCapacity(count);
            Array.Copy(value, startIndex, buffer, index, count);
            index += count;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(bool value)
        {
            Append(value ? "True" : "False");
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(int value)
        {
            Append(value, ReadOnlySpan<char>.Empty);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(int value, string format)
        {
            Append(value, format == null ? ReadOnlySpan<char>.Empty : format.AsSpan());
        }

        public void Append(int value, ReadOnlySpan<char> format)
        {
            EnsureCapacity(16);
            int written;
            while (!value.TryFormat(buffer.AsSpan(index), out written, format, CultureInfo.InvariantCulture))
            {
                GrowForRetry();
            }
            index += written;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(uint value)
        {
            Append(value, ReadOnlySpan<char>.Empty);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(uint value, string format)
        {
            Append(value, format == null ? ReadOnlySpan<char>.Empty : format.AsSpan());
        }

        public void Append(uint value, ReadOnlySpan<char> format)
        {
            EnsureCapacity(16);
            int written;
            while (!value.TryFormat(buffer.AsSpan(index), out written, format, CultureInfo.InvariantCulture))
            {
                GrowForRetry();
            }
            index += written;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(long value)
        {
            Append(value, ReadOnlySpan<char>.Empty);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(long value, string format)
        {
            Append(value, format == null ? ReadOnlySpan<char>.Empty : format.AsSpan());
        }

        public void Append(long value, ReadOnlySpan<char> format)
        {
            EnsureCapacity(24);
            int written;
            while (!value.TryFormat(buffer.AsSpan(index), out written, format, CultureInfo.InvariantCulture))
            {
                GrowForRetry();
            }
            index += written;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(ulong value)
        {
            Append(value, ReadOnlySpan<char>.Empty);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(ulong value, string format)
        {
            Append(value, format == null ? ReadOnlySpan<char>.Empty : format.AsSpan());
        }

        public void Append(ulong value, ReadOnlySpan<char> format)
        {
            EnsureCapacity(24);
            int written;
            while (!value.TryFormat(buffer.AsSpan(index), out written, format, CultureInfo.InvariantCulture))
            {
                GrowForRetry();
            }
            index += written;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(float value)
        {
            Append(value, ReadOnlySpan<char>.Empty);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(float value, string format)
        {
            Append(value, format == null ? ReadOnlySpan<char>.Empty : format.AsSpan());
        }

        public void Append(float value, ReadOnlySpan<char> format)
        {
            EnsureCapacity(32);
            int written;
            while (!value.TryFormat(buffer.AsSpan(index), out written, format, CultureInfo.InvariantCulture))
            {
                GrowForRetry();
            }
            index += written;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(double value)
        {
            Append(value, ReadOnlySpan<char>.Empty);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Append(double value, string format)
        {
            Append(value, format == null ? ReadOnlySpan<char>.Empty : format.AsSpan());
        }

        public void Append(double value, ReadOnlySpan<char> format)
        {
            EnsureCapacity(32);
            int written;
            while (!value.TryFormat(buffer.AsSpan(index), out written, format, CultureInfo.InvariantCulture))
            {
                GrowForRetry();
            }
            index += written;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void AppendLine()
        {
            Append(Environment.NewLine);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void AppendLine(string value)
        {
            Append(value);
            Append(Environment.NewLine);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void AppendLine(ReadOnlySpan<char> value)
        {
            Append(value);
            Append(Environment.NewLine);
        }

        public readonly override string ToString()
        {
            if (index == 0 || buffer == null) return string.Empty;
            return new string(buffer, 0, index);
        }

        public void Dispose()
        {
            char[] toReturn = buffer;
            buffer = null;
            index = 0;

            if (toReturn != null && !ReferenceEquals(toReturn, scratchBuffer))
            {
                ArrayPool<char>.Shared.Return(toReturn);
            }

            if (holdsScratch)
            {
                holdsScratch = false;
                scratchBufferUsed = false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void GrowForRetry()
        {
            int currentLen = buffer != null ? buffer.Length : 0;
            if (currentLen >= MaxArrayLength)
            {
                throw new OutOfMemoryException("Utf16ValueStringBuilder buffer exceeded maximum array length.");
            }
            int remaining = currentLen - index;
            Grow(remaining + 1);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Grow(int sizeHint)
        {
            char[] oldBuf = buffer;
            int currentLen = oldBuf != null ? oldBuf.Length : 0;
            long required = (long)index + sizeHint;
            if (required > MaxArrayLength)
            {
                throw new OutOfMemoryException("Utf16ValueStringBuilder buffer exceeded maximum array length.");
            }

            long doubled = (long)currentLen * 2L;
            long target = System.Math.Max((long)DefaultBufferSize, System.Math.Max(doubled, required));
            int newSize = (int)System.Math.Min((long)MaxArrayLength, target);

            char[] newBuf = ArrayPool<char>.Shared.Rent(newSize);
            if (oldBuf != null && index > 0)
            {
                Array.Copy(oldBuf, 0, newBuf, 0, index);
            }

            buffer = newBuf;
            if (oldBuf != null && !ReferenceEquals(oldBuf, scratchBuffer))
            {
                ArrayPool<char>.Shared.Return(oldBuf);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowNestedException()
        {
            throw new InvalidOperationException("Cannot nest ZString.CreateStringBuilder(notNested: true) on the same thread.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowNegativeSizeHint(int sizeHint)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeHint), sizeHint, "Size hint must be non-negative.");
        }
    }
}

#pragma warning restore
