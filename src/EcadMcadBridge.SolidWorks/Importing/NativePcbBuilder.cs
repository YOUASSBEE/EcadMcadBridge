using System.Globalization;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.SolidWorks.Interop;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Importing;

public sealed record NativePcbBuildResult(
    bool Success,
    string PartPath,
    int SolidBodies,
    double MinX,
    double MaxX,
    double MinY,
    double MaxY,
    double MinZ,
    double MaxZ,
    double ThicknessMm,
    int CylinderFaces,
    IReadOnlyList<string> FeatureNames,
    IReadOnlyList<SolidWorksDiagnostic> Diagnostics);

/// <summary>
/// Builds an editable native SOLIDWORKS PCB part from the validated board snapshot.
/// All dimensions, holes and cutouts come from the package; no board constants are used.
/// </summary>
public sealed class NativePcbBuilder
{
    private readonly ISldWorks _solidWorks;

    public NativePcbBuilder(ISldWorks solidWorks)
    {
        _solidWorks = solidWorks ?? throw new ArgumentNullException(nameof(solidWorks));
    }

    public NativePcbBuildResult Build(
        BoardSnapshot snapshot,
        string partPath,
        (double R, double G, double B) color)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var diagnostics = new List<SolidWorksDiagnostic>();
        var path = Path.GetFullPath(partPath);
        var thickness = snapshot.Properties.Thickness.Mm ?? 0;
        if (thickness is not > 0)
        {
            return Failure(path, "Board thickness is missing or invalid.", diagnostics);
        }

        var outer = snapshot.Outline.Contours.FirstOrDefault(item => item.Role == ContourRole.Outer);
        if (outer is null || outer.Segments.Count == 0)
        {
            return Failure(path, "Board outline has no Outer contour.", diagnostics);
        }

        var points = outer.Segments
            .SelectMany(segment => new[] { segment.Start, segment.End })
            .Select(point => (X: point.XMm ?? 0, Y: point.YMm ?? 0))
            .Where(point => double.IsFinite(point.X) && double.IsFinite(point.Y))
            .ToArray();
        if (points.Length < 3)
        {
            return Failure(path, "Board outline has too few finite points.", diagnostics);
        }

        var minX = points.Min(point => point.X);
        var minY = points.Min(point => point.Y);
        var maxX = points.Max(point => point.X);
        var maxY = points.Max(point => point.Y);
        var width = maxX - minX;
        var height = maxY - minY;
        if (!(width > 0) || !(height > 0))
        {
            return Failure(path, "Board outline has an invalid extent.", diagnostics);
        }

        var holes = snapshot.Pads
            .Where(pad => pad.Hole is { IsThroughHole: true })
            .Select(pad => new
            {
                pad.Id,
                X = (pad.Position.XMm ?? 0) - minX,
                Y = -((pad.Position.YMm ?? 0) - minY),
                Diameter = (pad.Hole!.Diameter.Mm ?? pad.Hole.SlotWidth.Mm ?? 0),
            })
            .Where(hole => hole.Diameter > 0)
            .ToArray();
        if (holes.Length == 0)
        {
            return Failure(path, "The package contains no Pad/THT holes.", diagnostics);
        }

        var cutouts = snapshot.Outline.Contours
            .Where(contour => contour.Role == ContourRole.Hole)
            .Select(contour => contour.Segments
                .SelectMany(segment => new[] { segment.Start, segment.End })
                .Select(point => (X: (point.XMm ?? 0) - minX, Y: -((point.YMm ?? 0) - minY)))
                .Where(point => double.IsFinite(point.X) && double.IsFinite(point.Y))
                .Distinct()
                .ToArray())
            .Where(points2 => points2.Length >= 3)
            .ToArray();

