using SampleVault.Application.Abstractions;
using SampleVault.Domain.Enums;

namespace SampleVault.Infrastructure.Compression;

public sealed class NoOpSampleCompressor : ISampleCompressor
{
    private const int StreamBufferSize = 64 * 1024;

    public CompressionAlgorithm Algorithm => CompressionAlgorithm.None;

    public byte[] Compress(ReadOnlySpan<byte> source) => source.ToArray();

    public byte[] Decompress(ReadOnlySpan<byte> compressed) => compressed.ToArray();

    public Task CompressAsync(Stream source, Stream destination, CancellationToken cancellationToken = default) =>
        source.CopyToAsync(destination, StreamBufferSize, cancellationToken);

    public Stream CreateDecompressionStream(Stream compressedStream, bool leaveOpen = false) =>
        leaveOpen ? new NonClosingStreamWrapper(compressedStream) : compressedStream;

    private sealed class NonClosingStreamWrapper(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
