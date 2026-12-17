// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.InteropServices;

namespace Hermes.Infrastructure;

/// <summary>
/// Copies a custom scheme response into one native buffer, which the macOS and Linux native layers take over and free.
/// </summary>
internal static class SchemeResponseBuffer
{
    private const int UnknownLengthCapacity = 64 * 1024;

    /// <summary>
    /// Reads the rest of <paramref name="content"/> into memory from <see cref="Marshal.AllocHGlobal(int)"/>.
    /// The buffer is never null, even for empty content, because null is how the native side answers 404.
    /// </summary>
    public static unsafe IntPtr Copy(Stream content, out int length)
    {
        var knownLength = content.CanSeek ? checked((int)Math.Max(content.Length - content.Position, 0)) : -1;
        var capacity = knownLength >= 0 ? Math.Max(knownLength, 1) : UnknownLengthCapacity;
        var buffer = Marshal.AllocHGlobal(capacity);
        length = 0;

        try
        {
            while (true)
            {
                if (length == capacity)
                {
                    if (knownLength >= 0)
                        break;

                    capacity = checked(capacity * 2);
                    buffer = Marshal.ReAllocHGlobal(buffer, capacity);
                }

                var read = content.Read(new Span<byte>((byte*)buffer + length, capacity - length));
                if (read == 0)
                    break;

                length += read;
            }

            return buffer;
        }
        catch
        {
            Marshal.FreeHGlobal(buffer);
            throw;
        }
    }
}
