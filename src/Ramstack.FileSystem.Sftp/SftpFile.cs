using System.Runtime.CompilerServices;

using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace Ramstack.FileSystem.Sftp;

/// <summary>
/// Represents an implementation of <see cref="VirtualFile"/> that maps to a file on an SFTP server.
/// </summary>
internal sealed class SftpFile : VirtualFile
{
    // Maps a stream opened for reading to the file it reads.
    private static readonly ConditionalWeakTable<Stream, SftpFile> s_sources = new ConditionalWeakTable<Stream, SftpFile>();

    private readonly SftpFileSystem _fs;

    /// <inheritdoc />
    public override IVirtualFileSystem FileSystem => _fs;

    /// <summary>
    /// Initializes a new instance of the <see cref="SftpFile"/> class.
    /// </summary>
    /// <param name="fileSystem">The file system associated with this file.</param>
    /// <param name="path">The path of the file.</param>
    /// <param name="properties">The properties of the file, if they are already known.</param>
    public SftpFile(SftpFileSystem fileSystem, string path, VirtualNodeProperties? properties = null) : base(path, properties) =>
        _fs = fileSystem;

    /// <summary>
    /// Creates the properties of a file from the specified attributes.
    /// </summary>
    /// <param name="attributes">The attributes of the file.</param>
    /// <returns>
    /// The properties of the file.
    /// </returns>
    internal static VirtualNodeProperties CreateProperties(SftpFileAttributes attributes) =>
        VirtualNodeProperties.CreateFileProperties(
            creationTime: default,
            lastAccessTime: attributes.LastAccessTimeUtc,
            lastWriteTime: attributes.LastWriteTimeUtc,
            // The size is negative when the server doesn't report it.
            length: Math.Max(attributes.Size, 0));

    /// <inheritdoc />
    protected override async ValueTask<VirtualNodeProperties?> GetPropertiesCoreAsync(CancellationToken cancellationToken)
    {
        var attributes = await _fs.GetAttributesAsync(FullName, cancellationToken).ConfigureAwait(false);

        return attributes is { IsDirectory: false }
            ? CreateProperties(attributes)
            : null;
    }

    /// <inheritdoc />
    protected override async ValueTask<Stream> OpenReadCoreAsync(CancellationToken cancellationToken)
    {
        var client = await _fs.GetClientAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var stream = await client
                .OpenAsync(FullName, FileMode.Open, FileAccess.Read, cancellationToken)
                .ConfigureAwait(false);

            s_sources.Add(stream, this);
            return stream;
        }
        catch (SftpPathNotFoundException e)
        {
            throw new FileNotFoundException($"Unable to find file '{FullName}'.", FullName, e);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask<Stream> OpenWriteCoreAsync(CancellationToken cancellationToken)
    {
        var client = await _fs.GetClientAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await client
                .OpenAsync(FullName, FileMode.Create, FileAccess.Write, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SftpPathNotFoundException)
        {
            // The parent directory is missing. It is created only after a failed attempt,
            // so that the common case doesn't pay for extra requests.
            await _fs.CreateDirectoryAsync(DirectoryName, cancellationToken).ConfigureAwait(false);

            return await client
                .OpenAsync(FullName, FileMode.Create, FileAccess.Write, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask WriteCoreAsync(Stream stream, bool overwrite, CancellationToken cancellationToken)
    {
        // The upload truncates the file before reading the stream, so the content would be lost if the stream
        // reads the same file. Without overwriting, the server rejects an existing file instead of truncating it.
        if (overwrite
            && s_sources.TryGetValue(stream, out var source)
            && (IsSameFile(source) || await MayBeSameFileAsync(source, cancellationToken).ConfigureAwait(false)))
        {
            await using var buffer = CreateTempFileStream();
            await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);

            buffer.Position = 0;
            await UploadAsync(buffer, overwrite, cancellationToken).ConfigureAwait(false);
            return;
        }

        await UploadAsync(stream, overwrite, cancellationToken).ConfigureAwait(false);

        static FileStream CreateTempFileStream()
        {
            const int BufferSize = 4096;
            const FileOptions Options = FileOptions.DeleteOnClose | FileOptions.Asynchronous;

            return new FileStream(Path.GetTempFileName(), FileMode.Open, FileAccess.ReadWrite, FileShare.None, BufferSize, Options);
        }
    }

    /// <inheritdoc />
    protected override bool IsSameFile(VirtualFile other)
    {
        return other is SftpFile file
            && FullName == file.FullName
            && _fs.IsSameServer(file._fs);
    }

    /// <summary>
    /// Asynchronously determines whether the specified file may be the same file on the server as this one.
    /// </summary>
    /// <remarks>
    /// Different paths can lead to the same file through links, and different host names to the same server.
    /// The protocol doesn't provide the identity of a file, so the attributes are compared instead:
    /// they are always equal for the same file, but can also be equal for different ones.
    /// </remarks>
    /// <param name="source">The file to compare with.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous operation, with a result of
    /// <see langword="false"/> if the files are different or this file doesn't exist;
    /// otherwise, <see langword="true"/>.
    /// </returns>
    private async ValueTask<bool> MayBeSameFileAsync(SftpFile source, CancellationToken cancellationToken)
    {
        var x = await _fs.GetAttributesAsync(FullName, cancellationToken).ConfigureAwait(false);
        if (x is null)
            return false;

        var y = await source._fs.GetAttributesAsync(source.FullName, cancellationToken).ConfigureAwait(false);

        // The source has been removed after it was opened, so the files can't be compared.
        if (y is null)
            return true;

        return x.Size == y.Size && x.LastWriteTimeUtc == y.LastWriteTimeUtc;
    }

    /// <summary>
    /// Asynchronously uploads the specified content to the file, creating the parent directory if it is missing.
    /// </summary>
    /// <param name="stream">The stream containing the content to upload.</param>
    /// <param name="overwrite"><see langword="true"/> to overwrite an existing file;
    /// <see langword="false"/> to throw an exception if the file already exists.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    private async ValueTask UploadAsync(Stream stream, bool overwrite, CancellationToken cancellationToken)
    {
        var client = await _fs.GetClientAsync(cancellationToken).ConfigureAwait(false);
        var position = stream.CanSeek ? stream.Position : 0;

        try
        {
            try
            {
                await client
                    .UploadFileAsync(stream, FullName, overwrite, uploadProgress: null, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (SftpPathNotFoundException)
            {
                // The parent directory is missing. The failed attempt hasn't read anything
                // from the stream yet, because the remote file is opened first.
                await _fs.CreateDirectoryAsync(DirectoryName, cancellationToken).ConfigureAwait(false);

                await client
                    .UploadFileAsync(stream, FullName, overwrite, uploadProgress: null, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (SftpException e) when (!overwrite && e.StatusCode is StatusCode.Failure && (!stream.CanSeek || stream.Position == position))
        {
            // The server reports an existing file as a generic failure, so its attributes are requested.
            // If the stream has been read, the file was created by this upload, which failed later.
            if (await _fs.GetAttributesAsync(FullName, cancellationToken).ConfigureAwait(false) is not { IsDirectory: false })
                throw;

            throw new IOException($"The file '{FullName}' already exists.", e);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask DeleteCoreAsync(CancellationToken cancellationToken)
    {
        var client = await _fs.GetClientAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await client.DeleteFileAsync(FullName, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpPathNotFoundException)
        {
            // The file being deleted may not exist.
            // This is a safe scenario and does not require further handling.
        }
    }
}
