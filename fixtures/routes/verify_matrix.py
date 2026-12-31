# Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
import hashlib
from html.parser import HTMLParser
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory


FIXTURES = Path(__file__).resolve().parents[1]
ADDRESS = "/Document/FIToFICstmrCdtTrf/CdtTrfTxInf[1]/Dbtr/PstlAdr"
SWIFT_GRACE = "cbpr-plus-sr2025-grace"
SWIFT_CUTOFF = "cbpr-plus-sr2026"
EPC = "sct-inst-2025-v1.1-postponement"


class Table(HTMLParser):
    def __init__(self):
        super().__init__()
        self.cells = []
        self.inside_cell = False

    def handle_starttag(self, tag, attrs):
        if tag == "td":
            self.inside_cell = True
            self.cells.append([])

    def handle_endtag(self, tag):
        if tag == "td":
            self.inside_cell = False

    def handle_data(self, data):
        if self.inside_cell:
            self.cells[-1].append(data)


def run(path, before="2026-11-13", after="2026-11-14", *extra, code=0):
    args = ["dotnet", sys.argv[1], "route-matrix", str(path), "--before", before, "--after", after, *extra]
    result = subprocess.run(args, capture_output=True, check=False)
    assert result.returncode == code, (result.returncode, result.stderr)
    if code:
        assert result.stderr and not result.stdout
        return None
    assert not result.stderr
    return json.loads(result.stdout)


def cells(report):
    assert [row["route"] for row in report["routes"]] == ["Swift CBPR+", "EPC SCT Inst"]
    return [row[date] for row in report["routes"] for date in ("before", "after")]


with TemporaryDirectory() as temp:
    scratch = Path(temp)
    # Include a BOM and CRLF so that byte preservation is independent of XML parsing.
    original = (FIXTURES / "legacy.xml").read_text(encoding="utf-8")
    source = scratch / "legacy-copy.xml"
    source_bytes = original.replace("\n", "\r\n").encode("utf-8-sig")
    source.write_bytes(source_bytes)
    html = scratch / "matrix.html"
    report = run(source, "2026-11-13", "2026-11-14", "--html", str(html))
    assert report["structure"] == "Passed" and report["originalAddress"]["format"] == "Unstructured"
    assert (report["before"], report["after"]) == ("2026-11-13", "2026-11-14")
    assert report["sourceSha256"] == hashlib.sha256(source_bytes).hexdigest()
    line = ADDRESS + "/AdrLine[1]"
    assert report["originalAddress"]["fields"] == [{"path": line, "original": "9 Fixture Way, Leeds, GB"}]
    expected = [
        ("Ready", SWIFT_GRACE, "LEGACY_FORMAT_RETAINED", line, "2026-11-14"),
        ("Rejected", SWIFT_CUTOFF, "UNSTRUCTURED_ADDRESS", line, "2026-11-14"),
        ("Ready", EPC, "LEGACY_FORMAT_RETAINED", line, None),
        ("Ready", EPC, "LEGACY_FORMAT_RETAINED", line, None),
    ]
    table = Table()
    table.feed(html.read_text(encoding="utf-8"))
    assert len(table.cells) == 4
    for item, rendered, oracle in zip(cells(report), table.cells, expected, strict=True):
        assert item["policy"] == "Evaluated"
        assert tuple(item[key] for key in ("status", "ruleVersion", "reason", "reasonField", "unstructuredEndDate")) == oracle
        assert all(value in rendered for value in oracle[:4]), rendered
    run(source, "2026-11-13", "2026-11-14", "--html", str(source), code=64)
    assert source.read_bytes() == source_bytes

    after_day = cells(run(source, "2026-11-14", "2026-11-15"))
    assert after_day[0] == after_day[1] == cells(report)[1]
    assert after_day[2] == after_day[3] == cells(report)[2]

    complete = FIXTURES / "hybrid.xml"
    assert all(cell["status"] == "Ready" for cell in cells(run(complete)))
    incomplete = scratch / "incomplete.xml"
    incomplete.write_text(complete.read_text(encoding="utf-8").replace("<Ctry>GB</Ctry>", "", 1), encoding="utf-8")
    missing = run(incomplete)
    assert missing["structure"] == "Passed" and missing["originalAddress"]["format"] == "Hybrid"
    for cell in cells(missing):
        assert (cell["status"], cell["reason"], cell["reasonField"]) == ("Needs Review", "COUNTRY_REQUIRED", ADDRESS + "/Ctry")

    ambiguous = run(FIXTURES / "ambiguous.xml")
    assert ambiguous["originalAddress"]["fields"][0]["original"] == "  UNKNOWN  "
    assert all(cell["reason"] == "AMBIGUOUS_TOWN" for cell in cells(ambiguous))

    three_lines = scratch / "three-lines.xml"
    three_lines.write_text(original.replace("</AdrLine>", "</AdrLine><AdrLine>Second</AdrLine><AdrLine>Third</AdrLine>", 1), encoding="utf-8")
    by_route = cells(run(three_lines))
    assert by_route[0]["status"] == "Ready"
    assert all(cell["reason"] == "LEGACY_FORMAT_REJECTED" and cell["reasonField"] == ADDRESS + "/AdrLine[3]"
               for cell in by_route[2:])

    for before, after, outside, inside in (
        ("2025-11-22", "2025-11-23", slice(0, 4, 2), slice(1, 4, 2)),
        ("2026-12-11", "2026-12-12", slice(1, 4, 2), slice(0, 4, 2)),
    ):
        dated = run(source, before, after)
        assert dated["structure"] == "Passed"
        assert all(cell["policy"] == "Evaluated" for cell in cells(dated)[inside])
        for cell in cells(dated)[outside]:
            assert cell == {"ruleVersion": None, "unstructuredEndDate": None, "policy": "DateOutOfScope",
                            "status": "Needs Review", "reason": "POLICY_DATE_OUT_OF_SCOPE", "reasonField": "asOf"}

    for fixture, structure in (("invalid-structure.xml", "Failed"), ("receipt-envelope.xml", "IdentityOnly")):
        blocked = run(FIXTURES / fixture)
        assert blocked["structure"] == structure
        assert all(cell["policy"] == "Skipped" and cell["reasonField"].startswith("/") for cell in cells(blocked))
    malformed = scratch / "malformed.xml"
    malformed.write_text("<Document>", encoding="utf-8")
    assert all(cell["reason"] == "MALFORMED_XML" and cell["policy"] == "Skipped" for cell in cells(run(malformed)))
    for before, after in (("2026-11-14", "2026-11-13"), ("2026-11-14", "2026-11-14"), ("2026-02-30", "2026-11-14")):
        run(source, before, after, code=64)

print("PASS: four HTML/JSON decisions, cutoff day and next day, incomplete and ambiguous addresses,")
print("      EPC third-line finding, snapshot bounds, structure and policy separation, unchanged XML bytes, and CLI errors.")
