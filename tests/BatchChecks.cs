using System.Text.Json;
using AddressLab;
using Cli = AddressLab.Program;

internal static class BatchChecks
{
    public static void Run(string fixtures, TimeProvider clock, Action<bool, string> check)
    {
        using var oracle = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixtures, "batch.expected.json")));
        var expected = oracle.RootElement;
        var date = new[] { "--as-of", "2026-11-14" };
        var csvPath = Path.Combine(fixtures, "batch.csv");
        var xmlPath = Path.Combine(fixtures, "batch.xml");
        var csv = Call(["batch", csvPath, .. date], 0);
        var xml = Call(["batch", xmlPath, .. date], 0);
        check(csv == xml, "CSV and XML batch manifests produce identical JSON");
        using var reportDoc = JsonDocument.Parse(csv);
        var report = reportDoc.RootElement;
        var reasons = report.GetProperty("byRoleAndReason").EnumerateArray().ToDictionary(
            reason => $"{reason.GetProperty("role").GetString()}/{reason.GetProperty("code").GetString()}",
            reason => reason.GetProperty("findings").GetInt32());
        check(reasons.Count == 4 && expected.GetProperty("reasons").EnumerateObject()
            .All(item => reasons.TryGetValue(item.Name, out var count) && count == item.Value.GetInt32()), "Grouped role/reason counts match the independent oracle");

        using var compared = JsonDocument.Parse(Call(["compare", csvPath, "--before", "2026-11-13", "--after", "2026-11-14"], 0));
        var comparison = compared.RootElement;
        foreach (var phase in new[] { "before", "after" })
        {
            var counters = comparison.GetProperty(phase).GetProperty("statusCounts").EnumerateArray()
                .ToDictionary(status => status.GetProperty("status").GetString()!, status => status.GetProperty("count").GetInt32());
            check(counters.Count == 3 && expected.GetProperty(phase).EnumerateObject().All(item => counters[item.Name] == item.Value.GetInt32()),
                $"Batch statuses for {phase} match the independent oracle");
        }
        var changed = comparison.GetProperty("changed").EnumerateArray().Single();
        check(JsonElement.DeepEquals(changed, expected.GetProperty("change")), "Only free-text debtor moves from Ready to Rejected");
        Call(["compare", csvPath, "--before", "2026-11-14", "--after", "2026-11-15"], 64);

        using var projected = JsonDocument.Parse(Call(["batch", Path.Combine(fixtures, "addresses.csv"), .. date], 0));
        var rows = projected.RootElement.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("result")).ToArray();
        var statuses = rows.Select(row => row.GetProperty("status").GetString());
        check(statuses.SequenceEqual(new[] { "Ready", "Rejected", "Needs Review", "Ready", "Rejected", "Rejected", "Rejected", "Needs Review" }),
            "CSV projection distinguishes layout, role and ambiguous values");
        check(rows[0].GetProperty("structure").GetString() == "AddressProjectionPassed", "CSV projection identifies its structural scope");
        var raw = rows[1].GetProperty("findings").EnumerateArray().Single();
        check(raw.GetProperty("original").GetString() == "9 Fixture Way, Leeds, GB", "Quoted CSV comma and original retained");
        var missing = rows[4].GetProperty("findings").EnumerateArray().Single();
        check(missing.GetProperty("path").GetString() == "/CSV/Record[5]/country" &&
            missing.GetProperty("original").ValueKind == JsonValueKind.Null, "Missing country uses a precise CSV column path");
        check(rows[6].GetProperty("policy").GetString() == "Skipped", "Structurally invalid CSV row skips policy");

        var temp = Path.Combine(Path.GetTempPath(), "addresslab-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var export = Path.Combine(temp, "incomplete.json");
            Call(["batch", csvPath, "--export", export, .. date], 0);
            var originalExport = File.ReadAllText(export);
            using (var exportDoc = JsonDocument.Parse(originalExport))
            {
                var items = exportDoc.RootElement.EnumerateArray().ToArray();
                check(items.Select(item => item.GetProperty("id").GetString()).SequenceEqual(
                    expected.GetProperty("exportIds").EnumerateArray().Select(id => id.GetString())),
                    "Export contains the two address repairs from the oracle");
                check(items[1].GetProperty("originalFields")[0].GetProperty("original").GetString() == "  UNKNOWN  ",
                    "Export preserves the unmodified placeholder");
            }
            Call(["batch", csvPath, "--export", export, .. date], 64);
            check(File.ReadAllText(export) == originalExport, "Export will not overwrite an existing file");
            check(Directory.EnumerateFiles(temp).Count() == 1, "No temporary file left after export collision");

            var projectedExport = Path.Combine(temp, "projected-incomplete.json");
            Call(["batch", Path.Combine(fixtures, "addresses.csv"), "--export", projectedExport, .. date], 0);
            using (var projectedExportDoc = JsonDocument.Parse(File.ReadAllText(projectedExport)))
            {
                var empty = projectedExportDoc.RootElement.EnumerateArray().Single(item => item.GetProperty("id").GetString() == "empty");
                var reason = empty.GetProperty("reasons").EnumerateArray().Single();
                check(reason.GetProperty("code").GetString() == "ADDRESS_FIELDS_MISSING" &&
                    reason.GetProperty("path").GetString() == "/CSV/Record[8]" &&
                    empty.GetProperty("originalFields").GetArrayLength() == 0,
                    "An empty party projection is reviewed and exported without inventing address values.");
            }

            var batch = Path.Combine(temp, "input.csv");
            File.WriteAllText(batch, "id,file\nsame,none.xml\nsame,later.xml\n");
            Call(["batch", batch], 64);
            File.WriteAllText(batch, "id,file\nescape,../none.xml\n");
            Call(["batch", batch], 64);
            File.WriteAllText(batch, "id,file\nbad,\"unclosed\n");
            Call(["batch", batch], 64);
            File.WriteAllText(batch, "id,messageId,role,bic,town,country,line1,line2,line3\r\n" +
                "multi,pacs.008.001.08,Dbtr,,Leeds,GB,\"First line\r\n\r\nLast line\",,\r\n");
            Call(["batch", batch], 64);
            File.WriteAllText(batch, "id,file\n" + string.Concat(Enumerable.Range(0, 101)
                .Select(id => $"r{id},missing.xml\n")));
            Call(["batch", batch], 64);
            File.WriteAllText(batch, "id,file\nmissing,absent.xml\n");
            using var unavailable = JsonDocument.Parse(Call(["batch", batch, .. date], 0));
            check(unavailable.RootElement.GetProperty("rows")[0].GetProperty("result").GetProperty("findings")[0]
                .GetProperty("code").GetString() == "SOURCE_UNAVAILABLE", "Missing XML is reported per record");
            var inputXml = Path.Combine(temp, "batch.xml");
            File.WriteAllText(inputXml, "<!DOCTYPE AddressBatch [<!ENTITY file 'x.xml'>]><AddressBatch><Fixture id='x' file='&file;'/></AddressBatch>");
            Call(["batch", inputXml], 64);
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(temp))
                File.Delete(file);
            Directory.Delete(temp);
        }

        string Call(string[] args, int expectedExit)
        {
            using var output = new StringWriter();
            using var errors = new StringWriter();
            var actual = Cli.Run(args, output, errors, clock);
            check(actual == expectedExit, $"CLI {args[0]} => expected exit {expectedExit}, actual {actual} {errors.ToString().Trim()}".Trim());
            return output.ToString();
        }
    }
}
