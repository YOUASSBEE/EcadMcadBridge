using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Snapshots;
using Xunit;

namespace EcadMcadBridge.Core.Tests;

public sealed class SnapshotRevisionTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "EcadMcadBridge.Core.Tests",
        "snapshot-history-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup.
        }
    }

    [Fact]
    public void Fingerprint_IgnoresPerExportTimestamps()
    {
        var first = BoardSnapshotFixture.CreateValid();
        var second = WithSource(first, new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero));

        Assert.Equal(
            BoardSnapshotFingerprint.Compute(first),
            BoardSnapshotFingerprint.Compute(second));
    }

    [Fact]
    public void Fingerprint_ChangesWhenBoardContentChanges()
    {
        var original = BoardSnapshotFixture.CreateValid();
        var changed = WithLayers(original, original.Layers.Take(1).ToArray());

        Assert.NotEqual(
            BoardSnapshotFingerprint.Compute(original),
            BoardSnapshotFingerprint.Compute(changed));
    }

    [Fact]
    public void Store_FirstAppend_CreatesRevisionOne()
    {
        var store = new BoardSnapshotRevisionStore(_root);
        var key = BoardSnapshotRevisionStore.ComputeBoardKey("demo.PrjPcb", "demo.PcbDoc");

        var result = store.Append(key, Draft("fingerprint-a", "First hand-off.", createdAt: Timestamp(1)));

        Assert.True(result.IsSuccess);
        Assert.True(result.Created);
        Assert.NotNull(result.Revision);
        Assert.Equal(1, result.Revision!.Revision);
        Assert.Equal("First hand-off.", result.Revision.Comment);
        Assert.Equal("demo.PrjPcb", result.Revision.ProjectName);
        Assert.Equal("demo.PcbDoc", result.Revision.BoardName);
    }

    [Fact]
    public void Store_SecondAppendAfterBoardChange_CreatesRevisionTwo()
    {
        var store = new BoardSnapshotRevisionStore(_root);
        var key = Key();

        store.Append(key, Draft("fingerprint-a", "First hand-off.", createdAt: Timestamp(1)));
        var second = store.Append(key, Draft("fingerprint-b", "Connector placement changed.", Timestamp(2)));

        Assert.True(second.Created);
        Assert.Equal(2, second.Revision!.Revision);
        Assert.Equal(new[] { 2, 1 }, store.Read(key).Select(item => item.Revision).ToArray());
    }

    [Fact]
    public void Store_RepeatWithoutChanges_ReusesRevision()
    {
        var store = new BoardSnapshotRevisionStore(_root);
        var key = Key();

        var first = store.Append(key, Draft("fingerprint-a", "First hand-off.", Timestamp(1)));
        var repeat = store.Append(key, Draft("fingerprint-a", "First hand-off.", Timestamp(2)));

        Assert.True(repeat.IsSuccess);
        Assert.False(repeat.Created);
        Assert.Equal(first.Revision!.Revision, repeat.Revision!.Revision);
        Assert.Equal(first.Revision.SnapshotId, repeat.Revision.SnapshotId);
        Assert.Single(store.Read(key));
    }

    [Fact]
    public void Store_RepeatWithNewComment_KeepsImmutableComment()
    {
        var store = new BoardSnapshotRevisionStore(_root);
        var key = Key();

        store.Append(key, Draft("fingerprint-a", "First hand-off.", Timestamp(1)));
        var repeat = store.Append(key, Draft("fingerprint-a", "A different note.", Timestamp(2)));

        Assert.False(repeat.Created);
        Assert.Equal("First hand-off.", repeat.Revision!.Comment);
        Assert.Contains("immutable", repeat.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Store_ExistingRevisionFiles_AreNeverRewritten()
    {
        var store = new BoardSnapshotRevisionStore(_root);
        var key = Key();

        store.Append(key, Draft("fingerprint-a", "First hand-off.", Timestamp(1)));
        var firstPath = Directory.GetFiles(store.GetBoardDirectory(key), "revision-*.json").Single();
        var firstBytes = File.ReadAllBytes(firstPath);

        store.Append(key, Draft("fingerprint-b", "Second hand-off.", Timestamp(2)));

        Assert.Equal(firstBytes, File.ReadAllBytes(firstPath));
        Assert.Equal(2, Directory.GetFiles(store.GetBoardDirectory(key), "revision-*.json").Length);
    }

    [Fact]
    public void Store_History_IsNewestFirst_AndSurvivesReload()
    {
        var store = new BoardSnapshotRevisionStore(_root);
        var key = Key();
        store.Append(key, Draft("fingerprint-a", "One.", Timestamp(1)));
        store.Append(key, Draft("fingerprint-b", "Two.", Timestamp(2)));
        store.Append(key, Draft("fingerprint-c", "Three.", Timestamp(3)));

        var reloaded = new BoardSnapshotRevisionStore(_root).Read(key);

        Assert.Equal(new[] { 3, 2, 1 }, reloaded.Select(item => item.Revision).ToArray());
        Assert.Equal(new[] { "Three.", "Two.", "One." }, reloaded.Select(item => item.Comment).ToArray());
    }

    [Fact]
    public void Store_InvalidBoardKey_Fails()
    {
        var store = new BoardSnapshotRevisionStore(_root);

        var result = store.Append("../escape", Draft("fingerprint-a", "x", Timestamp(1)));

        Assert.False(result.IsSuccess);
        Assert.Empty(store.Read("../escape"));
    }

    [Fact]
    public void Store_MissingFingerprint_Fails()
    {
        var store = new BoardSnapshotRevisionStore(_root);

        var result = store.Append(Key(), Draft(string.Empty, "x", Timestamp(1)));

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public void BoardKey_IsStableAndPathFree()
    {
        var first = BoardSnapshotRevisionStore.ComputeBoardKey("Demo.PrjPcb", "Demo.PcbDoc");
        var second = BoardSnapshotRevisionStore.ComputeBoardKey("demo.prjpcb", "demo.pcbdoc");

        Assert.Equal(first, second);
        Assert.Equal(16, first.Length);
        Assert.True(BoardSnapshotRevisionStore.IsValidBoardKey(first));
    }

    [Fact]
    public void NormalizeComment_TrimsAndLimitsLength()
    {
        Assert.Equal("note", BoardSnapshotRevisionStore.NormalizeComment("  note\r\n"));
        Assert.Equal(BoardSnapshotRevisionStore.CommentLengthLimit,
            BoardSnapshotRevisionStore.NormalizeComment(new string('x', 2000)).Length);
    }

    private static DateTimeOffset Timestamp(int hour) =>
        new(2026, 12, 1, hour, 0, 0, TimeSpan.Zero);

    private static string Key() =>
        BoardSnapshotRevisionStore.ComputeBoardKey("demo.PrjPcb", "demo.PcbDoc");

    private static BoardSnapshotRevisionDraft Draft(string fingerprint, string comment, DateTimeOffset createdAt) =>
        new()
        {
            CreatedAtUtc = createdAt,
            ProjectName = "demo.PrjPcb",
            BoardName = "demo.PcbDoc",
            DocumentSha256 = "abc123",
            ContentFingerprint = fingerprint,
            ComponentCount = 42,
            ComponentsWithGeometry = 40,
            GeometryStatus = BoardSnapshotRevision.PartialGeometry,
            Comment = comment,
            PackageId = Guid.NewGuid(),
            ExportStatus = "Completed",
        };

    private static BoardSnapshot WithSource(BoardSnapshot snapshot, DateTimeOffset exportedAt) =>
        new()
        {
            Source = new BoardSnapshotSource
            {
                Cad = snapshot.Source.Cad,
                CadVersion = snapshot.Source.CadVersion,
                DocumentFileName = snapshot.Source.DocumentFileName,
                ExportedAtUtc = exportedAt,
                ToolVersion = "9.9.9",
            },
            SourceUnits = snapshot.SourceUnits,
            Units = snapshot.Units,
            Properties = snapshot.Properties,
            Outline = snapshot.Outline,
            Layers = snapshot.Layers,
            Components = snapshot.Components,
            PadStacks = snapshot.PadStacks,
            Pads = snapshot.Pads,
            Nets = snapshot.Nets,
            Tracks = snapshot.Tracks,
            Vias = snapshot.Vias,
            Regions = snapshot.Regions,
            Texts = snapshot.Texts,
        };

    private static BoardSnapshot WithLayers(BoardSnapshot snapshot, IReadOnlyList<LayerRef> layers) =>
        new()
        {
            Source = snapshot.Source,
            SourceUnits = snapshot.SourceUnits,
            Units = snapshot.Units,
            Properties = snapshot.Properties,
            Outline = snapshot.Outline,
            Layers = layers,
            Components = snapshot.Components,
            PadStacks = snapshot.PadStacks,
            Pads = snapshot.Pads,
            Nets = snapshot.Nets,
            Tracks = snapshot.Tracks,
            Vias = snapshot.Vias,
            Regions = snapshot.Regions,
            Texts = snapshot.Texts,
        };
}
