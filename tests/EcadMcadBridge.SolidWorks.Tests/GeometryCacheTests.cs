using EcadMcadBridge.SolidWorks.Importing;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class GeometryCacheTests
{
    [Fact]
    public void StoreThenRestore_UsesCachedNativePartWithoutImport()
    {
        using var temp = new TempDirectory();
        var (step, native) = WriteArtifacts(temp.Path, "asset.step", "part.sldprt");
        var cache = new GeometryCache(temp.Path + "-cache");

        Assert.True(cache.Store("component-1", "assets/3d/asset.step", step, native, 1, out var storeMessage), storeMessage);
        var target = System.IO.Path.Combine(temp.Path, "restored", "part.sldprt");

        Assert.True(cache.TryRestore(
            "component-1", "assets/3d/asset.step", step, 1, target, out var restore, out var message), message);
        Assert.NotNull(restore);
        Assert.Equal(1, restore!.Asset.ImportedBodyCount);
        Assert.True(restore.Asset.SaveSucceeded);
        Assert.Equal(File.ReadAllBytes(native), File.ReadAllBytes(target));
        Assert.True(File.Exists(cache.ManifestPath));
        Assert.Empty(Directory.GetFiles(System.IO.Path.GetDirectoryName(cache.ManifestPath)!, "*.tmp-*"));
    }

    [Fact]
    public void OneGeometryAsset_IsReusableForMultipleComponents()
    {
        using var temp = new TempDirectory();
        var (step, native) = WriteArtifacts(temp.Path, "shared.step", "shared.sldprt");
        var cache = new GeometryCache(temp.Path + "-cache");
        Assert.True(cache.Store("component-1", "assets/3d/shared.step", step, native, 1, out _));

        Assert.True(cache.TryRestore(
            "component-1", "assets/3d/shared.step", step, 1, System.IO.Path.Combine(temp.Path, "a.sldprt"),
            out var first, out _));
        Assert.True(cache.TryRestore(
            "component-2", "assets/3d/shared.step", step, 1, System.IO.Path.Combine(temp.Path, "b.sldprt"),
            out var second, out _));
        Assert.Equal(1, first!.Asset.ImportedBodyCount);
        Assert.Equal(1, second!.Asset.ImportedBodyCount);
    }

    [Fact]
    public void SameAsset_WithDifferentBodyCounts_KeepsBothCacheEntries()
    {
        using var temp = new TempDirectory();
        var (step, native) = WriteArtifacts(temp.Path, "shared.step", "shared.sldprt");
        var cache = new GeometryCache(temp.Path + "-cache");
        Assert.True(cache.Store("component-1", "assets/3d/shared.step", step, native, 1, out _));
        Assert.True(cache.Store("component-1", "assets/3d/shared.step", step, native, 3, out _));
        Assert.Equal(2, cache.ReadManifest()!.Entries.Count);

        Assert.True(cache.TryRestore(
            "component-1", "assets/3d/shared.step", step, 1,
            System.IO.Path.Combine(temp.Path, "one.sldprt"),
            out var one, out _));
        Assert.True(cache.TryRestore(
            "component-1", "assets/3d/shared.step", step, 3,
            System.IO.Path.Combine(temp.Path, "three.sldprt"),
            out var three, out _));
        Assert.Equal(1, one!.Asset.ImportedBodyCount);
        Assert.Equal(3, three!.Asset.ImportedBodyCount);
    }

    [Fact]
    public void CorruptStep_IsCacheMissAndIsNotDeleted()
    {
        using var temp = new TempDirectory();
        var (step, native) = WriteArtifacts(temp.Path, "asset.step", "part.sldprt");
        var cache = new GeometryCache(temp.Path + "-cache");
        Assert.True(cache.Store("component-1", "assets/3d/asset.step", step, native, 1, out _));
        var entry = Assert.Single(cache.ReadManifest()!.Entries);
        var cachedStep = System.IO.Path.Combine(cache.Root, entry.StepRelativePath.Replace('/', '\\'));
        File.WriteAllText(cachedStep, "corrupt");

        Assert.False(cache.TryRestore(
            "component-1", "assets/3d/asset.step", step, 1, System.IO.Path.Combine(temp.Path, "out.sldprt"),
            out _, out var message));
        Assert.Contains("hash", message, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(cachedStep));
    }

    [Fact]
    public void ChangedSourceGeometry_IsCacheMiss()
    {
        using var temp = new TempDirectory();
        var (step, native) = WriteArtifacts(temp.Path, "asset.step", "part.sldprt");
        var cache = new GeometryCache(temp.Path + "-cache");
        Assert.True(cache.Store("component-1", "assets/3d/asset.step", step, native, 1, out _));

        var changed = System.IO.Path.Combine(temp.Path, "changed.step");
        File.WriteAllText(changed, "changed geometry");

        Assert.False(cache.TryRestore(
            "component-1", "assets/3d/asset.step", changed, 1, System.IO.Path.Combine(temp.Path, "out.sldprt"),
            out _, out var message));
        Assert.Contains("source geometry", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FilenameCollision_GetsDistinctVersionedEntries()
    {
        using var temp = new TempDirectory();
        var firstDir = System.IO.Path.Combine(temp.Path, "a");
        var secondDir = System.IO.Path.Combine(temp.Path, "b");
        Directory.CreateDirectory(firstDir);
        Directory.CreateDirectory(secondDir);
        var (firstStep, firstNative) = WriteArtifacts(firstDir, "same.step", "same.sldprt", "one");
        var (secondStep, secondNative) = WriteArtifacts(secondDir, "same.step", "same.sldprt", "two");
        var cache = new GeometryCache(temp.Path + "-cache");

        Assert.True(cache.Store("component-1", "assets/3d/one.step", firstStep, firstNative, 1, out _));
        Assert.True(cache.Store("component-2", "assets/3d/two.step", secondStep, secondNative, 1, out _));

        var entries = cache.ReadManifest()!.Entries;
        Assert.Equal(2, entries.Count);
        Assert.NotEqual(entries[0].StepRelativePath, entries[1].StepRelativePath);
        Assert.NotEqual(entries[0].NativePartRelativePath, entries[1].NativePartRelativePath);
    }

    [Fact]
    public void InvalidManifest_IsNotOverwritten()
    {
        using var temp = new TempDirectory();
        var (step, native) = WriteArtifacts(temp.Path, "asset.step", "part.sldprt");
        var cache = new GeometryCache(temp.Path + "-cache");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cache.ManifestPath)!);
        File.WriteAllText(cache.ManifestPath, "{ not json");
        var before = File.ReadAllText(cache.ManifestPath);

        Assert.False(cache.Store("component-1", "assets/3d/asset.step", step, native, 1, out var message));
        Assert.Contains("invalid", message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, File.ReadAllText(cache.ManifestPath));
    }

    [Fact]
    public void MissingNativePart_IsCacheMiss()
    {
        using var temp = new TempDirectory();
        var (step, native) = WriteArtifacts(temp.Path, "asset.step", "part.sldprt");
        var cache = new GeometryCache(temp.Path + "-cache");
        Assert.True(cache.Store("component-1", "assets/3d/asset.step", step, native, 1, out _));
        var entry = Assert.Single(cache.ReadManifest()!.Entries);
        File.Delete(System.IO.Path.Combine(cache.Root, entry.NativePartRelativePath.Replace('/', '\\')));

        Assert.False(cache.TryRestore(
            "component-1", "assets/3d/asset.step", step, 1, System.IO.Path.Combine(temp.Path, "out.sldprt"),
            out _, out _));
    }

    [Fact]
    public void UnsupportedManifestSchema_IsCacheMiss()
    {
        using var temp = new TempDirectory();
        var (step, native) = WriteArtifacts(temp.Path, "asset.step", "part.sldprt");
        var cache = new GeometryCache(temp.Path + "-cache");
        Assert.True(cache.Store("component-1", "assets/3d/asset.step", step, native, 1, out _));
        var text = File.ReadAllText(cache.ManifestPath);
        File.WriteAllText(cache.ManifestPath, text.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2"));

        Assert.Null(cache.ReadManifest());
        Assert.False(cache.TryRestore(
            "component-1", "assets/3d/asset.step", step, 1, System.IO.Path.Combine(temp.Path, "out.sldprt"),
            out _, out _));
    }

    private static (string Step, string Native) WriteArtifacts(
        string root,
        string stepName,
        string nativeName,
        string content = "step")
    {
        Directory.CreateDirectory(root);
        var step = System.IO.Path.Combine(root, stepName);
        var native = System.IO.Path.Combine(root, nativeName);
        File.WriteAllText(step, content);
        File.WriteAllText(native, "native-" + content);
        return (step, native);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "bridge-geometry-cache-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                    Directory.Delete(Path, recursive: true);
                var cache = Path + "-cache";
                if (Directory.Exists(cache))
                    Directory.Delete(cache, recursive: true);
            }
            catch
            {
                // Best effort cleanup.
            }
        }
    }
}
