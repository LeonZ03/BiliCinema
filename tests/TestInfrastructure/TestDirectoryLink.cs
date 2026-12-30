using System.Buffers;
using System.Diagnostics;

namespace DownKyi.TestInfrastructure;

public sealed class TestDirectoryLink : IDisposable
{
    private readonly string _alias;

    private TestDirectoryLink(string alias) => _alias = alias;

    private static readonly SearchValues<char> ShellCharacters = SearchValues.Create("&|<>^%!\r\n\"");

    public static async Task<TestDirectoryLink> CreateAsync(string alias, string target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            Directory.CreateSymbolicLink(alias, target);
        }
        catch (IOException error) when (OperatingSystem.IsWindows()
            && error.HResult == unchecked((int)0x80070522) // ERROR_PRIVILEGE_NOT_HELD
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"))
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")))
        {
            // Standard Windows accounts cannot always create symlinks. Exercise the same
            // reparse-point boundary with a real NTFS junction. CI still requires symlinks.
            await CreateJunctionAsync(alias, target, cancellationToken).ConfigureAwait(false);
        }

        if ((File.GetAttributes(alias) & FileAttributes.ReparsePoint) == 0 ||
            !string.Equals(Directory.ResolveLinkTarget(alias, returnFinalTarget: false)?.FullName,
                Path.GetFullPath(target), OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new IOException("The test directory link does not resolve to the intended target.");
        }

        return new TestDirectoryLink(alias);
    }

    public void Dispose()
    {
        // Unlink the fixture itself before recursive test directory cleanup.
        if (Directory.Exists(_alias) && new DirectoryInfo(_alias).LinkTarget != null)
        {
            Directory.Delete(_alias, recursive: false);
        }

        GC.SuppressFinalize(this);
    }

    public static async Task CreateJunctionAsync(string alias, string target, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        if (alias.AsSpan().ContainsAny(ShellCharacters) || target.AsSpan().ContainsAny(ShellCharacters))
        {
            throw new ArgumentException("The junction fixture requires shell-safe paths.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(alias)!);
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("/d");
        startInfo.ArgumentList.Add("/c");
        startInfo.ArgumentList.Add("mklink");
        startInfo.ArgumentList.Add("/J");
        startInfo.ArgumentList.Add(alias);
        startInfo.ArgumentList.Add(target);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start the junction helper.");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new IOException("Failed to create the test junction.");
        }
    }
}
