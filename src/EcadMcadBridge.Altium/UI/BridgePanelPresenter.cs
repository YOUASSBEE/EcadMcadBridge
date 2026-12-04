using System.Globalization;
using System.IO;
using EcadMcadBridge.Altium.Application;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Snapshots;

namespace EcadMcadBridge.Altium.UI;

/// <summary>
/// Panel orchestration: board inventory, existing preview/apply/prepare/reconcile services, filters,
/// operation log and the explicit UI state machine. It never talks to CAD directly and never stores a
/// second synchronization state.
/// </summary>
public sealed class BridgePanelPresenter
{
    private readonly IBridgeBoardSource _board;
    private readonly IBridgeUiBackendFactory? _backendFactory;
    private readonly IBridgeCliResolver? _cliResolver;
    private readonly IBridgeReportLauncher _reports;
    private readonly IBridgeSnapshotHistory _history;
    private readonly IBridgeSnapshotPackageSource _snapshotPackages;
    private readonly Action<BridgeUiSettings>? _persistSettings;
    private IBridgeUiBackend _backend;
    private string? _backendExecutable;
    private BridgeCliStatus _cli = BridgeCliStatus.Unknown;
    private readonly Func<DateTimeOffset> _now;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private readonly List<BridgeOperationLogEntry> _log = new();
    private readonly Dictionary<string, BridgeGeometryStatus> _geometryOverrides =
        new(StringComparer.Ordinal);

    private BridgePanelSnapshot _snapshot = BridgePanelSnapshot.Empty;
    private BridgeUiSettings _settings;
    private BridgeBoardSnapshot? _boardSnapshot;
    private BridgePreviewData? _preview;
    private BridgeSolidWorksStatus? _solidWorksStatus;
    private string? _packageDirectory;
    private string? _boardKey;
    private CancellationTokenSource? _cts;
    private IReadOnlyList<string> _selectedDesignators = Array.Empty<string>();
    private HashSet<string> _excludedDesignators = new(StringComparer.Ordinal);
    private volatile bool _acceptApplyProgress;
    private string? _activeImportCorrelation;
    private string? _activeImportStage;
    private DateTimeOffset? _activeImportStartedAt;
    private bool _lastSynchronizeSucceeded;

    public IReadOnlyList<string> SelectedDesignators => _selectedDesignators;

