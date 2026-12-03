using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using EcadMcadBridge.Core.Diagnostics;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Importing;

namespace EcadMcadBridge.SolidWorks.Placement;

/// <summary>
/// Converts a validated Exchange Package into deterministic Top/Top placement requests.
/// Unsupported metadata never becomes a zero transform; it becomes an explicit diagnostic.
/// </summary>
public static class SolidWorksPlacementRequestBuilder
{
    private const double ModelRotationToleranceDeg = 1e-6;
    private const int DefaultMaxComponents = 20;

    public static SolidWorksPlacementPlan Build(
        PackageReadResult package,
        SolidWorksImportPlan importPlan,
        IReadOnlyCollection<string>? designators = null,
        int maxComponents = DefaultMaxComponents,
        FootprintCalibrationCatalog? calibrationCatalog = null,
        bool enableBottomPlacement = false)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(importPlan);

        var diagnostics = new List<SolidWorksDiagnostic>();
        var requests = new List<SolidWorksPlacementRequest>();
        var unsupported = 0;

        if (!package.IsSuccess || package.Snapshot is null || package.Models is null)
        {
            diagnostics.Add(Error(
                "SW-PLC-001",
                "package",
                "Exchange Package with a snapshot and model catalog is required."));
            return Empty(diagnostics, designators, unsupported, Vector2Mm.Zero);
        }

        var snapshot = package.Snapshot;
        if (!BoardOutlineBounds.TryCompute(snapshot.Outline, out var bounds, out var outlineError))
        {
            diagnostics.Add(Error(
                "SW-PLC-021",
                "board.outline",
                "A valid Outer contour is required for board-origin placement: " + outlineError));
            return Empty(diagnostics, designators, unsupported, Vector2Mm.Zero);
        }

