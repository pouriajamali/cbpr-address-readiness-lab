using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;

namespace AddressLab;

public sealed record BatchRow(string Source, Assessment Result);
public sealed record StatusCount(Readiness Status, int Count);
public sealed record ReasonCount(string Role, string Code, Readiness Status, int Findings);
public sealed record Transition(string Id, Readiness Before, Readiness After);
public sealed record BatchReport(DateOnly AsOf, IReadOnlyList<BatchRow> Rows, IReadOnlyList<StatusCount> StatusCounts,
    IReadOnlyList<ReasonCount> ByRoleAndReason);
public sealed record BatchComparison(BatchReport Before, BatchReport After, IReadOnlyList<Transition> Changed);
public sealed record IncompleteRecord(string Id, string Source, string? MessageId, string Role,
    string AddressPath, IReadOnlyList<Field> OriginalFields, IReadOnlyList<Finding> Reasons);

internal sealed record BatchInput(string Source, Func<DateOnly, Assessment> Evaluate);

internal static class Batch
{
    private const int MaxRows = 100;
    private const int MaxBatchBytes = 2_000_000;
    private const int MaxFixtureBytes = 1_000_000;
    private static readonly string[] ManifestHeader = ["id", "file"];
    private static readonly string[] AddressHeader = ["id", "messageId", "role", "bic", "town", "country", "line1", "line2", "line3"];

    public static BatchReport Run(string path, DateOnly date) => Run(Load(path), date);

    public static BatchComparison Compare(string path, DateOnly before, DateOnly after)
    {
        if (before >= AddressPolicy.Cutoff || after < AddressPolicy.Cutoff)
            throw new ArgumentException("Expected a before date earlier than 2026-11-14 and an after date on or after it.");
        if (before < AddressPolicy.FirstSupportedDate)
            throw new ArgumentException("The comparison starts on or after 2025-11-23.");

        var input = Load(path);
        var left = Run(input, before);
        var right = Run(input, after);
        var changes = left.Rows.Zip(right.Rows, (a, b) => new Transition(a.Result.Id, a.Result.Status, b.Result.Status))
            .Where(item => item.Before != item.After).ToArray();
        return new(left, right, changes);
    }

    public static IReadOnlyList<IncompleteRecord> Incomplete(BatchReport report) =>
        report.Rows.SelectMany(row =>
            row.Result.Addresses.Select(address => new IncompleteRecord(row.Result.Id, row.Source,
                row.Result.MessageId, address.Role, address.Path, address.Fields, row.Result.Findings
                    .Where(finding => finding.Stage == "Policy" && finding.Status != Readiness.Ready &&
                        finding.Role == address.Role &&
                        (finding.Path == address.Path || finding.Path.StartsWith(address.Path + "/", StringComparison.Ordinal)))
                    .ToArray())))
            .Where(record => record.Reasons.Count > 0).ToArray();

    private static BatchReport Run(IReadOnlyList<BatchInput> inputs, DateOnly date)
    {
        var rows = inputs.Select(input => new BatchRow(input.Source, input.Evaluate(date))).ToArray();
        var statuses = Enum.GetValues<Readiness>().Select(status =>
            new StatusCount(status, rows.Count(row => row.Result.Status == status))).ToArray();
        var reasons = rows.SelectMany(row => row.Result.Findings)
            .GroupBy(finding => (finding.Role, finding.Code, finding.Status))
            .OrderBy(group => group.Key.Role, StringComparer.Ordinal).ThenBy(group => group.Key.Code, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Status)
            .Select(group => new ReasonCount(group.Key.Role, group.Key.Code, group.Key.Status, group.Count())).ToArray();
        return new(date, rows, statuses, reasons);
    }

