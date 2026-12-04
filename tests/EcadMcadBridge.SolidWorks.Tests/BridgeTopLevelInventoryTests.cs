using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

/// <summary>
/// The preview inventory is the set of top-level SOLIDWORKS occurrences. Nested subassembly
/// children are counted for diagnostics but never enter identity or duplicate checks.
/// </summary>
public sealed class BridgeTopLevelInventoryTests
{
    [Fact]
    public void TopLevelIdsUnique_NestedDuplicateIds_AreIgnored()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var assembly = new FakeAssemblyDocument(
            Path.Combine(temp.Path, "bridge.SLDASM"),
            new[]
            {
                new FakeComponent("BRIDGE-a", Path.Combine(temp.Path, "a.SLDPRT"), componentId: 40),
                new FakeComponent("BRIDGE-b", Path.Combine(temp.Path, "b.SLDPRT"), componentId: 41),
            });
        assembly.NestedComponents.Add(
            new FakeComponent("sub-a", Path.Combine(temp.Path, "a.SLDPRT"), componentId: 40));
        assembly.NestedComponents.Add(
            new FakeComponent("sub-b", Path.Combine(temp.Path, "b.SLDPRT"), componentId: 41));

        var diagnostics = new List<SolidWorksDiagnostic>();
        BridgeInventoryDiagnostics? inventory = null;
        var components = SolidWorksAssemblySyncService.ReadComponents(
            assembly.Proxy,
            diagnostics,
            reportInventory: value => inventory = value);

        Assert.NotNull(components);
        Assert.Empty(diagnostics);
        Assert.Equal(2, components!.Count);
        Assert.NotNull(inventory);
        Assert.Equal(2, inventory!.TopLevelOccurrences);
        Assert.Equal(2, inventory.NestedOccurrences);
        Assert.Equal(2, inventory.CheckedComponentIds);
        Assert.Empty(inventory.DuplicateComponentIds);
    }

    [Fact]
    public void TopLevelDuplicateIds_FailClosedAndReportTheDuplicate()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var assembly = new FakeAssemblyDocument(
            Path.Combine(temp.Path, "bridge.SLDASM"),
            new[]
            {
                new FakeComponent("BRIDGE-a", Path.Combine(temp.Path, "a.SLDPRT"), componentId: 40),
                new FakeComponent("BRIDGE-b", Path.Combine(temp.Path, "b.SLDPRT"), componentId: 40),
                new FakeComponent("BRIDGE-c", Path.Combine(temp.Path, "c.SLDPRT"), componentId: 41),
            });
        assembly.NestedComponents.Add(
            new FakeComponent("sub-a", Path.Combine(temp.Path, "a.SLDPRT"), componentId: 40));

        var diagnostics = new List<SolidWorksDiagnostic>();
        BridgeInventoryDiagnostics? inventory = null;
        var components = SolidWorksAssemblySyncService.ReadComponents(
            assembly.Proxy,
            diagnostics,
            reportInventory: value => inventory = value);

        Assert.Null(components);
        var error = Assert.Single(diagnostics, item => item.Severity == SolidWorksDiagnosticSeverity.Error);
        Assert.Equal("SW-SYNC-120", error.Code);
        Assert.Contains("duplicate SOLIDWORKS component ID", error.Message);
        Assert.NotNull(inventory);
        Assert.Equal(3, inventory!.TopLevelOccurrences);
        Assert.Equal(1, inventory.NestedOccurrences);
        Assert.Equal(3, inventory.CheckedComponentIds);
        Assert.Equal(new[] { 40 }, inventory.DuplicateComponentIds);
    }

    [Fact]
    public void InvalidComponentId_FailsClosed()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var invalid = new FakeComponent(
            "BRIDGE-invalid",
            Path.Combine(temp.Path, "invalid.SLDPRT"),
            componentId: 40)
        {
            IdToReturn = 0,
        };
        var assembly = new FakeAssemblyDocument(
            Path.Combine(temp.Path, "bridge.SLDASM"),
            new[] { invalid });

        var diagnostics = new List<SolidWorksDiagnostic>();
        var components = SolidWorksAssemblySyncService.ReadComponents(assembly.Proxy, diagnostics);

        Assert.Null(components);
        var error = Assert.Single(diagnostics);
        Assert.Equal("SW-SYNC-120", error.Code);
        Assert.Contains("no valid component ID", error.Message);
    }

    [Fact]
    public void UnreadableComponentId_FailsClosed()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var unreadable = new FakeComponent(
            "BRIDGE-unreadable",
            Path.Combine(temp.Path, "unreadable.SLDPRT"),
            componentId: 40)
        {
            ThrowOnGetId = true,
        };
        var assembly = new FakeAssemblyDocument(
            Path.Combine(temp.Path, "bridge.SLDASM"),
            new[] { unreadable });

        var diagnostics = new List<SolidWorksDiagnostic>();
        var components = SolidWorksAssemblySyncService.ReadComponents(assembly.Proxy, diagnostics);

        Assert.Null(components);
        var error = Assert.Single(diagnostics);
        Assert.Equal("SW-SYNC-120", error.Code);
        Assert.Contains("could not be read", error.Message);
    }

    [Fact]
    public void AssemblyWithoutSubassemblies_ReadsEveryComponentAndReportsNoNesting()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var assembly = new FakeAssemblyDocument(
            Path.Combine(temp.Path, "bridge.SLDASM"),
            new[]
            {
                new FakeComponent("BRIDGE-a", Path.Combine(temp.Path, "a.SLDPRT"), componentId: 40),
                new FakeComponent("BRIDGE-b", Path.Combine(temp.Path, "b.SLDPRT"), componentId: 41),
            });

        var diagnostics = new List<SolidWorksDiagnostic>();
        BridgeInventoryDiagnostics? inventory = null;
        var components = SolidWorksAssemblySyncService.ReadComponents(
            assembly.Proxy,
            diagnostics,
            reportInventory: value => inventory = value);

        Assert.NotNull(components);
        Assert.Empty(diagnostics);
        Assert.Equal(2, components!.Count);
        Assert.NotNull(inventory);
        Assert.Equal(2, inventory!.TopLevelOccurrences);
        Assert.Equal(0, inventory.NestedOccurrences);
        Assert.Equal(2, inventory.CheckedComponentIds);
        Assert.Empty(inventory.DuplicateComponentIds);
    }
}
