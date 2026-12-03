namespace EcadMcadBridge.Core.Snapshots;

/// <summary>
/// One immutable revision of a board snapshot. A revision is never rewritten: the store only appends
/// new revision files, and an unchanged board reuses the existing revision.
/// </summary>
public sealed class BoardSnapshotRevision
{
    public const string SchemaName = "ecad-mcad-bridge/snapshot-revision";

    public const string SchemaVersionValue = "1.0.0";

    public const string PreparedGeometry = "prepared";

    public const string PartialGeometry = "partial";

    public const string MissingGeometry = "missing";

    public string Schema { get; init; } = SchemaName;

    public string SchemaVersion { get; init; } = SchemaVersionValue;

    /// <summary>Identity of this snapshot revision.</summary>
    public Guid SnapshotId { get; init; }

    /// <summary>One-based revision number inside the board's history.</summary>
    public int Revision { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>Altium project file name only; no absolute user path is stored.</summary>
    public string ProjectName { get; init; } = string.Empty;

    /// <summary>Altium PCB file name only; no absolute user path is stored.</summary>
    public string BoardName { get; init; } = string.Empty;

    /// <summary>SHA-256 of the saved PCB document bytes at export time.</summary>
    public string DocumentSha256 { get; init; } = string.Empty;

    /// <summary>Stable hash of the board content without per-export timestamps.</summary>
    public string ContentFingerprint { get; init; } = string.Empty;

    public int ComponentCount { get; init; }

    public int ComponentsWithGeometry { get; init; }

    /// <summary>One of <see cref="PreparedGeometry"/>, <see cref="PartialGeometry"/>, <see cref="MissingGeometry"/>.</summary>
    public string GeometryStatus { get; init; } = MissingGeometry;

    /// <summary>Operator note stored with the revision; never overwritten later.</summary>
    public string Comment { get; init; } = string.Empty;

    /// <summary>Exchange Package produced by the export of this revision.</summary>
    public Guid PackageId { get; init; }

    /// <summary>Export outcome recorded when the revision was created.</summary>
    public string ExportStatus { get; init; } = string.Empty;

    public string CreatedText => CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    public string RevisionText => "rev " + Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Caller-supplied revision data; revision number, id and time are assigned by the store.</summary>
public sealed class BoardSnapshotRevisionDraft
{
    public DateTimeOffset CreatedAtUtc { get; init; }

    public string ProjectName { get; init; } = string.Empty;

    public string BoardName { get; init; } = string.Empty;

    public string DocumentSha256 { get; init; } = string.Empty;

    public string ContentFingerprint { get; init; } = string.Empty;

    public int ComponentCount { get; init; }

    public int ComponentsWithGeometry { get; init; }

    public string GeometryStatus { get; init; } = BoardSnapshotRevision.MissingGeometry;

    public string Comment { get; init; } = string.Empty;

    public Guid PackageId { get; init; }

    public string ExportStatus { get; init; } = string.Empty;
}

/// <summary>Outcome of appending one draft to a board's history.</summary>
public sealed record BoardSnapshotAppendResult(
    bool IsSuccess,
    bool Created,
    BoardSnapshotRevision? Revision,
    string Message)
{
    public static BoardSnapshotAppendResult Failed(string message) => new(false, false, null, message);
}
