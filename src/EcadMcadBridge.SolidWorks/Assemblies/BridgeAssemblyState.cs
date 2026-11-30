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

    public const string SchemaVersionValue = "1.0.0";

    public static string SidePathFor(string assemblyPath) =>
        Path.ChangeExtension(assemblyPath, ".bridge-sync.json");
}

/// <summary>Reads and writes the local Bridge assembly state file.</summary>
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
            || !string.Equals(dto.SchemaVersion, BridgeAssemblyState.SchemaVersionValue, StringComparison.Ordinal))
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
            if (item is null
                || string.IsNullOrWhiteSpace(item.ComponentId)
                || string.IsNullOrWhiteSpace(item.OccurrenceName)
                || string.IsNullOrWhiteSpace(item.NativePartFileName)
                || !TryReadMatrix(item.AppliedTransform, out var transform)
                || !Enum.TryParse<BridgeAssemblyEntityStatus>(item.Status, ignoreCase: false, out var status))
            {
                error = "Bridge assembly state contains an invalid entity.";
                return null;
            }

            entities.Add(new BridgeAssemblyEntity(
                item.ComponentId,
                item.BodyOrdinal,
                item.Designator ?? string.Empty,
                item.OccurrenceName,
                item.NativePartFileName,
                transform,
                status));
        }

        BridgeAssemblyBoardEntity? board = null;
        if (dto.Board is not null)
        {
            if (string.IsNullOrWhiteSpace(dto.Board.OccurrenceName)
                || string.IsNullOrWhiteSpace(dto.Board.NativePartFileName)
                || !TryReadMatrix(dto.Board.AppliedTransform, out var boardTransform))
            {
                error = "Bridge assembly state contains an invalid board entity.";
                return null;
            }

            board = new BridgeAssemblyBoardEntity(
                dto.Board.OccurrenceName,
                dto.Board.NativePartFileName,
                boardTransform);
        }

        return new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            dto.AssemblyFileName,
            entities,
            board);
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
            Entities = state.Entities.Select(item => new EntityDto
            {
                ComponentId = item.ComponentId,
                BodyOrdinal = item.BodyOrdinal,
                Designator = item.Designator,
                OccurrenceName = item.OccurrenceName,
                NativePartFileName = item.NativePartFileName,
                AppliedTransform = Flatten(item.AppliedTransform),
                Status = item.Status.ToString(),
            }).ToArray(),
            Board = state.Board is null
                ? null
                : new BoardDto
                {
                    OccurrenceName = state.Board.OccurrenceName,
                    NativePartFileName = state.Board.NativePartFileName,
                    AppliedTransform = Flatten(state.Board.AppliedTransform),
                },
        };

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(dto, Options), Utf8);
        File.Move(temporary, path, overwrite: true);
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
}
