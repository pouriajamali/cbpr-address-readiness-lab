# Compare a debtor postal address across two payment routes

Pouria Jamali · Offline `pacs.008.001.08` address projections

| Synthetic source | Swift CBPR+ on 11 Dec 2026 | EPC SCT Inst on 11 Dec 2026 |
| --- | --- | --- |
| Two legacy address lines | Rejected | Ready for this address subset |
| Placeholder town, missing country | Needs Review | Needs Review |
| Explicit town, country and line | Ready | Ready |

From the repository root with .NET 10.0.303 and Python 3.13:

```pwsh
dotnet run --project tests/AddressLab.Tests.csproj -c Release -p:NuGetAudit=false
dotnet src/bin/Release/net10.0/AddressLab.dll route-addresses fixtures/routes/inputs.json --as-of 2026-12-11
python -B fixtures/routes/verify.py src/bin/Release/net10.0/AddressLab.dll
```

Exit 0 means the comparison report was produced; its rows have independent readiness states. Exit 64 is a command or input error. The output contains XML fragments and preserves every source field. [Fixture](../../fixtures/routes/inputs.json) · [ADR](ADR.md) · [Article](ARTICLE.md)
