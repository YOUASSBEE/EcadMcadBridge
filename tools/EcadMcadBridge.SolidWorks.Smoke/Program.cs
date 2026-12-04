using System.Diagnostics;
using System.Text.Json;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Smoke;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        SolidWorksInteropResolver.Register();
        return SmokeRunner.Run(args);
    }
}

internal static class SolidWorksInteropResolver
{
    public static void Register() =>
        AppDomain.CurrentDomain.AssemblyResolve += (_, eventArgs) =>
        {
            var name = new System.Reflection.AssemblyName(eventArgs.Name).Name;
            if (string.IsNullOrWhiteSpace(name))
                return null;
            var path = Path.Combine(AppContext.BaseDirectory, name + ".dll");
            return File.Exists(path)
                ? System.Reflection.Assembly.LoadFrom(path)
                : null;
        };
}

internal static class SmokeRunner
{
    /// <summary>
    /// Discovery probe used by the Altium add-in. It touches no CAD API so it also proves that the
    /// deployed executable and its managed dependencies can start.
    /// </summary>
    private static int RunVersion()
    {
        var version = typeof(SmokeRunner).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);
        Console.WriteLine("schemaVersion=1");
        Console.WriteLine("productVersion=" + version.Major + "." + version.Minor + "." + Math.Max(0, version.Build));
        return 0;
    }

    [STAThread]
    public static int Run(string[] args)
    {
        if (args.Length == 1 && string.Equals(args[0], "--version", StringComparison.Ordinal))
            return RunVersion();

        var options = SmokeOptions.Parse(args);
        if (options.Error is not null)
        {
            Console.Error.WriteLine(options.Error);
            return 2;
        }

        Directory.CreateDirectory(options.OutputDirectory);
        var resultPath = Path.Combine(options.OutputDirectory, "smoke-result.json");
        if (options.UiStatus)
        {
            return RunUiStatusOperation(options, resultPath);
        }

        if (options.BootstrapAssembly is not null)
        {
            return RunBootstrapOperation(options, resultPath);
        }

        if (options.InitialImportAssembly is not null)
        {
            return RunInitialImportOperation(options, resultPath);
        }

        if (options.PreparationCommand is not null)
        {
            return RunPreparationOperation(options, resultPath);
        }

        if (options.CheckpointCommand is not null)
        {
            return RunCheckpointOperation(options, resultPath);
        }

        if (options.JournalExecutionId is not null)
        {
            return RunSyncJournalOperation(options, resultPath);
        }

        if (options.JournalListAssembly is not null)
        {
            return RunSyncJournalListOperation(options, resultPath);
        }

        if (options.DiagnoseAssembly is not null)
        {
            return RunDiagnoseOperation(options, resultPath);
        }

        if (options.SyncPreviewAssembly is not null)
        {
            return RunSyncPreviewOperation(options, resultPath);
        }

        if (options.SyncApplyAssembly is not null)
        {
            return RunSyncApplyOperation(options, resultPath);
        }

        if (options.SyncReconcileAssembly is not null)
        {
            return RunSyncReconcileOperation(options, resultPath);
        }

        if (options.SyncConfirmAppliedAssembly is not null)
        {
            return RunSyncReconcileOperation(options, resultPath);
        }

        if (options.SyncConfirmNotAppliedAssembly is not null)
        {
            return RunSyncReconcileOperation(options, resultPath);
        }

        if (options.HistoryAssembly is not null
            || options.CompareAssembly is not null
            || options.RejectAssembly is not null)
        {
            return RunHistoryOperation(options, resultPath);
        }

        var total = Stopwatch.StartNew();

        if (!SolidWorksConnection.TryConnect(out var solidWorks, out var connectionMessage)
            || solidWorks is null)
        {
            Console.Error.WriteLine(connectionMessage);
            File.WriteAllText(
                resultPath,
                JsonSerializer.Serialize(
                    new { success = false, connection = connectionMessage },
                    JsonOptions()));
            return 2;
        }

        string revision;
        string build;
        try
        {
            revision = solidWorks.RevisionNumber();
            solidWorks.GetBuildNumbers2(out var baseVersion, out var currentVersion, out var hotFixes);
            build = baseVersion + "/" + currentVersion + "/" + hotFixes;
        }
        catch
        {
            revision = "unknown";
            build = "unknown";
        }

        var read = ExchangePackageReader.Read(options.PackageDirectory);
        var plan = SolidWorksImportPlanBuilder.Build(
            read,
            options.PackageDirectory,
            Path.Combine(options.OutputDirectory, "native"));
        var baselineDocuments = ReadOpenDocuments(solidWorks);
        SolidWorksImportPlan selectedPlan = plan;
        SolidWorksPlacementPlan? placementPlan = null;
        var repeatSyncRequested = options.RepeatSyncAssembly is not null
            || options.RetryUnfinished is not null
            || options.RollbackAssembly is not null;
        if (options.PlacedAssembly || repeatSyncRequested)
        {
            placementPlan = SolidWorksPlacementRequestBuilder.Build(
                read,
                plan,
                repeatSyncRequested ? null : options.Designators,
                repeatSyncRequested ? int.MaxValue : options.MaxComponents);
            var assetPaths = placementPlan.Requests
                .Select(request => request.AssetPath)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            selectedPlan = plan.SelectAssets(assetPaths);
        }
        else if (options.OnlyAsset is not null)
        {
            selectedPlan = plan.SelectAssets(new[] { options.OnlyAsset });
        }
        else if (options.Sample)
        {
            var sampleAssets = SelectSampleAssets(plan);
            if (sampleAssets.Count == 0)
            {
                Console.Error.WriteLine("No representative STEP assets were found.");
                return 1;
            }

            selectedPlan = plan.SelectAssets(sampleAssets);
        }

        var importTimer = Stopwatch.StartNew();
        var importResult = selectedPlan.IsValid
            ? new SolidWorksImportService(solidWorks).Import(selectedPlan)
            : new SolidWorksImportResult(
                Array.Empty<ImportedBodyPart>(),
                Array.Empty<SolidWorksImportedAsset>(),
                selectedPlan.Errors,
                new SolidWorksDocumentLifecycle(0, 0, 0, 0, Array.Empty<string>()));
        importTimer.Stop();

        SolidWorksAssemblyResult? assembly = null;
        if (options.Assembly)
        {
            if (string.IsNullOrWhiteSpace(options.AssemblyTemplate))
            {
                Console.Error.WriteLine("--assembly requires --template <asmdot>.");
                return 2;
            }

            var partPaths = importResult.Assets
                .Where(asset => asset.SaveSucceeded && asset.ReopenSucceeded)
                .Select(asset => asset.NativePartPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            assembly = new SolidWorksAssemblyService(solidWorks).Create(
                options.AssemblyTemplate,
                Path.Combine(options.OutputDirectory, "assembly", "smoke-assembly.SLDASM"),
                partPaths);
        }

        SolidWorksPlacedAssemblyResult? placedAssembly = null;
        SolidWorksAssemblySyncResult? repeatSync = null;
        BridgeSyncOperationResult? recovery = null;
        BoardPlacementTransformResult? boardTransform = null;
        SolidWorksPlacedBoardOccurrence? boardOccurrence = null;
        SolidWorksPlacedBoardOccurrence? syncBoardOccurrence = null;
        SolidWorksPlacedOccurrence[] occurrences = Array.Empty<SolidWorksPlacedOccurrence>();
        if (options.PlacedAssembly || repeatSyncRequested)
        {
            occurrences = placementPlan?.Requests
                .Select(request => new SolidWorksPlacedOccurrence(
                    request.ComponentId,
                    request.Designator,
                    request.BodyOrdinal,
                    request.NativePartPath,
                    request.Transform))
                .ToArray() ?? Array.Empty<SolidWorksPlacedOccurrence>();
            if (importResult.Board is not null
                && importResult.Board.Geometry?.Geometry is { } boardGeometry
                && read.Snapshot is not null)
            {
                boardTransform = BoardPlacementTransformBuilder.Build(
                    read.Snapshot.Properties.Thickness.Mm ?? 0,
                    boardGeometry);
                if (boardTransform.IsSupported)
                {
                    boardOccurrence = new SolidWorksPlacedBoardOccurrence(
                        importResult.Board.NativePartPath,
                        boardTransform.Transform!.Value);
                }
            }

            if (repeatSyncRequested)
            {
                // A repeat import validates the board already owned by the side-car. A board-bearing
                // package is not a request to add a board to an assembly that never had one.
                var targetAssembly = options.RepeatSyncAssembly
                    ?? options.RetryUnfinished
                    ?? options.RollbackAssembly!;
                syncBoardOccurrence = ResolveRepeatSyncBoard(targetAssembly, boardOccurrence);
            }
        }

        if (options.PlacedAssembly)
        {
            placedAssembly = new SolidWorksPlacedAssemblyService(solidWorks).Create(
                options.AssemblyTemplate!,
                Path.Combine(options.OutputDirectory, "assembly", "smoke-placed-assembly.SLDASM"),
                occurrences,
                boardOccurrence);
        }

        if (repeatSyncRequested)
        {
            var recoveryService = new SolidWorksAssemblyRecoveryService(solidWorks);
            if (options.RetryUnfinished is not null)
            {
                recovery = recoveryService.Retry(
                    options.RetryUnfinished,
                    read,
                    selectedPlan,
                    placementPlan!,
                    syncBoardOccurrence);
            }
            else if (options.RollbackAssembly is not null)
            {
                var resolveError = new BridgeSyncHistoryService().ResolveSync(
                    options.RollbackAssembly,
                    options.RollbackTo ?? "confirmed",
                    out var rollbackTargetId);
                if (resolveError is not null || rollbackTargetId is null)
                {
                    Console.Error.WriteLine(resolveError ?? "Rollback target could not be resolved.");
                    return 2;
                }

                recovery = recoveryService.Rollback(
                    options.RollbackAssembly,
                    rollbackTargetId,
                    read,
                    selectedPlan,
                    placementPlan!,
                    syncBoardOccurrence);
            }
            else
            {
                repeatSync = new SolidWorksAssemblySyncService(solidWorks).Sync(
                    options.RepeatSyncAssembly!,
                    read,
                    selectedPlan,
                    placementPlan!,
                    syncBoardOccurrence);
            }
        }

        total.Stop();
        var remainingDocuments = ReadOpenDocuments(solidWorks);
        var baselineAvailable = baselineDocuments.IsAvailable;
        var finalAvailable = remainingDocuments.IsAvailable;
        string[]? createdDocumentsRemaining = null;
        bool? baselinePreserved = null;
        if (baselineAvailable && finalAvailable)
        {
            var baselineSet = new HashSet<string>(
                baselineDocuments.Identities,
                StringComparer.OrdinalIgnoreCase);
            createdDocumentsRemaining = remainingDocuments.Identities
                .Where(item => !baselineSet.Contains(item))
                .ToArray();
            baselinePreserved = baselineDocuments.Identities.All(item =>
                remainingDocuments.Identities.Contains(item, StringComparer.OrdinalIgnoreCase));
        }

        var boardModelRequested = read.Manifest?.Capabilities.Contains(
            BoardModelDescriptor.Capability,
            StringComparer.Ordinal) == true;
        var outlineCompleteness = read.Snapshot?.Outline?.Completeness ?? OutlineCompleteness.Unknown;
        var outlineComplete = !boardModelRequested || outlineCompleteness == OutlineCompleteness.Complete;
        var diagnostics = plan.Diagnostics
            .Concat(placementPlan?.Diagnostics ?? Array.Empty<SolidWorksDiagnostic>())
            .Concat(importResult.Diagnostics)
            .Concat(assembly?.Diagnostics ?? Array.Empty<SolidWorksDiagnostic>())
            .Concat(placedAssembly?.Diagnostics ?? Array.Empty<SolidWorksDiagnostic>())
            .Concat(repeatSync?.Diagnostics ?? Array.Empty<SolidWorksDiagnostic>())
            .ToArray();
        var importedAll = importResult.Assets.Count == selectedPlan.Assets.Count
            && importResult.Assets.All(asset =>
                asset.SaveSucceeded
                && asset.ReopenSucceeded
                && asset.ImportedBodyCount == asset.ReopenedBodyCount
                && asset.ReopenedBodyCount > 0);
        var boardImported = importResult.Board is null
            || (importResult.Board.SaveSucceeded
                && importResult.Board.ReopenSucceeded
                && importResult.Board.ImportedBodyCount == importResult.Board.ReopenedBodyCount
                && importResult.Board.Geometry is { IsValid: true });
        var mappedAll = importResult.BodyParts.Count == selectedPlan.BodyReferences.Count;
        var assemblyOk = assembly is null || (assembly.Saved && assembly.Reopened);
        var repeatSyncFullInventory = !repeatSyncRequested
            || (placementPlan is not null
                && placementPlan.RequestedDesignators.Count == 0
                && placementPlan.MissingDesignators.Count == 0
                && placementPlan.Requests.Count == placementPlan.SupportedBodyReferences);
        var placementRequested = options.PlacedAssembly || repeatSyncRequested;
        var placementOk = !placementRequested
            || (placementPlan is { IsValid: true }
                && (repeatSyncRequested
                    ? repeatSyncFullInventory && (repeatSync is { Success: true } || recovery is { Success: true })
                    : placedAssembly is { Saved: true, Reopened: true, TransformsVerified: true }
                        && (importResult.Board is null
                            || (boardOccurrence is not null
                                && placedAssembly.BoardOccurrence is { Verified: true, Fixed: true }))));
        var cleanupVerified = importResult.Lifecycle.CleanupStatus == SolidWorksCleanupStatus.Verified
            && (assembly is null || assembly.Lifecycle.CleanupStatus == SolidWorksCleanupStatus.Verified)
            && (placedAssembly is null || placedAssembly.Lifecycle.CleanupStatus == SolidWorksCleanupStatus.Verified)
            && (repeatSync is null || repeatSync.Lifecycle.CleanupStatus == SolidWorksCleanupStatus.Verified);
        var success = plan.IsValid
            && (placementPlan is null || placementPlan.IsValid)
            && importResult.Assets.Count == selectedPlan.Assets.Count
            && importedAll
            && boardImported
            && mappedAll
            && assemblyOk
            && placementOk
            && repeatSyncFullInventory
            && (recovery is null || recovery.Success)
            && baselineAvailable
            && finalAvailable
            && baselinePreserved == true
            && createdDocumentsRemaining is { Length: 0 }
            && cleanupVerified
            && outlineComplete
            && diagnostics.All(item => item.Severity != SolidWorksDiagnosticSeverity.Error);

        var report = new
        {
            success,
            mode = options.RetryUnfinished is not null
                ? "retry-unfinished"
                : options.RollbackAssembly is not null
                    ? "rollback"
                    : options.RepeatSyncAssembly is not null
                        ? "repeat-sync"
                        : options.PlacedAssembly ? "placed" : options.Sample ? "sample" : "all",
            solidWorksRevision = revision,
            solidWorksBuild = build,
            packageId = read.Manifest?.PackageId,
            packageReadSuccess = read.IsSuccess,
            boardModelRequested,
            outlineCompleteness = outlineCompleteness.ToString(),
            outlineComplete,
            packageComponents = read.Snapshot?.Components.Count ?? 0,
            catalogComponents = read.Models?.Components.Count ?? 0,
            selectedUniqueAssets = selectedPlan.Assets.Count,
            selectedBodyReferences = selectedPlan.BodyReferences.Count,
            importedAssets = importResult.Assets.Count,
            nativeParts = importResult.Assets.Count(asset => asset.SaveSucceeded && asset.ReopenSucceeded),
            mappedBodyParts = importResult.BodyParts.Count,
            importMilliseconds = importTimer.ElapsedMilliseconds,
            totalMilliseconds = total.ElapsedMilliseconds,
            assets = importResult.Assets,
            bodyParts = importResult.BodyParts,
            board = importResult.Board is null
                ? null
                : new
                {
                    assetPath = importResult.Board.AssetPath,
                    nativePartPath = importResult.Board.NativePartPath,
                    importedBodyCount = importResult.Board.ImportedBodyCount,
                    reopenedBodyCount = importResult.Board.ReopenedBodyCount,
                    saveSucceeded = importResult.Board.SaveSucceeded,
                    reopenSucceeded = importResult.Board.ReopenSucceeded,
                    geometry = importResult.Board.Geometry?.Geometry,
                    geometryDiagnostics = importResult.Board.Geometry?.Diagnostics,
                },
            boardPlacement = boardTransform is null && boardOccurrence is null
                ? null
                : new
                {
                    supported = boardTransform?.IsSupported,
                    translationXMm = boardTransform?.TranslationXMm,
                    translationYMm = boardTransform?.TranslationYMm,
                    translationZMm = boardTransform?.TranslationZMm,
                    expectedTopSurfaceZMm = boardTransform?.ExpectedTopSurfaceZMm,
                    resultingTopSurfaceZMm = boardTransform?.ResultingTopSurfaceZMm,
                    transform = boardTransform?.Transform is { } matrix ? MatrixArray(matrix) : null,
                    diagnostics = boardTransform?.Diagnostics ?? Array.Empty<SolidWorksDiagnostic>(),
                },
            assembly,
            placement = placementPlan is null
                ? null
                : new
                {
                    requestedDesignators = placementPlan.RequestedDesignators,
                    selectedDesignators = placementPlan.SelectedDesignators,
                    missingDesignators = placementPlan.MissingDesignators,
                    supportedBodyReferences = placementPlan.SupportedBodyReferences,
                    unsupportedBodyReferences = placementPlan.UnsupportedBodyReferences,
                    boardOriginMm = placementPlan.BoardOriginMm,
                    requests = placementPlan.Requests.Select(PlacementRequestReport).ToArray(),
                    diagnostics = placementPlan.Diagnostics,
                },
            placedAssembly = placedAssembly is null ? null : PlacedAssemblyReport(placedAssembly),
            repeatSyncFullInventory,
            repeatSync = repeatSync is null ? null : RepeatSyncReport(repeatSync),
            recovery = recovery is null
                ? null
                : new
                {
                    operation = recovery.Operation,
                    sourceSyncId = recovery.SourceSyncId,
                    targetSyncId = recovery.TargetSyncId,
                    success = recovery.Success,
                    status = recovery.Status,
                    verification = recovery.Verification,
                    changeCount = recovery.ChangeCount,
                    reason = recovery.Reason,
                    changes = recovery.Changes.Select(item => new
                    {
                        category = item.Category.ToString(),
                        key = item.Key,
                        componentId = item.ComponentId,
                        bodyOrdinal = item.BodyOrdinal,
                        reason = item.Reason,
                    }).ToArray(),
                    changeSummary = recovery.Summary is null
                        ? null
                        : new
                        {
                            newChanges = recovery.Summary.NewChanges,
                            appliedChanges = recovery.Summary.AppliedChanges,
                            confirmedChanges = recovery.Summary.ConfirmedChanges,
                            conflicts = recovery.Summary.Conflicts,
                            unresolved = recovery.Summary.Unresolved,
                            incompleteOperations = recovery.Summary.IncompleteOperations,
                        },
                },
            baselineSnapshot = SnapshotReport(baselineDocuments),
            finalSnapshot = SnapshotReport(remainingDocuments),
            baselineDocuments = baselineAvailable ? baselineDocuments.Identities : null,
            remainingDocuments = finalAvailable ? remainingDocuments.Identities : null,
            createdDocumentsRemaining,
            baselinePreserved,
            cleanupStatus = new
            {
                import = importResult.Lifecycle.CleanupStatus.ToString(),
                assembly = assembly?.Lifecycle.CleanupStatus.ToString(),
                placedAssembly = placedAssembly?.Lifecycle.CleanupStatus.ToString(),
                repeatSync = repeatSync?.Lifecycle.CleanupStatus.ToString(),
                verified = cleanupVerified,
            },
            documentLifecycle = new
            {
                import = importResult.Lifecycle,
                assembly = assembly?.Lifecycle,
                placedAssembly = placedAssembly?.Lifecycle,
                repeatSync = repeatSync?.Lifecycle,
            },
            diagnostics,
        };

        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));
        Console.WriteLine("mode=" + report.mode);
        Console.WriteLine("packageId=" + report.packageId);
        Console.WriteLine("assets=" + selectedPlan.Assets.Count + " imported=" + importResult.Assets.Count);
        Console.WriteLine("bodyReferences=" + selectedPlan.BodyReferences.Count + " mapped=" + importResult.BodyParts.Count);
        if (importResult.Board is not null)
        {
            var geometry = importResult.Board.Geometry?.Geometry;
            Console.WriteLine(
                "boardBodies=" + importResult.Board.ReopenedBodyCount +
                " boardBounds=" + (geometry is null ? "unavailable" : $"{geometry.WidthMm:R}x{geometry.HeightMm:R}x{geometry.ThicknessMm:R}") +
                " boardVolume=" + (geometry is null ? "unavailable" : geometry.VolumeMm3.ToString("R")) +
                " geometryValid=" + (importResult.Board.Geometry?.IsValid ?? false));
        }
        Console.WriteLine("revision=" + revision + " build=" + build);
        Console.WriteLine("result=" + resultPath);
        foreach (var diagnostic in diagnostics)
            Console.WriteLine(diagnostic.Severity + " " + diagnostic.Code + " " + diagnostic.Path + ": " + diagnostic.Message);
        if (assembly is not null)
            Console.WriteLine("assemblyComponents=" + assembly.ComponentCount + " reopened=" + assembly.ReopenedComponentCount);
        if (placedAssembly is not null)
        {
            Console.WriteLine(
                "placedOccurrences=" + placedAssembly.AddedOccurrences +
                " reopened=" + placedAssembly.ReopenedOccurrences +
                " transformsVerified=" + placedAssembly.TransformsVerified);
            if (placedAssembly.BoardOccurrence is not null)
            {
                Console.WriteLine(
                    "boardOccurrenceFixed=" + placedAssembly.BoardOccurrence.Fixed +
                    " boardVerified=" + placedAssembly.BoardOccurrence.Verified +
                    " boardResidual=" + placedAssembly.BoardOccurrence.TranslationResidualMm.ToString("R"));
            }
        }

        if (repeatSync is not null)
        {
            Console.WriteLine(
                "repeatSyncStatus=" + repeatSync.Status +
                " updated=" + repeatSync.Updated +
                " added=" + repeatSync.Added +
                " stale=" + repeatSync.MarkedStale +
                " skipped=" + repeatSync.Skipped +
                " conflicts=" + repeatSync.Conflicts +
                " warnings=" + repeatSync.Warnings.Count);
            if (repeatSync.ChangeSummary is not null)
            {
                Console.WriteLine(
                    "changeSummary new=" + repeatSync.ChangeSummary.NewChanges +
                    " applied=" + repeatSync.ChangeSummary.AppliedChanges +
                    " confirmed=" + repeatSync.ChangeSummary.ConfirmedChanges +
                    " conflicts=" + repeatSync.ChangeSummary.Conflicts +
                    " unresolved=" + repeatSync.ChangeSummary.Unresolved +
                    " incomplete=" + repeatSync.ChangeSummary.IncompleteOperations);
            }
            foreach (var warning in repeatSync.Warnings)
                Console.WriteLine("warning " + warning);
        }

        if (recovery is not null)
        {
            Console.WriteLine(
                "recovery=" + recovery.Operation +
                " source=" + (recovery.SourceSyncId ?? "none") +
                " target=" + (recovery.TargetSyncId ?? "none") +
                " status=" + recovery.Status +
                " verification=" + recovery.Verification +
                " changes=" + recovery.ChangeCount);
            if (recovery.Reason is not null)
                Console.WriteLine("reason=" + recovery.Reason);
        }

        Console.WriteLine("success=" + success);
        Console.WriteLine(
            "baseline=" + baselineDocuments.Status + "/" + baselineDocuments.Count +
            " final=" + remainingDocuments.Status + "/" + remainingDocuments.Count +
            " createdDocumentsRemaining=" + (createdDocumentsRemaining is null ? "unknown" : createdDocumentsRemaining.Length.ToString()) +
            " baselinePreserved=" + (baselinePreserved is null ? "unknown" : baselinePreserved.Value.ToString()) +
            " cleanup=" + importResult.Lifecycle.CleanupStatus +
            (assembly is null ? string.Empty : "/" + assembly.Lifecycle.CleanupStatus) +
            (placedAssembly is null ? string.Empty : "/" + placedAssembly.Lifecycle.CleanupStatus) +
            (repeatSync is null ? string.Empty : "/" + repeatSync.Lifecycle.CleanupStatus));
        return success ? 0 : 1;
    }

    /// <summary>Journal operations intentionally run without connecting to SOLIDWORKS.</summary>
    private static int RunHistoryOperation(SmokeOptions options, string resultPath)
    {
        var service = new BridgeSyncHistoryService();
        BridgeSyncOperationResult result;
        if (options.HistoryAssembly is not null)
            result = service.List(options.HistoryAssembly);
        else if (options.CompareAssembly is not null)
            result = service.Compare(
                options.CompareAssembly,
                options.CompareFrom ?? "confirmed",
                options.CompareTo ?? "confirmed");
        else
            result = service.Reject(options.RejectAssembly!, options.RejectReason);

        var report = new
        {
            mode = result.Operation,
            success = result.Success,
            status = result.Status,
            verification = result.Verification,
            sourceSyncId = result.SourceSyncId,
            targetSyncId = result.TargetSyncId,
            changeCount = result.ChangeCount,
            reason = result.Reason,
            history = result.History,
            comparison = result.Comparison is null
                ? null
                : new
                {
                    sourceSyncId = result.Comparison.SourceSyncId,
                    targetSyncId = result.Comparison.TargetSyncId,
                    sourceState = result.Comparison.SourceState,
                    targetState = result.Comparison.TargetState,
                    changeCounts = result.Comparison.ChangeCounts,
                    conflicts = result.Comparison.Conflicts,
                    unresolved = result.Comparison.Unresolved,
                    changes = result.Comparison.Changes.Select(item => new
                    {
                        category = item.Category.ToString(),
                        key = item.Key,
                        componentId = item.ComponentId,
                        bodyOrdinal = item.BodyOrdinal,
                        reason = item.Reason,
                        before = item.Before,
                        after = item.After,
                        boardBefore = item.BoardBefore,
                        boardAfter = item.BoardAfter,
                    }).ToArray(),
                },
        };
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));
        Console.WriteLine("mode=" + report.mode);
        Console.WriteLine("status=" + report.status + " verification=" + report.verification);
        Console.WriteLine("source=" + (report.sourceSyncId ?? "none") + " target=" + (report.targetSyncId ?? "none"));
        Console.WriteLine("changes=" + report.changeCount);
        if (result.History is not null)
        {
            foreach (var row in result.History.Rows)
            {
                Console.WriteLine(
                    "sync " + row.SyncId +
                    " package=" + (row.PackageId ?? "none") +
                    " utc=" + row.TimestampUtc +
                    " previous=" + (row.PreviousConfirmedSyncId ?? "none") +
                    " status=" + row.Status +
                    " changes=" + row.ChangeCount +
                    " conflicts=" + row.Conflicts +
                    " unresolved=" + row.Unresolved +
                    (row.IsConfirmed ? " confirmed" : string.Empty));
            }
        }

        if (result.Reason is not null)
            Console.WriteLine("reason=" + result.Reason);
        Console.WriteLine("result=" + resultPath);
        return result.Success ? 0 : 1;
    }

    private static bool StateConfirmsEmptyInventory(string assemblyPath)
    {
        var state = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(assemblyPath),
            out _);
        return state is { Entities.Count: 0, Board: null, ConfirmedSyncId: not null }
            && state.History.Any(item =>
                item.SyncId == state.ConfirmedSyncId
                && item.Verified
                && item.After is { Entities.Count: 0, Board: null });
    }

    private static SolidWorksPlacedBoardOccurrence? ResolveRepeatSyncBoard(
        string assemblyPath,
        SolidWorksPlacedBoardOccurrence? packageBoard)
    {
        BridgeAssemblyState? state = null;
        try
        {
            state = BridgeAssemblyStateStore.TryLoad(
                BridgeAssemblyState.SidePathFor(Path.GetFullPath(assemblyPath)),
                out _);
        }
        catch
        {
            // The sync service reports an unusable path or side-car with its own diagnostic code.
        }

        return SolidWorksAssemblySyncService.RequestedBoardForRepeatSync(state, packageBoard);
    }

    /// <summary>Read-only health report: no imports, state writes, recovery or CAD mutations.</summary>
    private static int RunDiagnoseOperation(SmokeOptions options, string resultPath)
    {
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actual = null;
        var warnings = new List<string>();
        string? baselineError;
        if (SolidWorksConnection.TryConnect(out var solidWorks, out var connectionMessage)
            && solidWorks is not null)
        {
            var read = new SolidWorksAssemblyDiagnosticsReader(solidWorks).Read(
                options.DiagnoseAssembly!,
                StateConfirmsEmptyInventory(options.DiagnoseAssembly!));
            actual = read.Components;
            warnings.AddRange(read.Warnings);
            baselineError = read.Error;
            if (read.Lifecycle is not null)
                warnings.AddRange(read.Lifecycle.Warnings);
        }
        else
        {
            baselineError = "SOLIDWORKS is unavailable: " + connectionMessage;
        }

        var result = new BridgeSyncDiagnosticsService().Diagnose(
            options.DiagnoseAssembly!,
            actual,
            baselineError,
            warnings);

        var report = new
        {
            mode = "diagnose",
            timestampUtc = result.TimestampUtc,
            assemblyPath = result.AssemblyPath,
            statePath = result.StatePath,
            schemaVersion = result.SchemaVersion,
            overallStatus = result.OverallStatus.ToString(),
            confirmedSyncId = result.ConfirmedSyncId,
            confirmedPackageId = result.ConfirmedPackageId,
            reason = result.Reason,
            components = result.Components.Select(item => new
            {
                componentId = item.ComponentId,
                bodyOrdinal = item.BodyOrdinal,
                packageState = item.PackageState,
                assemblyState = item.AssemblyState,
                ownership = item.Ownership,
                hasChanges = item.HasChanges,
                canUpdateSafely = item.CanUpdateSafely,
                reasons = item.Reasons,
            }).ToArray(),
            history = new
            {
                confirmedSyncId = result.History.ConfirmedSyncId,
                confirmedPackageId = result.History.ConfirmedPackageId,
                activeSyncId = result.History.ActiveSyncId,
                hasUnfinished = result.History.HasUnfinished,
                confirmedEntryValid = result.History.ConfirmedEntryValid,
                changeCount = result.History.ChangeCount,
                conflicts = result.History.Conflicts,
                unresolved = result.History.Unresolved,
                issues = result.History.Issues,
            },
            recovery = new
            {
                hasUnfinished = result.Recovery.HasUnfinished,
                retryAvailable = result.Recovery.RetryAvailable,
                retryReason = result.Recovery.RetryReason,
                rejectAvailable = result.Recovery.RejectAvailable,
                rejectReason = result.Recovery.RejectReason,
                rollbackAvailable = result.Recovery.RollbackAvailable,
                rollbackReason = result.Recovery.RollbackReason,
            },
            actualAssemblyVerified = result.ActualAssemblyVerified,
            repeatSyncAllowed = result.RepeatSyncAllowed,
            blockingReasons = result.BlockingReasons,
            warnings = result.Warnings,
            uncertainties = result.Uncertainties,
        };
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));

        Console.WriteLine("mode=diagnose");
        Console.WriteLine("timestampUtc=" + result.TimestampUtc.ToString("O"));
        Console.WriteLine("assembly=" + result.AssemblyPath);
        Console.WriteLine("state=" + result.StatePath);
        Console.WriteLine("schemaVersion=" + (result.SchemaVersion ?? "unknown"));
        Console.WriteLine("status=" + result.OverallStatus);
        Console.WriteLine(
            "confirmedSync=" + (result.ConfirmedSyncId ?? "none") +
            " confirmedPackage=" + (result.ConfirmedPackageId ?? "none"));
        Console.WriteLine("reason=" + result.Reason);
        foreach (var component in result.Components)
        {
            Console.WriteLine(
                "component id=" + (component.ComponentId ?? "unproven") +
                " body=" + (component.BodyOrdinal?.ToString() ?? "unproven") +
                " package=" + component.PackageState +
                " assembly=" + component.AssemblyState +
                " ownership=" + component.Ownership +
                " changes=" + component.HasChanges +
                " safeUpdate=" + component.CanUpdateSafely);
            foreach (var reason in component.Reasons)
                Console.WriteLine("  reason=" + reason);
        }

        Console.WriteLine(
            "history unfinished=" + result.History.HasUnfinished +
            " changes=" + result.History.ChangeCount +
            " conflicts=" + result.History.Conflicts +
            " unresolved=" + result.History.Unresolved);
        Console.WriteLine(
            "recovery retry=" + result.Recovery.RetryAvailable +
            "/" + result.Recovery.RetryReason +
            " reject=" + result.Recovery.RejectAvailable +
            "/" + result.Recovery.RejectReason +
            " rollback=" + result.Recovery.RollbackAvailable +
            "/" + result.Recovery.RollbackReason);
        foreach (var blocking in result.BlockingReasons)
            Console.WriteLine("blocking=" + blocking.Code + " " + blocking.Message);
        foreach (var warning in result.Warnings)
            Console.WriteLine("warning=" + warning.Code + " " + warning.Message);
        foreach (var uncertain in result.Uncertainties)
            Console.WriteLine("uncertain=" + uncertain.Code + " " + uncertain.Message);
        Console.WriteLine("assemblyVerified=" + result.ActualAssemblyVerified);
        Console.WriteLine("repeatSyncAllowed=" + result.RepeatSyncAllowed);
        Console.WriteLine("result=" + resultPath);
        return result.OverallStatus is BridgeSyncHealthStatus.Healthy or BridgeSyncHealthStatus.Warning ? 0 : 1;
    }

    /// <summary>Creates a new empty assembly and writes its verified empty Bridge ownership baseline.</summary>
    private static int RunBootstrapOperation(SmokeOptions options, string resultPath)
    {
        SolidWorksBootstrapResult result;
        string? connectionMessage = null;
        if (!SolidWorksConnection.TryConnect(out var solidWorks, out connectionMessage) || solidWorks is null)
        {
            result = new SolidWorksBootstrapResult(
                false,
                options.BootstrapAssembly ?? string.Empty,
                BridgeAssemblyState.SidePathFor(options.BootstrapAssembly ?? string.Empty),
                Path.GetFileName(options.BootstrapAssembly ?? string.Empty),
                0,
                null,
                null,
                false,
                false,
                "SOLIDWORKS is unavailable: " + connectionMessage,
                Array.Empty<SolidWorksDiagnostic>(),
                Array.Empty<string>());
        }
        else
        {
            result = new SolidWorksAssemblyBootstrapService(solidWorks).CreateEmpty(
                options.AssemblyTemplate!,
                options.BootstrapAssembly!);
        }

        var report = new
        {
            mode = "bootstrap",
            result.Success,
            result.AssemblyPath,
            result.SideCarPath,
            result.AssemblyFileName,
            result.ComponentCount,
            result.ConfirmedSyncId,
            result.SchemaVersion,
            result.LiveInventoryVerified,
            result.StateVerified,
            result.Error,
            diagnostics = result.Diagnostics.Select(item => new
            {
                code = item.Code,
                severity = item.Severity.ToString(),
                path = item.Path,
                message = item.Message,
            }).ToArray(),
            warnings = result.Warnings,
        };
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));
        Console.WriteLine(
            "mode=bootstrap success=" + (result.Success ? "true" : "false") +
            " assembly=" + result.AssemblyPath +
            " sideCar=" + result.SideCarPath +
            " components=" + result.ComponentCount.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            " confirmedSyncId=" + (result.ConfirmedSyncId ?? "none") +
            " reason=" + (result.Error ?? "ok"));
        foreach (var diagnostic in result.Diagnostics.Where(item =>
                     item.Severity == SolidWorksDiagnosticSeverity.Error))
        {
            Console.Error.WriteLine("error=" + diagnostic.Code + " " + diagnostic.Message);
        }

        Console.WriteLine("result=" + resultPath);
        return result.Success ? 0 : 1;
    }

    /// <summary>Creates the first Bridge-owned assembly from the package and writes its sidecar.</summary>
    private static int RunInitialImportOperation(SmokeOptions options, string resultPath)
    {
        InitialAssemblyResult result;
        if (!SolidWorksConnection.TryConnect(out var solidWorks, out var connectionMessage) || solidWorks is null)
        {
            result = new InitialAssemblyResult(
                false,
                options.InitialImportAssembly ?? string.Empty,
                BridgeAssemblyState.SidePathFor(options.InitialImportAssembly ?? string.Empty),
                null,
                0,
                0,
                0,
                new[]
                {
                    new SolidWorksDiagnostic(
                        "SW-INIT-CONNECT",
                        SolidWorksDiagnosticSeverity.Error,
                        "solidworks",
                        "SOLIDWORKS is unavailable: " + connectionMessage),
                });
        }
        else
        {
            var read = ExchangePackageReader.Read(options.PackageDirectory);
            var nativeDirectory = Path.Combine(options.OutputDirectory, "native");
            var importPlan = SolidWorksImportPlanBuilder.Build(
                read,
                options.PackageDirectory,
                nativeDirectory);
            var placement = SolidWorksPlacementRequestBuilder.Build(
                read,
                importPlan,
                designators: null,
                maxComponents: int.MaxValue);
            result = new InitialAssemblyService(solidWorks).Create(
                options.AssemblyTemplate!,
                options.InitialImportAssembly!,
                options.PackageDirectory,
                read,
                importPlan,
                placement,
                nativeDirectory,
                stage => Console.WriteLine("initial-progress|" + stage));
        }

        var report = new
        {
            mode = "initial-import",
            result.Success,
            result.AssemblyPath,
            result.SideCarPath,
            result.ConfirmedSyncId,
            result.Components,
            result.BoardOccurrences,
            result.IdentityCount,
            diagnostics = result.Diagnostics.Select(item => new
            {
                code = item.Code,
                severity = item.Severity.ToString(),
                path = item.Path,
                message = item.Message,
            }).ToArray(),
        };
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));
        Console.WriteLine(
            "mode=initial-import success=" + (result.Success ? "true" : "false") +
            " assembly=" + result.AssemblyPath +
            " components=" + result.Components.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            " board=" + result.BoardOccurrences.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            " identities=" + result.IdentityCount.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            " confirmedSyncId=" + (result.ConfirmedSyncId ?? "none"));
        foreach (var diagnostic in result.Diagnostics.Where(item =>
                     item.Severity == SolidWorksDiagnosticSeverity.Error))
        {
            Console.Error.WriteLine("error=" + diagnostic.Code + " " + diagnostic.Message);
        }

        Console.WriteLine("result=" + resultPath);
        return result.Success ? 0 : 1;
    }

    /// <summary>Read-only SOLIDWORKS and assembly status for the Bridge panel. Never saves or mutates.</summary>
    private static int RunUiStatusOperation(SmokeOptions options, string resultPath)
    {
        var connected = SolidWorksConnection.TryConnect(out var solidWorks, out var connectionMessage);
        string? version = null;
        string? build = null;
        string? activeTitle = null;
        var activeType = "none";
        string? activePath = null;
        int? componentCount = null;
        if (connected && solidWorks is not null)
        {
            try
            {
                version = solidWorks.RevisionNumber();
                solidWorks.GetBuildNumbers2(out var baseVersion, out var currentVersion, out var hotFixes);
                build = baseVersion + "/" + currentVersion + "/" + hotFixes;
            }
            catch
            {
                version ??= "unknown";
                build ??= "unknown";
            }

            try
            {
                var document = solidWorks.ActiveDoc as ModelDoc2;
                if (document is not null)
                {
                    activeTitle = document.GetTitle();
                    activePath = document.GetPathName();
                    activeType = document.GetType() switch
                    {
                        (int)swDocumentTypes_e.swDocASSEMBLY => "assembly",
                        (int)swDocumentTypes_e.swDocPART => "part",
                        (int)swDocumentTypes_e.swDocDRAWING => "drawing",
                        _ => "other",
                    };
                    if (document is AssemblyDoc assembly)
                    {
                        componentCount = (assembly.GetComponents(false) as object[]
                            ?? Array.Empty<object>()).Length;
                    }
                }
            }
            catch
            {
                // The active document is optional for the panel.
            }
        }

        var assemblyPath = options.UiAssembly;
        if (string.IsNullOrWhiteSpace(assemblyPath)
            && string.Equals(activeType, "assembly", StringComparison.Ordinal))
        {
            assemblyPath = activePath;
        }

        var verification = "not_checked";
        string? diagnosticsStatus = null;
        if (!string.IsNullOrWhiteSpace(assemblyPath) && File.Exists(assemblyPath))
        {
            try
            {
                var diagnostics = new BridgeSyncDiagnosticsService().Diagnose(assemblyPath);
                diagnosticsStatus = diagnostics.OverallStatus.ToString();
                verification = diagnosticsStatus + (diagnostics.ActualAssemblyVerified
                    ? ":verified"
                    : ":not_verified");
            }
            catch (Exception ex)
            {
                verification = "error:" + ex.GetType().Name;
            }
        }

        var report = new
        {
            mode = "ui-status",
            connected,
            connectionMessage,
            version,
            build,
            activeTitle,
            activeType,
            activePath,
            componentCount,
            assemblyPath,
            verification,
            diagnosticsStatus,
        };
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));
        Console.WriteLine(
            "mode=ui-status connected=" + connected +
            " version=" + (version ?? "unknown") +
            " type=" + activeType +
            " components=" + (componentCount?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "n/a") +
            " verification=" + verification);
        return connected ? 0 : 2;
    }

    /// <summary>
    /// Read-only repeat-import preview: loads the package, inspects the live assembly and runs the
    /// existing planner. It never imports, saves, adds, replaces, deletes or writes side-car state.
    /// </summary>
    private static int RunSyncPreviewOperation(SmokeOptions options, string resultPath)
    {
        var read = ExchangePackageReader.Read(options.PackageDirectory);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            read,
            options.PackageDirectory,
            Path.Combine(options.OutputDirectory, "native"));
        var placementPlan = SolidWorksPlacementRequestBuilder.Build(
            read,
            importPlan,
            designators: null,
            maxComponents: int.MaxValue);

        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actual = null;
        SolidWorksAssemblyReadResult? inspection = null;
        var warnings = new List<string>();
        string? baselineError;
        if (SolidWorksConnection.TryConnect(out var solidWorks, out var connectionMessage)
            && solidWorks is not null)
        {
            inspection = new SolidWorksAssemblyDiagnosticsReader(solidWorks).Read(
                options.SyncPreviewAssembly!,
                StateConfirmsEmptyInventory(options.SyncPreviewAssembly!),
                stage => Console.WriteLine("preview-progress|" + stage));
            actual = inspection.Success ? inspection.Components : null;
            baselineError = inspection.Error;
            warnings.AddRange(inspection.Warnings);
            if (inspection.Lifecycle is not null)
                warnings.AddRange(inspection.Lifecycle.Warnings);
        }
        else
        {
            baselineError = "SOLIDWORKS is unavailable: " + connectionMessage;
        }

        var result = new BridgeSyncPreviewService().Preview(
            options.SyncPreviewAssembly!,
            options.PackageDirectory,
            read,
            importPlan,
            placementPlan,
            actual,
            baselineError,
            warnings,
            options.ExcludeDesignators,
            inspection?.InventoryDiagnostics);

        static string KeyOf(string? componentId, int? bodyOrdinal) =>
            (componentId ?? string.Empty) + "\u001f" +
            (bodyOrdinal?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);

        var inventoryByName = result.Inventory
            .GroupBy(item => item.OccurrenceName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);        var ownershipByKey = result.Ownership
            .Where(item => item.ComponentId is not null)
            .GroupBy(item => KeyOf(item.ComponentId, item.BodyOrdinal), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var requestByKey = placementPlan.Requests
            .GroupBy(item => KeyOf(item.ComponentId, item.BodyOrdinal), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var decisionByKey = (result.IncrementalDecisions ?? Array.Empty<BridgeIncrementalDecision>())
            .Where(item => item.ComponentId is not null)
            .GroupBy(item => KeyOf(item.ComponentId, item.BodyOrdinal), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var actualByName = (actual ?? Array.Empty<SolidWorksAssemblyComponentSnapshot>())
            .GroupBy(item => item.OccurrenceName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var modelByKey = new Dictionary<string, (int BodyCount, ComponentBodyEntry? Body)>(StringComparer.Ordinal);
        foreach (var model in read.Models?.Components ?? Array.Empty<ComponentModelEntry>())
        {
            foreach (var body in model.Bodies)
                modelByKey[KeyOf(model.ComponentId, body.BodyOrdinal)] = (model.Bodies.Count, body);
        }

        var report = new
        {
            mode = "sync-preview",
            timestampUtc = result.TimestampUtc,
            excludedDesignators = options.ExcludeDesignators ?? Array.Empty<string>(),
            assemblyPath = result.AssemblyPath,
            packagePath = result.PackagePath,
            packageId = result.PackageId,
            confirmedSyncId = result.ConfirmedSyncId,
            confirmedPackageId = result.ConfirmedPackageId,
            schema = result.Schema,
            schemaVersion = result.SchemaVersion,
            plannerVersion = result.PlannerVersion,
            previewId = result.PreviewId,
            packageFingerprint = result.PackageFingerprint,
            inventoryFingerprint = result.InventoryFingerprint,
            ownershipFingerprint = result.OwnershipFingerprint,
            planFingerprint = result.PlanFingerprint,
            baselineError,
            inventoryDiagnostics = result.InventoryDiagnostics,
            documentScope = inspection?.DocumentScope,
            documentLifecycle = inspection?.Lifecycle,
            inventory = result.Inventory.Select(item => new
            {
                occurrenceName = item.OccurrenceName,
                nativePartFileName = item.NativePartFileName,
                transform = item.Transform,
                isFixed = item.IsFixed,
            }).ToArray(),
            ownership = result.Ownership.Select(item => new
            {
                componentId = item.ComponentId,
                bodyOrdinal = item.BodyOrdinal,
                designator = item.Designator,
                occurrenceName = item.OccurrenceName,
                nativePartFileName = item.NativePartFileName,
                transform = item.Transform,
                status = item.Status,
            }).ToArray(),
            inventoryVerified = result.InventoryVerified,
            inventoryStatus = result.InventoryStatus,
            canApply = result.CanApply,
            reason = result.Reason,
            components = result.Components.Select(item =>
            {
                var key = KeyOf(item.ComponentId, item.BodyOrdinal);
                ownershipByKey.TryGetValue(key, out var ownership);
                requestByKey.TryGetValue(key, out var request);
                decisionByKey.TryGetValue(key, out var decision);
                inventoryByName.TryGetValue(item.OccurrenceName, out var inventory);
                return new
                {
                    componentId = item.ComponentId,
                    bodyOrdinal = item.BodyOrdinal,
                    designator = item.Designator,
                    occurrenceName = item.OccurrenceName,
                    expectedOccurrence = decision?.OccurrenceName
                                        ?? (string.Equals(item.Action, "Remove", StringComparison.Ordinal)
                                            ? string.Empty
                                            : item.OccurrenceName),
                    currentState = item.CurrentState,
                    packageState = item.PackageState,
                    ownership = item.Ownership,
                    action = item.Action,
                    placement = item.Placement,
                    geometry = item.Geometry,
                    currentPart = ownership?.NativePartFileName ?? inventory?.NativePartFileName,
                    expectedPart = request is null ? null : Path.GetFileName(request.NativePartPath),
                    currentTransform = ownership is not null
                        ? FormatTransform(ownership.Transform)
                        : inventory is not null ? FormatTransform(inventory.Transform) : null,
                    expectedTransform = request is null ? null : FormatMatrix(request.Transform),
                    bodyCount = modelByKey.TryGetValue(key, out var model) ? model.BodyCount : (int?)null,
                    assetPath = modelByKey.TryGetValue(key, out var bodyModel) ? bodyModel.Body?.AssetPath : null,
                    assetSha256 = modelByKey.TryGetValue(key, out var shaModel)
                                  && shaModel.Body?.AssetPath is { } assetPath
                        ? read.Manifest?.Files.FirstOrDefault(file =>
                            string.Equals(file.Path, assetPath, StringComparison.OrdinalIgnoreCase))?.Sha256
                        : null,
                    suppressed = actualByName.TryGetValue(item.OccurrenceName, out var live)
                        ? live.Suppressed
                        : (bool?)null,
                    geometryFingerprint = decision?.GeometryFingerprint,
                    placementFingerprint = decision?.PlacementFingerprint,
                    identityFingerprint = decision?.IdentityFingerprint,
                    classification = decision?.Classification.ToString(),
                    reasonCode = decision?.ReasonCode,
                    evidence = decision?.Evidence,
                    mutatesAssembly = decision?.MutatesAssembly,
                    willChangeAssembly = item.WillChangeAssembly,
                    reasons = item.Reasons,
                };
            }).ToArray(),
            summary = new
            {
                preserve = result.Summary.Preserve,
                reactivate = result.Summary.Reactivate,
                replaceGeometry = result.Summary.ReplaceGeometry,
                add = result.Summary.Add,
                markStale = result.Summary.MarkStale,
                conflict = result.Summary.Conflict,
                unresolvedIdentity = result.Summary.UnresolvedIdentity,
            },
            blockingReasons = result.BlockingReasons,
            warnings = result.Warnings,
            incremental = new
            {
                totalOccurrences = result.TotalOccurrences,
                unchanged = result.UnchangedCount,
                added = result.AddedCount,
                removed = result.RemovedCount,
                geometryChanged = result.GeometryChangedCount,
                placementChanged = result.PlacementChangedCount,
                identityUnresolved = result.IdentityUnresolvedCount,
                conflict = result.ConflictCount,
                estimatedMutationCount = result.EstimatedMutationCount,
                noOpCount = result.NoOpCount,
                planFingerprint = result.IncrementalPlanFingerprint,
                geometryFingerprint = result.GeometryPlanFingerprint,
                placementFingerprint = result.PlacementPlanFingerprint,
                decisions = (result.IncrementalDecisions ?? Array.Empty<BridgeIncrementalDecision>())
                    .Select(item => new
                    {
                        key = item.Key,
                        componentId = item.ComponentId,
                        bodyOrdinal = item.BodyOrdinal,
                        occurrenceName = item.OccurrenceName,
                        classification = item.Classification.ToString(),
                        action = item.Action.ToString(),
                        geometryFingerprint = item.GeometryFingerprint,
                        placementFingerprint = item.PlacementFingerprint,
                        identityFingerprint = item.IdentityFingerprint,
                        reasonCode = item.ReasonCode,
                        evidence = item.Evidence,
                        mutatesAssembly = item.MutatesAssembly,
                    }).ToArray(),
            },
        };
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));

        Console.WriteLine("mode=sync-preview");
        Console.WriteLine(
            "incremental total=" + result.TotalOccurrences +
            " unchanged=" + result.UnchangedCount +
            " added=" + result.AddedCount +
            " removed=" + result.RemovedCount +
            " geometryChanged=" + result.GeometryChangedCount +
            " placementChanged=" + result.PlacementChangedCount +
            " unresolved=" + result.IdentityUnresolvedCount +
            " conflict=" + result.ConflictCount +
            " mutations=" + result.EstimatedMutationCount +
            " noOp=" + result.NoOpCount);
        Console.WriteLine("timestampUtc=" + result.TimestampUtc.ToString("O"));
        Console.WriteLine("assembly=" + result.AssemblyPath);
        Console.WriteLine("package=" + result.PackagePath);
        Console.WriteLine("packageId=" + (result.PackageId ?? "none"));
        Console.WriteLine(
            "confirmedSync=" + (result.ConfirmedSyncId ?? "none") +
            " confirmedPackage=" + (result.ConfirmedPackageId ?? "none"));
        Console.WriteLine(
            "inventory=" + result.InventoryStatus +
            " verified=" + result.InventoryVerified);
        foreach (var component in result.Components)
        {
            Console.WriteLine(
                "component id=" + (component.ComponentId ?? "unproven") +
                " body=" + (component.BodyOrdinal?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unproven") +
                " designator=" + component.Designator +
                " occurrence=" + component.OccurrenceName +
                " current=" + component.CurrentState +
                " package=" + component.PackageState +
                " ownership=" + component.Ownership +
                " action=" + component.Action +
                " placement=" + component.Placement +
                " geometry=" + component.Geometry +
                " changesAssembly=" + component.WillChangeAssembly);
            foreach (var reason in component.Reasons)
                Console.WriteLine("  reason=" + reason);
        }

        Console.WriteLine(
            "summary preserve=" + result.Summary.Preserve +
            " reactivate=" + result.Summary.Reactivate +
            " replaceGeometry=" + result.Summary.ReplaceGeometry +
            " add=" + result.Summary.Add +
            " markStale=" + result.Summary.MarkStale +
            " conflict=" + result.Summary.Conflict +
            " unresolvedIdentity=" + result.Summary.UnresolvedIdentity);
        foreach (var blocking in result.BlockingReasons)
            Console.WriteLine("blocking=" + blocking.Code + " " + blocking.Message);
        foreach (var warning in result.Warnings)
            Console.WriteLine("warning=" + warning.Code + " " + warning.Message);
        Console.WriteLine("canApply=" + result.CanApply);
        Console.WriteLine("reason=" + result.Reason);
        Console.WriteLine("result=" + resultPath);
        return result.CanApply ? 0 : 1;
    }

    /// <summary>
    /// Applies a saved preview only if it still describes the current package, assembly and ownership
    /// state. Stale previews are rejected before the existing synchronization service is entered.
    /// </summary>
    private static int RunSyncApplyOperation(SmokeOptions options, string resultPath)
    {
        var service = new BridgeSyncApplyService();
        if (!service.TryLoad(options.SyncApplyPreviewPath!, out var preview, out var loadError)
            || preview is null)
        {
            var loadReport = new { mode = "sync-apply", status = "Rejected", previewId = "", error = loadError };
            File.WriteAllText(resultPath, JsonSerializer.Serialize(loadReport, JsonOptions()));
            Console.Error.WriteLine(loadError);
            return 2;
        }

        var read = ExchangePackageReader.Read(preview.PackagePath);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            read,
            preview.PackagePath,
            Path.Combine(options.OutputDirectory, "native"));
        var placementPlan = SolidWorksPlacementRequestBuilder.Build(
            read,
            importPlan,
            designators: null,
            maxComponents: int.MaxValue);

        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actual = null;
        var warnings = new List<string>();
        string? baselineError;
        ISldWorks? solidWorks = null;
        if (SolidWorksConnection.TryConnect(out var connected, out var connectionMessage) && connected is not null)
        {
            solidWorks = connected;
            var inspection = new SolidWorksAssemblyDiagnosticsReader(solidWorks).Read(
                options.SyncApplyAssembly!,
                StateConfirmsEmptyInventory(options.SyncApplyAssembly!));
            actual = inspection.Success ? inspection.Components : null;
            baselineError = inspection.Error;
            warnings.AddRange(inspection.Warnings);
            if (inspection.Lifecycle is not null)
                warnings.AddRange(inspection.Lifecycle.Warnings);
        }
        else
        {
            baselineError = "SOLIDWORKS is unavailable: " + connectionMessage;
        }

        var applyWatch = Stopwatch.StartNew();
        using var memorySampler = new SolidWorksMemorySampler();
        var result = service.Apply(
            preview,
            options.SyncApplyAssembly!,
            read,
            importPlan,
            placementPlan,
            actual,
            baselineError,
            warnings,
            solidWorks,
            excludedDesignators: options.ExcludeDesignators,
            insertionStrategy: options.InsertionStrategy,
            occurrenceNaming: options.OccurrenceNaming,
            partLoadMode: options.PartLoadMode,
            assemblyOpenMode: options.AssemblyOpenMode,
            progress: progressEvent => Console.WriteLine(
                "progress|" + progressEvent.Stage +
                "|" + (progressEvent.ComponentId ?? string.Empty) +
                "|" + (progressEvent.OccurrenceName ?? string.Empty) +
                "|" + progressEvent.Completed.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                "|" + progressEvent.Total.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                "|" + (progressEvent.Message ?? string.Empty).Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ')));
        applyWatch.Stop();

        var report = new
        {
            mode = "sync-apply",
            previewId = result.PreviewId,
            executionId = result.ExecutionId,
            excludedDesignators = options.ExcludeDesignators ?? Array.Empty<string>(),
            packageId = result.PackageId,
            status = result.Status.ToString(),
            success = result.Verified,
            appliedActions = result.AppliedActions,
            verified = result.Verified,
            conflicts = result.Conflicts,
            warnings = result.Warnings,
            blockingReasons = result.BlockingReasons,
            rejectionCode = result.RejectionCode,
            reason = result.Reason,
            syncStatus = result.SyncResult?.Status,
            insertionStrategy = options.InsertionStrategy.ToString(),
            occurrenceNaming = options.OccurrenceNaming.ToString(),
            partLoadMode = options.PartLoadMode.ToString(),
            assemblyOpenMode = options.AssemblyOpenMode.ToString(),
            applyElapsedMs = applyWatch.ElapsedMilliseconds,
            peakSolidWorksWorkingSetMb = memorySampler.PeakWorkingSetMb,
            metrics = result.Metrics,
        };
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));

        Console.WriteLine("mode=sync-apply");
        Console.WriteLine("previewId=" + result.PreviewId);
        Console.WriteLine("packageId=" + (result.PackageId ?? "none"));
        Console.WriteLine("status=" + result.Status);
        if (result.Metrics is { } metrics)
        {
            Console.WriteLine(
                "metrics|occurrences=" + metrics.Occurrences +
                "|uniqueAssets=" + metrics.UniqueAssets +
                "|uniqueParts=" + metrics.UniqueNativeParts +
                "|stepImports=" + metrics.StepImports +
                "|cacheRestores=" + metrics.CacheRestores +
                "|cacheMisses=" + metrics.CacheMisses +
                "|partOpens=" + (metrics.Sync?.PartOpens ?? 0) +
                "|partCloses=" + (metrics.Sync?.PartCloses ?? 0) +
                "|partGroups=" + (metrics.Sync?.PartGroups ?? 0) +
                "|saves=" + (metrics.Sync?.AssemblySaves ?? 0) +
                "|reopens=" + (metrics.Sync?.AssemblyReopens ?? 0) +
                "|rebuilds=" + (metrics.Sync?.Rebuilds ?? 0) +
                "|strategy=" + (metrics.Sync?.Insertion?.Strategy ?? "none") +
                "|names=" + (metrics.Sync?.Insertion?.RenameCalls > 0 ? "Rename" : "IdentityOnly") +
                "|partLoad=" + (metrics.Sync?.PartLoading?.Mode ?? "none") +
                "|assemblyOpen=" + (options.AssemblyOpenMode.ToString()) +
                "|opens=" + (metrics.Sync?.PartLoading?.OpenCalls ?? 0) +
                "|activates=" + (metrics.Sync?.PartLoading?.ActivateCalls ?? 0) +
                "|closes=" + (metrics.Sync?.PartLoading?.CloseCalls ?? 0) +
                "|partOpenMs=" + (metrics.Sync?.PartLoading?.OpenMs ?? 0) +
                "|partActivateMs=" + (metrics.Sync?.PartLoading?.ActivateMs ?? 0) +
                "|partCloseMs=" + (metrics.Sync?.PartLoading?.CloseMs ?? 0) +
                "|addCalls=" + (metrics.Sync?.Insertion?.AddComponentCalls ?? 0) +
                "|batchCalls=" + (metrics.Sync?.Insertion?.BatchAddCalls ?? 0) +
                "|transformMs=" + (metrics.Sync?.Insertion?.TransformMs ?? 0) +
                "|identityMs=" + (metrics.Sync?.Insertion?.IdentityReadMs ?? 0) +
                "|renameMs=" + (metrics.Sync?.Insertion?.RenameMs ?? 0) +
                "|syncMs=" + metrics.SyncMs +
                "|totalMs=" + metrics.TotalMs +
                "|applyElapsedMs=" + applyWatch.ElapsedMilliseconds +
                "|peakSolidWorksWorkingSetMb=" + memorySampler.PeakWorkingSetMb);
        }
        foreach (var action in result.AppliedActions)
            Console.WriteLine("appliedAction=" + action);
        Console.WriteLine("verified=" + result.Verified);
        Console.WriteLine("conflicts=" + result.Conflicts.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var warning in result.Warnings)
            Console.WriteLine("warning=" + warning);
        foreach (var blocking in result.BlockingReasons)
            Console.WriteLine("blocking=" + blocking);
        Console.WriteLine("reason=" + result.Reason);
        Console.WriteLine("result=" + resultPath);
        return result.Status is BridgeSyncApplyStatus.Verified or BridgeSyncApplyStatus.Applied ? 0 : 1;
    }

    /// <summary>
    /// Read-only reconciliation of an uncertain apply, plus explicit confirm-applied / confirm-not-applied
    /// resolutions. Reconciliation never mutates the assembly; only a strict classification may be confirmed.
    /// </summary>
    private static int RunSyncReconcileOperation(SmokeOptions options, string resultPath)
    {
        var assembly = options.SyncReconcileAssembly
            ?? options.SyncConfirmAppliedAssembly
            ?? options.SyncConfirmNotAppliedAssembly!;
        var mode = options.SyncConfirmAppliedAssembly is not null
            ? "sync-confirm-applied"
            : options.SyncConfirmNotAppliedAssembly is not null
                ? "sync-confirm-not-applied"
                : "sync-reconcile";

        var loader = new BridgeSyncApplyService();
        if (!loader.TryLoad(options.SyncResolutionPreviewPath!, out var preview, out var loadError)
            || preview is null)
        {
            var loadReport = new { mode, status = "Rejected", previewId = "", error = loadError };
            File.WriteAllText(resultPath, JsonSerializer.Serialize(loadReport, JsonOptions()));
            Console.Error.WriteLine(loadError);
            return 2;
        }

        var statePath = BridgeAssemblyState.SidePathFor(assembly);
        var state = BridgeAssemblyStateStore.TryLoad(statePath, out var stateError);
        if (state is null)
        {
            var stateReport = new { mode, status = "Rejected", previewId = preview.PreviewId, error = stateError };
            File.WriteAllText(resultPath, JsonSerializer.Serialize(stateReport, JsonOptions()));
            Console.Error.WriteLine(stateError);
            return 2;
        }

        var read = ExchangePackageReader.Read(preview.PackagePath);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            read,
            preview.PackagePath,
            Path.Combine(options.OutputDirectory, "native"));
        var placementPlan = SolidWorksPlacementRequestBuilder.Build(
            read,
            importPlan,
            designators: null,
            maxComponents: int.MaxValue);

        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actual = null;
        var warnings = new List<string>();
        string? baselineError;
        if (SolidWorksConnection.TryConnect(out var solidWorks, out var connectionMessage) && solidWorks is not null)
        {
            var inspection = new SolidWorksAssemblyDiagnosticsReader(solidWorks).Read(
                assembly,
                StateConfirmsEmptyInventory(assembly));
            actual = inspection.Success ? inspection.Components : null;
            baselineError = inspection.Error;
            warnings.AddRange(inspection.Warnings);
            if (inspection.Lifecycle is not null)
                warnings.AddRange(inspection.Lifecycle.Warnings);
        }
        else
        {
            baselineError = "SOLIDWORKS is unavailable: " + connectionMessage;
        }

        var journalService = new BridgeSyncExecutionJournalService();
        var journals = journalService.ListForAssembly(assembly, out _);
        var journalEntry = journals
            .Where(item => string.Equals(item.PreviewId, preview.PreviewId, StringComparison.Ordinal))
            .OrderBy(item => item.CreatedAtUtc, StringComparer.Ordinal)
            .LastOrDefault();

        var checkpointChain = journalEntry is null
            ? Array.Empty<BridgeSyncCheckpoint>()
            : new BridgeSyncCheckpointService().Load(journalEntry.ExecutionId, out _);

        var service = new BridgeSyncReconciliationService();
        var reconciliation = service.Reconcile(
            state,
            preview,
            actual,
            baselineError,
            read,
            importPlan,
            placementPlan,
            board: null,
            warnings,
            journalEntry,
            checkpointChain);

        BridgeSyncResolutionResult? resolution = null;
        if (options.SyncConfirmAppliedAssembly is not null)
        {
            resolution = service.ConfirmApplied(
                state, statePath, preview, reconciliation, read, DateTimeOffset.UtcNow);
        }
        else if (options.SyncConfirmNotAppliedAssembly is not null)
        {
            resolution = service.ConfirmNotApplied(
                state, statePath, preview, reconciliation, read, DateTimeOffset.UtcNow);
        }

        var recoveryActions = reconciliation.Status switch
        {
            BridgeSyncReconciliationStatus.VerifiedApplied => new[] { "sync-confirm-applied" },
            BridgeSyncReconciliationStatus.NotApplied => new[] { "sync-confirm-not-applied" },
            _ => Array.Empty<string>(),
        };
        var report = new
        {
            mode,
            previewId = reconciliation.PreviewId,
            packageId = reconciliation.PackageId,
            status = reconciliation.Status.ToString(),
            confirmedActualState = reconciliation.Status is BridgeSyncReconciliationStatus.VerifiedApplied
                or BridgeSyncReconciliationStatus.NotApplied,
            packageFingerprint = reconciliation.PackageFingerprint,
            inventoryFingerprint = reconciliation.InventoryFingerprint,
            ownershipFingerprint = reconciliation.OwnershipFingerprint,
            planFingerprint = reconciliation.PlanFingerprint,
            expectedInventory = InventoryReport(reconciliation.ExpectedInventory),
            actualInventory = reconciliation.ActualInventory is null
                ? null
                : InventoryReport(reconciliation.ActualInventory),
            changes = reconciliation.Changes.Select(change => new
            {
                category = change.Category.ToString(),
                key = change.Key,
                componentId = change.ComponentId,
                bodyOrdinal = change.BodyOrdinal,
                reason = change.Reason,
            }).ToArray(),
            blockers = reconciliation.Blockers,
            warnings = reconciliation.Warnings,
            reason = reconciliation.Reason,
            executionJournalStatus = reconciliation.ExecutionJournalStatus,
            executionJournalConsistent = reconciliation.ExecutionJournalConsistent,
            lastCompletedStep = reconciliation.LastCompletedStep,
            firstUncertainStep = reconciliation.FirstUncertainStep,
            recoveryEvidence = reconciliation.RecoveryEvidence,
            lastVerifiedCheckpoint = reconciliation.LastVerifiedCheckpoint,
            currentCheckpoint = reconciliation.CurrentCheckpoint,
            completedBatchCount = reconciliation.CompletedBatchCount,
            remainingBatchCount = reconciliation.RemainingBatchCount,
            checkpointChainConsistent = reconciliation.CheckpointChainConsistent,
            resumeAllowed = reconciliation.ResumeAllowed,
            resumeBlockers = reconciliation.ResumeBlockers,
            incrementalEstimatedMutationCount = preview.EstimatedMutationCount,
            incrementalNoOpCount = preview.NoOpCount,
            incrementalPlanFingerprint = preview.IncrementalPlanFingerprint,
            recoveryActions,
            resolution = resolution is null
                ? null
                : new
                {
                    success = resolution.Success,
                    status = resolution.Status,
                    rejectionCode = resolution.RejectionCode,
                    blockers = resolution.Blockers,
                    reason = resolution.Reason,
                },
        };
        var json = JsonSerializer.Serialize(report, JsonOptions());
        File.WriteAllText(resultPath, json);
        File.WriteAllText(
            Path.Combine(options.OutputDirectory, "reconcile-" + Guid.NewGuid().ToString("N") + ".json"),
            json);

        Console.WriteLine("mode=" + mode);
        Console.WriteLine("previewId=" + reconciliation.PreviewId);
        Console.WriteLine("packageId=" + (reconciliation.PackageId ?? "none"));
        Console.WriteLine("status=" + reconciliation.Status);
        Console.WriteLine("confirmedActualState=" +
                          (reconciliation.Status is BridgeSyncReconciliationStatus.VerifiedApplied
                              or BridgeSyncReconciliationStatus.NotApplied));
        foreach (var change in reconciliation.Changes)
            Console.WriteLine(
                "change category=" + change.Category +
                " key=" + change.Key +
                " reason=" + change.Reason);
        foreach (var blocking in reconciliation.Blockers)
            Console.WriteLine("blocking=" + blocking);
        foreach (var warning in reconciliation.Warnings)
            Console.WriteLine("warning=" + warning);
        Console.WriteLine("reason=" + reconciliation.Reason);
        foreach (var action in recoveryActions)
            Console.WriteLine("recoveryAction=" + action);
        if (resolution is not null)
        {
            Console.WriteLine("resolutionStatus=" + resolution.Status);
            Console.WriteLine("resolutionSuccess=" + resolution.Success);
            foreach (var blocking in resolution.Blockers)
                Console.WriteLine("resolutionBlocking=" + blocking);
        }

        Console.WriteLine("result=" + resultPath);
        return resolution is not null
            ? resolution.Success ? 0 : 1
            : reconciliation.Status is BridgeSyncReconciliationStatus.VerifiedApplied
                or BridgeSyncReconciliationStatus.NotApplied
                ? 0
                : 1;
    }

    /// <summary>Reads one durable execution journal without connecting to SOLIDWORKS.</summary>
    private static int RunSyncJournalOperation(SmokeOptions options, string resultPath)
    {
        var journal = new BridgeSyncExecutionJournalService();
        var entry = journal.TryRead(options.JournalExecutionId!, out var error);
        if (entry is null)
        {
            var failure = new { mode = "sync-journal", status = "Rejected", executionId = options.JournalExecutionId, error };
            File.WriteAllText(resultPath, JsonSerializer.Serialize(failure, JsonOptions()));
            Console.Error.WriteLine(error);
            return 2;
        }

        var report = JournalReport(entry);
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));
        PrintJournal(entry);
        Console.WriteLine("result=" + resultPath);
        return entry.Status is BridgeSyncExecutionStatus.Failed or BridgeSyncExecutionStatus.Uncertain ? 1 : 0;
    }

    /// <summary>Lists durable execution journals for one assembly without connecting to SOLIDWORKS.</summary>
    private static int RunSyncJournalListOperation(SmokeOptions options, string resultPath)
    {
        var journal = new BridgeSyncExecutionJournalService();
        var entries = journal.ListForAssembly(options.JournalListAssembly!, out var error);
        var report = new
        {
            mode = "sync-journal-list",
            assembly = Path.GetFileName(options.JournalListAssembly!),
            error = string.IsNullOrWhiteSpace(error) ? null : error,
            executions = entries.Select(JournalReport).ToArray(),
        };
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));
        Console.WriteLine("mode=sync-journal-list");
        foreach (var entry in entries)
        {
            Console.WriteLine(
                "executionId=" + entry.ExecutionId +
                " previewId=" + entry.PreviewId +
                " packageId=" + (entry.PackageId ?? "none") +
                " status=" + entry.Status +
                " steps=" + entry.Steps.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        Console.WriteLine("result=" + resultPath);
        return string.IsNullOrWhiteSpace(error) ? 0 : 1;
    }

    /// <summary>
    /// Dependency graph and preparation commands. They never connect to SOLIDWORKS: the preview JSON
    /// provides the inventory snapshot and the preparation executor is a pure delegate.
    /// </summary>
    private static int RunPreparationOperation(SmokeOptions options, string resultPath)
    {
        var command = options.PreparationCommand!;
        var argument = options.PreparationArgument!;
        var store = new BridgePreparedGeometryArtifactStore();

        if (command is "status" or "validate")
        {
            var valid = store.TryGet(argument, out var artifact, out var error);
            var statusReport = new
            {
                mode = "sync-preparation-" + command,
                preparationId = argument,
                valid = valid && artifact is not null,
                artifact,
                error = string.IsNullOrWhiteSpace(error) ? null : error,
            };
            File.WriteAllText(resultPath, JsonSerializer.Serialize(statusReport, JsonOptions()));
            Console.WriteLine("mode=" + statusReport.mode + " preparationId=" + argument + " valid=" + statusReport.valid);
            if (!string.IsNullOrWhiteSpace(error))
                Console.Error.WriteLine(error);
            return statusReport.valid ? 0 : 1;
        }

        if (command == "list")
        {
            var artifacts = store.List(argument, out var error);
            var listReport = new
            {
                mode = "sync-preparation-list",
                packageId = argument,
                count = artifacts.Count,
                artifacts,
                error = string.IsNullOrWhiteSpace(error) ? null : error,
            };
            File.WriteAllText(resultPath, JsonSerializer.Serialize(listReport, JsonOptions()));
            Console.WriteLine("mode=sync-preparation-list packageId=" + argument + " count=" + artifacts.Count);
            return string.IsNullOrWhiteSpace(error) ? 0 : 1;
        }

        var loader = new BridgeSyncApplyService();
        if (!loader.TryLoad(argument, out var preview, out var loadError) || preview is null)
        {
            File.WriteAllText(
                resultPath,
                JsonSerializer.Serialize(new { mode = "sync-" + command, error = loadError }, JsonOptions()));
            Console.Error.WriteLine(loadError);
            return 2;
        }

        var read = ExchangePackageReader.Read(preview.PackagePath);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            read,
            preview.PackagePath,
            Path.Combine(options.OutputDirectory, "native"));
        var placementPlan = SolidWorksPlacementRequestBuilder.Build(
            read,
            importPlan,
            designators: null,
            maxComponents: int.MaxValue);
        var state = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(preview.AssemblyPath), out var stateError);
        if (state is null)
        {
            File.WriteAllText(
                resultPath,
                JsonSerializer.Serialize(new { mode = "sync-" + command, error = stateError }, JsonOptions()));
            Console.Error.WriteLine(stateError);
            return 2;
        }

        var actual = SnapshotsFromPreview(preview);
        var incremental = BridgeIncrementalSyncPlanner.Build(
            state,
            placementPlan.Requests,
            actual,
            read.Models,
            ArtifactHashes(read, preview.PackagePath));
        var graph = BridgeSyncDependencyGraphBuilder.Build(
            incremental,
            preview.PreviewId,
            preview.PackageId ?? string.Empty);

        var selectedDesignators = new HashSet<string>(
            options.Designators ?? Array.Empty<string>(), StringComparer.Ordinal);
        var designatorByComponent = preview.Components
            .Where(item => item.ComponentId is not null)
            .GroupBy(item => item.ComponentId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Designator, StringComparer.Ordinal);
        var selectedArtifacts = incremental.Decisions
            .Where(item => item.ComponentId is not null
                           && designatorByComponent.TryGetValue(item.ComponentId, out var designator)
                           && selectedDesignators.Contains(designator))
            .Select(item => item.ArtifactFingerprint)
            .ToHashSet(StringComparer.Ordinal);

        BridgePreparationRunResult? run = null;
        var reused = new List<BridgePreparationTaskResult>();
        if (command == "prepare")
        {
            var toPrepare = new List<BridgePreparationTask>();
            foreach (var task in graph.PreparationTasks)
            {
                if (selectedDesignators.Count > 0 && !selectedArtifacts.Contains(task.ArtifactFingerprint))
                    continue;
                var id = BridgePreparedGeometryArtifactStore.IdFor(task.ArtifactFingerprint);
                if (store.TryGet(id, out var existing, out _)
                    && existing is not null
                    && existing.Status is BridgePreparationStatus.Prepared or BridgePreparationStatus.Reused
                    && string.Equals(
                        existing.GeometryFingerprint,
                        task.GeometryFingerprint,
                        StringComparison.Ordinal)
                    && string.Equals(
                        existing.SourceArtifactFingerprint,
                        task.SourceArtifactFingerprint,
                        StringComparison.Ordinal)
                    && string.Equals(
                        existing.PreparationVersion,
                        BridgePreparedGeometryArtifactStore.PreparationVersionValue,
                        StringComparison.Ordinal))
                {
                    reused.Add(new BridgePreparationTaskResult(
                        task.TaskId, task.ArtifactFingerprint, BridgePreparationStatus.Reused,
                        existing.OutputFingerprint, existing.OutputSize, "reused", 0));
                }
                else
                {
                    toPrepare.Add(task);
                }
            }

            var pipelineStore = new BridgePreparedGeometryArtifactStore();
            var pipeline = new StepGeometryPreparationPipeline(
                pipelineStore,
                resolvePath: path =>
                {
                    if (string.IsNullOrWhiteSpace(path))
                        return null;
                    if (File.Exists(path))
                        return path;
                    var combined = Path.Combine(preview.PackagePath, path);
                    return File.Exists(combined) ? combined : null;
                });
            var scheduler = new BridgeGeometryPreparationScheduler(
                2,
                (task, cancellationToken) => pipeline.Prepare(task, cancellationToken));
            run = scheduler.Run(toPrepare);
            foreach (var result in run.Results.Where(item =>
                         item.Status is BridgePreparationStatus.Prepared or BridgePreparationStatus.Reused))
            {
                store.TryWrite(new BridgePreparedGeometryArtifact(
                    BridgePreparedGeometryArtifactStore.IdFor(result.ArtifactFingerprint),
                    result.ArtifactFingerprint,
                    preview.PackageId ?? string.Empty,
                    incremental.Decisions.FirstOrDefault(item =>
                        string.Equals(item.GeometryFingerprint, result.ArtifactFingerprint, StringComparison.Ordinal))
                        ?.GeometryFingerprint ?? result.ArtifactFingerprint,
                    BridgePreparedGeometryArtifactStore.PreparationVersionValue,
                    "StepAp214",
                    result.OutputSize,
                    result.OutputFingerprint ?? string.Empty,
                    result.Status,
                    DateTimeOffset.UtcNow.ToString("O"),
                    "package-artifact-sha256",
                    result.Diagnostic), out _);
            }
        }

        var allResults = (run?.Results ?? Array.Empty<BridgePreparationTaskResult>())
            .Concat(reused)
            .ToArray();
        var preparedCount = allResults.Count(item => item.Status == BridgePreparationStatus.Prepared);
        var reusedCount = allResults.Count(item => item.Status == BridgePreparationStatus.Reused);
        var ready = graph.CanExecute
            && (command == "dependencies"
                || allResults.All(item =>
                    item.Status is BridgePreparationStatus.Prepared or BridgePreparationStatus.Reused));
        var report = new
        {
            mode = "sync-" + command,
            graphId = graph.GraphId,
            graphFingerprint = graph.GraphFingerprint,
            nodeCount = graph.Nodes.Count,
            edgeCount = graph.Edges.Count,
            independentGroups = graph.IndependentGroups,
            criticalPath = graph.CriticalPath,
            uniqueArtifacts = graph.UniqueArtifactCount,
            preparationTasks = graph.PreparationTasks.Count,
            selectedDesignators = selectedDesignators.ToArray(),
            maxDegreeOfParallelism = run?.MaxDegreeOfParallelism,
            effectiveParallelism = run?.EffectiveParallelism,
            totalPreparationMs = run?.TotalDurationMs,
            cacheHits = reusedCount,
            preparedCount,
            reusedCount,
            taskDurations = allResults.Select(item => new
            {
                taskId = item.TaskId,
                artifactFingerprint = item.ArtifactFingerprint,
                status = item.Status.ToString(),
                durationMs = item.DurationMs,
            }).ToArray(),
            blockers = graph.Blockers,
            readyForCadExecution = ready,
        };
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));
        Console.WriteLine("mode=sync-" + command + " nodes=" + graph.Nodes.Count + " edges=" + graph.Edges.Count +
                          " tasks=" + graph.PreparationTasks.Count + " ready=" + ready);
        foreach (var blocking in graph.Blockers)
            Console.WriteLine("blocking=" + blocking);
        if (run is not null)
        {
            Console.WriteLine(
                "maxDegree=" + run.MaxDegreeOfParallelism +
                " effective=" + run.EffectiveParallelism +
                " totalMs=" + run.TotalDurationMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
        }

        Console.WriteLine("result=" + resultPath);
        return ready ? 0 : 1;
    }

    private static IReadOnlyList<SolidWorksAssemblyComponentSnapshot> SnapshotsFromPreview(
        BridgeSyncPreviewReport preview) =>
        preview.Inventory
            .Select(item => new SolidWorksAssemblyComponentSnapshot(
                item.OccurrenceName,
                item.NativePartFileName,
                MatrixFromValues(item.Transform),
                item.IsFixed))
            .ToArray();

    private static Matrix4x4D MatrixFromValues(IReadOnlyList<double> values) =>
        values.Count == 16
            ? new Matrix4x4D(
                values[0], values[1], values[2], values[3],
                values[4], values[5], values[6], values[7],
                values[8], values[9], values[10], values[11],
                values[12], values[13], values[14], values[15])
            : Matrix4x4D.Identity;

    private static IReadOnlyDictionary<string, string> ArtifactHashes(PackageReadResult package, string packagePath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (package.Manifest?.Files is null)
            return map;
        foreach (var file in package.Manifest.Files)
            map[Path.GetFullPath(Path.Combine(packagePath, file.Path))] = file.Sha256;
        return map;
    }

    /// <summary>
    /// Checkpoint inspection/validation/resume/abort. Inspect and validate never mutate CAD or state;
    /// resume runs only when validation allows it, through the existing apply service.
    /// </summary>
    private static int RunCheckpointOperation(SmokeOptions options, string resultPath)
    {
        var executionId = options.CheckpointExecutionId!;
        var recovery = new BridgeSyncCheckpointRecoveryService();
        var command = options.CheckpointCommand!;

        if (command == "abort")
        {
            var aborted = recovery.TryAbort(executionId, out var abortError);
            var abortReport = new
            {
                mode = "sync-abort",
                executionId,
                success = aborted,
                error = string.IsNullOrWhiteSpace(abortError) ? null : abortError,
            };
            File.WriteAllText(resultPath, JsonSerializer.Serialize(abortReport, JsonOptions()));
            Console.WriteLine("mode=sync-abort executionId=" + executionId + " success=" + aborted);
            if (!aborted)
                Console.Error.WriteLine(abortError);
            return aborted ? 0 : 1;
        }

        if (command == "list")
        {
            var chain = recovery.LoadChain(executionId, out var chainError);
            var listReport = new
            {
                mode = "sync-checkpoints",
                executionId,
                error = string.IsNullOrWhiteSpace(chainError) ? null : chainError,
                checkpoints = chain.Select(CheckpointReport).ToArray(),
            };
            File.WriteAllText(resultPath, JsonSerializer.Serialize(listReport, JsonOptions()));
            Console.WriteLine("mode=sync-checkpoints executionId=" + executionId);
            foreach (var checkpoint in chain)
                PrintCheckpoint(checkpoint);
            return string.IsNullOrWhiteSpace(chainError) ? 0 : 1;
        }

        var inspection = recovery.Inspect(executionId);
        BridgeSyncApplyResult? applyResult = null;
        if (command is "validate" or "resume")
        {
            var loader = new BridgeSyncApplyService();
            if (!loader.TryLoad(options.SyncResolutionPreviewPath!, out var preview, out var loadError)
                || preview is null)
            {
                var loadReport = new { mode = "sync-" + command, status = "Rejected", error = loadError };
                File.WriteAllText(resultPath, JsonSerializer.Serialize(loadReport, JsonOptions()));
                Console.Error.WriteLine(loadError);
                return 2;
            }

            var read = ExchangePackageReader.Read(preview.PackagePath);
            var importPlan = SolidWorksImportPlanBuilder.Build(
                read,
                preview.PackagePath,
                Path.Combine(options.OutputDirectory, "native"));
            var placementPlan = SolidWorksPlacementRequestBuilder.Build(
                read,
                importPlan,
                designators: null,
                maxComponents: int.MaxValue);

            IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actual = null;
            var warnings = new List<string>();
            string? baselineError;
            ISldWorks? solidWorks = null;
            if (SolidWorksConnection.TryConnect(out var connected, out var connectionMessage) && connected is not null)
            {
                solidWorks = connected;
                var inspectionRead = new SolidWorksAssemblyDiagnosticsReader(solidWorks).Read(
                    preview.AssemblyPath,
                    StateConfirmsEmptyInventory(preview.AssemblyPath));
                actual = inspectionRead.Success ? inspectionRead.Components : null;
                baselineError = inspectionRead.Error;
                warnings.AddRange(inspectionRead.Warnings);
            }
            else
            {
                baselineError = "SOLIDWORKS is unavailable: " + connectionMessage;
            }

            inspection = recovery.Validate(executionId, preview, actual, baselineError, read);
            if (command == "resume")
            {
                var applyService = new BridgeSyncApplyService();
                recovery.TryResume(
                    executionId,
                    preview,
                    read,
                    actual,
                    baselineError,
                    () => applyService.Apply(
                        preview,
                        preview.AssemblyPath,
                        read,
                        importPlan,
                        placementPlan,
                        actual,
                        baselineError,
                        warnings,
                        solidWorks,
                        board: null,
                        executor: null,
                        journalDirectory: null),
                    out applyResult,
                    out inspection);
            }
        }

        var report = new
        {
            mode = "sync-" + command,
            executionId,
            previewId = inspection.PreviewId,
            packageId = inspection.PackageId,
            lastCheckpointId = inspection.LastCompleted?.CheckpointId,
            currentCheckpointId = inspection.Current?.CheckpointId,
            lastCheckpointOrdinal = inspection.LastCompleted?.Ordinal,
            completedActions = inspection.LastCompleted?.CompletedStepIds,
            remainingActions = inspection.LastCompleted?.RemainingStepIds,
            assemblyInventoryFingerprint = inspection.LastCompleted?.AssemblyInventoryFingerprint,
            executionJournalFingerprint = inspection.LastCompleted?.ExecutionJournalFingerprint,
            completedBatches = inspection.CompletedBatches,
            remainingBatches = inspection.RemainingBatches,
            chainConsistent = inspection.ChainConsistent,
            resumeAllowed = inspection.ResumeAllowed,
            blockers = inspection.Blockers,
            warnings = inspection.Warnings,
            applyStatus = applyResult?.Status.ToString(),
            applyVerified = applyResult?.Verified,
        };
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, JsonOptions()));
        Console.WriteLine("mode=sync-" + command);
        Console.WriteLine("executionId=" + executionId);
        Console.WriteLine("resumeAllowed=" + inspection.ResumeAllowed);
        foreach (var checkpoint in inspection.LastCompleted is null
                     ? Array.Empty<BridgeSyncCheckpoint>()
                     : new[] { inspection.LastCompleted })
        {
            PrintCheckpoint(checkpoint);
        }

        foreach (var blocking in inspection.Blockers)
            Console.WriteLine("blocking=" + blocking);
        foreach (var warning in inspection.Warnings)
            Console.WriteLine("warning=" + warning);
        if (applyResult is not null)
            Console.WriteLine("applyStatus=" + applyResult.Status + " verified=" + applyResult.Verified);
        Console.WriteLine("result=" + resultPath);
        return applyResult is not null
            ? applyResult.Status is BridgeSyncApplyStatus.Verified or BridgeSyncApplyStatus.Applied ? 0 : 1
            : inspection.ResumeAllowed || command is "inspect" or "validate" ? 0 : 1;
    }

    private static object CheckpointReport(BridgeSyncCheckpoint checkpoint) =>
        new
        {
            checkpointId = checkpoint.CheckpointId,
            executionId = checkpoint.ExecutionId,
            previewId = checkpoint.PreviewId,
            packageId = checkpoint.PackageId,
            ordinal = checkpoint.Ordinal,
            createdAtUtc = checkpoint.CreatedAtUtc,
            status = checkpoint.Status.ToString(),
            completedStepIds = checkpoint.CompletedStepIds,
            remainingStepIds = checkpoint.RemainingStepIds,
            assemblyInventoryFingerprint = checkpoint.AssemblyInventoryFingerprint,
            executionJournalFingerprint = checkpoint.ExecutionJournalFingerprint,
            previousCheckpointId = checkpoint.PreviousCheckpointId,
            reason = checkpoint.Reason,
        };

    private static void PrintCheckpoint(BridgeSyncCheckpoint checkpoint) =>
        Console.WriteLine(
            "checkpointId=" + checkpoint.CheckpointId +
            " ordinal=" + checkpoint.Ordinal +
            " status=" + checkpoint.Status +
            " completed=" + checkpoint.CompletedStepIds.Count +
            " remaining=" + checkpoint.RemainingStepIds.Count);

    private static object JournalReport(BridgeSyncExecutionJournalEntry entry)
    {
        var lastCompleted = entry.Steps
            .Where(item => item.Result == BridgeSyncStepStatus.Completed)
            .OrderBy(item => item.Ordinal)
            .LastOrDefault();
        var firstUnresolved = entry.Steps
            .Where(item => item.Result is BridgeSyncStepStatus.Started or BridgeSyncStepStatus.Uncertain)
            .OrderBy(item => item.Ordinal)
            .FirstOrDefault();
        return new
        {
            executionId = entry.ExecutionId,
            previewId = entry.PreviewId,
            packageId = entry.PackageId,
            schemaVersion = entry.SchemaVersion,
            createdAtUtc = entry.CreatedAtUtc,
            status = entry.Status.ToString(),
            completedAtUtc = entry.CompletedAtUtc,
            finalStatus = entry.FinalStatus,
            reason = entry.Reason,
            lastCompletedStep = DescribeJournalStep(lastCompleted),
            firstUncertainStep = DescribeJournalStep(firstUnresolved),
            steps = entry.Steps.Select(step => new
            {
                stepId = step.StepId,
                ordinal = step.Ordinal,
                action = step.Action.ToString(),
                componentId = step.ComponentId,
                bodyOrdinal = step.BodyOrdinal,
                occurrenceName = step.OccurrenceName,
                expectedBefore = step.ExpectedBefore,
                expectedAfter = step.ExpectedAfter,
                startedAtUtc = step.StartedAtUtc,
                completedAtUtc = step.CompletedAtUtc,
                result = step.Result.ToString(),
                error = step.Error,
                diagnostics = step.Diagnostics,
            }).ToArray(),
        };
    }

    private static string? DescribeJournalStep(BridgeSyncExecutionStep? step) =>
        step is null
            ? null
            : step.Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + step.Action;

    private static void PrintJournal(BridgeSyncExecutionJournalEntry entry)
    {
        Console.WriteLine("mode=sync-journal");
        Console.WriteLine("executionId=" + entry.ExecutionId);
        Console.WriteLine("previewId=" + entry.PreviewId);
        Console.WriteLine("packageId=" + (entry.PackageId ?? "none"));
        Console.WriteLine("status=" + entry.Status);
        foreach (var step in entry.Steps)
        {
            Console.WriteLine(
                "step ordinal=" + step.Ordinal +
                " action=" + step.Action +
                " result=" + step.Result +
                " component=" + (step.ComponentId ?? "none") +
                " body=" + (step.BodyOrdinal?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none") +
                (step.Error is null ? "" : " error=" + step.Error));
        }

        Console.WriteLine("reason=" + (entry.Reason ?? "none"));
    }

    private static object InventoryReport(BridgeSyncInventory inventory) =>
        new
        {
            entities = inventory.Entities.Select(entity => new
            {
                componentId = entity.ComponentId,
                bodyOrdinal = entity.BodyOrdinal,
                designator = entity.Designator,
                occurrenceName = entity.OccurrenceName,
                nativePartFileName = entity.NativePartFileName,
                status = entity.Status.ToString(),
            }).ToArray(),
            board = inventory.Board is null
                ? null
                : new
                {
                    occurrenceName = inventory.Board.OccurrenceName,
                    nativePartFileName = inventory.Board.NativePartFileName,
                },
        };

    private static object PlacementRequestReport(SolidWorksPlacementRequest request) =>
        new
        {
            componentId = request.ComponentId,
            designator = request.Designator,
            bodyOrdinal = request.BodyOrdinal,
            assetPath = request.AssetPath,
            nativePartPath = request.NativePartPath,
            transform = MatrixArray(request.Transform),
            modelState = new
            {
                rx = request.ModelState.Rx,
                ry = request.ModelState.Ry,
                rz = request.ModelState.Rz,
                dzMm = request.ModelState.DzMm,
            },
            modelStateSource = request.ModelStateSource,
            bodyProjection = request.BodyProjection.ToString(),
            componentSide = request.ComponentSide.ToString(),
            standoffHeightMm = request.StandoffHeightMm,
            overallHeightMm = request.OverallHeightMm,
            modelRotationDegRaw = request.ModelRotationDegRaw,
            modelOriginBoardMm = new { x = request.ModelOriginBoardMm.X, y = request.ModelOriginBoardMm.Y },
            localModelOriginOffsetMm = new
            {
                x = request.LocalModelOriginOffsetMm.X,
                y = request.LocalModelOriginOffsetMm.Y,
            },
            boardOriginMm = new { x = request.BoardOriginMm.X, y = request.BoardOriginMm.Y },
        };

    private static object PlacedAssemblyReport(SolidWorksPlacedAssemblyResult result) =>
        new
        {
            assemblyPath = result.AssemblyPath,
            requestedOccurrences = result.RequestedOccurrences,
            addedOccurrences = result.AddedOccurrences,
            reopenedOccurrences = result.ReopenedOccurrences,
            saved = result.Saved,
            reopened = result.Reopened,
            transformsVerified = result.TransformsVerified,
            occurrences = result.Occurrences.Select(item => new
            {
                componentId = item.ComponentId,
                designator = item.Designator,
                bodyOrdinal = item.BodyOrdinal,
                nativePartPath = item.NativePartPath,
                occurrenceName = item.OccurrenceName,
                requestedTransform = MatrixArray(item.RequestedTransform),
                readbackTransform = MatrixArray(item.ReadbackTransform),
                translationResidualMm = item.TranslationResidualMm,
                rotationBasisResidual = item.RotationBasisResidual,
                determinant = item.Determinant,
                verified = item.Verified,
            }).ToArray(),
            diagnostics = result.Diagnostics,
            lifecycle = result.Lifecycle,
            board = result.BoardOccurrence is null
                ? null
                : new
                {
                    nativePartPath = result.BoardOccurrence.NativePartPath,
                    occurrenceName = result.BoardOccurrence.OccurrenceName,
                    requestedTransform = MatrixArray(result.BoardOccurrence.RequestedTransform),
                    readbackTransform = MatrixArray(result.BoardOccurrence.ReadbackTransform),
                    translationResidualMm = result.BoardOccurrence.TranslationResidualMm,
                    rotationBasisResidual = result.BoardOccurrence.RotationBasisResidual,
                    determinant = result.BoardOccurrence.Determinant,
                    fixedFlag = result.BoardOccurrence.Fixed,
                    verified = result.BoardOccurrence.Verified,
                },
        };

    private static object RepeatSyncReport(SolidWorksAssemblySyncResult result) =>
        new
        {
            assemblyPath = result.AssemblyPath,
            status = result.Status,
            success = result.Success,
            updated = result.Updated,
            added = result.Added,
            markedStale = result.MarkedStale,
            skipped = result.Skipped,
            conflicts = result.Conflicts,
            warnings = result.Warnings,
            diagnostics = result.Diagnostics,
            lifecycle = result.Lifecycle,
            changeSummary = result.ChangeSummary is null
                ? null
                : new
                {
                    newChanges = result.ChangeSummary.NewChanges,
                    appliedChanges = result.ChangeSummary.AppliedChanges,
                    confirmedChanges = result.ChangeSummary.ConfirmedChanges,
                    conflicts = result.ChangeSummary.Conflicts,
                    unresolved = result.ChangeSummary.Unresolved,
                    incompleteOperations = result.ChangeSummary.IncompleteOperations,
                },
        };

    private static double[] MatrixArray(Matrix4x4D matrix) =>
        new[]
        {
            matrix[0, 0], matrix[0, 1], matrix[0, 2], matrix[0, 3],
            matrix[1, 0], matrix[1, 1], matrix[1, 2], matrix[1, 3],
            matrix[2, 0], matrix[2, 1], matrix[2, 2], matrix[2, 3],
            matrix[3, 0], matrix[3, 1], matrix[3, 2], matrix[3, 3],
        };

    private static object SnapshotReport(SolidWorksDocumentSnapshot snapshot) =>
        new
        {
            status = snapshot.Status.ToString(),
            count = snapshot.Count,
            documents = snapshot.Identities,
            message = snapshot.Message,
        };

    private static SolidWorksDocumentSnapshot ReadOpenDocuments(ISldWorks solidWorks)
    {
        object? raw;
        try
        {
            raw = solidWorks.GetDocuments();
        }
        catch (Exception ex)
        {
            return SolidWorksDocumentSnapshot.Unavailable(Describe("GetDocuments", ex));
        }

        ModelDoc2[] documents;
        var unexpectedEntry = false;
        switch (raw)
        {
            case null:
                documents = Array.Empty<ModelDoc2>();
                break;
            case object[] array:
                documents = array.OfType<ModelDoc2>().ToArray();
                unexpectedEntry = documents.Length != array.Length;
                break;
            case ModelDoc2 single:
                documents = new[] { single };
                break;
            default:
                return SolidWorksDocumentSnapshot.Incomplete(
                    Array.Empty<string>(),
                    "GetDocuments returned an unsupported value.");
        }

        var identities = new List<string>();
        var incomplete = unexpectedEntry;
        string? message = unexpectedEntry
            ? "GetDocuments returned at least one unsupported entry."
            : null;
        foreach (var document in documents)
        {
            try
            {
                var path = document.GetPathName();
                var title = document.GetTitle();
                var identity = string.IsNullOrWhiteSpace(path)
                    ? (string.IsNullOrWhiteSpace(title) ? null : "title:" + title)
                    : SolidWorksPath.Normalize(path) ?? path;
                if (identity is null)
                {
                    incomplete = true;
                    message = "At least one open document has no usable identity.";
                    continue;
                }

                identities.Add(identity);
            }
            catch (Exception ex)
            {
                if (SolidWorksComFailure.IsUnavailable(ex))
                {
                    return SolidWorksDocumentSnapshot.Unavailable(Describe("GetDocuments identity", ex));
                }

                incomplete = true;
                message = Describe("GetDocuments identity", ex);
            }
        }

        identities.Sort(StringComparer.OrdinalIgnoreCase);
        return incomplete
            ? SolidWorksDocumentSnapshot.Incomplete(identities, message ?? "At least one open document could not be identified.")
            : SolidWorksDocumentSnapshot.Available(identities);
    }

    private static string Describe(string operation, Exception ex) =>
        operation + " failed " + ex.GetType().Name + " 0x" +
        ex.HResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + " " + ex.Message;

    private static IReadOnlyList<string> SelectSampleAssets(SolidWorksImportPlan plan)
    {
        var selected = new List<string>();
        var references = plan.BodyReferences;

        AddFirst(references, body =>
            body.Representation == ComponentModelRepresentation.Generic
            && body.SourceOrigin == ComponentModelSourceOrigin.Embedded);
        AddFirst(references, body =>
            body.Representation == ComponentModelRepresentation.Native
            && body.SourceOrigin == ComponentModelSourceOrigin.Native);

        var multiBody = references
            .GroupBy(body => body.ComponentId, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (multiBody is not null)
        {
            foreach (var body in multiBody)
                Add(body.AssetPath);
        }

        foreach (var body in references)
            Add(body.AssetPath);

        return selected.Take(3).ToArray();

        void AddFirst(IReadOnlyList<SolidWorksBodyReference> source, Func<SolidWorksBodyReference, bool> predicate)
        {
            var match = source.FirstOrDefault(predicate);
            if (match is not null)
                Add(match.AssetPath);
        }

        void Add(string assetPath)
        {
            if (!string.IsNullOrWhiteSpace(assetPath) && !selected.Contains(assetPath, StringComparer.Ordinal))
                selected.Add(assetPath);
        }
    }

    private static JsonSerializerOptions JsonOptions() => new() { WriteIndented = true };

    private static string? FormatTransform(IReadOnlyList<double>? values) =>
        values is null
            ? null
            : string.Join(",", values.Select(value =>
                value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));

    private static string FormatMatrix(Matrix4x4D matrix)
    {
        var values = new double[16];
        var index = 0;
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
                values[index++] = matrix[row, column];
        }

        return string.Join(",", values.Select(value =>
            value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
    }

    private sealed record SmokeOptions(
        string PackageDirectory,
        string OutputDirectory,
        string? AssemblyTemplate,
        bool Sample,
        bool Assembly,
        bool PlacedAssembly,
        string? OnlyAsset,
        IReadOnlyList<string>? Designators,
        int MaxComponents,
        string? Error)
    {
        public string? RepeatSyncAssembly { get; init; }

        public string? HistoryAssembly { get; init; }

        public string? CompareAssembly { get; init; }

        public string? CompareFrom { get; init; }

        public string? CompareTo { get; init; }

        public string? RejectAssembly { get; init; }

        public string? RejectReason { get; init; }

        public string? RetryUnfinished { get; init; }

        public string? RollbackAssembly { get; init; }

        public string? RollbackTo { get; init; }

        public string? DiagnoseAssembly { get; init; }

        public string? BootstrapAssembly { get; init; }

        public string? InitialImportAssembly { get; init; }

        public string? SyncPreviewAssembly { get; init; }

        public string? SyncApplyAssembly { get; init; }

        public string? SyncApplyPreviewPath { get; init; }

        public string? SyncReconcileAssembly { get; init; }

        public string? SyncConfirmAppliedAssembly { get; init; }

        public string? SyncConfirmNotAppliedAssembly { get; init; }

        public string? SyncResolutionPreviewPath { get; init; }

        public string? JournalExecutionId { get; init; }

        public string? JournalListAssembly { get; init; }

        public string? CheckpointCommand { get; init; }

        public string? CheckpointExecutionId { get; init; }

        public string? PreparationCommand { get; init; }

        public string? PreparationArgument { get; init; }

        public bool UiStatus { get; init; }

        public string? UiAssembly { get; init; }

        public IReadOnlyList<string>? ExcludeDesignators { get; init; }

        public SolidWorksInsertionStrategy InsertionStrategy { get; init; } =
            SolidWorksInsertionStrategy.Batched;

        public SolidWorksOccurrenceNaming OccurrenceNaming { get; init; } =
            SolidWorksOccurrenceNaming.IdentityOnly;

        public SolidWorksPartLoadMode PartLoadMode { get; init; } =
            SolidWorksPartLoadMode.Implicit;

        public SolidWorksAssemblyOpenMode AssemblyOpenMode { get; init; } =
            SolidWorksAssemblyOpenMode.Default;

        public static SmokeOptions Parse(string[] args)
        {
            string? package = null;
            string? output = null;
            string? template = null;
            string? onlyAsset = null;
            string? repeatSyncAssembly = null;
            string? historyAssembly = null;
            string? compareAssembly = null;
            string? compareFrom = null;
            string? compareTo = null;
            string? rejectAssembly = null;
            string? rejectReason = null;
            string? retryUnfinished = null;
            string? rollbackAssembly = null;
            string? rollbackTo = null;
            string? diagnoseAssembly = null;
            string? bootstrapAssembly = null;
            var bootstrapRequested = false;
            string? initialImportAssembly = null;
            string? syncPreviewAssembly = null;
            string? syncApplyAssembly = null;
            string? syncApplyPreview = null;
            string? insertionStrategyValue = null;
            string? occurrenceNamingValue = null;
            string? partLoadModeValue = null;
            string? assemblyOpenModeValue = null;
            string? syncReconcileAssembly = null;
            string? syncConfirmAppliedAssembly = null;
            string? syncConfirmNotAppliedAssembly = null;
            string? journalExecutionId = null;
            string? journalListAssembly = null;
            string? checkpointCommand = null;
            string? checkpointExecutionId = null;
            string? preparationCommand = null;
            string? preparationArgument = null;
            var diagnoseRequested = false;
            var uiStatus = false;
            string? uiAssembly = null;
            string? excludeDesignatorsValue = null;
            var syncPreviewRequested = false;
            var syncApplyRequested = false;
            var repeatSyncRequested = false;
            string? designatorsValue = null;
            var sample = false;
            var assembly = false;
            var placedAssembly = false;
            var maxComponents = 20;
            var maxComponentsSpecified = false;
            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--package":
                        package = Next(args, ref i);
                        break;
                    case "--output":
                        output = Next(args, ref i);
                        break;
                    case "--template":
                        template = Next(args, ref i);
                        break;
                    case "--asset":
                    case "--only-asset":
                        onlyAsset = Next(args, ref i);
                        break;
                    case "--sample":
                        sample = true;
                        break;
                    case "--assembly":
                        assembly = true;
                        break;
                    case "--placed-assembly":
                        placedAssembly = true;
                        break;
                    case "--repeat-sync":
                        repeatSyncRequested = true;
                        repeatSyncAssembly = Next(args, ref i);
                        break;
                    case "--history":
                        historyAssembly = Next(args, ref i);
                        break;
                    case "--compare":
                        compareAssembly = Next(args, ref i);
                        break;
                    case "--from":
                        compareFrom = Next(args, ref i);
                        break;
                    case "--to":
                        compareTo = Next(args, ref i);
                        break;
                    case "--reject-unfinished":
                        rejectAssembly = Next(args, ref i);
                        break;
                    case "--reason":
                        rejectReason = Next(args, ref i);
                        break;
                    case "--retry-unfinished":
                        retryUnfinished = Next(args, ref i);
                        break;
                    case "--rollback":
                        rollbackAssembly = Next(args, ref i);
                        break;
                    case "--ui-status":
                        uiStatus = true;
                        break;
                    case "--ui-assembly":
                        uiAssembly = Next(args, ref i);
                        break;
                    case "--exclude":
                        excludeDesignatorsValue = Next(args, ref i);
                        break;
                    case "--diagnose":
                        diagnoseRequested = true;
                        diagnoseAssembly = Next(args, ref i);
                        break;
                    case "--bootstrap":
                        bootstrapRequested = true;
                        bootstrapAssembly = Next(args, ref i);
                        break;
                    case "--initial-import":
                        initialImportAssembly = Next(args, ref i);
                        break;
                    case "--sync-preview":
                        syncPreviewRequested = true;
                        syncPreviewAssembly = Next(args, ref i);
                        break;
                    case "--sync-apply":
                        syncApplyRequested = true;
                        syncApplyAssembly = Next(args, ref i);
                        break;
                    case "--preview":
                        syncApplyPreview = Next(args, ref i);
                        break;
                    case "--insertion-strategy":
                        insertionStrategyValue = Next(args, ref i);
                        break;
                    case "--occurrence-names":
                        occurrenceNamingValue = Next(args, ref i);
                        break;
                    case "--part-load":
                        partLoadModeValue = Next(args, ref i);
                        break;
                    case "--assembly-open":
                        assemblyOpenModeValue = Next(args, ref i);
                        break;
                    case "--sync-reconcile":
                        syncReconcileAssembly = Next(args, ref i);
                        break;
                    case "--sync-confirm-applied":
                        syncConfirmAppliedAssembly = Next(args, ref i);
                        break;
                    case "--sync-confirm-not-applied":
                        syncConfirmNotAppliedAssembly = Next(args, ref i);
                        break;
                    case "--sync-journal":
                        journalExecutionId = Next(args, ref i);
                        break;
                    case "--sync-journal-list":
                        journalListAssembly = Next(args, ref i);
                        break;
                    case "--sync-checkpoints":
                        checkpointCommand = "list";
                        checkpointExecutionId = Next(args, ref i);
                        break;
                    case "--sync-checkpoint-inspect":
                        checkpointCommand = "inspect";
                        checkpointExecutionId = Next(args, ref i);
                        break;
                    case "--sync-checkpoint-validate":
                        checkpointCommand = "validate";
                        checkpointExecutionId = Next(args, ref i);
                        break;
                    case "--sync-resume":
                        checkpointCommand = "resume";
                        checkpointExecutionId = Next(args, ref i);
                        break;
                    case "--sync-abort":
                        checkpointCommand = "abort";
                        checkpointExecutionId = Next(args, ref i);
                        break;
                    case "--sync-dependencies":
                        preparationCommand = "dependencies";
                        preparationArgument = Next(args, ref i);
                        break;
                    case "--sync-prepare":
                        preparationCommand = "prepare";
                        preparationArgument = Next(args, ref i);
                        break;
                    case "--sync-preparation-status":
                        preparationCommand = "status";
                        preparationArgument = Next(args, ref i);
                        break;
                    case "--sync-preparation-list":
                        preparationCommand = "list";
                        preparationArgument = Next(args, ref i);
                        break;
                    case "--sync-preparation-validate":
                        preparationCommand = "validate";
                        preparationArgument = Next(args, ref i);
                        break;
                    case "--designators":
                        designatorsValue = Next(args, ref i);
                        break;
                    case "--max-components":
                        maxComponentsSpecified = true;
                        if (!int.TryParse(
                                Next(args, ref i),
                                System.Globalization.NumberStyles.None,
                                System.Globalization.CultureInfo.InvariantCulture,
                                out maxComponents)
                            || maxComponents <= 0)
                        {
                            return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                                "--max-components must be a positive integer.");
                        }

                        break;
                    default:
                        return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                            "Unknown argument: " + args[i]);
                }
            }

            var historyOnly = historyAssembly is not null || compareAssembly is not null || rejectAssembly is not null;
            var cadRecoveryRequested = retryUnfinished is not null || rollbackAssembly is not null;
            var diagnoseOnly = diagnoseRequested;
            var bootstrapOnly = bootstrapRequested || bootstrapAssembly is not null;
            if (initialImportAssembly is not null)
            {
                if (!File.Exists(initialImportAssembly))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Initial-import assembly path does not exist.");
                }
                if (File.Exists(BridgeAssemblyState.SidePathFor(initialImportAssembly)))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Initial-import target already has a Bridge sidecar; use repeat sync.");
                }
            }
            if (bootstrapRequested && bootstrapAssembly is null)
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "--bootstrap requires a new assembly path.");
            if (bootstrapOnly)
            {
                if (File.Exists(bootstrapAssembly) || File.Exists(BridgeAssemblyState.SidePathFor(bootstrapAssembly!)))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Bootstrap target or its Bridge state already exists.");
                }

                if (string.IsNullOrWhiteSpace(template) || !File.Exists(template))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "--bootstrap requires --template <asmdot>.");
                }

                if (uiStatus
                    || uiAssembly is not null
                    || diagnoseOnly
                    || historyOnly
                    || repeatSyncRequested
                    || cadRecoveryRequested
                    || syncPreviewRequested
                    || syncApplyRequested
                    || syncReconcileAssembly is not null
                    || syncConfirmAppliedAssembly is not null
                    || syncConfirmNotAppliedAssembly is not null
                    || journalExecutionId is not null
                    || journalListAssembly is not null
                    || checkpointCommand is not null
                    || preparationCommand is not null
                    || sample
                    || assembly
                    || placedAssembly
                    || package is not null
                    || onlyAsset is not null
                    || designatorsValue is not null
                    || maxComponentsSpecified
                    || excludeDesignatorsValue is not null)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Bootstrap cannot be combined with other operations.");
                }
            }

            if (uiStatus)
            {
                if (uiAssembly is not null && !File.Exists(uiAssembly))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "UI status assembly does not exist.");
                }

                if (package is not null
                    || template is not null
                    || onlyAsset is not null
                    || repeatSyncAssembly is not null
                    || historyAssembly is not null
                    || compareAssembly is not null
                    || rejectAssembly is not null
                    || retryUnfinished is not null
                    || rollbackAssembly is not null
                    || diagnoseRequested
                    || syncPreviewRequested
                    || syncApplyRequested
                    || syncReconcileAssembly is not null
                    || syncConfirmAppliedAssembly is not null
                    || syncConfirmNotAppliedAssembly is not null
                    || journalExecutionId is not null
                    || journalListAssembly is not null
                    || checkpointCommand is not null
                    || preparationCommand is not null
                    || sample
                    || assembly
                    || placedAssembly
                    || designatorsValue is not null
                    || maxComponentsSpecified)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "UI status is read-only and cannot be combined with other operations.");
                }
            }
            else if (uiAssembly is not null)
            {
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "--ui-assembly requires --ui-status.");
            }

            if (diagnoseRequested && diagnoseAssembly is null)
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "--diagnose requires an assembly path.");
            if (diagnoseAssembly is not null && !File.Exists(diagnoseAssembly))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Diagnose assembly does not exist.");
            if (diagnoseOnly
                && (historyOnly
                    || repeatSyncRequested
                    || cadRecoveryRequested
                    || placedAssembly
                    || assembly
                    || sample
                    || package is not null
                    || template is not null
                    || onlyAsset is not null
                    || designatorsValue is not null
                    || maxComponentsSpecified))
            {
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Diagnose is read-only and cannot be combined with other operations.");
            }

            var previewOnly = syncPreviewRequested || syncPreviewAssembly is not null;
            if (syncPreviewRequested && syncPreviewAssembly is null)
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "--sync-preview requires an assembly path.");
            if (previewOnly
                && (diagnoseOnly
                    || historyOnly
                    || repeatSyncRequested
                    || cadRecoveryRequested
                    || placedAssembly
                    || assembly
                    || sample
                    || template is not null
                    || onlyAsset is not null
                    || designatorsValue is not null
                    || maxComponentsSpecified
                    || syncApplyRequested
                    || syncApplyPreview is not null))
            {
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Sync preview is read-only and cannot be combined with other operations.");
            }
            if (previewOnly && !File.Exists(syncPreviewAssembly))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Sync preview assembly does not exist.");
            if (previewOnly && string.IsNullOrWhiteSpace(package))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "--sync-preview requires --package <package-path>.");
            if (previewOnly && !Directory.Exists(package))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Package directory does not exist.");

            var applyOnly = syncApplyRequested || syncApplyAssembly is not null;
            if (excludeDesignatorsValue is not null && !previewOnly && !applyOnly)
            {
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "--exclude is supported only with --sync-preview or --sync-apply.");
            }

            var insertionStrategy = SolidWorksInsertionStrategy.Batched;
            if (insertionStrategyValue is not null)
            {
                if (!applyOnly)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "--insertion-strategy is supported only with --sync-apply.");
                }

                if (string.Equals(insertionStrategyValue, "batched", StringComparison.OrdinalIgnoreCase))
                    insertionStrategy = SolidWorksInsertionStrategy.Batched;
                else if (!string.Equals(insertionStrategyValue, "sequential", StringComparison.OrdinalIgnoreCase))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "--insertion-strategy must be 'sequential' or 'batched'.");
                }
            }

            var occurrenceNaming = SolidWorksOccurrenceNaming.IdentityOnly;
            if (occurrenceNamingValue is not null)
            {
                if (!applyOnly)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "--occurrence-names is supported only with --sync-apply.");
                }

                if (string.Equals(occurrenceNamingValue, "none", StringComparison.OrdinalIgnoreCase))
                    occurrenceNaming = SolidWorksOccurrenceNaming.IdentityOnly;
                else if (!string.Equals(occurrenceNamingValue, "rename", StringComparison.OrdinalIgnoreCase))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "--occurrence-names must be 'rename' or 'none'.");
                }
            }

            var partLoadMode = SolidWorksPartLoadMode.Implicit;
            if (partLoadModeValue is not null)
            {
                if (!applyOnly)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "--part-load is supported only with --sync-apply.");
                }

                if (string.Equals(partLoadModeValue, "implicit", StringComparison.OrdinalIgnoreCase))
                    partLoadMode = SolidWorksPartLoadMode.Implicit;
                else if (!string.Equals(partLoadModeValue, "preload", StringComparison.OrdinalIgnoreCase))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "--part-load must be 'preload' or 'implicit'.");
                }
            }

            var assemblyOpenMode = SolidWorksAssemblyOpenMode.Default;
            if (assemblyOpenModeValue is not null)
            {
                if (!applyOnly)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "--assembly-open is supported only with --sync-apply.");
                }

                if (string.Equals(assemblyOpenModeValue, "lightweight", StringComparison.OrdinalIgnoreCase))
                    assemblyOpenMode = SolidWorksAssemblyOpenMode.Lightweight;
                else if (!string.Equals(assemblyOpenModeValue, "default", StringComparison.OrdinalIgnoreCase))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "--assembly-open must be 'default' or 'lightweight'.");
                }
            }
            var resolutionRequested = syncReconcileAssembly is not null
                || syncConfirmAppliedAssembly is not null
                || syncConfirmNotAppliedAssembly is not null;
            if (resolutionRequested)
            {
                var modes = (syncReconcileAssembly is not null ? 1 : 0)
                    + (syncConfirmAppliedAssembly is not null ? 1 : 0)
                    + (syncConfirmNotAppliedAssembly is not null ? 1 : 0);
                if (modes > 1)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Only one of --sync-reconcile, --sync-confirm-applied or --sync-confirm-not-applied may be used.");
                }

                var resolutionAssembly = syncReconcileAssembly
                    ?? syncConfirmAppliedAssembly
                    ?? syncConfirmNotAppliedAssembly;
                if (!File.Exists(resolutionAssembly))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Reconciliation assembly does not exist.");
                }

                if (string.IsNullOrWhiteSpace(syncApplyPreview))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Reconciliation requires --preview <preview-json>.");
                }

                if (!File.Exists(syncApplyPreview))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Preview file does not exist.");
                }

                if (diagnoseOnly
                    || previewOnly
                    || applyOnly
                    || historyOnly
                    || repeatSyncRequested
                    || cadRecoveryRequested
                    || placedAssembly
                    || assembly
                    || sample
                    || package is not null
                    || template is not null
                    || onlyAsset is not null
                    || designatorsValue is not null
                    || maxComponentsSpecified)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Reconciliation cannot be combined with other operations; the package path comes from the preview.");
                }
            }

            var journalOnly = journalExecutionId is not null || journalListAssembly is not null;
            if (journalOnly)
            {
                if (journalExecutionId is not null && journalListAssembly is not null)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Only one of --sync-journal or --sync-journal-list may be used.");
                }

                if (journalExecutionId is not null
                    && !Guid.TryParseExact(journalExecutionId, "D", out _))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "--sync-journal requires a GUID execution id.");
                }

                if (journalListAssembly is not null && !File.Exists(journalListAssembly))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Journal list assembly does not exist.");
                }

                if (diagnoseOnly
                    || previewOnly
                    || applyOnly
                    || resolutionRequested
                    || historyOnly
                    || repeatSyncRequested
                    || cadRecoveryRequested
                    || placedAssembly
                    || assembly
                    || sample
                    || package is not null
                    || template is not null
                    || onlyAsset is not null
                    || designatorsValue is not null
                    || maxComponentsSpecified)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Journal commands cannot be combined with other operations.");
                }
            }

            var checkpointRequested = checkpointCommand is not null;
            if (checkpointRequested)
            {
                if (!Guid.TryParseExact(checkpointExecutionId, "D", out _))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Checkpoint commands require a GUID execution id.");
                }

                if (checkpointCommand is "validate" or "resume")
                {
                    if (string.IsNullOrWhiteSpace(syncApplyPreview))
                    {
                        return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                            "--sync-checkpoint-validate and --sync-resume require --preview <preview-json>.");
                    }

                    if (!File.Exists(syncApplyPreview))
                    {
                        return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                            "Preview file does not exist.");
                    }
                }

                if (diagnoseOnly
                    || previewOnly
                    || applyOnly
                    || resolutionRequested
                    || journalOnly
                    || historyOnly
                    || repeatSyncRequested
                    || cadRecoveryRequested
                    || placedAssembly
                    || assembly
                    || sample
                    || package is not null
                    || template is not null
                    || onlyAsset is not null
                    || designatorsValue is not null
                    || maxComponentsSpecified)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Checkpoint commands cannot be combined with other operations.");
                }
            }

            var preparationRequested = preparationCommand is not null;
            if (preparationRequested)
            {
                if (string.IsNullOrWhiteSpace(preparationArgument))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Preparation commands require an argument.");
                }

                if (preparationCommand is "dependencies" or "prepare"
                    && !File.Exists(preparationArgument))
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "The preview file does not exist.");
                }

                if (diagnoseOnly
                    || previewOnly
                    || applyOnly
                    || resolutionRequested
                    || journalOnly
                    || checkpointRequested
                    || historyOnly
                    || repeatSyncRequested
                    || cadRecoveryRequested
                    || placedAssembly
                    || assembly
                    || sample
                    || package is not null
                    || template is not null
                    || onlyAsset is not null
                    || maxComponentsSpecified)
                {
                    return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                        "Preparation commands cannot be combined with other operations.");
                }
            }
            if (applyOnly && syncApplyAssembly is null)
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "--sync-apply requires an assembly path.");
            if (applyOnly && string.IsNullOrWhiteSpace(syncApplyPreview))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "--sync-apply requires --preview <preview-json>.");
            if (applyOnly
                && (diagnoseOnly
                    || previewOnly
                    || historyOnly
                    || repeatSyncRequested
                    || cadRecoveryRequested
                    || placedAssembly
                    || assembly
                    || sample
                    || package is not null
                    || template is not null
                    || onlyAsset is not null
                    || designatorsValue is not null
                    || maxComponentsSpecified))
            {
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Sync apply cannot be combined with other operations; the package path comes from the preview.");
            }
            if (applyOnly && !File.Exists(syncApplyAssembly))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Sync apply assembly does not exist.");
            if (applyOnly && !File.Exists(syncApplyPreview))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Preview file does not exist.");
            if (historyAssembly is not null && !File.Exists(historyAssembly))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "History assembly does not exist.");
            if (compareAssembly is not null && !File.Exists(compareAssembly))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Comparison assembly does not exist.");
            if (rejectAssembly is not null && !File.Exists(rejectAssembly))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Reject assembly does not exist.");
            if (historyOnly && (repeatSyncRequested || cadRecoveryRequested || placedAssembly || assembly || sample))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "History operations cannot be combined with CAD mutation options.");
            if (retryUnfinished is not null && !File.Exists(retryUnfinished))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Retry assembly does not exist.");
            if (rollbackAssembly is not null && !File.Exists(rollbackAssembly))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Rollback assembly does not exist.");
            if (cadRecoveryRequested && (designatorsValue is not null || maxComponentsSpecified))
                return new SmokeOptions("", "", null, false, false, false, null, null, 0,
                    "Recovery requires the full inventory; --designators and --max-components are not supported.");

            if (preparationRequested)
            {
                output ??= Path.Combine(
                    Path.GetTempPath(),
                    "EcadMcadBridge",
                    "BRIDGE-000078",
                    "preparation-" + Guid.NewGuid().ToString("N"));
                return new SmokeOptions("", output, null, false, false, false, null, null, 0, null)
                {
                    PreparationCommand = preparationCommand,
                    PreparationArgument = preparationArgument,
                    Designators = ParseDesignators(designatorsValue),
                };
            }

            if (checkpointRequested)
            {
                output ??= Path.Combine(
                    Path.GetTempPath(),
                    "EcadMcadBridge",
                    "BRIDGE-000076",
                    "checkpoint-" + Guid.NewGuid().ToString("N"));
                return new SmokeOptions("", output, null, false, false, false, null, null, 0, null)
                {
                    CheckpointCommand = checkpointCommand,
                    CheckpointExecutionId = checkpointExecutionId,
                    SyncResolutionPreviewPath = syncApplyPreview,
                };
            }

            if (journalOnly)
            {
                output ??= Path.Combine(
                    Path.GetTempPath(),
                    "EcadMcadBridge",
                    "BRIDGE-000075",
                    "journal-" + Guid.NewGuid().ToString("N"));
                return new SmokeOptions("", output, null, false, false, false, null, null, 0, null)
                {
                    JournalExecutionId = journalExecutionId,
                    JournalListAssembly = journalListAssembly,
                };
            }

            if (uiStatus)
            {
                output ??= Path.Combine(
                    Path.GetTempPath(),
                    "EcadMcadBridge",
                    "BRIDGE-000088",
                    "ui-status-" + Guid.NewGuid().ToString("N"));
                return new SmokeOptions("", output, null, false, false, false, null, null, 0, null)
                {
                    UiStatus = true,
                    UiAssembly = uiAssembly,
                };
            }

            if (diagnoseOnly)
            {
                output ??= Path.Combine(
                    Path.GetTempPath(),
                    "EcadMcadBridge",
                    "BRIDGE-000071",
                    "diagnose-" + Guid.NewGuid().ToString("N"));
                return new SmokeOptions("", output, null, false, false, false, null, null, 0, null)
                {
                    DiagnoseAssembly = diagnoseAssembly,
                };
            }

            if (previewOnly)
            {
                output ??= Path.Combine(
                    Path.GetTempPath(),
                    "EcadMcadBridge",
                    "BRIDGE-000072",
                    "sync-preview-" + Guid.NewGuid().ToString("N"));
                return new SmokeOptions(package!, output, null, false, false, false, null, null, 0, null)
                {
                    SyncPreviewAssembly = syncPreviewAssembly,
                    ExcludeDesignators = ParseDesignators(excludeDesignatorsValue),
                };
            }

            if (applyOnly)
            {
                output ??= Path.Combine(
                    Path.GetTempPath(),
                    "EcadMcadBridge",
                    "BRIDGE-000073",
                    "sync-apply-" + Guid.NewGuid().ToString("N"));
                return new SmokeOptions("", output, null, false, false, false, null, null, 0, null)
                {
                    SyncApplyAssembly = syncApplyAssembly,
                    SyncApplyPreviewPath = syncApplyPreview,
                    ExcludeDesignators = ParseDesignators(excludeDesignatorsValue),
                    InsertionStrategy = insertionStrategy,
                    OccurrenceNaming = occurrenceNaming,
                    PartLoadMode = partLoadMode,
                    AssemblyOpenMode = assemblyOpenMode,
                };
            }

            if (resolutionRequested)
            {
                output ??= Path.Combine(
                    Path.GetTempPath(),
                    "EcadMcadBridge",
                    "BRIDGE-000074",
                    "reconcile-" + Guid.NewGuid().ToString("N"));
                return new SmokeOptions("", output, null, false, false, false, null, null, 0, null)
                {
                    SyncReconcileAssembly = syncReconcileAssembly,
                    SyncConfirmAppliedAssembly = syncConfirmAppliedAssembly,
                    SyncConfirmNotAppliedAssembly = syncConfirmNotAppliedAssembly,
                    SyncResolutionPreviewPath = syncApplyPreview,
                };
            }

            if (historyOnly)
            {
                output ??= Path.Combine(
                    Path.GetTempPath(),
                    "EcadMcadBridge",
                    "BRIDGE-000070",
                    "history-" + Guid.NewGuid().ToString("N"));
                return new SmokeOptions("", output, null, false, false, false, null, null, 0, null)
                {
                    HistoryAssembly = historyAssembly,
                    CompareAssembly = compareAssembly,
                    CompareFrom = compareFrom,
                    CompareTo = compareTo,
                    RejectAssembly = rejectAssembly,
                    RejectReason = rejectReason,
                };
            }

            if (bootstrapOnly)
            {
                output ??= Path.Combine(
                    Path.GetTempPath(),
                    "EcadMcadBridge",
                    "BRIDGE-000092",
                    "bootstrap-" + Guid.NewGuid().ToString("N"));
                return new SmokeOptions("", output, template, false, false, false, null, null, 0, null)
                {
                    BootstrapAssembly = bootstrapAssembly,
                };
            }

            if (string.IsNullOrWhiteSpace(package))
                return new SmokeOptions("", "", template, sample, assembly, placedAssembly, onlyAsset,
                    ParseDesignators(designatorsValue), maxComponents, "--package is required.");
            if (!Directory.Exists(package))
                return new SmokeOptions(package, output ?? "", template, sample, assembly, placedAssembly, onlyAsset,
                    ParseDesignators(designatorsValue), maxComponents, "Package directory does not exist.");
            if (placedAssembly && string.IsNullOrWhiteSpace(template))
                return new SmokeOptions(package, output ?? "", template, sample, assembly, placedAssembly, onlyAsset,
                    ParseDesignators(designatorsValue), maxComponents, "--placed-assembly requires --template <asmdot>.");
            if (repeatSyncRequested && string.IsNullOrWhiteSpace(repeatSyncAssembly))
                return new SmokeOptions(package, output ?? "", template, sample, assembly, placedAssembly, onlyAsset,
                    ParseDesignators(designatorsValue), maxComponents, "--repeat-sync requires an assembly path.");
            if (repeatSyncRequested && !File.Exists(repeatSyncAssembly))
                return new SmokeOptions(package, output ?? "", template, sample, assembly, placedAssembly, onlyAsset,
                    ParseDesignators(designatorsValue), maxComponents, "Repeat-sync assembly does not exist.");
            if (repeatSyncRequested && (designatorsValue is not null || maxComponentsSpecified))
                return new SmokeOptions(package, output ?? "", template, sample, assembly, placedAssembly, onlyAsset,
                    ParseDesignators(designatorsValue), maxComponents,
                    "Repeat sync requires the full inventory; --designators and --max-components are not supported.");

            output ??= Path.Combine(
                Path.GetTempPath(),
                "EcadMcadBridge",
                placedAssembly
                    ? "BRIDGE-000019"
                    : retryUnfinished is not null || rollbackAssembly is not null
                        ? "BRIDGE-000070"
                        : repeatSyncAssembly is not null ? "BRIDGE-000064" : "BRIDGE-000015",
                "smoke-" + Guid.NewGuid().ToString("N"));
            return new SmokeOptions(package, output, template, sample, assembly, placedAssembly, onlyAsset,
                ParseDesignators(designatorsValue), maxComponents, null)
            {
                InitialImportAssembly = initialImportAssembly,
                RepeatSyncAssembly = repeatSyncRequested ? repeatSyncAssembly : null,
                RetryUnfinished = retryUnfinished,
                RollbackAssembly = rollbackAssembly,
                RollbackTo = rollbackTo,
            };
        }

        private static IReadOnlyList<string>? ParseDesignators(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            return value
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(item => item, StringComparer.Ordinal)
                .ToArray();
        }

        private static string? Next(string[] args, ref int index)
        {
            if (index + 1 >= args.Length)
                return null;
            index++;
            return args[index];
        }
    }

    /// <summary>
    /// Samples the SOLIDWORKS process working set while an apply runs. The CLI is a separate
    /// process, so only the CAD process memory reflects the import/insertion cost.
    /// </summary>
    internal sealed class SolidWorksMemorySampler : IDisposable
    {
        private readonly CancellationTokenSource _cancellation = new();
        private readonly Task _loop;
        private long _peakBytes;

        public SolidWorksMemorySampler()
        {
            _loop = Task.Run(SampleAsync);
        }

        public long PeakWorkingSetMb => Interlocked.Read(ref _peakBytes) / (1024 * 1024);

        public void Dispose()
        {
            _cancellation.Cancel();
            try
            {
                _loop.Wait(TimeSpan.FromSeconds(2));
            }
            catch
            {
                // Sampling is diagnostic only.
            }

            _cancellation.Dispose();
        }

        private async Task SampleAsync()
        {
            while (!_cancellation.IsCancellationRequested)
            {
                try
                {
                    foreach (var process in Process.GetProcessesByName("SLDWORKS"))
                    {
                        using (process)
                        {
                            var workingSet = process.WorkingSet64;
                            var peak = Interlocked.Read(ref _peakBytes);
                            if (workingSet > peak)
                                Interlocked.Exchange(ref _peakBytes, workingSet);
                        }
                    }
                }
                catch
                {
                    // The sampler never affects the CAD operation.
                }

                try
                {
                    await Task.Delay(250, _cancellation.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
