using System.Reflection;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Tests;

/// <summary>Combined document interface used only by test doubles.</summary>
internal interface IFakeAssemblyDocument : ModelDoc2, AssemblyDoc
{
}

internal interface IFakePartDocument : ModelDoc2, PartDoc
{
}

/// <summary>Test-only DispatchProxy that forwards calls to a per-instance handler.</summary>
internal class InteropProxy<TInterface> : DispatchProxy
    where TInterface : class
{
    public Func<string, object?[]?, object?>? Handler { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        Handler?.Invoke(targetMethod?.Name ?? string.Empty, args);
}

internal static class InteropFakes
{
    public static TInterface Create<TInterface>(Func<string, object?[]?, object?>? handler = null)
        where TInterface : class
    {
        var proxy = DispatchProxy.Create<TInterface, InteropProxy<TInterface>>();
        ((InteropProxy<TInterface>)(object)proxy).Handler = handler;
        return proxy;
    }
}

internal sealed class FakeMathTransform
{
    public FakeMathTransform(double[] arrayData) => ArrayData = arrayData;

    public double[] ArrayData { get; }

    public MathTransform Proxy { get; } = InteropFakes.Create<MathTransform>((_, _) => null);

    public static FakeMathTransform Create(Matrix4x4D transform)
    {
        AssertConverter(transform, out var arrayData);
        return new FakeMathTransform(arrayData);
    }

    private static void AssertConverter(Matrix4x4D transform, out double[] arrayData)
    {
        if (!SolidWorksTransformConverter.TryToArrayData(transform, out arrayData, out var error))
            throw new InvalidOperationException(error);
    }

    public MathTransform Bind()
    {
        ((InteropProxy<MathTransform>)(object)Proxy).Handler = (method, _) =>
            method == "get_ArrayData" ? ArrayData : null;
        return Proxy;
    }
}

internal sealed class FakeComponent
{
    private static int _nextId = 100;

    public FakeComponent(
        string name,
        string pathName,
        Matrix4x4D? transform = null,
        bool isFixed = false,
        bool failReplaceReference = false,
        bool ignoreRename = false,
        int componentId = 0)
    {
        Name = name;
        PathName = pathName;
        Transform = transform ?? Matrix4x4D.Identity;
        IsFixed = isFixed;
        FailReplaceReference = failReplaceReference;
        IgnoreRename = ignoreRename;
        ComponentId = componentId > 0
            ? componentId
            : Interlocked.Increment(ref _nextId);
        IdToReturn = ComponentId;
        Proxy = InteropFakes.Create<Component2>(Handle);
    }

    public int ComponentId { get; }

    /// <summary>ID returned by GetID; defaults to <see cref="ComponentId"/> and may be made invalid by a test.</summary>
    public int IdToReturn { get; set; }

    public bool ThrowOnGetId { get; set; }

    public string Name { get; private set; }

    public string PathName { get; private set; }

    public bool Rename(string name, bool ignore)
    {
        if (ignore)
            return false;
        Name = name;
        return true;
    }

    public Matrix4x4D Transform { get; private set; }

    public bool IsFixed { get; }

    public bool FailReplaceReference { get; }

    public bool IgnoreRename { get; }

    public int ReplaceCalls { get; private set; }

    public int PartDocLookups { get; private set; }

    public int Name2Reads { get; private set; }

    public int SuppressedReads { get; private set; }

    public int FixedReads { get; private set; }

    public Component2 Proxy { get; }

    private readonly IFakePartDocument _part = new FakePartDocument("part.SLDPRT").Proxy;

    private object? Handle(string method, object?[]? args)
    {
        switch (method)
        {
            case "get_Name2":
                Name2Reads++;
                return Name;
            case "get_Name":
                return Name;
            case "set_Name2":
                if (!IgnoreRename)
                    Name = args?[0] as string ?? Name;
                return null;
            case "GetID":
                if (ThrowOnGetId)
                    throw new InvalidOperationException("component id unavailable");
                return IdToReturn;
            case "GetPathName":
                return PathName;
            case "GetTotalTransform":
                return FakeMathTransform.Create(Transform).Bind();
            case "SetTransformAndSolve3":
                if (args?[0] is not MathTransform mathTransform
                    || mathTransform.ArrayData is not double[] data
                    || !SolidWorksTransformConverter.TryFromArrayData(data, out var transform, out _))
                {
                    return false;
                }
                Transform = transform;
                return true;
            case "IsFixed":
                FixedReads++;
                return IsFixed;
            case "ReplaceReference":
                ReplaceCalls++;
                if (FailReplaceReference)
                    return 1;
                PathName = args?[0] as string ?? PathName;
                return 0;
            case "IsSuppressed":
                SuppressedReads++;
                return false;
            case "GetModelDoc2":
                PartDocLookups++;
                return _part;
            default:
                return null;
        }
    }
}

internal sealed class FakeFeature
{
    private readonly FakeComponent _component;

    public FakeFeature(FakeComponent component)
    {
        _component = component;
        Proxy = InteropFakes.Create<Feature>(Handle);
    }

    public Feature Proxy { get; }

    private object? Handle(string method, object?[]? args)
    {
        switch (method)
        {
            case "get_Name":
                return _component.Name;
            case "set_Name":
                _component.Rename(
                    args?[0] as string ?? _component.Name,
                    _component.IgnoreRename);
                return null;
            default:
                return null;
        }
    }
}

internal sealed class FakeAssemblyDocument
{
    public FakeAssemblyDocument(string path, IEnumerable<FakeComponent>? components = null)
    {
        Path = path;
        Components.AddRange(components ?? Array.Empty<FakeComponent>());
        Proxy = InteropFakes.Create<IFakeAssemblyDocument>(Handle);
        Extension = InteropFakes.Create<ModelDocExtension>((method, args) =>
        {
            if (method != "SaveAs3")
                return null;
            var target = args?[0] as string ?? Path;
            File.WriteAllText(target, "SLDASM");
            if (args is { Length: > 6 })
            {
                args[5] = 0;
                args[6] = 0;
            }
            return true;
        });
    }

    public string Path { get; }

    public List<FakeComponent> Components { get; } = new();

    /// <summary>Children of nested subassemblies; visible only to all-component inventory reads.</summary>
    public List<FakeComponent> NestedComponents { get; } = new();

    public int AddCalls { get; private set; }

    public int BatchAddCalls { get; private set; }

    public int BatchFailureAtCall { get; set; } = -1;

    public bool ReturnWrongComponentById { get; set; }

    public int AddFailureAtCall { get; set; } = -1;

    public bool IgnoreRenameOnAdded { get; set; }

    public int SaveCalls { get; private set; }

    public IFakeAssemblyDocument Proxy { get; }

    public ModelDocExtension Extension { get; }

    private object? Handle(string method, object?[]? args)
    {
        switch (method)
        {
            case "GetComponents":
                var topLevelOnly = args is { Length: > 0 } && args[0] is true;
                var visible = topLevelOnly
                    ? Components
                    : Components.Concat(NestedComponents);
                return visible.Select(item => (object)item.Proxy).ToArray();
            case "FeatureByName":
                var featureName = args?[0] as string;
                var featureComponent = Components.FirstOrDefault(item =>
                    string.Equals(item.Name, featureName, StringComparison.Ordinal));
                return featureComponent is null ? null : new FakeFeature(featureComponent).Proxy;
            case "GetComponentByName":
                var componentName = args?[0] as string;
                return Components.FirstOrDefault(item =>
                    string.Equals(item.Name, componentName, StringComparison.Ordinal))?.Proxy;
            case "GetComponentByID":
                var componentId = args?[0] is int id ? id : 0;
                if (ReturnWrongComponentById)
                    return Components.FirstOrDefault()?.Proxy;
                return Components.FirstOrDefault(item => item.ComponentId == componentId)?.Proxy;
            case "AddComponent5":
                AddCalls++;
                if (AddCalls == AddFailureAtCall)
                    return null;
                var component = new FakeComponent(
                    "BRIDGE-PENDING-" + AddCalls.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    args?[0] as string ?? string.Empty,
                    ignoreRename: IgnoreRenameOnAdded);
                Components.Add(component);
                return component.Proxy;
            case "AddComponents3":
                BatchAddCalls++;
                if (BatchFailureAtCall == BatchAddCalls)
                    return Array.Empty<object>();
                if (args?[0] is not string[] names || args[1] is not double[] matrix)
                    return null;
                var batch = new object[names.Length];
                for (var index = 0; index < names.Length; index++)
                {
                    var data = new double[16];
                    Array.Copy(matrix, index * 16, data, 0, 16);
                    SolidWorksTransformConverter.TryFromArrayData(data, out var transform, out _);
                    var added = new FakeComponent(
                        "BRIDGE-BATCH-" + BatchAddCalls.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                        "-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        names[index],
                        transform);
                    Components.Add(added);
                    batch[index] = added.Proxy;
                }

                return batch;
            case "Save3":
                SaveCalls++;
                if (args is not null && args.Length > 2)
                {
                    args[1] = 0;
                    args[2] = 0;
                }
                return true;
            case "GetType":
                return (int)swDocumentTypes_e.swDocASSEMBLY;
            case "GetPathName":
                return Path;
            case "GetTitle":
                return System.IO.Path.GetFileName(Path);
            case "get_Extension":
                return Extension;
            default:
                return null;
        }
    }
}

internal sealed class FakePartDocument
{
    public FakePartDocument(string path, int bodyCount = 1)
    {
        Proxy = InteropFakes.Create<IFakePartDocument>((method, _) => method switch
        {
            "GetType" => (int)swDocumentTypes_e.swDocPART,
            "GetPathName" => path,
            "GetTitle" => System.IO.Path.GetFileName(path),
            "GetBodies2" => Enumerable.Range(0, bodyCount).Select(_ => new object()).ToArray(),
            _ => null,
        });
    }

    public IFakePartDocument Proxy { get; }
}

internal sealed class FakeMathUtility
{
    public FakeMathUtility() => Proxy = InteropFakes.Create<IMathUtility>(Handle);

    public IMathUtility Proxy { get; }

    private object? Handle(string method, object?[]? args)
    {
        if (method == "CreateTransform" && args?[0] is double[] data)
            return new FakeMathTransform((double[])data.Clone()).Bind();
        return null;
    }
}
