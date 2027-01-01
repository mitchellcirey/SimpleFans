using System.Windows.Media;

namespace SimpleFans;

public static class UiGlyphs
{
    // Draw on a 24 × 24 canvas with a rounded 1.7 stroke and no fill.
    private static Geometry Outline(string path)
    {
        var geometry=Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    public static Geometry Home { get; }=Outline(
        "M3.25 10.25 L12 2.75 20.75 10.25 V19.5 Q20.75 21 19.25 21 H15 V14 H9 V21 H4.75 Q3.25 21 3.25 19.5 Z");

    public static Geometry Fan { get; }=Outline(
        "M9.5 12 A2.5 2.5 0 1 0 14.5 12 A2.5 2.5 0 1 0 9.5 12 Z "+
        "M10.4 10.1 C9.8 5 13 1.6 17.3 3 C20.1 4 17.3 7.8 13.4 9.95 "+
        "M13.9 10.4 C19 9.8 22.4 13 21 17.3 C20 20.1 16.2 17.3 14.05 13.4 "+
        "M13.6 13.9 C14.2 19 11 22.4 6.7 21 C3.9 20 6.7 16.2 10.6 14.05 "+
        "M10.1 13.6 C5 14.2 1.6 11 3 6.7 C4 3.9 7.8 6.7 9.95 10.6");

    public static Geometry Widget { get; }=Outline(
        "M4 3 H20 Q22 3 22 5 V17 Q22 19 20 19 H4 Q2 19 2 17 V5 Q2 3 4 3 Z "+
        "M12 19 V22 M8 22 H16 M12 7 H18 V11 H12 Z");

    public static Geometry Hardware { get; }=Outline(
        "M7 5 H17 Q19 5 19 7 V17 Q19 19 17 19 H7 Q5 19 5 17 V7 Q5 5 7 5 Z M9 9 H15 V15 H9 Z "+
        "M9 2 V5 M15 2 V5 M9 19 V22 M15 19 V22 M2 9 H5 M2 15 H5 M19 9 H22 M19 15 H22");

    public static Geometry Notes { get; }=Outline(
        "M6 2.5 H14 L20 8.5 V19.5 Q20 21.5 18 21.5 H6 Q4 21.5 4 19.5 V4.5 Q4 2.5 6 2.5 Z "+
        "M14 2.5 V8.5 H20 M8 12 H16 M8 16 H14");

    public static Geometry AiApps { get; }=Outline(
        "M5 3 H15 Q18 3 18 6 V12 Q18 15 15 15 H9 L4 19 V15 Q2 15 2 12 V6 Q2 3 5 3 Z "+
        "M9 7.5 H14 M6 10.5 H11 M21 8 V16 Q21 18 19 18 V21 L15 18 H11");

    public static Geometry Settings { get; }=Outline(
        "M10.4 2 H13.6 L14.2 4.3 15.9 5 18 3.8 20.2 6 19 8.1 19.7 9.8 22 10.4 "+
        "V13.6 L19.7 14.2 19 15.9 20.2 18 18 20.2 15.9 19 14.2 19.7 13.6 22 "+
        "H10.4 L9.8 19.7 8.1 19 6 20.2 3.8 18 5 15.9 4.3 14.2 2 13.6 "+
        "V10.4 L4.3 9.8 5 8.1 3.8 6 6 3.8 8.1 5 9.8 4.3 Z "+
        "M8.6 12 A3.4 3.4 0 1 0 15.4 12 A3.4 3.4 0 1 0 8.6 12 Z");

    public static Geometry Sun { get; }=Outline(
        "M7.4 12 A4.6 4.6 0 1 0 16.6 12 A4.6 4.6 0 1 0 7.4 12 Z "+
        "M12 1.8 V4 M12 20 V22.2 M1.8 12 H4 M20 12 H22.2 "+
        "M4.8 4.8 L6.4 6.4 M17.6 17.6 L19.2 19.2 M4.8 19.2 L6.4 17.6 M17.6 6.4 L19.2 4.8");

    public static Geometry Moon { get; }=Outline(
        "M21.2 13.2 A9.35 9.35 0 1 1 10.8 2.8 A7.6 7.6 0 0 0 21.2 13.2 Z");

    public static Geometry Power { get; }=Outline(
        "M12 2.2 V11.2 M6.3 5.4 A9 9 0 1 0 17.7 5.4");

    // The blue logo has white blades. Redraw them in the title bar color
    // over its one-color mask using the same outline as the tray icon.
    public static Geometry Rotor { get; }=MakeRotor();
    private static Geometry MakeRotor()
    {
        var rotor=new GeometryGroup {FillRule=FillRule.Nonzero};
        var blade=Outline("M-7,-5 C-10,-14 -10,-26 -2,-26 C5,-26 11,-24 11,-20 C11,-17 4,-16 3,-7 L0,0 Z");
        for(int i=0;i<5;i++)
        {
            var copy=blade.Clone();
            copy.Transform=new RotateTransform(72*i);
            rotor.Children.Add(copy);
        }
        rotor.Children.Add(new EllipseGeometry(new(0,0),8.7,8.7));
        var result=Geometry.Combine(rotor,new EllipseGeometry(new(0,0),5.4,5.4),GeometryCombineMode.Exclude,
            new MatrixTransform(.31,0,0,.31,11.65,25.1));
        result.Freeze();
        return result;
    }
}
