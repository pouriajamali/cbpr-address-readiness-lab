# CBPR+ Address Readiness

An offline C# preflight for selected postal address rules on synthetic ISO 20022 `pacs.008.001.08` fixtures. It checks the local XML fixture structure first, then evaluates the postal address policy on a specified UTC date. JSON findings include the message, role, field path, reason, and original value. The lab never modifies its input.

Author and maintainer: **Pouria Jamali**.

## Quickstart

Extract the source ZIP and run these commands at its root with the .NET 10 SDK. The verified SDK is 10.0.303. Build and tests use only the installed SDK. The tests are a console executable.

```console
dotnet build src/AddressLab.csproj -c Release
dotnet run --project tests/AddressLab.Tests.csproj -c Release -- fixtures
dotnet run --project src/AddressLab.csproj -c Release -- validate fixtures/hybrid.xml --as-of 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- validate fixtures/legacy.xml --as-of 2026-11-13
dotnet run --project src/AddressLab.csproj -c Release -- validate fixtures/legacy.xml --as-of 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- validate fixtures/ambiguous.xml --as-of 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- demo fixtures address-demo.html --as-of 2026-11-14
```

Open `address-demo.html` directly in a browser. The demo embeds the JSON emitted by that CLI command. Use the finding link to inspect the original field and enable the structure-only baseline to see why passing the XML gate is insufficient. Give generated files new paths.

| Exit | Single-input result |
| --- | --- |
| 0 | Ready for the evaluated checks, or a report was generated |
| 1 | Needs Review |
| 2 | Rejected by the fixture structure gate or a selected postal address rule |
| 64 | Command or I/O error, with details on stderr |

The default policy date comes from the current UTC day. Supply `--as-of` for repeatable evidence. Paths use namespace-local element names and one-based indexes for transactions and address lines. Each message identifies the namespace version separately. Original values preserve parsed XML text, including surrounding spaces, subject to XML newline and entity normalization. The fixture files retain their original bytes.

## Batch review

Run the same synthetic pack as a CSV or XML manifest, or pass address rows directly in CSV.

```console
dotnet run --project src/AddressLab.csproj -c Release -- batch fixtures/batch.csv --as-of 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- batch fixtures/batch.xml --as-of 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- batch fixtures/addresses.csv --as-of 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- compare fixtures/batch.csv --before 2026-11-13 --after 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- batch fixtures/batch.csv --export incomplete.json --as-of 2026-11-14
```

- A CSV manifest has header `id,file`. An XML manifest uses an `<AddressBatch>` root and `<Fixture>` children with `id` and `file` attributes. Each filename identifies one bare XML document in the manifest directory. The two manifests use the same inputs.
- Direct CSV uses header `id,messageId,role,bic,town,country,line1,line2,line3` and contains one address or BIC-only identification per row. Blank cells are absent. An empty party address row needs review. The result identifies this structure as `AddressProjectionPassed`. Use matching role names such as `Dbtr`, `Cdtr`, or `DbtrAgt`. CSV supports quoted values and retains their spacing within one physical line per record. Multiline fields are rejected. Paths use one-based data-record positions. The projection does not attest to a payment message structure.
- The report contains a result per record, counts by status, and finding counts by role, code and severity. Comparing dates reads each source once and lists changes in overall status; full reasons are available on each side. Batch success returns exit 0 when the report is emitted, including when individual records fail.
- The optional JSON export is the address remediation queue. It includes original address fields, role and reason for non-Ready postal policy findings. Structure errors, missing files and scope exceptions stay in the batch report. Export requires a new output filename. Missing town or country stays missing.
- Use at most 100 unique IDs per batch. A malformed manifest or duplicate ID produces exit 64. An unavailable XML file is reported per record.

The [batch oracle](fixtures/batch.expected.json) expects one status change in the six-document pack. Free text drops from Ready to Rejected and the after-date export includes the legacy and ambiguous debtor records. The offline demo lets you switch the three reference messages between 13 and 14 November.

## Reference scenario

Run the same [free-text debtor](fixtures/legacy.xml) on 13 and 14 November 2026. The local XML structure passes on both dates. The exit flips from 0 to 2 and identifies the first `AdrLine`, where a structure-only gate would return Ready at both dates. The [handwritten oracle](fixtures/reference.expected.json) covers this contrast and the [other reference cases](tests/Program.cs).

## Scope and sources

The supported structure is a strict bare-Document fixture profile for `pacs.008.001.08`, identified by its ISO 20022 namespace. It verifies XML well-formedness, namespace, element order, cardinality, selected scalar shapes, fixture transaction count and the supported party/agent paths. It recognizes common payment identifiers, amount and currency shape, charge bearer, debtor and creditor, ultimate parties, initiating party, and the listed agent paths in the group header and transaction. Unknown fields inside the supported profile fail the structure gate. Optional production content such as account IDs, application headers, routing, and remittance details is outside the profile. It does not redistribute an XSD or run complete ISO, Swift MyStandards, network or SEPA validation. Swift identifies the CBPR+ message version in its [self-attestation table](https://www.swift.com/cbpr-self-attestation). ISO records that message in the [ISO archive](https://www.iso20022.org/catalogue-messages/iso-20022-messages-archive?search=pacs.008).

The migration rule for supplied addresses takes effect on **14 November 2026** in the lab's UTC calendar model. It requires explicit `TwnNm` and `Ctry` for structured and hybrid addresses and allows up to two hybrid free-text lines of 70 characters. BIC-only financial agent identification is recognized separately. The lab tests code shape and does not verify an ISO country registry, BIC assignment, town identity, conditional requirements for omitted party addresses, or completeness beyond its selected checks. A town placeholder is a local review signal. [Swift date and exceptions](https://www.swift.com/standards/iso-20022/iso-20022-faqs/iso-20022-removal-unstructured-address) · [Swift address formats](https://www.swift.com/standards/iso-20022/removal-unstructured-address)

Grace-period comparisons start on 23 November 2025, the first modeled full UTC day after the SR2025 cutover date. The lab permits the legacy free-text layout during grace for the supported eligible roles and flags it for ultimate debtor, initiating party and ultimate creditor throughout the modeled period. The legacy profile limits lines to three of up to 35 characters. [PMPG grace-period guide](https://www.swift.com/swift-resource/252519/download#page=3) · [Swift SR2025 cutover](https://www.swift.com/es/node/310810) · [PMPG address guidance](https://www.swift.com/sites/default/files/files/pmpg-hybrid-postal-address-v1.12-05mar2026.pdf)

Swift lists six exempt message families: `admi.024`, `camt.025`, `camt.052`, `camt.053`, `camt.054`, and `camt.060`. The `camt.025.001.08` probe checks its envelope and returns `Exempt` for postal policy and `Needs Review` overall for separate message validation. The other exempt families are recognized by namespace identity only. This CBPR+ cutoff is independent of EPC SCT Inst; EPC deferred its own end date and planned to reconvene by February 2027. [Swift exception list](https://www.swift.com/standards/iso-20022/iso-20022-faqs/iso-20022-removal-unstructured-address) · [EPC update](https://www.europeanpaymentscouncil.eu/news-insights/news/epc-defers-setting-new-end-date-unstructured-address-format-until-february-2027)

See [ADR 0001](docs/adr-0001.md) and the [introduction draft](docs/introduction-draft.md). All names, addresses, identifiers and payments in the lab are fabricated examples. The source code is MIT-licensed, consistent with the companion JB payment labs.
