namespace AddressLab;

internal static class Demo
{
    private static readonly string[] Fixtures = ["hybrid.xml", "legacy.xml", "ambiguous.xml"];

    public static DemoData Build(string directory, DateOnly date)
    {
        var results = Fixtures.Select(name => Program.Read(Path.Combine(directory, name), date)).ToArray();
        var baseline = results.Select(result => new ComparisonBaseline(result.Id,
            result.Structure == StructureStatus.Passed ? Readiness.Ready : Readiness.Rejected)).ToArray();
        var before = AddressPolicy.Cutoff.AddDays(-1);
        var after = AddressPolicy.Cutoff;
        Assessment[] Snapshot(DateOnly asOf) => asOf == date ? results :
            Fixtures.Select(name => Program.Read(Path.Combine(directory, name), asOf)).ToArray();
        return new(date, results, baseline, new(Snapshot(before), Snapshot(after)));
    }

    public static void Write(string destination, DemoData demo)
    {
        using var template = typeof(Demo).Assembly.GetManifestResourceStream("AddressLab.Demo.html")!;
        using var reader = new StreamReader(template);
        Program.WriteNewFile(destination, reader.ReadToEnd().Replace("__LAB_DATA__", Program.Serialize(demo), StringComparison.Ordinal));
    }
}
