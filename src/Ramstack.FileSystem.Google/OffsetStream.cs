namespace Ramstack.FileSystem.Google;

/// <summary>
/// Represents a read-only view of a seekable stream whose start is the position
/// that the underlying stream had when the view was created.
/// </summary>
/// <remarks>
/// Disposing the view doesn't dispose the underlying stream.
/// </remarks>
internal sealed class OffsetStream : Stream
{
    private readonly Stream _stream;
    private readonly long _offset;

    /// <inheritdoc />
    public override bool CanRead => true;

    /// <inheritdoc />
    public override bool CanSeek => true;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length => _stream.Length - _offset;

    /// <inheritdoc />
    public override long Position
    {
        get => _stream.Position - _offset;
        set => _stream.Position = value + _offset;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="OffsetStream"/> class.
    /// </summary>
    /// <param name="stream">The seekable <see cref="Stream"/> to read from its current position.</param>
    public OffsetStream(Stream stream)
    {
        _stream = stream;
        _offset = stream.Position;
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count) =>
        _stream.Read(buffer, offset, count);

    /// <inheritdoc />
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        _stream.ReadAsync(buffer, offset, count, cancellationToken);

    /// <inheritdoc />
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        _stream.ReadAsync(buffer, cancellationToken);

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin)
    {
        if (origin == SeekOrigin.Begin)
            offset += _offset;

        return _stream.Seek(offset, origin) - _offset;
    }

    /// <inheritdoc />
    public override void Flush()
    {
    }

    /// <inheritdoc />
    public override void SetLength(long value) =>
        throw new NotSupportedException();

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();
}
