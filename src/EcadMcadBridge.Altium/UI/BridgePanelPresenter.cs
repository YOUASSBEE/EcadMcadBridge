using System.Globalization;

namespace EcadMcadBridge.Altium.UI;

/// <summary>
/// Panel orchestration: board inventory, existing preview/apply/prepare/reconcile services, filters,
/// operation log and the explicit UI state machine. It never talks to CAD directly and never stores a
/// second synchronization state.
/// </summary>
public sealed class BridgePanelPresenter
{
    private readonly IBridgeBoardSource _board;
    private readonly IBridgeUiBackend _backend;
    private readonly IBridgeReportLauncher _reports;
    private readonly Action<BridgeUiSettings>? _persistSettings;
    private readonly Func<DateTimeOffset> _now;
    private readonly List<BridgeOperationLogEntry> _log = new();
    private readonly Dictionary<string, BridgeGeometryStatus> _geometryOverrides =
        new(StringComparer.Ordinal);

    private BridgePanelSnapshot _snapshot = BridgePanelSnapshot.Empty;
    private BridgeUiSettings _settings;
    private BridgeBoardSnapshot? _boardSnapshot;
    private BridgePreviewData? _preview;
    private string? _packageDirectory;
    private CancellationTokenSource? _cts;
    private IReadOnlyList<string> _selectedDesignators = Array.Empty<string>();

    public IReadOnlyList<string> SelectedDesignators => _selectedDesignators;

    public BridgePanelPresenter(
        IBridgeBoardSource board,
        IBridgeUiBackend backend,
        IBridgeReportLauncher reports,
        BridgeUiSettings settings,
        Action<BridgeUiSettings>? persistSettings = null,
        Func<DateTimeOffset>? now = null)
    {
        _board = board ?? throw new ArgumentNullException(nameof(board));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _reports = reports ?? throw new ArgumentNullException(nameof(reports));
        _settings = settings ?? new BridgeUiSettings();
        _persistSettings = persistSettings;
        _now = now ?? (() => DateTimeOffset.Now);
        _snapshot = BridgePanelSnapshot.Empty with
        {
            Settings = _settings,
            SolidWorks = _snapshot.SolidWorks,
        };
    }

    public BridgePanelSnapshot Snapshot => _snapshot;

    public event EventHandler<BridgePanelSnapshot>? Changed;

    public event EventHandler<string>? Message;

    public Task InitializeAsync() => RunExclusiveAsync("Initialize", cancellationToken =>
        RefreshCoreAsync(exportPackage: false, cancellationToken));

    public Task RefreshAsync() => RunExclusiveAsync("Refresh", cancellationToken =>
        RefreshCoreAsync(exportPackage: true, cancellationToken));

    public Task RefreshPreviewAsync() => RunExclusiveAsync("Refresh Preview", LoadPreviewAsync);

    public Task PrepareGeometryAsync(IReadOnlyList<string> designators) =>
        RunExclusiveAsync("Prepare Geometry", cancellationToken =>
            PrepareGeometryCoreAsync(designators, cancellationToken));

    public Task SynchronizeAsync() => RunExclusiveAsync("Synchronize", SynchronizeCoreAsync);

    public Task ReconcileAsync() => RunExclusiveAsync("Reconcile", ReconcileCoreAsync);

    public void Cancel()
    {
        var cts = _cts;
        if (cts is null)
        {
            Notify("No operation is running.");
            return;
        }

        AddLog("Cancel", string.Empty, "Requested", "Cancellation requested by the operator.",
            _snapshot.ChangeSetId, "Pending");
        cts.Cancel();
        if (_snapshot.State == BridgePanelState.Synchronizing)
        {
            Update(snapshot => snapshot with
            {
                State = BridgePanelState.RecoveryRequired,
                StatusMessage = "Cancel requested. The assembly may need reconciliation.",
                ProgressText = "Cancelling...",
            });
        }
        else
        {
            Update(snapshot => snapshot with { StatusMessage = "Cancel requested.", ProgressText = "Cancelling..." });
        }
    }

    public void OpenReport()
    {
        if (string.IsNullOrWhiteSpace(_snapshot.LastReportPath))
        {
            Notify("No report is available yet. Refresh the preview or run a synchronization first.");
            return;
        }

        if (!_reports.TryOpen(_snapshot.LastReportPath, out var error))
        {
            Notify("The report could not be opened: " + error);
            AddLog("Open Report", string.Empty, "Failed", error, _snapshot.ChangeSetId, "None");
            return;
        }

        AddLog("Open Report", string.Empty, "Succeeded", _snapshot.LastReportPath, _snapshot.ChangeSetId, "None");
    }

    public void SetSelection(IReadOnlyList<string> designators)
    {
        _selectedDesignators = designators ?? Array.Empty<string>();
    }

