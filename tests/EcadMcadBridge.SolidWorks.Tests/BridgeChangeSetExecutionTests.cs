using System.Globalization;
using EcadMcadBridge.SolidWorks.Assemblies;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeChangeSetExecutionTests
{
    private const string PartA = "PartA.SLDPRT";
    private const string PartB = "PartB.SLDPRT";
    private const string PartC = "PartC.SLDPRT";
    private const string NewA = "NewA.SLDPRT";
    private const string NewA2 = "NewA2.SLDPRT";
    private const string NewD = "NewD.SLDPRT";
    private const string PlaceA1 = "t-a1";
    private const string PlaceA2 = "t-a2";
    private const string PlaceB1 = "t-b1";
    private const string PlaceC1 = "t-c1";
    private const string PlaceD1 = "t-d1";
    private const string BoxA = "0,0,0,10,10,10";
    private const string BoxB = "0,0,0,13,13,13";
    private const string BoxC = "0,0,0,7,7,7";
    private const string BoxNew = "0,0,0,12,12,12";
    private const string BoxD = "0,0,0,5,5,5";
    private const string AssemblyPath = "assembly.SLDASM";

    [Fact]
    public void OneChangedComponent_IsVerified()
    {
        var fixture = Fixture.Create();
        var operations = fixture.Set(replaceA1: true);

        var result = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, result.Status);
        Assert.True(result.Saved);
        Assert.True(result.Reopened);
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewA, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(PlaceA1, fixture.Access.Occurrences.Values
            .Single(item => string.Equals(item.PartPath, NewA, StringComparison.OrdinalIgnoreCase)).Transform);
    }

    [Fact]
    public void TwoChangedComponents_AreVerified()
    {
        var fixture = Fixture.Create();
        var operations = new[]
        {
            Replace("op-a1", "component-a1", PartA, NewA, "1|" + BoxA, "1|" + BoxNew, PlaceA1, "A1"),
            Replace("op-a2", "component-a2", PartA, NewA2, "1|" + BoxA, "1|" + BoxNew, PlaceA2, "A2"),
            Keep("op-b1", "component-b1", PartB, "1|" + BoxB, PlaceB1, "B1"),
            Keep("op-c1", "component-c1", PartC, "1|" + BoxC, PlaceC1, "C1"),
        };
        fixture.Geometry[NewA] = (1, BoxNew);
        fixture.Geometry[NewA2] = (1, BoxNew);

        var result = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, result.Status);
        Assert.Equal(4, fixture.Access.Occurrences.Count);
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewA, StringComparison.OrdinalIgnoreCase));
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewA2, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ChangedAndAdded_IsVerified()
    {
        var fixture = Fixture.Create();
        var result = Execute(fixture, fixture.Set(replaceA1: true, addD: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, result.Status);
        Assert.Equal(5, fixture.Access.Occurrences.Count);
        Assert.True(fixture.Access.Occurrences.ContainsKey("D1"));
    }

    [Fact]
    public void ChangedAndRemoved_IsVerified()
    {
        var fixture = Fixture.Create();
        var result = Execute(fixture, fixture.Set(replaceA1: true, removeC1: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, result.Status);
        Assert.Equal(3, fixture.Access.Occurrences.Count);
        Assert.False(fixture.Access.Occurrences.ContainsKey("C1"));
    }

    [Fact]
    public void ChangedAddedRemoved_IsVerified()
    {
        var fixture = Fixture.Create();
        var result = Execute(fixture, fixture.Set(replaceA1: true, addD: true, removeC1: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, result.Status);
        Assert.Equal(4, fixture.Access.Occurrences.Count);
        Assert.False(fixture.Access.Occurrences.ContainsKey("C1"));
        Assert.True(fixture.Access.Occurrences.ContainsKey("D1"));
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewA, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UnchangedComponents_AreNotTouched()
    {
        var fixture = Fixture.Create();
        var operations = fixture.Set(replaceA1: true, addD: true, removeC1: true);
        var a2Before = fixture.Access.Occurrences["A2"];
        var b1Before = fixture.Access.Occurrences["B1"];

        var result = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, result.Status);
        Assert.Equal(a2Before, fixture.Access.Occurrences["A2"]);
        Assert.Equal(b1Before, fixture.Access.Occurrences["B1"]);
        Assert.DoesNotContain(fixture.Access.Log, item => item.Contains("Replace:A2", StringComparison.Ordinal));
        Assert.DoesNotContain(fixture.Access.Log, item => item.Contains("Remove:B1", StringComparison.Ordinal));
    }

    [Fact]
    public void GlobalPreflight_BlocksWholeChangeSet_BeforeAnyMutation()
    {
        var fixture = Fixture.Create();
        var operations = fixture.Set(replaceA1: true).ToArray();
        operations[0] = operations[0] with { NewArtifactId = string.Empty };

        var result = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Blocked, result.Status);
        Assert.Equal(0, fixture.Access.Mutations);
    }

    [Fact]
    public void DuplicateIdentity_IsBlocked()
    {
        var fixture = Fixture.Create();
        var operations = new[]
        {
            Replace("op-1", "same", PartA, NewA, "1|" + BoxA, "1|" + BoxNew, PlaceA1, "A1"),
            Keep("op-2", "same", PartA, "1|" + BoxA, PlaceA2, "A2"),
        };
        fixture.Geometry[NewA] = (1, BoxNew);

        var result = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Blocked, result.Status);
        Assert.Equal(0, fixture.Access.Mutations);
    }

    [Fact]
    public void UnknownOccurrence_IsBlocked()
    {
        var fixture = Fixture.Create();
        fixture.Access.Occurrences["USER-PART"] =
            new BridgeOccurrenceSnapshot("USER-PART", "user.SLDPRT", "t-user", 1, BoxC);

        var result = Execute(fixture, fixture.Set(replaceA1: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.Blocked, result.Status);
        Assert.Equal(0, fixture.Access.Mutations);
    }

    [Fact]
    public void PreparationError_DoesNotMutate()
    {
        var fixture = Fixture.Create();

        var result = new BridgeChangeSetExecutionService().Execute(
            AssemblyPath,
            fixture.Set(replaceA1: true),
            fixture.Access,
            prepare: operation => operation.OperationId == "op-a1" ? null : operation.NewPartPath);

        Assert.Equal(BridgeInPlaceUpdateStatus.ImportFailed, result.Status);
        Assert.Equal(0, fixture.Access.Mutations);
    }

    [Fact]
    public void FirstReplaceFailure_StopsBeforeLaterOperations()
    {
        var fixture = Fixture.Create();
        var operations = new[]
        {
            Replace("op-a1", "component-a1", PartA, NewA, "1|" + BoxA, "1|" + BoxNew, PlaceA1, "A1"),
            Replace("op-a2", "component-a2", PartA, NewA2, "1|" + BoxA, "1|" + BoxNew, PlaceA2, "A2"),
            Keep("op-b1", "component-b1", PartB, "1|" + BoxB, PlaceB1, "B1"),
            Keep("op-c1", "component-c1", PartC, "1|" + BoxC, PlaceC1, "C1"),
        };
        fixture.Geometry[NewA] = (1, BoxNew);
        fixture.Geometry[NewA2] = (1, BoxNew);
        fixture.Access.FailReplace.Add("A1");

        var result = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.RecoveryRequired, result.Status);
        Assert.Equal(PartA, fixture.Access.Occurrences["A1"].PartPath);
        Assert.Equal(PartA, fixture.Access.Occurrences["A2"].PartPath);
        Assert.Equal(1, fixture.Access.Mutations);
    }

    [Fact]
    public void AmbiguousNewPartAfterInterruption_IsBlocked()
    {
        var fixture = Fixture.Create();
        fixture.Access.Occurrences["NewA-1"] =
            new BridgeOccurrenceSnapshot("NewA-1", NewA, PlaceA1, 1, BoxNew);

        var result = Execute(fixture, fixture.Set(replaceA1: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.Blocked, result.Status);
        Assert.Equal(0, fixture.Access.Mutations);
    }

    [Fact]
    public void AddUnderDifferentName_IsDetected_AndRepeatIsNoOp()
    {
        var fixture = Fixture.Create();
        fixture.Access.RenameAddOnAdd = true;
        var operations = fixture.Set(replaceA1: true, addD: true, removeC1: true);

        var first = Execute(fixture, operations);
        var mutations = fixture.Access.Mutations;
        var second = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, first.Status);
        Assert.Equal(BridgeInPlaceUpdateStatus.NoOp, second.Status);
        Assert.Equal(mutations, fixture.Access.Mutations);
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewD, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SecondReplaceFailure_IsRecoveredWithoutDuplicates()
    {
        var fixture = Fixture.Create();
        var operations = new[]
        {
            Replace("op-a1", "component-a1", PartA, NewA, "1|" + BoxA, "1|" + BoxNew, PlaceA1, "A1"),
            Replace("op-a2", "component-a2", PartA, NewA2, "1|" + BoxA, "1|" + BoxNew, PlaceA2, "A2"),
            Keep("op-b1", "component-b1", PartB, "1|" + BoxB, PlaceB1, "B1"),
            Keep("op-c1", "component-c1", PartC, "1|" + BoxC, PlaceC1, "C1"),
        };
        fixture.Geometry[NewA] = (1, BoxNew);
        fixture.Geometry[NewA2] = (1, BoxNew);
        fixture.Access.FailReplace.Add("A2");

        var failed = Execute(fixture, operations);
        Assert.Equal(BridgeInPlaceUpdateStatus.RecoveryRequired, failed.Status);
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewA, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(PartA, fixture.Access.Occurrences["A2"].PartPath);

        fixture.Access.FailReplace.Clear();
        var recovered = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Updated, recovered.Status);
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewA, StringComparison.OrdinalIgnoreCase));
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewA2, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(4, fixture.Access.Occurrences.Count);
    }

    [Fact]
    public void AddFailure_IsRecoveryRequired()
    {
        var fixture = Fixture.Create();
        fixture.Access.FailAdd.Add("D1");

        var result = Execute(fixture, fixture.Set(replaceA1: true, addD: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.RecoveryRequired, result.Status);
        Assert.False(fixture.Access.Occurrences.ContainsKey("D1"));
    }

    [Fact]
    public void RemoveFailure_IsRecoveryRequired()
    {
        var fixture = Fixture.Create();
        fixture.Access.FailRemove.Add("C1");

        var result = Execute(fixture, fixture.Set(removeC1: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.RecoveryRequired, result.Status);
        Assert.True(fixture.Access.Occurrences.ContainsKey("C1"));
    }

    [Fact]
    public void SaveFailure_IsRecoveryRequired_ThenRepeatIsNoOp()
    {
        var fixture = Fixture.Create();
        var operations = fixture.Set(replaceA1: true);
        fixture.Access.SaveSucceeds = false;

        var failed = Execute(fixture, operations);
        Assert.Equal(BridgeInPlaceUpdateStatus.RecoveryRequired, failed.Status);
        Assert.False(failed.Saved);

        fixture.Access.SaveSucceeds = true;
        var repeated = Execute(fixture, operations);
        Assert.Equal(BridgeInPlaceUpdateStatus.NoOp, repeated.Status);
    }

    [Fact]
    public void ReopenFailure_IsImportedUnverified()
    {
        var fixture = Fixture.Create();
        fixture.Access.ReopenReadable = false;

        var result = Execute(fixture, fixture.Set(replaceA1: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.ImportedUnverified, result.Status);
        Assert.True(result.Saved);
        Assert.False(result.Reopened);
    }

    [Fact]
    public void Reconciliation_DetectsOperationAppliedWithoutJournal()
    {
        var fixture = Fixture.Create();
        var operations = fixture.Set(replaceA1: true, addD: true, removeC1: true);
        Assert.True(fixture.Access.ReplaceOccurrence(AssemblyPath, "A1", NewA));

        var result = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Updated, result.Status);
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewA, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(4, fixture.Access.Occurrences.Count);
    }

    [Fact]
    public void RepeatAfterPartialRecovery_DoesNotDuplicate()
    {
        var fixture = Fixture.Create();
        var operations = fixture.Set(replaceA1: true, addD: true, removeC1: true);
        Assert.True(fixture.Access.ReplaceOccurrence(AssemblyPath, "A1", NewA));
        Assert.True(fixture.Access.AddOccurrence(AssemblyPath, "D1", NewD));

        var result = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Updated, result.Status);
        Assert.Equal(4, fixture.Access.Occurrences.Count);
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewA, StringComparison.OrdinalIgnoreCase));
        Assert.Single(fixture.Access.Occurrences.Values, item =>
            string.Equals(item.PartPath, NewD, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RepeatCompletedChangeSet_IsNoOp_AndDoesNotMutate()
    {
        var fixture = Fixture.Create();
        var operations = fixture.Set(replaceA1: true, addD: true, removeC1: true);
        var first = Execute(fixture, operations);
        var mutations = fixture.Access.Mutations;

        var second = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, first.Status);
        Assert.Equal(BridgeInPlaceUpdateStatus.NoOp, second.Status);
        Assert.Equal(mutations, fixture.Access.Mutations);
        Assert.False(second.Saved);
    }

    [Fact]
    public void StalePreview_IsBlocked()
    {
        var fixture = Fixture.Create();
        var operations = fixture.Set(replaceA1: true).ToArray();
        operations[0] = operations[0] with { PreviousGeometryFingerprint = "1|0,0,0,99,99,99" };

        var result = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Blocked, result.Status);
        Assert.Equal(0, fixture.Access.Mutations);
    }

    [Fact]
    public void UnchangedPartReference_IsPreserved()
    {
        var fixture = Fixture.Create();
        var result = Execute(fixture, fixture.Set(replaceA1: true, addD: true, removeC1: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, result.Status);
        Assert.Equal(PartB, fixture.Access.Occurrences["B1"].PartPath);
        Assert.Equal(PartA, fixture.Access.Occurrences["A2"].PartPath);
    }

    [Fact]
    public void UnchangedTransform_IsPreserved()
    {
        var fixture = Fixture.Create();
        var result = Execute(fixture, fixture.Set(replaceA1: true, addD: true, removeC1: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, result.Status);
        Assert.Equal(PlaceA2, fixture.Access.Occurrences["A2"].Transform);
        Assert.Equal(PlaceB1, fixture.Access.Occurrences["B1"].Transform);
    }

    [Fact]
    public void PlacementChange_IsBlocked_D026FailClosed()
    {
        var fixture = Fixture.Create();
        fixture.Access.Occurrences["A2"] = fixture.Access.Occurrences["A2"] with { Transform = "t-moved" };

        var result = Execute(fixture, fixture.Set(replaceA1: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.Blocked, result.Status);
        Assert.Equal(0, fixture.Access.Mutations);
    }

    [Fact]
    public void SuppressionChange_IsBlocked()
    {
        var fixture = Fixture.Create();
        fixture.Access.Occurrences["A2"] = fixture.Access.Occurrences["A2"] with { Suppressed = true };

        var result = Execute(fixture, fixture.Set(replaceA1: true));

        Assert.Equal(BridgeInPlaceUpdateStatus.Blocked, result.Status);
        Assert.Equal(0, fixture.Access.Mutations);
    }

    [Fact]
    public void MissingExpectedTransform_IsBlocked_D024FailClosed()
    {
        var fixture = Fixture.Create();
        var operations = fixture.Set(replaceA1: true).ToArray();
        operations[0] = operations[0] with { ExpectedTransform = null };

        var result = Execute(fixture, operations);

        Assert.Equal(BridgeInPlaceUpdateStatus.Blocked, result.Status);
        Assert.Equal(0, fixture.Access.Mutations);
    }

    [Fact]
    public void JournalAheadOfAssembly_IsRecoveryRequired()
    {
        var fixture = Fixture.Create();
        var journal = new BridgeChangeSetJournal();
        journal.Append(BridgeChangeSetJournalState.OperationApplied, "op-a1", "stale entry");

        var result = new BridgeChangeSetExecutionService().Execute(
            AssemblyPath, fixture.Set(replaceA1: true), fixture.Access, artifactAvailable: null,
            journal: journal);

        Assert.Equal(BridgeInPlaceUpdateStatus.RecoveryRequired, result.Status);
        Assert.Equal(0, fixture.Access.Mutations);
    }

    [Fact]
    public void Journal_RecordsSequentialCheckpoints()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var journalPath = Path.Combine(temp.Path, "changeset.jsonl");
        var journal = new BridgeChangeSetJournal(journalPath);
        var fixture = Fixture.Create();

        var result = new BridgeChangeSetExecutionService().Execute(
            AssemblyPath, fixture.Set(replaceA1: true, addD: true, removeC1: true), fixture.Access,
            artifactAvailable: null, journal: journal);

        Assert.Equal(BridgeInPlaceUpdateStatus.Verified, result.Status);
        Assert.True(File.Exists(journalPath));
        var loaded = BridgeChangeSetJournal.Load(journalPath);
        Assert.Contains(loaded.Entries, item => item.State == BridgeChangeSetJournalState.PreflightCompleted);
        Assert.Contains(loaded.Entries, item => item.State == BridgeChangeSetJournalState.PreparationCompleted);
        Assert.Contains(loaded.Entries, item => item.State == BridgeChangeSetJournalState.AssemblySaved);
        Assert.Contains(loaded.Entries, item => item.State == BridgeChangeSetJournalState.Reopened);
        Assert.Contains(loaded.Entries, item => item.State == BridgeChangeSetJournalState.FinalVerified);
    }

    private static BridgeChangeSetResult Execute(
        Fixture fixture,
        IReadOnlyList<BridgeChangeSetOperation> operations) =>
        new BridgeChangeSetExecutionService().Execute(
            AssemblyPath, operations, fixture.Access,
            prepare: operation => operation.NewPartPath);

    private static BridgeChangeSetOperation Replace(
        string operationId,
        string componentId,
        string previousPart,
        string newPart,
        string previousFingerprint,
        string expectedFingerprint,
        string transform,
        string occurrenceName) =>
        new(operationId, BridgeChangeSetOperationType.ReplaceOccurrence, componentId, 0,
            previousPart, "artifact-" + operationId, newPart, previousFingerprint, expectedFingerprint,
            transform, OccurrenceName: occurrenceName);

    private static BridgeChangeSetOperation Keep(
        string operationId,
        string componentId,
        string part,
        string fingerprint,
        string transform,
        string occurrenceName) =>
        new(operationId, BridgeChangeSetOperationType.KeepUnchanged, componentId, 0,
            part, null, null, fingerprint, fingerprint, transform, OccurrenceName: occurrenceName);

    private static BridgeChangeSetOperation Add(
        string operationId,
        string componentId,
        string newPart,
        string fingerprint,
        string transform,
        string occurrenceName) =>
        new(operationId, BridgeChangeSetOperationType.AddOccurrence, componentId, 0,
            null, "artifact-" + operationId, newPart, null, fingerprint, transform,
            OccurrenceName: occurrenceName);

    private static BridgeChangeSetOperation Remove(
        string operationId,
        string componentId,
        string part,
        string fingerprint,
        string transform,
        string occurrenceName) =>
        new(operationId, BridgeChangeSetOperationType.RemoveOccurrence, componentId, 0,
            part, null, null, fingerprint, null, transform, OccurrenceName: occurrenceName);

    private sealed class Fixture
    {
        private Fixture()
        {
            Access = FakeAccess.Create(
                new BridgeOccurrenceSnapshot("A1", PartA, PlaceA1, 1, BoxA),
                new BridgeOccurrenceSnapshot("A2", PartA, PlaceA2, 1, BoxA),
                new BridgeOccurrenceSnapshot("B1", PartB, PlaceB1, 1, BoxB),
                new BridgeOccurrenceSnapshot("C1", PartC, PlaceC1, 1, BoxC));
            Geometry[PartA] = (1, BoxA);
            Geometry[PartB] = (1, BoxB);
            Geometry[PartC] = (1, BoxC);
            Geometry[NewA] = (1, BoxNew);
            Geometry[NewA2] = (1, BoxNew);
            Geometry[NewD] = (1, BoxD);
        }

        public FakeAccess Access { get; }

        public Dictionary<string, (int Solid, string Box)> Geometry => Access.Geometry;

        public static Fixture Create() => new();

        public BridgeChangeSetOperation[] Set(
            bool replaceA1 = false,
            bool addD = false,
            bool removeC1 = false) =>
            new[]
                {
                    replaceA1
                        ? Replace("op-a1", "component-a1", PartA, NewA, "1|" + BoxA, "1|" + BoxNew, PlaceA1, "A1")
                        : Keep("op-a1", "component-a1", PartA, "1|" + BoxA, PlaceA1, "A1"),
                    Keep("op-a2", "component-a2", PartA, "1|" + BoxA, PlaceA2, "A2"),
                    Keep("op-b1", "component-b1", PartB, "1|" + BoxB, PlaceB1, "B1"),
                    removeC1
                        ? Remove("op-c1", "component-c1", PartC, "1|" + BoxC, PlaceC1, "C1")
                        : Keep("op-c1", "component-c1", PartC, "1|" + BoxC, PlaceC1, "C1"),
                }
                .Concat(addD
                    ? new[] { Add("op-d1", "component-d1", NewD, "1|" + BoxD, PlaceD1, "D1") }
                    : Array.Empty<BridgeChangeSetOperation>())
                .ToArray();
    }

    private sealed class FakeAccess : IBridgeAssemblyAccess
    {
        public Dictionary<string, BridgeOccurrenceSnapshot> Occurrences { get; } =
            new(StringComparer.Ordinal);

        public Dictionary<string, (int Solid, string Box)> Geometry { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> FailReplace { get; } = new(StringComparer.Ordinal);

        public HashSet<string> FailAdd { get; } = new(StringComparer.Ordinal);

        public HashSet<string> FailRemove { get; } = new(StringComparer.Ordinal);

        public List<string> Log { get; } = new();

        public bool RenameOnReplace { get; set; } = true;

        public bool RenameAddOnAdd { get; set; }

        public bool SaveSucceeds { get; set; } = true;

        public bool ReopenReadable { get; set; } = true;

        public int Mutations { get; private set; }

        public int Saves { get; private set; }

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
            Mutations++;
            Log.Add("Replace:" + occurrenceName);
            if (FailReplace.Contains(occurrenceName)
                || !Occurrences.TryGetValue(occurrenceName, out var occurrence)
                || !Geometry.TryGetValue(newPartPath, out var geometry))
                return false;
            Occurrences.Remove(occurrenceName);
            var name = RenameOnReplace
                ? Path.GetFileNameWithoutExtension(newPartPath) + "-1"
                : occurrenceName;
            Occurrences[name] = occurrence with
            {
                OccurrenceName = name,
                PartPath = newPartPath,
                SolidBodyCount = geometry.Solid,
                BoundingBox = geometry.Box,
            };
            return true;
        }

        public bool AddOccurrence(string assemblyPath, string occurrenceName, string partPath)
        {
            Mutations++;
            Log.Add("Add:" + occurrenceName);
            if (FailAdd.Contains(occurrenceName)
                || !Geometry.TryGetValue(partPath, out var geometry))
                return false;
            var name = RenameAddOnAdd
                ? Path.GetFileNameWithoutExtension(partPath) + "-1"
                : occurrenceName;
            Occurrences[name] = new BridgeOccurrenceSnapshot(
                name, partPath, PlaceD1, geometry.Solid, geometry.Box);
            return true;
        }

        public bool RemoveOccurrence(string assemblyPath, string occurrenceName)
        {
            Mutations++;
            Log.Add("Remove:" + occurrenceName);
            if (FailRemove.Contains(occurrenceName))
                return false;
            return Occurrences.Remove(occurrenceName);
        }

        public bool Save(string assemblyPath)
        {
            Saves++;
            return SaveSucceeds;
        }
    }
}
