#!/usr/bin/env bash
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
VERSION=${1:-$(tr -d '\r\n ' < "$ROOT/VERSION")}
SRC="$ROOT/artifacts/relay"
OUT="$ROOT/artifacts/updates"
[[ -x "$SRC/CompanyMonitor.InfraControl.Relay" ]] || { echo "Build Linux Relay first: ./scripts/build-relay-linux.sh"; exit 1; }
mkdir -p "$OUT"
python3 - "$SRC" "$OUT/relay-linux-x64-$VERSION.zip" <<'PY'
import os,sys,zipfile
src,out=sys.argv[1:]
excluded=('relay-state','relay-bootstrap','relay-snmp-community')
with zipfile.ZipFile(out,'w',zipfile.ZIP_DEFLATED,allowZip64=True) as z:
    for root,dirs,files in os.walk(src):
        for name in files:
            if (name.lower().startswith('appsettings') and name.lower().endswith('.json')) or any(name.startswith(x) for x in excluded) or name=='relay-known-hosts':
                continue
            path=os.path.join(root,name)
            arc=os.path.relpath(path,src).replace(os.sep,'/')
            z.write(path,arc)
PY
sha256sum "$OUT/relay-linux-x64-$VERSION.zip"
