using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AddressLab;

public static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new ReadinessConverter(), new JsonStringEnumConverter() }
    };

    public static int Main(string[] args) => Run(args, Console.Out, Console.Error, TimeProvider.System);

    public static int Run(string[] args, TextWriter output, TextWriter error, TimeProvider clock)
    {
        try
        {
            if (args.Length == 0 || args is ["--help"])
            {
                output.WriteLine("AddressLab validate <fixture.xml> [--as-of YYYY-MM-DD]");
                output.WriteLine("AddressLab demo <fixture-directory> <new-demo.html> [--as-of YYYY-MM-DD]");
                output.WriteLine("AddressLab batch <batch.csv|batch.xml> [--export incomplete.json] [--as-of YYYY-MM-DD]");
                output.WriteLine("AddressLab route-addresses <addresses.json> --as-of YYYY-MM-DD");
                output.WriteLine("AddressLab route-matrix <fixture.xml> --before YYYY-MM-DD --after YYYY-MM-DD [--html new-matrix.html]");
                output.WriteLine("AddressLab compare <batch.csv|batch.xml> --before YYYY-MM-DD --after YYYY-MM-DD");
                output.WriteLine("Exit codes: 0 Ready or report generated, 1 Needs Review, 2 Rejected, 64 command or I/O error.");
                return 0;
            }

            if (args is ["--version"])
            {
                output.WriteLine(typeof(Program).Assembly.GetName().Version!.ToString(3));
                return 0;
            }

            var date = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var hasExplicitDate = args.Length >= 3 && args[^2] == "--as-of";
            if (hasExplicitDate)
            {
                date = ParseDate(args[^1]);
                args = args[..^2];
            }

            switch (args)
            {
                case ["validate", var path]:
                    var result = Read(path, date);
                    output.WriteLine(Serialize(result));
                    return (int)result.Status;
                case ["demo", var directory, var destination]:
                    var demo = Demo.Build(directory, date);
                    Demo.Write(destination, demo);
                    output.WriteLine(Serialize(demo));
                    return 0;
                case ["batch", var batchPath]:
                    output.WriteLine(Serialize(Batch.Run(batchPath, date)));
                    return 0;
                case ["batch", var batchPath, "--export", var exportPath]:
                    var report = Batch.Run(batchPath, date);
                    WriteNewFile(exportPath, Serialize(Batch.Incomplete(report)) + Environment.NewLine);
                    output.WriteLine(Serialize(report));
                    return 0;
                case ["route-addresses", var addresses] when hasExplicitDate:
                    output.WriteLine(Serialize(RouteAddresses.Read(addresses, date)));
                    return 0;
                case ["route-matrix", .. var matrixArgs] when !hasExplicitDate:
                    output.WriteLine(Serialize(RouteMatrix.Run(matrixArgs)));
                    return 0;
                case ["compare", var batchPath, "--before", var before, "--after", var after] when !hasExplicitDate:
                    output.WriteLine(Serialize(Batch.Compare(batchPath, ParseDate(before), ParseDate(after))));
                    return 0;
                default:
                    throw new ArgumentException("Unknown command or arguments. Run with --help.");
            }
        }
        catch (Exception failure) when (failure is ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            error.WriteLine(failure.Message);
            return 64;
        }
    }

    internal static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    internal static void WriteNewFile(string destination, string content)
    {
        var path = Path.GetFullPath(destination);
        var temporaryPath = Path.Combine(Path.GetDirectoryName(path)!, $".addresslab-{Guid.NewGuid():N}.tmp");
        using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write))
        {
            try
            {
                using var writer = new StreamWriter(stream, leaveOpen: true);
                writer.Write(content);
            }
            catch
            {
                stream.Dispose();
                File.Delete(temporaryPath);
                throw;
            }
        }

        try
        {
            File.Move(temporaryPath, path);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    internal static DateOnly ParseDate(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : throw new ArgumentException("Expected a UTC calendar date in YYYY-MM-DD format.");

    internal static Assessment Read(string path, DateOnly date)
    {
        using var stream = File.OpenRead(path);
        return XmlPreflight.Validate(stream, Path.GetFileName(path), date);
    }

    private sealed class ReadinessConverter : JsonConverter<Readiness>
    {
        public override Readiness Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.GetString() switch
            {
                "Ready" => Readiness.Ready,
                "Needs Review" => Readiness.NeedsReview,
                "Rejected" => Readiness.Rejected,
                _ => throw new JsonException("Unknown readiness status.")
            };

        public override void Write(Utf8JsonWriter writer, Readiness value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value == Readiness.NeedsReview ? "Needs Review" : value.ToString());
    }
}
