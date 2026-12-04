using EcadMcadBridge.Altium.UI;
using EcadMcadBridge.Core.Snapshots;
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
    public async Task Refresh_PrefersActiveAssemblyOverAStaleConfiguredPath()
    {
        var board = new FakeBoardSource();
        var backend = new FakeBackend
        {
            Status = new BridgeSolidWorksStatus(
                true, "Connected.", "34.3.2", "34/34/0", "Active.SLDASM", "assembly",
                @"C:\work\Active.SLDASM", 1, @"C:\work\Active.SLDASM", "Healthy:verified"),
        };
        var presenter = new BridgePanelPresenter(
            board, backend, new FakeReportLauncher(),
            new BridgeUiSettings(AssemblyPath: @"C:\work\Stale.SLDASM"));

        await presenter.RefreshAsync();

        Assert.Equal(@"C:\work\Active.SLDASM", presenter.Snapshot.Settings.AssemblyPath);
    }

    [Fact]
    public async Task MissingCli_ShowsIndependentStatusesAndSkipsBackend()
    {
        var board = new FakeBoardSource();
        var backend = new FakeBackend();
        var resolver = new FakeCliResolver
        {
            Status = new BridgeCliStatus(BridgeCliState.Missing, "Bridge CLI is missing."),
        };
        var presenter = new BridgePanelPresenter(
            board, backend, new FakeReportLauncher(), new BridgeUiSettings(),
            backendFactory: new FakeBackendFactory(backend), cliResolver: resolver);

        await presenter.RefreshAsync();

        Assert.Equal(BridgeCliState.Missing, presenter.Snapshot.Cli!.State);
        Assert.False(presenter.Snapshot.SolidWorks.Checked);
        Assert.False(presenter.Snapshot.SolidWorks.Connected);
        Assert.Equal(BridgePanelState.Error, presenter.Snapshot.State);
        Assert.Equal(BridgeReadiness.Blocked, presenter.Snapshot.Readiness);
        Assert.Contains("Bridge CLI is missing", presenter.Snapshot.StatusMessage);
        Assert.Equal(0, backend.StatusCalls);
        Assert.Equal(1, board.ReadCalls);
        Assert.Equal(0, board.ExportCalls);
    }

    [Fact]
    public async Task AvailableCliAndSolidWorks_MakesBridgeReady()
    {
        var board = new FakeBoardSource();
        var backend = new FakeBackend();
        var resolver = new FakeCliResolver
        {
            Status = new BridgeCliStatus(
                BridgeCliState.Available, "Available.", @"C:\tools\bridge.exe", "0.4.1",
                BridgeCliSource.InstallationManifest),
        };
        var factory = new FakeBackendFactory(backend);
        var presenter = new BridgePanelPresenter(
            board, backend, new FakeReportLauncher(), new BridgeUiSettings(),
            backendFactory: factory, cliResolver: resolver);

        await presenter.RefreshAsync();

        Assert.Contains(@"C:\tools\bridge.exe", factory.Created);
        Assert.True(presenter.Snapshot.Cli!.Available);
        Assert.True(presenter.Snapshot.SolidWorks.Checked);
        Assert.True(presenter.Snapshot.SolidWorks.Connected);
        Assert.Equal(BridgeReadiness.Ready, presenter.Snapshot.Readiness);
        Assert.True(backend.StatusCalls > 0);
    }

    [Fact]
    public void InvalidCliOverride_IsNotMaskedAndBlocksThePanel()
    {
        var board = new FakeBoardSource();
        var backend = new FakeBackend();
        var resolver = new FakeCliResolver
        {
            Handler = settings => string.IsNullOrWhiteSpace(settings.CliPath)
                ? new BridgeCliStatus(BridgeCliState.Available, "Available.", @"C:\tools\bridge.exe", "0.4.1")
                : new BridgeCliStatus(BridgeCliState.InvalidConfiguration,
                    "The configured CLI executable does not exist: " + settings.CliPath),
        };
        var presenter = new BridgePanelPresenter(
            board, backend, new FakeReportLauncher(), new BridgeUiSettings(),
            backendFactory: new FakeBackendFactory(backend), cliResolver: resolver);

        var status = presenter.UpdateCliPath(@"C:\missing\bridge.exe");

        Assert.Equal(BridgeCliState.InvalidConfiguration, status.State);
        Assert.Equal(BridgeCliState.InvalidConfiguration, presenter.Snapshot.Cli!.State);
        Assert.False(presenter.Snapshot.SolidWorks.Checked);
        Assert.Equal(BridgeReadiness.Blocked, presenter.Snapshot.Readiness);
        Assert.Contains(@"C:\missing\bridge.exe", presenter.Snapshot.StatusMessage);
    }

    [Fact]
    public async Task ChangingCliPath_RecreatesBackendWithoutAltiumRestart()
    {
        var board = new FakeBoardSource();
        var backend = new FakeBackend();
        var factory = new FakeBackendFactory(backend);
        var resolver = new FakeCliResolver
        {
            Handler = settings => new BridgeCliStatus(
                BridgeCliState.Available, "Available.",
                settings.CliPath ?? @"C:\tools\a.exe", "0.4.1"),
        };
        var presenter = new BridgePanelPresenter(
            board, backend, new FakeReportLauncher(), new BridgeUiSettings(),
            backendFactory: factory, cliResolver: resolver);

        presenter.UpdateCliPath(@"C:\tools\b.exe");
        await presenter.ValidateCliAsync();

        Assert.Contains(@"C:\tools\b.exe", factory.Created);
        Assert.Equal(@"C:\tools\b.exe", presenter.Snapshot.Settings.CliPath);
        Assert.True(presenter.Snapshot.Cli!.Available);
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
        backend.PreviewAfterApply = Preview(Component("R1", "component-1", "NoOp", geometry: "unchanged"));
        await presenter.SynchronizeAsync();

        Assert.True(updates > 0);
        Assert.Equal(BridgePanelState.Synchronized, presenter.Snapshot.State);
        Assert.Contains(presenter.Snapshot.Log, item => item.Result == "Verified");
        Assert.Equal("Passed", presenter.Snapshot.ExecutionResult);
        Assert.Contains(presenter.Snapshot.Execution,
            item => item.Name == "Save/Reopen verification" &&
                    item.Status == BridgeExecutionStageStatus.Passed);
        Assert.Equal(3, backend.PreviewCalls); // initial + freshness re-check + refresh after apply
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

    [Fact]
    public async Task ExcludeFromPreview_RegeneratesPlanAndMarksTheRow()
    {
        var (presenter, backend, _) = CreatePresenter();
        var initial = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        backend.Preview = initial;
        await presenter.RefreshAsync();
        var excluded = initial with
        {
            ExcludedDesignators = new[] { "R1" },
            Components = new[]
            {
                Component("R1", "component-1", "Preserve", geometry: "unchanged",
                    reasons: new[] { "Excluded by operator; the current occurrence is preserved." }),
            },
        };
        backend.PreviewHandler = _ => Task.FromResult(excluded);

        await presenter.ExcludeFromPreviewAsync("R1");

        Assert.Contains("R1", backend.LastExclusions!);
        Assert.True(presenter.Snapshot.Changes.Single(item => item.Designator == "R1").Excluded);
        Assert.Equal("Excluded", presenter.Snapshot.Components
            .Single(item => item.Designator == "R1").SyncStatusText);
        Assert.Contains(presenter.Snapshot.Log, item => item.Operation == "Exclude");
    }

    [Fact]
    public async Task BlockedComponent_CannotBeExcluded()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(canApply: false,
            Blocking("SW-SYNC-001", "Identity is unproven."),
            Component("R1", "component-1", "Conflict", ownership: "unproven",
                classification: "IdentityUnresolved"));
        await presenter.RefreshAsync();
        string? message = null;
        presenter.Message += (_, value) => message = value;

        await presenter.ExcludeFromPreviewAsync("R1");

        Assert.Contains("Blocked components", message);
        Assert.Equal(1, backend.PreviewCalls);
    }

    [Fact]
    public async Task StalePreview_BlocksSynchronizeUntilRefreshed()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        await presenter.RefreshAsync();

        backend.Preview = backend.Preview with { PreviewId = "preview-2", PlanFingerprint = "plan-2" };
        await presenter.SynchronizeAsync();

        Assert.Equal(0, backend.ApplyCalls);
        Assert.Equal("preview-2", presenter.Snapshot.PreviewId);
        Assert.Contains(presenter.Snapshot.Log, item => item.Result == "PreviewChanged");
    }

    [Fact]
    public async Task DuplicateSynchronization_IsPrevented()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        await presenter.RefreshAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<BridgeApplyData>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        backend.ApplyHandler = async cancellationToken =>
        {
            started.TrySetResult();
            return await release.Task.WaitAsync(cancellationToken);
        };
        string? message = null;
        presenter.Message += (_, value) => message = value;

        var first = presenter.SynchronizeAsync();
        await started.Task;
        await presenter.SynchronizeAsync();

        Assert.Equal(1, backend.ApplyCalls);
        Assert.Contains("Another operation", message);
        release.SetResult(new BridgeApplyData(
            "Verified", true, true, Array.Empty<string>(), Array.Empty<string>(),
            Array.Empty<string>(), "Verified.", "preview-1", null, "apply.json"));
        await first;
    }

    [Fact]
    public async Task Execution_ReportsPartialAndRecoveryRequired()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        await presenter.RefreshAsync();
        backend.Apply = new BridgeApplyData(
            "Uncertain", false, false, new[] { "Replace R1" },
            new[] { "The assembly could not be verified." }, Array.Empty<string>(),
            "The assembly could not be verified.", "preview-1", null, "apply.json");

        await presenter.SynchronizeAsync();

        Assert.Equal("RecoveryRequired", presenter.Snapshot.ExecutionResult);
        Assert.Contains(presenter.Snapshot.Execution,
            item => item.Name == "Final result" &&
                    item.Status == BridgeExecutionStageStatus.RecoveryRequired);
    }

    [Fact]
    public async Task AssemblyOverview_ShowsMappedMissingAndExtraOccurrences()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "NoOp", geometry: "unchanged")) with
        {
            Inventory = new[]
            {
                new BridgeInventoryEntry("BRIDGE-1", "PartA.SLDPRT", "1,0,0", false),
                new BridgeInventoryEntry("USER-OCC", "user.SLDPRT", "1,0,0", false),
            },
            Ownership = new[]
            {
                new BridgeOwnershipEntry("component-1", 0, "R1", "BRIDGE-1", "PartA.SLDPRT", "1,0,0", "active"),
                new BridgeOwnershipEntry("component-2", 0, "R2", "BRIDGE-2", "PartB.SLDPRT", "1,0,0", "active"),
            },
        };
        await presenter.RefreshAsync();

        var overview = presenter.Snapshot.Assembly;
        Assert.Equal(2, overview.OccurrenceCount);
        Assert.Equal(2, overview.EcadIdentityCount);
        Assert.Contains("R2", overview.MissingEcad.Single());
        Assert.Contains("USER-OCC", overview.ExtraOccurrences);
        Assert.Contains(overview.Occurrences, item => item.Status.Contains("extra"));
    }

    [Fact]
    public async Task MultiSelect_IsRetainedByThePresenter()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(
            Component("R1", "component-1", "Replace", geometry: "changed"),
            Component("R2", "component-2", "NoOp", side: "Bottom"));
        await presenter.RefreshAsync();

        presenter.SetSelection(new[] { "R1", "R2" });

        Assert.Equal(new[] { "R1", "R2" }, presenter.SelectedDesignators);
    }

    [Fact]
    public void Sorting_OrdersBrowserRowsByRequestedColumn()
    {
        var rows = new[]
        {
            Row("R2", "Bottom", "Prepared", "Synchronized"),
            Row("R1", "Top", "Missing", "Blocked"),
            Row("R3", "Top", "Stale", "Changed"),
        };

        Assert.Equal(new[] { "R1", "R2", "R3" },
            BridgeUiSort.Apply(rows, "Designator", ascending: true).Select(item => item.Designator));
        Assert.Equal(new[] { "R2", "R1", "R3" },
            BridgeUiSort.Apply(rows, "Side", ascending: true).Select(item => item.Designator));
        Assert.Equal(new[] { "R1", "R2", "R3" },
            BridgeUiSort.Apply(rows, "Geometry", ascending: true).Select(item => item.Designator));
        Assert.Equal(new[] { "R1", "R3", "R2" },
            BridgeUiSort.Apply(rows, "Sync", ascending: true).Select(item => item.Designator));
    }

    [Fact]
    public async Task PreviewSelected_ExcludesUnselectedComponents()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(
            Component("R1", "component-1", "Replace", geometry: "changed"),
            Component("R2", "component-2", "NoOp", side: "Bottom"));
        await presenter.RefreshAsync();
        presenter.SetSelection(new[] { "R1" });

        await presenter.RefreshSelectedPreviewAsync();

        Assert.Contains("R2", backend.LastExclusions!);
        Assert.DoesNotContain("R1", backend.LastExclusions!);
    }

    [Fact]
    public async Task ApplyProgress_UpdatesExecutionStagesDuringRun()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        await presenter.RefreshAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<BridgeApplyData>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        backend.ProgressToReport = new BridgeApplyProgress(
            "assembly-change", "component-1", "BRIDGE-1", 1, 2, "Replace");
        var progressSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        presenter.Changed += (_, snapshot) =>
        {
            if (snapshot.ProgressText.Contains("1/2", StringComparison.Ordinal))
                progressSeen.TrySetResult();
        };
        backend.ApplyHandler = async _ =>
        {
            started.TrySetResult();
            return await release.Task;
        };

        var synchronize = presenter.SynchronizeAsync();
        await started.Task;
        await progressSeen.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal("In progress", presenter.Snapshot.ExecutionResult);
        Assert.Contains("1/2", presenter.Snapshot.ProgressText);
        Assert.Contains(presenter.Snapshot.Execution,
            item => item.Name == "Part import/update" &&
                    item.Status == BridgeExecutionStageStatus.Running);

        release.SetResult(new BridgeApplyData(
            "Verified", true, true, Array.Empty<string>(), Array.Empty<string>(),
            Array.Empty<string>(), "Verified.", "preview-1", null, "apply.json"));
        await synchronize;
        Assert.Equal("Passed", presenter.Snapshot.ExecutionResult);
    }

    [Fact]
    public async Task Execution_ReportsPartialWhenMutationsAreAppliedWithoutVerification()
    {
        var (presenter, backend, _) = CreatePresenter();
        backend.Preview = Preview(Component("R1", "component-1", "Replace", geometry: "changed"));
        await presenter.RefreshAsync();
        backend.Apply = new BridgeApplyData(
            "Applied", true, false, new[] { "Replace R1" }, Array.Empty<string>(),
            Array.Empty<string>(), "Applied without save/reopen verification.",
            "preview-1", null, "apply.json");

        await presenter.SynchronizeAsync();

        Assert.Equal("Partial", presenter.Snapshot.ExecutionResult);
        Assert.Contains(presenter.Snapshot.Execution,
            item => item.Name == "Final result" &&
                    item.Status == BridgeExecutionStageStatus.Partial);
    }

    [Fact]
    public void ChangeFilter_ByGroupAndSearch()
    {
        var rows = new[]
        {
            ChangeRow(BridgeChangeGroup.Added, "R1", "new component"),
            ChangeRow(BridgeChangeGroup.Changed, "R2", "geometry changed"),
            ChangeRow(BridgeChangeGroup.Blocked, "R3", "placement policy"),
        };

        Assert.Equal(new[] { "R1" },
            BridgeUiChangeFilter.Apply(rows, "Added", string.Empty).Select(item => item.Designator));
        Assert.Equal(new[] { "R3" },
            BridgeUiChangeFilter.Apply(rows, "All", "placement").Select(item => item.Designator));
        Assert.Equal(new[] { "R2" },
            BridgeUiChangeFilter.Apply(rows, "Changed", "R2").Select(item => item.Designator));
    }

    private static BridgeChangeRow ChangeRow(
        BridgeChangeGroup group,
        string designator,
        string reason) =>
        new(
            group,
            group == BridgeChangeGroup.Added ? "Added"
                : group == BridgeChangeGroup.Changed ? "Changed"
                : "Blocked",
            designator,
            "component-" + designator,
            string.Empty,
            "occ-" + designator,
            "—",
            "part.SLDPRT",
            "—",
            "1,0,0",
            reason,
            null,
            group == BridgeChangeGroup.Blocked);

    private static BridgeComponentRow Row(
        string designator,
        string side,
        string geometry,
        string sync) =>
        new(
            designator,
            "component-" + designator,
            "footprint",
            side,
            "0",
            "0",
            "0",
            geometry == "Missing" ? BridgeGeometryStatus.Missing
                : geometry == "Stale" ? BridgeGeometryStatus.Stale
                : BridgeGeometryStatus.Prepared,
            geometry,
            "occ-" + designator,
            sync == "Blocked" ? BridgeComponentSyncStatus.Blocked
                : sync == "Changed" ? BridgeComponentSyncStatus.Changed
                : BridgeComponentSyncStatus.Synchronized,
            sync,
            sync == "Blocked",
            geometry == "Missing",
            sync == "Changed",
            string.Empty);

    [Fact]
    public async Task Import_WhenNoAssemblyAndNoSidecar_RunsInitialImport()
    {
        var directory = Path.Combine(Path.GetTempPath(), "EcadMcadBridge", "BRIDGE-000171-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, "initial.SLDASM");
        var board = new FakeBoardSource();
        board.Board = board.Board with { ContentFingerprint = "fp" };
        var backend = new FakeBackend
        {
            Status = new BridgeSolidWorksStatus(
                true, "Connected.", "34.3.2", "34/34/0", null, "none", null, null, null, "unknown"),
        };
        var presenter = new BridgePanelPresenter(
            board, backend, new FakeReportLauncher(),
            new BridgeUiSettings(AssemblyPath: target),
            history: new FakeSnapshotHistory(),
            snapshotPackages: new FakePackageSource());

        await presenter.ImportToSolidWorksAsync("note", _ => true, "corr-initial");

        Assert.Equal(1, backend.InitialImportCalls);
        Assert.Equal(0, backend.PreviewCalls);
        Assert.Equal(1, board.ExportCalls);
        Assert.Equal(BridgeImportUiState.Completed, presenter.Snapshot.ImportStatus.State);
    }

    [Fact]
    public async Task Import_WhenTargetExistsWithoutSidecar_FailsClosedWithoutInitialImport()
    {
        var directory = Path.Combine(Path.GetTempPath(), "EcadMcadBridge", "BRIDGE-000171-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, "user.SLDASM");
        File.WriteAllText(target, "assembly");
        var board = new FakeBoardSource();
        var backend = new FakeBackend
        {
            Status = new BridgeSolidWorksStatus(
                true, "Connected.", "34.3.2", "34/34/0", null, "none", null, null, null, "unknown"),
        };
        var presenter = new BridgePanelPresenter(
            board, backend, new FakeReportLauncher(),
            new BridgeUiSettings(AssemblyPath: target),
            history: new FakeSnapshotHistory(),
            snapshotPackages: new FakePackageSource());

        await presenter.ImportToSolidWorksAsync("note", _ => true, "corr-user");

        Assert.Equal(0, backend.InitialImportCalls);
        Assert.Equal(BridgeImportUiState.Failed, presenter.Snapshot.ImportStatus.State);
        Assert.Contains("Bridge ownership sidecar", presenter.Snapshot.ImportStatus.Message);
    }

    [Fact]
    public async Task Import_WhenSidecarExists_UsesPreviewPath()
    {
        var directory = Path.Combine(Path.GetTempPath(), "EcadMcadBridge", "BRIDGE-000171-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, "bridge.SLDASM");
        File.WriteAllText(target, "assembly");
        File.WriteAllText(Path.ChangeExtension(target, ".bridge-sync.json"), "{}");
        var board = new FakeBoardSource();
        board.Board = board.Board with { ContentFingerprint = "fp" };
        var backend = new FakeBackend
        {
            Status = new BridgeSolidWorksStatus(
                true, "Connected.", "34.3.2", "34/34/0", null, "none", target, null, target, "unknown"),
        };
        var presenter = new BridgePanelPresenter(
            board, backend, new FakeReportLauncher(),
            new BridgeUiSettings(AssemblyPath: target),
            history: new FakeSnapshotHistory(),
            snapshotPackages: new FakePackageSource());

        await presenter.ImportToSolidWorksAsync("note", _ => true, "corr-sync");

        Assert.Equal(0, backend.InitialImportCalls);
        Assert.True(backend.PreviewCalls >= 1);
    }

    [Fact]
    public async Task Import_WhenCliMissing_ShowsBlockedBeforeCom()
    {
        var board = new FakeBoardSource();
        var backend = new FakeBackend();
        var resolver = new FakeCliResolver
        {
            Status = new BridgeCliStatus(BridgeCliState.Missing, "Bridge CLI is missing."),
        };
        var presenter = new BridgePanelPresenter(
            board, backend, new FakeReportLauncher(),
            new BridgeUiSettings(AssemblyPath: @"C:\work\Main.SLDASM"),
            backendFactory: new FakeBackendFactory(backend), cliResolver: resolver);

        await presenter.ImportToSolidWorksAsync("note", _ => true, "corr-cli");

        Assert.Equal(BridgeImportUiState.Blocked, presenter.Snapshot.ImportStatus.State);
        Assert.Equal("corr-cli", presenter.Snapshot.ImportStatus.CorrelationId);
        Assert.Equal("corr-cli", presenter.Snapshot.ImportStatus.DiagnosticId);
        Assert.Contains("CLI", presenter.Snapshot.ImportStatus.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, board.ReadCalls);
        Assert.Equal(0, backend.StatusCalls);
    }

    [Fact]
    public async Task Import_WhenBoardReadFails_ShowsFailureAndStopsFurtherCom()
    {
        var (presenter, backend, board, _) = CreateImportPresenter();
        await presenter.RefreshAsync();
        var reads = board.ReadCalls;
        var exports = board.ExportCalls;
        var previews = backend.PreviewCalls;
        board.ReadError = new InvalidOperationException("RPC_E_DISCONNECTED");

        await presenter.ImportToSolidWorksAsync("note", _ => true, "corr-com");

        Assert.Equal(BridgeImportUiState.Failed, presenter.Snapshot.ImportStatus.State);
        Assert.Equal("corr-com", presenter.Snapshot.ImportStatus.DiagnosticId);
        Assert.Contains("RPC_E_DISCONNECTED", presenter.Snapshot.ImportStatus.Message);
        Assert.Equal(reads + 1, board.ReadCalls);
        Assert.Equal(exports, board.ExportCalls);
        Assert.Equal(previews, backend.PreviewCalls);
        Assert.Equal(0, backend.ApplyCalls);
    }

    [Fact]
    public async Task Import_Success_ShowsCompletedAndKeepsCorrelation()
    {
        var (presenter, backend, _, _) = CreateImportPresenter();
        await presenter.RefreshAsync();

        await presenter.ImportToSolidWorksAsync("note", _ => true, "corr-ok");

        Assert.Equal(BridgeImportUiState.Completed, presenter.Snapshot.ImportStatus.State);
        Assert.Equal("corr-ok", presenter.Snapshot.ImportStatus.CorrelationId);
        Assert.Equal("corr-ok", presenter.Snapshot.ImportStatus.DiagnosticId);
        Assert.False(presenter.Snapshot.IsBusy);
        Assert.Contains("completed", presenter.Snapshot.ImportStatus.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(backend.ApplyCalls > 0);
    }

    [Fact]
    public async Task Import_WhenPreviewIsBlocked_ShowsFailure()
    {
        var (presenter, backend, _, _) = CreateImportPresenter();
        await presenter.RefreshAsync();
        backend.Preview = Preview(false,
            Blocking("SW-PKG-001", "Geometry is missing for R1."),
            Component("R1", "component-1", "Block", geometry: "absent"));

        await presenter.ImportToSolidWorksAsync("note", _ => true, "corr-blocked");

        Assert.Equal(BridgeImportUiState.Failed, presenter.Snapshot.ImportStatus.State);
        Assert.Contains("Geometry is missing", presenter.Snapshot.ImportStatus.Message);
        Assert.Equal(0, backend.ApplyCalls);
    }

    [Fact]
    public async Task Import_WhileBusy_DoesNotStartSecondImport()
    {
        var (presenter, backend, board, _) = CreateImportPresenter();
        await presenter.RefreshAsync();
        var gate = new TaskCompletionSource<BridgePreviewData>();
        backend.PreviewHandler = _ => gate.Task;
        var first = presenter.ImportToSolidWorksAsync("note", _ => true, "corr-first");
        Assert.True(presenter.Snapshot.IsBusy);
        Assert.Equal(BridgeImportUiState.Importing, presenter.Snapshot.ImportStatus.State);
        var reads = board.ReadCalls;

        await presenter.ImportToSolidWorksAsync("note", _ => true, "corr-second");

        Assert.Equal(reads, board.ReadCalls);
        Assert.Equal(BridgeImportUiState.Importing, presenter.Snapshot.ImportStatus.State);
        Assert.Equal("corr-first", presenter.Snapshot.ImportStatus.CorrelationId);
        gate.SetResult(backend.Preview);
        await first;
        Assert.Equal(BridgeImportUiState.Completed, presenter.Snapshot.ImportStatus.State);
    }

    [Fact]
    public async Task Import_WhenCancelled_ShowsCancelled()
    {
        var (presenter, backend, _, _) = CreateImportPresenter();
        await presenter.RefreshAsync();
        var gate = new TaskCompletionSource<BridgePreviewData>();
        backend.PreviewHandler = _ => gate.Task;
        var first = presenter.ImportToSolidWorksAsync("note", _ => true, "corr-cancel");
        Assert.True(presenter.Snapshot.IsBusy);

        presenter.Cancel();
        gate.SetException(new OperationCanceledException());
        await first;

        Assert.Equal(BridgeImportUiState.Cancelled, presenter.Snapshot.ImportStatus.State);
        Assert.Equal("corr-cancel", presenter.Snapshot.ImportStatus.DiagnosticId);
        Assert.False(presenter.Snapshot.IsBusy);
    }

    [Fact]
    public async Task Import_WhenBackendThrows_ShowsFailureAndKeepsTheException()
    {
        var (presenter, backend, _, _) = CreateImportPresenter();
        await presenter.RefreshAsync();
        backend.PreviewHandler = _ => Task.FromException<BridgePreviewData>(
            new InvalidOperationException("RPC_E_DISCONNECTED"));

        await presenter.ImportToSolidWorksAsync("note", _ => true, "corr-preview");

        Assert.Equal(BridgeImportUiState.Failed, presenter.Snapshot.ImportStatus.State);
        Assert.Contains("RPC_E_DISCONNECTED", presenter.Snapshot.ImportStatus.Message);
        Assert.Equal(0, backend.ApplyCalls);
    }

    private static (BridgePanelPresenter Presenter, FakeBackend Backend, FakeBoardSource Board,
        FakeSnapshotHistory History) CreateImportPresenter()
    {
        var board = new FakeBoardSource();
        board.Board = board.Board with { ContentFingerprint = "fp" };
        var backend = new FakeBackend();
        var history = new FakeSnapshotHistory();
        var presenter = new BridgePanelPresenter(
            board,
            backend,
            new FakeReportLauncher(),
            new BridgeUiSettings(AssemblyPath: @"C:\work\Main.SLDASM"),
            now: () => FixedTime,
            history: history,
            snapshotPackages: new FakePackageSource());
        return (presenter, backend, board, history);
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

    private sealed class FakeSnapshotHistory : IBridgeSnapshotHistory
    {
        private readonly List<BoardSnapshotRevision> _revisions = new();

        public string BoardKey(string? projectName, string? boardName) => "test-board-key";

        public IReadOnlyList<BoardSnapshotRevision> Read(string boardKey) => _revisions.ToArray();

        public BoardSnapshotAppendResult Append(string boardKey, BoardSnapshotRevisionDraft draft)
        {
            var revision = new BoardSnapshotRevision
            {
                SnapshotId = Guid.NewGuid(),
                Revision = _revisions.Count + 1,
                CreatedAtUtc = draft.CreatedAtUtc,
                ProjectName = draft.ProjectName,
                BoardName = draft.BoardName,
                DocumentSha256 = draft.DocumentSha256,
                ContentFingerprint = draft.ContentFingerprint,
                ComponentCount = draft.ComponentCount,
                ComponentsWithGeometry = draft.ComponentsWithGeometry,
                GeometryStatus = draft.GeometryStatus,
                Comment = draft.Comment,
                PackageId = draft.PackageId,
                ExportStatus = draft.ExportStatus,
            };
            _revisions.Insert(0, revision);
            return new BoardSnapshotAppendResult(true, true, revision, "Revision created.");
        }

        public string? ResolvePackageDirectory(string packageId) => null;
    }

    private sealed class FakePackageSource : IBridgeSnapshotPackageSource
    {
        public BridgeSnapshotPackageReadResult Read(
            string packageDirectory,
            string projectName,
            string boardName,
            string exportStatus,
            string? comment,
            DateTimeOffset createdAt) =>
            new(true, "Package read.", new BoardSnapshotRevisionDraft
            {
                CreatedAtUtc = createdAt,
                ProjectName = projectName,
                BoardName = boardName,
                DocumentSha256 = "document-sha",
                ContentFingerprint = "fp",
                ComponentCount = 2,
                ComponentsWithGeometry = 2,
                GeometryStatus = BoardSnapshotRevision.PreparedGeometry,
                Comment = comment ?? string.Empty,
                PackageId = Guid.NewGuid(),
                ExportStatus = exportStatus,
            });
    }

    private sealed class FakeCliResolver : IBridgeCliResolver
    {
        public BridgeCliStatus Status { get; set; } =
            new(BridgeCliState.Unknown, "not resolved");

        public Func<BridgeUiSettings, BridgeCliStatus>? Handler { get; set; }

        public BridgeCliStatus Resolve(BridgeUiSettings settings) =>
            Handler is null ? Status : Handler(settings);
    }

    private sealed class FakeBackendFactory : IBridgeUiBackendFactory
    {
        private readonly IBridgeUiBackend _backend;

        public FakeBackendFactory(IBridgeUiBackend backend)
        {
            _backend = backend;
        }

        public List<string> Created { get; } = new();

        public IBridgeUiBackend Create(string executable)
        {
            Created.Add(executable);
            return _backend;
        }
    }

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

        public BridgePreviewData? PreviewAfterApply { get; set; }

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

        public BridgeApplyProgress? ProgressToReport { get; set; }

        public int PreviewCalls { get; private set; }

        public int StatusCalls { get; private set; }

        public int ApplyCalls { get; private set; }

        public int PrepareCalls { get; private set; }

        public int ReconcileCalls { get; private set; }

        public int InitialImportCalls { get; private set; }

        public string[]? LastExclusions { get; private set; }

        public Task<BridgeInitialImportData> InitialImportAsync(
            string packageDirectory, string assemblyPath, CancellationToken cancellationToken,
            Action<string>? progress = null)
        {
            InitialImportCalls++;
            progress?.Invoke("native-pcb");
            return Task.FromResult(new BridgeInitialImportData(
                true, assemblyPath, Path.ChangeExtension(assemblyPath, ".bridge-sync.json"),
                "sync-initial", 130, 1, 131, Array.Empty<string>()));
        }

        public Task<BridgeSolidWorksStatus> GetStatusAsync(
            string? assemblyPath,
            CancellationToken cancellationToken)
        {
            StatusCalls++;
            return Task.FromResult(Status);
        }

        public Task<BridgePreviewData> GetPreviewAsync(
            string packageDirectory,
            string assemblyPath,
            IReadOnlyList<string> excludedDesignators,
            CancellationToken cancellationToken)
        {
            PreviewCalls++;
            LastExclusions = excludedDesignators.ToArray();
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
            IReadOnlyList<string> excludedDesignators,
            CancellationToken cancellationToken,
            Action<BridgeApplyProgress>? progress = null)
        {
            ApplyCalls++;
            LastExclusions = excludedDesignators.ToArray();
            if (ProgressToReport is not null)
                progress?.Invoke(ProgressToReport);
            if (PreviewAfterApply is not null)
                Preview = PreviewAfterApply;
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
