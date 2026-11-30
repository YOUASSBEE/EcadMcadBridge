using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

/// <summary>
/// Service execution-path tests with typed interop test doubles. The doubles mutate their own
/// component model, so save/reopen verification reads back real state changes instead of a
/// pre-programmed success flag.
/// </summary>
public sealed class SolidWorksAssemblySyncExecutionTests
{
    private static readonly Matrix4x4D StoredTransform = Matrix4x4D.CreateTranslation(12.5, 34.25, 1.0);
    private static readonly Matrix4x4D ChangedTransform = Matrix4x4D.CreateTranslation(99, 99, 1.0);

    [Fact]
    public void AddPath_MutatesSavesReopensAndCommitsState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var request = setup.Placement.Requests[0];
        var expectedName = SolidWorksAssemblySyncPlanner.BuildOccurrenceName(
            request.ComponentId,
            request.BodyOrdinal);
        var boardPath = Path.Combine(temp.Path, "board.SLDPRT");
        var board = new FakeComponent(
            SolidWorksPlacedAssemblyService.BoardOccurrenceName,
            boardPath,
            StoredTransform,
            isFixed: true);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath, new[] { board });
        var state = State(
            setup.AssemblyPath,
            Array.Empty<BridgeAssemblyEntity>(),
            new BridgeAssemblyBoardEntity(
                SolidWorksPlacedAssemblyService.BoardOccurrenceName,
                "board.SLDPRT",
                StoredTransform));
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement,
            new SolidWorksPlacedBoardOccurrence(boardPath, StoredTransform));

        Assert.True(
            result.Success,
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code)));
        Assert.Equal("ok", result.Status);
        Assert.Equal(1, result.Added);
        Assert.Equal(1, assembly.SaveCalls);
        Assert.Equal(2, assembly.Components.Count);
        Assert.Contains(assembly.Components, item => item.Name == expectedName);
        var committed = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out var error);
        Assert.NotNull(committed);
        Assert.Equal(string.Empty, error);
        var entity = Assert.Single(committed!.Entities);
        Assert.Equal(expectedName, entity.OccurrenceName);
        Assert.Equal(BridgeAssemblyEntityStatus.Active, entity.Status);
        Assert.NotEqual(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
    }

    [Fact]
    public void PartialMutationFailure_DoesNotSaveOrCommitState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 2);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        assembly.AddFailureAtCall = 2;
        var state = State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null);
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.False(result.Success);
        Assert.Equal("uncertain", result.Status);
        Assert.Equal(1, result.Added);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-112");
        Assert.Equal(0, assembly.SaveCalls);
        Assert.Equal(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
    }

    [Fact]
    public void ReopenFailure_ReportsVerificationFailed_AndKeepsPreviousState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        var state = State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null);
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly, allowAssemblyOpen: open => open == 1);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.False(result.Success);
        Assert.True(
            result.Status == "verification_failed",
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code)));
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-144");
        Assert.Equal(1, assembly.SaveCalls);
        Assert.Equal(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
    }

    [Fact]
    public void ChangedBoardPlacement_FailsBeforeGeometryReplacementOrSave()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var request = setup.Placement.Requests[0];
        var componentName = SolidWorksAssemblySyncPlanner.BuildOccurrenceName(
            request.ComponentId,
            request.BodyOrdinal);
        var entity = new BridgeAssemblyEntity(
            request.ComponentId,
            request.BodyOrdinal,
            request.Designator,
            componentName,
            "old.SLDPRT",
            request.Transform,
            BridgeAssemblyEntityStatus.Active);
        var component = new FakeComponent(
            componentName,
            Path.Combine(temp.Path, "old.SLDPRT"),
            request.Transform);
        var board = new FakeComponent(
            SolidWorksPlacedAssemblyService.BoardOccurrenceName,
            Path.Combine(temp.Path, "board.SLDPRT"),
            StoredTransform,
            isFixed: true);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath, new[] { component, board });
        var state = State(
            setup.AssemblyPath,
            new[] { entity },
            new BridgeAssemblyBoardEntity(
                SolidWorksPlacedAssemblyService.BoardOccurrenceName,
                "board.SLDPRT",
                StoredTransform));
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement,
            new SolidWorksPlacedBoardOccurrence(
                Path.Combine(temp.Path, "board.SLDPRT"),
                ChangedTransform));

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-148");
        Assert.Equal(0, component.ReplaceCalls);
        Assert.Equal(0, assembly.SaveCalls);
        Assert.Equal(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
    }

    [Fact]
    public void UserOccurrence_FailsBeforeAnySave()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var request = setup.Placement.Requests[0];
        var part = Path.GetFileName(request.NativePartPath);
        var entity = new BridgeAssemblyEntity(
            request.ComponentId,
            request.BodyOrdinal,
            request.Designator,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(request.ComponentId, request.BodyOrdinal),
            part,
            StoredTransform,
            BridgeAssemblyEntityStatus.Active);
        var component = new FakeComponent(entity.OccurrenceName, request.NativePartPath, StoredTransform);
        var board = new FakeComponent(
            SolidWorksPlacedAssemblyService.BoardOccurrenceName,
            Path.Combine(temp.Path, "board.SLDPRT"),
            StoredTransform,
            isFixed: true);
        var user = new FakeComponent("USER-1", Path.Combine(temp.Path, "user.SLDPRT"), StoredTransform);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath, new[] { component, board, user });
        var state = State(
            setup.AssemblyPath,
            new[] { entity },
            new BridgeAssemblyBoardEntity(
                SolidWorksPlacedAssemblyService.BoardOccurrenceName,
                "board.SLDPRT",
                StoredTransform));
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement,
            new SolidWorksPlacedBoardOccurrence(Path.Combine(temp.Path, "board.SLDPRT"), StoredTransform));

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-149");
        Assert.Equal(0, component.ReplaceCalls);
        Assert.Equal(0, assembly.SaveCalls);
        Assert.Equal(3, assembly.Components.Count);
        Assert.Equal(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
    }

    [Fact]
    public void UnverifiedCleanup_FailsAfterSaveInsteadOfClaimingSuccess()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        var state = State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null);
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var unknown = new FakePartDocument(Path.Combine(temp.Path, "user-open.SLDPRT"));
        var (solidWorks, _) = SolidWorksFor(
            assembly,
            postBaselineDocuments: new object[] { unknown.Proxy },
            postBaselineFromCall: 4);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.False(result.Success);
        Assert.True(
            result.Status == "failed",
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code + "=" + item.Message)));
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-CLEANUP-STATUS");
        Assert.Equal(1, assembly.SaveCalls);
        Assert.NotEqual(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
    }

    [Fact]
    public void UnavailableBaseline_FailsBeforeOpeningTheTarget()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var state = State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null);
        WriteState(setup.AssemblyPath, state);
        var (solidWorks, recorder) = SolidWorksFor(
            new FakeAssemblyDocument(setup.AssemblyPath),
            baseline: new object[] { new object() });

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-150");
        Assert.DoesNotContain("OpenDoc6", recorder.Calls);
        Assert.DoesNotContain("Save3", recorder.Calls);
    }

    private static SetupData Setup(string directory, int componentCount)
    {
        var package = SolidWorksAssemblySyncServiceTests.WritePackage(directory, componentCount);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            package.Read,
            package.Directory,
            Path.Combine(directory, "native"));
        var placement = SolidWorksPlacementRequestBuilder.Build(
            package.Read,
            importPlan,
            maxComponents: int.MaxValue);
        Assert.True(placement.IsValid);
        foreach (var request in placement.Requests)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(request.NativePartPath)!);
            File.WriteAllText(request.NativePartPath, string.Empty);
        }

        var assemblyPath = Path.Combine(directory, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, "SLDASM");
        return new SetupData(package.Read, package.Directory, importPlan, placement, assemblyPath);
    }

    private static BridgeAssemblyState State(
        string assemblyPath,
        IReadOnlyList<BridgeAssemblyEntity> entities,
        BridgeAssemblyBoardEntity? board) =>
        new(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            Path.GetFileName(assemblyPath),
            entities,
            board);

    private static void WriteState(string assemblyPath, BridgeAssemblyState state) =>
        BridgeAssemblyStateStore.Write(BridgeAssemblyState.SidePathFor(assemblyPath), state);

    private static (ISldWorks Proxy, RecordingSldWorksProxy Recorder) SolidWorksFor(
        FakeAssemblyDocument assembly,
        Func<int, bool>? allowAssemblyOpen = null,
        object? baseline = null,
        object[]? postBaselineDocuments = null,
        int postBaselineFromCall = int.MaxValue)
    {
        var mathUtility = new FakeMathUtility();
        var assemblyOpens = 0;
        var documentReads = 0;
        return RecordingSldWorksProxy.Create((method, args) =>
        {
            switch (method)
            {
                case "GetDocuments":
                    documentReads++;
                    if (documentReads == 1)
                        return baseline ?? Array.Empty<object>();
                    return documentReads >= postBaselineFromCall
                        ? postBaselineDocuments ?? Array.Empty<object>()
                        : Array.Empty<object>();
                case "GetOpenDocument":
                    return null;
                case "OpenDoc6":
                    var documentType = args is { Length: > 1 } && args[1] is int value ? value : 0;
                    if (documentType == (int)swDocumentTypes_e.swDocASSEMBLY)
                    {
                        assemblyOpens++;
                        return allowAssemblyOpen is null || allowAssemblyOpen(assemblyOpens)
                            ? assembly.Proxy
                            : null;
                    }
                    return new FakePartDocument(args?[0] as string ?? string.Empty).Proxy;
                case "GetMathUtility":
                    return mathUtility.Proxy;
                case "ActivateDoc3":
                    if (args is { Length: > 3 })
                        args[3] = 0;
                    return assembly.Proxy;
                default:
                    return null;
            }
        });
    }

    private sealed record SetupData(
        EcadMcadBridge.Core.Packaging.PackageReadResult Read,
        string Directory,
        SolidWorksImportPlan ImportPlan,
        SolidWorksPlacementPlan Placement,
        string AssemblyPath);
}
