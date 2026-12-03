using System.Security.Cryptography;
using EcadMcadBridge.Core.Packaging;
using Xunit;

namespace EcadMcadBridge.Core.Tests;

public sealed class PackageRepresentationManifestTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void ValidManifest_WithAllThreeKinds_RoundTrips()
    {
        var manifest = Manifest();

        var json = PackageRepresentationManifestJson.Serialize(manifest);
        var parsed = PackageRepresentationManifestJson.Deserialize(json);

        Assert.True(PackageRepresentationManifestJson.Validate(manifest).IsValid);
        Assert.True(PackageRepresentationManifestJson.Validate(parsed).IsValid);
        Assert.Equal(3, parsed.Components.Count);
    }

    [Fact]
    public void Geometryless_WithBoundingBox_IsRejected()
    {
        var manifest = Manifest();
        manifest.Components[2].BoundingBox = new RepresentationBoundingBox { MaxX = 1 };

        var result = PackageRepresentationManifestJson.Validate(manifest);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("Geometryless must not carry a bounding box", StringComparison.Ordinal));
    }

    [Fact]
    public void Geometryless_WithBodyCount_IsRejected()
    {
        var manifest = Manifest();
        manifest.Components[2].BodyCount = 1;

        var result = PackageRepresentationManifestJson.Validate(manifest);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("zero body", StringComparison.Ordinal));
    }

    [Fact]
    public void Geometryless_PreservesEcadIdentityWithoutGeometry()
    {
        var manifest = Manifest();
        var entry = manifest.Components[2];

        Assert.Equal("altium:component:EMPTY", entry.ComponentId);
        Assert.Equal("C3", entry.Designator);
        Assert.Equal("CASE-A", entry.Footprint);
        Assert.True(entry.IsGeometryless);
        Assert.Equal(RepresentationGeometryStatuses.GeometryAbsent, entry.GeometryStatus);
        Assert.True(entry.OccurrenceSupported);
        Assert.True(PackageRepresentationManifestJson.Validate(manifest).IsValid);
    }

    [Fact]
    public void DuplicateDesignator_IsRejected()
    {
        var manifest = Manifest();
        manifest.Components[1].Designator = manifest.Components[0].Designator;

        var result = PackageRepresentationManifestJson.Validate(manifest);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("Duplicate designator", StringComparison.Ordinal));
    }

    [Fact]
    public void InvalidStepSha_IsRejected()
    {
        var manifest = Manifest();
        manifest.Components[0].StepSha256 = "not-a-sha";

        var result = PackageRepresentationManifestJson.Validate(manifest);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("stepSha256", StringComparison.Ordinal));
    }

    [Fact]
    public void AtomicWrite_RoundTripsAndDetectsStaleArtifact()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bridge-representation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var artifact = Path.Combine(directory, "part.SLDPRT");
            File.WriteAllText(artifact, "native-part");
            var artifactSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(artifact))).ToLowerInvariant();
            var manifest = Manifest();
            foreach (var entry in manifest.Components)
            {
                entry.NativeArtifactPath = artifact;
                entry.NativeArtifactSha256 = artifactSha;
            }

            var path = Path.Combine(directory, PackageRepresentationManifest.FileName);
            PackageRepresentationManifestJson.WriteAtomic(path, manifest);
            var loaded = PackageRepresentationManifestJson.LoadValidated(path);

            Assert.True(PackageRepresentationManifestJson.ValidateArtifacts(loaded).IsValid);

            File.WriteAllText(artifact, "changed-native-part");
            Assert.False(PackageRepresentationManifestJson.ValidateArtifacts(loaded).IsValid);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static PackageRepresentationManifest Manifest() => new()
    {
        PackageId = "ce9bf18d-c9ad-46a8-9a22-2f024623fdf6",
        PackageFingerprint = new RepresentationPackageFingerprint
        {
            SourceDocumentSha256 = Sha,
        },
        Components =
        {
            new PackageRepresentationEntry
            {
                ComponentId = "altium:component:PART",
                Designator = "R1",
                Side = "top",
                Footprint = "R0402",
                StepSha256 = Sha,
                RepresentationKind = RepresentationKinds.Part,
                NativeArtifactPath = @"native\R1.SLDPRT",
                NativeArtifactSha256 = Sha,
                BodyCount = 1,
                BoundingBox = Box(),
                GeometryStatus = RepresentationGeometryStatuses.Solid,
                GeometryProvenance = "STEP asset imported as SLDPRT.",
                ValidationStatus = "Verified",
                OccurrenceSupported = true,
                DatabaseRecordProvenance = RepresentationProvenanceStatuses.Complete,
            },
            new PackageRepresentationEntry
            {
                ComponentId = "altium:component:ASM",
                Designator = "T1",
                Side = "top",
                Footprint = "SOT-23",
                StepSha256 = Sha,
                RepresentationKind = RepresentationKinds.Subassembly,
                NativeArtifactPath = @"native\T1.SLDASM",
                NativeArtifactSha256 = Sha,
                BodyCount = 2,
                NestedComponentCount = 3,
                BoundingBox = Box(),
                GeometryStatus = RepresentationGeometryStatuses.SolidAssembly,
                GeometryProvenance = "STEP assembly preserved as SLDASM.",
                ValidationStatus = "Verified",
                OccurrenceSupported = true,
                DatabaseRecordProvenance = RepresentationProvenanceStatuses.NotApplicable,
            },
            new PackageRepresentationEntry
            {
                ComponentId = "altium:component:EMPTY",
                Designator = "C3",
                Side = "top",
                Footprint = "CASE-A",
                StepSha256 = Sha,
                RepresentationKind = RepresentationKinds.Geometryless,
                NativeArtifactPath = @"native\C3.SLDPRT",
                NativeArtifactSha256 = Sha,
                GeometryStatus = RepresentationGeometryStatuses.GeometryAbsent,
                GeometryProvenance = "Empty STEP placeholder; no geometry.",
                ValidationStatus = "GeometrylessSaved",
                OccurrenceSupported = true,
                DatabaseRecordProvenance = RepresentationProvenanceStatuses.Incomplete,
            },
        },
    };

    private static RepresentationBoundingBox Box() => new()
    {
        MinX = -1,
        MinY = -1,
        MinZ = 0,
        MaxX = 1,
        MaxY = 1,
        MaxZ = 1,
    };
}
