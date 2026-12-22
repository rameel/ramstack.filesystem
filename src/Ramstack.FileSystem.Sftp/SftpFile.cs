using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace Ramstack.FileSystem.Sftp;

/// <summary>
/// Represents an implementation of <see cref="VirtualFile"/> that maps to a file on an SFTP server.
/// </summary>
internal sealed class SftpFile : VirtualFile
{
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

        return await client
            .OpenAsync(FullName, FileMode.Open, FileAccess.Read, cancellationToken)
            .ConfigureAwait(false);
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
        var client = await _fs.GetClientAsync(cancellationToken).ConfigureAwait(false);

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
