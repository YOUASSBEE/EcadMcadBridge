using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Interop;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

/// <summary>
/// Preview lifecycle tests. The fake session keeps one concrete open-document list so every
/// ownership decision is exercised against the documents that are actually open at that point.
/// </summary>
public sealed class SolidWorksAssemblyDiagnosticsReaderTests
{
    [Fact]
    public void Read_ClosesOnlyDocumentsOpenedForPreview_AndVerifiesCleanup()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, "SLDASM");
        var partA = Path.Combine(temp.Path, "a.SLDPRT");
        var partB = Path.Combine(temp.Path, "b.SLDPRT");
        var assembly = new FakeAssemblyDocument(
            assemblyPath,
            new[]
            {
                new FakeComponent("A", partA),
                new FakeComponent("B", partB),
            });
        var session = new PreviewDocumentSession(assembly, partA, partB);

        var result = new SolidWorksAssemblyDiagnosticsReader(session.Proxy).Read(assemblyPath);

        Assert.True(result.Success, result.Error);
        Assert.NotNull(result.Lifecycle);
        Assert.Equal(SolidWorksCleanupStatus.Verified, result.Lifecycle!.CleanupStatus);
        Assert.Equal(0, result.Lifecycle.BaselineDocuments);
        Assert.Equal(3, result.Lifecycle.CreatedDocuments);
        Assert.Equal(3, result.Lifecycle.ClosedDocuments);
        Assert.Equal(0, result.Lifecycle.RemainingCreatedDocuments);
        Assert.Equal(0, result.Lifecycle.FinalDocuments);
        Assert.Equal(2, result.DocumentScope!.ComponentOccurrences);
        Assert.Equal(2, result.DocumentScope.DistinctComponentPaths);
        Assert.Equal(2, result.DocumentScope.TrackedDocuments);
        Assert.Empty(session.OpenDocuments);
        Assert.Equal(new[] { assemblyPath, partA, partB }.OrderBy(item => item), session.ClosedPaths.OrderBy(item => item));
    }

    [Fact]
    public void Read_UnknownPostBaselineDocumentBlocksBulkCleanup_ButClosesOnlyTheOwnedAssembly()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, "SLDASM");
        var unknownPath = Path.Combine(temp.Path, "user.SLDPRT");
        var assembly = new FakeAssemblyDocument(assemblyPath);
        var unknown = new FakePartDocument(unknownPath).Proxy;
        var session = new PreviewDocumentSession(assembly, unknownDocuments: new[] { unknown });

        var result = new SolidWorksAssemblyDiagnosticsReader(session.Proxy).Read(
            assemblyPath,
            allowEmptyAssembly: true);

        Assert.True(result.Success, result.Error);
        Assert.NotNull(result.Lifecycle);
        Assert.Equal(SolidWorksCleanupStatus.Failed, result.Lifecycle!.CleanupStatus);
        Assert.Equal(1, result.Lifecycle.CreatedDocuments);
        Assert.Equal(1, result.Lifecycle.ClosedDocuments);
        Assert.Equal(0, result.Lifecycle.RemainingCreatedDocuments);
        Assert.Contains(result.Warnings, item => item.Contains("SW-DOC-164", StringComparison.Ordinal));
        Assert.Contains(result.Warnings, item => item.Contains("could not be identified", StringComparison.Ordinal));
        Assert.Equal(new[] { unknownPath }, session.OpenDocuments);
        Assert.Equal(new[] { assemblyPath }, session.ClosedPaths);
    }

    [Fact]
    public void Read_UnresolvedComponentPath_IsReportedAndLeftUntouched()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, "SLDASM");
        var partA = Path.Combine(temp.Path, "a.SLDPRT");
        var assembly = new FakeAssemblyDocument(
            assemblyPath,
            new[]
            {
                new FakeComponent("A", partA),
                new FakeComponent("Unresolved", string.Empty),
            });
        var session = new PreviewDocumentSession(assembly, partA);

        var result = new SolidWorksAssemblyDiagnosticsReader(session.Proxy).Read(assemblyPath);

        Assert.True(result.Success, result.Error);
        Assert.NotNull(result.DocumentScope);
        Assert.Equal(2, result.DocumentScope!.ComponentOccurrences);
        Assert.Equal(1, result.DocumentScope.DistinctComponentPaths);
        Assert.Equal(1, result.DocumentScope.UnresolvedComponentPaths);
        Assert.Contains(result.Warnings, item => item.Contains("SW-DOC-161", StringComparison.Ordinal));
        Assert.Equal(SolidWorksCleanupStatus.Verified, result.Lifecycle!.CleanupStatus);
        Assert.Empty(session.OpenDocuments);
    }

    [Fact]
    public void Read_AlreadyOpenAssembly_IsInspectedAndNeverClosed()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, "SLDASM");
        var assembly = new FakeAssemblyDocument(assemblyPath);
        var session = new PreviewDocumentSession(assembly, alreadyOpen: true);

        var result = new SolidWorksAssemblyDiagnosticsReader(session.Proxy).Read(
            assemblyPath,
            allowEmptyAssembly: true);

        Assert.True(result.Success, result.Error);
        Assert.NotNull(result.Lifecycle);
        Assert.Equal(1, result.Lifecycle!.BaselineDocuments);
        Assert.Equal(0, result.Lifecycle.CreatedDocuments);
        Assert.Equal(0, result.Lifecycle.ClosedDocuments);
        Assert.Contains(result.Warnings, item => item.Contains("SW-DOC-165", StringComparison.Ordinal));
        Assert.Equal(new[] { assemblyPath }, session.OpenDocuments);
        Assert.Empty(session.ClosedPaths);
        Assert.DoesNotContain("CloseDoc", session.Calls);
        Assert.DoesNotContain("QuitDoc", session.Calls);
    }

    private sealed class PreviewDocumentSession
    {
        private readonly FakeAssemblyDocument _assembly;
        private readonly IReadOnlyList<ModelDoc2> _componentDocuments;
        private readonly IReadOnlyList<ModelDoc2> _unknownDocuments;
        private readonly List<ModelDoc2> _open = new();

        public PreviewDocumentSession(
            FakeAssemblyDocument assembly,
            params string[] componentPaths) : this(
                assembly,
                componentPaths.Select(path => (ModelDoc2)new FakePartDocument(path).Proxy).ToArray(),
                Array.Empty<ModelDoc2>(),
                alreadyOpen: false)
        {
        }

        public PreviewDocumentSession(
            FakeAssemblyDocument assembly,
            IReadOnlyList<ModelDoc2>? unknownDocuments = null,
            bool alreadyOpen = false) : this(
                assembly,
                Array.Empty<ModelDoc2>(),
                unknownDocuments ?? Array.Empty<ModelDoc2>(),
                alreadyOpen)
        {
        }

        public PreviewDocumentSession(
            FakeAssemblyDocument assembly,
            IReadOnlyList<ModelDoc2> componentDocuments,
            IReadOnlyList<ModelDoc2> unknownDocuments,
            bool alreadyOpen)
        {
            _assembly = assembly;
            _componentDocuments = componentDocuments;
            _unknownDocuments = unknownDocuments;
            if (alreadyOpen)
                _open.Add(assembly.Proxy);
            Proxy = InteropFakes.Create<ISldWorks>(Handle);
        }

        public ISldWorks Proxy { get; }

        public List<string> Calls { get; } = new();

        public List<string> ClosedPaths { get; } = new();

        public IReadOnlyList<string> OpenDocuments =>
            _open.Select(item => item.GetPathName() ?? string.Empty).ToArray();

        private object? Handle(string method, object?[]? args)
        {
            Calls.Add(method);
            switch (method)
            {
                case "GetDocuments":
                    return _open.ToArray();
                case "GetOpenDocument":
                    var requested = args?[0] as string;
                    return _open.FirstOrDefault(item =>
                        string.Equals(item.GetPathName(), requested, StringComparison.OrdinalIgnoreCase));
                case "OpenDoc6":
                    var path = args?[0] as string ?? string.Empty;
                    if (!_open.Contains(_assembly.Proxy))
                        _open.Add(_assembly.Proxy);
                    foreach (var document in _componentDocuments)
                    {
                        if (!_open.Contains(document))
                            _open.Add(document);
                    }
                    foreach (var document in _unknownDocuments)
                    {
                        if (!_open.Contains(document))
                            _open.Add(document);
                    }
                    return _assembly.Proxy;
                case "ActivateDoc3":
                    if (args is { Length: > 3 })
                        args[3] = 0;
                    var activate = args?[0] as string;
                    return _open.FirstOrDefault(item =>
                        string.Equals(item.GetPathName(), activate, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(item.GetTitle(), activate, StringComparison.OrdinalIgnoreCase));
                case "CloseDoc":
                case "QuitDoc":
                    var candidate = args?[0] as string;
                    var close = _open.FirstOrDefault(item =>
                        string.Equals(item.GetPathName(), candidate, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(item.GetTitle(), candidate, StringComparison.OrdinalIgnoreCase));
                    if (close is not null)
                    {
                        _open.Remove(close);
                        ClosedPaths.Add(close.GetPathName() ?? close.GetTitle());
                    }
                    return null;
                default:
                    return null;
            }
        }
    }
}
