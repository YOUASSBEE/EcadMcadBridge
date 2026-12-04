using System.Globalization;
using System.Text.RegularExpressions;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Assemblies;

public sealed record InitialAssemblyResult(
    bool Success,
    string AssemblyPath,
    string SideCarPath,
    string? ConfirmedSyncId,
    int Components,
    int BoardOccurrences,
    int IdentityCount,
    IReadOnlyList<SolidWorksDiagnostic> Diagnostics)
{
    public IReadOnlyList<SolidWorksDiagnostic> Errors =>
        Diagnostics.Where(item => item.Severity == SolidWorksDiagnosticSeverity.Error).ToArray();
}

/// <summary>
/// Creates the first Bridge-owned assembly from the package: native PCB, all supported
/// component occurrences, BRIDGE-000168 placement, GetID identities and initial history.
/// It never uses ReplaceReference and never activates Bottom placement.
/// </summary>
public sealed class InitialAssemblyService
{
    private readonly ISldWorks _solidWorks;

    public InitialAssemblyService(ISldWorks solidWorks)
    {
        _solidWorks = solidWorks ?? throw new ArgumentNullException(nameof(solidWorks));
    }

    public InitialAssemblyResult Create(
        string templatePath,
        string assemblyPath,
        string packageDirectory,
        PackageReadResult package,
        SolidWorksImportPlan importPlan,
        SolidWorksPlacementPlan placementPlan,
        string nativeDirectory,
        Action<string>? progress = null)
    {
        var diagnostics = new List<SolidWorksDiagnostic>();
        var path = Path.GetFullPath(assemblyPath);
        if (string.IsNullOrWhiteSpace(templatePath))
        {
            templatePath = _solidWorks.GetUserPreferenceStringValue(
                (int)swUserPreferenceStringValue_e.swDefaultTemplateAssembly);
        }
        if (string.IsNullOrWhiteSpace(templatePath) || !File.Exists(templatePath))
        {
            diagnostics.Add(Error("SW-INIT-002", "The SOLIDWORKS assembly template is missing."));
            return Failure(path, "The SOLIDWORKS assembly template is missing.", diagnostics);
        }
        if (package.Snapshot is null || package.BoardModel is null)
        {
            return Failure(path, "Package snapshot or board model is missing.", diagnostics);
        }

        if (!placementPlan.IsValid)
        {
            diagnostics.Add(Error("SW-INIT-001", "The placement plan is not valid."));
            return Failure(path, "The placement plan is not valid.", diagnostics);
        }

        var color = TryReadBoardColor(packageDirectory, package.BoardModel, diagnostics);
        if (color is null)
            return Failure(path, "The package board color could not be read.", diagnostics);

        progress?.Invoke("native-pcb");
        var nativePcbPath = Path.Combine(nativeDirectory, "native-pcb.SLDPRT");
        var pcb = new NativePcbBuilder(_solidWorks).Build(package.Snapshot, nativePcbPath, color.Value);
        diagnostics.AddRange(pcb.Diagnostics);
        if (!pcb.Success)
            return Failure(path, "Native PCB build failed.", diagnostics);

        progress?.Invoke("import-components");
        var componentPlan = importPlan with { BoardAsset = null };
        var import = new SolidWorksImportService(_solidWorks).Import(componentPlan);
        diagnostics.AddRange(import.Diagnostics);
        if (!import.IsComplete || import.BodyParts.Count == 0)
            return Failure(path, "Component asset import failed.", diagnostics);

        var occurrences = placementPlan.Requests
            .Select(request => new SolidWorksPlacedOccurrence(
                request.ComponentId,
                request.Designator,
                request.BodyOrdinal,
                request.NativePartPath,
                request.Transform))
            .ToArray();
        if (occurrences.Length == 0)
            return Failure(path, "The placement plan contains no Top occurrences.", diagnostics);

        var boardTop = (package.Snapshot.Properties.Thickness.Mm ?? 0) / 2.0;
        var boardTransform = Matrix4x4D.CreateTranslation(0, 0, boardTop - pcb.MaxZ);
        var board = new SolidWorksPlacedBoardOccurrence(nativePcbPath, boardTransform);

        progress?.Invoke("create-assembly");
        var placed = new SolidWorksPlacedAssemblyService(_solidWorks).Create(
            templatePath,
            path,
            occurrences,
            board);
        diagnostics.AddRange(placed.Diagnostics);
        if (!placed.Saved || !placed.Reopened || !placed.TransformsVerified || placed.BoardOccurrence is null)
            return Failure(path, "Initial assembly creation failed.", diagnostics);

        progress?.Invoke("identity");
        var identity = BuildIdentity(path, package, occurrences, board, placed, diagnostics);
        if (identity is null)
            return Failure(path, "Initial identity verification failed.", diagnostics);

        progress?.Invoke("sidecar");
        var sideCarPath = BridgeAssemblyState.SidePathFor(path);
        var syncId = Guid.NewGuid().ToString("D");
        var empty = new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null);
        var inventory = identity.Value.Inventory;
        var changes = BridgeSyncChangeDetector.Detect(empty, inventory);
        var entry = BridgeSyncHistory.Create(
            package.Manifest?.PackageId,
            null,
            empty,
            changes,
            DateTimeOffset.UtcNow) with
        {
            SyncId = syncId,
            Status = BridgeSyncStatus.Verified,
            ResultStatus = "initial-assembly",
            Verified = true,
            After = inventory,
        };
        var identities = identity.Value.Identities
            .Select(item => item with { BridgeSyncId = syncId })
            .ToArray();
        var state = new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            Path.GetFileName(path),
            inventory.Entities,
            inventory.Board)
        {
            History = new[] { entry },
            ConfirmedSyncId = syncId,
            ConfirmedPackageId = package.Manifest?.PackageId,
            Identities = identities,
        };
        BridgeAssemblyStateStore.Write(sideCarPath, state);

        return new InitialAssemblyResult(
            true,
            path,
            sideCarPath,
            syncId,
            inventory.Entities.Count,
            inventory.Board is null ? 0 : 1,
            identities.Length,
            diagnostics);
    }

    private (BridgeSyncInventory Inventory, BridgeOccurrenceIdentity[] Identities)? BuildIdentity(
        string assemblyPath,
        PackageReadResult package,
        IReadOnlyList<SolidWorksPlacedOccurrence> occurrences,
        SolidWorksPlacedBoardOccurrence board,
        SolidWorksPlacedAssemblyResult placed,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var errors = 0;
        var warnings = 0;
        var document = _solidWorks.OpenDoc6(
            assemblyPath,
            (int)swDocumentTypes_e.swDocASSEMBLY,
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
            string.Empty, ref errors, ref warnings) as ModelDoc2;
        if (document is not AssemblyDoc assembly || errors != 0)
        {
            diagnostics.Add(Error("SW-INIT-020", "The saved assembly could not be reopened."));
            return null;
        }

        try
        {
            var live = (assembly.GetComponents(true) as object[] ?? Array.Empty<object>())
                .OfType<Component2>()
                .Where(component => component.GetID() > 0)
                .GroupBy(component => component.Name2 ?? component.Name ?? string.Empty, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            var entities = new List<BridgeAssemblyEntity>();
            var identities = new List<BridgeOccurrenceIdentity>();
            var seen = new HashSet<int>();
            foreach (var request in occurrences)
            {
                var name = SolidWorksAssemblySyncPlanner.BuildOccurrenceName(request.ComponentId, request.BodyOrdinal);
                if (!live.TryGetValue(name, out var component))
                {
                    diagnostics.Add(Error("SW-INIT-021", "Occurrence is missing after reopen: " + name));
                    return null;
                }

                var id = component.GetID();
                if (!seen.Add(id))
                {
                    diagnostics.Add(Error("SW-INIT-022", "Duplicate GetID after reopen: " + id.ToString(CultureInfo.InvariantCulture)));
                    return null;
                }

                var partFile = Path.GetFileName(request.NativePartPath);
                entities.Add(new BridgeAssemblyEntity(
                    request.ComponentId,
                    request.BodyOrdinal,
                    request.Designator,
                    name,
                    partFile,
                    request.RequestedTransform,
                    BridgeAssemblyEntityStatus.Active));
                identities.Add(new BridgeOccurrenceIdentity(
                    id,
                    name,
                    request.ComponentId,
                    request.BodyOrdinal,
                    string.Empty,
                    partFile));
            }

            var boardName = placed.BoardOccurrence?.OccurrenceName ?? "BRIDGE-BOARD";
            if (!live.TryGetValue(boardName, out var boardComponent))
            {
                diagnostics.Add(Error("SW-INIT-023", "Board occurrence is missing after reopen: " + boardName));
                return null;
            }

            var boardId = boardComponent.GetID();
            if (!seen.Add(boardId))
            {
                diagnostics.Add(Error("SW-INIT-024", "Board GetID duplicates a component GetID."));
                return null;
            }

            var boardEntity = new BridgeAssemblyBoardEntity(
                boardName,
                Path.GetFileName(board.NativePartPath),
                board.RequestedTransform);
            identities.Add(new BridgeOccurrenceIdentity(
                boardId,
                boardName,
                "board",
                0,
                string.Empty,
                boardEntity.NativePartFileName));
            if (entities.Count != occurrences.Count)
            {
                diagnostics.Add(Error("SW-INIT-025", "Not all requested occurrences were verified."));
                return null;
            }

            return (new BridgeSyncInventory(entities, boardEntity), identities.ToArray());
        }
        finally
        {
            try { _solidWorks.CloseDoc(document.GetTitle()); } catch { }
        }
    }

    private static (double R, double G, double B)? TryReadBoardColor(
        string packageDirectory,
        BoardModelDescriptor boardModel,
        List<SolidWorksDiagnostic> diagnostics)
    {
        try
        {
            var path = Path.Combine(packageDirectory, boardModel.AssetPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                diagnostics.Add(Error("SW-INIT-010", "Board STEP asset is missing."));
                return null;
            }

            var text = File.ReadAllText(path);
            var match = Regex.Match(
                text,
                @"COLOUR_RGB\s*\(\s*'[^']*'\s*,\s*([0-9eE+.\-]+)\s*,\s*([0-9eE+.\-]+)\s*,\s*([0-9eE+.\-]+)\s*\)",
                RegexOptions.CultureInvariant);
            if (!match.Success
                || !double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var r)
                || !double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var g)
                || !double.TryParse(match.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
            {
                diagnostics.Add(Error("SW-INIT-011", "Board STEP does not contain a readable COLOUR_RGB."));
                return null;
            }

            return (r, g, b);
        }
        catch (Exception ex)
        {
            diagnostics.Add(Error("SW-INIT-012", "Board color read failed: " + ex.GetType().Name + "."));
            return null;
        }
    }

    private static InitialAssemblyResult Failure(
        string path,
        string message,
        List<SolidWorksDiagnostic> diagnostics)
    {
        diagnostics.Add(Error("SW-INIT-000", message));
        return new InitialAssemblyResult(false, path, BridgeAssemblyState.SidePathFor(path), null, 0, 0, 0, diagnostics);
    }

    private static SolidWorksDiagnostic Error(string code, string message) =>
        new(code, SolidWorksDiagnosticSeverity.Error, "initial-assembly", message);
}
