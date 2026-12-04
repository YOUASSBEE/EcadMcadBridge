using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using EcadMcadBridge.Core.Diagnostics;
using PCB;

namespace EcadMcadBridge.Altium.Adapter;

/// <summary>
/// Temporary BRIDGE-000163 diagnostic: reads every component body's SnapPoint data from the
/// running Altium process. It never mutates the board, components, models or documents.
/// </summary>
internal static class SnapProbe
{
    public const string Task = "BRIDGE-000163";
    public const string Schema = "ecad-mcad-bridge/br163-snap-probe";

    public static string Run(string? outputPath = null)
    {
        var target = outputPath;
        if (string.IsNullOrWhiteSpace(target))
        {
            target = Environment.GetEnvironmentVariable("BRIDGE_SNAP_PROBE_OUTPUT");
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            target = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "EcadMcadBridge",
                "Diagnostics",
                Task,
                "snap-probe.json");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);

        var warnings = new List<string>();
        var server = PCB.GlobalVars.PCBServer;
        if (server is null)
            throw new InvalidOperationException("The PCB server is not running.");

        var board = server.GetCurrentPCBBoard();
        if (board is null)
            throw new InvalidOperationException("No PCB board is open.");

        var boardFileName = board.GetState_FileName() ?? string.Empty;
        var boardPath = string.IsNullOrWhiteSpace(boardFileName)
            ? null
            : Path.GetFullPath(boardFileName);
        var boardSha = TrySha256(boardPath, warnings);

        var bodies = new List<SnapBodyRecord>();
        var iterator = board.BoardIterator_Create();
        if (iterator is null)
            throw new InvalidOperationException("The component body iterator is unavailable.");

