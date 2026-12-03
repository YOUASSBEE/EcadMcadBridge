namespace EcadMcadBridge.SolidWorks.Tests;

/// <summary>
/// Small, project-owned STEP fixtures for the geometry preparation pipeline. They are deliberately
/// minimal structural STEP files, not user or third-party CAD data.
/// </summary>
internal static class StepTestFixtures
{
    public const string OneBody =
        "ISO-10303-21;\n" +
        "HEADER;\n" +
        "FILE_DESCRIPTION(('bridge fixture'),'2;1');\n" +
        "FILE_NAME('one-body.step','',(''),(''),'','','');\n" +
        "FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\n" +
        "ENDSEC;\n" +
        "DATA;\n" +
        "#1 = SI_UNIT(.MILLI.,.METRE.);\n" +
        "#2 = CARTESIAN_POINT('',(0.,0.,0.));\n" +
        "#3 = CARTESIAN_POINT('',(10.,20.,5.));\n" +
        "#4 = CARTESIAN_POINT('',(-2.,3.,0.));\n" +
        "#5 = VERTEX_POINT('',#2);\n" +
        "#6 = VERTEX_POINT('',#3);\n" +
        "#7 = VERTEX_POINT('',#4);\n" +
        "#8 = CLOSED_SHELL('',(#5,#6,#7));\n" +
        "#9 = MANIFOLD_SOLID_BREP('body',#8);\n" +
        "ENDSEC;\n" +
        "END-ISO-10303-21;\n";

    public const string TwoBodies =
        "ISO-10303-21;\n" +
        "HEADER;\n" +
        "FILE_DESCRIPTION(('bridge fixture'),'2;1');\n" +
        "FILE_NAME('two-bodies.step','',(''),(''),'','','');\n" +
        "FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\n" +
        "ENDSEC;\n" +
        "DATA;\n" +
        "#1 = SI_UNIT(.MILLI.,.METRE.);\n" +
        "#2 = CARTESIAN_POINT('',(0.,0.,0.));\n" +
        "#3 = CARTESIAN_POINT('',(10.,20.,5.));\n" +
        "#4 = CARTESIAN_POINT('',(30.,-5.,2.));\n" +
        "#5 = VERTEX_POINT('',#2);\n" +
        "#6 = VERTEX_POINT('',#3);\n" +
        "#7 = VERTEX_POINT('',#4);\n" +
        "#8 = CLOSED_SHELL('',(#5,#6));\n" +
        "#9 = MANIFOLD_SOLID_BREP('body-a',#8);\n" +
        "#10 = CLOSED_SHELL('',(#7));\n" +
        "#11 = MANIFOLD_SOLID_BREP('body-b',#10);\n" +
        "ENDSEC;\n" +
        "END-ISO-10303-21;\n";

    public const string OneBodyB =
        "ISO-10303-21;\n" +
        "HEADER;\n" +
        "FILE_DESCRIPTION(('bridge fixture'),'2;1');\n" +
        "FILE_NAME('one-body-b.step','',(''),(''),'','','');\n" +
        "FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\n" +
        "ENDSEC;\n" +
        "DATA;\n" +
        "#1 = SI_UNIT(.MILLI.,.METRE.);\n" +
        "#2 = CARTESIAN_POINT('',(0.,0.,0.));\n" +
        "#3 = CARTESIAN_POINT('',(7.,8.,9.));\n" +
        "#4 = CARTESIAN_POINT('',(-1.,2.,0.));\n" +
        "#5 = VERTEX_POINT('',#2);\n" +
        "#6 = VERTEX_POINT('',#3);\n" +
        "#7 = VERTEX_POINT('',#4);\n" +
        "#8 = CLOSED_SHELL('',(#5,#6,#7));\n" +
        "#9 = MANIFOLD_SOLID_BREP('body',#8);\n" +
        "ENDSEC;\n" +
        "END-ISO-10303-21;\n";

    public const string ComplexUnits =
        "ISO-10303-21;\n" +
        "HEADER;\n" +
        "FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\n" +
        "ENDSEC;\n" +
        "DATA;\n" +
        "#1 = ( LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.) );\n" +
        "#2 = ( GEOMETRIC_REPRESENTATION_CONTEXT(3) GLOBAL_UNIT_ASSIGNED_CONTEXT((#1)) REPRESENTATION_CONTEXT('','') );\n" +
        "#3 = CARTESIAN_POINT('',(0.,0.,0.));\n" +
        "#4 = CARTESIAN_POINT('',(10.,20.,5.));\n" +
        "#5 = CARTESIAN_POINT('',(-2.,3.,0.));\n" +
        "#6 = VERTEX_POINT('',#3);\n" +
        "#7 = VERTEX_POINT('',#4);\n" +
        "#8 = VERTEX_POINT('',#5);\n" +
        "#9 = CLOSED_SHELL('',(#6,#7,#8));\n" +
        "#10 = MANIFOLD_SOLID_BREP('body',#9);\n" +
        "#11 = ADVANCED_BREP_SHAPE_REPRESENTATION('',(#10),#2);\n" +
        "ENDSEC;\nEND-ISO-10303-21;\n";

    public const string Empty = "";

    public const string Corrupt =
        "ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('AUTOMOTIVE_DESIGN'));\nENDSEC;\nDATA;\n#1 = MANIFOLD_SOLID_BREP('x'\nENDSEC;\nEND-ISO-10303-21;\n";

    public const string UnsupportedSchema =
        "ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('GEOMETRY_GENERIC'));\nENDSEC;\nDATA;\n" +
        "#1 = SI_UNIT(.MILLI.,.METRE.);\n" +
        "#2 = CARTESIAN_POINT('',(0.,0.,0.));\n" +
        "#3 = MANIFOLD_SOLID_BREP('body',#2);\n" +
        "ENDSEC;\nEND-ISO-10303-21;\n";

    public const string MissingUnits =
        "ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('AUTOMOTIVE_DESIGN'));\nENDSEC;\nDATA;\n" +
        "#1 = CARTESIAN_POINT('',(0.,0.,0.));\n" +
        "#2 = CARTESIAN_POINT('',(1.,1.,1.));\n" +
        "#3 = MANIFOLD_SOLID_BREP('body',#1);\n" +
        "ENDSEC;\nEND-ISO-10303-21;\n";

    public const string NoBodies =
        "ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('AUTOMOTIVE_DESIGN'));\nENDSEC;\nDATA;\n" +
        "#1 = SI_UNIT(.MILLI.,.METRE.);\n" +
        "#2 = CARTESIAN_POINT('',(0.,0.,0.));\n" +
        "#3 = CARTESIAN_POINT('',(1.,1.,1.));\n" +
        "ENDSEC;\nEND-ISO-10303-21;\n";
}