    public void SetFilter(string? search, string? side, string? syncStatus)
    {
        var filter = new BridgePanelFilter(
            search?.Trim() ?? string.Empty,
            string.IsNullOrWhiteSpace(side) ? "All" : side,
            string.IsNullOrWhiteSpace(syncStatus) ? "All" : syncStatus);
        Update(snapshot => snapshot with
        {
            Filter = filter,
            FilteredComponents = ApplyFilter(snapshot.Components, filter),
        });
    }

    public void UpdateAssemblyPath(string? assemblyPath)
    {
        _settings = _settings with { AssemblyPath = string.IsNullOrWhiteSpace(assemblyPath) ? null : assemblyPath };
        _persistSettings?.Invoke(_settings);
        _preview = null;
        _packageDirectory = null;
        Update(snapshot => snapshot with
        {
            Settings = _settings,
            PreviewId = null,
            CanSynchronize = false,
            State = string.IsNullOrWhiteSpace(_settings.AssemblyPath)
                ? BridgePanelState.NotConnected
                : BridgePanelState.Ready,
            StatusMessage = string.IsNullOrWhiteSpace(_settings.AssemblyPath)
                ? "No assembly is selected."
                : "Assembly path changed. Refresh the preview.",
            SyncSummary = "No synchronization preview.",
            Changes = Array.Empty<BridgeChangeRow>(),
        });
    }

    public void UpdateSettings(BridgeUiSettings settings)
    {
        _settings = settings ?? new BridgeUiSettings();
        _persistSettings?.Invoke(_settings);
        Update(snapshot => snapshot with { Settings = _settings });
    }