    public BridgePanelPresenter(
        IBridgeBoardSource board,
        IBridgeUiBackend backend,
        IBridgeReportLauncher reports,
        BridgeUiSettings settings,
        Action<BridgeUiSettings>? persistSettings = null,
        Func<DateTimeOffset>? now = null,
        IBridgeSnapshotHistory? history = null,
        IBridgeSnapshotPackageSource? snapshotPackages = null,
        IBridgeUiBackendFactory? backendFactory = null,
        IBridgeCliResolver? cliResolver = null)
    {
        _board = board ?? throw new ArgumentNullException(nameof(board));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _backendFactory = backendFactory;
        _cliResolver = cliResolver;
        _reports = reports ?? throw new ArgumentNullException(nameof(reports));
        _settings = settings ?? new BridgeUiSettings();
        _persistSettings = persistSettings;
        _now = now ?? (() => DateTimeOffset.Now);
        _history = history ?? BridgeSnapshotHistory.Default;
        _snapshotPackages = snapshotPackages ?? BridgeSnapshotPackageSource.Default;
        if (_cliResolver is not null)
        {
            _cli = _cliResolver.Resolve(_settings);
            if (_cli.Available)
            {
                if (_backendFactory is not null && !string.IsNullOrWhiteSpace(_cli.ExecutablePath))
                    _backend = _backendFactory.Create(_cli.ExecutablePath);
                _backendExecutable = _cli.ExecutablePath;
            }
        }

        _snapshot = BridgePanelSnapshot.Empty with
        {
            Settings = _settings,
            SolidWorks = _snapshot.SolidWorks,
            Cli = _cli,
            Readiness = ComputeReadiness(_snapshot with { Cli = _cli }),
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

    public Task RefreshSelectedPreviewAsync() => RunExclusiveAsync("Refresh Selected Preview",
        async cancellationToken =>
        {
            var selected = _selectedDesignators
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToHashSet(StringComparer.Ordinal);
            if (selected.Count == 0)
                throw new BridgeUiException("Select one or more components first.");
            var all = (_boardSnapshot?.Components.Select(item => item.Designator)
                       ?? Array.Empty<string>())
                .Concat(_preview?.Components.Select(item => item.Designator) ?? Array.Empty<string>())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            _excludedDesignators = all
                .Where(item => !selected.Contains(item))
                .ToHashSet(StringComparer.Ordinal);
            AddLog("Preview Selected", string.Empty, "Requested",
                "Preview limited to " + selected.Count + " selected component(s); " +
                _excludedDesignators.Count + " excluded.", _snapshot.ChangeSetId, "None");
            await LoadPreviewCoreAsync(cancellationToken).ConfigureAwait(true);
        });

    public Task PrepareGeometryAsync(IReadOnlyList<string> designators) =>
        RunExclusiveAsync("Prepare Geometry", cancellationToken =>
            PrepareGeometryCoreAsync(designators, cancellationToken));

    public Task SynchronizeAsync() => RunExclusiveAsync("Synchronize", SynchronizeCoreAsync);

    public Task ReconcileAsync() => RunExclusiveAsync("Reconcile", ReconcileCoreAsync);

    /// <summary>
    /// One-click Altium to SOLIDWORKS exchange: read the PCB, write a new snapshot revision (or reuse
    /// the current one when the board is unchanged), build the existing preview, ask for confirmation
    /// and apply it through the existing synchronization services.
    /// </summary>
    public Task ImportToSolidWorksAsync(
        string? comment,
        Func<BridgeImportConfirmation, bool>? confirm = null,
        string? correlationId = null)
    {
        var correlation = string.IsNullOrWhiteSpace(correlationId)
            ? BridgeImportDiagnostics.NewCorrelationId()
            : correlationId;
        if (_snapshot.IsBusy)
        {
            BridgeImportDiagnostics.Write(
                BridgeImportDiagnostics.CommandAccepted,
                correlation,
                "accepted",
                "rejected-busy",
                "Another operation is still running.");
            if (!_snapshot.ImportStatus.IsBusy)
            {
                SetImportStatus(
                    BridgeImportUiState.Blocked,
                    "Another operation is still running. Wait for it to finish or cancel it.",
                    correlation,
                    "blocked",
                    terminal: true);
            }

            return Task.CompletedTask;
        }

        _activeImportCorrelation = correlation;
        _activeImportStage = "accepted";
        _activeImportStartedAt = _now();
        BridgeImportDiagnostics.Write(
            BridgeImportDiagnostics.CommandAccepted,
            correlation,
            "accepted",
            "accepted");
        SetImportStatus(
            BridgeImportUiState.Validating,
            "Checking the CLI, SOLIDWORKS and the active board...",
            correlation,
            "preflight");
        return RunExclusiveAsync("Import Altium to SOLIDWORKS",
            cancellationToken => ImportCoreAsync(comment, confirm, cancellationToken, correlation));
    }

    /// <summary>
    /// Read-only SOLIDWORKS to Altium analysis: compares the live assembly with the last snapshot and
    /// reports differences. It never writes to the PCB.
    /// </summary>
    public Task AnalyzeReverseImportAsync() =>
        RunExclusiveAsync("Analyze SOLIDWORKS changes", AnalyzeReverseCoreAsync);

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
        OpenReport(null);
    }

    public void OpenReport(string? reportPath)
    {
        var path = string.IsNullOrWhiteSpace(reportPath) ? _snapshot.LastReportPath : reportPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            Notify("No report is available yet. Refresh the preview or run a synchronization first.");
            return;
        }

        if (!_reports.TryOpen(path, out var error))
        {
            Notify("The report could not be opened: " + error);
            AddLog("Open Report", string.Empty, "Failed", error, _snapshot.ChangeSetId, "None");
            return;
        }

        AddLog("Open Report", string.Empty, "Succeeded", path, _snapshot.ChangeSetId, "None");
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

    public Task ExcludeFromPreviewAsync(string designator) => SetExclusionAsync(designator, excluded: true);

    public Task IncludeInPreviewAsync(string designator) => SetExclusionAsync(designator, excluded: false);

    public async Task ClearExclusionsAsync()
    {
        if (_excludedDesignators.Count == 0)
            return;
        _excludedDesignators.Clear();
        AddLog("Include", string.Empty, "Requested", "All exclusions cleared.", _snapshot.ChangeSetId, "None");
        if (_preview is null || _packageDirectory is null || string.IsNullOrWhiteSpace(_settings.AssemblyPath))
        {
            Update(snapshot => snapshot with { StatusMessage = "Exclusions cleared. Refresh the preview." });
            return;
        }

        await RunExclusiveAsync("Refresh Preview", LoadPreviewAsync).ConfigureAwait(true);
    }

    private async Task SetExclusionAsync(string designator, bool excluded)
    {
        if (string.IsNullOrWhiteSpace(designator))
            return;
        var row = _preview?.Components.FirstOrDefault(item =>
            string.Equals(item.Designator, designator, StringComparison.Ordinal));
        if (excluded && row is not null && IsBlocked(row))
        {
            Notify("Blocked components cannot be excluded. Resolve the blocker first.");
            return;
        }

        var changed = excluded
            ? _excludedDesignators.Add(designator)
            : _excludedDesignators.Remove(designator);
        if (!changed)
            return;

        AddLog(excluded ? "Exclude" : "Include", designator, "Requested",
            excluded
                ? "Component excluded from the current preview; package changes are not applied."
                : "Component returned to the current preview.",
            _snapshot.ChangeSetId, "None");
        if (_preview is null || _packageDirectory is null || string.IsNullOrWhiteSpace(_settings.AssemblyPath))
        {
            Update(snapshot => snapshot with
            {
                StatusMessage = excluded
                    ? "Exclusion recorded. Refresh the preview to apply it."
                    : "Inclusion recorded. Refresh the preview to apply it.",
            });
            return;
        }

        await RunExclusiveAsync("Refresh Preview", LoadPreviewAsync).ConfigureAwait(true);
    }

    private static bool IsBlocked(BridgePreviewComponent component) =>
        component.Ownership.Contains("unproven", StringComparison.OrdinalIgnoreCase)
        || string.Equals(component.Classification, "IdentityUnresolved", StringComparison.Ordinal)
        || string.Equals(component.Classification, "Conflict", StringComparison.Ordinal)
        || string.Equals(component.Action, "Block", StringComparison.Ordinal)
        || string.Equals(component.Action, "Conflict", StringComparison.Ordinal);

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

    /// <summary>
    /// Stores a CLI override and re-resolves it immediately. An empty value clears the override and
    /// allows the environment/manifest/installation-root sources to be used again.
    /// </summary>
    public BridgeCliStatus UpdateCliPath(string? cliPath)
    {
        var normalized = string.IsNullOrWhiteSpace(cliPath) ? null : cliPath.Trim();
        _settings = _settings with { CliPath = normalized };
        _persistSettings?.Invoke(_settings);
        var cli = _cliResolver?.Resolve(_settings) ?? _cli;
        _cli = cli;
        if (cli.Available)
            ApplyBackend(cli);

        Update(snapshot => snapshot with
        {
            Settings = _settings,
            Cli = cli,
            SolidWorks = cli.Available ? snapshot.SolidWorks : UnknownSolidWorks(cli.Message),
            State = cli.Available ? snapshot.State : BridgePanelState.Error,
            StatusMessage = cli.Message,
            CanSynchronize = cli.Available && snapshot.CanSynchronize,
        });
        AddLog("CLI settings", cli.SourceText, cli.Available ? "Available" : cli.State.ToString(),
            cli.Message, null, "None");
        return cli;
    }

    /// <summary>Resolves the CLI and reads SOLIDWORKS status without touching the PCB or a package.</summary>
    public Task ValidateCliAsync() => RunExclusiveAsync("Validate CLI", async cancellationToken =>
    {
        var cli = _cliResolver?.Resolve(_settings) ?? _cli;
        _cli = cli;
        if (!cli.Available)
        {
            Update(snapshot => snapshot with
            {
                Cli = cli,
                SolidWorks = UnknownSolidWorks(cli.Message),
                State = BridgePanelState.Error,
                StatusMessage = cli.Message,
                CanSynchronize = false,
            });
            AddLog("Validate CLI", cli.SourceText, cli.State.ToString(), cli.Message, null, "None");
            return;
        }

        ApplyBackend(cli);
        var status = await _backend.GetStatusAsync(_settings.AssemblyPath, cancellationToken)
            .ConfigureAwait(true);
        _solidWorksStatus = status;
        var resolvedAssembly = ResolveAssemblyPath(status);
        if (!string.IsNullOrWhiteSpace(resolvedAssembly)
            && !string.Equals(resolvedAssembly, _settings.AssemblyPath, StringComparison.OrdinalIgnoreCase))
        {
            _settings = _settings with { AssemblyPath = resolvedAssembly };
            _persistSettings?.Invoke(_settings);
        }

        var connected = status.Connected;
        var hasAssembly = !string.IsNullOrWhiteSpace(resolvedAssembly);
        Update(snapshot => snapshot with
        {
            Cli = cli,
            SolidWorks = status,
            Settings = _settings,
            State = connected && hasAssembly ? BridgePanelState.Ready : BridgePanelState.NotConnected,
            StatusMessage = !connected
                ? "SOLIDWORKS is not connected: " + status.Message
                : hasAssembly
                    ? "Bridge CLI " + cli.Version + " and SOLIDWORKS are available."
                    : "SOLIDWORKS is connected, but no assembly is selected.",
            CanSynchronize = false,
        });
        AddLog("Validate CLI", cli.Version ?? string.Empty, "Succeeded",
            "CLI " + cli.Version + " from " + cli.SourceText + "; " + status.Message, null, "None");
    });

    /// <summary>Comment kept for the next snapshot; it is persisted with the UI settings.</summary>
    public void UpdateSnapshotComment(string? comment)
    {
        var normalized = BoardSnapshotRevisionStore.NormalizeComment(comment);
        _settings = _settings with { SnapshotComment = normalized };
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
            if (_activeImportCorrelation is not null)
            {
                BridgeImportDiagnostics.Write(
                    BridgeImportDiagnostics.Cancelled,
                    _activeImportCorrelation,
                    "cancelled",
                    "cancelled",
                    "The import operation was cancelled.");
                SetImportStatus(
                    BridgeImportUiState.Cancelled,
                    "Import cancelled. The SOLIDWORKS assembly may need reconciliation.",
                    _activeImportCorrelation,
                    "cancelled",
                    terminal: true);
            }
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
            _acceptApplyProgress = false;
            _cts.Dispose();
            _cts = null;
            Update(snapshot => snapshot with { IsBusy = false, ProgressText = string.Empty });
        }
    }

    private static string DefaultInitialAssemblyPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EcadMcadBridge",
            "Acceptance",
            "BRIDGE-000171",
            "Dev_board_initial.SLDASM");

    private async Task<string> ResolveImportTargetAsync(CancellationToken cancellationToken)
    {
        var status = await _backend.GetStatusAsync(_settings.AssemblyPath, cancellationToken)
            .ConfigureAwait(true);
        _solidWorksStatus = status;
        if (!string.IsNullOrWhiteSpace(status.ActivePath))
            return status.ActivePath;
        if (!string.IsNullOrWhiteSpace(_settings.AssemblyPath))
            return _settings.AssemblyPath;
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EcadMcadBridge",
            "Acceptance",
            "BRIDGE-000171");
        return Path.Combine(directory, "Dev_board_initial.SLDASM");
    }

    private async Task RunInitialImportAsync(
        string assemblyPath,
        string? comment,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var sidecar = Path.ChangeExtension(assemblyPath, ".bridge-sync.json");
        if (File.Exists(assemblyPath) || File.Exists(sidecar))
        {
            throw new BridgeUiException(
                "Initial import refused: the target assembly or its Bridge sidecar already exists.");
        }

        SetImportStatus(
            BridgeImportUiState.Importing,
            "Creating the first Bridge-owned assembly...",
            correlationId,
            "initial-assembly");
        var board = _boardSnapshot;
        if (board is null)
        {
            board = await _board.ReadAsync(cancellationToken).ConfigureAwait(true);
            _boardSnapshot = board;
        }
        if (_boardKey is null)
            RefreshRevisionHistory(board.ProjectName, Path.GetFileName(board.BoardPath));

        Update(snapshot => snapshot with { ProgressText = "Writing the board snapshot..." });
        var export = await _board.ExportAsync(cancellationToken).ConfigureAwait(true);
        if (!export.Success || string.IsNullOrWhiteSpace(export.PackageDirectory))
            throw new BridgeUiException(export.Message);
        _packageDirectory = export.PackageDirectory;
        var read = _snapshotPackages.Read(
            _packageDirectory,
            board.ProjectName,
            Path.GetFileName(board.BoardPath),
            "Completed",
            comment,
            _now());
        if (!read.IsSuccess || read.Draft is null)
            throw new BridgeUiException(read.Message);

        var result = await _backend.InitialImportAsync(
                _packageDirectory,
                assemblyPath,
                cancellationToken,
                stage =>
                {
                    Update(snapshot => snapshot with { ProgressText = "Initial import: " + stage });
                    SetImportStatus(
                        BridgeImportUiState.Importing,
                        "Initial import: " + stage,
                        correlationId,
                        "initial-" + stage);
                })
            .ConfigureAwait(true);
        if (!result.Success)
        {
            var errors = result.Errors.Count == 0
                ? "Initial assembly failed."
                : string.Join("; ", result.Errors);
            throw new BridgeUiException(errors);
        }

        var append = _history.Append(_boardKey!, read.Draft);
        if (!append.IsSuccess || append.Revision is null)
            throw new BridgeUiException(append.Message);
        RefreshRevisionHistory(board.ProjectName, Path.GetFileName(board.BoardPath));
        _settings = _settings with { AssemblyPath = assemblyPath };
        _persistSettings?.Invoke(_settings);
        Update(snapshot => snapshot with
        {
            Settings = _settings,
            ProgressText = string.Empty,
            StatusMessage = "Initial assembly completed.",
            LastExchangeStatus = "Altium → SOLIDWORKS: initial assembly completed",
        });
        AddLog("Initial import", append.Revision.RevisionText, "Completed",
            "Native PCB and component assembly created.", result.ConfirmedSyncId, "None");
        BridgeImportDiagnostics.Write(
            BridgeImportDiagnostics.Completed,
            correlationId,
            "initial-assembly",
            "success",
            "Initial assembly created.");
        SetImportStatus(
            BridgeImportUiState.Completed,
            "Initial assembly completed. Review the result and save/reopen.",
            correlationId,
            "completed",
            terminal: true);
    }

    private async Task<(bool Ok, string Message)> PreflightImportAsync(
        string correlationId,
        CancellationToken cancellationToken)
    {
        if (_cliResolver is not null)
        {
            _cli = _cliResolver.Resolve(_settings);
            if (!_cli.Available)
                return (false, "Bridge CLI is not available: " + _cli.Message);
        }

        if (string.IsNullOrWhiteSpace(_settings.AssemblyPath))
        {
            return (false,
                "No SOLIDWORKS assembly path is selected. Select the target assembly first.");
        }

        try
        {
            var status = await _backend.GetStatusAsync(_settings.AssemblyPath, cancellationToken)
                .ConfigureAwait(true);
            _solidWorksStatus = status;
            Update(snapshot => snapshot with { SolidWorks = status, Cli = _cli });
            if (!status.Connected)
                return (false, "SOLIDWORKS is not connected: " + status.Message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false,
                "SOLIDWORKS preflight failed: " + ex.GetType().Name + ": " + ex.Message);
        }

        return (true, "Preflight passed.");
    }

    private async Task ImportCoreAsync(
        string? comment,
        Func<BridgeImportConfirmation, bool>? confirm,
        CancellationToken cancellationToken,
        string correlationId)
    {
        BridgeImportDiagnostics.Write(
            BridgeImportDiagnostics.PreflightStarted,
            correlationId,
            "preflight",
            "started");
        if (string.IsNullOrWhiteSpace(_settings.AssemblyPath))
        {
            _settings = _settings with { AssemblyPath = DefaultInitialAssemblyPath() };
            _persistSettings?.Invoke(_settings);
            Update(snapshot => snapshot with { Settings = _settings });
        }
        var preflight = await PreflightImportAsync(correlationId, cancellationToken).ConfigureAwait(true);
        if (!preflight.Ok)
        {
            BridgeImportDiagnostics.Write(
                BridgeImportDiagnostics.PreflightFinished,
                correlationId,
                "preflight",
                "blocked",
                preflight.Message);
            SetImportStatus(
                BridgeImportUiState.Blocked,
                preflight.Message,
                correlationId,
                "blocked",
                terminal: true);
            return;
        }

        BridgeImportDiagnostics.Write(
            BridgeImportDiagnostics.PreflightFinished,
            correlationId,
            "preflight",
            "passed");
        var targetAssembly = !string.IsNullOrWhiteSpace(_solidWorksStatus?.ActivePath)
            ? _solidWorksStatus!.ActivePath!
            : _settings.AssemblyPath!;
        if (!string.Equals(targetAssembly, _settings.AssemblyPath, StringComparison.OrdinalIgnoreCase))
        {
            _settings = _settings with { AssemblyPath = targetAssembly };
            _persistSettings?.Invoke(_settings);
            Update(snapshot => snapshot with { Settings = _settings });
        }
        var initialSidecar = Path.ChangeExtension(targetAssembly, ".bridge-sync.json");
        if (!File.Exists(initialSidecar)
            && string.IsNullOrWhiteSpace(_solidWorksStatus?.ActivePath)
            && !File.Exists(targetAssembly))
        {
            if (File.Exists(targetAssembly))
            {
                throw new BridgeUiException(
                    "The selected assembly exists but has no Bridge ownership sidecar. " +
                    "Initial import refuses to overwrite a user assembly.");
            }

            await RunInitialImportAsync(targetAssembly, comment, correlationId, cancellationToken)
                .ConfigureAwait(true);
            return;
        }

        SetImportStatus(
            BridgeImportUiState.Importing,
            "Reading the active PCB and exporting the snapshot...",
            correlationId,
            "importing");
        BridgeImportDiagnostics.Write(
            BridgeImportDiagnostics.ImportStarted,
            correlationId,
            "importing",
            "started");
        BridgeLogger.Write("INFO", "EXCHANGE_IMPORT_START", "direction=altium-to-solidworks");
        if (_boardSnapshot is null)
        {
            Update(snapshot => snapshot with { ProgressText = "Reading the active PCB..." });
            await Task.Yield();
        }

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
        RefreshRevisionHistory(board.ProjectName, Path.GetFileName(board.BoardPath));
        Update(snapshot => snapshot with
        {
            ProjectName = board.ProjectName,
            BoardPath = board.BoardPath,
            Components = BuildComponentRows(board, _preview, _geometryOverrides),
        });

        var assemblyPath = await EnsureAssemblyAsync(cancellationToken).ConfigureAwait(true);

        if (_boardKey is null)
            RefreshRevisionHistory(board.ProjectName, Path.GetFileName(board.BoardPath));
        var latest = _history.Read(_boardKey!).FirstOrDefault();

        // An unchanged board reuses the revision's Exchange Package before any STEP export.
        // The board fingerprint is computed from the live Altium snapshot, so no export is
        // required to decide whether the package is still current.
        var existingPackage = latest is not null
                              && !string.IsNullOrWhiteSpace(board.ContentFingerprint)
                              && string.Equals(latest.ContentFingerprint, board.ContentFingerprint,
                                  StringComparison.OrdinalIgnoreCase)
            ? _history.ResolvePackageDirectory(latest.PackageId.ToString("D"))
            : null;
        if (!string.IsNullOrWhiteSpace(existingPackage)
            && !File.Exists(Path.Combine(existingPackage, "manifest.json")))
            existingPackage = null;

        BridgeSnapshotPackageReadResult read;
        if (!string.IsNullOrWhiteSpace(existingPackage))
        {
            _packageDirectory = existingPackage;
            AddLog("Import", board.ProjectName, "Package reused",
                "The board content is unchanged; the revision package is reused without export.",
                null, "None");
            Update(snapshot => snapshot with { ProgressText = "Reading the existing board snapshot..." });
            read = _snapshotPackages.Read(
                _packageDirectory,
                board.ProjectName,
                Path.GetFileName(board.BoardPath),
                "Completed",
                comment,
                _now());
        }
        else
        {
            Update(snapshot => snapshot with { ProgressText = "Writing the board snapshot..." });
            await Task.Yield();
            var export = await _board.ExportAsync(cancellationToken).ConfigureAwait(true);
            AddLog("Import", board.ProjectName, export.Success ? "Snapshot written" : "Failed",
                export.Message, null, "None");
            if (!export.Success || string.IsNullOrWhiteSpace(export.PackageDirectory))
                throw new BridgeUiException(export.Message);
            _packageDirectory = export.PackageDirectory;
            read = _snapshotPackages.Read(
                _packageDirectory,
                board.ProjectName,
                Path.GetFileName(board.BoardPath),
                "Completed",
                comment,
                _now());
        }

        if (!read.IsSuccess || read.Draft is null)
            throw new BridgeUiException(read.Message);

        // The revision is written only after the operator confirms the transfer, so a cancelled
        // import leaves no phantom snapshot behind. The number shown in the dialog is the revision
        // the append will produce (the store re-checks the fingerprint itself).
        var boardUnchanged = latest is not null
                              && latest.ComponentCount == read.Draft.ComponentCount
                              && string.Equals(latest.ContentFingerprint, read.Draft.ContentFingerprint,
                                  StringComparison.OrdinalIgnoreCase);
        var revisionText = boardUnchanged
            ? latest!.RevisionText
            : "rev " + ((latest?.Revision ?? 0) + 1).ToString(CultureInfo.InvariantCulture);

        // Fallback for callers that do not provide a live board fingerprint: reuse the revision
        // package after the export when the content is still unchanged.
        var reusablePackage = boardUnchanged && string.IsNullOrWhiteSpace(existingPackage)
            ? _history.ResolvePackageDirectory(latest!.PackageId.ToString("D"))
            : null;
        if (!string.IsNullOrWhiteSpace(reusablePackage))
            _packageDirectory = reusablePackage;

        Update(snapshot => snapshot with { ProgressText = "Building the synchronization preview..." });
        var preview = await _backend.GetPreviewAsync(
            _packageDirectory, assemblyPath, Array.Empty<string>(), cancellationToken)
            .ConfigureAwait(true);
        ApplyPreview(preview);
        if (!preview.CanApply)
            throw new BridgeUiException(DescribeImportBlock(preview));

        var plan = BuildImportConfirmation(preview, revisionText, read.Draft, assemblyPath, boardUnchanged);
        if (confirm is not null && !confirm(plan))
        {
            AddLog("Import", revisionText, "Cancelled",
                "Cancelled before any SOLIDWORKS change.", preview.PreviewId, "None");
            Update(snapshot => snapshot with
            {
                State = BridgePanelState.PreviewAvailable,
                StatusMessage = "Import cancelled before any SOLIDWORKS change.",
                LastExchangeStatus = "Altium → SOLIDWORKS: cancelled",
                ProgressText = string.Empty,
            });
            BridgeImportDiagnostics.Write(
                BridgeImportDiagnostics.Cancelled,
                correlationId,
                "cancelled",
                "user-cancelled");
            SetImportStatus(
                BridgeImportUiState.Cancelled,
                "Import cancelled before any SOLIDWORKS change.",
                correlationId,
                "cancelled",
                terminal: true);
            return;
        }

        var append = _history.Append(_boardKey!, read.Draft);
        if (!append.IsSuccess || append.Revision is null)
            throw new BridgeUiException(append.Message);
        RefreshRevisionHistory(board.ProjectName, Path.GetFileName(board.BoardPath));
        BridgeLogger.Write("INFO", append.Created ? "REVISION_CREATED" : "REVISION_REUSED",
            "revision=" + append.Revision.Revision + " fingerprint=" + read.Draft.ContentFingerprint);
        AddLog("Snapshot", append.Revision.RevisionText,
            append.Created ? "Created" : "Unchanged", append.Message, null, "None");

        await SynchronizeCoreAsync(cancellationToken).ConfigureAwait(true);
        if (!_lastSynchronizeSucceeded)
            throw new BridgeUiException("Import did not complete: " + _snapshot.StatusMessage);
        var completedMessage = "Import completed. " + _snapshot.StatusMessage;
        Update(snapshot => snapshot with
        {
            LastExchangeStatus = "Altium → SOLIDWORKS: " + snapshot.StatusMessage,
        });
        BridgeImportDiagnostics.Write(
            BridgeImportDiagnostics.Completed,
            correlationId,
            "completed",
            "success",
            _snapshot.StatusMessage);
        SetImportStatus(
            BridgeImportUiState.Completed,
            completedMessage,
            correlationId,
            "completed",
            terminal: true);
        BridgeLogger.Write("INFO", "EXCHANGE_IMPORT_END", "revision=" + append.Revision.Revision +
            " status=" + _snapshot.State);
    }

    private static string DescribeImportBlock(BridgePreviewData preview)
    {
        const string prefix = "The import is blocked before any SOLIDWORKS change: ";
        var uninitialized = preview.BlockingReasons.Any(item =>
            item.Code.StartsWith("EMB-PREVIEW-007", StringComparison.Ordinal)
            || item.Message.Contains("state file is missing", StringComparison.OrdinalIgnoreCase));
        if (uninitialized)
        {
            return prefix + "the assembly has no Bridge ownership state yet " +
                   "(<assembly>.bridge-sync.json is missing). The direct import updates a " +
                   "Bridge-owned assembly; creating the first assembly through the Bridge pipeline " +
                   "remains a separate step (D-026).";
        }

        var reasons = preview.BlockingReasons
            .Where(item => !string.IsNullOrWhiteSpace(item.Message))
            .Select(item => item.Code + ": " + item.Message)
            .Take(3)
            .ToArray();
        return prefix + preview.Reason +
               (reasons.Length == 0 ? string.Empty : " " + string.Join("; ", reasons));
    }

    private async Task<string> EnsureAssemblyAsync(CancellationToken cancellationToken)
    {
        EnsureBackendAvailable();
        var status = await _backend.GetStatusAsync(_settings.AssemblyPath, cancellationToken)
            .ConfigureAwait(true);
        _solidWorksStatus = status;
        Update(snapshot => snapshot with { SolidWorks = status, Cli = _cli });
        if (!status.Connected)
            throw new BridgeUiException("SOLIDWORKS is not connected: " + status.Message);

        var assemblyPath = ResolveAssemblyPath(status);
        if (string.IsNullOrWhiteSpace(assemblyPath))
            throw new BridgeUiException(
                "Open the target SOLIDWORKS assembly or select the assembly path in the panel.");
        if (!string.Equals(assemblyPath, _settings.AssemblyPath, StringComparison.OrdinalIgnoreCase))
        {
            _settings = _settings with { AssemblyPath = assemblyPath };
            _persistSettings?.Invoke(_settings);
            Update(snapshot => snapshot with { Settings = _settings });
        }

        return assemblyPath;
    }

    private async Task AnalyzeReverseCoreAsync(CancellationToken cancellationToken)
    {
        var assemblyPath = await EnsureAssemblyAsync(cancellationToken).ConfigureAwait(true);
        var latest = _snapshot.CurrentRevision;
        if (latest is null)
            throw new BridgeUiException("No board snapshot exists yet. Run Altium → SOLIDWORKS first.");

        var packageDirectory = _history.ResolvePackageDirectory(latest.PackageId);
        if (packageDirectory is null)
        {
            Update(snapshot => snapshot with
            {
                ReversePreview = new BridgeReversePreview(false, assemblyPath,
                    latest.RevisionText, "Snapshot package is missing.", 0, 0, 0, 0, 0,
                    Array.Empty<BridgeReverseChange>(),
                    new[] { "The Exchange Package of this revision is no longer in the package root." },
                    "Run Altium → SOLIDWORKS to create a snapshot that can be analysed."),
                LastExchangeStatus = "SOLIDWORKS → Altium: snapshot package missing",
            });
            return;
        }

        Update(snapshot => snapshot with { ProgressText = "Comparing the assembly with the snapshot..." });
        var preview = await _backend.GetPreviewAsync(
            packageDirectory, assemblyPath, Array.Empty<string>(), cancellationToken)
            .ConfigureAwait(true);
        ApplyPreview(preview);

        var analysis = BuildReversePreview(preview, assemblyPath, latest, packageDirectory);
        Update(snapshot => snapshot with { ReversePreview = analysis });
        AddLog("Reverse analysis", latest.RevisionText, "Completed", analysis.Summary, preview.PreviewId, "None");
        BridgeLogger.Write("INFO", "REVERSE_PREVIEW",
            "revision=" + latest.Revision + " changed=" + analysis.ChangedInSolidWorks +
            " missing=" + analysis.MissingFromAssembly + " extra=" + analysis.ExtraOccurrences +
            " conflicts=" + analysis.IdentityConflicts);
        Update(snapshot => snapshot with
        {
            LastExchangeStatus = "SOLIDWORKS → Altium: analysis only, nothing written",
            StatusMessage = analysis.Summary,
            ProgressText = string.Empty,
        });
    }

    private BridgeImportConfirmation BuildImportConfirmation(
        BridgePreviewData preview,
        string revisionText,
        BoardSnapshotRevisionDraft draft,
        string assemblyPath,
        bool boardUnchanged)
    {
        var summary = preview.Summary;
        return new BridgeImportConfirmation(
            revisionText,
            BoardSnapshotRevisionStore.NormalizeComment(draft.Comment),
            assemblyPath,
            preview.PackagePath ?? _packageDirectory ?? string.Empty,
            draft.ComponentCount,
            draft.ComponentsWithGeometry,
            summary.Added,
            summary.GeometryChanged,
            summary.Unchanged,
            summary.PlacementChanged,
            summary.Conflict + summary.IdentityUnresolved,
            boardUnchanged);
    }

    private BridgeReversePreview BuildReversePreview(
        BridgePreviewData preview,
        string assemblyPath,
        BridgeRevisionView revision,
        string packageDirectory)
    {
        var inventory = preview.Inventory ?? Array.Empty<BridgeInventoryEntry>();
        var ownership = preview.Ownership ?? Array.Empty<BridgeOwnershipEntry>();
        var inventoryByName = inventory
            .GroupBy(item => item.OccurrenceName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var ownedNames = ownership
            .Select(item => item.OccurrenceName)
            .ToHashSet(StringComparer.Ordinal);

        var changes = new List<BridgeReverseChange>();
        var matched = 0;
        var changed = 0;
        var missing = 0;
        foreach (var owned in ownership)
        {
            if (!inventoryByName.TryGetValue(owned.OccurrenceName, out var live))
            {
                missing++;
                changes.Add(new BridgeReverseChange(
                    owned.Designator, owned.ComponentId ?? "unproven", owned.OccurrenceName,
                    "Removed in SOLIDWORKS", "missing", owned.NativePartFileName));
                continue;
            }

            if (!string.Equals(live.NativePartFileName, owned.NativePartFileName, StringComparison.OrdinalIgnoreCase))
            {
                changed++;
                changes.Add(new BridgeReverseChange(
                    owned.Designator, owned.ComponentId ?? "unproven", owned.OccurrenceName,
                    "Part replaced in SOLIDWORKS", live.NativePartFileName, owned.NativePartFileName));
                continue;
            }

            if (!TransformsEqual(live.Transform, owned.Transform))
            {
                changed++;
                changes.Add(new BridgeReverseChange(
                    owned.Designator, owned.ComponentId ?? "unproven", owned.OccurrenceName,
                    "Placement changed in SOLIDWORKS", live.Transform, owned.Transform));
                continue;
            }

            matched++;
        }

        var extras = inventory.Where(item => !ownedNames.Contains(item.OccurrenceName)).ToArray();
        foreach (var extra in extras)
        {
            changes.Add(new BridgeReverseChange(
                string.Empty, "unproven", extra.OccurrenceName,
                "Occurrence not created by Bridge", extra.NativePartFileName, string.Empty));
        }

        var conflicts = (preview.Components ?? Array.Empty<BridgePreviewComponent>())
            .Count(item => item.Ownership.Contains("unproven", StringComparison.OrdinalIgnoreCase)
                           || string.Equals(item.Classification, "IdentityUnresolved", StringComparison.Ordinal)
                           || string.Equals(item.Classification, "Conflict", StringComparison.Ordinal));
        var extraCount = extras.Length;
        var limitations = new List<string>
        {
            "Applying SOLIDWORKS changes back to the PCB is not implemented: there is no proven " +
            "SOLIDWORKS → Altium placement contract (D-024), so nothing is written to the PCB.",
            "Only occurrences created by Bridge have a proven ECAD identity; other occurrences are " +
            "listed as not created by Bridge.",
        };
        if (!preview.InventoryVerified)
            limitations.Add("The live assembly inventory could not be fully verified: " + preview.InventoryStatus);

        var summary = matched + " matched, " + changed + " changed in SOLIDWORKS, " +
                      missing + " missing from the assembly, " + extraCount + " extra occurrence(s), " +
                      conflicts + " identity conflict(s).";
        return new BridgeReversePreview(
            true,
            assemblyPath,
            revision.RevisionText + " · " + Path.GetFileName(packageDirectory),
            summary,
            matched,
            changed,
            missing,
            extraCount,
            conflicts,
            changes,
            limitations,
            preview.InventoryVerified
                ? "Read-only comparison completed."
                : "Read-only comparison completed with an unverified inventory.");
    }

    private static bool TransformsEqual(string? left, string? right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
            return true;
        var first = ParseTransform(left);
        var second = ParseTransform(right);
        if (first is null || second is null)
            return false;
        for (var index = 0; index < Math.Min(first.Length, second.Length); index++)
        {
            if (Math.Abs(first[index] - second[index]) > 1e-6)
                return false;
        }

        return first.Length == second.Length;
    }

    private static double[]? ParseTransform(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var parts = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var result = new double[parts.Length];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out result[index]))
                return null;
        }

        return result.Length == 0 ? null : result;
    }

    private void RefreshRevisionHistory(string? projectName, string? boardName)
    {
        _boardKey = _history.BoardKey(projectName, boardName);
        IReadOnlyList<BridgeRevisionView> views;
        try
        {
            views = _history.Read(_boardKey)
                .Select(ToView)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            BridgeLogger.Write("WARN", "SNAPSHOT_HISTORY", ex.GetType().Name + ": " + ex.Message);
            views = Array.Empty<BridgeRevisionView>();
        }

        var current = views.FirstOrDefault();
        Update(snapshot => snapshot with { Revisions = views, CurrentRevision = current });
    }

    private static BridgeRevisionView ToView(BoardSnapshotRevision revision) =>
        new(
            revision.Revision,
            revision.SnapshotId.ToString("D"),
            revision.CreatedText,
            revision.Comment,
            revision.ComponentCount,
            revision.ComponentsWithGeometry,
            revision.GeometryStatus,
            revision.ExportStatus,
            revision.PackageId.ToString("D"));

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
        RefreshRevisionHistory(board.ProjectName, Path.GetFileName(board.BoardPath));
        Update(snapshot => snapshot with
        {
            ProjectName = board.ProjectName,
            BoardPath = board.BoardPath,
            Components = BuildComponentRows(board, _preview, _geometryOverrides),
            StatusMessage = "Reading SOLIDWORKS status...",
        });

        EnsureBackendAvailable();
        var status = await _backend.GetStatusAsync(_settings.AssemblyPath, cancellationToken)
            .ConfigureAwait(true);
        _solidWorksStatus = status;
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
            Cli = _cli,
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

    private async Task LoadPreviewCoreAsync(CancellationToken cancellationToken, bool resetExecution = true)
    {
        EnsureBackendAvailable();
        Update(snapshot => snapshot with { ProgressText = "Building the synchronization preview..." });
        var preview = await _backend.GetPreviewAsync(_packageDirectory!, _settings.AssemblyPath!,
            _excludedDesignators.OrderBy(item => item, StringComparer.Ordinal).ToArray(), cancellationToken)
            .ConfigureAwait(true);
        ApplyPreview(preview, resetExecution);
    }

    private void ApplyPreview(BridgePreviewData preview, bool resetExecution = true)
    {
        _preview = preview;
        _excludedDesignators = new HashSet<string>(
            preview.ExcludedDesignators ?? Array.Empty<string>(), StringComparer.Ordinal);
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
            Execution = resetExecution ? Array.Empty<BridgeExecutionStage>() : snapshot.Execution,
            ExecutionResult = resetExecution ? "None" : snapshot.ExecutionResult,
            StatusMessage = preview.CanApply
                ? noChanges ? "Synchronized (NoOp)." : "Preview available. Review the changes before synchronizing."
                : "The preview contains blockers. Synchronization is disabled.",
        });
        AddLog("Refresh Preview", string.Empty, preview.CanApply ? "Succeeded" : "Blocked",
            summaryText + " " + preview.Reason, preview.PreviewId, "None", preview.RawJsonPath);
    }

    private static bool SamePreview(BridgePreviewData? left, BridgePreviewData right)
    {
        if (left is null)
            return false;
        return string.Equals(left.PreviewId, right.PreviewId, StringComparison.Ordinal)
               && string.Equals(left.PlanFingerprint, right.PlanFingerprint, StringComparison.Ordinal)
               && string.Equals(left.PackageFingerprint, right.PackageFingerprint, StringComparison.Ordinal)
               && string.Equals(left.InventoryFingerprint, right.InventoryFingerprint, StringComparison.Ordinal)
               && string.Equals(left.OwnershipFingerprint, right.OwnershipFingerprint, StringComparison.Ordinal);
    }

    private async Task PrepareGeometryCoreAsync(
        IReadOnlyList<string> designators,
        CancellationToken cancellationToken)
    {
        EnsureBackendAvailable();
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
                task.Status is "Failed" or "Invalid" ? "RecoveryRequired" : "None",
                result.RawJsonPath);
        }
        if (failed)
            throw new BridgeUiException("Geometry preparation failed: " +
                                        string.Join("; ", result.Blockers.Take(3)));
    }

    private async Task SynchronizeCoreAsync(CancellationToken cancellationToken)
    {
        _lastSynchronizeSucceeded = false;
        EnsureBackendAvailable();
        if (_preview is null || string.IsNullOrWhiteSpace(_preview.RawJsonPath))
            throw new BridgeUiException("Refresh the preview before synchronizing.");
        if (!_preview.CanApply)
            throw new BridgeUiException("Synchronization is blocked: " + _preview.Reason);
        if (string.IsNullOrWhiteSpace(_settings.AssemblyPath))
            throw new BridgeUiException("Select the SOLIDWORKS assembly path first.");

        Update(snapshot => snapshot with { ProgressText = "Re-checking preview freshness..." });
        var fresh = await _backend.GetPreviewAsync(_packageDirectory!, _settings.AssemblyPath!,
            _excludedDesignators.OrderBy(item => item, StringComparer.Ordinal).ToArray(), cancellationToken)
            .ConfigureAwait(true);
        if (!SamePreview(_preview, fresh))
        {
            ApplyPreview(fresh);
            AddLog("Synchronize", string.Empty, "PreviewChanged",
                "The preview changed since it was reviewed; synchronization was not started.",
                fresh.PreviewId, "None", fresh.RawJsonPath);
            Notify("The preview changed. Review the refreshed plan before synchronizing.");
            return;
        }

        _preview = fresh;
        _acceptApplyProgress = true;
        Update(snapshot => snapshot with
        {
            State = BridgePanelState.Synchronizing,
            StatusMessage = "Synchronizing the assembly...",
            ProgressText = "Applying the change set...",
            Execution = BuildPendingStages(),
            ExecutionResult = "In progress",
        });
        var apply = await _backend.ApplyAsync(_settings.AssemblyPath, _preview.RawJsonPath,
            _excludedDesignators.OrderBy(item => item, StringComparer.Ordinal).ToArray(), cancellationToken,
            OnApplyProgress)
            .ConfigureAwait(true);
        _acceptApplyProgress = false;
        var changeSetId = apply.ExecutionId ?? apply.PreviewId ?? _preview.PreviewId;
        foreach (var action in apply.AppliedActions)
            AddLog("Synchronize", action, "Applied", "Applied by the synchronization service.", changeSetId, "None");
        Update(snapshot => snapshot with
        {
            Execution = BuildExecutionStages(apply),
            ExecutionResult = ExecutionResultText(apply),
        });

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
            _lastSynchronizeSucceeded = true;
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
            _lastSynchronizeSucceeded = true;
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
            await LoadPreviewCoreAsync(cancellationToken, resetExecution: false).ConfigureAwait(true);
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
        EnsureBackendAvailable();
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

    private void SetImportStatus(
        BridgeImportUiState state,
        string message,
        string? correlationId,
        string? stage,
        bool terminal = false)
    {
        var correlation = string.IsNullOrWhiteSpace(correlationId)
            ? _activeImportCorrelation
            : correlationId;
        _activeImportStage = stage;
        DateTimeOffset? completedAt = terminal ? _now() : null;
        Update(snapshot => snapshot with
        {
            StatusMessage = message,
            ImportStatus = new BridgeImportUiStatus(
                state,
                message,
                correlation,
                correlation,
                stage,
                _activeImportStartedAt,
                completedAt),
        });
        if (terminal && !string.IsNullOrWhiteSpace(correlation))
        {
            BridgeImportDiagnostics.Write(
                BridgeImportDiagnostics.ResultDelivered,
                correlation,
                stage ?? state.ToString(),
                state.ToString(),
                message);
        }

        if (terminal)
            _activeImportCorrelation = null;
    }

    /// <summary>Safety net used by the panel when an exception escapes the import task.</summary>
    public void ReportImportUiException(string correlationId, Exception exception)
    {
        _activeImportCorrelation ??= correlationId;
        _activeImportStartedAt ??= _now();
        _activeImportStage = "failed";
        Fail("Import Altium to SOLIDWORKS",
            "Import failed: " + exception.GetType().Name + ": " + exception.Message);
    }

    /// <summary>Makes an exception from any panel command visible instead of only logging it.</summary>
    public void ReportOperationError(string operation, Exception exception) =>
        Fail(operation, exception.GetType().Name + ": " + exception.Message);

    private void Fail(string operation, string message)
    {
        AddLog(operation, string.Empty, "Failed", message, _snapshot.ChangeSetId, "None");
        var importCorrelation = _activeImportCorrelation;
        Update(snapshot => snapshot with
        {
            State = BridgePanelState.Error,
            StatusMessage = message,
            CanSynchronize = false,
            ImportStatus = importCorrelation is null
                ? snapshot.ImportStatus
                : new BridgeImportUiStatus(
                    BridgeImportUiState.Failed,
                    message,
                    importCorrelation,
                    importCorrelation,
                    "failed",
                    _activeImportStartedAt,
                    _now()),
        });
        if (!string.IsNullOrWhiteSpace(importCorrelation))
        {
            BridgeImportDiagnostics.Write(
                BridgeImportDiagnostics.Failed,
                importCorrelation,
                "failed",
                "error",
                message);
            BridgeImportDiagnostics.Write(
                BridgeImportDiagnostics.ResultDelivered,
                importCorrelation,
                "failed",
                BridgeImportUiState.Failed.ToString(),
                message);
        }

        _activeImportCorrelation = null;
        Notify(message);
    }

    private void AddLog(
        string operation,
        string component,
        string result,
        string message,
        string? changeSetId,
        string recoveryState,
        string? reportPath = null)
    {
        _log.Insert(0, new BridgeOperationLogEntry(
            _now(), operation, component, result, message, changeSetId, recoveryState, reportPath));
        if (_log.Count > 200)
            _log.RemoveAt(_log.Count - 1);
        Update(snapshot => snapshot with { Log = _log.ToArray() });
    }

    private void Update(Func<BridgePanelSnapshot, BridgePanelSnapshot> change)
    {
        var next = change(_snapshot);
        next = next with
        {
            FilteredComponents = ApplyFilter(next.Components, next.Filter),
            UnpreparedGeometry = next.Components
                .Where(item => item.Geometry is BridgeGeometryStatus.NotPrepared
                    or BridgeGeometryStatus.Missing
                    or BridgeGeometryStatus.Invalid
                    or BridgeGeometryStatus.Stale
                    or BridgeGeometryStatus.Failed)
                .ToArray(),
            Assembly = BuildAssemblyOverview(_preview, _solidWorksStatus, _settings.AssemblyPath),
            Readiness = ComputeReadiness(next),
        };
        _snapshot = next;
        Changed?.Invoke(this, next);
    }

    private void EnsureBackendAvailable()
    {
        if (_cliResolver is null)
            return;

        _cli = _cliResolver.Resolve(_settings);
        if (!_cli.Available)
        {
            Update(snapshot => snapshot with
            {
                Cli = _cli,
                SolidWorks = UnknownSolidWorks(_cli.Message),
                State = BridgePanelState.Error,
                StatusMessage = _cli.Message,
                CanSynchronize = false,
            });
            throw new BridgeUiException(_cli.Message);
        }

        ApplyBackend(_cli);
    }

    private void ApplyBackend(BridgeCliStatus cli)
    {
        if (_backendFactory is null || string.IsNullOrWhiteSpace(cli.ExecutablePath))
            return;
        if (string.Equals(_backendExecutable, cli.ExecutablePath, StringComparison.OrdinalIgnoreCase))
            return;
        _backend = _backendFactory.Create(cli.ExecutablePath);
        _backendExecutable = cli.ExecutablePath;
    }

    private static BridgeSolidWorksStatus UnknownSolidWorks(string reason) =>
        new(false, reason, null, null, null, null, null, null, null, null, Checked: false);

    private static BridgeReadiness ComputeReadiness(BridgePanelSnapshot snapshot)
    {
        if (snapshot.IsBusy)
            return BridgeReadiness.Busy;
        var cli = snapshot.Cli ?? BridgeCliStatus.Unknown;
        if (!cli.Available)
            return BridgeReadiness.Blocked;
        if (!snapshot.SolidWorks.Checked || !snapshot.SolidWorks.Connected)
            return BridgeReadiness.Blocked;
        return snapshot.State is BridgePanelState.Error
            or BridgePanelState.RecoveryRequired
            or BridgePanelState.NotConnected
            or BridgePanelState.ChangesDetected
            ? BridgeReadiness.Blocked
            : BridgeReadiness.Ready;
    }

    private void Notify(string message) => Message?.Invoke(this, message);

    private static string? ResolveAssemblyPath(BridgeSolidWorksStatus status)
    {
        // The active SOLIDWORKS assembly is the operator's actual selection and must win over a
        // stale path persisted from an earlier session. A settings path is only a fallback when
        // no assembly is active (for example while diagnosing a closed assembly).
        if (string.Equals(status.ActiveType, "assembly", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(status.ActivePath))
            return status.ActivePath;
        if (!string.IsNullOrWhiteSpace(status.AssemblyPath))
            return status.AssemblyPath;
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
            var identityConflict = string.IsNullOrWhiteSpace(component.ComponentId)
                                  || previewRows.Any(item =>
                                      item.Ownership.Contains("unproven", StringComparison.OrdinalIgnoreCase))
                                  || string.Equals(decision?.Classification, "IdentityUnresolved",
                                      StringComparison.Ordinal)
                                  || string.Equals(decision?.Classification, "Conflict", StringComparison.Ordinal)
                                  || string.Equals(decision?.Action, "Conflict", StringComparison.Ordinal);
            var missing = previewRows.Any(item =>
                string.Equals(item.Geometry, "absent", StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.PackageState, "absent", StringComparison.OrdinalIgnoreCase));
            var syncStatus = ClassifySyncStatus(preview, previewRows, decision, identityConflict, missing);
            var isChanged = syncStatus is BridgeComponentSyncStatus.Added
                or BridgeComponentSyncStatus.Changed
                or BridgeComponentSyncStatus.Removed
                or BridgeComponentSyncStatus.PlacementChanged;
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
                isChanged,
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
        if (preview.ExcludedDesignators is not null
            && preview.ExcludedDesignators.Contains(rows[0].Designator, StringComparer.Ordinal))
            return BridgeComponentSyncStatus.Excluded;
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
        var excluded = new HashSet<string>(
            preview.ExcludedDesignators ?? Array.Empty<string>(), StringComparer.Ordinal);
        foreach (var component in preview.Components)
        {
            var decision = preview.Decisions.FirstOrDefault(item =>
                string.Equals(item.ComponentId, component.ComponentId, StringComparison.Ordinal)
                && item.BodyOrdinal == component.BodyOrdinal);
            var group = ClassifyChangeGroup(component, decision);
            var isExcluded = !string.IsNullOrWhiteSpace(component.Designator)
                             && excluded.Contains(component.Designator);
            var reason = component.Reasons.Count > 0
                ? string.Join("; ", component.Reasons)
                : decision?.Evidence ?? decision?.ReasonCode ?? component.ReasonCode ?? string.Empty;
            if (isExcluded)
                reason = "Excluded by operator. " + reason;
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
                    || string.Equals(decision?.Action, "Block", StringComparison.Ordinal),
                isExcluded));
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

    private static BridgeAssemblyOverview BuildAssemblyOverview(
        BridgePreviewData? preview,
        BridgeSolidWorksStatus? status,
        string? configuredAssemblyPath)
    {
        var assemblyPath = preview?.AssemblyPath
                           ?? status?.AssemblyPath
                           ?? configuredAssemblyPath
                           ?? string.Empty;
        var inventory = preview?.Inventory ?? Array.Empty<BridgeInventoryEntry>();
        var ownership = preview?.Ownership ?? Array.Empty<BridgeOwnershipEntry>();
        var ownershipByName = ownership
            .Where(item => !string.IsNullOrWhiteSpace(item.OccurrenceName))
            .GroupBy(item => item.OccurrenceName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var inventoryNames = inventory
            .Select(item => item.OccurrenceName)
            .ToHashSet(StringComparer.Ordinal);
        var ownedNames = ownership
            .Select(item => item.OccurrenceName)
            .ToHashSet(StringComparer.Ordinal);
        var suppressedByName = (preview?.Components ?? Array.Empty<BridgePreviewComponent>())
            .Where(item => item.Suppressed is not null)
            .GroupBy(item => item.OccurrenceName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Suppressed!.Value,
                StringComparer.Ordinal);
        var rows = inventory.Select(item =>
        {
            ownershipByName.TryGetValue(item.OccurrenceName, out var owned);
            var identity = owned?.ComponentId is { Length: > 0 } componentId
                ? componentId + "/" + (owned.BodyOrdinal?.ToString(CultureInfo.InvariantCulture) ?? "?")
                : "unproven";
            var state = owned is null
                ? "extra occurrence (no ECAD identity)"
                : string.Equals(owned.OccurrenceName, item.OccurrenceName, StringComparison.Ordinal)
                    ? "mapped"
                    : "identity mismatch";
            return new BridgeAssemblyRow(
                item.OccurrenceName,
                item.NativePartFileName,
                ShortTransform(item.Transform),
                item.IsFixed,
                suppressedByName.GetValueOrDefault(item.OccurrenceName),
                identity,
                state);
        }).ToArray();
        var missing = ownership
            .Where(item => !inventoryNames.Contains(item.OccurrenceName))
            .Select(item => item.Designator + " / " + (item.ComponentId ?? "unproven"))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var extra = inventory
            .Where(item => !ownedNames.Contains(item.OccurrenceName))
            .Select(item => item.OccurrenceName)
            .ToArray();
        var conflicts = (preview?.Components ?? Array.Empty<BridgePreviewComponent>())
            .Where(item => item.Ownership.Contains("unproven", StringComparison.OrdinalIgnoreCase)
                           || string.Equals(item.Classification, "IdentityUnresolved", StringComparison.Ordinal)
                           || string.Equals(item.Classification, "Conflict", StringComparison.Ordinal))
            .Select(item => item.Designator + " / " + (item.ComponentId ?? "unproven"))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return new BridgeAssemblyOverview(
            assemblyPath,
            inventory.Count,
            ownership.Count,
            rows,
            missing,
            extra,
            conflicts,
            preview is null ? "not checked" : preview.InventoryVerified ? "verified" : "unverified",
            status?.Verification ?? "not checked");
    }

    private void OnApplyProgress(BridgeApplyProgress progress)
    {
        if (_uiContext is not null && SynchronizationContext.Current != _uiContext)
        {
            _uiContext.Post(_ => ApplyProgress(progress), null);
            return;
        }

        ApplyProgress(progress);
    }

    private void ApplyProgress(BridgeApplyProgress progress)
    {
        if (!_acceptApplyProgress)
            return;
        var stages = (_snapshot.Execution.Count == StageNames.Length
            ? _snapshot.Execution
            : BuildPendingStages()).ToArray();
        var target = progress.Stage switch
        {
            "preflight" or "preflight-completed" or "blocked" => 0,
            "geometry-preparation" or "geometry-preparation-completed" => 1,
            "assembly-change" => 2,
            "assembly-changes" => 3,
            "verification" => 4,
            "save-reopen" => 5,
            "final" => 6,
            _ => -1,
        };
        if (target >= 0)
        {
            for (var index = 0; index < target; index++)
            {
                if (stages[index].Status is BridgeExecutionStageStatus.Pending
                    or BridgeExecutionStageStatus.Running)
                {
                    stages[index] = stages[index] with
                    {
                        Status = BridgeExecutionStageStatus.Passed,
                        Summary = "Completed",
                    };
                }
            }

            var status = progress.Stage switch
            {
                "preflight-completed" or "geometry-preparation-completed" => BridgeExecutionStageStatus.Passed,
                "blocked" => BridgeExecutionStageStatus.Blocked,
                "final" => BridgeExecutionStageStatus.Passed,
                _ => BridgeExecutionStageStatus.Running,
            };
            if (progress.Stage == "assembly-changes")
            {
                if (stages[2].Status is BridgeExecutionStageStatus.Pending)
                    stages[2] = stages[2] with { Status = BridgeExecutionStageStatus.Running };
            }

            stages[target] = stages[target] with
            {
                Status = status,
                Summary = progress.Message ?? stages[target].Summary,
            };
        }

        var text = progress.Stage switch
        {
            "preflight" => "Preflight...",
            "preflight-completed" => "Preflight passed. Preparing geometry...",
            "geometry-preparation" => "Preparing geometry...",
            "geometry-preparation-completed" => "Geometry prepared. Applying assembly changes...",
            "assembly-change" => "Assembly changes " + progress.Completed + "/" + progress.Total +
                                 (string.IsNullOrWhiteSpace(progress.ComponentId)
                                     ? string.Empty
                                     : " — " + progress.ComponentId) +
                                 " (" + Math.Max(0, progress.Total - progress.Completed) + " remaining)",
            "assembly-changes" => "Applying assembly changes...",
            "verification" => "Verifying the assembly...",
            "save-reopen" => "Verifying after Save/Reopen...",
            "final" => "Finalizing...",
            "blocked" => "Preflight blocked: " + progress.Message,
            _ => progress.Message ?? "In progress...",
        };
        Update(snapshot => snapshot with
        {
            Execution = stages,
            ExecutionResult = "In progress",
            ProgressText = text,
            StatusMessage = text,
        });
    }

    private static IReadOnlyList<BridgeExecutionStage> BuildPendingStages() =>
        StageNames.Select((name, index) => new BridgeExecutionStage(
            name,
            index == 0 ? "Running" : "Pending",
            index == 0 ? BridgeExecutionStageStatus.Running : BridgeExecutionStageStatus.Pending))
        .ToArray();

    private static IReadOnlyList<BridgeExecutionStage> BuildExecutionStages(BridgeApplyData apply)
    {
        var status = apply.Status;
        var rejected = status.Contains("Rejected", StringComparison.OrdinalIgnoreCase)
                       || status.Contains("Blocked", StringComparison.OrdinalIgnoreCase);
        var preparationFailed = status.Contains("ImportFailed", StringComparison.OrdinalIgnoreCase)
                                || status.Contains("Preparation", StringComparison.OrdinalIgnoreCase)
                                || apply.Reason?.Contains("prepar", StringComparison.OrdinalIgnoreCase) == true;
        var replaced = apply.AppliedActions.Count(item =>
            item.Contains("Replace", StringComparison.OrdinalIgnoreCase));
        var added = apply.AppliedActions.Count(item =>
            item.Contains("Add", StringComparison.OrdinalIgnoreCase));
        var mutations = replaced + added;
        var recovery = status.Contains("Recovery", StringComparison.OrdinalIgnoreCase)
                       || status.Contains("Uncertain", StringComparison.OrdinalIgnoreCase);
        var verified = apply.Verified;
        var final = ExecutionResultText(apply);
        return new[]
        {
            new BridgeExecutionStage("Preflight", rejected ? "Blocked" : "Passed",
                rejected ? BridgeExecutionStageStatus.Blocked : BridgeExecutionStageStatus.Passed),
            new BridgeExecutionStage("Geometry preparation",
                preparationFailed ? "Failed" : rejected ? "Not run" : "Passed",
                preparationFailed ? BridgeExecutionStageStatus.Failed
                    : rejected ? BridgeExecutionStageStatus.Skipped
                    : BridgeExecutionStageStatus.Passed),
            new BridgeExecutionStage("Part import/update",
                mutations == 0 ? "No mutations" : replaced + " replaced, " + added + " added",
                mutations > 0 ? BridgeExecutionStageStatus.Passed
                    : preparationFailed ? BridgeExecutionStageStatus.Failed
                    : BridgeExecutionStageStatus.Skipped),
            new BridgeExecutionStage("Assembly changes",
                mutations == 0 ? "No assembly mutation" : mutations + " operation(s) applied",
                mutations > 0 ? BridgeExecutionStageStatus.Passed
                    : rejected ? BridgeExecutionStageStatus.Blocked
                    : BridgeExecutionStageStatus.NoOp),
            new BridgeExecutionStage("Verification",
                verified ? "Verified" : recovery ? "Recovery required" : "Not verified",
                verified ? BridgeExecutionStageStatus.Passed
                    : recovery ? BridgeExecutionStageStatus.RecoveryRequired
                    : BridgeExecutionStageStatus.Failed),
            new BridgeExecutionStage("Save/Reopen verification",
                verified ? "Verified after reopen" : recovery ? "Recovery required" : "Not verified",
                verified ? BridgeExecutionStageStatus.Passed
                    : recovery ? BridgeExecutionStageStatus.RecoveryRequired
                    : BridgeExecutionStageStatus.Failed),
            new BridgeExecutionStage("Final result", final,
                final switch
                {
                    "Passed" => BridgeExecutionStageStatus.Passed,
                    "NoOp" => BridgeExecutionStageStatus.NoOp,
                    "Partial" => BridgeExecutionStageStatus.Partial,
                    "RecoveryRequired" => BridgeExecutionStageStatus.RecoveryRequired,
                    _ => BridgeExecutionStageStatus.Failed,
                }),
        };
    }

    private static string ExecutionResultText(BridgeApplyData apply)
    {
        if (apply.Verified)
            return apply.Status.Contains("NoOp", StringComparison.OrdinalIgnoreCase) ? "NoOp" : "Passed";
        if (apply.Status.Contains("NoOp", StringComparison.OrdinalIgnoreCase))
            return "NoOp";
        if (apply.Status.Contains("Recovery", StringComparison.OrdinalIgnoreCase)
            || apply.Status.Contains("Uncertain", StringComparison.OrdinalIgnoreCase))
            return "RecoveryRequired";
        if (apply.Status.Contains("Rejected", StringComparison.OrdinalIgnoreCase)
            || apply.Status.Contains("Blocked", StringComparison.OrdinalIgnoreCase))
            return "Failed";
        return apply.AppliedActions.Count > 0 ? "Partial" : "Failed";
    }

    private static readonly string[] StageNames =
    {
        "Preflight",
        "Geometry preparation",
        "Part import/update",
        "Assembly changes",
        "Verification",
        "Save/Reopen verification",
        "Final result",
    };

    private static string BuildDetails(
        BridgeBoardComponent component,
        IReadOnlyList<BridgePreviewComponent> rows,
        BridgePreviewDecision? decision)
    {
        var lines = new List<string>
        {
            "ECAD",
            "  Designator: " + component.Designator,
            "  Component ID: " + (string.IsNullOrWhiteSpace(component.ComponentId)
                ? "unresolved (no confirmed ComponentId)"
                : component.ComponentId),
            "  Footprint: " + component.Footprint,
            "  Side: " + component.Side,
            "  X: " + Format(component.XMm) + " mm",
            "  Y: " + Format(component.YMm) + " mm",
            "  Rotation: " + (component.RotationDeg is null
                ? "unknown"
                : component.RotationDeg.Value.ToString("0.###", CultureInfo.InvariantCulture) + " deg"),
            "  SourceUniqueId: " + component.SourceUniqueId,
            "  Comment: " + component.Comment,
            string.Empty,
            "GEOMETRY",
        };

        if (rows.Count == 0)
        {
            lines.Add("  State: not present in the current preview/package.");
            lines.Add("  STEP artifact: not reported.");
        }
        else
        {
            foreach (var row in rows)
            {
                lines.Add("  Body " + (row.BodyOrdinal?.ToString(CultureInfo.InvariantCulture) ?? "?") +
                          ": " + (row.Geometry.Length == 0 ? "unknown" : row.Geometry));
                lines.Add("    STEP artifact: " + (row.AssetPath ?? "not reported"));
                lines.Add("    SHA-256: " + (row.AssetSha256 ?? "not reported"));
                lines.Add("    Body count: " + (row.BodyCount?.ToString(CultureInfo.InvariantCulture) ?? "not reported"));
                lines.Add("    Bounding box: not reported by the preview service");
            }
        }

        lines.Add(string.Empty);
        lines.Add("SOLIDWORKS");
        if (rows.Count == 0)
        {
            lines.Add("  Occurrence: not synchronized.");
        }
        else
        {
            foreach (var row in rows)
            {
                lines.Add("  Occurrence: " + row.OccurrenceName);
                lines.Add("    Part: " + (row.CurrentPart ?? "not reported"));
                lines.Add("    Transform: " + (row.CurrentTransform ?? "not reported"));
                lines.Add("    Geometry fingerprint: " + (row.GeometryFingerprint ?? "not reported"));
                lines.Add("    Placement fingerprint: " + (row.PlacementFingerprint ?? "not reported"));
                lines.Add("    Suppression: " + (row.Suppressed is null
                    ? "not reported"
                    : row.Suppressed.Value ? "suppressed" : "not suppressed"));
                lines.Add("    Ownership: " + (row.Ownership.Length == 0 ? "unknown" : row.Ownership));
            }
        }

        lines.Add(string.Empty);
        lines.Add("SYNCHRONIZATION");
        if (decision is null)
        {
            lines.Add("  Previous status: not available");
            lines.Add("  Detected change: " + (rows.Count == 0 ? "not in preview" : "no planner decision"));
            lines.Add("  Available operations: refresh preview");
        }
        else
        {
            lines.Add("  Previous status: " + decision.Classification);
            lines.Add("  Action: " + decision.Action);
            lines.Add("  Reason code: " + decision.ReasonCode);
            lines.Add("  Reason: " + decision.Evidence);
            lines.Add("  Mutates assembly: " + (decision.MutatesAssembly ? "yes" : "no"));
        }

        foreach (var row in rows)
        {
            foreach (var reason in row.Reasons)
                lines.Add("  Reason: " + reason);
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
        BridgeComponentSyncStatus.Excluded => "Excluded",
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
