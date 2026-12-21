using System.Globalization;

using Renci.SshNet;

namespace Ramstack.FileSystem.Sftp;

/// <summary>
/// Provides access to the SFTP server used by the tests.
/// </summary>
/// <remarks>
/// The defaults match the <c>sftp</c> service in <c>docker-compose.yml</c>.
/// The <c>SFTP_TEST_*</c> environment variables point the tests at another server.
/// </remarks>
internal static class SftpTestServer
{
    /// <summary>
    /// Gets the path of the directory on the server in which the tests create their files.
    /// </summary>
    public static string Root => GetValue("SFTP_TEST_ROOT", "/upload");

    /// <summary>
    /// Creates a file system for the test server.
    /// </summary>
    /// <param name="isReadOnly">A value indicating whether the file system is read-only.</param>
    /// <returns>
    /// The file system for the test server.
    /// </returns>
    public static SftpFileSystem CreateFileSystem(bool isReadOnly = false)
    {
        return new SftpFileSystem(CreateClient())
        {
            IsReadOnly = isReadOnly
        };
    }

    /// <summary>
    /// Creates a client for the test server. The client is not connected.
    /// </summary>
    /// <returns>
    /// The client for the test server.
    /// </returns>
    public static SftpClient CreateClient()
    {
        var host = GetValue("SFTP_TEST_HOST", "localhost");
        var port = int.Parse(GetValue("SFTP_TEST_PORT", "2222"), CultureInfo.InvariantCulture);
        var username = GetValue("SFTP_TEST_USERNAME", "test");

        // A private key file takes precedence over the password.
        return Environment.GetEnvironmentVariable("SFTP_TEST_PRIVATE_KEY") is { Length: > 0 } keyFile
            ? new SftpClient(host, port, username, new PrivateKeyFile(keyFile))
            : new SftpClient(host, port, username, GetValue("SFTP_TEST_PASSWORD", "test"));
    }

    private static string GetValue(string variable, string defaultValue)
    {
        if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value)
            return value;

        return defaultValue;
    }
}
