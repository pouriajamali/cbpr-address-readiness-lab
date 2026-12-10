namespace AddressLab;

public enum Readiness { Ready, NeedsReview, Rejected }
public enum PolicyScope { Pacs008, DocumentedException, Unsupported }
public enum StructureStatus { Passed, Failed, IdentityOnly, AddressProjectionPassed }
public enum PolicyStatus { Evaluated, Skipped, Exempt, DateOutOfScope }

public sealed record Field(string Path, string Original);
public sealed record Finding(
    string Stage, Readiness Status, string Code, string Role, string Path, string Reason,
    string? Original = null);
public sealed record Address(
    string Role, string Path, string Format, IReadOnlyList<Field> Fields);
public sealed record Assessment(
    string Id, string? MessageId, DateOnly AsOf, Readiness Status,
    StructureStatus Structure, PolicyStatus Policy,
    IReadOnlyList<Address> Addresses, IReadOnlyList<Finding> Findings)
{
    internal static Assessment Create(string id, string? messageId, DateOnly date,
        StructureStatus structure, PolicyStatus policy, IReadOnlyList<Address> addresses,
        IReadOnlyList<Finding> findings) =>
        new(id, messageId, date, findings.Select(finding => finding.Status).DefaultIfEmpty().Max(),
            structure, policy, addresses, findings);
}

public sealed record ComparisonBaseline(string Id, Readiness NaiveStatus);
public sealed record DemoData(DateOnly AsOf, IReadOnlyList<Assessment> Results,
    IReadOnlyList<ComparisonBaseline> Baseline, DemoComparison Comparison);
public sealed record DemoComparison(IReadOnlyList<Assessment> Before, IReadOnlyList<Assessment> After);
