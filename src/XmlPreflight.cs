using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AddressLab;

public static partial class XmlPreflight
{
    private const string Prefix = "urn:iso:std:iso:20022:tech:xsd:";
    private const string Receipt = "camt.025.001.08";
    private const long MaxCharacters = 1_000_000;

    public static Assessment Validate(Stream input, string id, DateOnly date)
    {
        XElement? root;
        try
        {
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxCharacters
            });
            root = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root;
        }
        catch (XmlException error)
        {
            return Reject(null, new("Structure", Readiness.Rejected, "MALFORMED_XML", "Message", "/",
                $"XML parsing failed or exceeded the lab limits (line {error.LineNumber}, column {error.LinePosition})."));
        }

        var ns = root!.Name.NamespaceName;
        var messageId = ns.StartsWith(Prefix, StringComparison.Ordinal) ? ns[Prefix.Length..] : null;
        if (root.Name.LocalName != "Document" || messageId is null)
            return Reject(null, Invalid(root, "The fixture requires a namespaced ISO 20022 Document root."));

        if (messageId != AddressPolicy.Pacs008 && messageId != Receipt)
        {
            var exception = AddressPolicy.Classify(messageId) == PolicyScope.DocumentedException;
            return Assessment.Create(id, messageId, date, StructureStatus.IdentityOnly,
                exception ? PolicyStatus.Exempt : PolicyStatus.Skipped, [],
                [new("Scope", Readiness.NeedsReview,
                    exception ? "DOCUMENTED_MESSAGE_EXCEPTION" : "UNSUPPORTED_MESSAGE",
                    "Message", Path(root), "Only the message namespace was identified. Its payload requires a separate validator.")]);
        }

        var fixture = new FixtureStructure(root.Name.Namespace);
        if (messageId == Receipt)
        {
            fixture.Check(root, "Message", [new Slot("Rct", 1)]);
            if (fixture.Findings.Count != 0)
                return Assessment.Create(id, messageId, date, StructureStatus.Failed, PolicyStatus.Skipped, [], fixture.Findings);

            return Assessment.Create(id, messageId, date, StructureStatus.IdentityOnly, PolicyStatus.Exempt, [],
                [new("Scope", Readiness.NeedsReview, "DOCUMENTED_MESSAGE_EXCEPTION", "Message",
                    "/Document/Rct", "Swift exempts camt.025 from this address change. The lab checked the receipt envelope only.")]);
        }

        fixture.CheckPayment(root);
        var addresses = fixture.Addresses.Select(AddressPolicy.Describe).ToArray();
        if (fixture.Findings.Count != 0)
            return Assessment.Create(id, messageId, date, StructureStatus.Failed, PolicyStatus.Skipped, addresses, fixture.Findings);
        if (date < AddressPolicy.FirstSupportedDate)
            return Assessment.Create(id, messageId, date, StructureStatus.Passed, PolicyStatus.DateOutOfScope, addresses,
                [new("Scope", Readiness.NeedsReview, "POLICY_DATE_OUT_OF_SCOPE", "Message", "/Document",
                    "The lab models whole UTC dates from the day after the November 2025 release.")]);

        var findings = fixture.Addresses.SelectMany(item => AddressPolicy.Evaluate(item, date)).ToArray();
        return Assessment.Create(id, messageId, date, StructureStatus.Passed, PolicyStatus.Evaluated, addresses, findings);

        Assessment Reject(string? type, Finding finding) =>
            Assessment.Create(id, type, date, StructureStatus.Failed, PolicyStatus.Skipped, [], [finding]);
    }

    private static Finding Invalid(XElement element, string reason, string role = "Message") =>
        new("Structure", Readiness.Rejected, "INVALID_FIXTURE_STRUCTURE", role, Path(element), reason,
            element.HasElements ? null : element.Value);

    private static string Path(XElement element) =>
        "/" + string.Join('/', element.AncestorsAndSelf().Reverse().Select(node =>
        {
            var name = node.Name.LocalName;
            return name is "AdrLine" or "CdtTrfTxInf"
                ? $"{name}[{node.ElementsBeforeSelf(node.Name).Count() + 1}]"
                : name;
        }));

    private sealed record Slot(string Name, int Minimum = 0, int Maximum = 1);

    private sealed class FixtureStructure(XNamespace ns)
    {
        public List<Finding> Findings { get; } = [];
        public List<RoleAddress> Addresses { get; } = [];

        private static readonly Slot[] AddressFields =
        [
            new("Dept"), new("SubDept"), new("StrtNm"), new("BldgNb"), new("BldgNm"), new("Flr"),
            new("PstBx"), new("Room"), new("PstCd"), new("TwnNm"), new("TwnLctnNm"), new("DstrctNm"),
            new("CtrySubDvsn"), new("Ctry"), new("AdrLine", 0, 7)
        ];

        public void CheckPayment(XElement root)
        {
            Check(root, "Message", [new Slot("FIToFICstmrCdtTrf", 1)]);
            var payment = root.Element(ns + "FIToFICstmrCdtTrf");
            if (payment is null)
                return;
            Check(payment, "Message", [new Slot("GrpHdr", 1), new Slot("CdtTrfTxInf", 1, 100)]);
            var group = payment.Element(ns + "GrpHdr");
            var transactions = payment.Elements(ns + "CdtTrfTxInf").Take(100).ToArray();
            if (group is not null)
            {
                Check(group, "Message", [new("MsgId", 1), new("CreDtTm", 1), new("NbOfTxs", 1), new("SttlmInf", 1),
                    new("InstgAgt"), new("InstdAgt")]);
                Text(group, "MsgId", 35, "Message");
                Text(group, "CreDtTm", 40, "Message", value =>
                    value.Contains('T') && DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out _));
                Text(group, "NbOfTxs", 3, "Message", value =>
                    Digits().IsMatch(value) && int.TryParse(value, out var count) && count == transactions.Length);
                if (group.Element(ns + "SttlmInf") is { } settlement)
                {
                    Check(settlement, "Message", [new Slot("SttlmMtd", 1)]);
                    Text(settlement, "SttlmMtd", 4, "Message", value => value is "INDA" or "INGA" or "CLRG" or "COVE");
                }
                ReadRoles(group);
            }

            foreach (var transaction in transactions)
            {
                Check(transaction, "Message",
                [
                    new("PmtId", 1), new("IntrBkSttlmAmt", 1), new("IntrBkSttlmDt"), new("ChrgBr", 1),
                    new("PrvsInstgAgt1"), new("PrvsInstgAgt2"), new("PrvsInstgAgt3"),
                    new("InstgAgt"), new("InstdAgt"), new("IntrmyAgt1"), new("IntrmyAgt2"), new("IntrmyAgt3"),
                    new("UltmtDbtr"), new("InitgPty"), new("Dbtr", 1), new("DbtrAgt", 1),
                    new("CdtrAgt", 1), new("Cdtr", 1), new("UltmtCdtr")
                ]);
                if (transaction.Element(ns + "PmtId") is { } paymentId)
                {
                    Check(paymentId, "Message", [new("InstrId"), new("EndToEndId", 1), new("TxId"), new("UETR")]);
                    foreach (var key in new[] { "InstrId", "EndToEndId", "TxId" })
                        Text(paymentId, key, 35, "Message");
                    Text(paymentId, "UETR", 36, "Message", value => Guid.TryParseExact(value, "D", out _));
                }

                if (transaction.Element(ns + "IntrBkSttlmAmt") is { } amount)
                {
                    CheckText(amount, 19, "Message", value => Amount().IsMatch(value), allowCurrency: true);
                    if (amount.Attribute("Ccy") is not { Value: var currency } || !CurrencyCode().IsMatch(currency))
                        Findings.Add(Invalid(amount, "Expected an uppercase three-letter Ccy attribute."));
                }
                Text(transaction, "IntrBkSttlmDt", 10, "Message", value =>
                    DateOnly.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out _));
                Text(transaction, "ChrgBr", 4, "Message", value => value is "CRED" or "DEBT" or "SHAR" or "SLEV");
                ReadRoles(transaction);
            }
        }

        private void ReadRoles(XElement parent)
        {
            foreach (var role in parent.Elements().Where(element => element.Name.Namespace == ns))
            {
                var name = role.Name.LocalName;
                if (AddressPolicy.ExposedAgentRoles.Contains(name))
                {
                    Check(role, name, [new Slot("FinInstnId", 1)]);
                    if (role.Element(ns + "FinInstnId") is not { } identity)
                        continue;
                    Check(identity, name, [new("BICFI"), new("Nm"), new("PstlAdr")]);
                    Text(identity, "BICFI", 11, name, value => Bic().IsMatch(value));
                    Text(identity, "Nm", 140, name);
                    var bicOnly = identity.Element(ns + "BICFI") is not null && identity.Elements().Count() == 1;
                    ReadAddress(identity, name, true, bicOnly);
                }
                else if (name is "UltmtDbtr" or "InitgPty" or "Dbtr" or "Cdtr" or "UltmtCdtr")
                {
                    Check(role, name, [new("Nm", 1), new("PstlAdr")]);
                    Text(role, "Nm", 140, name);
                    ReadAddress(role, name, false, false);
                }
            }
        }

        private void ReadAddress(XElement identity, string role, bool agent, bool bicOnly)
        {
            var address = identity.Element(ns + "PstlAdr");
            var path = Path(identity) + "/PstlAdr";
            if (address is null)
            {
                Addresses.Add(new(role, path, agent, false, bicOnly, [], null, null, []));
                return;
            }
            Check(address, role, AddressFields);
            var fields = new List<Field>();
            var lines = new List<Field>();
            Field? town = null;
            Field? country = null;

            foreach (var child in address.Elements().Where(element => element.Name.Namespace == ns))
            {
                var name = child.Name.LocalName;
                var limit = name switch
                {
                    "Ctry" => 2,
                    "BldgNb" or "PstCd" or "PstBx" => 16,
                    "StrtNm" or "Dept" or "SubDept" or "AdrLine" => 70,
                    _ => 35
                };
                CheckText(child, limit, role, name == "Ctry" ? value => CountryCode().IsMatch(value) : null,
                    allowBlank: name == "TwnNm");

                var field = new Field(Path(child), child.Value);
                fields.Add(field);
                switch (name)
                {
                    case "TwnNm": town = field; break;
                    case "Ctry": country = field; break;
                    case "AdrLine": lines.Add(field); break;
                }
            }
            Addresses.Add(new(role, path, agent, true, false, fields, town, country, lines));
        }

        public void Check(XElement parent, string role, Slot[] slots)
        {
            CheckContainer(parent, role);
            var counts = new int[slots.Length];
            var previous = -1;
            foreach (var child in parent.Elements())
            {
                var index = Array.FindIndex(slots, slot => child.Name == ns + slot.Name);
                if (index < 0)
                {
                    Findings.Add(Invalid(child, "Element or namespace is outside this fixture profile.", role));
                    continue;
                }

                if (++counts[index] > slots[index].Maximum || index < previous)
                    Findings.Add(Invalid(child, "Element is repeated too often or appears out of sequence.", role));
                previous = Math.Max(previous, index);
            }

            for (var i = 0; i < slots.Length; i++)
            {
                if (counts[i] < slots[i].Minimum)
                    Findings.Add(new("Structure", Readiness.Rejected, "INVALID_FIXTURE_STRUCTURE", role,
                        $"{Path(parent)}/{slots[i].Name}", "Required fixture element is missing."));
            }
        }

        private void CheckContainer(XElement element, string role)
        {
            if (element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                Findings.Add(Invalid(element, "Expected element-only content and no ordinary attributes.", role));
        }

        private void Text(XElement parent, string field, int limit, string role, Func<string, bool>? predicate = null)
        {
            if (parent.Element(ns + field) is { } element)
                CheckText(element, limit, role, predicate);
        }

        private void CheckText(XElement element, int limit, string role, Func<string, bool>? predicate,
            bool allowCurrency = false, bool allowBlank = false)
        {
            var value = element.Value;
            if (element.HasElements ||
                element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration &&
                    (!allowCurrency || attribute.Name != "Ccy")) ||
                value.Length == 0 || (!allowBlank && string.IsNullOrWhiteSpace(value)) ||
                value.EnumerateRunes().Count() > limit || (predicate is not null && !predicate(value)))
                Findings.Add(Invalid(element, $"Expected a valid scalar {element.Name.LocalName} up to {limit} characters.", role));
        }
    }

    [GeneratedRegex(@"\A[A-Z]{2}\z")] internal static partial Regex CountryCode();
    [GeneratedRegex(@"\A[A-Z]{3}\z")] private static partial Regex CurrencyCode();
    [GeneratedRegex(@"\A[0-9]+\z")] private static partial Regex Digits();
    [GeneratedRegex(@"\A[0-9]{1,15}(?:\.[0-9]{1,3})?\z")] private static partial Regex Amount();
    [GeneratedRegex(@"\A[A-Z0-9]{4}[A-Z]{2}[A-Z0-9]{2}(?:[A-Z0-9]{3})?\z")] internal static partial Regex Bic();
}
