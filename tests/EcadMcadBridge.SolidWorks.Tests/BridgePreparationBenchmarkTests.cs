using EcadMcadBridge.SolidWorks.Assemblies;
using Xunit;
using Xunit.Abstractions;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgePreparationBenchmarkTests
{
    private readonly ITestOutputHelper _output;

    public BridgePreparationBenchmarkTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void SyntheticSequentialVsParallelPreparation()
    {
        var tasks = Enumerable.Range(0, 8)
            .Select(index => new BridgePreparationTask(
                "task-" + index,
                ((char)('a' + index)).ToString().PadRight(64, 'x'),
                "geometry-" + index,
                "package",
                true,
                "source-" + index))
            .ToArray();

        var sequential = new BridgeGeometryPreparationScheduler(1, FakeExecutor(20)).Run(tasks);
        var parallel = new BridgeGeometryPreparationScheduler(4, FakeExecutor(20)).Run(tasks);

        _output.WriteLine(
            "sequential={0:F1}ms parallel={1:F1}ms maxDegree={2} effective={3} tasks={4}",
            sequential.TotalDurationMs,
            parallel.TotalDurationMs,
            parallel.MaxDegreeOfParallelism,
            parallel.EffectiveParallelism,
            tasks.Length);
        _output.WriteLine(
            "deduplication={0} retried={1} allPrepared={2}",
            parallel.DeduplicatedCount,
            parallel.RetriedTasks,
            parallel.AllPrepared);

        Assert.All(sequential.Results, item => Assert.Equal(BridgePreparationStatus.Prepared, item.Status));
        Assert.All(parallel.Results, item => Assert.Equal(BridgePreparationStatus.Prepared, item.Status));
        Assert.True(parallel.TotalDurationMs <= sequential.TotalDurationMs,
            "Parallel preparation should not be slower than sequential preparation.");
        Assert.True(parallel.EffectiveParallelism <= 4);
        Assert.True(parallel.EffectiveParallelism >= 2);
    }

    private static Func<BridgePreparationTask, CancellationToken, BridgePreparedGeometryArtifact> FakeExecutor(
        int delayMs) =>
        (task, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            Thread.Sleep(delayMs);
            return new BridgePreparedGeometryArtifact(
                BridgePreparedGeometryArtifactStore.IdFor(task.ArtifactFingerprint),
                task.ArtifactFingerprint,
                task.PackageId,
                task.GeometryFingerprint,
                BridgePreparedGeometryArtifactStore.PreparationVersionValue,
                "StepAp214",
                0,
                "output:" + task.ArtifactFingerprint,
                BridgePreparationStatus.Prepared,
                DateTimeOffset.UtcNow.ToString("O"),
                "package-artifact-sha256",
                null);
        };
}
