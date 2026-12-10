namespace AddressLab;

internal static class Demo
{
    private static readonly string[] Fixtures = ["hybrid.xml", "legacy.xml", "ambiguous.xml"];

    public static DemoData Build(string directory, DateOnly date)
    {
        var results = Fixtures.Select(name => Program.Read(Path.Combine(directory, name), date)).ToArray();
        var baseline = results.Select(result => new ComparisonBaseline(result.Id,
            result.Structure == StructureStatus.Passed ? Readiness.Ready : Readiness.Rejected)).ToArray();
        return new(date, results, baseline);
    }

    public static void Write(string destination, DemoData demo)
    {
        using var template = typeof(Demo).Assembly.GetManifestResourceStream("AddressLab.Demo.html")!;
        using var reader = new StreamReader(template);
        using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
        using var writer = new StreamWriter(stream);
        writer.Write(reader.ReadToEnd().Replace("__LAB_DATA__", Program.Serialize(demo), StringComparison.Ordinal));
    }
}
