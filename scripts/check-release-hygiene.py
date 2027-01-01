#!/usr/bin/env python3
"""Conservative source-tree hygiene checks. Not a complete secret scanner or license audit."""
from pathlib import Path
import re
root=Path(__file__).resolve().parents[1]
ignore={".git","bin","obj","dist","node_modules","artifacts","TestResults","__pycache__"}
patterns=[
 ("private key",re.compile(r"-----BEGIN (?:RSA |EC |OPENSSH |DSA |ENCRYPTED )?PRIVATE KEY-----")),
 ("GitHub classic token",re.compile(r"\bgh[pousr]_[A-Za-z0-9]{30,}\b")),
 ("GitHub fine-grained token",re.compile(r"\bgithub_pat_[A-Za-z0-9_]{40,}\b")),
 ("OpenAI key",re.compile(r"\bsk-(?:proj-)?[A-Za-z0-9_-]{35,}\b")),
 ("Telegram bot token",re.compile(r"(?<!\d)\d{7,12}:[A-Za-z0-9_-]{32,40}\b")),
 ("AWS access key",re.compile(r"\b(?:AKIA|ASIA)[A-Z0-9]{16}\b")),
]
errors=[];count=0
for p in root.rglob("*"):
    if not p.is_file() or any(v in ignore for v in p.relative_to(root).parts):continue
    if p.name==".env" or p.suffix in {".pem",".key",".pfx",".dat",".db",".sqlite"}:
        errors.append(f"{p.relative_to(root)}: prohibited deployment file")
        continue
    if p.suffix.lower() not in {".cs",".md",".ts",".tsx",".js",".json",".yml",".yaml",".ps1",".sh",".py",".conf",".txt",".xml",".csproj"} and p.name not in {"Dockerfile",".env.example"}:continue
    if p.name==Path(__file__).name:continue
    s=p.read_text(encoding="utf-8",errors="strict")
    count+=1
    for label,pat in patterns:
        if pat.search(s):errors.append(f"{p.relative_to(root)}: review possible {label}")
if errors:raise SystemExit("\n".join(errors))
print(f"Hygiene heuristic PASS ({count} source and documentation files); no matching key patterns or local credential files.")
