using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EcadMcadBridge.Core.Placement;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Ownership status recorded for one Bridge-created assembly occurrence.</summary>
public enum BridgeAssemblyEntityStatus
{
    Active,
    Stale,
}

/// <summary>
/// Persisted mapping from a package body key to the SOLIDWORKS occurrence created by the Bridge.
/// ComponentId is the per-package join key already used by import and placement (BRIDGE-000035,
/// category A); it is not promoted to library identity.
/// </summary>
public sealed record BridgeAssemblyEntity(
    string ComponentId,
    int BodyOrdinal,
    string Designator,
    string OccurrenceName,
    string NativePartFileName,
    Matrix4x4D AppliedTransform,
    BridgeAssemblyEntityStatus Status);

/// <summary>Board occurrence state. The board is never removed by repeat import.</summary>
public sealed record BridgeAssemblyBoardEntity(
    string OccurrenceName,
    string NativePartFileName,
    Matrix4x4D AppliedTransform);

/// <summary>Local state file that proves which assembly occurrences the Bridge created.</summary>
public sealed record BridgeAssemblyState(
    string Schema,
    string SchemaVersion,
    string AssemblyFileName,
    IReadOnlyList<BridgeAssemblyEntity> Entities,
    BridgeAssemblyBoardEntity? Board)
{
    public const string SchemaName = "ecad-mcad-bridge/solidworks-bridge-assembly";

    /// <summary>Current schema; 1.0.0 files are read and migrated in memory (D-027).</summary>
    public const string SchemaVersionValue = "1.1.0";

    public const string LegacySchemaVersionValue = "1.0.0";

    /// <summary>Persistent synchronization history; empty for legacy 1.0.0 side-car files.</summary>
    public IReadOnlyList<BridgeSyncHistoryEntry> History { get; init; } = Array.Empty<BridgeSyncHistoryEntry>();

    /// <summary>Sync id of an unfinished attempt, or null when no attempt is open.</summary>
    public string? ActiveSyncId { get; init; }

    /// <summary>Sync id of the last attempt verified after save and reopen.</summary>
    public string? ConfirmedSyncId { get; init; }

    /// <summary>Package id of the last verified attempt; prevents replay of a confirmed package.</summary>
    public Guid? ConfirmedPackageId { get; init; }

    /// <summary>Id of the saved preview whose verified plan produced the confirmed state.</summary>
    public string? AppliedPreviewId { get; init; }

    /// <summary>Status of the last preview reconciliation; null when no reconciliation was recorded.</summary>
    public BridgeSyncReconciliationStatus? ReconciliationStatus { get; init; }

    /// <summary>Preview id resolved by the last reconciliation decision.</summary>
    public string? ResolvedPreviewId { get; init; }

    /// <summary>Operator resolution action for the resolved preview.</summary>
    public string? ResolutionAction { get; init; }

    /// <summary>UTC timestamp of the reconciliation decision.</summary>
    public string? ResolvedAtUtc { get; init; }

    /// <summary>Fingerprint of the actual assembly inventory used by the reconciliation.</summary>
    public string? ActualInventoryFingerprint { get; init; }

    /// <summary>Operator or evidence reason for the recorded reconciliation decision.</summary>
    public string? ReconciliationReason { get; init; }

    /// <summary>Schema version of the optional GetID-based occurrence identity map.</summary>
    public string IdentitySchemaVersion { get; init; } = BridgeOccurrenceIdentityCatalog.CurrentSchemaVersion;

    /// <summary>
    /// Durable GetID mapping. Empty for legacy 1.1.0 state; production integration is gated by
    /// explicit verification. Names remain diagnostic only.
    /// </summary>
    public IReadOnlyList<BridgeOccurrenceIdentity> Identities { get; init; } =
        Array.Empty<BridgeOccurrenceIdentity>();

    public static string SidePathFor(string assemblyPath) =>
        Path.ChangeExtension(assemblyPath, ".bridge-sync.json");
}