    private async Task RunExclusiveAsync(string operation, Func<CancellationToken, Task> work)
    {
        if (_snapshot.IsBusy)
        {
            Notify("Another operation is still running. Cancel it or wait for completion.");
            return;
        }

        _cts = new CancellationTokenSource();
        Update(snapshot => snapshot with
        {
            IsBusy = true,
            ProgressText = operation + "...",
            StatusMessage = operation + "...",
        });
        try
        {
            await work(_cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            AddLog(operation, string.Empty, "Cancelled", "The operation was cancelled.",
                _snapshot.ChangeSetId, _snapshot.State == BridgePanelState.Synchronizing
                    ? "RecoveryRequired"
                    : "None");
            Update(snapshot => snapshot with
            {
                State = snapshot.State == BridgePanelState.Synchronizing
                    ? BridgePanelState.RecoveryRequired
                    : snapshot.State,
                StatusMessage = "Cancelled.",
                ProgressText = string.Empty,
            });
        }
        catch (BridgeUiException ex)
        {
            Fail(operation, ex.Message);
        }
        catch (Exception ex)
        {
            Fail(operation, ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            Update(snapshot => snapshot with { IsBusy = false, ProgressText = string.Empty });
        }
    }

    private async Task RefreshCoreAsync(bool exportPackage, CancellationToken cancellationToken)
    {
        Update(snapshot => snapshot with { ProgressText = "Reading the active PCB..." });
        await Task.Yield();
        BridgeBoardSnapshot board;
        try
        {
            board = await _board.ReadAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            throw new BridgeUiException("The active PCB could not be read: " + ex.Message);
        }

        _boardSnapshot = board;
        Update(snapshot => snapshot with
        {
            ProjectName = board.ProjectName,
            BoardPath = board.BoardPath,
            Components = BuildComponentRows(board, _preview, _geometryOverrides),
            StatusMessage = "Reading SOLIDWORKS status...",
        });

        var status = await _backend.GetStatusAsync(_settings.AssemblyPath, cancellationToken)
            .ConfigureAwait(true);
        var resolvedAssembly = ResolveAssemblyPath(status);
        if (!string.IsNullOrWhiteSpace(resolvedAssembly)
            && !string.Equals(resolvedAssembly, _settings.AssemblyPath, StringComparison.OrdinalIgnoreCase))
        {
            _settings = _settings with { AssemblyPath = resolvedAssembly };
            _persistSettings?.Invoke(_settings);
        }

        Update(snapshot => snapshot with
        {
            SolidWorks = status,
            Settings = _settings,
        });

        if (!status.Connected)
        {
            Update(snapshot => snapshot with
            {
                State = BridgePanelState.NotConnected,
                StatusMessage = "SOLIDWORKS is not connected: " + status.Message,
                CanSynchronize = false,
            });
            AddLog("Refresh", string.Empty, "Failed", status.Message, null, "None");
            return;
        }

        if (exportPackage)
        {
            Update(snapshot => snapshot with { ProgressText = "Exporting the Exchange Package..." });
            await Task.Yield();
            var export = await _board.ExportAsync(cancellationToken).ConfigureAwait(true);
            AddLog("Refresh", board.ProjectName, export.Success ? "Succeeded" : "Failed",
                export.Message, null, "None");
            if (!export.Success)
                throw new BridgeUiException(export.Message);
            _packageDirectory = export.PackageDirectory;
        }

        if (_packageDirectory is null)
        {
            Update(snapshot => snapshot with
            {
                State = BridgePanelState.Ready,
                StatusMessage = "Ready. Run Refresh to export the current board.",
                CanSynchronize = false,
            });
            return;
        }

        if (string.IsNullOrWhiteSpace(_settings.AssemblyPath))
        {
            Update(snapshot => snapshot with
            {
                State = BridgePanelState.NotConnected,
                StatusMessage = "SOLIDWORKS is connected, but no assembly is selected. Choose an assembly path.",
                CanSynchronize = false,
            });
            return;
        }

        await LoadPreviewCoreAsync(cancellationToken).ConfigureAwait(true);
    }

    private async Task LoadPreviewAsync(CancellationToken cancellationToken)
    {
        if (_boardSnapshot is null)
        {
            await RefreshCoreAsync(exportPackage: false, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (_packageDirectory is null)
        {
            throw new BridgeUiException("The Exchange Package is not available. Run Refresh first.");
        }

        if (string.IsNullOrWhiteSpace(_settings.AssemblyPath))
        {
            throw new BridgeUiException("Select the SOLIDWORKS assembly path first.");
        }

        await LoadPreviewCoreAsync(cancellationToken).ConfigureAwait(true);
    }

    private async Task LoadPreviewCoreAsync(CancellationToken cancellationToken)
    {
        Update(snapshot => snapshot with { ProgressText = "Building the synchronization preview..." });
        var preview = await _backend.GetPreviewAsync(_packageDirectory!, _settings.AssemblyPath!, cancellationToken)
            .ConfigureAwait(true);
        _preview = preview;
        var components = BuildComponentRows(_boardSnapshot ?? EmptyBoard(), preview, _geometryOverrides);
        var changes = BuildChanges(preview, _boardSnapshot);
        var blocked = BuildBlockedReasons(preview);
        var summary = preview.Summary;
        var noChanges = summary.EstimatedMutationCount == 0
                        && summary.Added == 0
                        && summary.Removed == 0
                        && summary.GeometryChanged == 0
                        && summary.PlacementChanged == 0;
        var state = !preview.CanApply
            ? blocked.Count > 0 ? BridgePanelState.ChangesDetected : BridgePanelState.Error
            : noChanges ? BridgePanelState.Synchronized : BridgePanelState.PreviewAvailable;
        var summaryText = noChanges
            ? "No changes. The assembly already matches the package."
            : "Added " + summary.Added + ", changed " + summary.GeometryChanged +
              ", removed " + summary.Removed + ", placement " + summary.PlacementChanged +
              ", blocked " + (summary.Conflict + summary.IdentityUnresolved) +
              ", mutations " + summary.EstimatedMutationCount + ".";
        Update(snapshot => snapshot with
        {
            Components = components,
            Changes = changes,
            PreviewId = preview.PreviewId,
            LastReportPath = preview.RawJsonPath,
            BlockedReasons = blocked,
            CanSynchronize = preview.CanApply && !noChanges,
            State = state,
            SyncSummary = summaryText,
            StatusMessage = preview.CanApply
                ? noChanges ? "Synchronized (NoOp)." : "Preview available. Review the changes before synchronizing."
                : "The preview contains blockers. Synchronization is disabled.",
        });
        AddLog("Refresh Preview", string.Empty, preview.CanApply ? "Succeeded" : "Blocked",
            summaryText + " " + preview.Reason, preview.PreviewId, "None");
    }

    private async Task PrepareGeometryCoreAsync(
        IReadOnlyList<string> designators,
        CancellationToken cancellationToken)
    {
        if (_preview is null || string.IsNullOrWhiteSpace(_preview.RawJsonPath))
            throw new BridgeUiException("Refresh the preview before preparing geometry.");
        var selected = designators
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (selected.Length == 0)
            throw new BridgeUiException("Select one or more components to prepare.");

        foreach (var designator in selected)
            _geometryOverrides[designator] = BridgeGeometryStatus.Preparing;
        Update(snapshot => snapshot with
        {
            Components = BuildComponentRows(_boardSnapshot ?? EmptyBoard(), _preview, _geometryOverrides),
            ProgressText = "Preparing geometry for " + selected.Length + " component(s)...",
        });

        var result = await _backend.PrepareAsync(_preview.RawJsonPath, selected, cancellationToken)
            .ConfigureAwait(true);
        var preparedStatus = ClassifyPreparationStatus(result);
        foreach (var designator in selected)
            _geometryOverrides[designator] = preparedStatus;
        var failed = preparedStatus is BridgeGeometryStatus.Failed or BridgeGeometryStatus.Invalid;
        var succeeded = result.PreparedCount + result.ReusedCount;

        var components = BuildComponentRows(_boardSnapshot ?? EmptyBoard(), _preview, _geometryOverrides);
        Update(snapshot => snapshot with
        {
            Components = components,
            LastReportPath = result.RawJsonPath,
            StatusMessage = failed
                ? "Geometry preparation failed: " + string.Join("; ", result.Blockers.Take(3))
                : "Geometry prepared: " + result.PreparedCount + " prepared, " +
                  result.ReusedCount + " reused.",
        });
        foreach (var task in result.Tasks)
        {
            AddLog("Prepare Geometry", task.ArtifactFingerprint, task.Status,
                task.Diagnostic ?? task.TaskId, _snapshot.ChangeSetId,
                task.Status is "Failed" or "Invalid" ? "RecoveryRequired" : "None");
        }
        if (failed)
            throw new BridgeUiException("Geometry preparation failed: " +
                                        string.Join("; ", result.Blockers.Take(3)));
    }

    private async Task SynchronizeCoreAsync(CancellationToken cancellationToken)
    {
        if (_preview is null || string.IsNullOrWhiteSpace(_preview.RawJsonPath))
            throw new BridgeUiException("Refresh the preview before synchronizing.");
        if (!_preview.CanApply)
            throw new BridgeUiException("Synchronization is blocked: " + _preview.Reason);
        if (string.IsNullOrWhiteSpace(_settings.AssemblyPath))
            throw new BridgeUiException("Select the SOLIDWORKS assembly path first.");

        Update(snapshot => snapshot with
        {
            State = BridgePanelState.Synchronizing,
            StatusMessage = "Synchronizing the assembly...",
            ProgressText = "Applying the change set...",
        });
        var apply = await _backend.ApplyAsync(_settings.AssemblyPath, _preview.RawJsonPath, cancellationToken)
            .ConfigureAwait(true);
        var changeSetId = apply.PreviewId ?? _preview.PreviewId;
        foreach (var action in apply.AppliedActions)
            AddLog("Synchronize", action, "Applied", "Applied by the synchronization service.", changeSetId, "None");

        if (apply.Verified || apply.Status.Contains("Verified", StringComparison.OrdinalIgnoreCase))
        {
            AddLog("Synchronize", string.Empty, "Verified", apply.Reason ?? "Verified.", changeSetId, "None");
            Update(snapshot => snapshot with
            {
                State = BridgePanelState.Synchronized,
                StatusMessage = "Synchronized and verified after Save/Reopen.",
                ChangeSetId = changeSetId,
                LastReportPath = apply.RawJsonPath,
                CanSynchronize = false,
            });
            await TryRefreshPreviewAfterApplyAsync(cancellationToken).ConfigureAwait(true);
            return;
        }

        if (apply.Status.Contains("NoOp", StringComparison.OrdinalIgnoreCase))
        {
            AddLog("Synchronize", string.Empty, "NoOp", apply.Reason ?? "NoOp.", changeSetId, "None");
            Update(snapshot => snapshot with
            {
                State = BridgePanelState.Synchronized,
                StatusMessage = "NoOp — the assembly already matches the package.",
                ChangeSetId = changeSetId,
                LastReportPath = apply.RawJsonPath,
                CanSynchronize = false,
            });
            return;
        }

        var recovery = apply.Status.Contains("Recovery", StringComparison.OrdinalIgnoreCase)
                       || apply.Status.Contains("Uncertain", StringComparison.OrdinalIgnoreCase)
                       || apply.BlockingReasons.Count > 0;
        var message = apply.Reason
                      ?? string.Join("; ", apply.BlockingReasons.Take(3));
        AddLog("Synchronize", string.Empty, apply.Status,
            message.Length == 0 ? "Synchronization did not verify." : message, changeSetId,
            recovery ? "RecoveryRequired" : "None");
        Update(snapshot => snapshot with
        {
            State = recovery ? BridgePanelState.RecoveryRequired : BridgePanelState.Error,
            StatusMessage = message.Length == 0 ? "Synchronization did not verify." : message,
            ChangeSetId = changeSetId,
            LastReportPath = apply.RawJsonPath,
            CanSynchronize = false,
        });
    }

    private async Task TryRefreshPreviewAfterApplyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await LoadPreviewCoreAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AddLog("Refresh Preview", string.Empty, "Warning",
                "The preview could not be refreshed after synchronization: " + ex.Message,
                _snapshot.ChangeSetId, "None");
        }
    }

    private async Task ReconcileCoreAsync(CancellationToken cancellationToken)
    {
        if (_preview is null || string.IsNullOrWhiteSpace(_preview.RawJsonPath))
            throw new BridgeUiException("A preview is required for reconciliation.");
        if (string.IsNullOrWhiteSpace(_settings.AssemblyPath))
            throw new BridgeUiException("Select the SOLIDWORKS assembly path first.");

        Update(snapshot => snapshot with { ProgressText = "Reconciling the assembly state..." });
        var result = await _backend.ReconcileAsync(_settings.AssemblyPath, _preview.RawJsonPath, cancellationToken)
            .ConfigureAwait(true);
        AddLog("Reconcile", string.Empty, result.Status,
            result.Reason ?? string.Join("; ", result.Blockers.Take(3)), result.PreviewId,
            result.ConfirmedActualState ? "None" : "RecoveryRequired");
        Update(snapshot => snapshot with
        {
            State = result.ConfirmedActualState
                ? BridgePanelState.Synchronized
                : BridgePanelState.RecoveryRequired,
            StatusMessage = result.ConfirmedActualState
                ? "Reconciliation confirmed the assembly state."
                : "Recovery required: " + (result.Reason ?? string.Join("; ", result.Blockers.Take(3))),
            LastReportPath = result.RawJsonPath,
            CanSynchronize = false,
        });
    }

    private static BridgeGeometryStatus ClassifyPreparationStatus(BridgePreparationData result)
    {
        if (result.Tasks.Any(item => string.Equals(item.Status, "Invalidated", StringComparison.Ordinal)))
            return BridgeGeometryStatus.Invalid;
        if (result.Tasks.Any(item => string.Equals(item.Status, "Failed", StringComparison.Ordinal)
                                     || string.Equals(item.Status, "Uncertain", StringComparison.Ordinal)))
            return BridgeGeometryStatus.Failed;
        if (result.Tasks.Any(item => string.Equals(item.Status, "Prepared", StringComparison.Ordinal)
                                     || string.Equals(item.Status, "Reused", StringComparison.Ordinal)))
            return BridgeGeometryStatus.Prepared;
        return result.ReadyForCadExecution
            ? BridgeGeometryStatus.Prepared
            : result.Blockers.Count > 0 ? BridgeGeometryStatus.Failed : BridgeGeometryStatus.NotPrepared;
    }

    private void Fail(string operation, string message)
    {
        AddLog(operation, string.Empty, "Failed", message, _snapshot.ChangeSetId, "None");
        Update(snapshot => snapshot with
        {
            State = BridgePanelState.Error,
            StatusMessage = message,
            CanSynchronize = false,
        });
        Notify(message);
    }

    private void AddLog(
        string operation,
        string component,
        string result,
        string message,
        string? changeSetId,
        string recoveryState)
    {
        _log.Insert(0, new BridgeOperationLogEntry(
            _now(), operation, component, result, message, changeSetId, recoveryState));
        if (_log.Count > 200)
            _log.RemoveAt(_log.Count - 1);
        Update(snapshot => snapshot with { Log = _log.ToArray() });
    }

    private void Update(Func<BridgePanelSnapshot, BridgePanelSnapshot> change)
    {
        var next = change(_snapshot);
        next = next with { FilteredComponents = ApplyFilter(next.Components, next.Filter) };
        _snapshot = next;
        Changed?.Invoke(this, next);
    }

    private void Notify(string message) => Message?.Invoke(this, message);

    private static string? ResolveAssemblyPath(BridgeSolidWorksStatus status)
    {
        if (!string.IsNullOrWhiteSpace(status.AssemblyPath))
            return status.AssemblyPath;
        if (string.Equals(status.ActiveType, "assembly", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(status.ActivePath))
            return status.ActivePath;
        return null;
    }

    private static BridgeBoardSnapshot EmptyBoard() =>
        new(string.Empty, string.Empty, Array.Empty<BridgeBoardComponent>(), Array.Empty<string>());

    private static IReadOnlyList<BridgeComponentRow> ApplyFilter(
        IReadOnlyList<BridgeComponentRow> components,
        BridgePanelFilter filter)
    {
        var search = filter.Search?.Trim() ?? string.Empty;
        return components
            .Where(item =>
                (search.Length == 0
                 || item.Designator.Contains(search, StringComparison.OrdinalIgnoreCase)
                 || item.ComponentId.Contains(search, StringComparison.OrdinalIgnoreCase))
                && (string.Equals(filter.Side, "All", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Side, filter.Side, StringComparison.OrdinalIgnoreCase))
                && (string.Equals(filter.SyncStatus, "All", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.SyncStatusText, filter.SyncStatus, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    private static IReadOnlyList<BridgeComponentRow> BuildComponentRows(
        BridgeBoardSnapshot board,
        BridgePreviewData? preview,
        IReadOnlyDictionary<string, BridgeGeometryStatus> overrides)
    {
        var rows = new List<BridgeComponentRow>();
        foreach (var component in board.Components)
        {
            var previewRows = preview is null
                ? Array.Empty<BridgePreviewComponent>()
                : preview.Components.Where(item =>
                        string.Equals(item.ComponentId, component.ComponentId, StringComparison.Ordinal)
                        || (!string.IsNullOrWhiteSpace(item.Designator)
                            && string.Equals(item.Designator, component.Designator, StringComparison.Ordinal)))
                    .ToArray();
            var decision = preview is null
                ? null
                : preview.Decisions.FirstOrDefault(item =>
                    string.Equals(item.ComponentId, component.ComponentId, StringComparison.Ordinal)
                    || string.Equals(item.OccurrenceName, previewRows.FirstOrDefault()?.OccurrenceName,
                        StringComparison.Ordinal));
            var identityConflict = previewRows.Any(item =>
                                      item.Ownership.Contains("unproven", StringComparison.OrdinalIgnoreCase))
                                  || string.Equals(decision?.Classification, "IdentityUnresolved",
                                      StringComparison.Ordinal)
                                  || string.Equals(decision?.Classification, "Conflict", StringComparison.Ordinal)
                                  || string.Equals(decision?.Action, "Conflict", StringComparison.Ordinal);
            var missing = previewRows.Any(item =>
                string.Equals(item.Geometry, "absent", StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.PackageState, "absent", StringComparison.OrdinalIgnoreCase));
            var syncStatus = ClassifySyncStatus(preview, previewRows, decision, identityConflict, missing);
            var geometry = overrides.TryGetValue(component.Designator, out var overridden)
                ? overridden
                : ClassifyGeometry(previewRows, missing, decision);
            rows.Add(new BridgeComponentRow(
                component.Designator,
                component.ComponentId,
                component.Footprint,
                component.Side,
                Format(component.XMm),
                Format(component.YMm),
                component.RotationDeg is null
                    ? string.Empty
                    : component.RotationDeg.Value.ToString("0.###", CultureInfo.InvariantCulture),
                geometry,
                GeometryText(geometry),
                previewRows.FirstOrDefault()?.OccurrenceName ?? string.Empty,
                syncStatus,
                SyncText(syncStatus),
                identityConflict,
                missing,
                BuildDetails(component, previewRows, decision)));
        }

        return rows
            .OrderBy(item => item.Designator, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string Format(double? value) =>
        value is null ? string.Empty : value.Value.ToString("0.###", CultureInfo.InvariantCulture);

    private static BridgeGeometryStatus ClassifyGeometry(
        IReadOnlyList<BridgePreviewComponent> rows,
        bool missing,
        BridgePreviewDecision? decision)
    {
        if (missing)
            return BridgeGeometryStatus.Missing;
        if (rows.Any(item => string.Equals(item.Geometry, "changed", StringComparison.OrdinalIgnoreCase)))
            return BridgeGeometryStatus.Stale;
        if (rows.Any(item => string.Equals(item.Geometry, "unchanged", StringComparison.OrdinalIgnoreCase)))
            return BridgeGeometryStatus.Prepared;
        if (rows.Any(item => string.Equals(item.Action, "Replace", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(item.Action, "Add", StringComparison.OrdinalIgnoreCase)))
            return BridgeGeometryStatus.Prepared;
        if (string.Equals(decision?.Classification, "GeometryChanged", StringComparison.Ordinal))
            return BridgeGeometryStatus.Stale;
        return BridgeGeometryStatus.NotPrepared;
    }

    private static BridgeComponentSyncStatus ClassifySyncStatus(
        BridgePreviewData? preview,
        IReadOnlyList<BridgePreviewComponent> rows,
        BridgePreviewDecision? decision,
        bool identityConflict,
        bool missing)
    {
        if (preview is null || rows.Count == 0)
            return BridgeComponentSyncStatus.NotSynced;
        if (identityConflict)
            return BridgeComponentSyncStatus.IdentityConflict;
        if (missing)
            return BridgeComponentSyncStatus.MissingGeometry;
        if (string.Equals(decision?.Action, "Block", StringComparison.Ordinal)
            || string.Equals(rows[0].Action, "Block", StringComparison.Ordinal))
            return BridgeComponentSyncStatus.Blocked;
        if (string.Equals(decision?.Classification, "PlacementChanged", StringComparison.Ordinal)
            || rows.Any(item => string.Equals(item.Placement, "changed", StringComparison.OrdinalIgnoreCase)))
            return BridgeComponentSyncStatus.PlacementChanged;
        if (string.Equals(decision?.Action, "Add", StringComparison.Ordinal)
            || rows.Any(item => string.Equals(item.Action, "Add", StringComparison.Ordinal)))
            return BridgeComponentSyncStatus.Added;
        if (string.Equals(decision?.Action, "Remove", StringComparison.Ordinal)
            || rows.Any(item => string.Equals(item.Action, "Remove", StringComparison.Ordinal)))
            return BridgeComponentSyncStatus.Removed;
        if (string.Equals(decision?.Action, "Replace", StringComparison.Ordinal)
            || rows.Any(item => string.Equals(item.Geometry, "changed", StringComparison.OrdinalIgnoreCase)))
            return BridgeComponentSyncStatus.Changed;
        return BridgeComponentSyncStatus.Synchronized;
    }

    private static IReadOnlyList<BridgeChangeRow> BuildChanges(
        BridgePreviewData preview,
        BridgeBoardSnapshot? board)
    {
        var designatorByComponent = board?.Components
            .Where(item => !string.IsNullOrWhiteSpace(item.ComponentId))
            .GroupBy(item => item.ComponentId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Designator, StringComparer.Ordinal)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var rows = new List<BridgeChangeRow>();
        foreach (var component in preview.Components)
        {
            var decision = preview.Decisions.FirstOrDefault(item =>
                string.Equals(item.ComponentId, component.ComponentId, StringComparison.Ordinal)
                && item.BodyOrdinal == component.BodyOrdinal);
            var group = ClassifyChangeGroup(component, decision);
            var reason = component.Reasons.Count > 0
                ? string.Join("; ", component.Reasons)
                : decision?.Evidence ?? decision?.ReasonCode ?? component.ReasonCode ?? string.Empty;
            var designator = component.Designator;
            if (string.IsNullOrWhiteSpace(designator)
                && component.ComponentId is not null
                && designatorByComponent.TryGetValue(component.ComponentId, out var fromBoard))
                designator = fromBoard;
            rows.Add(new BridgeChangeRow(
                group,
                GroupText(group),
                designator,
                component.ComponentId ?? string.Empty,
                component.OccurrenceName,
                component.ExpectedOccurrence,
                component.CurrentPart ?? "—",
                component.ExpectedPart ?? "—",
                ShortTransform(component.CurrentTransform),
                ShortTransform(component.ExpectedTransform),
                AnnotateReason(decision?.ReasonCode ?? component.ReasonCode, reason),
                decision?.ReasonCode ?? component.ReasonCode,
                group is BridgeChangeGroup.Blocked
                    or BridgeChangeGroup.IdentityConflict
                    or BridgeChangeGroup.MissingGeometry
                    || string.Equals(decision?.Action, "Block", StringComparison.Ordinal)));
        }

        return rows
            .GroupBy(item => new
            {
                item.Group,
                item.Designator,
                item.ComponentId,
                item.CurrentOccurrence,
                item.ExpectedOccurrence,
            })
            .Select(group => group.First())
            .OrderBy(item => item.Group)
            .ThenBy(item => item.Designator, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static BridgeChangeGroup ClassifyChangeGroup(
        BridgePreviewComponent component,
        BridgePreviewDecision? decision)
    {
        if (component.Ownership.Contains("unproven", StringComparison.OrdinalIgnoreCase)
            || string.Equals(component.Classification, "IdentityUnresolved", StringComparison.Ordinal)
            || string.Equals(component.Classification, "Conflict", StringComparison.Ordinal)
            || string.Equals(component.Action, "Conflict", StringComparison.Ordinal)
            || string.Equals(decision?.Action, "Conflict", StringComparison.Ordinal))
            return BridgeChangeGroup.IdentityConflict;
        if (string.Equals(component.Geometry, "absent", StringComparison.OrdinalIgnoreCase)
            || string.Equals(component.PackageState, "absent", StringComparison.OrdinalIgnoreCase))
            return BridgeChangeGroup.MissingGeometry;
        if (string.Equals(component.Action, "Block", StringComparison.Ordinal)
            || string.Equals(decision?.Action, "Block", StringComparison.Ordinal))
            return BridgeChangeGroup.Blocked;
        if (string.Equals(component.Classification, "PlacementChanged", StringComparison.Ordinal)
            || string.Equals(component.Placement, "changed", StringComparison.OrdinalIgnoreCase))
            return BridgeChangeGroup.PlacementChanged;
        if (string.Equals(component.Action, "Add", StringComparison.Ordinal))
            return BridgeChangeGroup.Added;
        if (string.Equals(component.Action, "Remove", StringComparison.Ordinal))
            return BridgeChangeGroup.Removed;
        if (string.Equals(component.Action, "Replace", StringComparison.Ordinal)
            || string.Equals(component.Geometry, "changed", StringComparison.OrdinalIgnoreCase))
            return BridgeChangeGroup.Changed;
        return BridgeChangeGroup.Unchanged;
    }

    private static IReadOnlyList<string> BuildBlockedReasons(BridgePreviewData preview)
    {
        var reasons = new List<string>();
        reasons.AddRange(preview.BlockingReasons.Select(item =>
            string.IsNullOrWhiteSpace(item.Code)
                ? item.Message
                : AnnotateReason(item.Code, item.Message)));
        foreach (var decision in preview.Decisions.Where(item =>
                     string.Equals(item.Action, "Block", StringComparison.Ordinal)
                     || string.Equals(item.Classification, "IdentityUnresolved", StringComparison.Ordinal)
                     || string.Equals(item.Classification, "Conflict", StringComparison.Ordinal)
                     || string.Equals(item.Classification, "PlacementChanged", StringComparison.Ordinal)))
        {
            var text = decision.Evidence.Length > 0 ? decision.Evidence : decision.ReasonCode;
            reasons.Add(AnnotateReason(decision.ReasonCode,
                (decision.ComponentId ?? "unproven") + ": " + text));
        }

        if (!string.IsNullOrWhiteSpace(preview.Reason))
            reasons.Add(preview.Reason);
        return reasons
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.Ordinal)
            .Take(20)
            .ToArray();
    }

    private static string AnnotateReason(string? reasonCode, string reason)
    {
        if (string.IsNullOrWhiteSpace(reasonCode))
            return reason;
        if (reasonCode.StartsWith("SW-PLC-", StringComparison.Ordinal))
            return "D-024/D-026 placement fail-closed [" + reasonCode + "]: " + reason;
        if (reasonCode.StartsWith("SW-SYNC-", StringComparison.Ordinal)
            && reason.Contains("calibration", StringComparison.OrdinalIgnoreCase))
            return "D-024 fail-closed [" + reasonCode + "]: " + reason;
        return reasonCode + ": " + reason;
    }

    private static string BuildDetails(
        BridgeBoardComponent component,
        IReadOnlyList<BridgePreviewComponent> rows,
        BridgePreviewDecision? decision)
    {
        var lines = new List<string>
        {
            "Designator: " + component.Designator,
            "Component ID: " + component.ComponentId,
            "Footprint: " + component.Footprint,
            "Side: " + component.Side,
            "Comment: " + component.Comment,
            "SourceUniqueId: " + component.SourceUniqueId,
        };
        if (decision is not null)
        {
            lines.Add("Classification: " + decision.Classification);
            lines.Add("Action: " + decision.Action);
            lines.Add("Reason: " + decision.ReasonCode + " " + decision.Evidence);
        }

        foreach (var row in rows)
        {
            lines.Add("Body " + row.BodyOrdinal + ": occurrence=" + row.OccurrenceName +
                      " action=" + row.Action + " geometry=" + row.Geometry +
                      " placement=" + row.Placement + " ownership=" + row.Ownership);
            lines.AddRange(row.Reasons.Select(reason => "  " + reason));
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string ShortTransform(string? transform)
    {
        if (string.IsNullOrWhiteSpace(transform))
            return "—";
        var parts = transform.Split(',', StringSplitOptions.TrimEntries);
        return parts.Length <= 4 ? transform : string.Join(",", parts.Take(4)) + "…";
    }

    private static string GeometryText(BridgeGeometryStatus status) => status switch
    {
        BridgeGeometryStatus.NotPrepared => "Not prepared",
        BridgeGeometryStatus.Preparing => "Preparing",
        BridgeGeometryStatus.Prepared => "Prepared",
        BridgeGeometryStatus.Missing => "Missing",
        BridgeGeometryStatus.Invalid => "Invalid",
        BridgeGeometryStatus.Stale => "Stale",
        BridgeGeometryStatus.Failed => "Failed",
        _ => status.ToString(),
    };

    private static string SyncText(BridgeComponentSyncStatus status) => status switch
    {
        BridgeComponentSyncStatus.NotSynced => "Not synced",
        BridgeComponentSyncStatus.Synchronized => "Synchronized",
        BridgeComponentSyncStatus.Added => "Added",
        BridgeComponentSyncStatus.Changed => "Changed",
        BridgeComponentSyncStatus.Removed => "Removed",
        BridgeComponentSyncStatus.PlacementChanged => "Placement changed",
        BridgeComponentSyncStatus.MissingGeometry => "Missing geometry",
        BridgeComponentSyncStatus.IdentityConflict => "Identity conflict",
        BridgeComponentSyncStatus.Blocked => "Blocked",
        _ => status.ToString(),
    };

    private static string GroupText(BridgeChangeGroup group) => group switch
    {
        BridgeChangeGroup.Added => "Added",
        BridgeChangeGroup.Changed => "Changed",
        BridgeChangeGroup.Removed => "Removed",
        BridgeChangeGroup.Unchanged => "Unchanged",
        BridgeChangeGroup.PlacementChanged => "Placement changed",
        BridgeChangeGroup.MissingGeometry => "Missing geometry",
        BridgeChangeGroup.IdentityConflict => "Identity conflict",
        BridgeChangeGroup.Blocked => "Blocked",
        _ => group.ToString(),
    };
}
