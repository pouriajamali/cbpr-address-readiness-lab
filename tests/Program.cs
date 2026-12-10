using System.Text;
using System.Text.Json;
using AddressLab;

var fixtures = args.Length == 1 ? args[0] : "fixtures";
var post = new DateOnly(2026, 11, 14);
var pre = post.AddDays(-1);
var hybrid = File.ReadAllText(Path.Combine(fixtures, "hybrid.xml"));
var legacy = File.ReadAllText(Path.Combine(fixtures, "legacy.xml"));
const string AddressPath = "/Document/FIToFICstmrCdtTrf/CdtTrfTxInf[1]/Dbtr/PstlAdr";

var checks = 0;
using (var oracle = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixtures, "reference.expected.json"))))
{
    foreach (var row in oracle.RootElement.EnumerateArray())
    {
        var file = row.GetProperty("file").GetString()!;
        var date = DateOnly.ParseExact(row.GetProperty("date").GetString()!, "yyyy-MM-dd");
        using var stream = File.OpenRead(Path.Combine(fixtures, file));
        var actual = XmlPreflight.Validate(stream, file, date);
        var issue = actual.Findings.FirstOrDefault();
        var status = actual.Status == Readiness.NeedsReview ? "Needs Review" : actual.Status.ToString();
        var observed = new[] { status, actual.Structure.ToString(), actual.Policy.ToString(), issue?.Code, issue?.Path, issue?.Original };
        var expected = new[] { "status", "structure", "policy", "code", "path", "original" }
            .Select(key => row.GetProperty(key).GetString());
        Check(observed.SequenceEqual(expected), $"{file} {date:yyyy-MM-dd} => {string.Join(" | ", observed)}");
        if (actual.Structure == StructureStatus.Failed)
            Check(actual.Findings.All(finding => finding.Stage == "Structure"), "Policy short-circuits after failed structure.");
    }
}

Check(Parse(hybrid, post.AddDays(1)).Status == Readiness.Ready, "Day after cutoff");
Check(Parse(legacy, post.AddDays(1)).Findings.Single().Code == "UNSTRUCTURED_ADDRESS", "Cutoff remains active after day one");
Check(Parse(hybrid, AddressPolicy.FirstSupportedDate.AddDays(-1)).Policy == PolicyStatus.DateOutOfScope, "Early date is not asserted");
Check(Parse(hybrid, AddressPolicy.FirstSupportedDate).Status == Readiness.Ready, "First covered date");
Check(Parse(hybrid.Replace("<Ctry>GB</Ctry>", ""), post).Findings.Single().Code == "COUNTRY_REQUIRED", "No country inferred");
Check(Parse(hybrid.Replace("<TwnNm>Leeds</TwnNm>", ""), pre).Findings.Single().Code == "TOWN_REQUIRED", "Hybrid town required during grace");
Check(Parse(hybrid.Replace(">Leeds<", ">   <"), post).Findings.Single().Code == "TOWN_REQUIRED", "Whitespace-only town rejected with no repair");
Check(Parse(hybrid.Replace(">Leeds<", ">???<"), post).Findings.Single().Status == Readiness.NeedsReview, "Placeholder town reviewed");
Check(Parse(hybrid.Replace(">GB<", ">gb<"), post).Structure == StructureStatus.Failed, "Country shape");
Check(Parse(hybrid.Replace("Fixture Way 9", new string('a', 70)), post).Status == Readiness.Ready, "Hybrid line 70 characters");
Check(Parse(hybrid.Replace("Fixture Way 9", new string('a', 71)), post).Structure == StructureStatus.Failed, "Hybrid line 71 characters fails structural ceiling");
Check(Parse(Lines(hybrid, 2, 70), post).Status == Readiness.Ready, "Two hybrid lines");
var third = Parse(Lines(hybrid, 3, 70), post).Findings.Single();
Check(third.Code == "HYBRID_LINE_COUNT" && third.Path == AddressPath + "/AdrLine[3]", "Three hybrid lines point to extra value");
Check(Parse(Lines(legacy, 3, 35), pre).Status == Readiness.Ready, "Three legacy lines of 35 characters");
Check(Parse(Lines(legacy, 3, 36), pre).Findings.All(f => f.Code == "LEGACY_LINE_LENGTH"), "Legacy per-line length");
Check(Parse(Lines(legacy, 4, 35), pre).Findings.Single().Code == "LEGACY_LINE_COUNT", "Legacy line count");
Check(Parse(hybrid.Replace("<NbOfTxs>1<", "<NbOfTxs>2<"), post).Policy == PolicyStatus.Skipped, "Transaction count checked");
Check(Parse(hybrid.Replace("<PstlAdr><TwnNm>Leeds", "<PstlAdr xmlns=\"urn:wrong\"><TwnNm>Leeds"), post).Structure == StructureStatus.Failed,
    "Wrong namespace never bypasses address checks");
Check(Parse(hybrid.Replace("<Nm>Synthetic Sender HYBRID</Nm>", "<Nm>Synthetic Sender HYBRID</Nm><Other><PstlAdr/></Other>"), post)
    .Structure == StructureStatus.Failed, "Unknown element rejected");