        var boardOrigin = new Vector2Mm(bounds.MinX, bounds.MinY);
        var snapshotComponents = snapshot.Components
            .GroupBy(component => component.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var catalogComponents = package.Models.Components
            .GroupBy(component => component.ComponentId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var assets = importPlan.Assets
            .GroupBy(asset => asset.AssetPath, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var importReferences = new HashSet<string>(
            importPlan.BodyReferences.Select(ReferenceKey),
            StringComparer.Ordinal);

        var thickness = snapshot.Properties.Thickness.Mm;
        if (!thickness.HasValue || !double.IsFinite(thickness.Value) || thickness.Value <= 0)
        {
            diagnostics.Add(Error(
                "SW-PLC-002",
                "board.thickness",
                "A finite positive BoardSnapshot.Properties.Thickness is required for placement."));
            return Empty(diagnostics, designators, unsupported, boardOrigin);
        }

        var topSurface = thickness.Value / 2.0;
        var bottomSurface = -topSurface;
        var expectedBodies = catalogComponents.Values.ToDictionary(
            component => component.ComponentId,
            component => component.Bodies.Select(body => body.BodyOrdinal).OrderBy(ordinal => ordinal).ToArray(),
            StringComparer.Ordinal);
        var failureDetails = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var component in catalogComponents.Values
                     .OrderBy(item => item.ComponentId, StringComparer.Ordinal))
        {
            if (!snapshotComponents.TryGetValue(component.ComponentId, out var instance))
            {
                diagnostics.Add(Error(
                    "SW-PLC-003",
                    component.ComponentId,
                    "Model catalog component is absent from the board snapshot."));
                continue;
            }

            foreach (var body in component.Bodies.OrderBy(item => item.BodyOrdinal))
            {
                var reference = new SolidWorksBodyReference(
                    component.ComponentId,
                    instance.Designator,
                    body.BodyOrdinal,
                    body.AssetPath ?? string.Empty,
                    body.Representation,
                    body.SourceOrigin);

                var diagnosticStart = diagnostics.Count;
                if (!TryBuildRequest(
                        snapshot,
                        instance,
                        body,
                        reference,
                        importReferences,
                        assets,
                        boardOrigin,
                        topSurface,
                        bottomSurface,
                        calibrationCatalog,
                        enableBottomPlacement,
                        diagnostics,
                        out var request))
                {
                    unsupported++;
                    failureDetails[ReferenceKey(reference)] = string.Join(
                        "; ",
                        diagnostics.Skip(diagnosticStart).Select(item => item.Message));
                    continue;
                }

                requests.Add(request!);
            }
        }

        var supportedKeys = requests.Select(request => ReferenceKey(request)).ToHashSet(StringComparer.Ordinal);
        var selected = Select(
            requests,
            snapshotComponents,
            catalogComponents,
            expectedBodies,
            supportedKeys,
            failureDetails,
            designators,
            maxComponents,
            diagnostics);
        var missing = designators is null
            ? Array.Empty<string>()
            : designators
                .Where(designator => !snapshotComponents.Values.Any(component =>
                    string.Equals(component.Designator, designator, StringComparison.Ordinal)))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(designator => designator, StringComparer.Ordinal)
                .ToArray();

        foreach (var designator in missing)
        {
            diagnostics.Add(Error(
                "SW-PLC-017",
                designator,
                "Requested designator is not present in the board snapshot."));
        }

        return new SolidWorksPlacementPlan(
            selected,
            diagnostics,
            requests.Count,
            unsupported,
            designators?.OrderBy(item => item, StringComparer.Ordinal).ToArray() ?? Array.Empty<string>(),
            missing,
            boardOrigin);
    }

    private static SolidWorksPlacementRequest[] Select(
        IReadOnlyList<SolidWorksPlacementRequest> requests,
        IReadOnlyDictionary<string, ComponentInstance> components,
        IReadOnlyDictionary<string, ComponentModelEntry> catalog,
        IReadOnlyDictionary<string, int[]> expectedBodies,
        IReadOnlySet<string> supportedKeys,
        IReadOnlyDictionary<string, string> failureDetails,
        IReadOnlyCollection<string>? designators,
        int maxComponents,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var requestsByComponent = requests
            .GroupBy(request => request.ComponentId, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(request => request.BodyOrdinal).ToArray(),
                StringComparer.Ordinal);

        if (designators is { Count: > 0 })
        {
            var selected = new List<SolidWorksPlacementRequest>();
            foreach (var designator in designators
                         .Distinct(StringComparer.Ordinal)
                         .OrderBy(item => item, StringComparer.Ordinal))
            {
                var matches = components.Values
                    .Where(component => string.Equals(component.Designator, designator, StringComparison.Ordinal))
                    .OrderBy(component => component.Id, StringComparer.Ordinal)
                    .ToArray();
                if (matches.Length == 0)
                    continue;

                foreach (var component in matches)
                {
                    if (!catalog.TryGetValue(component.Id, out var catalogEntry))
                    {
                        diagnostics.Add(Error(
                            "SW-PLC-022",
                            designator,
                            "Requested designator has no ComponentModelCatalog entry."));
                        continue;
                    }

                    if (!expectedBodies.TryGetValue(component.Id, out var ordinals) || ordinals.Length == 0)
                    {
                        diagnostics.Add(Error(
                            "SW-PLC-023",
                            designator,
                            "Requested designator has no body entries in the ComponentModelCatalog."));
                        continue;
                    }

                    var missing = ordinals
                        .Where(ordinal => !supportedKeys.Contains(ComponentBodyKey(component.Id, ordinal)))
                        .ToArray();
                    if (missing.Length > 0)
                    {
                        foreach (var ordinal in missing)
                        {
                            var key = ComponentBodyKey(component.Id, ordinal);
                            var detail = failureDetails.TryGetValue(key, out var reason) && !string.IsNullOrWhiteSpace(reason)
                                ? reason
                                : "body is unsupported or cannot be mapped to a STEP asset.";
                            diagnostics.Add(Error(
                                "SW-PLC-024",
                                designator + "/" + ordinal.ToString(CultureInfo.InvariantCulture),
                                "Requested component body is not fully placeable (designator=" +
                                designator + ", bodyOrdinal=" +
                                ordinal.ToString(CultureInfo.InvariantCulture) + "): " + detail));
                        }

                        // Never partially place a requested multi-body component.
                        continue;
                    }

                    if (!requestsByComponent.TryGetValue(component.Id, out var componentRequests))
                    {
                        diagnostics.Add(Error(
                            "SW-PLC-024",
                            designator,
                            "Requested designator has no placement requests."));
                        continue;
                    }

                    selected.AddRange(componentRequests.OrderBy(request => request.BodyOrdinal));
                }
            }

            return selected
                .OrderBy(request => request.Designator, StringComparer.Ordinal)
                .ThenBy(request => request.ComponentId, StringComparer.Ordinal)
                .ThenBy(request => request.BodyOrdinal)
                .ToArray();
        }

        var completeComponents = expectedBodies
            .Where(pair => pair.Value.Length > 0)
            .Where(pair => pair.Value.All(ordinal =>
                supportedKeys.Contains(ComponentBodyKey(pair.Key, ordinal))))
            .Select(pair => new
            {
                ComponentId = pair.Key,
                Designator = components.TryGetValue(pair.Key, out var component)
                    ? component.Designator
                    : string.Empty,
            })
            .Where(item => requestsByComponent.ContainsKey(item.ComponentId))
            .OrderBy(item => item.Designator, StringComparer.Ordinal)
            .ThenBy(item => item.ComponentId, StringComparer.Ordinal)
            .Take(maxComponents > 0 ? maxComponents : DefaultMaxComponents)
            .ToArray();

        return completeComponents
            .SelectMany(item => requestsByComponent[item.ComponentId])
            .OrderBy(request => request.Designator, StringComparer.Ordinal)
            .ThenBy(request => request.ComponentId, StringComparer.Ordinal)
            .ThenBy(request => request.BodyOrdinal)
            .ToArray();
    }

    private static bool TryBuildRequest(
        BoardSnapshot snapshot,
        ComponentInstance instance,
        ComponentBodyEntry body,
        SolidWorksBodyReference reference,
        IReadOnlySet<string> importReferences,
        IReadOnlyDictionary<string, SolidWorksStepAsset> assets,
        Vector2Mm boardOrigin,
        double topSurface,
        double bottomSurface,
        FootprintCalibrationCatalog? calibrationCatalog,
        bool enableBottomPlacement,
        List<SolidWorksDiagnostic> diagnostics,
        out SolidWorksPlacementRequest? request)
    {
        request = null;
        var path = instance.Designator + "/" + body.BodyOrdinal.ToString(CultureInfo.InvariantCulture);

        if (!importReferences.Contains(ReferenceKey(reference)))
        {
            AddUnsupported(diagnostics, "SW-PLC-004", path, "Body reference is absent from the SOLIDWORKS import plan.");
            return false;
        }

        if (body.AssetPath is null || !assets.TryGetValue(body.AssetPath, out var asset))
        {
            AddUnsupported(diagnostics, "SW-PLC-005", path, "Body has no STEP asset in the import plan.");
            return false;
        }

        if (body.Representation != ComponentModelRepresentation.Generic)
        {
            AddUnsupported(diagnostics, "SW-PLC-008", path, "Only Generic model representation is supported.");
            return false;
        }

        if (body.SourceOrigin != ComponentModelSourceOrigin.Embedded)
        {
            AddUnsupported(diagnostics, "SW-PLC-009", path, "Only Embedded model assets are supported.");
            return false;
        }

        if (body.AssetFormat != ComponentModelAssetFormat.StepAp214)
        {
            AddUnsupported(diagnostics, "SW-PLC-010", path, "Only step-ap214 assets are supported.");
            return false;
        }

        if (body.AssetAcquisition != ComponentModelAssetAcquisition.SdkExport)
        {
            AddUnsupported(diagnostics, "SW-PLC-011", path, "Only sdk-export assets are supported.");
            return false;
        }

        if (body.ModelStateSource != ComponentModelStateSource.PlacedBodyEffective)
        {
            AddUnsupported(diagnostics, "SW-PLC-012", path, "PlacedBodyEffective model state is required.");
            return false;
        }

        if (instance.Placement.Position.XMm is not { } componentX
            || instance.Placement.Position.YMm is not { } componentY
            || instance.Placement.RotationDeg is not { } componentRotation)
        {
            AddUnsupported(diagnostics, "SW-PLC-013", path, "Component position and rotation are required.");
            return false;
        }

        if (body.Origin.XMm is not { } originX || body.Origin.YMm is not { } originY)
        {
            AddUnsupported(diagnostics, "SW-PLC-014", path, "Model origin X/Y is required.");
            return false;
        }

        if (body.State.RotationXDegRaw is not { } rx
            || body.State.RotationYDegRaw is not { } ry
            || body.State.RotationZDegRaw is not { } rz
            || body.State.DzMm is not { } dz)
        {
            AddUnsupported(diagnostics, "SW-PLC-015", path, "Complete model state is required.");
            return false;
        }

        if (body.ModelRotationDegRaw is not { } modelRotation
            || !double.IsFinite(modelRotation)
            || Math.Abs(modelRotation) > ModelRotationToleranceDeg)
        {
            AddUnsupported(
                diagnostics,
                "SW-PLC-016",
                path,
                "ModelRotationDegRaw is missing or non-zero; it cannot be ignored.");
            return false;
        }

        if (body.StandoffHeight.Mm is not { } standoff || !double.IsFinite(standoff))
        {
            AddUnsupported(diagnostics, "SW-PLC-019", path, "StandoffHeight is required.");
            return false;
        }

        var deltaBoardX = originX - componentX;
        var deltaBoardY = originY - componentY;
        var radians = -componentRotation * Math.PI / 180.0;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var localOffset = new Vector2Mm(
            cos * deltaBoardX - sin * deltaBoardY,
            sin * deltaBoardX + cos * deltaBoardY);
        var boardX = componentX - boardOrigin.X;
        var boardY = componentY - boardOrigin.Y;

        if (instance.Placement.Side == BoardSide.Top)
        {
            if (body.BodyProjection != ComponentBodyProjection.Top)
            {
                AddUnsupported(diagnostics, "SW-PLC-007", path, "Only Top BodyProjection is supported.");
                return false;
            }

            var requestModel = new PlacementTransformRequest
            {
                ComponentPositionBoardMm = new Vector2Mm(boardX, boardY),
                ComponentRotationDeg = componentRotation,
                ComponentSide = ComponentSide.Top,
                BodyProjection = BodyProjection.Top,
                FootprintCalibration = new FootprintOriginCalibration(localOffset, null),
                AssetOriginLocalMm = Vector3Mm.Zero,
                ModelState = new ModelStateInput(rx, ry, rz, dz),
                ModelStateSource = ModelStateSource.PlacedBodyEffective,
                BoardSurfaceFrame = new BoardSurfaceFrame(topSurface, bottomSurface),
                StandoffHeightMm = standoff,
                ModelRepresentation = ModelRepresentation.GenericEmbedded,
                ModelSourceOrigin = ModelSourceOrigin.Embedded,
            };

            var topResult = PlacementTransformBuilder.Build(requestModel);
            if (!topResult.IsSupported || topResult.Transform is null)
            {
                foreach (var diagnostic in topResult.Diagnostics)
                {
                    diagnostics.Add(new SolidWorksDiagnostic(
                        "SW-PLC-020",
                        SolidWorksDiagnosticSeverity.Warning,
                        path,
                        diagnostic.Code + ": " + diagnostic.Message));
                }

                return false;
            }

            request = new SolidWorksPlacementRequest(
                instance.Id,
                instance.Designator,
                body.BodyOrdinal,
                body.AssetPath,
                asset.NativePartPath,
                topResult.Transform.Value,
                topResult.NormalizedModelState,
                body.ModelStateSource.ToString(),
                body.BodyProjection,
                BoardSide.Top,
                standoff,
                body.OverallHeight.Mm,
                modelRotation,
                new Vector2Mm(originX - boardOrigin.X, originY - boardOrigin.Y),
                localOffset,
                boardOrigin);
            return true;
        }

        if (instance.Placement.Side == BoardSide.Bottom)
        {
            if (!enableBottomPlacement || calibrationCatalog is null)
            {
                AddUnsupported(
                    diagnostics,
                    "SW-PLC-006",
                    path,
                    "Bottom placement is disabled; no activation policy and calibration catalog were supplied.");
                return false;
            }

            if (body.BodyProjection != ComponentBodyProjection.Bottom)
            {
                AddUnsupported(diagnostics, "SW-PLC-007", path, "Bottom placement requires BodyProjection=Bottom.");
                return false;
            }

            var assetSha = ResolveAssetSha(body.AssetPath, asset);
            if (!calibrationCatalog.TryMatch(
                    instance.Footprint ?? string.Empty,
                    assetSha,
                    body.BodyOrdinal,
                    out var calibration)
                || calibration is null)
            {
                AddUnsupported(
                    diagnostics,
                    "SW-PLC-006",
                    path,
                    "No qualified schema 2.0 calibration matches footprint/asset/body.");
                return false;
            }

            var expectedRotation = ModelRotation.FromEulerDegrees(
                rx,
                ry,
                AngleNormalizer.NormalizeDegrees(rz + componentRotation));
            if (!calibration.GetModelRotation().NearlyEquals(expectedRotation, 1e-6))
            {
                AddUnsupported(
                    diagnostics,
                    "SW-PLC-006",
                    path,
                    "The schema 2.0 calibration model rotation is stale for the package model state.");
                return false;
            }

            if (body.OverallHeight.Mm is not { } overallHeight || !double.IsFinite(overallHeight))
            {
                AddUnsupported(diagnostics, "SW-PLC-019", path, "OverallHeight is required for Bottom placement.");
                return false;
            }

            var expectedBodyCenterZ = standoff + overallHeight / 2.0;
            if (Math.Abs(calibration.GetBodyCenterLocal().Z - expectedBodyCenterZ) > 0.01)
            {
                AddUnsupported(
                    diagnostics,
                    "SW-PLC-006",
                    path,
                    "The schema 2.0 calibration body centre is stale for the package body height/standoff.");
                return false;
            }

            var bottomMatrix = BottomTransformContract.Build(new BottomTransformRequest
            {
                FootprintOriginBoardMm = new Vector2Mm(boardX, boardY),
                FootprintRotationDeg = componentRotation,
                ComponentSide = ComponentSide.Bottom,
                ModelRotation = calibration.GetModelRotation(),
                BodyCenterModelMm = calibration.GetBodyCenterModel(),
                BodyCenterLocalMm = calibration.GetBodyCenterLocal(),
                BoardSurfaceFrame = new BoardSurfaceFrame(topSurface, bottomSurface),
            });

            request = new SolidWorksPlacementRequest(
                instance.Id,
                instance.Designator,
                body.BodyOrdinal,
                body.AssetPath,
                asset.NativePartPath,
                bottomMatrix,
                new ModelStateInput(rx, ry, rz, dz),
                body.ModelStateSource.ToString(),
                ComponentBodyProjection.Bottom,
                BoardSide.Bottom,
                standoff,
                body.OverallHeight.Mm,
                modelRotation,
                new Vector2Mm(originX - boardOrigin.X, originY - boardOrigin.Y),
                localOffset,
                boardOrigin);
            return true;
        }

        AddUnsupported(diagnostics, "SW-PLC-006", path, "Unsupported component side.");
        return false;
    }

    private static string ResolveAssetSha(string assetPath, SolidWorksStepAsset asset)
    {
        var name = Path.GetFileNameWithoutExtension(assetPath);
        if (name.Length == 64 && name.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f'))
            return name;
        return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(asset.FullPath))).ToLowerInvariant();
    }

