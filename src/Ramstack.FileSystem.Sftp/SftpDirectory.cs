using System.Runtime.CompilerServices;

using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace Ramstack.FileSystem.Sftp;

/// <summary>
/// Represents an implementation of <see cref="VirtualDirectory"/> that maps to a directory on an SFTP server.
/// </summary>
internal sealed class SftpDirectory : VirtualDirectory
{
    private readonly SftpFileSystem _fs;

    /// <inheritdoc />
    public override IVirtualFileSystem FileSystem => _fs;

    /// <summary>
    /// Initializes a new instance of the <see cref="SftpDirectory"/> class.
    /// </summary>
    /// <param name="fileSystem">The file system associated with this directory.</param>
    /// <param name="path">The path of the directory.</param>
    /// <param name="properties">The properties of the directory, if they are already known.</param>
    public SftpDirectory(SftpFileSystem fileSystem, string path, VirtualNodeProperties? properties = null) : base(path, properties) =>
        _fs = fileSystem;

    /// <inheritdoc />
    protected override async ValueTask<VirtualNodeProperties?> GetPropertiesCoreAsync(CancellationToken cancellationToken)
    {
        var attributes = await _fs.GetAttributesAsync(FullName, cancellationToken).ConfigureAwait(false);

        return attributes is { IsDirectory: true }
            ? CreateProperties(attributes)
            : null;
    }

    /// <inheritdoc />
    protected override ValueTask CreateCoreAsync(CancellationToken cancellationToken) =>
        _fs.CreateDirectoryAsync(FullName, cancellationToken);

    /// <inheritdoc />
    protected override async ValueTask DeleteCoreAsync(CancellationToken cancellationToken)
    {
        var client = await _fs.GetClientAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await DeleteContentAsync(client, FullName, cancellationToken).ConfigureAwait(false);
            await client.DeleteDirectoryAsync(FullName, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpPathNotFoundException)
        {
            // The directory being deleted may not exist, or another caller may have deleted it in the meantime.
            // This is a safe scenario and does not require further handling.
        }
    }

    /// <inheritdoc />
    protected override async IAsyncEnumerable<VirtualNode> GetFileNodesCoreAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var client = await _fs.GetClientAsync(cancellationToken).ConfigureAwait(false);

        var enumerator = client
            .ListDirectoryAsync(FullName, cancellationToken)
            .ConfigureAwait(false)
            .GetAsyncEnumerator();

        await using (enumerator)
        {
            while (true)
            {
                ISftpFile entry;

                try
                {
                    if (!await enumerator.MoveNextAsync())
                        break;

                    entry = enumerator.Current;
                }
                catch (SftpPathNotFoundException)
                {
                    // The directory being enumerated may not exist.
                    break;
                }

                if (entry.Name is "." or "..")
                    continue;

                var path = VirtualPath.Join(FullName, entry.Name);
                var attributes = entry.Attributes;

                // The listing describes a symbolic link itself, so the link target is requested separately.
                // A broken link has no attributes and is returned as a file that doesn't exist.
                if (attributes.IsSymbolicLink)
                    attributes = await _fs.GetAttributesAsync(path, cancellationToken).ConfigureAwait(false);

                yield return attributes switch
                {
                    null => new SftpFile(_fs, path),
                    { IsDirectory: true } => new SftpDirectory(_fs, path, CreateProperties(attributes)),
                    _ => new SftpFile(_fs, path, SftpFile.CreateProperties(attributes))
                };
            }
        }
    }

    /// <summary>
    /// Creates the properties of a directory from the specified attributes.
    /// </summary>
    /// <param name="attributes">The attributes of the directory.</param>
    /// <returns>
    /// The properties of the directory.
    /// </returns>
    private static VirtualNodeProperties CreateProperties(SftpFileAttributes attributes) =>
        VirtualNodeProperties.CreateDirectoryProperties(
            creationTime: default,
            lastAccessTime: attributes.LastAccessTimeUtc,
            lastWriteTime: attributes.LastWriteTimeUtc);

    /// <summary>
    /// Asynchronously deletes all files and subdirectories of the directory at the specified path.
    /// </summary>
    /// <param name="client">The SFTP client.</param>
    /// <param name="path">The path of the directory.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    private static async ValueTask DeleteContentAsync(ISftpClient client, string path, CancellationToken cancellationToken)
    {
        // The entries are collected first, so that the directory isn't modified while it is being listed
        // and no directory handle stays open on the server during the recursion.
        var entries = new List<ISftpFile>();

        await foreach (var entry in client.ListDirectoryAsync(path, cancellationToken).ConfigureAwait(false))
            if (entry.Name is not ("." or ".."))
                entries.Add(entry);

        foreach (var entry in entries)
        {
            try
            {
                if (entry.IsDirectory)
                    await DeleteContentAsync(client, entry.FullName, cancellationToken).ConfigureAwait(false);

                //
                // The entry must be deleted through ISftpFile, which sends the listed path as is.
                // The deletion methods of ISftpClient resolve symbolic links in the path first,
                // so they would delete the target of a link, possibly outside this directory,
                // instead of the link itself.
                //
                await entry.DeleteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (SftpPathNotFoundException)
            {
                // Another caller may have deleted the entry after it was listed.
                // The remaining entries still have to be deleted.
            }
        }
    }
}
