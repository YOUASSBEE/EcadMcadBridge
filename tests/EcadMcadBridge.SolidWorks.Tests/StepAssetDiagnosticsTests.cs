using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EcadMcadBridge.SolidWorks.Importing;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class StepAssetDiagnosticsTests
{
    [Fact]
    public void Analyze_ReportsStructureUnitsAndBounds()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteStep(temp.Path, "part.step", MinimalStep());

        var diagnostic = StepAssetDiagnostics.Analyze(path);

        Assert.Equal("part.step", diagnostic.FileName);
        Assert.Contains("AUTOMOTIVE_DESIGN", diagnostic.Schema, StringComparison.Ordinal);
        Assert.Equal(1, diagnostic.SolidBodyCount);
        Assert.Equal(1, diagnostic.ShellCount);
        Assert.Equal(1, diagnostic.FaceCount);
        Assert.Equal(1, diagnostic.LoopCount);
        Assert.Equal(3, diagnostic.MinimumLoopEdgeCount);
        Assert.Equal(3, diagnostic.EdgeCurveCount);
        Assert.Equal(0, diagnostic.DegenerateEdgeCount);
        Assert.Equal("mm", diagnostic.Units);
        Assert.Equal(0, diagnostic.UnresolvedReferenceCount);
        Assert.Equal(0, diagnostic.DuplicateEntityIdCount);
        Assert.False(diagnostic.IsSuspect);
        Assert.Empty(diagnostic.Findings);
        Assert.True(diagnostic.EntityCount > 0);
        Assert.Equal(new FileInfo(path).Length, diagnostic.SizeBytes);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant(),
            diagnostic.Sha256);
        Assert.NotNull(diagnostic.Bounds);
        Assert.Equal(-10d, diagnostic.Bounds!.MinX);
        Assert.Equal(10d, diagnostic.Bounds.MaxX);
        Assert.Equal(-5d, diagnostic.Bounds.MinY);
        Assert.Equal(7.5d, diagnostic.Bounds.MaxY);
        Assert.Equal(20d, diagnostic.Bounds.SizeX);
    }

    [Fact]
    public void Analyze_FlagsUnresolvedReference()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteStep(
            temp.Path,
            "unresolved.step",
            MinimalStep().Replace(
                "#50=LINE('',#20,#70);",
                "#50=LINE('',#20,#777);",
                StringComparison.Ordinal));

        var diagnostic = StepAssetDiagnostics.Analyze(path);

        Assert.True(diagnostic.IsSuspect);
        Assert.Equal(1, diagnostic.UnresolvedReferenceCount);
        Assert.Contains(diagnostic.Findings, item => item.Contains("missing instance", StringComparison.Ordinal));
    }

    [Fact]
    public void Analyze_FlagsDuplicateEntityId()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteStep(
            temp.Path,
            "duplicate.step",
            MinimalStep().Replace(
                "#51=LINE('',#20,#71);",
                "#51=LINE('',#20,#71);\n#51=LINE('',#20,#72);",
                StringComparison.Ordinal));

        var diagnostic = StepAssetDiagnostics.Analyze(path);

        Assert.True(diagnostic.IsSuspect);
        Assert.Equal(1, diagnostic.DuplicateEntityIdCount);
        Assert.Contains(diagnostic.Findings, item => item.Contains("duplicate entity id", StringComparison.Ordinal));
    }

    [Fact]
    public void Analyze_FlagsMissingSolidBody()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteStep(
            temp.Path,
            "surface.step",
            MinimalStep().Replace(
                "#3=MANIFOLD_SOLID_BREP('',#4);",
                "#3=OPEN_SHELL('',(#5));",
                StringComparison.Ordinal));

        var diagnostic = StepAssetDiagnostics.Analyze(path);

        Assert.True(diagnostic.IsSuspect);
        Assert.Equal(0, diagnostic.SolidBodyCount);
        Assert.Contains(diagnostic.Findings, item => item.Contains("no solid body", StringComparison.Ordinal));
    }

    [Fact]
    public void Analyze_FlagsUnsupportedSchema()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteStep(
            temp.Path,
            "schema.step",
            MinimalStep().Replace("AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }", "SOMETHING_ELSE", StringComparison.Ordinal));

        var diagnostic = StepAssetDiagnostics.Analyze(path);

        Assert.Contains(diagnostic.Findings, item => item.Contains("not a supported", StringComparison.Ordinal));
    }

    [Fact]
    public void Inventory_IsDeterministicAndOrdinal()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var second = WriteStep(temp.Path, "b.step", MinimalStep());
        var first = WriteStep(temp.Path, "a.step", MinimalStep());

        var inventory = StepAssetDiagnostics.Inventory(new[] { second, first });
        var repeated = StepAssetDiagnostics.Inventory(new[] { first, second });

        Assert.Equal(new[] { "a.step", "b.step" }, inventory.Select(item => item.FileName));
        Assert.Equal(
            inventory.Select(item => item.FileName + "|" + item.Sha256 + "|" + item.EntityCount).ToArray(),
            repeated.Select(item => item.FileName + "|" + item.Sha256 + "|" + item.EntityCount).ToArray());
    }

    [Fact]
    public void Analyze_IsStableForTheSameInput()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteStep(temp.Path, "stable.step", MinimalStep());

        var first = StepAssetDiagnostics.Analyze(path);
        var second = StepAssetDiagnostics.Analyze(path);

        Assert.Equal(first.Sha256, second.Sha256);
        Assert.Equal(first.EntityCount, second.EntityCount);
        Assert.Equal(first.Bounds, second.Bounds);
        Assert.Equal(first.IsSuspect, second.IsSuspect);
        Assert.Equal(first.Findings, second.Findings);
    }

    [Fact]
    public void Analyze_ReadsSpacedHeaderAndUnits()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteStep(
            temp.Path,
            "spaced.step",
            """
            ISO-10303-21;
            HEADER;
            FILE_DESCRIPTION (( 'STEP AP214' ),
                '1' );
            FILE_NAME ('control-generic.step',
                '2026-11-24T22:47:07',
                ( '' ),
                ( '' ),
                'SwSTEP 2.0',
                'SolidWorks 2026',
                '' );
            FILE_SCHEMA (( 'AUTOMOTIVE_DESIGN' ));
            ENDSEC;
            DATA;
            #1 = MANIFOLD_SOLID_BREP ( 'body', #2 ) ;
            #2 = CLOSED_SHELL ( 'NONE', ( #3 ) ) ;
            #3 = ADVANCED_FACE ( 'NONE', ( #4 ), #5, .T. ) ;
            #4 = FACE_BOUND ( 'NONE', #6, .T. ) ;
            #5 = PLANE ( 'NONE', #13 ) ;
            #6 = EDGE_LOOP ( 'NONE', ( #7, #8, #9 ) ) ;
            #7 = ORIENTED_EDGE ( 'NONE', *, *, #10, .T. ) ;
            #8 = ORIENTED_EDGE ( 'NONE', *, *, #11, .T. ) ;
            #9 = ORIENTED_EDGE ( 'NONE', *, *, #12, .T. ) ;
            #10 = EDGE_CURVE ( 'NONE', #13, #14, #15, .T. ) ;
            #11 = EDGE_CURVE ( 'NONE', #14, #16, #15, .T. ) ;
            #12 = EDGE_CURVE ( 'NONE', #16, #13, #15, .T. ) ;
            #13 = VERTEX_POINT ( 'NONE', #17 ) ;
            #14 = VERTEX_POINT ( 'NONE', #18 ) ;
            #16 = VERTEX_POINT ( 'NONE', #19 ) ;
            #15 = CARTESIAN_POINT ( 'NONE',  ( 5., 5., 0. ) ) ;
            #17 = CARTESIAN_POINT ( 'NONE',  ( 0., 0., 0. ) ) ;
            #18 = CARTESIAN_POINT ( 'NONE',  ( 10., 0., 0. ) ) ;
            #19 = CARTESIAN_POINT ( 'NONE',  ( 0., 10., 0. ) ) ;
            #20 = ( LENGTH_UNIT ( ) NAMED_UNIT ( * ) SI_UNIT ( .MILLI., .METRE. ) ) ;
            ENDSEC;
            END-ISO-10303-21;
            """);

        var diagnostic = StepAssetDiagnostics.Analyze(path);

        Assert.Contains("AUTOMOTIVE_DESIGN", diagnostic.Schema, StringComparison.Ordinal);
        Assert.Equal("mm", diagnostic.Units);
        Assert.Equal(1, diagnostic.SolidBodyCount);
        Assert.Equal(3, diagnostic.MinimumLoopEdgeCount);
        Assert.NotNull(diagnostic.Bounds);
        Assert.Equal(10d, diagnostic.Bounds!.SizeX);
        Assert.Equal(10d, diagnostic.Bounds.SizeY);
        Assert.False(diagnostic.IsSuspect);
    }

    [Fact]
    public void Analyze_DetectsDegenerateEdgeCurves()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteStep(
            temp.Path,
            "degenerate.step",
            """
            ISO-10303-21;
            HEADER;
            FILE_DESCRIPTION (( 'STEP AP214' ), '1' );
            FILE_NAME ('degenerate.step','2026-12-01T00:00:00',('a'),('o'),'p','s','');
            FILE_SCHEMA (( 'AUTOMOTIVE_DESIGN' ));
            ENDSEC;
            DATA;
            #1 = MANIFOLD_SOLID_BREP ( 'body', #2 ) ;
            #2 = CLOSED_SHELL ( 'NONE', ( #3 ) ) ;
            #3 = ADVANCED_FACE ( 'NONE', ( #4 ), #5, .T. ) ;
            #4 = FACE_BOUND ( 'NONE', #6, .T. ) ;
            #5 = PLANE ( 'NONE', #13 ) ;
            #6 = EDGE_LOOP ( 'NONE', ( #7, #8, #9 ) ) ;
            #7 = ORIENTED_EDGE ( 'NONE', *, *, #10, .T. ) ;
            #8 = ORIENTED_EDGE ( 'NONE', *, *, #11, .T. ) ;
            #9 = ORIENTED_EDGE ( 'NONE', *, *, #12, .T. ) ;
            #10 = EDGE_CURVE ( 'NONE', #13, #14, #15, .T. ) ;
            #11 = EDGE_CURVE ( 'NONE', #14, #14, #15, .T. ) ;
            #12 = EDGE_CURVE ( 'NONE', #14, #13, #15, .T. ) ;
            #13 = VERTEX_POINT ( 'NONE', #17 ) ;
            #14 = VERTEX_POINT ( 'NONE', #18 ) ;
            #15 = CARTESIAN_POINT ( 'NONE',  ( 5., 5., 0. ) ) ;
            #17 = CARTESIAN_POINT ( 'NONE',  ( 0., 0., 0. ) ) ;
            #18 = CARTESIAN_POINT ( 'NONE',  ( 10., 0., 0. ) ) ;
            #19 = ( LENGTH_UNIT ( ) NAMED_UNIT ( * ) SI_UNIT ( .MILLI., .METRE. ) ) ;
            ENDSEC;
            END-ISO-10303-21;
            """);

        var diagnostic = StepAssetDiagnostics.Analyze(path);

        Assert.Equal(3, diagnostic.EdgeCurveCount);
        Assert.Equal(2, diagnostic.VertexCount);
        Assert.Equal(1, diagnostic.DegenerateEdgeCount);
        Assert.Contains(diagnostic.Findings, item =>
            item.Contains("identical coordinates", StringComparison.Ordinal));
    }

    private static string WriteStep(string directory, string name, string content)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private static string MinimalStep() =>
        """
            ISO-10303-21;
            HEADER;
            FILE_DESCRIPTION(('test model'),'2;1');
            FILE_NAME('t.step','2026-12-01T00:00:00',('author'),('org'),'pre','sys','');
            FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));
            ENDSEC;
            DATA;
            #1=APPLICATION_CONTEXT('automotive design');
            #2=SI_UNIT(.MILLI.,.METRE.);
            #3=MANIFOLD_SOLID_BREP('',#4);
            #4=CLOSED_SHELL('',(#5));
            #5=ADVANCED_FACE('',(#6),#7,.T.);
            #6=FACE_BOUND('',#8,.T.);
            #7=PLANE('',#9);
            #8=EDGE_LOOP('',(#10,#11,#12));
            #9=AXIS2_PLACEMENT_3D('',#20,#21,#22);
            #10=ORIENTED_EDGE('',*,*,#30,.T.);
            #11=ORIENTED_EDGE('',*,*,#31,.T.);
            #12=ORIENTED_EDGE('',*,*,#32,.T.);
            #20=CARTESIAN_POINT('',(0.,0.,0.));
            #21=DIRECTION('',(0.,0.,1.));
            #22=DIRECTION('',(1.,0.,0.));
            #30=EDGE_CURVE('',#40,#41,#50,.T.);
            #31=EDGE_CURVE('',#41,#42,#51,.T.);
            #32=EDGE_CURVE('',#42,#40,#52,.T.);
            #40=VERTEX_POINT('',#60);
            #41=VERTEX_POINT('',#61);
            #42=VERTEX_POINT('',#62);
            #50=LINE('',#20,#70);
            #51=LINE('',#20,#71);
            #52=LINE('',#20,#72);
            #60=CARTESIAN_POINT('',(-10.,-5.,0.));
            #61=CARTESIAN_POINT('',(10.,-5.,0.));
            #62=CARTESIAN_POINT('',(0.,7.5,0.));
            #70=VECTOR('',#80,1.);
            #71=VECTOR('',#81,1.);
            #72=VECTOR('',#82,1.);
            #80=DIRECTION('',(1.,0.,0.));
            #81=DIRECTION('',(0.,1.,0.));
            #82=DIRECTION('',(-1.,-1.,0.));
            ENDSEC;
            END-ISO-10303-21;
            """;
}
