using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Starter.BuildingBlocks.Tests;

/// <summary>
/// The AppHost names the snapshot and the migration job writes it, both from <see cref="SharedSettings"/>
/// (design-configuration.md, "Tests"): the name must depend only on the settings, and the key-values must be exactly
/// what the hosts read from the same files.
/// </summary>
[TestClass]
public sealed class SharedSettingsTests
{
    private DirectoryInfo _directory = null!;

    [TestInitialize]
    public void CreateDirectory() => _directory = Directory.CreateTempSubdirectory("shared-settings-");

    [TestCleanup]
    public void DeleteDirectory() => _directory.Delete(recursive: true);

    [TestMethod]
    public void Read_NestedAndArrays_FlattenedLikeTheJsonProviderWithEnvironmentOverrides()
    {
        Write("shared.json", """{ "Orders": { "Limit": 5, "Recipients": [ "a@x", "b@x" ] }, "Other": "base" }""");
        Write("shared.Dev.json", """{ "Other": "dev" }""");

        var settings = SharedSettings.Read("Dev", _directory.FullName);

        CollectionAssert.AreEqual(
            new[] { Pair("Orders:Limit", "5"), Pair("Orders:Recipients:0", "a@x"), Pair("Orders:Recipients:1", "b@x"), Pair("Other", "dev") },
            settings.ToArray());
        var hostView = new ConfigurationBuilder().AddSharedSettingsFiles("Dev", _directory.FullName).Build();
        foreach (var (key, value) in settings)
        {
            Assert.AreEqual(hostView[key], value, key);
        }
    }

    [TestMethod]
    public void SnapshotNameFor_SameSettingsInAnyOrder_SameName()
    {
        var name = SharedSettings.SnapshotNameFor([Pair("A", "1"), Pair("B", "2")]);

        Assert.AreEqual(name, SharedSettings.SnapshotNameFor([Pair("B", "2"), Pair("A", "1")]));
        Assert.IsNotNull(name);
        Assert.MatchesRegex("^shared-[0-9a-f]{16}$", name);
    }

    [TestMethod]
    [DataRow("A", "2")]   // value changed
    [DataRow("C", "1")]   // key changed
    public void SnapshotNameFor_AnyChange_NewName(string key, string value)
    {
        var before = SharedSettings.SnapshotNameFor([Pair("A", "1")]);

        Assert.AreNotEqual(before, SharedSettings.SnapshotNameFor([Pair(key, value)]));
    }

    [TestMethod]
    public void SnapshotNameFor_SeparatorInsideValues_NoCollision()
    {
        Assert.AreNotEqual(
            SharedSettings.SnapshotNameFor([Pair("A", "1\nB"), Pair("C", "2")]),
            SharedSettings.SnapshotNameFor([Pair("A", "1"), Pair("B\nC", "2")]));
    }

    [TestMethod]
    public void SnapshotNameFor_NoSettings_NoSnapshot()
    {
        Write("shared.json", "{ /* nothing shared yet */ }");

        Assert.IsNull(SharedSettings.SnapshotNameFor(SharedSettings.Read("Prod", _directory.FullName)));
    }

    [TestMethod]
    public void StagingLabelFor_SnapshotName_IsTheHash()
    {
        Assert.AreEqual("0123456789abcdef", SharedSettings.StagingLabelFor("shared-0123456789abcdef"));
        Assert.ThrowsExactly<ArgumentException>(() => SharedSettings.StagingLabelFor("other-0123"));
    }

    [TestMethod]
    public void RepositoryFiles_EveryEnvironment_Load()
    {
        // The files the template ships: valid JSON for each Azure environment, read from the test output like the hosts.
        foreach (var environment in new[] { "Dev", "Prod" })
        {
            _ = SharedSettings.Read(environment);
        }
    }

    private void Write(string name, string json) => File.WriteAllText(Path.Combine(_directory.FullName, name), json);

    private static KeyValuePair<string, string> Pair(string key, string value) => KeyValuePair.Create(key, value);
}
