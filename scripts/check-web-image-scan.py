#!/usr/bin/env python3
"""Gate fixable HIGH/CRITICAL in an actual Trivy web image report. Report all severities."""
import collections
import json
import sys
from pathlib import Path

report=json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
if report.get("ArtifactType") != "container_image":
    raise SystemExit("ERROR: expected container-image vulnerability scan report")
results=report.get("Results")
if not isinstance(results,list) or not any(r.get("Class")=="os-pkgs" for r in results):
    raise SystemExit("ERROR: missing OS package vulnerability scan; cannot certify scope")
totals=collections.Counter()
blocked=[]
for result in results:
    for vulnerability in result.get("Vulnerabilities") or ():
        severity=vulnerability.get("Severity") or "UNKNOWN"
        fixed=vulnerability.get("FixedVersion") or ""
        totals[severity]+=1
        print(severity, vulnerability.get("VulnerabilityID"), vulnerability.get("PkgName"),
              vulnerability.get("InstalledVersion"), "fixed:",fixed or "(not reported)")
        if severity in ("HIGH","CRITICAL") and fixed.strip():
            blocked.append(vulnerability.get("VulnerabilityID"))
print("Web runtime image vulnerability counts:",dict(sorted(totals.items())))
if blocked:
    raise SystemExit("ERROR: fixable HIGH/CRITICAL vulnerabilities: "+", ".join(sorted(set(blocked))))
print("Web runtime image scan gate PASS: no fixable HIGH/CRITICAL findings in this report.")
