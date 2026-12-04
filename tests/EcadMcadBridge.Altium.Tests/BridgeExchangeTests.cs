using EcadMcadBridge.Altium.UI;
using EcadMcadBridge.Core.Snapshots;
using Xunit;

namespace EcadMcadBridge.Altium.Tests;

public sealed class BridgeExchangeTests : IDisposable
{
    private static readonly DateTimeOffset FixedTime =
        new(2026, 12, 1, 12, 0, 0, TimeSpan.FromHours(3));

    private readonly string _historyRoot = Path.Combine(
        Path.GetTempPath(), "bridge-history-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_historyRoot))
                Directory.Delete(_historyRoot, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup.
        }
    }

    [Fact]
    public async Task Import_CreatesFirstRevision_AndConfirmsCounts()
    {
        var (presenter, backend, history) = Create();
        backend.Preview = Preview(
            new BridgePreviewSummary(2, 1, 1, 0, 0, 0, 0, 0, 1, 0),
            Component("R1", "c1", "Add"),
            Component("R2", "c2", "NoOp"));
        backend.PreviewAfterApply = Preview(
            new BridgePreviewSummary(2, 2, 0, 0, 0, 0, 0, 0, 0, 2),
            Component("R1", "c1", "NoOp"),
            Component("R2", "c2", "NoOp"));
        BridgeImportConfirmation? plan = null;

        await presenter.ImportToSolidWorksAsync("First hand-off.", value =>
        {
            plan = value;
            return true;
        });

        Assert.NotNull(plan);
        Assert.Equal("rev 1", plan!.RevisionText);
        Assert.Equal("First hand-off.", plan.RevisionComment);
        Assert.Equal(1, plan.WillAdd);
        Assert.Equal(1, plan.Unchanged);
        Assert.False(plan.BoardUnchanged);
        Assert.Equal(42, plan.ComponentCount);

        Assert.Single(history.All);
        Assert.Equal(1, presenter.Snapshot.CurrentRevision!.Revision);
        Assert.Equal("First hand-off.", presenter.Snapshot.CurrentRevision.Comment);
        Assert.Equal(1, backend.ApplyCalls);
        Assert.Contains("Altium → SOLIDWORKS", presenter.Snapshot.LastExchangeStatus);
        Assert.Equal(BridgePanelState.Synchronized, presenter.Snapshot.State);
    }

    [Fact]
    public async Task Import_WithoutBoardChanges_ReusesRevision()
    {
        var (presenter, backend, history) = Create();
        backend.Preview = Preview(new BridgePreviewSummary(1, 1, 0, 0, 0, 0, 0, 0, 0, 1),
            Component("R1", "c1", "NoOp"));
        var plans = new List<BridgeImportConfirmation>();

        await presenter.ImportToSolidWorksAsync("First hand-off.", value =>
        {
            plans.Add(value);
            return true;
        });
        await presenter.ImportToSolidWorksAsync("Second hand-off.", value =>
        {
            plans.Add(value);
            return true;
        });

        Assert.Equal(2, plans.Count);
        Assert.False(plans[0].BoardUnchanged);
        Assert.True(plans[1].BoardUnchanged);
        Assert.Equal("rev 1", plans[1].RevisionText);
        Assert.Single(history.All);
        Assert.Equal(1, presenter.Snapshot.CurrentRevision!.Revision);
        Assert.Equal(2, backend.ApplyCalls);
    }