    private static IReadOnlyList<BatchInput> Load(string path)
    {
        using var stream = new MemoryStream(ReadBounded(path, MaxBatchBytes), writable: false);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var inputs = new List<BatchInput>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var extension = Path.GetExtension(path);

        if (extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            ReadCsv();
        }
        else if (extension.Equals(".xml", StringComparison.OrdinalIgnoreCase))
        {
            ReadXml();
        }
        else
        {
            throw new ArgumentException("Expected a .csv or .xml batch file.");
        }
        if (inputs.Count == 0)
            throw new ArgumentException("Batch requires at least one record.");
        return inputs;

        void Add(string id, Func<BatchInput> bind)
        {
            if (inputs.Count == MaxRows)
                throw new ArgumentException($"Batch is limited to {MaxRows} records.");
            if (string.IsNullOrWhiteSpace(id) || id != id.Trim() || id.Length > 64 || id.Any(char.IsControl) || !ids.Add(id))
                throw new ArgumentException("Batch requires unique, non-blank IDs up to 64 characters with no surrounding spaces or control characters.");
            inputs.Add(bind());
        }

        void ReadCsv()
        {
            try
            {
                using var csv = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
                var header = ParseCsvLine(csv.ReadLine() ?? "");
                var manifest = header.SequenceEqual(ManifestHeader);
                if (!manifest && !header.SequenceEqual(AddressHeader))
                    throw new ArgumentException("CSV header must match the XML manifest or address projection contract in the quickstart.");

                var record = 0;
                while (csv.ReadLine() is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;
                    record++;
                    var cells = ParseCsvLine(line);
                    if (cells.Length != header.Length)
                        throw new ArgumentException($"Wrong number of CSV cells in data record {record}.");
                    if (manifest)
                        Add(cells[0], () => BindFixture(directory, cells[0], cells[1]));
                    else
                        Add(cells[0], () => CsvAddress.Bind(cells, record));
                }
            }
            catch (MalformedLineException)
            {
                throw new ArgumentException("Malformed quoted CSV record. The lab requires one physical line per record.");
            }
        }

        void ReadXml()
        {
            try
            {
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBatchBytes
                });
                var root = XDocument.Load(reader).Root!;
                if (root.Name != "AddressBatch" || root.HasAttributes || HasText(root))
                    throw new ArgumentException("XML batch uses an unnamespaced AddressBatch root.");
                foreach (var item in root.Elements())
                {
                    if (item.Name != "Fixture" || item.HasElements || HasText(item) || item.Attributes().Count() != 2 ||
                        item.Attribute("id") is not { Value: var id } || item.Attribute("file") is not { Value: var file })
                        throw new ArgumentException("XML batch requires an id and file on each empty Fixture element.");
                    Add(id, () => BindFixture(directory, id, file));
                }
            }
            catch (XmlException)
            {
                throw new ArgumentException("Malformed batch XML, prohibited DTD, or document size limit exceeded.");
            }
        }
    }

    private static string[] ParseCsvLine(string line)
    {
        using var fieldParser = new TextFieldParser(new StringReader(line));
        fieldParser.SetDelimiters(",");
        fieldParser.TrimWhiteSpace = false;
        return fieldParser.ReadFields() ?? [];
    }

    private static bool HasText(XElement node) => node.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value));

    private static BatchInput BindFixture(string directory, string id, string file)
    {
        if (file.Length > 128 || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            file.IndexOfAny(['/', '\\', ':']) >= 0 || !file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Fixture paths must be simple .xml filenames within the manifest directory.");

        try
        {
            var fullPath = Path.Combine(directory, file);
            if ((File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Fixture points to a reparse point.");
            var content = ReadBounded(fullPath, MaxFixtureBytes);
            return new(file, date =>
            {
                using var stream = new MemoryStream(content, writable: false);
                return XmlPreflight.Validate(stream, id, date);
            });
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new(file, date => Assessment.Create(id, null, date, StructureStatus.Failed, PolicyStatus.Skipped, [],
                [new("Input", Readiness.Rejected, "SOURCE_UNAVAILABLE", "Message", "/",
                    "Fixture file could not be read inside the batch directory or exceeds the byte limit.", file)]));
        }
    }

    private static byte[] ReadBounded(string path, int maxBytes)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > maxBytes)
            throw new IOException($"Lab input is limited to {maxBytes} bytes.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() >= 0)
            throw new IOException("Input size changed during reading.");
        return bytes;
    }
}
