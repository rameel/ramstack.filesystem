namespace Ramstack.FileSystem;

/// <summary>
/// Provides an abstraction for accessing files and directories within a virtual file system.
/// </summary>
/// <remarks>
/// <para>
///   An instance can be used from several threads at the same time, for example, to enumerate directories
///   and to read or write different files. The <see cref="VirtualFile"/> and <see cref="VirtualDirectory"/> instances
///   it returns, as well as the opened streams, are not thread-safe, so each thread must get its own.
/// </para>
/// <para>
///   Several readers can read the same file at the same time. Other concurrent access to the same file or directory tree
///   is not synchronized. If a file is read or overwritten while it is being written, or a directory tree is enumerated
///   while directories are being deleted from it, any of these operations can fail, and a reader can get the previous,
///   empty, or incomplete content. An interrupted overwrite can leave the file empty or incomplete.
/// </para>
/// </remarks>
public interface IVirtualFileSystem : IDisposable
{
    /// <summary>
    /// Gets a value indicating whether the file system is read-only.
    /// </summary>
    /// <remarks>
    /// <para>
    ///   Operations that modify a read-only file system throw <see cref="NotSupportedException"/>.
    /// </para>
    /// <para>
    ///   A file system that wraps another one can restrict access to it, but must not extend it. If the changes are made
    ///   in a read-only file system, the wrapper must be read-only as well.
    /// </para>
    /// </remarks>
    bool IsReadOnly { get; }

    /// <summary>
    /// Retrieves a file located at the specified path.
    /// </summary>
    /// <param name="path">The path of the file to locate.</param>
    /// <returns>
    /// A <see cref="VirtualFile"/> instance representing the specified file.
    /// </returns>
    /// <remarks>
    /// The path is normalized in the same way as by <see cref="VirtualPath.Normalize"/>. An instance is returned even if the file doesn't exist.
    /// To check whether it exists, use <see cref="VirtualNode.ExistsAsync"/>.
    /// </remarks>
    VirtualFile GetFile(string path);

    /// <summary>
    /// Retrieves a directory located at the specified path.
    /// </summary>
    /// <param name="path">The path of the directory to locate.</param>
    /// <returns>
    /// A <see cref="VirtualDirectory"/> instance representing the specified directory.
    /// </returns>
    /// <remarks>
    /// The path is normalized in the same way as by <see cref="VirtualPath.Normalize"/>. An instance is returned even if the directory doesn't exist.
    /// To check whether it exists, use <see cref="VirtualNode.ExistsAsync"/>.
    /// </remarks>
    VirtualDirectory GetDirectory(string path);
}
