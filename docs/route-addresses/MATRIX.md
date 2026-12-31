# Route matrix and upgrade to v1.3.0

The command uses one immutable snapshot of a synthetic `pacs.008.001.08` fixture to evaluate its debtor address on two explicit UTC dates. It reports the source filename and SHA-256, the lab's XML structure status, and the original debtor address format and parsed fields. The XML file is opened read-only. Paths use namespace-local names and one-based indexes.

```mermaid
flowchart LR
    XML["One synthetic XML document"] --> Snapshot["Read-only snapshot and XML structure check"]
    Snapshot --> Dates["One debtor address, two UTC dates"]
    Dates --> Swift["Swift CBPR+"]
    Dates --> EPC["EPC SCT Inst"]
    Swift --> Table["2 × 2 table and JSON"]
    EPC --> Table
```

## Reproduce the demo

From the extracted v1.3.0 source ZIP, run these commands with the .NET 10 SDK (`10.0.303` tested). No NuGet packages are required. Python 3.13 runs the two standalone verifier scripts.

```console
dotnet build src/AddressLab.csproj -c Release
dotnet src/bin/Release/net10.0/AddressLab.dll --version
dotnet src/bin/Release/net10.0/AddressLab.dll route-matrix fixtures/legacy.xml --before 2026-11-13 --after 2026-11-14 --html route-matrix.html > route-matrix.json
dotnet run --project tests/AddressLab.Tests.csproj -c Release -- fixtures
python -B fixtures/routes/verify.py src/bin/Release/net10.0/AddressLab.dll
python -B fixtures/routes/verify_matrix.py src/bin/Release/net10.0/AddressLab.dll
```

Open the generated HTML locally. Omit `--html` for JSON only, or select a new filename for another HTML report. A completed report exits **0**. Each cell carries its own status and policy outcome. Invalid arguments, I/O failures and an occupied HTML path exit **64**.

## Interpret the four decisions

- `ruleVersion` identifies the lab profile. The Swift grace profile applies through 13 November 2026. The SR2026 profile applies from 14 November. The same EPC postponement profile applies to both dates and its replacement cutoff is `null`.
- `reason` is the decision code and `reasonField` points to the XML field that drove it. Missing fields use the path at which they belong. When the rule date is unknown, `reasonField` is `asOf` and `ruleVersion` is `null`.
- `structure` and `originalAddress.format` are source attributes. `routes[].before` and `routes[].after` contain address decisions. Failed structure skips address evaluation. An absent or incomplete address with valid structure is held for review.
- The dated model covers 23 November 2025 through the 11 December 2026 policy snapshot. Outside this span the decision is Needs Review with `DateOutOfScope`. The lab covers the debtor in the fixture profile and does not certify an XML message, payment or scheme participant.

[Swift cutover](https://www.swift.com/standards/iso-20022/iso-20022-faqs/iso-20022-removal-unstructured-address) · [EPC postponement](https://www.europeanpaymentscouncil.eu/news-insights/news/epc-defers-setting-new-end-date-unstructured-address-format-until-february-2027)

## Upgrade from v1.2.0

Use `route-matrix` when the source is XML and you need both dates in one report. Use `route-addresses` for the existing JSON-address input and single-date XML projections. Existing `validate`, `demo`, `batch` and `compare` commands remain available.
