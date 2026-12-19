// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;

namespace AddressLab;

internal sealed record AddressInput(string Id, string? Town, string? Country, string[] Lines);
internal sealed record RouteAddress(string Route, string Profile, string Message, DateOnly AsOf,
    DateOnly? UnstructuredEndDate, string AddressProjection, Readiness Status, string Reason);
internal sealed record RouteComparison(AddressInput Original, RouteAddress Swift, RouteAddress Epc);

internal static class RouteAddresses
{
    internal static readonly DateOnly PolicySnapshot = new(2026, 12, 11);
    private static readonly JsonSerializerOptions InputJson = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static RouteComparison[] Read(string path, DateOnly date)
    {
        var samples = JsonSerializer.Deserialize<AddressInput[]>(File.ReadAllBytes(path), InputJson);
        if (samples is not { Length: > 0 } || samples.Any(row => row is null) ||
            samples.Select(row => row.Id).Distinct(StringComparer.Ordinal).Count() != samples.Length)
            throw new InvalidDataException("Expected distinct synthetic addresses.");
        return samples.Select(input => Compare(input, date)).ToArray();
    }

    // The EPC profile has no replacement cutoff as of the observation date.
    internal static RouteComparison Compare(AddressInput input, DateOnly date)
    {
        if (string.IsNullOrWhiteSpace(input.Id) || input.Lines is null ||
            input.Lines.Length > 3 || input.Lines.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Expected an ID and up to three contiguous address lines.");
        if (date < AddressPolicy.FirstSupportedDate || date > PolicySnapshot)
            throw new InvalidDataException("The profile snapshot does not cover the requested date.");

        var rows = new[] { input.Id, AddressPolicy.Pacs008, "Dbtr", "", input.Town ?? "", input.Country ?? "" }
            .Concat(input.Lines).Concat(Enumerable.Repeat("", 3 - input.Lines.Length)).ToArray();
        var swift = CsvAddress.Bind(rows, 1).Evaluate(date);
        var unstructured = input.Town is null && input.Lines.Length > 0;
        bool ambiguous = swift.Findings.Any(finding => finding.Code == "AMBIGUOUS_TOWN") ||
            !unstructured && (string.IsNullOrWhiteSpace(input.Town) || string.IsNullOrWhiteSpace(input.Country));

        var swiftState = ambiguous ? Readiness.NeedsReview : swift.Status;
        var swiftReason = ambiguous ? "AMBIGUOUS_ADDRESS" : swift.Findings.FirstOrDefault()?.Code
            ?? "ADDRESS_FIELDS_READY";
        var epcState = Readiness.Ready;
        string epcReason;
        if (ambiguous)
        {
            epcState = Readiness.NeedsReview;
            epcReason = "AMBIGUOUS_ADDRESS";
        }
        else if (swift.Structure == StructureStatus.Failed)
        {
            epcState = Readiness.Rejected;
            epcReason = "INVALID_SOURCE_FIELDS";
        }
        else if (unstructured)
        {
            var eligible = input.Lines.Length <= 2 &&
                input.Lines.All(line => line.EnumerateRunes().Count() <= 70);
            epcState = eligible ? Readiness.Ready : Readiness.Rejected;
            epcReason = eligible ? "LEGACY_FORMAT_RETAINED" : "LEGACY_FORMAT_REJECTED";
        }
        else if (input.Lines.Length > 2)
        {
            epcState = Readiness.Rejected;
            epcReason = "HYBRID_LINE_COUNT";
        }
        else
        {
            epcReason = "ADDRESS_FIELDS_READY";
        }
        return new(input,
            new("Swift CBPR+", "cbpr-plus-sr2026", AddressPolicy.Pacs008, date,
                AddressPolicy.Cutoff, Project(input, false), swiftState, swiftReason),
            new("EPC SCT Inst", "sct-inst-2025-v1.1-postponement", AddressPolicy.Pacs008, date,
                null, Project(input, true), epcState, epcReason));
    }

    private static string Project(AddressInput input, bool instant)
    {
        XNamespace ns = "urn:iso:std:iso:20022:tech:xsd:pacs.008.001.08";
        var postal = new XElement(ns + "PstlAdr",
            input.Town is null ? null : new XElement(ns + "TwnNm", input.Town),
            input.Country is null ? null : new XElement(ns + "Ctry", input.Country),
            input.Lines.Select(line => new XElement(ns + "AdrLine", line)));
        var payment = new XElement(ns + "CdtTrfTxInf",
            instant ? new XElement(ns + "PmtTpInf",
                new XElement(ns + "SvcLvl", new XElement(ns + "Cd", "SEPA")),
                new XElement(ns + "LclInstrm", new XElement(ns + "Cd", "INST"))) : null,
            new XElement(ns + "Dbtr", postal));
        return payment.ToString(SaveOptions.DisableFormatting);
    }
}