    [Fact]
    public async Task Import_UnchangedBoard_SkipsTheNextExport()
    {
        var packageDirectory = Path.Combine(Path.GetTempPath(), "bridge-pkg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(packageDirectory);
        File.WriteAllText(Path.Combine(packageDirectory, "manifest.json"), "{}");
        try
        {
            var board = new FakeBoardSource();
            var backend = new FakeBackend();
            var presenter = new BridgePanelPresenter(
                board,
                backend,
                new FakeReportLauncher(),
                new BridgeUiSettings(AssemblyPath: @"C:\work\Main.SLDASM"),
                now: () => FixedTime,
                history: History(packageDirectory),
                snapshotPackages: backend.PreviewSource);

            await presenter.ImportToSolidWorksAsync("First hand-off.", _ => true);
            board.Board = board.Board with { ContentFingerprint = "fingerprint-a" };
            var exports = board.ExportCalls;

            await presenter.ImportToSolidWorksAsync("Second hand-off.", _ => true);

            Assert.Equal(exports, board.ExportCalls);
        }
        finally
        {
            Directory.Delete(packageDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Import_UnchangedBoard_ReusesTheRevisionPackage()
    {
        var packageDirectory = Path.Combine(Path.GetTempPath(), "bridge-pkg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(packageDirectory);
        try
        {
            var (presenter, backend, _) = Create(packageDirectory);
            await presenter.ImportToSolidWorksAsync("First hand-off.", _ => true);
            await presenter.ImportToSolidWorksAsync("Second hand-off.", _ => true);

            Assert.Equal(packageDirectory, backend.LastPackageDirectory);
        }
        finally
        {
            Directory.Delete(packageDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Import_AfterBoardChange_CreatesSecondRevision()
    {
        var (presenter, backend, history) = Create();
        backend.Preview = Preview(new BridgePreviewSummary(1, 0, 0, 0, 1, 0, 0, 0, 1, 0),
            Component("R1", "c1", "Replace"));
        await presenter.ImportToSolidWorksAsync("First hand-off.", _ => true);

        backend.PreviewSource.Fingerprint = "fingerprint-b";
        await presenter.ImportToSolidWorksAsync("Connectors moved.", _ => true);

        Assert.Equal(2, history.All.Count);
        Assert.Equal(2, presenter.Snapshot.CurrentRevision!.Revision);
        Assert.Equal("Connectors moved.", history.All[0].Comment);
        Assert.Equal(new[] { 2, 1 }, presenter.Snapshot.Revisions!.Select(item => item.Revision).ToArray());
    }

    [Fact]
    public async Task Import_DeclinedConfirmation_DoesNotTouchSolidWorksOrHistory()
    {
        var (presenter, _, history) = Create();

        await presenter.ImportToSolidWorksAsync("First hand-off.", _ => false);

        Assert.Empty(history.All);
        Assert.Null(presenter.Snapshot.CurrentRevision);
        Assert.Contains("cancelled", presenter.Snapshot.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cancelled", presenter.Snapshot.LastExchangeStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Import_BlockedPreview_StopsBeforeConfirmation()
    {
        var (presenter, backend, history) = Create();
        backend.Preview = Preview(
            new BridgePreviewSummary(1, 0, 1, 0, 0, 0, 0, 1, 1, 0),
            false,
            new BridgePreviewDiagnostic("D024", "Error", "Bottom placement is not supported.", null),
            Component("R1", "c1", "Block"));
        var confirmed = false;

        await presenter.ImportToSolidWorksAsync("First hand-off.", _ =>
        {
            confirmed = true;
            return true;
        });

        Assert.False(confirmed);
        Assert.Empty(history.All);
        Assert.Equal(0, backend.ApplyCalls);
        Assert.Equal(BridgePanelState.Error, presenter.Snapshot.State);
        Assert.Contains("blocked", presenter.Snapshot.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReverseAnalysis_ReportsAssemblyDifferences_WithoutClaimingAWrite()
    {
        var packageDirectory = Path.Combine(Path.GetTempPath(), "bridge-pkg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(packageDirectory);
        try
        {
            var (presenter, backend, _) = Create(packageDirectory);
            await SeedRevisionAsync(presenter);
            backend.Preview = Preview(
                new BridgePreviewSummary(4, 1, 0, 0, 0, 0, 0, 0, 0, 1),
                Component("R1", "c1", "NoOp"),
                inventory: new[]
                {
                    new BridgeInventoryEntry("occ-R1", "part.SLDPRT", Transform(1), false),
                    new BridgeInventoryEntry("occ-R2", "other.SLDPRT", Transform(2), false),
                    new BridgeInventoryEntry("occ-R4", "user.SLDPRT", Transform(4), false),
                },
                ownership: new[]
                {
                    new BridgeOwnershipEntry("c1", 0, "R1", "occ-R1", "part.SLDPRT", Transform(1), "Active"),
                    new BridgeOwnershipEntry("c2", 0, "R2", "occ-R2", "part.SLDPRT", Transform(2), "Active"),
                    new BridgeOwnershipEntry("c3", 0, "R3", "occ-R3", "part.SLDPRT", Transform(3), "Active"),
                });

            await presenter.AnalyzeReverseImportAsync();

            var analysis = presenter.Snapshot.ReversePreview;
            Assert.NotNull(analysis);
            Assert.True(analysis!.Available);
            Assert.Equal(1, analysis.Matched);
            Assert.Equal(1, analysis.ChangedInSolidWorks);
            Assert.Equal(1, analysis.MissingFromAssembly);
            Assert.Equal(1, analysis.ExtraOccurrences);
            Assert.Contains(analysis.Changes, item => item.Change.Contains("Part replaced", StringComparison.Ordinal));
            Assert.Contains(analysis.Changes, item => item.Change.Contains("Removed", StringComparison.Ordinal));
            Assert.Contains(analysis.Changes, item => item.Change.Contains("not created by Bridge", StringComparison.Ordinal));
            Assert.Contains(analysis.Limitations, item => item.Contains("D-024", StringComparison.Ordinal));
            Assert.Contains("nothing is written to the PCB", analysis.Limitations[0], StringComparison.OrdinalIgnoreCase);
            Assert.Contains("analysis only", presenter.Snapshot.LastExchangeStatus, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(packageDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ReverseAnalysis_WithoutSnapshot_ReportsTheLimitation()
    {
        var (presenter, _, _) = Create();

        await presenter.AnalyzeReverseImportAsync();

        Assert.Null(presenter.Snapshot.ReversePreview);
        Assert.Equal(BridgePanelState.Error, presenter.Snapshot.State);
        Assert.Contains("No board snapshot", presenter.Snapshot.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task History_SurvivesPresenterRestart()
    {
        var (presenter, _, history) = Create();
        await presenter.ImportToSolidWorksAsync("First hand-off.", _ => true);

        var restarted = new BridgePanelPresenter(
            new FakeBoardSource(),
            new FakeBackend(),
            new FakeReportLauncher(),
            new BridgeUiSettings(AssemblyPath: @"C:\work\Main.SLDASM"),
            now: () => FixedTime,
            history: history,
            snapshotPackages: new FakePackageSource());

        await restarted.InitializeAsync();

        Assert.NotNull(restarted.Snapshot.CurrentRevision);
        Assert.Equal(1, restarted.Snapshot.CurrentRevision!.Revision);
        Assert.Equal("First hand-off.", restarted.Snapshot.CurrentRevision.Comment);
    }

    [Fact]
    public void UpdateSnapshotComment_NormalizesAndPersists()
    {
        BridgeUiSettings? persisted = null;
        var presenter = new BridgePanelPresenter(
            new FakeBoardSource(),
            new FakeBackend(),
            new FakeReportLauncher(),
            new BridgeUiSettings(),
            value => persisted = value,
            () => FixedTime,
            History(),
            new FakePackageSource());

        presenter.UpdateSnapshotComment("  Connectors moved.  ");

        Assert.Equal("Connectors moved.", presenter.Snapshot.Settings.SnapshotComment);
        Assert.Equal("Connectors moved.", persisted!.SnapshotComment);
    }

    private async Task SeedRevisionAsync(BridgePanelPresenter presenter)
    {
        await presenter.ImportToSolidWorksAsync("First hand-off.", _ => true);
    }

    private (BridgePanelPresenter Presenter, FakeBackend Backend, TestHistory History) Create(
        string? packageDirectory = null)
    {
        var history = History(packageDirectory);
        var backend = new FakeBackend();
        var presenter = new BridgePanelPresenter(
            new FakeBoardSource(),
            backend,
            new FakeReportLauncher(),
            new BridgeUiSettings(AssemblyPath: @"C:\work\Main.SLDASM"),
            now: () => FixedTime,
            history: history,
            snapshotPackages: backend.PreviewSource);
        return (presenter, backend, history);
    }

    private TestHistory History(string? packageDirectory = null) =>
        new(_historyRoot, packageDirectory);

    private static string Transform(int seed) =>
        string.Join(",", Enumerable.Range(0, 16).Select(index => index == 12
            ? seed.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : (index % 5 == 0 ? "1" : "0")));

    private static BridgePreviewData Preview(
        BridgePreviewSummary summary,
        params BridgePreviewComponent[] components) =>
        Preview(summary, true, null, components);

    private static BridgePreviewData Preview(
        BridgePreviewSummary summary,
        bool canApply,
        BridgePreviewDiagnostic? blocking,
        params BridgePreviewComponent[] components) =>
        new(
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
            summary,
            blocking is null ? Array.Empty<BridgePreviewDiagnostic>() : new[] { blocking },
            Array.Empty<BridgePreviewDiagnostic>(),
            @"C:\work\preview.json",
            null,
            "pkg-fp",
            "inv-fp",
            "own-fp",
            "plan-fp",
            Array.Empty<BridgeInventoryEntry>(),
            Array.Empty<BridgeOwnershipEntry>());

    private static BridgePreviewData Preview(
        BridgePreviewSummary summary,
        BridgePreviewComponent[] components,
        BridgeInventoryEntry[] inventory,
        BridgeOwnershipEntry[] ownership) =>
        new(
            "ecad-mcad-bridge/solidworks-sync-preview",
            "1.0.0",
            "preview-1",
            @"C:\work\Main.SLDASM",
            @"C:\packages\p1",
            true,
            "Ready.",
            true,
            "verified",
            components,
            Array.Empty<BridgePreviewDecision>(),
            summary,
            Array.Empty<BridgePreviewDiagnostic>(),
            Array.Empty<BridgePreviewDiagnostic>(),
            @"C:\work\preview.json",
            null,
            "pkg-fp",
            "inv-fp",
            "own-fp",
            "plan-fp",
            inventory,
            ownership);

    private static BridgePreviewData Preview(
        BridgePreviewSummary summary,
        BridgePreviewComponent component,
        BridgeInventoryEntry[] inventory,
        BridgeOwnershipEntry[] ownership) =>
        Preview(summary, new[] { component }, inventory, ownership);

    private static BridgePreviewComponent Component(
        string designator,
        string componentId,
        string action) =>
        new(
            componentId,
            0,
            designator,
            "occ-" + designator,
            "occ-" + designator,
            "present",
            "present",
            "bridge-owned",
            action,
            "preserved",
            "unchanged",
            "part.SLDPRT",
            "part.SLDPRT",
            null,
            null,
            action,
            null,
            null,
            action is "Add" or "Replace" or "Remove",
            action is "Add" or "Replace" or "Remove",
            Array.Empty<string>());

    private sealed class TestHistory : IBridgeSnapshotHistory
    {
        private readonly BoardSnapshotRevisionStore _store;
        private readonly string? _packageDirectory;

        public TestHistory(string root, string? packageDirectory)
        {
            _store = new BoardSnapshotRevisionStore(root);
            _packageDirectory = packageDirectory;
        }

        public string BoardKey(string? projectName, string? boardName) =>
            BoardSnapshotRevisionStore.ComputeBoardKey(projectName, boardName);

        public IReadOnlyList<BoardSnapshotRevision> Read(string boardKey) => _store.Read(boardKey);

        public BoardSnapshotAppendResult Append(string boardKey, BoardSnapshotRevisionDraft draft) =>
            _store.Append(boardKey, draft);

        public string? ResolvePackageDirectory(string packageId) => _packageDirectory;

        public IReadOnlyList<BoardSnapshotRevision> All =>
            _store.Read(BoardSnapshotRevisionStore.ComputeBoardKey("TestProject", "Main.PcbDoc"));
    }

    private sealed class FakePackageSource : IBridgeSnapshotPackageSource
    {
        public string Fingerprint { get; set; } = "fingerprint-a";

        public BridgeSnapshotPackageReadResult Read(
            string packageDirectory,
            string projectName,
            string boardName,
            string exportStatus,
            string? comment,
            DateTimeOffset createdAt) =>
            new(true, "ok", new BoardSnapshotRevisionDraft
            {
                CreatedAtUtc = createdAt,
                ProjectName = projectName,
                BoardName = boardName,
                DocumentSha256 = "doc-sha",
                ContentFingerprint = Fingerprint,
                ComponentCount = 42,
                ComponentsWithGeometry = 40,
                GeometryStatus = BoardSnapshotRevision.PartialGeometry,
                Comment = BoardSnapshotRevisionStore.NormalizeComment(comment),
                PackageId = Guid.NewGuid(),
                ExportStatus = exportStatus,
            });
    }

    private sealed class FakeBoardSource : IBridgeBoardSource
    {
        public BridgeBoardSnapshot Board { get; set; } = new(
            "TestProject",
            @"C:\work\Main.PcbDoc",
            new[]
            {
                new BridgeBoardComponent("R1", "c1", "0402", "Top", 1.0, 2.0, 0.0, "u1", "R"),
            },
            Array.Empty<string>());

        public BridgePackageExport Export { get; set; } =
            new(true, @"C:\packages\p1", "Exchange Package written.");

        public int ExportCalls { get; private set; }

        public Task<BridgeBoardSnapshot> ReadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Board);

        public Task<BridgePackageExport> ExportAsync(CancellationToken cancellationToken)
        {
            ExportCalls++;
            return Task.FromResult(Export);
        }
    }

    private sealed class FakeBackend : IBridgeUiBackend
    {
        public int ApplyCalls { get; private set; }

        public string? LastPackageDirectory { get; private set; }

        public FakePackageSource PreviewSource { get; } = new();

        public BridgeSolidWorksStatus Status { get; set; } = new(
            true, "Connected.", "34.3.2", "34/34/0", "Main.SLDASM", "assembly",
            @"C:\work\Main.SLDASM", 4, @"C:\work\Main.SLDASM", "Healthy:verified");

        public BridgePreviewData Preview { get; set; } = BridgeExchangeTests.Preview(
            new BridgePreviewSummary(1, 1, 0, 0, 0, 0, 0, 0, 0, 1),
            Component("R1", "c1", "NoOp"));

        public BridgePreviewData? PreviewAfterApply { get; set; }

        public Task<BridgeInitialImportData> InitialImportAsync(
            string packageDirectory, string assemblyPath, CancellationToken cancellationToken,
            Action<string>? progress = null) =>
            Task.FromResult(new BridgeInitialImportData(
                true, assemblyPath, Path.ChangeExtension(assemblyPath, ".bridge-sync.json"),
                "sync-initial", 130, 1, 131, Array.Empty<string>()));

        public Task<BridgeSolidWorksStatus> GetStatusAsync(string? assemblyPath,
            CancellationToken cancellationToken) => Task.FromResult(Status);

        public Task<BridgePreviewData> GetPreviewAsync(string packageDirectory, string assemblyPath,
            IReadOnlyList<string> excludedDesignators, CancellationToken cancellationToken)
        {
            LastPackageDirectory = packageDirectory;
            return Task.FromResult(ApplyCalls > 0 && PreviewAfterApply is not null ? PreviewAfterApply : Preview);
        }

        public Task<BridgePreparationData> PrepareAsync(string previewJsonPath,
            IReadOnlyList<string> designators, CancellationToken cancellationToken) =>
            Task.FromResult(new BridgePreparationData(true, 0, 0,
                Array.Empty<BridgePreparationTaskStatus>(), Array.Empty<string>(), "prepare.json"));

        public Task<BridgeApplyData> ApplyAsync(string assemblyPath, string previewJsonPath,
            IReadOnlyList<string> excludedDesignators, CancellationToken cancellationToken,
            Action<BridgeApplyProgress>? progress = null)
        {
            ApplyCalls++;
            return Task.FromResult(new BridgeApplyData(
                "Verified", true, true, Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<string>(), "Verified after save/reopen.", "preview-1", null, "apply.json"));
        }

        public Task<BridgeReconcileData> ReconcileAsync(string assemblyPath, string previewJsonPath,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BridgeReconcileData("VerifiedApplied", true,
                Array.Empty<string>(), Array.Empty<string>(), "Confirmed.", "preview-1", "reconcile.json"));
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
