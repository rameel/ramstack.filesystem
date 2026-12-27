namespace Ramstack.FileSystem;

/// <summary>
/// Represents a virtual file within a specified file system.
/// </summary>
[DebuggerDisplay("{FullName,nq}")]
public abstract class VirtualFile : VirtualNode
{
    /// <summary>
    /// Gets the full path of the directory containing this file.
    /// </summary>
    public string DirectoryName => VirtualPath.GetDirectoryName(FullName);

    /// <summary>
    /// Gets a <see cref="VirtualDirectory"/> instance representing the parent directory of this file.
    /// </summary>
    public VirtualDirectory Directory => FileSystem.GetDirectory(DirectoryName);

    /// <summary>
    /// Initializes a new instance of the <see cref="VirtualFile"/> class with the specified path.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    protected VirtualFile(string path) : base(path)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="VirtualFile"/> class with the specified path and properties.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="properties">The properties of the file.</param>
    protected VirtualFile(string path, VirtualNodeProperties? properties) : base(path, properties)
    {
    }

    /// <summary>
    /// Asynchronously opens the file for reading.
    /// </summary>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation. Defaults to <see cref="CancellationToken.None"/>.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous operation,
    /// with a result of type <see cref="Stream"/> for reading the file content.
    /// </returns>
    /// <remarks>
    /// If the file does not exist, <see cref="FileNotFoundException"/> or <see cref="DirectoryNotFoundException"/> will be thrown.
    /// </remarks>
    public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default) =>
        OpenReadCoreAsync(cancellationToken);

    /// <summary>
    /// Asynchronously opens the file for writing.
    /// </summary>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation. Defaults to <see cref="CancellationToken.None"/>.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous operation,
    /// with a result of type <see cref="Stream"/> for writing to the file.
    /// </returns>
    /// <remarks>
    /// If the file does not exist, it is created along with the missing parent directories; otherwise, its content is replaced.
    /// The written content is guaranteed to be available only after the stream is closed.
    /// </remarks>
    public ValueTask<Stream> OpenWriteAsync(CancellationToken cancellationToken = default)
    {
        EnsureWritable();
        Refresh();

        return OpenWriteCoreAsync(cancellationToken);
    }

    /// <summary>
    /// Asynchronously writes the specified content to the file, creating a new file or overwriting an existing one.
    /// </summary>
    /// <param name="stream">A <see cref="Stream"/> containing the content to write to the file.</param>
    /// <param name="overwrite"><see langword="true"/> to overwrite an existing file; <see langword="false"/> to throw an exception if the file already exists.</param>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation. Defaults to <see cref="CancellationToken.None"/>.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    /// <remarks>
    /// <list type="bullet">
    ///   <item><description>If the file does not exist, it will be created along with the missing parent directories.</description></item>
    ///   <item><description>If the file exists and <paramref name="overwrite"/> is <see langword="true"/>, the existing file will be overwritten.</description></item>
    ///   <item><description>If <paramref name="overwrite"/> is <see langword="false"/> and the file exists, <see cref="IOException"/> will be thrown.
    ///   The same exception can also report other errors.
    ///   If several calls try to create the same file at the same time, at most one of them succeeds.</description></item>
    ///   <item><description>The content is read from the current position of <paramref name="stream"/> to its end.
    ///   The stream doesn't have to support seeking, and it is not closed.</description></item>
    /// </list>
    /// </remarks>
    public ValueTask WriteAsync(Stream stream, bool overwrite, CancellationToken cancellationToken = default)
    {
        EnsureWritable();
        Refresh();

        return WriteCoreAsync(stream, overwrite, cancellationToken);
    }

    /// <summary>
    /// Asynchronously deletes the current file.
    /// A missing file is not considered an error.
    /// </summary>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation. Defaults to <see cref="CancellationToken.None"/>.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    public ValueTask DeleteAsync(CancellationToken cancellationToken = default)
    {
        EnsureWritable();
        Refresh();

        return DeleteCoreAsync(cancellationToken);
    }

    /// <summary>
    /// Asynchronously copies the file to the specified destination path.
    /// </summary>
    /// <param name="destinationPath">The path of the destination file. This cannot be a directory.</param>
    /// <param name="overwrite"><see langword="true"/> to overwrite an existing file; <see langword="false"/> to throw an exception if the file already exists.</param>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation. Defaults to <see cref="CancellationToken.None"/>.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    /// <remarks>
    /// <list type="bullet">
    ///   <item><description>If the source file does not exist, <see cref="FileNotFoundException"/> or <see cref="DirectoryNotFoundException"/> will be thrown.</description></item>
    ///   <item><description>If the file does not exist, it will be created along with the missing parent directories.</description></item>
    ///   <item><description>If the file exists and <paramref name="overwrite"/> is <see langword="true"/>, the existing file will be overwritten.</description></item>
    ///   <item><description>If <paramref name="overwrite"/> is <see langword="false"/> and the file exists, <see cref="IOException"/> will be thrown.
    ///   The same exception can also report other errors.
    ///   If several calls try to create the same file at the same time, at most one of them succeeds.</description></item>
    ///   <item><description>If the source and the destination are known to be the same file, <see cref="IOException"/> will be thrown.</description></item>
    /// </list>
    /// </remarks>
    public ValueTask CopyToAsync(string destinationPath, bool overwrite, CancellationToken cancellationToken = default)
    {
        EnsureWritable();
        return CopyToImplAsync(FileSystem.GetFile(destinationPath), overwrite, cancellationToken);
    }

    /// <summary>
    /// Asynchronously copies the contents of the current <see cref="VirtualFile"/> to the specified destination <see cref="VirtualFile"/>.
    /// </summary>
    /// <param name="destination">The destination <see cref="VirtualFile"/> where the contents will be copied to.</param>
    /// <param name="overwrite"><see langword="true"/> to overwrite an existing file; <see langword="false"/> to throw an exception if the file already exists.</param>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation. Defaults to <see cref="CancellationToken.None"/>.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> that represents the asynchronous copy operation.
    /// </returns>
    /// <remarks>
    /// <list type="bullet">
    ///   <item><description>If the source file does not exist, <see cref="FileNotFoundException"/> or <see cref="DirectoryNotFoundException"/> will be thrown.</description></item>
    ///   <item><description>If the file does not exist, it will be created along with the missing parent directories.</description></item>
    ///   <item><description>If the file exists and <paramref name="overwrite"/> is <see langword="true"/>, the existing file will be overwritten.</description></item>
    ///   <item><description>If <paramref name="overwrite"/> is <see langword="false"/> and the file exists, <see cref="IOException"/> will be thrown.
    ///   The same exception can also report other errors.
    ///   If several calls try to create the same file at the same time, at most one of them succeeds.</description></item>
    ///   <item><description>If the source and the destination are known to be the same file, <see cref="IOException"/> will be thrown.</description></item>
    /// </list>
    /// </remarks>
    public ValueTask CopyToAsync(VirtualFile destination, bool overwrite, CancellationToken cancellationToken = default)
    {
        destination.EnsureWritable();
        destination.Refresh();

        return CopyToImplAsync(destination, overwrite, cancellationToken);
    }

    /// <summary>
    /// Core implementation for asynchronously opening the file for reading.
    /// </summary>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous operation,
    /// with a result of type <see cref="Stream"/> for reading the file content.
    /// </returns>
    /// <remarks>
    /// If the file does not exist, <see cref="FileNotFoundException"/> or <see cref="DirectoryNotFoundException"/> must be thrown.
    /// </remarks>
    protected abstract ValueTask<Stream> OpenReadCoreAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Core implementation for asynchronously opening the file for writing.
    /// </summary>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous operation,
    /// with a result of type <see cref="Stream"/> for writing to the file.
    /// </returns>
    /// <remarks>
    /// If the file does not exist, it must be created along with the missing parent directories; otherwise, its content must be replaced.
    /// </remarks>
    protected abstract ValueTask<Stream> OpenWriteCoreAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Core implementation for asynchronously writing the specified content to the file,
    /// creating a new file or overwriting an existing one.
    /// </summary>
    /// <param name="stream">A <see cref="Stream"/> containing the content to write to the file.</param>
    /// <param name="overwrite"><see langword="true"/> to overwrite an existing file; <see langword="false"/> to throw an exception if the file already exists.</param>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    /// <remarks>
    /// <list type="bullet">
    ///   <item><description>If the file does not exist, it must be created along with the missing parent directories.</description></item>
    ///   <item><description>If the file exists and <paramref name="overwrite"/> is <see langword="true"/>, the existing file must be overwritten.</description></item>
    ///   <item><description>If <paramref name="overwrite"/> is <see langword="false"/> and the file exists, <see cref="IOException"/> must be thrown.
    ///   If several calls try to create the same file at the same time, at most one of them must succeed.</description></item>
    ///   <item><description>The content must be read from the current position of <paramref name="stream"/> to its end.
    ///   The stream doesn't have to support seeking, and it must not be closed.</description></item>
    /// </list>
    /// </remarks>
    protected abstract ValueTask WriteCoreAsync(Stream stream, bool overwrite, CancellationToken cancellationToken);

    /// <summary>
    /// Core implementation for asynchronously deleting the current file.
    /// A missing file must not be considered an error.
    /// </summary>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    protected abstract ValueTask DeleteCoreAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Core implementation for asynchronously copying the file to the specified destination path.
    /// </summary>
    /// <param name="destinationPath">The path of the destination file.</param>
    /// <param name="overwrite"><see langword="true"/> to overwrite an existing file; <see langword="false"/> to throw an exception if the file already exists.</param>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task"/> representing the asynchronous operation.
    /// </returns>
    /// <remarks>
    /// <list type="bullet">
    ///   <item><description>If the source file does not exist, <see cref="FileNotFoundException"/> or <see cref="DirectoryNotFoundException"/> must be thrown.</description></item>
    ///   <item><description>If the file does not exist, it must be created along with the missing parent directories.</description></item>
    ///   <item><description>If the file exists and <paramref name="overwrite"/> is <see langword="true"/>, the existing file must be overwritten.</description></item>
    ///   <item><description>If <paramref name="overwrite"/> is <see langword="false"/> and the file exists, <see cref="IOException"/> must be thrown.
    ///   If several calls try to create the same file at the same time, at most one of them must succeed.</description></item>
    /// </list>
    /// </remarks>
    protected virtual async ValueTask CopyToCoreAsync(string destinationPath, bool overwrite, CancellationToken cancellationToken)
    {
        await using var source = await OpenReadAsync(cancellationToken).ConfigureAwait(false);
        await FileSystem.WriteAsync(destinationPath, source, overwrite, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Core implementation for asynchronously copying the contents of the current <see cref="VirtualFile"/> to the specified destination <see cref="VirtualFile"/>.
    /// </summary>
    /// <param name="destination">The destination <see cref="VirtualFile"/> where the contents will be copied to.</param>
    /// <param name="overwrite"><see langword="true"/> to overwrite an existing file; <see langword="false"/> to throw an exception if the file already exists.</param>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> that represents the asynchronous copy operation.
    /// </returns>
    /// <remarks>
    /// <list type="bullet">
    ///   <item><description>If the source file does not exist, <see cref="FileNotFoundException"/> or <see cref="DirectoryNotFoundException"/> must be thrown.</description></item>
    ///   <item><description>If the file does not exist, it must be created along with the missing parent directories.</description></item>
    ///   <item><description>If the file exists and <paramref name="overwrite"/> is <see langword="true"/>, the existing file must be overwritten.</description></item>
    ///   <item><description>If <paramref name="overwrite"/> is <see langword="false"/> and the file exists, <see cref="IOException"/> must be thrown.
    ///   If several calls try to create the same file at the same time, at most one of them must succeed.</description></item>
    /// </list>
    /// </remarks>
    protected virtual async ValueTask CopyToCoreAsync(VirtualFile destination, bool overwrite, CancellationToken cancellationToken)
    {
        await using var stream = await OpenReadAsync(cancellationToken).ConfigureAwait(false);
        await destination.WriteAsync(stream, overwrite, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Determines whether the specified file is the same file as the current one.
    /// </summary>
    /// <param name="other">The file to compare with.</param>
    /// <returns>
    /// <see langword="true"/> if both instances are known to represent the same file; otherwise, <see langword="false"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    ///   The method is used to reject copying a file to itself. The default implementation compares the file systems
    ///   and the paths. Override it if different file system instances can provide access to the same file.
    /// </para>
    /// <para>
    ///   The implementation should not access the storage. It should return <see langword="true"/> only if the files
    ///   are certainly the same, because otherwise a valid copy operation would be rejected.
    /// </para>
    /// </remarks>
    protected virtual bool IsSameFile(VirtualFile other) =>
        FileSystem == other.FileSystem && FullName == other.FullName;

    /// <summary>
    /// Asynchronously returns the innermost file in the chain of files wrapped by the current one.
    /// </summary>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation. Defaults to <see cref="CancellationToken.None"/>.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous operation, with a result of
    /// the innermost file, or the current file if it doesn't wrap another one.
    /// </returns>
    /// <remarks>
    /// The method doesn't check whether the wrapped files are writable. Writing directly to the returned file
    /// bypasses the restrictions of the wrappers between it and the current file.
    /// </remarks>
    protected ValueTask<VirtualFile> GetUnderlyingFileAsync(CancellationToken cancellationToken = default) =>
        UnwrapAsync(forWriting: false, cancellationToken);

    /// <summary>
    /// Core implementation for asynchronously returning the file directly wrapped by the current one.
    /// </summary>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous operation, with a result of
    /// the wrapped file, or <see langword="null"/> if the current file doesn't wrap another one.
    /// </returns>
    /// <remarks>
    /// <para>
    ///   The returned file can be a wrapper as well. To get the innermost file, use <see cref="GetUnderlyingFileAsync"/>.
    /// </para>
    /// <para>
    ///   Override the method in a file system that provides access to files of another one. It allows copying
    ///   to be performed by the file system that stores the file. In this case, the <c>CopyToCoreAsync</c> methods
    ///   of the current file are not called.
    /// </para>
    /// <para>
    ///   Return <see langword="null"/> if the wrapped file can't be used in place of the current one,
    ///   for example, if the content is transformed, access to the file is restricted, or changes to the file
    ///   are stored in another file system.
    /// </para>
    /// </remarks>
    protected virtual ValueTask<VirtualFile?> GetUnderlyingFileCoreAsync(CancellationToken cancellationToken) =>
        default;

    /// <summary>
    /// Asynchronously copies the file on behalf of the files wrapped by the current file and the destination.
    /// </summary>
    /// <param name="destination">The destination <see cref="VirtualFile"/> where the contents will be copied to.</param>
    /// <param name="overwrite"><see langword="true"/> to overwrite an existing file; <see langword="false"/> to throw an exception if the file already exists.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> that represents the asynchronous copy operation.
    /// </returns>
    private async ValueTask CopyToImplAsync(VirtualFile destination, bool overwrite, CancellationToken cancellationToken)
    {
        var source = await UnwrapAsync(forWriting: false, cancellationToken).ConfigureAwait(false);
        destination = await destination.UnwrapAsync(forWriting: true, cancellationToken).ConfigureAwait(false);

        if (source.IsSameFile(destination))
            throw new IOException($"Cannot copy a file '{FullName}' to itself.");

        var task = source.FileSystem == destination.FileSystem
            ? source.CopyToCoreAsync(destination.FullName, overwrite, cancellationToken)
            : source.CopyToCoreAsync(destination, overwrite, cancellationToken);

        await task.ConfigureAwait(false);
    }

    /// <summary>
    /// Asynchronously returns the innermost file in the chain of files wrapped by the current one.
    /// </summary>
    /// <param name="forWriting"><see langword="true"/> to prepare every wrapped file for writing
    /// and to throw an exception if any of them is read-only; otherwise, <see langword="false"/>.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous operation, with a result of
    /// the innermost file, or the current file if it doesn't wrap another one.
    /// </returns>
    private async ValueTask<VirtualFile> UnwrapAsync(bool forWriting, CancellationToken cancellationToken)
    {
        var file = this;

        while (await file.GetUnderlyingFileCoreAsync(cancellationToken).ConfigureAwait(false) is { } underlying)
        {
            if (forWriting)
            {
                // Every layer is checked, not only the innermost one: a wrapper can report itself
                // as writable even if the wrapped file system is read-only.
                underlying.EnsureWritable();
                underlying.Refresh();
            }

            file = underlying;
        }

        return file;
    }
}
