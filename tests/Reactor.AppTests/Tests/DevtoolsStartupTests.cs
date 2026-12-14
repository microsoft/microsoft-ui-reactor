using System.Globalization;
using System.Text.Json;
using Microsoft.UI.Reactor.AppTests.Infrastructure;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Microsoft.UI.Reactor.AppTests.Infrastructure.DevtoolsTestProcess;

namespace Microsoft.UI.Reactor.AppTests.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DevtoolsStartupTests
{
    [TestMethod]
    [DataRow("--vscode")]
    [DataRow("--embed")]
    public async Task DuplicatePreview_RejectsBeforeAnnouncingCapture(string previewFlag)
    {
        var exe = TestSession.FindHostExe();
        var projectId = Path.Combine(Path.GetTempPath(), $"reactor-preview-conflict-{Guid.NewGuid():N}.csproj");
        var lockfile = LockfilePathFor(projectId);
        string[] args = ["--stress-child", "--devtools", "run", "--mcp-port", "0", "--devtools-project", projectId];
        using var active = StartProcess(exe, [.. args, "--vscode"]);
        try
        {
            using var startupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var ct = startupTimeout.Token;
            string? line;
            do
            {
                line = await active.StandardOutput.ReadLineAsync(ct);
                Assert.IsNotNull(line, "The first preview exited before announcing its capture port.");
            } while (!line.StartsWith("CAPTURE_PORT=", StringComparison.Ordinal));

            while (!File.Exists(lockfile))
            {
                Assert.IsFalse(active.HasExited, "The first preview exited before publishing its lockfile.");
                await Task.Delay(50, ct);
            }

            var originalLockfile = await File.ReadAllBytesAsync(lockfile, ct);
            using var entry = JsonDocument.Parse(originalLockfile);
            Assert.AreEqual(active.Id, entry.RootElement.GetProperty("pid").GetInt32());
            var endpoint = entry.RootElement.GetProperty("endpoint").GetString();
            string[] previewArgs = previewFlag == "--embed"
                ? ["--embed", "--embed-mode", "child", "--embed-host-pid", Environment.ProcessId.ToString(CultureInfo.InvariantCulture)]
                : [previewFlag];

            using var duplicate = StartProcess(exe, [.. args, .. previewArgs]);
            try
            {
                using var duplicateTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var stdout = duplicate.StandardOutput.ReadToEndAsync(duplicateTimeout.Token);
                var stderr = duplicate.StandardError.ReadToEndAsync(duplicateTimeout.Token);
                await duplicate.WaitForExitAsync(duplicateTimeout.Token);

                Assert.AreEqual(3, duplicate.ExitCode);
                StringAssert.Contains(await stderr, $"another session for this project is active at {endpoint} (pid {active.Id}); stop it first");
                Assert.IsFalse((await stdout).Contains("CAPTURE_PORT=", StringComparison.Ordinal),
                    "A rejected preview must exit before it announces a capture port.");
                Assert.IsFalse(active.HasExited);
                var survivingLockfile = await File.ReadAllBytesAsync(lockfile, duplicateTimeout.Token);
                Assert.IsTrue(originalLockfile.AsSpan().SequenceEqual(survivingLockfile),
                    "The first preview's lockfile should be preserved.");
            }
            finally
            {
                KillProcess(duplicate);
            }
        }
        finally
        {
            KillProcess(active);
            File.Delete(lockfile);
        }
    }
}