    private static string ReferenceKey(SolidWorksBodyReference reference) =>
        ComponentBodyKey(reference.ComponentId, reference.BodyOrdinal);

    private static string ReferenceKey(SolidWorksPlacementRequest request) =>
        ComponentBodyKey(request.ComponentId, request.BodyOrdinal);

    private static string ComponentBodyKey(string componentId, int bodyOrdinal) =>
        componentId + "\u001f" + bodyOrdinal.ToString(CultureInfo.InvariantCulture);

    private static SolidWorksPlacementPlan Empty(
        List<SolidWorksDiagnostic> diagnostics,
        IReadOnlyCollection<string>? designators,
        int unsupported,
        Vector2Mm boardOrigin) =>
        new(
            Array.Empty<SolidWorksPlacementRequest>(),
            diagnostics,
            0,
            unsupported,
            designators?.OrderBy(item => item, StringComparer.Ordinal).ToArray() ?? Array.Empty<string>(),
            Array.Empty<string>(),
            boardOrigin);

    private static void AddUnsupported(
        List<SolidWorksDiagnostic> diagnostics,
        string code,
        string path,
        string message) =>
        diagnostics.Add(new SolidWorksDiagnostic(
            code,
            SolidWorksDiagnosticSeverity.Warning,
            path,
            message));

    private static SolidWorksDiagnostic Error(string code, string path, string message) =>
        new(code, SolidWorksDiagnosticSeverity.Error, path, message);
}
