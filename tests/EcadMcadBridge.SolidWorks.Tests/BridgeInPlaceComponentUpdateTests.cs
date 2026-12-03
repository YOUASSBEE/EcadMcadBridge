using EcadMcadBridge.SolidWorks.Assemblies;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeInPlaceComponentUpdateTests
{
    private static readonly string BoxA = "0,0,0,10,20,5";
    private static readonly string BoxB = "0,0,0,30,5,2";
    private static readonly string BoxC = "0,0,0,7,8,9";
    private static readonly string BoxNew = "0,0,0,12,22,6";

    [Fact]
    public void OneChangedComponent_UpdatesOnlyIt()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA),
            Occurrence("component-1", 0, "part-b.SLDPRT", "t1", 1, BoxB),
            Occurrence("component-2", 0, "part-c.SLDPRT", "t2", 1, BoxC));
        var expected = Expected(access, changedIndex: 1);
        var newPart = NewPart(temp.Path, "new-b.SLDPRT");
        access.Geometry[newPart] = (1, BoxNew);

        var result = new BridgeInPlaceComponentUpdateService().Update(
            "assembly.SLDASM", expected, Known(), Previous(access), access,
            importPart: _ => newPart);

        Assert.Equal(BridgeInPlaceUpdateStatus.Updated, result.Status);
        Assert.True(result.Saved);
        Assert.True(result.Reopened);
        Assert.Equal(newPart, access.Occurrences[OccurrenceName("component-1", 0)].PartPath);
        Assert.Equal("part-a.SLDPRT", access.Occurrences[OccurrenceName("component-0", 0)].PartPath);
        Assert.Equal("part-c.SLDPRT", access.Occurrences[OccurrenceName("component-2", 0)].PartPath);
        Assert.Equal("t0", access.Occurrences[OccurrenceName("component-0", 0)].Transform);
        Assert.Equal("t2", access.Occurrences[OccurrenceName("component-2", 0)].Transform);
        Assert.Equal(BoxA, access.Occurrences[OccurrenceName("component-0", 0)].BoundingBox);
    }

    [Fact]
    public void Reconcile_DetectsChangedGeometry()
    {
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA));
        var expected = Expected(access, changedIndex: null);
        var changed = expected
            .Select(item => item.ComponentId == "component-0"
                ? item with { GeometryFingerprint = "1|" + BoxNew }
                : item)
            .ToArray();

        var reconciliation = new BridgeInPlaceComponentUpdateService().Reconcile(
            access.Read("assembly.SLDASM", false)!, changed, Known(),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [OccurrenceName("component-0", 0)] = "1|" + BoxA,
            });

        var entry = Assert.Single(reconciliation.Entries);
        Assert.Equal(BridgeOccurrenceClassification.Changed, entry.Classification);
    }

    [Fact]
    public void AddedComponent_IsAdded()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA));
        var expected = new[]
        {
            Expected(access, changedIndex: null)[0],
            new BridgeExpectedComponent("component-1", 0, "artifact-b", NewPart(temp.Path, "b.SLDPRT"), "1|" + BoxB),
        };
        access.Geometry[expected[1].NewPartPath] = (1, BoxB);

        var result = new BridgeInPlaceComponentUpdateService().Update(
            "assembly.SLDASM", expected, Known(), Previous(access), access,
            importPart: component => component.NewPartPath);

        Assert.Equal(BridgeInPlaceUpdateStatus.Updated, result.Status);
        Assert.True(access.Occurrences.ContainsKey(OccurrenceName("component-1", 0)));
    }

    [Fact]
    public void RemovedComponent_IsRemovedByConfirmedIdentity()
    {
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA),
            Occurrence("component-1", 0, "part-b.SLDPRT", "t1", 1, BoxB));
        var expected = Expected(access, changedIndex: null)
            .Where(item => item.ComponentId == "component-0")
            .ToArray();

        var result = new BridgeInPlaceComponentUpdateService().Update(
            "assembly.SLDASM", expected, Known(), Previous(access), access,
            importPart: component => component.NewPartPath);

        Assert.Equal(BridgeInPlaceUpdateStatus.Updated, result.Status);
        Assert.False(access.Occurrences.ContainsKey(OccurrenceName("component-1", 0)));
    }

    [Fact]
    public void IdentityConflict_IsBlocked()
    {
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA));
        var expected = new[]
        {
            Expected(access, changedIndex: null)[0],
            Expected(access, changedIndex: null)[0],
        };

        var result = new BridgeInPlaceComponentUpdateService().Update(
            "assembly.SLDASM", expected, Known(), Previous(access), access,
            importPart: component => component.NewPartPath);

        Assert.Equal(BridgeInPlaceUpdateStatus.Blocked, result.Status);
    }

    [Fact]
    public void UnknownOccurrence_IsBlocked()
    {
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA),
            new BridgeOccurrenceSnapshot("USER-PART", "user.SLDPRT", "t9", 1, BoxC));
        var expected = new[] { Expected(access, changedIndex: null)[0] };

        var result = new BridgeInPlaceComponentUpdateService().Update(
            "assembly.SLDASM", expected, Known(), Previous(access), access,
            importPart: component => component.NewPartPath);

        Assert.Equal(BridgeInPlaceUpdateStatus.Blocked, result.Status);
    }

    [Fact]
    public void WrongNewGeometry_DoesNotReplaceAndIsMismatch()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA));
        var expected = Expected(access, changedIndex: 0);
        var newPart = NewPart(temp.Path, "wrong.SLDPRT");
        access.Geometry[newPart] = (1, BoxC);

        var result = new BridgeInPlaceComponentUpdateService().Update(
            "assembly.SLDASM", expected, Known(), Previous(access), access,
            importPart: _ => newPart);

        Assert.Equal(BridgeInPlaceUpdateStatus.GeometryMismatch, result.Status);
        Assert.Equal("part-a.SLDPRT", access.Occurrences[OccurrenceName("component-0", 0)].PartPath);
        Assert.False(result.Saved);
    }

    [Fact]
    public void ReplaceFailure_IsImportFailed()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA));
        access.ReplaceSucceeds = false;
        var newPart = NewPart(temp.Path, "new.SLDPRT");
        access.Geometry[newPart] = (1, BoxNew);

        var result = new BridgeInPlaceComponentUpdateService().Update(
            "assembly.SLDASM", Expected(access, changedIndex: 0), Known(), Previous(access), access,
            importPart: _ => newPart);

        Assert.Equal(BridgeInPlaceUpdateStatus.ImportFailed, result.Status);
    }

    [Fact]
    public void SaveFailure_IsImportFailed()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA));
        access.SaveSucceeds = false;
        var newPart = NewPart(temp.Path, "new.SLDPRT");
        access.Geometry[newPart] = (1, BoxNew);

        var result = new BridgeInPlaceComponentUpdateService().Update(
            "assembly.SLDASM", Expected(access, changedIndex: 0), Known(), Previous(access), access,
            importPart: _ => newPart);

        Assert.Equal(BridgeInPlaceUpdateStatus.ImportFailed, result.Status);
        Assert.False(result.Saved);
    }

    [Fact]
    public void ReopenFailure_IsImportedUnverified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA));
        access.ReopenReadable = false;
        var newPart = NewPart(temp.Path, "new.SLDPRT");
        access.Geometry[newPart] = (1, BoxNew);

        var result = new BridgeInPlaceComponentUpdateService().Update(
            "assembly.SLDASM", Expected(access, changedIndex: 0), Known(), Previous(access), access,
            importPart: _ => newPart);

        Assert.Equal(BridgeInPlaceUpdateStatus.ImportedUnverified, result.Status);
        Assert.True(result.Saved);
        Assert.False(result.Reopened);
    }

    [Fact]
    public void RepeatAfterUpdate_IsNoOp()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA),
            Occurrence("component-1", 0, "part-b.SLDPRT", "t1", 1, BoxB));
        var newPart = NewPart(temp.Path, "new-b.SLDPRT");
        access.Geometry[newPart] = (1, BoxNew);
        var expected = Expected(access, changedIndex: 1);
        var service = new BridgeInPlaceComponentUpdateService();

        var first = service.Update("assembly.SLDASM", expected, Known(), Previous(access), access,
            importPart: _ => newPart);
        var previous = Previous(access);
        var second = service.Update("assembly.SLDASM", expected, Known(), previous, access,
            importPart: _ => newPart);

        Assert.Equal(BridgeInPlaceUpdateStatus.Updated, first.Status);
        Assert.Equal(BridgeInPlaceUpdateStatus.NoOp, second.Status);
    }

    [Fact]
    public void ReplaceThatRenamesOccurrence_IsStillVerified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA),
            Occurrence("component-1", 0, "part-b.SLDPRT", "t1", 1, BoxB));
        access.RenameOnReplace = true;
        var newPart = NewPart(temp.Path, "new-a.SLDPRT");
        access.Geometry[newPart] = (1, BoxNew);

        var result = new BridgeInPlaceComponentUpdateService().Update(
            "assembly.SLDASM", Expected(access, changedIndex: 0), Known(), Previous(access), access,
            importPart: _ => newPart);

        Assert.Equal(BridgeInPlaceUpdateStatus.Updated, result.Status);
        Assert.Single(access.Occurrences.Values, item =>
            string.Equals(item.PartPath, newPart, StringComparison.OrdinalIgnoreCase));
        Assert.Equal("part-b.SLDPRT", access.Occurrences[OccurrenceName("component-1", 0)].PartPath);
    }

    [Fact]
    public void RepeatAfterPartialFailure_DoesNotDuplicate()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var access = FakeAccess.Create(
            Occurrence("component-0", 0, "part-a.SLDPRT", "t0", 1, BoxA));
        var newPart = NewPart(temp.Path, "new-a.SLDPRT");
        access.Geometry[newPart] = (1, BoxNew);
        var expected = Expected(access, changedIndex: 0);
        var service = new BridgeInPlaceComponentUpdateService();
        access.ReplaceSucceeds = false;
        var failed = service.Update("assembly.SLDASM", expected, Known(), Previous(access), access,
            importPart: _ => newPart);

        access.ReplaceSucceeds = true;
        var recovered = service.Update("assembly.SLDASM", expected, Known(), Previous(access), access,
            importPart: _ => newPart);

        Assert.Equal(BridgeInPlaceUpdateStatus.ImportFailed, failed.Status);
        Assert.Equal(BridgeInPlaceUpdateStatus.Updated, recovered.Status);
        Assert.Single(access.Occurrences);
    }

    private static BridgeAssemblyReconciliationResult Reconcile(
        BridgeInPlaceComponentUpdateService service,
        FakeAccess access,
        IReadOnlyList<BridgeExpectedComponent> expected) =>
        service.Reconcile(access.Read("assembly.SLDASM", false)!, expected, Known(), Previous(access));

    private static BridgeExpectedComponent[] Expected(FakeAccess access, int? changedIndex)
    {
        var result = new List<BridgeExpectedComponent>();
        var index = 0;
        foreach (var (componentId, bodyOrdinal) in Known())
        {
            if (!access.Occurrences.TryGetValue(OccurrenceName(componentId, bodyOrdinal), out var snapshot))
            {
                index++;
                continue;
            }

            var fingerprint = index == changedIndex ? "1|" + BoxNew : "1|" + snapshot.BoundingBox;
            result.Add(new BridgeExpectedComponent(componentId, bodyOrdinal, "artifact-" + index,
                OccurrenceName(componentId, bodyOrdinal) + ".SLDPRT", fingerprint));
            index++;
        }

        return result.ToArray();
    }

    private static List<(string ComponentId, int BodyOrdinal)> Known() =>
        new()
        {
            ("component-0", 0),
            ("component-1", 0),
            ("component-2", 0),
        };

    private static Dictionary<string, string> Previous(FakeAccess access) =>
        access.Occurrences.ToDictionary(
            item => item.Key,
            item => item.Value.SolidBodyCount.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    "|" + item.Value.BoundingBox,
            StringComparer.Ordinal);

    private static BridgeOccurrenceSnapshot Occurrence(
        string componentId,
        int bodyOrdinal,
        string partPath,
        string transform,
        int solid,
        string box) =>
        new(OccurrenceName(componentId, bodyOrdinal), partPath, transform, solid, box);

    private static string OccurrenceName(string componentId, int bodyOrdinal) =>
        BridgeInPlaceComponentUpdateService.OccurrenceName(componentId, bodyOrdinal);

    private static string NewPart(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, "SLDPRT");
        return path;
    }

    private sealed class FakeAccess : IBridgeAssemblyAccess
    {
        public Dictionary<string, BridgeOccurrenceSnapshot> Occurrences { get; } =
            new(StringComparer.Ordinal);

        public Dictionary<string, (int Solid, string Box)> Geometry { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        public bool ReplaceSucceeds { get; set; } = true;

        public bool AddSucceeds { get; set; } = true;

        public bool RemoveSucceeds { get; set; } = true;

        public bool SaveSucceeds { get; set; } = true;

        public bool ReopenReadable { get; set; } = true;

        public bool RenameOnReplace { get; set; }

        public static FakeAccess Create(params BridgeOccurrenceSnapshot[] occurrences)
        {
            var access = new FakeAccess();
            foreach (var occurrence in occurrences)
                access.Occurrences[occurrence.OccurrenceName] = occurrence;
            return access;
        }

        public IReadOnlyList<BridgeOccurrenceSnapshot>? Read(string assemblyPath, bool reopen)
        {
            if (reopen && !ReopenReadable)
                return null;
            return Occurrences.Values.ToArray();
        }

        public (int Solid, string Box) ReadPartGeometry(string partPath) =>
            Geometry.TryGetValue(partPath, out var geometry) ? geometry : (0, string.Empty);

        public bool ReplaceOccurrence(string assemblyPath, string occurrenceName, string newPartPath)
        {
            if (!ReplaceSucceeds || !Occurrences.TryGetValue(occurrenceName, out var occurrence))
                return false;
            if (!Geometry.TryGetValue(newPartPath, out var geometry))
                return false;
            if (RenameOnReplace)
            {
                Occurrences.Remove(occurrenceName);
                var renamed = Path.GetFileNameWithoutExtension(newPartPath) + "-1";
                Occurrences[renamed] = occurrence with
                {
                    OccurrenceName = renamed,
                    PartPath = newPartPath,
                    SolidBodyCount = geometry.Solid,
                    BoundingBox = geometry.Box,
                };
                return true;
            }

            Occurrences[occurrenceName] = occurrence with
            {
                PartPath = newPartPath,
                SolidBodyCount = geometry.Solid,
                BoundingBox = geometry.Box,
            };
            return true;
        }

        public bool AddOccurrence(string assemblyPath, string occurrenceName, string partPath)
        {
            if (!AddSucceeds || !Geometry.TryGetValue(partPath, out var geometry))
                return false;
            Occurrences[occurrenceName] =
                new BridgeOccurrenceSnapshot(occurrenceName, partPath, "t-added", geometry.Solid, geometry.Box);
            return true;
        }

        public bool RemoveOccurrence(string assemblyPath, string occurrenceName)
        {
            if (!RemoveSucceeds)
                return false;
            return Occurrences.Remove(occurrenceName);
        }

        public bool Save(string assemblyPath) => SaveSucceeds;
    }
}
