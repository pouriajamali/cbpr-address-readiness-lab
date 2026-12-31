// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
using System.Globalization;
using System.Net;
using System.Security.Cryptography;

namespace AddressLab;

internal sealed record MatrixDecision(string? RuleVersion, DateOnly? UnstructuredEndDate, PolicyStatus Policy,
    Readiness Status, string Reason, string ReasonField);
internal sealed record MatrixRow(string Route, MatrixDecision Before, MatrixDecision After);
internal sealed record MatrixReport(string Source, string SourceSha256, string? Message,
    StructureStatus Structure, Address? OriginalAddress, DateOnly Before, DateOnly After, MatrixRow[] Routes);

internal static class RouteMatrix
{
    private const int MaxXmlBytes = 4_000_004;

    public static MatrixReport Run(string[] args)
    {
        if (args is not [_, "--before", _, "--after", _] and not [_, "--before", _, "--after", _, "--html", _])
            throw new ArgumentException("Expected route-matrix <fixture.xml> --before YYYY-MM-DD --after YYYY-MM-DD [--html new-matrix.html].");
        var before = Program.ParseDate(args[2]);
        var after = Program.ParseDate(args[4]);
        if (before >= after)
            throw new ArgumentException("The before date must precede the after date.");

        var source = Path.GetFileName(args[0]);
        using var xml = File.OpenRead(args[0]);
        if (xml.Length > MaxXmlBytes)
            throw new InvalidDataException("The source XML exceeds the lab's byte limit.");
        var bytes = new byte[xml.Length];
        xml.ReadExactly(bytes);
        if (xml.ReadByte() != -1)
            throw new InvalidDataException("The source XML changed while it was being read.");
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var snapshot = new MemoryStream(bytes, writable: false);
        var first = XmlPreflight.Validate(snapshot, source, before);
        snapshot.Position = 0;
        var second = XmlPreflight.Validate(snapshot, source, after);
        var (swiftBefore, epcBefore) = Decide(first);
        var (swiftAfter, epcAfter) = Decide(second);
        var original = first.Structure == StructureStatus.Passed ? first.Addresses.Single(address => address.Role == "Dbtr") : null;
        var report = new MatrixReport(source, hash, first.MessageId, first.Structure, original, before, after,
            [new("Swift CBPR+", swiftBefore, swiftAfter), new("EPC SCT Inst", epcBefore, epcAfter)]);
        if (args.Length == 7)
            Program.WriteNewFile(args[6], Render(report));
        return report;
    }

    private static (MatrixDecision Swift, MatrixDecision Epc) Decide(Assessment assessment)
    {
        if (assessment.Structure != StructureStatus.Passed)
        {
            var finding = assessment.Findings.First();
            var skipped = new MatrixDecision(null, null, PolicyStatus.Skipped, Readiness.NeedsReview,
                finding.Code, finding.Path);
            return (skipped, skipped);
        }
        var date = assessment.AsOf;
        if (date < AddressPolicy.FirstSupportedDate || date > RouteAddresses.PolicySnapshot)
        {
            var unknown = new MatrixDecision(null, null, PolicyStatus.DateOutOfScope, Readiness.NeedsReview,
                "POLICY_DATE_OUT_OF_SCOPE", "asOf");
            return (unknown, unknown);
        }

        var swiftVersion = date < AddressPolicy.Cutoff ? "cbpr-plus-sr2025-grace" : RouteAddresses.SwiftProfile;
        MatrixDecision Swift(Readiness status, string reason, string field) =>
            new(swiftVersion, AddressPolicy.Cutoff, PolicyStatus.Evaluated, status, reason, field);
        MatrixDecision Epc(Readiness status, string reason, string field) =>
            new(RouteAddresses.EpcProfile, null, PolicyStatus.Evaluated, status, reason, field);

        var debtor = assessment.Addresses.Single(address => address.Role == "Dbtr");
        var findings = assessment.Findings.Where(finding => finding.Role == debtor.Role).ToArray();
        var review = findings.FirstOrDefault(finding => finding.Code == "AMBIGUOUS_TOWN")
            ?? findings.FirstOrDefault(finding => finding.Code is "TOWN_REQUIRED" or "COUNTRY_REQUIRED");
        if (debtor.Format == "Absent" || review is not null)
        {
            var (code, path) = review is null ? ("ADDRESS_FIELDS_MISSING", debtor.Path) : (review.Code, review.Path);
            return (Swift(Readiness.NeedsReview, code, path), Epc(Readiness.NeedsReview, code, path));
        }

        var lines = debtor.Fields.Where(field => field.Path.StartsWith(debtor.Path + "/AdrLine[", StringComparison.Ordinal)).ToArray();
        var evidence = lines.FirstOrDefault()?.Path ?? debtor.Path;
        var swiftFinding = findings.MaxBy(finding => finding.Status);
        var swift = swiftFinding is null
            ? Swift(Readiness.Ready, debtor.Format == "Unstructured" ? "LEGACY_FORMAT_RETAINED" : "ADDRESS_FIELDS_READY", evidence)
            : Swift(swiftFinding.Status, swiftFinding.Code, swiftFinding.Path);
        var (epcStatus, epcReason) = RouteAddresses.EvaluateEpc(debtor.Format == "Unstructured",
            lines.Select(line => line.Original).ToArray());
        var epcField = epcStatus == Readiness.Rejected && lines.Length > 2 ? lines[2].Path : evidence;
        return (swift, Epc(epcStatus, epcReason, epcField));
    }

    private static string Render(MatrixReport report)
    {
        static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        static string Cell(MatrixDecision item) =>
            $"<td><strong>{(item.Status == Readiness.NeedsReview ? "Needs Review" : item.Status)}</strong>" +
            $"<br>Rule: <code>{WebUtility.HtmlEncode(item.RuleVersion ?? "Unknown")}</code>" +
            $"<br>Reason: <code>{WebUtility.HtmlEncode(item.Reason)}</code>" +
            $"<br>Field: <code>{WebUtility.HtmlEncode(item.ReasonField)}</code></td>";

        var rows = string.Join("\n", report.Routes.Select(row =>
            $"<tr><th scope=\"row\">{WebUtility.HtmlEncode(row.Route)}</th>{Cell(row.Before)}{Cell(row.After)}</tr>"));
        return $$"""
            <!doctype html>
            <html lang="en">
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Debtor address readiness by route and date</title>
            <style>
              body { font: 1rem/1.5 system-ui, sans-serif; max-width: 70rem; margin: 2rem auto; padding: 0 1rem; }
              table { border-collapse: collapse; width: 100%; text-align: left; }
              th, td { border: 1px solid #8a97a7; padding: .75rem; vertical-align: top; }
              thead { background: #edf2f7; }
              code { overflow-wrap: anywhere; }
            </style>
            <h1>Debtor address readiness by route and date</h1>
            <p>Source: <code>{{WebUtility.HtmlEncode(report.Source)}}</code>. XML structure: {{report.Structure}}.
               Debtor address format: {{WebUtility.HtmlEncode(report.OriginalAddress?.Format ?? "Unknown")}}.</p>
            <p>Source SHA-256: <code>{{report.SourceSha256}}</code></p>
            <table>
              <caption>Two payment routes applied to the same source XML on two UTC dates</caption>
              <thead><tr><th scope="col">Route</th><th scope="col">{{Date(report.Before)}}</th><th scope="col">{{Date(report.After)}}</th></tr></thead>
              <tbody>{{rows}}</tbody>
            </table>
            <p>Offline synthetic fixture and debtor-address checks only.</p>
            </html>
            """;
    }
}
