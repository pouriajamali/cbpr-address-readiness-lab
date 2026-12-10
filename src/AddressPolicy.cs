using System.Text.RegularExpressions;

namespace AddressLab;

public static partial class AddressPolicy
{
    public const string Pacs008 = "pacs.008.001.08";
    public static readonly DateOnly Cutoff = new(2026, 11, 14);
    public static readonly DateOnly FirstSupportedDate = new(2025, 11, 23);

    private static readonly HashSet<string> Exceptions = new(StringComparer.Ordinal)
    {
        "admi.024", "camt.025", "camt.052", "camt.053", "camt.054", "camt.060"
    };
    private static readonly HashSet<string> ReviewTowns = new(StringComparer.OrdinalIgnoreCase)
    {
        "UNKNOWN", "UNSPECIFIED", "N/A", "TBD"
    };
    private static readonly HashSet<string> StructuredOnlyDuringGrace = new(StringComparer.Ordinal)
    {
        "UltmtDbtr", "InitgPty", "UltmtCdtr"
    };

    internal static readonly HashSet<string> ExposedAgentRoles = new(StringComparer.Ordinal)
    {
        "InstgAgt", "InstdAgt", "PrvsInstgAgt1", "PrvsInstgAgt2", "PrvsInstgAgt3",
        "IntrmyAgt1", "IntrmyAgt2", "IntrmyAgt3", "DbtrAgt", "CdtrAgt"
    };

    public static PolicyScope Classify(string messageId)
    {
        if (messageId == Pacs008)
            return PolicyScope.Pacs008;
        return MessageIdentifier().IsMatch(messageId) && Exceptions.Contains(messageId[..8])
            ? PolicyScope.DocumentedException : PolicyScope.Unsupported;
    }

    internal static Address Describe(RoleAddress item)
    {
        var format = item.Fields.Count switch
        {
            0 when item.BicOnly => "BIC only",
            0 when !item.Present => "Absent",
            _ when item.Lines.Count == 0 => "Structured",
            _ when item.Lines.Count == item.Fields.Count => "Unstructured",
            _ => "Hybrid"
        };
        return new(item.Role, item.Path, format, item.Fields);
    }

    internal static IEnumerable<Finding> Evaluate(RoleAddress item, DateOnly date)
    {
        var format = Describe(item).Format;
        if (!item.Present)
        {
            if (item.BicOnly || !item.Agent)
                yield break;
            yield return Issue(Readiness.NeedsReview, "AGENT_IDENTITY_REVIEW", item.Path,
                "The lab recognizes the BIC-only address alternative. Check other agent identification arrangements against the applicable usage guideline.");
            yield break;
        }

        if (format == "Unstructured")
        {
            if (date >= Cutoff || StructuredOnlyDuringGrace.Contains(item.Role))
            {
                yield return Issue(Readiness.Rejected, "UNSTRUCTURED_ADDRESS", item.Lines[0].Path,
                    "Free-text-only addresses are disallowed for this policy date or role.", item.Lines[0].Original);
                yield break;
            }

            foreach (var finding in CheckLines(3, 35, "LEGACY_LINE_COUNT", "LEGACY_LINE_LENGTH"))
                yield return finding;
            yield break;
        }

        if (string.IsNullOrWhiteSpace(item.Town?.Original))
            yield return Issue(Readiness.Rejected, "TOWN_REQUIRED", item.Path + "/" + item.TownColumn,
                "Enter an explicit town name in TwnNm.", item.Town?.Original);
        else if (ReviewTowns.Contains(item.Town.Original.Trim()) ||
                 !item.Town.Original.EnumerateRunes().Any(System.Text.Rune.IsLetter))
            yield return Issue(Readiness.NeedsReview, "AMBIGUOUS_TOWN", item.Town.Path,
                "The town resembles a placeholder. Check the source record and preserve its value for audit.", item.Town.Original);

        if (item.Country is null)
            yield return Issue(Readiness.Rejected, "COUNTRY_REQUIRED", item.Path + "/" + item.CountryColumn,
                "Enter the country code in Ctry.");

        foreach (var finding in CheckLines(2, 70, "HYBRID_LINE_COUNT", "HYBRID_LINE_LENGTH"))
            yield return finding;

        Finding Issue(Readiness status, string code, string path, string reason, string? original = null) =>
            new("Policy", status, code, item.Role, path, reason, original);

        IEnumerable<Finding> CheckLines(int maxLines, int maxLength, string countCode, string lengthCode)
        {
            if (item.Lines.Count > maxLines)
            {
                var extra = item.Lines[maxLines];
                yield return Issue(Readiness.Rejected, countCode, extra.Path,
                    $"This address format allows up to {maxLines} address lines.", extra.Original);
            }

            foreach (var line in item.Lines)
            {
                if (line.Original.EnumerateRunes().Count() > maxLength)
                    yield return Issue(Readiness.Rejected, lengthCode, line.Path,
                        $"This address format allows up to {maxLength} characters per line.", line.Original);
            }
        }
    }

    [GeneratedRegex(@"\A(?:pacs|camt|admi)\.[0-9]{3}\.[0-9]{3}\.[0-9]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex MessageIdentifier();
}

internal sealed record RoleAddress(string Role, string Path, bool Agent, bool Present, bool BicOnly,
    IReadOnlyList<Field> Fields, Field? Town, Field? Country, IReadOnlyList<Field> Lines,
    string TownColumn = "TwnNm", string CountryColumn = "Ctry");
