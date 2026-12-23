using System.Diagnostics;

using NUnit.Framework;

namespace Squire.Obverse.Tests;

/// <summary>
///   The suite of tests for the installation and uninstallation scripts.
/// </summary>
///
[TestFixture]
[Platform("Win")]
public class InstallationTests
{
    /// <summary>
    ///   Verifies functionality of the install and uninstall scripts.
    /// </summary>
    ///
    [Test]
    public void InstallAndUninstallManageOnlyOwnedFilesAndIntegration()
    {
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", ".."));
        var script = Path.Combine(root, "tests", "support", "install-tests.ps1");
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(script);
        startInfo.ArgumentList.Add("-RepositoryRoot");
        startInfo.ArgumentList.Add(root);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start the installation integration tests.");
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(120000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The installation integration tests did not finish in two minutes.");
        }

        var output = outputTask.GetAwaiter().GetResult();
        var error = errorTask.GetAwaiter().GetResult();

        Assert.That(process.ExitCode, Is.Zero, $"The installation integration tests should pass. Output: {output} Error: {error}");
    }
}
