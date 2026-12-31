# CBPR+ Address Readiness

[Latest release](https://github.com/pouriajamali/cbpr-address-readiness-lab/releases/latest) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)

<!-- portfolio-case-P2 -->
## CBPR+ and SCT Inst address comparison

Compare one synthetic ISO 20022 debtor address across Swift CBPR+ and EPC SCT Inst on two dates. The offline C#/.NET 10 lab reports XML structure separately and links each route decision to its rule version and the original field.

[Route matrix quickstart and upgrade guide](docs/route-addresses/MATRIX.md) · [Previous route demo](docs/route-addresses/README.md) · [Design decision](docs/route-addresses/ADR.md)

Author and maintainer: [Pouria Jamali](https://github.com/pouriajamali).

### One legacy debtor address at the Swift cutover

The XML structure passes and the recorded address format is unstructured. Every cell points to the same original `Dbtr/PstlAdr/AdrLine[1]`.

| Route | 13 November 2026 | 14 November 2026 |
| --- | --- | --- |
| Swift CBPR+ | Ready · `cbpr-plus-sr2025-grace` · `LEGACY_FORMAT_RETAINED` · `AdrLine[1]` | Rejected · `cbpr-plus-sr2026` · `UNSTRUCTURED_ADDRESS` · `AdrLine[1]` |
| EPC SCT Inst | Ready · `sct-inst-2025-v1.1-postponement` · `LEGACY_FORMAT_RETAINED` · `AdrLine[1]` | Ready · `sct-inst-2025-v1.1-postponement` · `LEGACY_FORMAT_RETAINED` · `AdrLine[1]` |

From the extracted source ZIP with .NET SDK 10.0.303, generate the offline HTML table and write the detailed JSON to standard output.

```console
dotnet build src/AddressLab.csproj -c Release
dotnet src/bin/Release/net10.0/AddressLab.dll route-matrix fixtures/legacy.xml --before 2026-11-13 --after 2026-11-14 --html route-matrix.html
```

Open `route-matrix.html` locally. The results apply to the lab's debtor-address subset and dated policy snapshot.

## Earlier CBPR+ demos

[Download the v1.1.0 source ZIP](https://github.com/pouriajamali/cbpr-address-readiness-lab/releases/download/v1.1.0/cbpr-address-readiness-lab-v1.1.0.zip) · [Download the offline HTML demo](https://github.com/pouriajamali/cbpr-address-readiness-lab/releases/download/v1.1.0/address-demo.html) · [Release and evidence](https://github.com/pouriajamali/cbpr-address-readiness-lab/releases/tag/v1.1.0)

![Demo at the 14 November 2026 cutover. Ready for a hybrid address, Rejected for free text only, and Needs Review for an ambiguous town.](docs/address-demo-preview.png)

Open the downloaded HTML in a browser. Switch between 13 and 14 November, follow a finding to its original field, or turn on the structure-only baseline. The demo embeds the same JSON the CLI emits.

## Quickstart

Extract the source ZIP and run these commands at its root with the .NET 10 SDK. SDK `10.0.303` reproduced 81 checks from a fresh extraction.

```console
dotnet build src/AddressLab.csproj -c Release
dotnet run --project tests/AddressLab.Tests.csproj -c Release -- fixtures
dotnet run --project src/AddressLab.csproj -c Release -- demo fixtures address-demo.html --as-of 2026-11-14
```

Open the generated `address-demo.html`. Use a new output path when generating another copy. To reproduce the cutover, run these commands individually. The first exits **0** and the second exits **2** by design.

```console
dotnet run --project src/AddressLab.csproj -c Release -- validate fixtures/legacy.xml --as-of 2026-11-13
dotnet run --project src/AddressLab.csproj -c Release -- validate fixtures/legacy.xml --as-of 2026-11-14
```

| Reference case | Expected outcome |
| --- | --- |
| [Hybrid debtor with explicit town and country](fixtures/hybrid.xml) | **Ready** at the cutover |
| [Free-text debtor](fixtures/legacy.xml) | **Ready → Rejected** at the cutover, with a finding at `Dbtr/PstlAdr/AdrLine[1]` |
| [Ambiguous town](fixtures/ambiguous.xml) | **Needs Review**, with the original `TwnNm` text |
| [Invalid element order](fixtures/invalid-structure.xml) | **Rejected** at the structure gate, policy check skipped |
| [BIC-only agent](fixtures/bic-only.xml) | **Ready** within the checked scope |
| [Receipt envelope probe](fixtures/receipt-envelope.xml) | **Exempt** from the address rule, **Needs Review** for separate message validation |

A single validation exits 0 for Ready, 1 for Needs Review, 2 for Rejected, or 64 for command and I/O errors. JSON reports the structure and policy results separately. Findings carry the role, field path, reason and parsed original value. Paths use namespace-local element names and one-based indexes. The default policy date is the current UTC day. Supply `--as-of` to reproduce a dated result. XML text preserves surrounding spaces subject to XML newline and entity normalization. The original file bytes are preserved. [Handwritten oracle](fixtures/reference.expected.json) · [Runnable checks](tests/Program.cs)

## Batch review and remediation export

Version 1.1.0 reads CSV or XML manifests of fixture documents and accepts direct CSV address rows. It reports findings by role, code and severity. The before/after comparison uses the same source bytes for each date.

```console
dotnet run --project src/AddressLab.csproj -c Release -- batch fixtures/batch.csv --as-of 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- batch fixtures/batch.xml --as-of 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- batch fixtures/addresses.csv --as-of 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- compare fixtures/batch.csv --before 2026-11-13 --after 2026-11-14
dotnet run --project src/AddressLab.csproj -c Release -- batch fixtures/batch.csv --export incomplete.json --as-of 2026-11-14
```

In the six-document reference batch, **only the free-text debtor changes status**. The after-date export preserves original values for two records. The free-text debtor needs explicit town and country. The ambiguous town needs verification at source. [Batch oracle](fixtures/batch.expected.json) · [Published comparison](https://github.com/pouriajamali/cbpr-address-readiness-lab/releases/download/v1.1.0/comparison.json) · [Published export](https://github.com/pouriajamali/cbpr-address-readiness-lab/releases/download/v1.1.0/incomplete.json)

- **Manifests** use `id,file` in CSV or an `<AddressBatch>` root with `<Fixture>` children carrying `id` and `file` attributes in XML. Each file is a bare-Document fixture in the manifest directory.
- **Direct CSV** uses `id,messageId,role,bic,town,country,line1,line2,line3`. Keep each record on one physical line. Quoted values preserve spacing, blank cells are absent, and an empty party address row needs review. The structure status `AddressProjectionPassed` covers the address row.
- **Outputs** include results per record and grouped finding counts. The optional JSON export collects address findings with original fields and requires a new file path. File access, structure and scope findings remain in the batch report. A completed report exits 0 even when records fail. A malformed manifest or duplicate ID exits 64. A batch accepts up to 100 unique IDs.

## Validation scope and sources

The local XML gate checks a strict bare-Document fixture profile: well-formedness, namespace, sequence, cardinality, selected scalar shapes, fixture transaction count and supported party and agent paths. Account IDs, application headers, routing and remittance details sit outside the profile. Full ISO or Swift MyStandards conformance requires the official schemas, usage guidelines and network checks. [Swift CBPR+ message versions](https://www.swift.com/cbpr-self-attestation) · [ISO 20022 message archive](https://www.iso20022.org/catalogue-messages/iso-20022-messages-archive?search=pacs.008) · [ADR 0001](docs/adr-0001.md)

The lab applies the **14 November 2026** Swift change by UTC calendar date. Supplied structured and hybrid addresses require explicit `TwnNm` and `Ctry`. A hybrid address can include up to two 70-character address lines. BIC-only agent identification is checked separately. Country and BIC checks cover lexical shape. Town placeholders are a local review signal. Country registry membership, BIC assignment, town identity and conditions for omitted party addresses sit outside the checked scope. [Swift cutover FAQ](https://www.swift.com/standards/iso-20022/iso-20022-faqs/iso-20022-removal-unstructured-address) · [Swift address formats](https://www.swift.com/standards/iso-20022/removal-unstructured-address)

The model's grace period starts on 23 November 2025, the first full UTC date after the SR2025 cutover. The legacy profile allows up to three 35-character lines for eligible roles during grace. Ultimate debtor, initiating party and ultimate creditor remain subject to the structured or hybrid rule. [Swift SR2025 cutover](https://www.swift.com/es/node/310810) · [PMPG grace-period guide](https://www.swift.com/swift-resource/252519/download#page=3) · [PMPG address guidance](https://www.swift.com/sites/default/files/files/pmpg-hybrid-postal-address-v1.12-05mar2026.pdf)

Swift lists six exempt message families: `admi.024`, `camt.025`, `camt.052`, `camt.053`, `camt.054` and `camt.060`. The `camt.025.001.08` probe checks its envelope. The other exempt families are identified by namespace. This lab uses the Swift CBPR+ date. The EPC timetable for SCT Inst is separate. [Swift exception list](https://www.swift.com/standards/iso-20022/iso-20022-faqs/iso-20022-removal-unstructured-address) · [EPC timetable update](https://www.europeanpaymentscouncil.eu/news-insights/news/epc-defers-setting-new-end-date-unstructured-address-format-until-february-2027)

## Feedback and contributions

Use [GitHub Issues](https://github.com/pouriajamali/cbpr-address-readiness-lab/issues) for questions and reproducible functional bugs. Include the release or commit, the command, expected and actual output, and a minimal synthetic fixture. For a focused [pull request](https://github.com/pouriajamali/cbpr-address-readiness-lab/pulls), include the local check result and explain the behavior it covers.

Use only synthetic data in the lab and in public submissions. Keep real payment records, personal data, account details and credentials private. Follow the [security policy](SECURITY.md) to report vulnerabilities through GitHub's private form.

## Author and license

**Pouria Jamali**, author and maintainer. The original lab code and synthetic fixtures are distributed under the [MIT License](LICENSE). The linked Swift and ISO materials remain subject to their publishers' terms. [Case study](docs/introduction-draft.md)
