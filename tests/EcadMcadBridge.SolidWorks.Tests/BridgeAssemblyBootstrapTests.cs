using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Interop;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

/// <summary>
/// Boundary tests for the D-031 bootstrap. They use a read result instead of SOLIDWORKS; no CAD
/// document is opened, created or saved here.
/// </summary>
public sealed class BridgeAssemblyBootstrapTests
{
    private static readonly DateTimeOffset Timestamp =
        new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Initialize_EmptyAssembly_WritesVerifiedEmptyBaseline()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Assembly(temp.Path, "new-empty.SLDASM");
        var service = new SolidWorksAssemblyBootstrapService(_ => EmptyRead(path));

        var result = service.Initialize(path, Timestamp);

        Assert.True(result.Success, result.Error);
        Assert.Equal(0, result.ComponentCount);
        Assert.True(result.LiveInventoryVerified);
        Assert.True(result.StateVerified);
        Assert.Equal("1.1.0", result.SchemaVersion);

        var state = BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(path), out var error);
        Assert.NotNull(state);
        Assert.Equal("new-empty.SLDASM", state!.AssemblyFileName);
        Assert.Empty(state.Entities);
        Assert.Null(state.Board);
        Assert.Null(state.ActiveSyncId);
        Assert.Null(state.ConfirmedPackageId);
        var entry = Assert.Single(state.History);
        Assert.Equal(BridgeSyncStatus.Verified, entry.Status);
        Assert.True(entry.Verified);
        Assert.Equal("bootstrapped-empty-assembly", entry.ResultStatus);
        Assert.Equal(entry.SyncId, state.ConfirmedSyncId);
        Assert.Empty(entry.After!.Entities);
        Assert.Null(entry.After.Board);

        var health = new BridgeSyncDiagnosticsService().Diagnose(path, Array.Empty<SolidWorksAssemblyComponentSnapshot>());
        Assert.True(health.RepeatSyncAllowed);
        Assert.True(health.ActualAssemblyVerified);
        Assert.Empty(health.BlockingReasons);
        Assert.Empty(health.Uncertainties);
    }

    [Fact]
    public void Initialize_NonEmptyAssembly_RefusesToClaimUserContent()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Assembly(temp.Path, "occupied.SLDASM");
        var component = new SolidWorksAssemblyComponentSnapshot(
            "USER-PART",
            "user.SLDPRT",
            Matrix4x4D.Identity,
            false);
        var service = new SolidWorksAssemblyBootstrapService(_ => new SolidWorksAssemblyReadResult(
            true,
            new[] { component },
            Array.Empty<string>(),
            null,
            VerifiedLifecycle(path)));

        var result = service.Initialize(path, Timestamp);

        Assert.False(result.Success);
        Assert.Contains("user content", result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(BridgeAssemblyState.SidePathFor(path)));
    }

    [Fact]
    public void Initialize_ExistingState_IsNeverOverwrittenOrEvenInspected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Assembly(temp.Path, "already-owned.SLDASM");
        var sidePath = BridgeAssemblyState.SidePathFor(path);
        File.WriteAllText(sidePath, "existing-state");
        var inspected = false;
        var service = new SolidWorksAssemblyBootstrapService(_ =>
        {
            inspected = true;
            return EmptyRead(path);
        });

        var result = service.Initialize(path, Timestamp);

        Assert.False(result.Success);
        Assert.Contains("never overwrites", result.Error, StringComparison.Ordinal);
        Assert.False(inspected);
        Assert.Equal("existing-state", File.ReadAllText(sidePath));
    }

    [Fact]
    public void Initialize_AlreadyOpenAssembly_RefusesLiveDocument()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Assembly(temp.Path, "open.SLDASM");
        var read = EmptyRead(path) with
        {
            Warnings = new[] { "The assembly was already open; its live in-memory inventory was inspected." },
        };
        var service = new SolidWorksAssemblyBootstrapService(_ => read);

        var result = service.Initialize(path, Timestamp);

        Assert.False(result.Success);
        Assert.Contains("already open", result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(BridgeAssemblyState.SidePathFor(path)));
    }

    [Fact]
    public void Initialize_BaselineOrCleanupFailure_RefusesToWriteState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Assembly(temp.Path, "unverified.SLDASM");
        var read = EmptyRead(path) with
        {
            Lifecycle = new SolidWorksDocumentLifecycle(
                0,
                1,
                0,
                1,
                new[] { "unknown document left open" },
                SolidWorksCleanupStatus.Incomplete),
        };
        var service = new SolidWorksAssemblyBootstrapService(_ => read);

        var result = service.Initialize(path, Timestamp);

        Assert.False(result.Success);
        Assert.Contains("not fully closed", result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(BridgeAssemblyState.SidePathFor(path)));
    }

    [Fact]
    public void Initialize_InspectionError_RefusesWithoutState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Assembly(temp.Path, "unreadable.SLDASM");
        var service = new SolidWorksAssemblyBootstrapService(_ => new SolidWorksAssemblyReadResult(
            false,
            Array.Empty<SolidWorksAssemblyComponentSnapshot>(),
            Array.Empty<string>(),
            "The open-document baseline is Unavailable.",
            null));

        var result = service.Initialize(path, Timestamp);

        Assert.False(result.Success);
        Assert.Contains("baseline is Unavailable", result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(BridgeAssemblyState.SidePathFor(path)));
    }

    private static string Assembly(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, "SLDASM");
        return path;
    }

    private static SolidWorksAssemblyReadResult EmptyRead(string path) =>
        new(
            true,
            Array.Empty<SolidWorksAssemblyComponentSnapshot>(),
            Array.Empty<string>(),
            null,
            VerifiedLifecycle(path));

    private static SolidWorksDocumentLifecycle VerifiedLifecycle(string path) =>
        new(
            0,
            1,
            1,
            0,
            Array.Empty<string>(),
            SolidWorksCleanupStatus.Verified);
}
