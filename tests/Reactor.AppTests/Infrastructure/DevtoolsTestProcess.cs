using System.Diagnostics;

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
