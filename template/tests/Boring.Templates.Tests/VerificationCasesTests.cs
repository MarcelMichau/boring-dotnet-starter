using System.Diagnostics;
using System.Text.Json;

namespace Boring.Templates.Tests;

[TestClass]
public sealed class VerificationCasesTests
{
    private static readonly string s_testsRoot = TemplateSnapshotTests.FindTestsRoot();
    private static readonly string s_snapshots = Path.Combine(s_testsRoot, "Boring.Templates.Tests", "Snapshots");
    private static readonly TimeSpan s_verifierTimeout = TimeSpan.FromMinutes(5);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Validate_DuplicateOrMissingCase_Throws()
    {
        var cases = VerificationCases.All;
        Reject([.. cases, cases[0]], "Duplicate verification case");
        Reject([.. cases, cases[0] with { Name = "another" }], "Duplicate switch combination");
        Reject([.. cases.Skip(1)], "Expected all 8 switch combinations");
    }

    [TestMethod]
    public void Validate_SwitchesDifferFromTheirSnapshot_Throws()
    {
        var cases = VerificationCases.All.Select(c => c.Name switch
        {
            "no-ci" => c with { Name = "no-sample" },
            "no-sample" => c with { Name = "no-ci" },
            _ => c,
        }).ToArray();
        Reject(cases, "Snapshot switches");
    }

    [TestMethod]
    public void Validate_DocumentationCiCaseOtherThanInventory_Throws()
    {
        Reject(Change("inventory", c => c with { CiWorkflow = CiWorkflow.Template }), "Documentation CI");
        Reject(Change("minimal", c => c with { CiWorkflow = CiWorkflow.Documentation }), "Documentation CI");
    }

    [TestMethod]
    public void Validate_IncompatibleSetupOrModules_Throws()
    {
        Reject(Change("no-ci", c => c with { Setup = Setup.SkipRestore }), "Incompatible setup");
        Reject(Change("minimal", c => c with { Modules = [new("Billing")] }), "Incompatible setup");
        Reject(Change("modules", c => c with { Switches = new() }), "Incompatible setup");
        Reject(Change("orders-modules", c => c with { Modules = [new("Billing")] }), "Incompatible setup");
        Reject(Change("inventory", c => c with { Modules = [] }), "Incompatible setup");
    }

    [TestMethod]
    public async Task MatrixOutput_GitHubOutputFile_AppendsOnlyTemplateCasesAndLeavesTheWorkDirectoryAlone()
    {
        var temp = Directory.CreateTempSubdirectory("boring-discovery-");
        try
        {
            var work = temp.CreateSubdirectory("work");
            var marker = Path.Combine(work.FullName, "previous-run");
            var output = Path.Combine(temp.FullName, "output");
            File.WriteAllText(marker, "keep");
            File.WriteAllText(output, "other=value\n");

            var result = await RunVerifier(work.FullName, TestContext.CancellationToken, "--matrix-output", output);
            Assert.AreEqual(0, result.ExitCode, result.Output);
            var lines = File.ReadAllLines(output);
            Assert.HasCount(2, lines);
            Assert.AreEqual("other=value", lines[0]);
            StringAssert.StartsWith(lines[1], "matrix=");
            using var matrix = JsonDocument.Parse(lines[1]["matrix=".Length..]);
            var names = matrix.RootElement.GetProperty("case").EnumerateArray().Select(c => c.GetString()).ToArray();
            CollectionAssert.AreEqual(VerificationCases.All.Where(c => c.Name != "inventory").Select(c => c.Name).ToArray(), names);

            var mixed = await RunVerifier(work.FullName, TestContext.CancellationToken, "--matrix-output", output, "default");
            Assert.AreNotEqual(0, mixed.ExitCode);
            StringAssert.Contains(mixed.Output, "--matrix-output cannot be combined");
            var unknown = await RunVerifier(work.FullName, TestContext.CancellationToken, "unknown-case");
            Assert.AreNotEqual(0, unknown.ExitCode);
            StringAssert.Contains(unknown.Output, "unknown-case");
            CollectionAssert.AreEqual(lines, File.ReadAllLines(output));
            Assert.AreEqual("keep", File.ReadAllText(marker));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static VerificationCase[] Change(string name, Func<VerificationCase, VerificationCase> change) =>
        VerificationCases.All.Select(c => c.Name == name ? change(c) : c).ToArray();

    private static void Reject(VerificationCase[] cases, string reason)
    {
        var error = Assert.ThrowsExactly<InvalidDataException>(() => VerificationCases.Validate(cases, s_snapshots));
        StringAssert.Contains(error.Message, reason);
    }

    private static async Task<(int ExitCode, string Output)> RunVerifier(string work, CancellationToken cancellationToken, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetFullPath(Path.Combine(s_testsRoot, "..", "..")),
            ArgumentList = { "eng/verify-template.cs", "--" },
            Environment = { ["VERIFY_DIR"] = work },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(s_verifierTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            Assert.Fail($"dotnet eng/verify-template.cs -- {string.Join(' ', args)} didn't exit within {s_verifierTimeout.TotalMinutes} minutes.");
        }

        return (process.ExitCode, await output + await error);
    }
}