/// <summary>Reads and writes the local Bridge assembly state file, including its sync history.</summary>
public static class BridgeAssemblyStateStore
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static bool Exists(string assemblyPath) =>
        File.Exists(BridgeAssemblyState.SidePathFor(assemblyPath));

    public static BridgeAssemblyState? TryLoad(string path, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            error = "Bridge assembly state file is missing: " + (path ?? "null");
            return null;
        }

        Dto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<Dto>(File.ReadAllText(path, Utf8), Options);
        }
        catch (Exception ex) when (ex is JsonException
                                      or FormatException
                                      or IOException
                                      or DecoderFallbackException
                                      or UnauthorizedAccessException
                                      or ArgumentException
                                      or NotSupportedException
                                      or SecurityException
                                      or PathTooLongException)
        {
            error = "Bridge assembly state file could not be read: " + ex.GetType().Name + ".";
            return null;
        }

        if (dto is null)
        {
            error = "Bridge assembly state file is empty.";
            return null;
        }

        if (!string.Equals(dto.Schema, BridgeAssemblyState.SchemaName, StringComparison.Ordinal)
            || (dto.SchemaVersion != BridgeAssemblyState.SchemaVersionValue
                && dto.SchemaVersion != BridgeAssemblyState.LegacySchemaVersionValue))
        {
            error = "Bridge assembly state schema or version is unsupported.";
            return null;
        }

        if (string.IsNullOrWhiteSpace(dto.AssemblyFileName))
        {
            error = "Bridge assembly state has no assembly file name.";
            return null;
        }

        var entities = new List<BridgeAssemblyEntity>();
        foreach (var item in dto.Entities ?? Array.Empty<EntityDto>())
        {
            if (!TryReadEntity(item, out var entity))
            {
                error = "Bridge assembly state contains an invalid entity.";
                return null;
            }

            entities.Add(entity);
        }

        BridgeAssemblyBoardEntity? board = null;
        if (dto.Board is not null && !TryReadBoard(dto.Board, out board))
        {
            error = "Bridge assembly state contains an invalid board entity.";
            return null;
        }

        var history = new List<BridgeSyncHistoryEntry>();
        foreach (var item in dto.History ?? Array.Empty<HistoryDto>())
        {
            if (!TryReadHistoryEntry(item, out var entry))
            {
                error = "Bridge assembly state contains an invalid synchronization history entry.";
                return null;
            }

            history.Add(entry);
        }

        var identities = new List<BridgeOccurrenceIdentity>();
        foreach (var item in dto.Identities ?? Array.Empty<IdentityDto>())
        {
            if (!TryReadIdentity(item, out var identity))
            {
                error = "Bridge assembly state contains an invalid occurrence identity.";
                return null;
            }

            identities.Add(identity);
        }

        var identityCatalog = new BridgeOccurrenceIdentityCatalog(
            BridgeOccurrenceIdentityCatalog.SchemaName,
            string.IsNullOrWhiteSpace(dto.IdentitySchemaVersion)
                ? BridgeOccurrenceIdentityCatalog.CurrentSchemaVersion
                : dto.IdentitySchemaVersion,
            identities);
        var identityErrors = identityCatalog.Validate();
        if (identityErrors.Count > 0)
        {
            error = "Bridge assembly identity map is invalid: " + string.Join("; ", identityErrors);
            return null;
        }

        Guid? confirmedPackageId = null;
        if (!string.IsNullOrWhiteSpace(dto.ConfirmedPackageId)
            && Guid.TryParseExact(dto.ConfirmedPackageId, "D", out var parsedPackageId))
        {
            confirmedPackageId = parsedPackageId;
        }
        else if (!string.IsNullOrWhiteSpace(dto.ConfirmedPackageId))
        {
            error = "Bridge assembly state has an invalid confirmed package id.";
            return null;
        }

        return new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            dto.AssemblyFileName,
            entities,
            board)
        {
            History = history,
            ActiveSyncId = string.IsNullOrWhiteSpace(dto.ActiveSyncId) ? null : dto.ActiveSyncId,
            ConfirmedSyncId = string.IsNullOrWhiteSpace(dto.ConfirmedSyncId) ? null : dto.ConfirmedSyncId,
            ConfirmedPackageId = confirmedPackageId,
            AppliedPreviewId = string.IsNullOrWhiteSpace(dto.AppliedPreviewId) ? null : dto.AppliedPreviewId,
            ReconciliationStatus = TryReadStatus(dto.ReconciliationStatus, out var reconciliationStatus)
                ? reconciliationStatus
                : null,
            ResolvedPreviewId = string.IsNullOrWhiteSpace(dto.ResolvedPreviewId) ? null : dto.ResolvedPreviewId,
            ResolutionAction = string.IsNullOrWhiteSpace(dto.ResolutionAction) ? null : dto.ResolutionAction,
            ResolvedAtUtc = string.IsNullOrWhiteSpace(dto.ResolvedAtUtc) ? null : dto.ResolvedAtUtc,
            ActualInventoryFingerprint = string.IsNullOrWhiteSpace(dto.ActualInventoryFingerprint)
                ? null
                : dto.ActualInventoryFingerprint,
            ReconciliationReason = string.IsNullOrWhiteSpace(dto.ReconciliationReason) ? null : dto.ReconciliationReason,
            IdentitySchemaVersion = identityCatalog.SchemaVersion,
            Identities = identities,
        };
    }

    public static void Write(string path, BridgeAssemblyState state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(state);

        var dto = new Dto
        {
            Schema = state.Schema,
            SchemaVersion = state.SchemaVersion,
            AssemblyFileName = state.AssemblyFileName,
            Entities = state.Entities.Select(ToEntityDto).ToArray(),
            Board = state.Board is null ? null : ToBoardDto(state.Board),
            History = state.History.Select(ToHistoryDto).ToArray(),
            ActiveSyncId = state.ActiveSyncId,
            ConfirmedSyncId = state.ConfirmedSyncId,
            ConfirmedPackageId = state.ConfirmedPackageId?.ToString("D"),
            AppliedPreviewId = state.AppliedPreviewId,
            ReconciliationStatus = state.ReconciliationStatus?.ToString(),
            ResolvedPreviewId = state.ResolvedPreviewId,
            ResolutionAction = state.ResolutionAction,
            ResolvedAtUtc = state.ResolvedAtUtc,
            ActualInventoryFingerprint = state.ActualInventoryFingerprint,
            ReconciliationReason = state.ReconciliationReason,
            IdentitySchemaVersion = state.IdentitySchemaVersion,
            Identities = state.Identities.Select(ToIdentityDto).ToArray(),
        };

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(temporary, JsonSerializer.Serialize(dto, Options), Utf8);
        File.Move(temporary, path, overwrite: true);
    }

    private static EntityDto ToEntityDto(BridgeAssemblyEntity item) =>
        new()
        {
            ComponentId = item.ComponentId,
            BodyOrdinal = item.BodyOrdinal,
            Designator = item.Designator,
            OccurrenceName = item.OccurrenceName,
            NativePartFileName = item.NativePartFileName,
            AppliedTransform = Flatten(item.AppliedTransform),
            Status = item.Status.ToString(),
        };

    private static IdentityDto ToIdentityDto(BridgeOccurrenceIdentity item) =>
        new()
        {
            SolidWorksComponentId = item.SolidWorksComponentId,
            BridgeOccurrenceId = item.BridgeOccurrenceId,
            BridgeComponentId = item.BridgeComponentId,
            BodyOrdinal = item.BodyOrdinal,
            BridgeSyncId = item.BridgeSyncId,
            PartFileName = item.PartFileName,
        };

    private static bool TryReadIdentity(IdentityDto? item, out BridgeOccurrenceIdentity identity)
    {
        identity = default!;
        if (item is null
            || item.SolidWorksComponentId <= 0
            || string.IsNullOrWhiteSpace(item.BridgeOccurrenceId)
            || string.IsNullOrWhiteSpace(item.BridgeComponentId)
            || item.BodyOrdinal < 0
            || string.IsNullOrWhiteSpace(item.BridgeSyncId)
            || string.IsNullOrWhiteSpace(item.PartFileName))
        {
            return false;
        }

        identity = new BridgeOccurrenceIdentity(
            item.SolidWorksComponentId,
            item.BridgeOccurrenceId,
            item.BridgeComponentId,
            item.BodyOrdinal,
            item.BridgeSyncId,
            item.PartFileName);
        return true;
    }

    private static BoardDto ToBoardDto(BridgeAssemblyBoardEntity item) =>
        new()
        {
            OccurrenceName = item.OccurrenceName,
            NativePartFileName = item.NativePartFileName,
            AppliedTransform = Flatten(item.AppliedTransform),
        };

    private static InventoryDto ToInventoryDto(BridgeSyncInventory item) =>
        new()
        {
            Entities = item.Entities.Select(ToEntityDto).ToArray(),
            Board = item.Board is null ? null : ToBoardDto(item.Board),
        };

    private static HistoryDto ToHistoryDto(BridgeSyncHistoryEntry item) =>
        new()
        {
            SyncId = item.SyncId,
            PackageId = item.PackageId,
            PreviousConfirmedSyncId = item.PreviousConfirmedSyncId,
            TimestampUtc = item.TimestampUtc,
            Status = item.Status.ToString(),
            ResultStatus = item.ResultStatus,
            Verified = item.Verified,
            Recovered = item.Recovered,
            Reason = item.Reason,
            Changes = item.Changes.Select(change => new ChangeDto
            {
                Category = change.Category.ToString(),
                Key = change.Key,
                ComponentId = change.ComponentId,
                BodyOrdinal = change.BodyOrdinal,
                Reason = change.Reason,
                Before = change.Before is null ? null : ToEntityDto(change.Before),
                After = change.After is null ? null : ToEntityDto(change.After),
                BoardBefore = change.BoardBefore is null ? null : ToBoardDto(change.BoardBefore),
                BoardAfter = change.BoardAfter is null ? null : ToBoardDto(change.BoardAfter),
            }).ToArray(),
            Before = ToInventoryDto(item.Before),
            After = item.After is null ? null : ToInventoryDto(item.After),
        };

    private static bool TryReadStatus(string? value, out BridgeSyncReconciliationStatus? status)
    {
        status = null;
        if (string.IsNullOrWhiteSpace(value))
            return true;
        if (!Enum.TryParse<BridgeSyncReconciliationStatus>(value, ignoreCase: false, out var parsed))
            return false;
        status = parsed;
        return true;
    }

    private static bool TryReadEntity(EntityDto? item, out BridgeAssemblyEntity entity)
    {
        entity = default!;
        if (item is null
            || string.IsNullOrWhiteSpace(item.ComponentId)
            || string.IsNullOrWhiteSpace(item.OccurrenceName)
            || string.IsNullOrWhiteSpace(item.NativePartFileName)
            || !TryReadMatrix(item.AppliedTransform, out var transform)
            || !Enum.TryParse<BridgeAssemblyEntityStatus>(item.Status, ignoreCase: false, out var status))
        {
            return false;
        }

        entity = new BridgeAssemblyEntity(
            item.ComponentId,
            item.BodyOrdinal,
            item.Designator ?? string.Empty,
            item.OccurrenceName,
            item.NativePartFileName,
            transform,
            status);
        return true;
    }

    private static bool TryReadBoard(BoardDto? item, out BridgeAssemblyBoardEntity? board)
    {
        board = null;
        if (item is null)
            return true;
        if (string.IsNullOrWhiteSpace(item.OccurrenceName)
            || string.IsNullOrWhiteSpace(item.NativePartFileName)
            || !TryReadMatrix(item.AppliedTransform, out var transform))
        {
            return false;
        }

        board = new BridgeAssemblyBoardEntity(item.OccurrenceName, item.NativePartFileName, transform);
        return true;
    }

    private static bool TryReadInventory(InventoryDto? item, out BridgeSyncInventory inventory)
    {
        inventory = default!;
        if (item is null)
            return false;

        var entities = new List<BridgeAssemblyEntity>();
        foreach (var entityDto in item.Entities ?? Array.Empty<EntityDto>())
        {
            if (!TryReadEntity(entityDto, out var entity))
                return false;
            entities.Add(entity);
        }

        if (!TryReadBoard(item.Board, out var board))
            return false;

        inventory = new BridgeSyncInventory(entities, board);
        return true;
    }

    private static bool TryReadHistoryEntry(HistoryDto? item, out BridgeSyncHistoryEntry entry)
    {
        entry = default!;
        if (item is null
            || string.IsNullOrWhiteSpace(item.SyncId)
            || string.IsNullOrWhiteSpace(item.TimestampUtc)
            || !DateTimeOffset.TryParse(
                item.TimestampUtc,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out _)
            || string.IsNullOrWhiteSpace(item.ResultStatus)
            || !Enum.TryParse<BridgeSyncStatus>(item.Status, ignoreCase: false, out var status)
            || !TryReadInventory(item.Before, out var before))
        {
            return false;
        }

        string? packageId = null;
        if (!string.IsNullOrWhiteSpace(item.PackageId))
        {
            if (!Guid.TryParseExact(item.PackageId, "D", out _))
                return false;
            packageId = item.PackageId;
        }

        BridgeSyncInventory? after = null;
        if (item.After is not null)
        {
            if (!TryReadInventory(item.After, out var afterInventory))
                return false;
            after = afterInventory;
        }

        var changes = new List<BridgeSyncChange>();
        foreach (var changeDto in item.Changes ?? Array.Empty<ChangeDto>())
        {
            if (changeDto is null
                || string.IsNullOrWhiteSpace(changeDto.Key)
                || !Enum.TryParse<BridgeSyncChangeCategory>(changeDto.Category, ignoreCase: false, out var category))
            {
                return false;
            }

            BridgeAssemblyEntity? changeBefore = null;
            BridgeAssemblyEntity? changeAfter = null;
            BridgeAssemblyBoardEntity? boardBefore = null;
            BridgeAssemblyBoardEntity? boardAfter = null;
            if (changeDto.Before is not null && !TryReadEntity(changeDto.Before, out changeBefore))
                return false;
            if (changeDto.After is not null && !TryReadEntity(changeDto.After, out changeAfter))
                return false;
            if (!TryReadBoard(changeDto.BoardBefore, out boardBefore)
                || !TryReadBoard(changeDto.BoardAfter, out boardAfter))
            {
                return false;
            }

            changes.Add(new BridgeSyncChange(
                category,
                changeDto.Key,
                changeDto.ComponentId,
                changeDto.BodyOrdinal,
                changeDto.Reason ?? string.Empty,
                changeBefore,
                changeAfter,
                boardBefore,
                boardAfter));
        }

        entry = new BridgeSyncHistoryEntry(
            item.SyncId,
            packageId,
            string.IsNullOrWhiteSpace(item.PreviousConfirmedSyncId) ? null : item.PreviousConfirmedSyncId,
            item.TimestampUtc,
            status,
            item.ResultStatus,
            item.Verified,
            changes,
            before,
            after,
            item.Recovered)
        {
            Reason = string.IsNullOrWhiteSpace(item.Reason) ? null : item.Reason,
        };
        return true;
    }

    private static double[] Flatten(Matrix4x4D transform)
    {
        var values = new double[16];
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
                values[row * 4 + column] = transform[row, column];
        }

        return values;
    }

    private static bool TryReadMatrix(double[]? values, out Matrix4x4D transform)
    {
        transform = Matrix4x4D.Identity;
        if (values is null || values.Length != 16 || values.Any(value => !double.IsFinite(value)))
            return false;

        try
        {
            transform = new Matrix4x4D(
                values[0], values[1], values[2], values[3],
                values[4], values[5], values[6], values[7],
                values[8], values[9], values[10], values[11],
                values[12], values[13], values[14], values[15]);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private sealed class Dto
    {
        [JsonPropertyName("schema")]
        public string? Schema { get; set; }

        [JsonPropertyName("schemaVersion")]
        public string? SchemaVersion { get; set; }

        [JsonPropertyName("assemblyFileName")]
        public string? AssemblyFileName { get; set; }

        [JsonPropertyName("entities")]
        public EntityDto[]? Entities { get; set; }

        [JsonPropertyName("board")]
        public BoardDto? Board { get; set; }

        [JsonPropertyName("history")]
        public HistoryDto[]? History { get; set; }

        [JsonPropertyName("activeSyncId")]
        public string? ActiveSyncId { get; set; }

        [JsonPropertyName("confirmedSyncId")]
        public string? ConfirmedSyncId { get; set; }

        [JsonPropertyName("confirmedPackageId")]
        public string? ConfirmedPackageId { get; set; }

        [JsonPropertyName("appliedPreviewId")]
        public string? AppliedPreviewId { get; set; }

        [JsonPropertyName("reconciliationStatus")]
        public string? ReconciliationStatus { get; set; }

        [JsonPropertyName("resolvedPreviewId")]
        public string? ResolvedPreviewId { get; set; }

        [JsonPropertyName("resolutionAction")]
        public string? ResolutionAction { get; set; }

        [JsonPropertyName("resolvedAtUtc")]
        public string? ResolvedAtUtc { get; set; }

        [JsonPropertyName("actualInventoryFingerprint")]
        public string? ActualInventoryFingerprint { get; set; }

        [JsonPropertyName("reconciliationReason")]
        public string? ReconciliationReason { get; set; }

        [JsonPropertyName("identitySchemaVersion")]
        public string? IdentitySchemaVersion { get; set; }

        [JsonPropertyName("identities")]
        public IdentityDto[]? Identities { get; set; }
    }

    private sealed class IdentityDto
    {
        [JsonPropertyName("solidWorksComponentId")]
        public int SolidWorksComponentId { get; set; }

        [JsonPropertyName("bridgeOccurrenceId")]
        public string? BridgeOccurrenceId { get; set; }

        [JsonPropertyName("bridgeComponentId")]
        public string? BridgeComponentId { get; set; }

        [JsonPropertyName("bodyOrdinal")]
        public int BodyOrdinal { get; set; }

        [JsonPropertyName("bridgeSyncId")]
        public string? BridgeSyncId { get; set; }

        [JsonPropertyName("partFileName")]
        public string? PartFileName { get; set; }
    }

    private sealed class EntityDto
    {
        [JsonPropertyName("componentId")]
        public string? ComponentId { get; set; }

        [JsonPropertyName("bodyOrdinal")]
        public int BodyOrdinal { get; set; }

        [JsonPropertyName("designator")]
        public string? Designator { get; set; }

        [JsonPropertyName("occurrenceName")]
        public string? OccurrenceName { get; set; }

        [JsonPropertyName("nativePartFileName")]
        public string? NativePartFileName { get; set; }

        [JsonPropertyName("appliedTransform")]
        public double[]? AppliedTransform { get; set; }

        [JsonPropertyName("status")]
        public string? Status { get; set; }
    }

    private sealed class BoardDto
    {
        [JsonPropertyName("occurrenceName")]
        public string? OccurrenceName { get; set; }

        [JsonPropertyName("nativePartFileName")]
        public string? NativePartFileName { get; set; }

        [JsonPropertyName("appliedTransform")]
        public double[]? AppliedTransform { get; set; }
    }

    private sealed class InventoryDto
    {
        [JsonPropertyName("entities")]
        public EntityDto[]? Entities { get; set; }

        [JsonPropertyName("board")]
        public BoardDto? Board { get; set; }
    }

    private sealed class HistoryDto
    {
        [JsonPropertyName("syncId")]
        public string? SyncId { get; set; }

        [JsonPropertyName("packageId")]
        public string? PackageId { get; set; }

        [JsonPropertyName("previousConfirmedSyncId")]
        public string? PreviousConfirmedSyncId { get; set; }

        [JsonPropertyName("timestampUtc")]
        public string? TimestampUtc { get; set; }

        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("resultStatus")]
        public string? ResultStatus { get; set; }

        [JsonPropertyName("verified")]
        public bool Verified { get; set; }

        [JsonPropertyName("recovered")]
        public bool Recovered { get; set; }

        [JsonPropertyName("reason")]
        public string? Reason { get; set; }

        [JsonPropertyName("changes")]
        public ChangeDto[]? Changes { get; set; }

        [JsonPropertyName("before")]
        public InventoryDto? Before { get; set; }

        [JsonPropertyName("after")]
        public InventoryDto? After { get; set; }
    }

    private sealed class ChangeDto
    {
        [JsonPropertyName("category")]
        public string? Category { get; set; }

        [JsonPropertyName("key")]
        public string? Key { get; set; }

        [JsonPropertyName("componentId")]
        public string? ComponentId { get; set; }

        [JsonPropertyName("bodyOrdinal")]
        public int? BodyOrdinal { get; set; }

        [JsonPropertyName("reason")]
        public string? Reason { get; set; }

        [JsonPropertyName("before")]
        public EntityDto? Before { get; set; }

        [JsonPropertyName("after")]
        public EntityDto? After { get; set; }

        [JsonPropertyName("boardBefore")]
        public BoardDto? BoardBefore { get; set; }

        [JsonPropertyName("boardAfter")]
        public BoardDto? BoardAfter { get; set; }
    }
}
