using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace Ramstack.FileSystem.Sftp;

/// <summary>
/// Represents a file system implementation using an SFTP server.
/// </summary>
public sealed class SftpFileSystem : IVirtualFileSystem
{
    private readonly ISftpClient _client;
    private readonly SemaphoreSlim _connectionLock = new SemaphoreSlim(1, 1);

    /// <inheritdoc />
    public bool IsReadOnly { get; init; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SftpFileSystem"/> class using an existing SFTP client.
    /// </summary>
    /// <param name="client">The SFTP client instance. The file system connects it when needed
    /// and disposes it when the file system is disposed.</param>
    public SftpFileSystem(ISftpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SftpFileSystem"/> class using the specified connection information.
    /// </summary>
    /// <param name="connectionInfo">The connection information.</param>
    public SftpFileSystem(ConnectionInfo connectionInfo)
        : this(new SftpClient(connectionInfo))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SftpFileSystem"/> class using password authentication.
    /// </summary>
    /// <param name="host">The host name or address of the server.</param>
    /// <param name="port">The port of the server.</param>
    /// <param name="username">The name of the user.</param>
    /// <param name="password">The password of the user.</param>
    public SftpFileSystem(string host, int port, string username, string password)
        : this(new SftpClient(host, port, username, password))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SftpFileSystem"/> class using private key authentication.
    /// </summary>
    /// <param name="host">The host name or address of the server.</param>
    /// <param name="port">The port of the server.</param>
    /// <param name="username">The name of the user.</param>
    /// <param name="keyFiles">The private keys of the user.</param>
    public SftpFileSystem(string host, int port, string username, params IPrivateKeySource[] keyFiles)
        : this(new SftpClient(host, port, username, keyFiles))
    {
    }

    /// <inheritdoc />
    public VirtualFile GetFile(string path)
    {
        path = VirtualPath.Normalize(path);
        return new SftpFile(this, path);
    }

    /// <inheritdoc />
    public VirtualDirectory GetDirectory(string path)
    {
        path = VirtualPath.Normalize(path);
        return new SftpDirectory(this, path);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _client.Dispose();
        _connectionLock.Dispose();
    }

    /// <summary>
    /// Asynchronously returns the SFTP client, connecting it first if it is not connected.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous operation,
    /// with a result of the connected <see cref="ISftpClient"/>.
    /// </returns>
    internal ValueTask<ISftpClient> GetClientAsync(CancellationToken cancellationToken)
    {
        return _client.IsConnected
            ? new ValueTask<ISftpClient>(_client)
            : ConnectAsync(cancellationToken);

        async ValueTask<ISftpClient> ConnectAsync(CancellationToken token)
        {
            await _connectionLock.WaitAsync(token).ConfigureAwait(false);

            try
            {
                // Another caller may have connected the client while this one was waiting.
                if (!_client.IsConnected)
                    await _client.ConnectAsync(token).ConfigureAwait(false);
            }
            finally
            {
                _connectionLock.Release();
            }

            return _client;
        }
    }

    /// <summary>
    /// Determines whether this file system and the specified one connect to the same server as the same user.
    /// </summary>
    /// <param name="other">The file system to compare with.</param>
    /// <returns>
    /// <see langword="true"/> if both file systems connect to the same server as the same user;
    /// otherwise, <see langword="false"/>.
    /// </returns>
    internal bool IsSameServer(SftpFileSystem other)
    {
        if (_client == other._client)
            return true;

        var x = _client.ConnectionInfo;
        var y = other._client.ConnectionInfo;

        // The server may show different files to different users at the same path.
        return x.Port == y.Port
            && x.Username == y.Username
            && string.Equals(x.Host, y.Host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Asynchronously retrieves the attributes of the file or directory at the specified path.
    /// </summary>
    /// <param name="path">The path of the file or directory.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous operation,
    /// with a result of the attributes, or <see langword="null"/> if the path doesn't exist.
    /// </returns>
    internal async ValueTask<SftpFileAttributes?> GetAttributesAsync(string path, CancellationToken cancellationToken)
    {
        var client = await GetClientAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await client.GetAttributesAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpPathNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Asynchronously creates the directory at the specified path, including its missing parent directories.
    /// </summary>
    /// <param name="path">The path of the directory.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    internal async ValueTask CreateDirectoryAsync(string path, CancellationToken cancellationToken)
    {
        var client = await GetClientAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            try
            {
                await client.CreateDirectoryAsync(path, cancellationToken).ConfigureAwait(false);
            }
            catch (SftpPathNotFoundException) when (path != "/")
            {
                // The parent directory is missing. It is created only after a failed attempt,
                // so that the common case doesn't pay for extra requests.
                await CreateDirectoryAsync(VirtualPath.GetDirectoryName(path), cancellationToken).ConfigureAwait(false);
                await client.CreateDirectoryAsync(path, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (SftpException)
        {
            // The server reports an existing path as a generic failure, so the request succeeds
            // only if the path is a directory. This also covers the second attempt above,
            // which fails when a concurrent caller has created the directory in the meantime.
            if (await GetAttributesAsync(path, cancellationToken).ConfigureAwait(false) is not { IsDirectory: true })
                throw;
        }
    }
}
