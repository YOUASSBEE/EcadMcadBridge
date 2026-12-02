using EcadMcadBridge.SolidWorks.Assemblies;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

/// <summary>
/// BRIDGE-000085 Stage A regression tests: orchestration contract for the runtime fixture
/// (A1+A2 share Part A, B1, C1). They use a fake CAD boundary and are not runtime evidence.
/// </summary>
public sealed class BridgeAssemblyRuntimeValidationTests
{
    private static readonly string BoxA = "0,0,0,10,20,5";
    private static readonly string BoxA2 = "0,0,0,12,22,6";
    private static readonly string BoxB = "0,0,0,30,5,2";
    private static readonly string BoxC = "0,0,0,7,8,9";

    [Fact]
    public void ReplaceOneOccurrence_LeavesOtherInstanceOfSamePart()
    {
        var access = Fixture.Create();
        var newPart = Fixture.NewPart("PartA2.SLDPRT");

        var replaced = access.ReplaceOccurrence("assembly.SLDASM", "A1", newPart);

        Assert.True(replaced);
        Assert.Equal(newPart, access.Occurrences["A1"].PartPath);
        Assert.Equal("PartA.SLDPRT", access.Occurrences["A2"].PartPath);
        Assert.Equal("PartB.SLDPRT", access.Occurrences["B1"].PartPath);
        Assert.Equal("PartC.SLDPRT", access.Occurrences["C1"].PartPath);
        Assert.Equal("tA1", access.Occurrences["A1"].Transform);
        Assert.Equal("tA2", access.Occurrences["A2"].Transform);
    }

    [Fact]
    public void DeleteOneOccurrence_LeavesOtherInstanceOfSamePart()
    {
        var access = Fixture.Create();

        var removed = access.RemoveOccurrence("assembly.SLDASM", "A1");

        Assert.True(removed);
        Assert.False(access.Occurrences.ContainsKey("A1"));
        Assert.True(access.Occurrences.ContainsKey("A2"));
        Assert.Equal("PartA.SLDPRT", access.Occurrences["A2"].PartPath);
        Assert.Equal("tA2", access.Occurrences["A2"].Transform);
        Assert.Equal(3, access.Occurrences.Count);
    }

    [Fact]
    public void SaveReopen_PreservesCompositionAfterReplace()
    {
        var access = Fixture.Create();
        var newPart = Fixture.NewPart("PartA2.SLDPRT");
        Assert.True(access.ReplaceOccurrence("assembly.SLDASM", "A1", newPart));
        Assert.True(access.Save("assembly.SLDASM"));

        var reopened = access.Read("assembly.SLDASM", reopen: true);

        Assert.NotNull(reopened);
        var byName = reopened!.ToDictionary(item => item.OccurrenceName, StringComparer.Ordinal);
        Assert.Equal(4, byName.Count);
        Assert.Equal(newPart, byName["A1"].PartPath);
        Assert.Equal("PartA.SLDPRT", byName["A2"].PartPath);
        Assert.Equal("tA1", byName["A1"].Transform);
        Assert.Equal("tA2", byName["A2"].Transform);
    }

    [Fact]
    public void SaveReopen_PreservesCompositionAfterDelete()
    {
        var access = Fixture.Create();
        Assert.True(access.RemoveOccurrence("assembly.SLDASM", "A1"));
        Assert.True(access.Save("assembly.SLDASM"));

        var reopened = access.Read("assembly.SLDASM", reopen: true);

        Assert.NotNull(reopened);
        Assert.Equal(3, reopened!.Count);
        Assert.DoesNotContain(reopened, item => item.OccurrenceName == "A1");
        Assert.Contains(reopened, item => item.OccurrenceName == "A2");
    }