        try
        {
            iterator.AddFilter_ObjectSet(new TObjectSet { TObjectId.eComponentBodyObject });
            iterator.AddFilter_Method(TIterationMethod.eProcessAll);

            var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var primitive = iterator.FirstPCBObject(); primitive is not null; primitive = iterator.NextPCBObject())
            {
                if (primitive is not IPCB_ComponentBody body)
                    continue;

                var record = ReadBody(body, ordinals);
                bodies.Add(record);
            }
        }
        finally
        {
            board.BoardIterator_Destroy(ref iterator);
        }

        var report = new SnapProbeReport
        {
            Schema = Schema,
            SchemaVersion = "1.0.0",
            Task = Task,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            BoardFileName = Path.GetFileName(boardFileName),
            BoardPath = boardPath,
            BoardSha256 = boardSha,
            BodyCount = bodies.Count,
            Bodies = bodies,
            Warnings = warnings,
        };

        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
        });
        File.WriteAllText(target, json + Environment.NewLine);
        return Path.GetFullPath(target);
    }

    private static SnapBodyRecord ReadBody(IPCB_ComponentBody body, Dictionary<string, int> ordinals)
    {
        var record = new SnapBodyRecord
        {
            ReadStatus = "ok",
            Snaps = Array.Empty<SnapPointRecord>(),
            SnapsSecondRead = Array.Empty<SnapPointRecord>(),
        };

        IPCB_Component? component = null;
        try
        {
            component = body.GetState_Component();
        }
        catch (Exception ex)
        {
            record.ReadStatus = "component_error:" + ex.GetType().Name;
        }

        if (component is not null)
        {
            try
            {
                record.Designator = component.GetState_Name()?.GetState_Text() ?? string.Empty;
                record.ComponentUniqueId = component.GetState_UniqueId()?.ToString() ?? string.Empty;
                record.ComponentSourceUniqueId = component.GetState_SourceUniqueId() ?? string.Empty;
                record.ComponentXiu = component.GetState_XLocation();
                record.ComponentYiu = component.GetState_YLocation();
                record.ComponentXMm = AltiumUnits.IuToMm(record.ComponentXiu);
                record.ComponentYMm = AltiumUnits.IuToMm(record.ComponentYiu);
                record.ComponentRotationDeg = component.GetState_Rotation();
                record.ComponentLayer = (int)component.GetState_Layer();
                record.ComponentFlipped = component.GetState_FlippedOnLayer();
                record.ComponentSide = AltiumBoardSnapshotAdapter.ResolveComponentSide(component).ToString();
                record.Footprint = component.GetState_Pattern();
                record.Comment = component.GetState_Comment()?.GetState_Text();
            }
            catch (Exception ex)
            {
                record.ReadStatus = "component_metadata_error:" + ex.GetType().Name;
            }
        }

        try
        {
            record.BodyUniqueId = body.GetState_UniqueId()?.ToString() ?? string.Empty;
            record.BodyProjection = body.GetBodyProjection().ToString();
            var standoff = body.GetStandoffHeight();
            record.StandoffHeightIu = standoff;
            record.StandoffHeightMm = AltiumUnits.IuToMm(standoff);
            var overall = body.GetOverallHeight();
            record.OverallHeightIu = overall;
            record.OverallHeightMm = AltiumUnits.IuToMm(overall);
        }
        catch (Exception ex)
        {
            record.ReadStatus = "body_metadata_error:" + ex.GetType().Name;
        }

        var key = string.IsNullOrWhiteSpace(record.ComponentUniqueId)
            ? record.Designator
            : record.ComponentUniqueId;
        if (!ordinals.TryGetValue(key, out var ordinal))
            ordinal = 0;
        record.BodyOrdinal = ordinal;
        ordinals[key] = ordinal + 1;
        record.BodyIdentity = record.Designator + "[" + ordinal + "]:" + record.BodyUniqueId;

        try
        {
            var model = body.GetModel();
            if (model is null)
            {
                record.ModelPresent = false;
            }
            else
            {
                record.ModelPresent = true;
                ReadModel(model, record);
            }
        }
        catch (Exception ex)
        {
            record.ModelPresent = false;
            record.ModelError = ex.GetType().Name + ": " + ex.Message;
        }

        try
        {
            var count = body.GetState_SnapCount();
            record.SnapCount = count;
            record.Snaps = ReadSnaps(body, count);
            record.SnapsSecondRead = ReadSnaps(body, count);
            record.SnapsStable = SnapSequencesEqual(record.Snaps, record.SnapsSecondRead);
        }
        catch (Exception ex)
        {
            record.SnapReadError = ex.GetType().Name + ": " + ex.Message;
        }

        return record;
    }

    private static void ReadModel(IPCB_Model model, SnapBodyRecord record)
    {
        Try(record, "modelType", () => record.ModelType = model.GetState_ModelType().ToString());
        Try(record, "embed", () => record.ModelEmbed = model.GetEmbed());
        Try(record, "modelSource", () => record.ModelSource = model.GetModelSource().ToString());
        Try(record, "dataSize", () => record.ModelDataSize = model.GetDataSize());
        Try(record, "isEmpty", () => record.ModelIsEmpty = model.IsEmpty());
        Try(record, "isStale", () => record.ModelIsStale = model.IsStale());
        Try(record, "rotation", () => record.ModelRotationDegRaw = model.GetRotation());
        Try(record, "origin", () =>
        {
            var origin = model.GetOrigin();
            record.ModelOriginXIu = origin.X;
            record.ModelOriginYIu = origin.Y;
            record.ModelOriginXMm = AltiumUnits.IuToMm(origin.X);
            record.ModelOriginYMm = AltiumUnits.IuToMm(origin.Y);
        });
        Try(record, "state", () =>
        {
            model.GetState(out var rx, out var ry, out var rz, out var dz);
            record.ModelRotationXDegRaw = rx;
            record.ModelRotationYDegRaw = ry;
            record.ModelRotationZDegRaw = rz;
            record.ModelDzIu = dz;
            record.ModelDzMm = AltiumUnits.IuToMm(dz);
        });
    }

    private static SnapPointRecord[] ReadSnaps(IPCB_ComponentBody body, int count)
    {
        if (count <= 0)
            return Array.Empty<SnapPointRecord>();

        var points = new List<SnapPointRecord>(count);
        for (var index = 0; index < count; index++)
        {
            try
            {
                var point = body.Internal_GetState_SnapPoint(index);
                if (point is null)
                {
                    points.Add(new SnapPointRecord { Index = index, Error = "null" });
                    continue;
                }

                var x = point.GetX();
                var y = point.GetY();
                var z = point.GetZ();
                points.Add(new SnapPointRecord
                {
                    Index = index,
                    XIu = x,
                    YIu = y,
                    ZIu = z,
                    XMm = AltiumUnits.IuToMm(x),
                    YMm = AltiumUnits.IuToMm(y),
                    ZMm = AltiumUnits.IuToMm(z),
                });
            }
            catch (Exception ex)
            {
                points.Add(new SnapPointRecord
                {
                    Index = index,
                    Error = ex.GetType().Name + ": " + ex.Message,
                });
            }
        }

        return points.ToArray();
    }

    private static bool SnapSequencesEqual(SnapPointRecord[] first, SnapPointRecord[] second)
    {
        if (first.Length != second.Length)
            return false;

        for (var index = 0; index < first.Length; index++)
        {
            if (first[index].XIu != second[index].XIu
                || first[index].YIu != second[index].YIu
                || first[index].ZIu != second[index].ZIu)
            {
                return false;
            }
        }

        return true;
    }

    private static void Try(SnapBodyRecord record, string name, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            record.ModelPropertyErrors.Add(name + ":" + ex.GetType().Name);
        }
    }

    private static string? TrySha256(string? path, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            if (!File.Exists(path))
            {
                warnings.Add("Board file is not readable: " + path);
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        catch (Exception ex)
        {
            warnings.Add("Board SHA-256 failed: " + ex.GetType().Name);
            return null;
        }
    }

    private sealed class SnapProbeReport
    {
        public string Schema { get; set; } = string.Empty;
        public string SchemaVersion { get; set; } = string.Empty;
        public string Task { get; set; } = string.Empty;
        public DateTimeOffset CapturedAtUtc { get; set; }
        public string BoardFileName { get; set; } = string.Empty;
        public string? BoardPath { get; set; }
        public string? BoardSha256 { get; set; }
        public int BodyCount { get; set; }
        public IReadOnlyList<SnapBodyRecord> Bodies { get; set; } = Array.Empty<SnapBodyRecord>();
        public IReadOnlyList<string> Warnings { get; set; } = Array.Empty<string>();
    }

    private sealed class SnapBodyRecord
    {
        public string ReadStatus { get; set; } = string.Empty;
        public string Designator { get; set; } = string.Empty;
        public string ComponentUniqueId { get; set; } = string.Empty;
        public string ComponentSourceUniqueId { get; set; } = string.Empty;
        public string BodyUniqueId { get; set; } = string.Empty;
        public string BodyIdentity { get; set; } = string.Empty;
        public int BodyOrdinal { get; set; }
        public int ComponentXiu { get; set; }
        public int ComponentYiu { get; set; }
        public double ComponentXMm { get; set; }
        public double ComponentYMm { get; set; }
        public double ComponentRotationDeg { get; set; }
        public int ComponentLayer { get; set; }
        public bool ComponentFlipped { get; set; }
        public string ComponentSide { get; set; } = string.Empty;
        public string? Footprint { get; set; }
        public string? Comment { get; set; }
        public string BodyProjection { get; set; } = string.Empty;
        public int StandoffHeightIu { get; set; }
        public double StandoffHeightMm { get; set; }
        public int OverallHeightIu { get; set; }
        public double OverallHeightMm { get; set; }
        public bool ModelPresent { get; set; }
        public string? ModelError { get; set; }
        public string? ModelType { get; set; }
        public bool? ModelEmbed { get; set; }
        public string? ModelSource { get; set; }
        public long? ModelDataSize { get; set; }
        public bool? ModelIsEmpty { get; set; }
        public bool? ModelIsStale { get; set; }
        public double? ModelRotationDegRaw { get; set; }
        public int? ModelOriginXIu { get; set; }
        public int? ModelOriginYIu { get; set; }
        public double? ModelOriginXMm { get; set; }
        public double? ModelOriginYMm { get; set; }
        public double? ModelRotationXDegRaw { get; set; }
        public double? ModelRotationYDegRaw { get; set; }
        public double? ModelRotationZDegRaw { get; set; }
        public int? ModelDzIu { get; set; }
        public double? ModelDzMm { get; set; }
        public List<string> ModelPropertyErrors { get; set; } = new();
        public int SnapCount { get; set; }
        public SnapPointRecord[] Snaps { get; set; } = Array.Empty<SnapPointRecord>();
        public SnapPointRecord[] SnapsSecondRead { get; set; } = Array.Empty<SnapPointRecord>();
        public bool SnapsStable { get; set; }
        public string? SnapReadError { get; set; }
    }

    private sealed class SnapPointRecord
    {
        public int Index { get; set; }
        public int XIu { get; set; }
        public int YIu { get; set; }
        public int ZIu { get; set; }
        public double XMm { get; set; }
        public double YMm { get; set; }
        public double ZMm { get; set; }
        public string? Error { get; set; }
    }
}
