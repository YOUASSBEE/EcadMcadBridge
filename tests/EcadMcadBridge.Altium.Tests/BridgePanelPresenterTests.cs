using EcadMcadBridge.Altium.UI;
using Xunit;

namespace EcadMcadBridge.Altium.Tests;

public sealed class BridgePanelPresenterTests
{
    private static readonly DateTimeOffset FixedTime =
        new(2026, 12, 1, 12, 0, 0, TimeSpan.FromHours(3));

    [Fact]
    public async Task Refresh_BuildsComponentBrowserFromBoardAndPreview()
    {
        var (presenter, backend, board) = CreatePresenter();
        backend.Preview = Preview(
            Component("R1", "component-1", "Replace", geometry: "changed",
                currentPart: "old.SLDPRT", expectedPart: "new.SLDPRT"),
            Component("R2", "component-2", "NoOp", side: "Bottom", geometry: "unchanged"));

        await presenter.RefreshAsync();

        Assert.Equal(1, board.ReadCalls);
        Assert.Equal(1, board.ExportCalls);
        Assert.Equal(1, backend.PreviewCalls);
        Assert.Equal(BridgePanelState.PreviewAvailable, presenter.Snapshot.State);
        Assert.True(presenter.Snapshot.CanSynchronize);
        Assert.Equal(2, presenter.Snapshot.Components.Count);
        var r1 = presenter.Snapshot.Components.Single(item => item.Designator == "R1");
        Assert.Equal("component-1", r1.ComponentId);
        Assert.Equal("Top", r1.Side);
        Assert.Equal("Changed", r1.SyncStatusText);
        Assert.Equal("Stale", r1.GeometryText);
        Assert.Equal("occ-R1", r1.SolidWorksOccurrence);
        var r2 = presenter.Snapshot.Components.Single(item => item.Designator == "R2");
        Assert.Equal("Bottom", r2.Side);
        Assert.Equal("Synchronized", r2.SyncStatusText);
        Assert.NotEmpty(presenter.Snapshot.Log);
    }

    [Fact]
    public async Task SearchAndFilters_ApplyToComponentBrowser()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(
            Component("R1", "component-1", "Replace", geometry: "changed"),
            Component("R2", "component-2", "NoOp", side: "Bottom", geometry: "unchanged"));
        await presenter.RefreshAsync();

        presenter.SetFilter("R1", "All", "All");
        Assert.Single(presenter.Snapshot.FilteredComponents);
        Assert.Equal("R1", presenter.Snapshot.FilteredComponents[0].Designator);

        presenter.SetFilter(string.Empty, "Bottom", "All");
        Assert.Single(presenter.Snapshot.FilteredComponents);
        Assert.Equal("R2", presenter.Snapshot.FilteredComponents[0].Designator);

