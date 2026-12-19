# Same Address, Different Payment Rules

I started with a synthetic debtor address that had two lines and no explicit town or country. I projected it onto two payment routes on 11 December 2026. The Swift CBPR+ branch rejected the free-text-only form. The EPC SCT Inst branch kept it eligible for this narrow address check under the published postponement. Both branches started with exactly the same strings.

Both examples use the debtor address in `pacs.008.001.08`. The SCT Inst projection also sets the instant local instrument code. The report emits only a transaction fragment. I kept the existing CBPR+ policy cutoff of 14 November 2026. I recorded the EPC rulebook and postponement as a separate policy snapshot. EPC’s notice says that its board will reconvene by February 2027 to decide on a new date. I stored no replacement end date. [Swift postal address FAQ](https://www.swift.com/standards/iso-20022/iso-20022-faqs/iso-20022-removal-unstructured-address) · [EPC SCT Inst guidelines](https://www.europeanpaymentscouncil.eu/document-library/implementation-guidelines/sepa-instant-credit-transfer-inter-psp-implementation-2) · [EPC postponement](https://www.europeanpaymentscouncil.eu/news-insights/news/epc-defers-setting-new-end-date-unstructured-address-format-until-february-2027)

| Original address | CBPR+ | SCT Inst |
| --- | --- | --- |
| Two address lines | Rejected | Ready in the modeled subset |
| Town is a placeholder, country missing | Needs Review | Needs Review |
| Town and country explicit | Ready | Ready |

In the ambiguous case I retained the placeholder for review. Guessing a town from a line would turn an inference into message data, so my mapper leaves the supplied fields intact and keeps the affected route on hold. A route that passed its own check can still move through this demonstration.

I tested six results, the exact emitted fields, and the day before and day of the Swift cutoff. In that boundary check, changing the Swift decision left EPC’s rule and outcome unchanged. I also verified that the frozen profile refuses dates beyond its evidence window. The demo models a small postal-address subset, not full message readiness or scheme conformance.

The [comparison demo](README.md) is a small extension of [CBPR+ Address Readiness Lab v1.1.0](https://github.com/pouriajamali/cbpr-address-readiness-lab/releases/tag/v1.1.0).
