using System.Text.Json;
using System.Text.Json.Serialization;

namespace EcadMcadBridge.Altium.UI;

/// <summary>
/// Parses the JSON contracts of the existing SOLIDWORKS synchronization commands. Parsing is kept
/// separate from process execution so the panel models can be tested without CAD.
/// </summary>
public static class BridgeOutputParser
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
    };

    public static BridgeSolidWorksStatus ParseStatus(string json)
    {
        var dto = Deserialize<StatusDto>(json, "SOLIDWORKS status");
        return new BridgeSolidWorksStatus(
            dto.Connected,
            Text(dto.ConnectionMessage),
            dto.Version,
            dto.Build,
            dto.ActiveTitle,
            dto.ActiveType,
            dto.ActivePath,
            dto.ComponentCount,
            dto.AssemblyPath,
            dto.Verification);
    }

    public static BridgeInitialImportData ParseInitialImport(string json)
    {
        var dto = Deserialize<InitialImportDto>(json, "initial import");
        return new BridgeInitialImportData(
            dto.Success,
            dto.AssemblyPath,
            dto.SideCarPath,
            dto.ConfirmedSyncId,
            dto.Components,
            dto.BoardOccurrences,
            dto.IdentityCount,
            dto.Errors ?? new List<string>());
    }


    public static BridgePreviewData ParsePreview(string json, string rawJsonPath)
    {
        var dto = Deserialize<PreviewDto>(json, "synchronization preview");
        if (dto.Components is null && dto.Incremental is null)
            throw new BridgeUiException("The preview JSON does not contain the expected preview data.");

        var components = (dto.Components ?? new List<PreviewComponentDto>())
            .Select(item => new BridgePreviewComponent(
                item.ComponentId,
                item.BodyOrdinal,
                Text(item.Designator),
                Text(item.OccurrenceName),
                Text(item.ExpectedOccurrence),
                Text(item.CurrentState),
                Text(item.PackageState),
                Text(item.Ownership),
                Text(item.Action),
                Text(item.Placement),
                Text(item.Geometry),
                item.CurrentPart,
                item.ExpectedPart,
                item.CurrentTransform,
                item.ExpectedTransform,
                item.Classification,
                item.ReasonCode,
                item.Evidence,
                item.MutatesAssembly,
                item.WillChangeAssembly,
                item.Reasons ?? Array.Empty<string>(),
                item.BodyCount,
                item.AssetPath,
                item.AssetSha256,
                item.Suppressed,
                item.GeometryFingerprint,
                item.PlacementFingerprint,
                item.IdentityFingerprint))
            .ToArray();

        var decisions = (dto.Incremental?.Decisions ?? new List<DecisionDto>())
            .Select(item => new BridgePreviewDecision(
                item.ComponentId,
                item.BodyOrdinal,
                Text(item.OccurrenceName),
                Text(item.Classification),
                Text(item.Action),
                Text(item.ReasonCode),
                Text(item.Evidence),
                item.MutatesAssembly,
                Text(item.GeometryFingerprint)))
            .ToArray();

        var summary = dto.Summary;
        return new BridgePreviewData(
            dto.Schema,
            dto.SchemaVersion,
            dto.PreviewId,
            dto.AssemblyPath,
            dto.PackagePath,
            dto.CanApply,
            Text(dto.Reason),
            dto.InventoryVerified,
            Text(dto.InventoryStatus),
            components,
            decisions,
            new BridgePreviewSummary(
                dto.Incremental?.TotalOccurrences ?? 0,
                dto.Incremental?.Unchanged ?? 0,
                dto.Incremental?.Added ?? 0,
                dto.Incremental?.Removed ?? 0,
                dto.Incremental?.GeometryChanged ?? 0,
                dto.Incremental?.PlacementChanged ?? 0,
                dto.Incremental?.IdentityUnresolved ?? 0,
                dto.Incremental?.Conflict ?? 0,
                dto.Incremental?.EstimatedMutationCount ?? 0,
                dto.Incremental?.NoOpCount ?? 0),
            (dto.BlockingReasons ?? new List<DiagnosticDto>())
            .Select(item => new BridgePreviewDiagnostic(
                Text(item.Code), Text(item.Severity), Text(item.Message), item.Subject))
            .ToArray(),
            (dto.Warnings ?? new List<DiagnosticDto>())
            .Select(item => new BridgePreviewDiagnostic(
                Text(item.Code), Text(item.Severity), Text(item.Message), item.Subject))
            .ToArray(),
            rawJsonPath,
            dto.ExcludedDesignators,
            dto.PackageFingerprint,
            dto.InventoryFingerprint,
            dto.OwnershipFingerprint,
            dto.PlanFingerprint,
            (dto.Inventory ?? new List<InventoryDto>())
            .Select(item => new BridgeInventoryEntry(
                Text(item.OccurrenceName), Text(item.NativePartFileName),
                item.Transform is null ? string.Empty : string.Join(",", item.Transform), item.IsFixed))
            .ToArray(),
            (dto.Ownership ?? new List<OwnershipDto>())
            .Select(item => new BridgeOwnershipEntry(
                item.ComponentId, item.BodyOrdinal, Text(item.Designator), Text(item.OccurrenceName),
                Text(item.NativePartFileName),
                item.Transform is null ? string.Empty : string.Join(",", item.Transform), Text(item.Status)))
            .ToArray());
    }

    public static BridgePreparationData ParsePreparation(string json, string rawJsonPath)
    {
        var dto = Deserialize<PreparationDto>(json, "geometry preparation");
        return new BridgePreparationData(
            dto.ReadyForCadExecution,
            dto.PreparedCount,
            dto.ReusedCount,
            (dto.TaskDurations ?? new List<PreparationTaskDto>())
            .Select(item => new BridgePreparationTaskStatus(
                Text(item.TaskId), Text(item.ArtifactFingerprint), Text(item.Status), item.DurationMs,
                item.Diagnostic))
            .ToArray(),
            dto.Blockers ?? Array.Empty<string>(),
            rawJsonPath);
    }

    public static BridgeApplyData ParseApply(string json, string rawJsonPath)
    {
        var dto = Deserialize<ApplyDto>(json, "synchronization result");
        return new BridgeApplyData(
            Text(dto.Status),
            dto.Success,
            dto.Verified,
            dto.AppliedActions ?? Array.Empty<string>(),
            dto.BlockingReasons ?? Array.Empty<string>(),
            dto.Warnings ?? Array.Empty<string>(),
            dto.Reason,
            dto.PreviewId,
            dto.RejectionCode,
            rawJsonPath,
            dto.ExecutionId);
    }

    public static BridgeReconcileData ParseReconcile(string json, string rawJsonPath)
    {
        var dto = Deserialize<ReconcileDto>(json, "reconciliation result");
        return new BridgeReconcileData(
            Text(dto.Status),
            dto.ConfirmedActualState,
            dto.Blockers ?? Array.Empty<string>(),
            dto.Warnings ?? Array.Empty<string>(),
            dto.Reason,
            dto.PreviewId,
            rawJsonPath);
    }

    private static T Deserialize<T>(string json, string description)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new BridgeUiException("The " + description + " response is empty.");
        try
        {
            var dto = JsonSerializer.Deserialize<T>(json, Options);
            if (dto is null)
                throw new BridgeUiException("The " + description + " response is empty.");
            return dto;
        }
        catch (JsonException ex)
        {
            throw new BridgeUiException("The " + description + " response is not valid JSON: " + ex.Message);
        }
    }

    private static string Text(string? value) => value ?? string.Empty;

    private sealed class InitialImportDto
    {
        public bool Success { get; set; }
        public string? AssemblyPath { get; set; }
        public string? SideCarPath { get; set; }
        public string? ConfirmedSyncId { get; set; }
        public int Components { get; set; }
        public int BoardOccurrences { get; set; }
        public int IdentityCount { get; set; }
        public List<string>? Errors { get; set; }
    }

    private sealed class StatusDto
    {
        public bool Connected { get; set; }
        public string? ConnectionMessage { get; set; }
        public string? Version { get; set; }
        public string? Build { get; set; }
        public string? ActiveTitle { get; set; }
        public string? ActiveType { get; set; }
        public string? ActivePath { get; set; }
        public int? ComponentCount { get; set; }
        public string? AssemblyPath { get; set; }
        public string? Verification { get; set; }
        public string? Mode { get; set; }
    }

    private sealed class PreviewDto
    {
        public string? Schema { get; set; }
        public string? SchemaVersion { get; set; }
        public string? PreviewId { get; set; }
        public string? AssemblyPath { get; set; }
        public string? PackagePath { get; set; }
        public string[]? ExcludedDesignators { get; set; }
        public string? PackageFingerprint { get; set; }
        public string? InventoryFingerprint { get; set; }
        public string? OwnershipFingerprint { get; set; }
        public string? PlanFingerprint { get; set; }
        public bool CanApply { get; set; }
        public string? Reason { get; set; }
        public bool InventoryVerified { get; set; }
        public string? InventoryStatus { get; set; }
        public List<PreviewComponentDto>? Components { get; set; }
        public List<InventoryDto>? Inventory { get; set; }
        public List<OwnershipDto>? Ownership { get; set; }
        public List<DiagnosticDto>? BlockingReasons { get; set; }
        public List<DiagnosticDto>? Warnings { get; set; }
        public PreviewSummaryDto? Summary { get; set; }
        public PreviewIncrementalDto? Incremental { get; set; }
    }

    private sealed class PreviewComponentDto
    {
        public string? ComponentId { get; set; }
        public int? BodyOrdinal { get; set; }
        public string? Designator { get; set; }
        public string? OccurrenceName { get; set; }
        public string? ExpectedOccurrence { get; set; }
        public string? CurrentState { get; set; }
        public string? PackageState { get; set; }
        public string? Ownership { get; set; }
        public string? Action { get; set; }
        public string? Placement { get; set; }
        public string? Geometry { get; set; }
        public string? CurrentPart { get; set; }
        public string? ExpectedPart { get; set; }
        public string? CurrentTransform { get; set; }
        public string? ExpectedTransform { get; set; }
        public string? Classification { get; set; }
        public string? ReasonCode { get; set; }
        public string? Evidence { get; set; }
        public bool? MutatesAssembly { get; set; }
        public bool WillChangeAssembly { get; set; }
        public string[]? Reasons { get; set; }
        public int? BodyCount { get; set; }
        public string? AssetPath { get; set; }
        public string? AssetSha256 { get; set; }
        public bool? Suppressed { get; set; }
        public string? GeometryFingerprint { get; set; }
        public string? PlacementFingerprint { get; set; }
        public string? IdentityFingerprint { get; set; }
    }

    private sealed class PreviewIncrementalDto
    {
        public int TotalOccurrences { get; set; }
        public int Unchanged { get; set; }
        public int Added { get; set; }
        public int Removed { get; set; }
        public int GeometryChanged { get; set; }
        public int PlacementChanged { get; set; }
        public int IdentityUnresolved { get; set; }
        public int Conflict { get; set; }
        public int EstimatedMutationCount { get; set; }
        public int NoOpCount { get; set; }
        public List<DecisionDto>? Decisions { get; set; }
    }

    private sealed class DecisionDto
    {
        public string? ComponentId { get; set; }
        public int? BodyOrdinal { get; set; }
        public string? OccurrenceName { get; set; }
        public string? Classification { get; set; }
        public string? Action { get; set; }
        public string? ReasonCode { get; set; }
        public string? Evidence { get; set; }
        public bool MutatesAssembly { get; set; }
        public string? GeometryFingerprint { get; set; }
    }

    private sealed class PreviewSummaryDto
    {
        public int Preserve { get; set; }
        public int Reactivate { get; set; }
        public int ReplaceGeometry { get; set; }
        public int Add { get; set; }
        public int MarkStale { get; set; }
        public int Conflict { get; set; }
        public int UnresolvedIdentity { get; set; }
    }

    private sealed class DiagnosticDto
    {
        public string? Code { get; set; }
        public string? Severity { get; set; }
        public string? Message { get; set; }
        public string? Subject { get; set; }
    }

    private sealed class InventoryDto
    {
        public string? OccurrenceName { get; set; }
        public string? NativePartFileName { get; set; }
        public double[]? Transform { get; set; }
        public bool IsFixed { get; set; }
    }

    private sealed class OwnershipDto
    {
        public string? ComponentId { get; set; }
        public int? BodyOrdinal { get; set; }
        public string? Designator { get; set; }
        public string? OccurrenceName { get; set; }
        public string? NativePartFileName { get; set; }
        public double[]? Transform { get; set; }
        public string? Status { get; set; }
    }

    private sealed class PreparationDto
    {
        public bool ReadyForCadExecution { get; set; }
        public int PreparedCount { get; set; }
        public int ReusedCount { get; set; }
        public List<PreparationTaskDto>? TaskDurations { get; set; }
        public string[]? Blockers { get; set; }
    }

    private sealed class PreparationTaskDto
    {
        public string? TaskId { get; set; }
        public string? ArtifactFingerprint { get; set; }
        public string? Status { get; set; }
        public double DurationMs { get; set; }
        public string? Diagnostic { get; set; }
    }

    private sealed class ApplyDto
    {
        public string? Status { get; set; }
        public bool Success { get; set; }
        public bool Verified { get; set; }
        public string[]? AppliedActions { get; set; }
        public string[]? BlockingReasons { get; set; }
        public string[]? Warnings { get; set; }
        public string? Reason { get; set; }
        public string? PreviewId { get; set; }
        public string? RejectionCode { get; set; }
        public string? ExecutionId { get; set; }
    }

    private sealed class ReconcileDto
    {
        public string? Status { get; set; }
        public bool ConfirmedActualState { get; set; }
        public string[]? Blockers { get; set; }
        public string[]? Warnings { get; set; }
        public string? Reason { get; set; }
        public string? PreviewId { get; set; }
    }
}
