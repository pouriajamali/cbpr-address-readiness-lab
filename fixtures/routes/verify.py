# Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
import json
from pathlib import Path
import subprocess
import sys
from xml.etree import ElementTree

fixtures = Path(__file__).resolve().parent
command = ["dotnet", sys.argv[1], "route-addresses", str(fixtures / "inputs.json"), "--as-of"]

def run(day):
    return json.loads(subprocess.check_output([*command, day]))

report = run("2026-12-11")
observed = [[row["original"]["id"], row[key]["route"], row[key]["status"], row[key]["reason"]]
            for row in report for key in ("swift", "epc")]
assert observed == json.loads((fixtures / "expected.json").read_bytes())
assert [row["original"] for row in report] == json.loads((fixtures / "inputs.json").read_bytes())
for row in report:
    for key in ("swift", "epc"):
        route = row[key]
        root = ElementTree.fromstring(route["addressProjection"])
        assert route["message"] == "pacs.008.001.08"
        assert root.findtext(".//{*}TwnNm") == row["original"]["town"]
        assert root.findtext(".//{*}Ctry") == row["original"]["country"]
        assert [node.text for node in root.findall(".//{*}AdrLine")] == row["original"]["lines"]
        assert root.findtext(".//{*}LclInstrm/{*}Cd") == ("INST" if key == "epc" else None)
    assert row["epc"]["unstructuredEndDate"] is None

before, after = run("2026-11-13")[0], run("2026-11-14")[0]
assert before["swift"]["status"] == "Ready" and after["swift"]["status"] == "Rejected"
assert {k: v for k, v in before["epc"].items() if k != "asOf"} == {
    k: v for k, v in after["epc"].items() if k != "asOf"
}
outside = subprocess.run([*command, "2027-02-01"], capture_output=True)
assert outside.returncode == 64 and not outside.stdout

print(json.dumps(report, indent=2))
print("PASS: six route decisions, exact address fields, policy independence and date scope.", file=sys.stderr)
