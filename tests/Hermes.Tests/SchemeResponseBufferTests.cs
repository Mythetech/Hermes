// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.InteropServices;
using Hermes.Infrastructure;
using Xunit;

namespace Hermes.Tests;

public sealed class SchemeResponseBufferTests
{
    [Fact]
    public void Copy_SeekableStream_ReturnsItsBytes()
    {
        var content = Bytes(5000);

        var copied = CopyAndFree(new MemoryStream(content));

        Assert.Equal(content, copied);
    }

    [Fact]
    public void Copy_SeekableStreamPartlyRead_ReturnsTheRest()
    {
        var content = Bytes(1000);
        var stream = new MemoryStream(content) { Position = 400 };

        var copied = CopyAndFree(stream);

        Assert.Equal(content[400..], copied);
    }

    [Fact]
    public void Copy_NonSeekableStream_ReturnsEveryByte()
    {
        var content = Bytes(300_000);

        var copied = CopyAndFree(new ForwardOnlyStream(new MemoryStream(content), maxRead: 7000));

        Assert.Equal(content, copied);
    }

    [Fact]
    public void Copy_StreamShorterThanItsLength_ReturnsWhatItRead()
    {
        var content = Bytes(600);

        var copied = CopyAndFree(new OverstatedLengthStream(content, reportedLength: 1000));

        Assert.Equal(content, copied);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Copy_EmptyStream_ReturnsABufferOfLengthZero(bool seekable)
    {
        Stream stream = seekable ? new MemoryStream() : new ForwardOnlyStream(new MemoryStream(), maxRead: 10);

        var buffer = SchemeResponseBuffer.Copy(stream, out var length);
        try
        {
            Assert.NotEqual(IntPtr.Zero, buffer);
            Assert.Equal(0, length);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static byte[] CopyAndFree(Stream stream)
    {
        var buffer = SchemeResponseBuffer.Copy(stream, out var length);
        try
        {
            var bytes = new byte[length];
            Marshal.Copy(buffer, bytes, 0, length);
            return bytes;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static byte[] Bytes(int count)
    {
        var bytes = new byte[count];
        new Random(count).NextBytes(bytes);
        return bytes;
    }

    private sealed class ForwardOnlyStream(Stream inner, int maxRead) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, maxRead));
        public override int Read(Span<byte> buffer) => inner.Read(buffer[..Math.Min(buffer.Length, maxRead)]);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class OverstatedLengthStream(byte[] content, long reportedLength) : Stream
    {
        private readonly MemoryStream _inner = new(content);

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => reportedLength;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => _inner.Read(buffer);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
