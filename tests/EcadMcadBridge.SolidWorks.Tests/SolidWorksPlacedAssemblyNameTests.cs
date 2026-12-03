using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

/// <summary>
/// Regression coverage for the ownership names that the side-car commits after save/reopen.
/// </summary>
public sealed class SolidWorksPlacedAssemblyNameTests
{
    private static readonly Matrix4x4D StoredTransform = Matrix4x4D.CreateTranslation(12.5, 34.25, 1.0);

    [Fact]
    public void ReopenedNames_AreVerifiedAgainstDeterministicOwnershipNames()
    {
        var occurrence = new SolidWorksPlacedOccurrence(
            "component-1",
            "R1",
            0,
            "native/asset-a.SLDPRT",
            StoredTransform);
        var componentName = SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-1", 0);
        var boardName = SolidWorksPlacedAssemblyService.BoardOccurrenceName;
        var assembly = new FakeAssemblyDocument(
            "bridge.SLDASM",
            new[]
            {
                new FakeComponent(componentName, "asset-a.SLDPRT", StoredTransform),
                new FakeComponent(boardName, "board.SLDPRT", StoredTransform, isFixed: true),
            });
        var diagnostics = new List<SolidWorksDiagnostic>();

        var verified = SolidWorksPlacedAssemblyService.VerifyReopenedNames(
            (AssemblyDoc)(object)assembly.Proxy,
            new[] { occurrence },
            new SolidWorksPlacedBoardOccurrence("board.SLDPRT", StoredTransform),
            diagnostics);

        Assert.True(verified);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void Create_DoesNotCommitState_WhenAssignedNameIsNotRetainedInMemory()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (templatePath, assemblyPath, partPath, occurrence) = Fixture(temp.Path);
        var initial = new FakeAssemblyDocument(templatePath) { IgnoreRenameOnAdded = true };
        var reopened = new FakeAssemblyDocument(assemblyPath);

        var result = new SolidWorksPlacedAssemblyService(SolidWorksFor(initial, reopened)).Create(
            templatePath,
            assemblyPath,
            new[] { occurrence });

        Assert.Contains(result.Diagnostics, item => item.Code == "SW-PLC-ASM-041");
        Assert.False(File.Exists(BridgeAssemblyState.SidePathFor(assemblyPath)));
    }

    [Fact]
    public void Create_DoesNotCommitState_WhenReopenedNameChanged()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (templatePath, assemblyPath, partPath, occurrence) = Fixture(temp.Path);
        var expectedName = SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-1", 0);
        var initial = new FakeAssemblyDocument(templatePath);
        var reopened = new FakeAssemblyDocument(
            assemblyPath,
            new[] { new FakeComponent("USER-1", partPath, StoredTransform) });

        var result = new SolidWorksPlacedAssemblyService(SolidWorksFor(initial, reopened)).Create(
            templatePath,
            assemblyPath,
            new[] { occurrence });

        Assert.False(result.TransformsVerified);
        Assert.Contains(result.Diagnostics, item =>
            item.Code == "SW-PLC-ASM-044" && item.Path == expectedName);
        Assert.False(File.Exists(BridgeAssemblyState.SidePathFor(assemblyPath)));
    }

    [Fact]
    public void RenamedReopenedOccurrence_FailsVerification()
    {
        var occurrence = new SolidWorksPlacedOccurrence(
            "component-1",
            "R1",
            0,
            "native/asset-a.SLDPRT",
            StoredTransform);
        var renamed = new FakeComponent("USER-1", "asset-a.SLDPRT", StoredTransform);
        var board = new FakeComponent(
            SolidWorksPlacedAssemblyService.BoardOccurrenceName,
            "board.SLDPRT",
            StoredTransform,
            isFixed: true);
        var assembly = new FakeAssemblyDocument("bridge.SLDASM", new[] { renamed, board });
        var diagnostics = new List<SolidWorksDiagnostic>();

        var verified = SolidWorksPlacedAssemblyService.VerifyReopenedNames(
            (AssemblyDoc)(object)assembly.Proxy,
            new[] { occurrence },
            new SolidWorksPlacedBoardOccurrence("board.SLDPRT", StoredTransform),
            diagnostics);

        Assert.False(verified);
        Assert.Contains(diagnostics, item =>
            item.Code == "SW-PLC-ASM-044" && item.Severity == SolidWorksDiagnosticSeverity.Error);
    }

    private static (
        string TemplatePath,
        string AssemblyPath,
        string PartPath,
        SolidWorksPlacedOccurrence Occurrence) Fixture(string directory)
    {
        var templatePath = Path.Combine(directory, "template.SLDASM");
        var assemblyPath = Path.Combine(directory, "bridge.SLDASM");
        var partPath = Path.Combine(directory, "native", "asset-a.SLDPRT");
        Directory.CreateDirectory(Path.GetDirectoryName(partPath)!);
        File.WriteAllText(templatePath, "SLDASM");
        File.WriteAllText(partPath, "SLDPRT");
        var occurrence = new SolidWorksPlacedOccurrence(
            "component-1",
            "R1",
            0,
            partPath,
            StoredTransform);
        return (templatePath, assemblyPath, partPath, occurrence);
    }

    private static ISldWorks SolidWorksFor(
        FakeAssemblyDocument initial,
        FakeAssemblyDocument reopened)
    {
        var mathUtility = new FakeMathUtility();
        return RecordingSldWorksProxy.Create((method, args) =>
        {
            switch (method)
            {
                case "GetDocuments":
                    return Array.Empty<object>();
                case "GetOpenDocument":
                    return null;
                case "GetMathUtility":
                    return mathUtility.Proxy;
                case "NewDocument":
                    return initial.Proxy;
                case "ActivateDoc3":
                    if (args is { Length: > 3 })
                        args[3] = 0;
                    return initial.Proxy;
                case "OpenDoc6":
                    var documentType = args is { Length: > 1 } && args[1] is int value ? value : 0;
                    return documentType == (int)swDocumentTypes_e.swDocASSEMBLY
                        ? reopened.Proxy
                        : new FakePartDocument(args?[0] as string ?? string.Empty).Proxy;
                default:
                    return null;
            }
        }).Proxy;
    }
}