        presenter.SetFilter(string.Empty, "All", "Changed");
        Assert.Single(presenter.Snapshot.FilteredComponents);
        Assert.Equal("R1", presenter.Snapshot.FilteredComponents[0].Designator);
    }

    [Fact]
    public async Task Preview_ShowsAllChangeSetGroupsAndEvidence()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(
            Component("R1", "component-1", "Add", currentPart: null, expectedPart: "r1.SLDPRT",
                expectedOccurrence: "BRIDGE-ADD"),
            Component("R2", "component-2", "Replace", geometry: "changed",
                currentPart: "old.SLDPRT", expectedPart: "new.SLDPRT",
                currentTransform: "1,0,0,0", expectedTransform: "0,1,0,0"),
            Component("R3", "component-3", "Remove"),
            Component("R4", "component-4", "NoOp"));
        await presenter.RefreshAsync();

        Assert.Equal(4, presenter.Snapshot.Changes.Count);
        Assert.Contains(presenter.Snapshot.Changes, item => item.Group == BridgeChangeGroup.Added);
        Assert.Contains(presenter.Snapshot.Changes, item => item.Group == BridgeChangeGroup.Changed);
        Assert.Contains(presenter.Snapshot.Changes, item => item.Group == BridgeChangeGroup.Removed);
        Assert.Contains(presenter.Snapshot.Changes, item => item.Group == BridgeChangeGroup.Unchanged);
        var changed = presenter.Snapshot.Changes.Single(item => item.Group == BridgeChangeGroup.Changed);
        Assert.Equal("old.SLDPRT", changed.CurrentGeometry);
        Assert.Equal("new.SLDPRT", changed.ExpectedGeometry);
        Assert.Equal("1,0,0,0", changed.CurrentTransform);
        Assert.Equal("0,1,0,0", changed.ExpectedTransform);
        Assert.Equal("BRIDGE-ADD", presenter.Snapshot.Changes
            .Single(item => item.Group == BridgeChangeGroup.Added).ExpectedOccurrence);
    }

    [Fact]
    public async Task Refresh_WithoutSolidWorks_IsNotConnectedAndNotReady()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Status = new BridgeSolidWorksStatus(
            false, "No running SOLIDWORKS instance.", null, null, null, null, null, null, null, null);

        await presenter.RefreshAsync();

        Assert.Equal(BridgePanelState.NotConnected, presenter.Snapshot.State);
        Assert.False(presenter.Snapshot.CanSynchronize);
        Assert.Contains("No running SOLIDWORKS", presenter.Snapshot.StatusMessage);
    }

    [Fact]
    public async Task ConnectedWithoutAssembly_IsNotReady()
    {
        var board = new FakeBoardSource();
        var backend = new FakeBackend
        {
            Status = new BridgeSolidWorksStatus(
                true, "Connected.", "34.3.2", "34/34/0", "Part.SLDPRT", "part",
                @"C:\work\Part.SLDPRT", null, null, "not_checked"),
        };
        var presenter = new BridgePanelPresenter(
            board, backend, new FakeReportLauncher(), new BridgeUiSettings(), now: () => FixedTime);

        await presenter.RefreshAsync();

        Assert.Equal(BridgePanelState.NotConnected, presenter.Snapshot.State);
        Assert.False(presenter.Snapshot.CanSynchronize);
        Assert.Contains("no assembly", presenter.Snapshot.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MissingGeometry_IsVisibleAndBlocksSynchronization()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(canApply: false,
            Blocking("SW-PKG-001", "Geometry is missing for R1."),
            Component("R1", "component-1", "Block", geometry: "absent", packageState: "absent"));
        await presenter.RefreshAsync();

        var row = presenter.Snapshot.Components.Single(item => item.Designator == "R1");
        Assert.True(row.HasMissingGeometry);
        Assert.Equal(BridgeGeometryStatus.Missing, row.Geometry);
        Assert.Equal("Missing geometry", row.SyncStatusText);
        Assert.Contains(presenter.Snapshot.Changes, item => item.Group == BridgeChangeGroup.MissingGeometry);
        Assert.False(presenter.Snapshot.CanSynchronize);
        Assert.Contains(presenter.Snapshot.BlockedReasons, item => item.Contains("Geometry is missing"));
    }

    [Fact]
    public async Task IdentityConflict_IsVisibleAndNeverHiddenBehindDesignator()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(canApply: false,
            Blocking("SW-SYNC-001", "Identity is unproven."),
            Component("R1", "component-1", "Conflict", ownership: "unproven",
                classification: "IdentityUnresolved"));
        await presenter.RefreshAsync();

        var row = presenter.Snapshot.Components.Single(item => item.Designator == "R1");
        Assert.True(row.HasIdentityConflict);
        Assert.Equal("Identity conflict", row.SyncStatusText);
        Assert.Contains(presenter.Snapshot.Changes,
            item => item.Group == BridgeChangeGroup.IdentityConflict);
        Assert.False(presenter.Snapshot.CanSynchronize);
    }

    [Fact]
    public async Task PlacementBlock_IsVisibleWithD024D026Reason()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(canApply: false,
            Blocking("SW-PLC-006", "Placement change is not applied silently."),
            Component("R1", "component-1", "Block", placement: "changed",
                classification: "PlacementChanged", reasonCode: "SW-PLC-006",
                reasons: new[] { "Placement change is not applied silently." }));
        await presenter.RefreshAsync();

        Assert.Contains(presenter.Snapshot.Changes, item => item.Group == BridgeChangeGroup.Blocked);
        Assert.Contains(presenter.Snapshot.BlockedReasons,
            item => item.Contains("D-024/D-026 placement fail-closed"));
        Assert.False(presenter.Snapshot.CanSynchronize);
    }

    [Fact]
    public async Task LongPreviewOperation_ShowsProgressWithoutBlocking()
    {
        var (presenter, backend, _) = CreatePresenter();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = new TaskCompletionSource<BridgePreviewData>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        backend.PreviewHandler = _ =>
        {
            started.TrySetResult();
            return completion.Task;
        };
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));

        var refresh = presenter.RefreshAsync();
        await started.Task;

        Assert.True(presenter.Snapshot.IsBusy);
        Assert.Contains("preview", presenter.Snapshot.ProgressText, StringComparison.OrdinalIgnoreCase);

        completion.SetResult(backend.Preview);
        await refresh;

        Assert.False(presenter.Snapshot.IsBusy);
        Assert.Equal(BridgePanelState.PreviewAvailable, presenter.Snapshot.State);
    }

    [Fact]
    public async Task Cancel_DuringSynchronization_ReportsRecoveryRequired()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        await presenter.RefreshAsync();

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        backend.ApplyHandler = async cancellationToken =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        };

        var synchronize = presenter.SynchronizeAsync();
        await started.Task;
        presenter.Cancel();
        await synchronize;

        Assert.Equal(BridgePanelState.RecoveryRequired, presenter.Snapshot.State);
        Assert.Contains(presenter.Snapshot.Log, item => item.Operation == "Cancel");
        Assert.False(presenter.Snapshot.IsBusy);
    }

    [Fact]
    public async Task BackendError_IsShownInThePanel()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.PreviewHandler = _ => throw new BridgeUiException("The preview service failed.");
        backend.Preview = Preview(Component("R1", "component-1", "Replace"));

        await presenter.RefreshAsync();

        Assert.Equal(BridgePanelState.Error, presenter.Snapshot.State);
        Assert.Contains("preview service failed", presenter.Snapshot.StatusMessage);
        Assert.Contains(presenter.Snapshot.Log, item => item.Result == "Failed");
    }

    [Fact]
    public async Task RefreshPreview_CanBeRepeated()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        await presenter.RefreshAsync();
        await presenter.RefreshPreviewAsync();

        Assert.Equal(2, backend.PreviewCalls);
        Assert.Equal(BridgePanelState.PreviewAvailable, presenter.Snapshot.State);
    }

    [Fact]
    public async Task NoChanges_DisplaySynchronizedAndDisableSynchronize()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "NoOp", geometry: "unchanged"));
        await presenter.RefreshAsync();

        Assert.Equal(BridgePanelState.Synchronized, presenter.Snapshot.State);
        Assert.False(presenter.Snapshot.CanSynchronize);
        Assert.Contains("No changes", presenter.Snapshot.SyncSummary);
    }

    [Fact]
    public async Task RecoveryResult_IsShownAsRecoveryRequired()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        backend.Apply = new BridgeApplyData(
            "RecoveryRequired", false, false, Array.Empty<string>(),
            new[] { "A mutation failed." }, Array.Empty<string>(), "Recovery is required.", "p1", null, "result.json");
        await presenter.RefreshAsync();
        await presenter.SynchronizeAsync();

        Assert.Equal(BridgePanelState.RecoveryRequired, presenter.Snapshot.State);
        Assert.Contains("Recovery is required", presenter.Snapshot.StatusMessage);
        Assert.False(presenter.Snapshot.CanSynchronize);
    }

    [Fact]
    public async Task SuccessfulSynchronization_UpdatesUiAndRefreshesPreview()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        backend.Apply = new BridgeApplyData(
            "Verified", true, true, new[] { "Replace component-1" }, Array.Empty<string>(),
            Array.Empty<string>(), "Verified after reopen.", "p1", null, "apply.json");
        var updates = 0;
        presenter.Changed += (_, _) => updates++;
        await presenter.RefreshAsync();
        backend.Preview = Preview(Component("R1", "component-1", "NoOp", geometry: "unchanged"));
        await presenter.SynchronizeAsync();

        Assert.True(updates > 0);
        Assert.Equal(BridgePanelState.Synchronized, presenter.Snapshot.State);
        Assert.Contains(presenter.Snapshot.Log, item => item.Result == "Verified");
        Assert.Equal(2, backend.PreviewCalls); // initial preview + refresh after apply
    }

    [Fact]
    public async Task PrepareGeometry_UpdatesSelectedComponents()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(
            Component("R1", "component-1", "Replace", geometry: "changed"),
            Component("R2", "component-2", "NoOp", geometry: "unchanged"));
        await presenter.RefreshAsync();

        await presenter.PrepareGeometryAsync(new[] { "R1" });

        Assert.Equal(1, backend.PrepareCalls);
        Assert.Equal("Prepared", presenter.Snapshot.Components
            .Single(item => item.Designator == "R1").GeometryText);
        Assert.Contains(presenter.Snapshot.Log, item => item.Operation == "Prepare Geometry");
    }

    [Fact]
    public async Task PrepareGeometryFailure_ShowsInvalidOrFailed()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        backend.Preparation = new BridgePreparationData(
            false, 0, 0,
            new[] { new BridgePreparationTaskStatus("task:1", "fp", "Invalidated", 1.0, "invalid STEP") },
            new[] { "invalid STEP" }, "prepare.json");
        await presenter.RefreshAsync();

        await presenter.PrepareGeometryAsync(new[] { "R1" });

        Assert.Equal("Invalid", presenter.Snapshot.Components
            .Single(item => item.Designator == "R1").GeometryText);
        Assert.Equal(BridgePanelState.Error, presenter.Snapshot.State);
        Assert.Contains(presenter.Snapshot.Log, item => item.Result == "Invalidated");
    }

    [Fact]
    public async Task Reconcile_ConfirmedStateReturnsToReady()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        await presenter.RefreshAsync();

        await presenter.ReconcileAsync();

        Assert.Equal(1, backend.ReconcileCalls);
        Assert.Equal(BridgePanelState.Synchronized, presenter.Snapshot.State);
        Assert.False(presenter.Snapshot.CanSynchronize);
        Assert.Contains(presenter.Snapshot.Log, item => item.Operation == "Reconcile");
    }

    [Fact]
    public async Task AssemblyPathChange_ClearsPreviewAndDisablesSynchronize()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        await presenter.RefreshAsync();
        Assert.True(presenter.Snapshot.CanSynchronize);

        presenter.UpdateAssemblyPath(@"C:\work\Other.SLDASM");

        Assert.False(presenter.Snapshot.CanSynchronize);
        Assert.Null(presenter.Snapshot.PreviewId);
        Assert.Equal(BridgePanelState.Ready, presenter.Snapshot.State);
    }

    private static (BridgePanelPresenter Presenter, FakeBackend Backend, FakeBoardSource Board)
        CreatePresenter()
    {
        var board = new FakeBoardSource();
        var backend = new FakeBackend();
        var presenter = new BridgePanelPresenter(
            board,
            backend,
            new FakeReportLauncher(),
            new BridgeUiSettings(AssemblyPath: @"C:\work\Main.SLDASM"),
            now: () => FixedTime);
        return (presenter, backend, board);
    }

    private static BridgePreviewData Preview(
        params BridgePreviewComponent[] components) =>
        Preview(canApply: true, blockingReasons: Array.Empty<BridgePreviewDiagnostic>(), components);

    private static BridgePreviewData Preview(
        bool canApply,
        BridgePreviewDiagnostic? blocking = null,
        params BridgePreviewComponent[] components)
    {
        var diagnostics = blocking is null
            ? Array.Empty<BridgePreviewDiagnostic>()
            : new[] { blocking };
        return Preview(canApply, diagnostics, components);
    }

    private static BridgePreviewData Preview(
        bool canApply,
        IReadOnlyList<BridgePreviewDiagnostic> blockingReasons,
        params BridgePreviewComponent[] components)
    {
        var mutations = components.Count(item =>
            item.Action is "Add" or "Remove" or "Replace"
            || string.Equals(item.Geometry, "changed", StringComparison.OrdinalIgnoreCase));
        return new BridgePreviewData(
            "ecad-mcad-bridge/solidworks-sync-preview",
            "1.0.0",
            "preview-1",
            @"C:\work\Main.SLDASM",
            @"C:\packages\p1",
            canApply,
            canApply ? "Ready." : "Blocked.",
            true,
            "verified",
            components,
            Array.Empty<BridgePreviewDecision>(),
            new BridgePreviewSummary(components.Length, components.Length - mutations, 0, 0,
                mutations, 0, 0, 0, mutations, 0),
            blockingReasons,
            Array.Empty<BridgePreviewDiagnostic>(),
            @"C:\work\preview.json");
    }

    private static BridgePreviewComponent Component(
        string designator,
        string componentId,
        string action,
        string side = "Top",
        string geometry = "unchanged",
        string packageState = "present",
        string placement = "preserved",
        string ownership = "bridge-owned",
        string classification = "Unchanged",
        string? currentPart = "part.SLDPRT",
        string? expectedPart = "part.SLDPRT",
        string? currentTransform = null,
        string? expectedTransform = null,
        string? expectedOccurrence = null,
        string? reasonCode = null,
        string[]? reasons = null) =>
        new(
            componentId,
            0,
            designator,
            "occ-" + designator,
            expectedOccurrence ?? "occ-" + designator,
            "present",
            packageState,
            ownership,
            action,
            placement,
            geometry,
            currentPart,
            expectedPart,
            currentTransform,
            expectedTransform,
            classification,
            reasonCode,
            null,
            action is "Add" or "Replace" or "Remove",
            action is "Add" or "Replace" or "Remove",
            reasons ?? Array.Empty<string>());

    private static BridgePreviewDecision Decision(
        string componentId,
        string occurrence,
        string classification,
        string action,
        string reasonCode,
        string evidence) =>
        new(componentId, 0, occurrence, classification, action, reasonCode, evidence, true, "fp");

    private static BridgePreviewDiagnostic Blocking(string code, string message) =>
        new(code, "Error", message, null);

    private sealed class FakeBoardSource : IBridgeBoardSource
    {
        public BridgeBoardSnapshot Board { get; set; } = new(
            "TestProject",
            @"C:\work\Main.PcbDoc",
            new[]
            {
                new BridgeBoardComponent("R1", "component-1", "0402", "Top", 1.0, 2.0, 0.0, "u1", "R"),
                new BridgeBoardComponent("R2", "component-2", "0603", "Bottom", 3.0, 4.0, 90.0, "u2", "C"),
            },
            Array.Empty<string>());

        public BridgePackageExport Export { get; set; } =
            new(true, @"C:\packages\p1", "Exchange Package written.");

        public Exception? ReadError { get; set; }

        public int ReadCalls { get; private set; }

        public int ExportCalls { get; private set; }

        public Task<BridgeBoardSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            ReadCalls++;
            if (ReadError is not null)
                return Task.FromException<BridgeBoardSnapshot>(ReadError);
            return Task.FromResult(Board);
        }

        public Task<BridgePackageExport> ExportAsync(CancellationToken cancellationToken)
        {
            ExportCalls++;
            return Task.FromResult(Export);
        }
    }

    private sealed class FakeBackend : IBridgeUiBackend
    {
        public BridgeSolidWorksStatus Status { get; set; } = new(
            true, "Connected.", "34.3.2", "34/34/0", "Main.SLDASM", "assembly",
            @"C:\work\Main.SLDASM", 4, @"C:\work\Main.SLDASM", "Healthy:not_verified");

        public BridgePreviewData Preview { get; set; } = BridgePanelPresenterTests.Preview(
            BridgePanelPresenterTests.Component("R1", "component-1", "NoOp"));

        public BridgePreparationData Preparation { get; set; } = new(
            true, 1, 0,
            new[] { new BridgePreparationTaskStatus("task:1", "fp", "Prepared", 5.0, null) },
            Array.Empty<string>(), "prepare.json");

        public BridgeApplyData Apply { get; set; } = new(
            "Verified", true, true, Array.Empty<string>(), Array.Empty<string>(),
            Array.Empty<string>(), "Verified.", "preview-1", null, "apply.json");

        public BridgeReconcileData Reconcile { get; set; } = new(
            "VerifiedApplied", true, Array.Empty<string>(), Array.Empty<string>(),
            "Confirmed.", "preview-1", "reconcile.json");

        public Func<CancellationToken, Task<BridgePreviewData>>? PreviewHandler { get; set; }

        public Func<CancellationToken, Task<BridgeApplyData>>? ApplyHandler { get; set; }

        public int PreviewCalls { get; private set; }

        public int ApplyCalls { get; private set; }

        public int PrepareCalls { get; private set; }

        public int ReconcileCalls { get; private set; }

        public Task<BridgeSolidWorksStatus> GetStatusAsync(
            string? assemblyPath,
            CancellationToken cancellationToken) =>
            Task.FromResult(Status);

        public Task<BridgePreviewData> GetPreviewAsync(
            string packageDirectory,
            string assemblyPath,
            CancellationToken cancellationToken)
        {
            PreviewCalls++;
            return PreviewHandler is null
                ? Task.FromResult(Preview)
                : PreviewHandler(cancellationToken);
        }

        public Task<BridgePreparationData> PrepareAsync(
            string previewJsonPath,
            IReadOnlyList<string> designators,
            CancellationToken cancellationToken)
        {
            PrepareCalls++;
            return Task.FromResult(Preparation);
        }

        public Task<BridgeApplyData> ApplyAsync(
            string assemblyPath,
            string previewJsonPath,
            CancellationToken cancellationToken)
        {
            ApplyCalls++;
            return ApplyHandler is null
                ? Task.FromResult(Apply)
                : ApplyHandler(cancellationToken);
        }

        public Task<BridgeReconcileData> ReconcileAsync(
            string assemblyPath,
            string previewJsonPath,
            CancellationToken cancellationToken)
        {
            ReconcileCalls++;
            return Task.FromResult(Reconcile);
        }
    }

    private sealed class FakeReportLauncher : IBridgeReportLauncher
    {
        public bool TryOpen(string path, out string error)
        {
            error = string.Empty;
            return true;
        }
    }
}
