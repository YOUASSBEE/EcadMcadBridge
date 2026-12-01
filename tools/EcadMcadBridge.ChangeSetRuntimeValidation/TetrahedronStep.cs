using System.Globalization;
using System.Text;

namespace EcadMcadBridge.ChangeSetRuntimeValidation;

/// <summary>Generates a small closed tetrahedron STEP (AP214, mm) with a scale factor.</summary>
internal static class TetrahedronStep
{
    public static string Build(double scale)
    {
        var points = new[]
        {
            new[] { 0.0, 0.0, 0.0 },
            new[] { 10.0 * scale, 0.0, 0.0 },
            new[] { 0.0, 10.0 * scale, 0.0 },
            new[] { 0.0, 0.0, 10.0 * scale },
        };
        var ids = new List<string>();
        var builder = new StringBuilder();
        string Add(string body)
        {
            var id = ids.Count + 1;
            ids.Add("#" + id.ToString(CultureInfo.InvariantCulture) + " = " + body + ";");
            return "#" + id.ToString(CultureInfo.InvariantCulture);
        }

        var context = Add("APPLICATION_CONTEXT('core data for automotive mechanical design processes')");
        Add("APPLICATION_PROTOCOL_DEFINITION('international standard','automotive_design',2000," + context + ")");
        var productContext = Add("PRODUCT_CONTEXT(''," + context + ",'mechanical')");
        var product = Add("PRODUCT('ChangeSetFixture','ChangeSetFixture','',(" + productContext + "))");
        var formation = Add("PRODUCT_DEFINITION_FORMATION('',''," + product + ")");
        var definitionContext = Add("PRODUCT_DEFINITION_CONTEXT('part definition'," + context + ",'design')");
        var definition = Add("PRODUCT_DEFINITION('design',''," + formation + "," + definitionContext + ")");
        var shape = Add("PRODUCT_DEFINITION_SHAPE('',''," + definition + ")");
        var lengthUnit = Add("( LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.) )");
        var angleUnit = Add("( NAMED_UNIT(*) PLANE_ANGLE_UNIT() SI_UNIT($,.RADIAN.) )");
        var solidUnit = Add("( NAMED_UNIT(*) SI_UNIT($,.STERADIAN.) SOLID_ANGLE_UNIT() )");
        var uncertainty = Add("UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.E-05)," + lengthUnit +
                              ",'distance_accuracy_value','')");
        var representationContext = Add(
            "( GEOMETRIC_REPRESENTATION_CONTEXT(3) GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((" + uncertainty +
            ")) GLOBAL_UNIT_ASSIGNED_CONTEXT((" + lengthUnit + "," + angleUnit + "," + solidUnit +
            ")) REPRESENTATION_CONTEXT('Context','3D') )");

        var cartesian = new string[4];
        var vertices = new string[4];
        for (var index = 0; index < 4; index++)
        {
            cartesian[index] = Add("CARTESIAN_POINT('',(" + Number(points[index][0]) + "," +
                                   Number(points[index][1]) + "," + Number(points[index][2]) + "))");
            vertices[index] = Add("VERTEX_POINT(''," + cartesian[index] + ")");
        }

        string Edge(int from, int to)
        {
            var a = points[from];
            var b = points[to];
            var direction = Normalize(new[] { b[0] - a[0], b[1] - a[1], b[2] - a[2] });
            var origin = Add("CARTESIAN_POINT('',(" + Number(a[0]) + "," + Number(a[1]) + "," +
                             Number(a[2]) + "))");
            var dir = Add("DIRECTION('',(" + Number(direction[0]) + "," + Number(direction[1]) + "," +
                          Number(direction[2]) + "))");
            var vector = Add("VECTOR(''," + dir + ",1.)");
            var line = Add("LINE(''," + origin + "," + vector + ")");
            return Add("EDGE_CURVE(''," + vertices[from] + "," + vertices[to] + "," + line + ",.T.)");
        }

        var edges = new Dictionary<string, string>
        {
            ["AB"] = Edge(0, 1),
            ["AC"] = Edge(0, 2),
            ["AD"] = Edge(0, 3),
            ["BC"] = Edge(1, 2),
            ["BD"] = Edge(1, 3),
            ["CD"] = Edge(2, 3),
        };

        string Face((string Edge, bool Forward)[] loop, double[] normal, int planeOrigin)
        {
            var oriented = loop.Select(item => Add("ORIENTED_EDGE('',*,*," + edges[item.Edge] + "," +
                                                    (item.Forward ? ".T." : ".F.") + ")")).ToArray();
            var edgeLoop = Add("EDGE_LOOP('',(" + string.Join(",", oriented) + "))");
            var bound = Add("FACE_OUTER_BOUND(''," + edgeLoop + ",.T.)");
            var origin = Add("CARTESIAN_POINT('',(" + Number(points[planeOrigin][0]) + "," +
                             Number(points[planeOrigin][1]) + "," + Number(points[planeOrigin][2]) + "))");
            var axisDirection = Add("DIRECTION('',(" + Number(normal[0]) + "," + Number(normal[1]) + "," +
                                    Number(normal[2]) + "))");
            var referenceDirection = Add("DIRECTION('',(1.,0.,0.))");
            var axis = Add("AXIS2_PLACEMENT_3D(''," + origin + "," + axisDirection + "," + referenceDirection + ")");
            var plane = Add("PLANE(''," + axis + ")");
            return Add("ADVANCED_FACE('',(" + bound + ")," + plane + ",.T.)");
        }

        var faces = new[]
        {
            Face(new[] { ("AC", true), ("BC", false), ("AB", false) }, new double[] { 0, 0, -1 }, 0),
            Face(new[] { ("AB", true), ("BD", true), ("AD", false) }, new double[] { 0, -1, 0 }, 0),
            Face(new[] { ("AD", true), ("CD", false), ("AC", false) }, new double[] { -1, 0, 0 }, 0),
            Face(new[] { ("BC", true), ("CD", true), ("BD", false) }, Normalize(new double[] { 1, 1, 1 }), 1),
        };

        var shell = Add("CLOSED_SHELL('',(" + string.Join(",", faces) + "))");
        var brep = Add("MANIFOLD_SOLID_BREP('Tetrahedron'," + shell + ")");
        var representation = Add("ADVANCED_BREP_SHAPE_REPRESENTATION('',(" + brep + ")," +
                                 representationContext + ")");
        Add("SHAPE_DEFINITION_REPRESENTATION(" + shape + "," + representation + ")");

        builder.AppendLine("ISO-10303-21;");
        builder.AppendLine("HEADER;");
        builder.AppendLine("FILE_DESCRIPTION(('bridge runtime fixture'),'2;1');");
        builder.AppendLine("FILE_NAME('runtime.step','',(''),(''),'','','');");
        builder.AppendLine("FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));");
        builder.AppendLine("ENDSEC;");
        builder.AppendLine("DATA;");
        foreach (var entity in ids)
            builder.AppendLine(entity);
        builder.AppendLine("ENDSEC;");
        builder.AppendLine("END-ISO-10303-21;");
        return builder.ToString();
    }

    private static double[] Normalize(double[] value)
    {
        var length = Math.Sqrt(value[0] * value[0] + value[1] * value[1] + value[2] * value[2]);
        return new[] { value[0] / length, value[1] / length, value[2] / length };
    }

    private static string Number(double value) =>
        value.ToString("R", CultureInfo.InvariantCulture) + (value == Math.Floor(value) ? "." : string.Empty);
}
