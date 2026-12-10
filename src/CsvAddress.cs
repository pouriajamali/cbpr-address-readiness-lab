namespace AddressLab;

internal static class CsvAddress
{
    private static readonly HashSet<string> Parties = new(StringComparer.Ordinal)
    {
        "Dbtr", "Cdtr", "UltmtDbtr", "UltmtCdtr", "InitgPty"
    };

    public static BatchInput Bind(string[] cells, int record)
    {
        var id = cells[0];
        var messageId = cells[1];
        var role = cells[2];
        var bic = cells[3];
        var town = cells[4];
        var country = cells[5];
        var path = $"/CSV/Record[{record}]";
        var source = $"CSV record {record}";
        var agent = AddressPolicy.ExposedAgentRoles.Contains(role);
        Field? Field(string name, string raw) => raw.Length == 0 ? null : new($"{path}/{name}", raw);
        var townField = Field("town", town);
        var countryField = Field("country", country);
        var lines = new[] { Field("line1", cells[6]), Field("line2", cells[7]), Field("line3", cells[8]) };
        var address = new RoleAddress(role, path, agent,
            townField is not null || countryField is not null || lines.Any(line => line is not null),
            agent && bic.Length > 0, new[] { townField, countryField }.Concat(lines).OfType<Field>().ToArray(),
            townField, countryField, lines.OfType<Field>().ToArray(), "town", "country");

        var invalid = new List<Finding>();
        void Check(bool valid, string column, string value, string reason)
        {
            if (!valid)
                invalid.Add(new("Structure", Readiness.Rejected, "INVALID_CSV_PROJECTION", role,
                    $"{path}/{column}", reason, value));
        }

        Check(agent || Parties.Contains(role), "role", role, "Expected a supported pacs.008 party or agent role.");
        Check(bic.Length == 0 || (agent && XmlPreflight.Bic().IsMatch(bic)), "bic", bic, "Expected a BIC shape on an agent.");
        Check(countryField is null || XmlPreflight.CountryCode().IsMatch(country), "country", country, "Expected a two-letter uppercase country code.");
        Check(town.EnumerateRunes().Count() <= 35, "town", town, "Town exceeds 35 characters.");
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i] is not { } line)
                continue;
            Check(line.Original.EnumerateRunes().Count() <= 70 && !string.IsNullOrWhiteSpace(line.Original),
                $"line{i + 1}", line.Original, "Expected a non-blank address line of up to 70 characters.");
            Check(i == 0 || lines[i - 1] is not null, $"line{i + 1}", line.Original, "Address line slots must be contiguous.");
        }

        var addresses = new[] { AddressPolicy.Describe(address) };
        return new(source, Evaluate);

        Assessment Evaluate(DateOnly date)
        {
            var scope = AddressPolicy.Classify(messageId);
            if (scope != PolicyScope.Pacs008)
            {
                return Assessment.Create(id, messageId, date, StructureStatus.IdentityOnly,
                    scope == PolicyScope.DocumentedException ? PolicyStatus.Exempt : PolicyStatus.Skipped, [],
                    [new("Scope", Readiness.NeedsReview,
                        scope == PolicyScope.DocumentedException ? "DOCUMENTED_MESSAGE_EXCEPTION" : "UNSUPPORTED_MESSAGE",
                        "Message", path + "/messageId", "This message identity is outside the supported address projection.", messageId)]);
            }
            if (invalid.Count > 0)
                return Assessment.Create(id, messageId, date, StructureStatus.Failed, PolicyStatus.Skipped, addresses, invalid);
            if (date < AddressPolicy.FirstSupportedDate)
                return Assessment.Create(id, messageId, date, StructureStatus.AddressProjectionPassed, PolicyStatus.DateOutOfScope, addresses,
                    [new("Scope", Readiness.NeedsReview, "POLICY_DATE_OUT_OF_SCOPE", "Message", path,
                        "The lab models whole UTC dates from the day after the November 2025 release.")]);

            Finding[] findings = !agent && !address.Present
                ? [new("Policy", Readiness.NeedsReview, "ADDRESS_FIELDS_MISSING", role, path,
                    "The CSV address row has no address fields. Check whether the source should provide an address.")]
                : AddressPolicy.Evaluate(address, date).ToArray();
            return Assessment.Create(id, messageId, date, StructureStatus.AddressProjectionPassed, PolicyStatus.Evaluated, addresses, findings);
        }
    }
}