    [Fact]
    public void RepeatSynchronization_IsNoOpAndDoesNotReplace()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var newA = WritePart(temp.Path, "PartA2.SLDPRT");
        var partB = WritePart(temp.Path, "B.SLDPRT");
        var partC = WritePart(temp.Path, "C.SLDPRT");
        var access = new RepeatFake(new Dictionary<string, (string Part, string Transform, string Box)>(StringComparer.Ordinal)
        {
            [BridgeInPlaceComponentUpdateService.OccurrenceName("component-a", 0)] = ("PartA.SLDPRT", "tA", BoxA),
            [BridgeInPlaceComponentUpdateService.OccurrenceName("component-b", 0)] = (partB, "tB", BoxB),
            [BridgeInPlaceComponentUpdateService.OccurrenceName("component-c", 0)] = (partC, "tC", BoxC),
        });
        access.Geometry[newA] = (1, BoxA2);
        access.Geometry[partB] = (1, BoxB);
        access.Geometry[partC] = (1, BoxC);
        var expected = new[]
        {
            new BridgeExpectedComponent("component-a", 0, "artifact-a2", newA, "1|" + BoxA2),
            new BridgeExpectedComponent("component-b", 0, "artifact-b", partB, "1|" + BoxB),
            new BridgeExpectedComponent("component-c", 0, "artifact-c", partC, "1|" + BoxC),
        };
        var previous = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [BridgeInPlaceComponentUpdateService.OccurrenceName("component-a", 0)] = "1|" + BoxA,
            [BridgeInPlaceComponentUpdateService.OccurrenceName("component-b", 0)] = "1|" + BoxB,
            [BridgeInPlaceComponentUpdateService.OccurrenceName("component-c", 0)] = "1|" + BoxC,
        };
        var service = new BridgeInPlaceComponentUpdateService();

        var first = service.Update("assembly.SLDASM", expected, Fixture.Known(), previous, access,
            importPart: item => item.NewPartPath);
        var replaceCalls = access.ReplaceCalls;
        var previousAfter = access.Read("assembly.SLDASM", false)!
            .ToDictionary(
                item => item.OccurrenceName,
                item => item.SolidBodyCount.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                        "|" + item.BoundingBox,
                StringComparer.Ordinal);
        var second = service.Update("assembly.SLDASM", expected, Fixture.Known(), previousAfter, access,
            importPart: item => item.NewPartPath);

        Assert.Equal(BridgeInPlaceUpdateStatus.Updated, first.Status);
        Assert.Equal(BridgeInPlaceUpdateStatus.NoOp, second.Status);
        Assert.Equal(replaceCalls, access.ReplaceCalls);
    }

    private static string WritePart(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, "SLDPRT");
        return path;
    }

    [Fact]
    public void SelectionFailure_DoesNotClaimVerified()
    {
        var access = Fixture.Create();
        access.SelectableNames.Clear();

        var replaced = access.ReplaceOccurrence("assembly.SLDASM", "A1", "PartA2.SLDPRT");

        Assert.False(replaced);
        Assert.Equal("PartA.SLDPRT", access.Occurrences["A1"].PartPath);
    }

    [Fact]
    public void DuplicateIdentity_IsBlockedByReconciliation()
    {
        var access = Fixture.Create();
        var service = new BridgeInPlaceComponentUpdateService();
        var expected = new[]
        {
            new BridgeExpectedComponent("component-a", 0, "artifact-a", "PartA.SLDPRT", "1|" + BoxA),
            new BridgeExpectedComponent("component-a", 0, "artifact-a", "PartA.SLDPRT", "1|" + BoxA),
        };

        var reconciliation = service.Reconcile(
            access.Read("assembly.SLDASM", false)!,
            expected,
            Array.Empty<(string, int)>(),
            new Dictionary<string, string>(StringComparer.Ordinal));

        Assert.False(reconciliation.CanProceed);
        Assert.Contains(reconciliation.Entries, item =>
            item.Classification == BridgeOccurrenceClassification.IdentityConflict);
    }

    [Fact]
    public void MissingOccurrenceBeforeOperation_IsAddedNotVerified()
    {
        var access = Fixture.Create();
        access.Occurrences.Remove("B1");
        var service = new BridgeInPlaceComponentUpdateService();
        var expected = Fixture.Expected(access);

        var reconciliation = service.Reconcile(
            access.Read("assembly.SLDASM", false)!,
            expected,
            Fixture.Known(),
            Fixture.Previous(access));

        Assert.Contains(reconciliation.Entries, item =>
            item.Classification == BridgeOccurrenceClassification.Added);
    }

    private sealed class Fixture : IBridgeAssemblyAccess
    {
        public Dictionary<string, BridgeOccurrenceSnapshot> Occurrences { get; } = new(StringComparer.Ordinal);

        public HashSet<string> SelectableNames { get; } = new(StringComparer.Ordinal);

        public int ReplaceCalls { get; private set; }

        public IReadOnlyList<BridgeOccurrenceSnapshot>? Read(string assemblyPath, bool reopen) =>
            Occurrences.Values.ToArray();

        public (int Solid, string Box) ReadPartGeometry(string partPath) =>
            (1, partPath.Contains("A2", StringComparison.Ordinal) ? BoxA2 : BoxA);

        public bool ReplaceOccurrence(string assemblyPath, string occurrenceName, string newPartPath)
        {
            if (!SelectableNames.Contains(occurrenceName)
                || !Occurrences.TryGetValue(occurrenceName, out var occurrence))
            {
                return false;
            }

            ReplaceCalls++;
            Occurrences[occurrenceName] = occurrence with
            {
                PartPath = newPartPath,
                BoundingBox = newPartPath.Contains("A2", StringComparison.Ordinal) ? BoxA2 : occurrence.BoundingBox,
            };
            return true;
        }

        public bool AddOccurrence(string assemblyPath, string occurrenceName, string partPath) => false;

        public bool RemoveOccurrence(string assemblyPath, string occurrenceName) =>
            SelectableNames.Contains(occurrenceName) && Occurrences.Remove(occurrenceName);

        public bool Save(string assemblyPath) => true;

        public static Fixture Create()
        {
            var fixture = new Fixture();
            fixture.Occurrences["A1"] = new BridgeOccurrenceSnapshot("A1", "PartA.SLDPRT", "tA1", 1, BoxA);
            fixture.Occurrences["A2"] = new BridgeOccurrenceSnapshot("A2", "PartA.SLDPRT", "tA2", 1, BoxA);
            fixture.Occurrences["B1"] = new BridgeOccurrenceSnapshot("B1", "PartB.SLDPRT", "tB1", 1, BoxB);
            fixture.Occurrences["C1"] = new BridgeOccurrenceSnapshot("C1", "PartC.SLDPRT", "tC1", 1, BoxC);
            fixture.SelectableNames.UnionWith(fixture.Occurrences.Keys);
            return fixture;
        }

        public static string NewPart(string name) => name;

        public static List<(string ComponentId, int BodyOrdinal)> Known() =>
            new()
            {
                ("component-a", 0),
                ("component-b", 0),
                ("component-c", 0),
            };

        public static BridgeExpectedComponent[] Expected(Fixture fixture) =>
            Known().Select(item => new BridgeExpectedComponent(
                    item.ComponentId, item.BodyOrdinal, "artifact",
                    BridgeInPlaceComponentUpdateService.OccurrenceName(item.ComponentId, item.BodyOrdinal) + ".SLDPRT",
                    "1|" + BoxA))
                .ToArray();

        public static Dictionary<string, string> Previous(Fixture fixture) =>
            Known().ToDictionary(
                item => BridgeInPlaceComponentUpdateService.OccurrenceName(item.ComponentId, item.BodyOrdinal),
                item => "1|" + (item.ComponentId == "component-a" ? BoxA : item.ComponentId == "component-b" ? BoxB : BoxC),
                StringComparer.Ordinal);



    }

    /// <summary>Test-only fake for the repeat/NoOp orchestration scenario.</summary>
    private sealed class RepeatFake : IBridgeAssemblyAccess
    {
        private readonly Dictionary<string, BridgeOccurrenceSnapshot> _occurrences =
            new(StringComparer.Ordinal);

        public RepeatFake(Dictionary<string, (string Part, string Transform, string Box)> seed)
        {
            foreach (var (name, value) in seed)
            {
                _occurrences[name] = new BridgeOccurrenceSnapshot(name, value.Part, value.Transform, 1, value.Box);
            }
        }

        public Dictionary<string, (int Solid, string Box)> Geometry { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        public int ReplaceCalls { get; private set; }

        public IReadOnlyList<BridgeOccurrenceSnapshot>? Read(string assemblyPath, bool reopen) =>
            _occurrences.Values.ToArray();

        public (int Solid, string Box) ReadPartGeometry(string partPath) =>
            Geometry.TryGetValue(partPath, out var geometry) ? geometry : (0, string.Empty);

        public bool ReplaceOccurrence(string assemblyPath, string occurrenceName, string newPartPath)
        {
            ReplaceCalls++;
            if (!_occurrences.TryGetValue(occurrenceName, out var occurrence)
                || !Geometry.TryGetValue(newPartPath, out var geometry))
            {
                return false;
            }

            _occurrences[occurrenceName] = occurrence with
            {
                PartPath = newPartPath,
                SolidBodyCount = geometry.Solid,
                BoundingBox = geometry.Box,
            };
            return true;
        }

        public bool AddOccurrence(string assemblyPath, string occurrenceName, string partPath) => false;

        public bool RemoveOccurrence(string assemblyPath, string occurrenceName) =>
            _occurrences.Remove(occurrenceName);

        public bool Save(string assemblyPath) => true;
    }
}