        ModelDoc2? document = null;
        try
        {
            var template = _solidWorks.GetUserPreferenceStringValue(
                (int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
            document = _solidWorks.NewDocument(template, 0, 0, 0) as ModelDoc2;
            if (document is not PartDoc part)
            {
                return Failure(path, "NewDocument did not create a part.", diagnostics);
            }

            SelectSketchPlane(document, diagnostics);
            document.SketchManager.InsertSketch(true);

            foreach (var segment in outer.Segments)
            {
                if (segment is ArcSegment)
                {
                    return Failure(path, "Arc board outline is not supported by the native PCB builder.", diagnostics);
                }

                document.SketchManager.CreateLine(
                    ((segment.Start.XMm ?? 0) - minX) / 1000.0,
                    -(((segment.Start.YMm ?? 0) - minY)) / 1000.0,
                    0,
                    ((segment.End.XMm ?? 0) - minX) / 1000.0,
                    -(((segment.End.YMm ?? 0) - minY)) / 1000.0,
                    0);
            }

            foreach (var cutout in cutouts)
            {
                for (var index = 0; index < cutout.Length; index++)
                {
                    var a = cutout[index];
                    var b = cutout[(index + 1) % cutout.Length];
                    document.SketchManager.CreateLine(
                        a.X / 1000.0, a.Y / 1000.0, 0,
                        b.X / 1000.0, b.Y / 1000.0, 0);
                }
            }

            foreach (var hole in holes)
            {
                document.SketchManager.CreateCircleByRadius(
                    hole.X / 1000.0,
                    hole.Y / 1000.0,
                    0,
                    hole.Diameter / 2000.0);
            }

            document.SketchManager.InsertSketch(true);
            var extrude = document.FeatureManager.FeatureExtrusion3(
                true, true, false,
                (int)swEndConditions_e.swEndCondBlind, 0, thickness / 1000.0, 0,
                false, false, false, false, 0, 0,
                false, false, false, false,
                true, true, true, 0, 0, false);
            if (extrude is null)
            {
                return Failure(path, "PCB extrude failed.", diagnostics);
            }

            extrude.Name = "PCB_Outline_Extrude";
            document.EditRebuild3();

            var solidBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, false) as object[] ?? Array.Empty<object>();
            if (solidBodies.Length != 1)
            {
                diagnostics.Add(Error("PCB-BUILD-010", "PCB must contain exactly one solid body."));
                return Failure(path, "PCB must contain exactly one solid body.", diagnostics);
            }

            var cylinders = CountCylinderFaces(solidBodies);
            ApplyColor(solidBodies, color);

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var saveErrors = 0;
            var saveWarnings = 0;
            var saved = document.Extension.SaveAs3(
                path,
                (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                null, null, ref saveErrors, ref saveWarnings);
            if (!saved || saveErrors != 0 || !File.Exists(path))
            {
                return Failure(path, "PCB SaveAs failed.", diagnostics);
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add(Error("PCB-BUILD-001", ex.GetType().Name + ": " + ex.Message));
            return Failure(path, "Native PCB build failed.", diagnostics);
        }
        finally
        {
            if (document is not null)
            {
                try { _solidWorks.CloseDoc(document.GetTitle()); } catch { }
            }
        }

        return Inspect(path, thickness, color, diagnostics);
    }

    private NativePcbBuildResult Inspect(
        string path,
        double nominalThickness,
        (double R, double G, double B) color,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var solidWorks = _solidWorks;
        var errors = 0;
        var warnings = 0;
        var reopened = solidWorks.OpenDoc6(
            path,
            (int)swDocumentTypes_e.swDocPART,
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
            string.Empty, ref errors, ref warnings) as ModelDoc2;
        if (reopened is null || errors != 0)
        {
            diagnostics.Add(Error("PCB-BUILD-003", "PCB reopen failed."));
            return Failure(path, "PCB reopen failed.", diagnostics);
        }

        try
        {
            var bodies = ((PartDoc)reopened).GetBodies2((int)swBodyType_e.swSolidBody, false) as object[] ?? Array.Empty<object>();
            var box = bodies.OfType<IBody2>().FirstOrDefault()?.GetBodyBox() as double[] ?? Array.Empty<double>();
            var features = (reopened.FeatureManager.GetFeatures(false) as object[] ?? Array.Empty<object>())
                .OfType<Feature>().Select(feature => feature.Name).Where(name => name is not null).ToArray();
            var cylinders = CountCylinderFaces(bodies);
            var bbox = box.Length >= 6 ? box.Select(value => value * 1000).ToArray() : Array.Empty<double>();
            if (bodies.Length != 1)
                diagnostics.Add(Error("PCB-BUILD-011", "Reopened PCB must contain exactly one solid body."));
            if (Math.Abs((bbox.ElementAtOrDefault(5) - bbox.ElementAtOrDefault(4)) - nominalThickness) > 0.01)
                diagnostics.Add(Error("PCB-BUILD-012", "Reopened PCB thickness does not match the snapshot."));
            if (!features.Contains("PCB_Outline_Extrude"))
                diagnostics.Add(Error("PCB-BUILD-013", "PCB_Outline_Extrude is missing after reopen."));
            if (cylinders < 15)
                diagnostics.Add(Error("PCB-BUILD-014", "Reopened PCB has fewer than 15 cylindrical hole faces."));
            var readback = ReadColor(bodies);
            if (readback.Length >= 3
                && (Math.Abs(readback[0] - color.R) > 0.01
                    || Math.Abs(readback[1] - color.G) > 0.01
                    || Math.Abs(readback[2] - color.B) > 0.01))
            {
                diagnostics.Add(Error("PCB-BUILD-015", "Reopened PCB color does not match the package color."));
            }

            return new NativePcbBuildResult(
                diagnostics.All(item => item.Severity != SolidWorksDiagnosticSeverity.Error),
                path,
                bodies.Length,
                bbox.ElementAtOrDefault(0), bbox.ElementAtOrDefault(1),
                bbox.ElementAtOrDefault(2), bbox.ElementAtOrDefault(3),
                bbox.ElementAtOrDefault(4), bbox.ElementAtOrDefault(5),
                bbox.ElementAtOrDefault(5) - bbox.ElementAtOrDefault(4),
                cylinders, features, diagnostics);
        }
        finally
        {
            try { solidWorks.CloseDoc(reopened.GetTitle()); } catch { }
        }
    }

    private static void SelectSketchPlane(ModelDoc2 document, List<SolidWorksDiagnostic> diagnostics)
    {
        var features = (document.FeatureManager.GetFeatures(true) as object[] ?? Array.Empty<object>())
            .OfType<Feature>()
            .ToArray();
        var plane = features.FirstOrDefault(feature =>
                string.Equals(feature.Name, "Сверху", StringComparison.Ordinal)
                || string.Equals(feature.Name, "Top Plane", StringComparison.OrdinalIgnoreCase))
            ?? features.FirstOrDefault(feature =>
                feature.GetTypeName2() == "RefPlane");
        if (plane is null)
        {
            diagnostics.Add(Error("PCB-BUILD-004", "A sketch reference plane was not found."));
            throw new InvalidOperationException("A sketch reference plane was not found.");
        }

        plane.Select2(false, 0);
    }

    private static int CountCylinderFaces(object[] bodies) =>
        bodies.OfType<IBody2>()
            .SelectMany(body => (body.GetFaces() as object[] ?? Array.Empty<object>()).OfType<IFace2>())
            .Count(face => face.GetSurface() is ISurface surface && surface.IsCylinder());

    private static void ApplyColor(object[] bodies, (double R, double G, double B) color)
    {
        var values = new[] { color.R, color.G, color.B, 0.2, 0.8, 0.5, 0.5, 0.0, 0.0 };
        foreach (var body in bodies.OfType<IBody2>())
        {
            try { body.MaterialPropertyValues = values; } catch { }
        }
    }

    private static double[] ReadColor(object[] bodies)
    {
        foreach (var body in bodies.OfType<IBody2>())
        {
            try
            {
                if (body.MaterialPropertyValues is double[] values && values.Length >= 3)
                    return values.Take(3).ToArray();
            }
            catch { }
        }

        return Array.Empty<double>();
    }

    private static SolidWorksDiagnostic Error(string code, string message) =>
        new(code, SolidWorksDiagnosticSeverity.Error, "pcb", message);

    private static NativePcbBuildResult Failure(string path, string message, List<SolidWorksDiagnostic> diagnostics)
    {
        diagnostics.Add(Error("PCB-BUILD-000", message));
        return new NativePcbBuildResult(
            false, path, 0, 0, 0, 0, 0, 0, 0, 0, 0, Array.Empty<string>(), diagnostics);
    }
}
