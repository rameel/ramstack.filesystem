# Ramstack.FileSystem.Sftp
[![NuGet](https://img.shields.io/nuget/v/Ramstack.FileSystem.Sftp.svg)](https://nuget.org/packages/Ramstack.FileSystem.Sftp)
[![MIT](https://img.shields.io/github/license/rameel/ramstack.filesystem)](https://github.com/rameel/ramstack.filesystem/blob/main/LICENSE)

Provides an implementation of `Ramstack.FileSystem` using an SFTP server.
The implementation is based on [SSH.NET](https://github.com/sshnet/SSH.NET).

## Getting Started

To install the `Ramstack.FileSystem.Sftp` [NuGet package](https://www.nuget.org/packages/Ramstack.FileSystem.Sftp)
in your project, run the following command:
```console
dotnet add package Ramstack.FileSystem.Sftp
```

## Usage

```csharp
using Ramstack.FileSystem.Sftp;

using SftpFileSystem fs = new SftpFileSystem(
    host: "sftp.example.com",
    port: 22,
    username: "user",
    password: "...");

await foreach (VirtualFile file in fs.GetFilesAsync("/upload"))
{
    Console.WriteLine(file.Name);
}
```

The file system connects to the server on first use and reconnects if the connection has been closed.

To authenticate with a private key, or to configure the connection, pass the keys,
a `ConnectionInfo`, or your own `SftpClient`:
```csharp
SftpFileSystem fs = new SftpFileSystem(
    host: "sftp.example.com",
    port: 22,
    username: "user",
    new PrivateKeyFile("/path/to/id_ed25519"));
```

Paths are absolute paths on the server. To work within a specific directory, such as the home directory of the user,
wrap the file system with [Ramstack.FileSystem.Sub](https://www.nuget.org/packages/Ramstack.FileSystem.Sub).

You can also configure the file system to be read-only:
```csharp
SftpFileSystem fs = new SftpFileSystem(
    host: "sftp.example.com",
    port: 22,
    username: "user",
    password: "...")
{
    IsReadOnly = true
};
```

## Remarks

- The SFTP protocol doesn't provide the creation time, so `CreationTime` is not available.
- Symbolic links are resolved: a link is reported as the file or directory it points to, and an operation
  on a link, including deletion, applies to its target. The links inside a directory being deleted are an exception:
  they are removed, and their targets are left untouched.

## Related Projects
- [Ramstack.FileSystem.Abstractions](https://www.nuget.org/packages/Ramstack.FileSystem.Abstractions) - Provides a virtual file system abstraction.
- [Ramstack.FileSystem.Physical](https://www.nuget.org/packages/Ramstack.FileSystem.Physical) - Provides an implementation based on the local file system.
- [Ramstack.FileSystem.Azure](https://www.nuget.org/packages/Ramstack.FileSystem.Azure) - Provides an implementation using Azure Blob Storage.
- [Ramstack.FileSystem.Amazon](https://www.nuget.org/packages/Ramstack.FileSystem.Amazon) - Provides an implementation using Amazon S3 storage.
- [Ramstack.FileSystem.Google](https://www.nuget.org/packages/Ramstack.FileSystem.Google) - Provides an implementation using Google Cloud Storage.
- [Ramstack.FileSystem.Readonly](https://www.nuget.org/packages/Ramstack.FileSystem.Readonly) - Provides a read-only wrapper for the underlying file system.
- [Ramstack.FileSystem.Globbing](https://www.nuget.org/packages/Ramstack.FileSystem.Globbing) - Wraps the file system, filtering files and directories using glob patterns.
- [Ramstack.FileSystem.Prefixed](https://www.nuget.org/packages/Ramstack.FileSystem.Prefixed) - Adds a prefix to file paths within the underlying file system.
- [Ramstack.FileSystem.Sub](https://www.nuget.org/packages/Ramstack.FileSystem.Sub) - Wraps the underlying file system, restricting access to a specific subpath.
- [Ramstack.FileSystem.Adapters](https://www.nuget.org/packages/Ramstack.FileSystem.Adapters) - Provides integration with `Microsoft.Extensions.FileProviders`.
- [Ramstack.FileSystem.Composite](https://www.nuget.org/packages/Ramstack.FileSystem.Composite) - Provides an implementation that combines multiple file systems into a single composite file system.

## Supported Versions

|      | Version      |
|------|--------------|
| .NET | 8, 9, 10, 11 |

## Contributions

Bug reports and contributions are welcome.

## License

This package is released as open source under the **MIT License**.
See the [LICENSE](https://github.com/rameel/ramstack.virtualfiles/blob/main/LICENSE) file for more details.