Check(Parse(hybrid.Replace("<TwnNm>Leeds</TwnNm>", "<TwnNm><Inner>Leeds</Inner></TwnNm>"), post).Structure == StructureStatus.Failed,
    "Nested town fails before policy");
Check(Parse(hybrid.Replace("<TwnNm>Leeds</TwnNm>", "<TwnNm>Leeds</TwnNm><TwnNm>York</TwnNm>"), post).Structure == StructureStatus.Failed,
    "Duplicate town fails before policy");
Check(Parse("<Document>", post).Findings.Single().Code == "MALFORMED_XML", "Malformed XML");
Check(Parse("<!DOCTYPE Document [<!ENTITY town 'Leeds'>]>" + hybrid[hybrid.IndexOf("<Document", StringComparison.Ordinal)..], post)
    .Findings.Single().Code == "MALFORMED_XML", "DTD disabled");
Check(Parse(hybrid.Replace("Fixture Way 9", new string('a', 1_000_001)), post).Findings.Single().Code == "MALFORMED_XML", "XML size cap");
Check(Parse(hybrid.Replace("<BICFI>LABXZZ00XXX</BICFI>", "<Nm>Agent With No BIC</Nm>"), post).Findings.Single().Code == "AGENT_IDENTITY_REVIEW",
    "Agent without BIC or address requires review");
Check(Parse(hybrid.Replace("<BICFI>LABXZZ00XXX</BICFI>", "<BICFI>LABXZZ00XXX</BICFI><PstlAdr><AdrLine>Fixture Way</AdrLine></PstlAdr>"), post)
    .Findings.Single().Code == "UNSTRUCTURED_ADDRESS", "Agent BIC does not exempt a supplied postal address");
Check(Parse(hybrid.Replace("<BICFI>LABXZZ00XXX</BICFI>", "<BICFI>fake</BICFI>"), post).Structure == StructureStatus.Failed,
    "Malformed BIC");
Check(Parse(legacy.Replace("<Dbtr>", "<UltmtDbtr><Nm>Fixture</Nm><PstlAdr><AdrLine>Fixture Way</AdrLine></PstlAdr></UltmtDbtr><Dbtr>"), pre)
    .Findings.Single().Role == "UltmtDbtr", "Ultimate debtor legacy address disallowed during grace");

foreach (var id in new[] { "admi.024", "camt.025", "camt.052", "camt.053", "camt.054", "camt.060" })
    Check(AddressPolicy.Classify(id + ".001.08") == PolicyScope.DocumentedException, id + " documented scope exception");

Check(AddressPolicy.Classify("camt.060.bad") == PolicyScope.Unsupported, "Exception requires complete versioned ID");
Check(Parse(hybrid.Replace("pacs.008.001.08", "pacs.008.001.09"), post).Status == Readiness.NeedsReview, "Unverified pacs version cannot be Ready");
Check(Parse(hybrid.Replace("pacs.008.001.08", "camt.025.001.08"), post).Structure == StructureStatus.Failed, "Receipt needs receipt envelope");

using var output = new StringWriter();
using var error = new StringWriter();
var clock = new TestClock(new DateTimeOffset(2026, 11, 14, 0, 0, 0, TimeSpan.Zero));
var legacyFile = Path.Combine(fixtures, "legacy.xml");
Check(AddressLab.Program.Run(["validate", legacyFile], output, error, clock) == 2, "UTC clock injection on cutoff");
using (var json = JsonDocument.Parse(output.ToString()))
    Check(json.RootElement.GetProperty("status").GetString() == "Rejected", "CLI output vocabulary");
output.GetStringBuilder().Clear();
Check(AddressLab.Program.Run(["validate", legacyFile, "--as-of", "2026-11-13"], output, error, clock) == 0, "Explicit date overrides clock");
Check(AddressLab.Program.Run(["validate", legacyFile, "--as-of", "2026-02-30"], output, error, clock) == 64, "Date parse error");
Check(AddressLab.Program.Run(["validate", Path.Combine(fixtures, "missing.xml")], output, error, clock) == 64, "I/O command error");

BatchChecks.Run(fixtures, clock, Check);

Console.WriteLine($"PASS {checks} checks");

void Check(bool passed, string description)
{
    if (!passed)
        throw new InvalidOperationException($"FAIL {description}");
    checks++;
    Console.WriteLine($"PASS {description}");
}

static Assessment Parse(string xml, DateOnly date)
{
    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
    return XmlPreflight.Validate(stream, "inline-synthetic.xml", date);
}

static string Lines(string xml, int count, int chars)
{
    const string tag = "<AdrLine>";
    var start = xml.IndexOf(tag, StringComparison.Ordinal);
    var endTag = xml.IndexOf("</AdrLine>", start, StringComparison.Ordinal) + "</AdrLine>".Length;
    var line = tag + new string('A', chars) + "</AdrLine>";
    return xml[..start] + string.Concat(Enumerable.Repeat(line, count)) + xml[endTag..];
}

sealed class TestClock(DateTimeOffset time) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => time;
}
