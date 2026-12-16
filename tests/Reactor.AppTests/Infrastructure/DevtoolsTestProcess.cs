using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Microsoft.UI.Reactor.AppTests.Infrastructure;

internal static class DevtoolsTestProcess
{
    internal static Process StartProcess(string exe, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        return Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {exe}.");
    }

    internal static string LockfilePathFor(string projectIdentifier)
    {
        var canonical = Path.GetFullPath(projectIdentifier).Replace('/', '\\').ToLowerInvariant();
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Path.Combine(Path.GetTempPath(), "reactor-devtools", $"{Convert.ToHexStringLower(bytes.AsSpan(0, 8))}.json");
    }

    internal static void KillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5_000);
            }
        }
        catch { }
    }
}
