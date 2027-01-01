#!/usr/bin/env bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'run as root'; exit 1; }
ROOT=${1:-/opt/company-monitor-relay}
SERVER_URL=${SERVER_URL:-}
SITE_CODE=${SITE_CODE:-}
SUBNETS=${SUBNETS:-}
ENROLLMENT_TOKEN=${ENROLLMENT_TOKEN:-}
SNMP_COMMUNITY=${SNMP_COMMUNITY:-}
ALLOW_INSECURE_HTTP=${ALLOW_INSECURE_HTTP:-false}

mkdir -p "$ROOT"
UNIT=/etc/systemd/system/company-monitor-relay.service
if [[ -f "$UNIT" ]]; then
  [[ -n "$SERVER_URL" ]] || SERVER_URL=$(sed -n 's/^Environment=Relay__ServerUrl=//p' "$UNIT" | tail -n1)
  [[ -n "$SITE_CODE" ]] || SITE_CODE=$(sed -n 's/^Environment=Relay__SiteCode=//p' "$UNIT" | tail -n1)
  if [[ "$ALLOW_INSECURE_HTTP" == false ]]; then
    existing_insecure=$(sed -n 's/^Environment=Relay__AllowInsecureHttp=//p' "$UNIT" | tail -n1)
    [[ -z "$existing_insecure" ]] || ALLOW_INSECURE_HTTP=$existing_insecure
  fi
fi
OLD_CONFIG=""
BACKUP_DIR=""
UNIT_BACKUP=""
SERVICE_EXISTED=false
cleanup(){
  code=$?
  trap - EXIT
  [[ -z "$OLD_CONFIG" ]] || rm -f "$OLD_CONFIG"
  if [[ $code -ne 0 ]]; then
    systemctl stop company-monitor-relay >/dev/null 2>&1 || true
    if [[ -n "$BACKUP_DIR" && -d "$BACKUP_DIR" ]]; then
      mkdir -p "$ROOT"
      find "$ROOT" -mindepth 1 -maxdepth 1 -exec rm -rf -- {} + >/dev/null 2>&1 || true
      cp -a "$BACKUP_DIR/." "$ROOT/" || true
    fi
    if [[ "$SERVICE_EXISTED" == true && -n "$UNIT_BACKUP" && -f "$UNIT_BACKUP" ]]; then
      cp -a "$UNIT_BACKUP" "$UNIT" || true
      systemctl daemon-reload >/dev/null 2>&1 || true
      systemctl start company-monitor-relay >/dev/null 2>&1 || true
    elif [[ "$SERVICE_EXISTED" == false ]]; then
      systemctl disable --now company-monitor-relay >/dev/null 2>&1 || true
      rm -f "$UNIT"
      systemctl daemon-reload >/dev/null 2>&1 || true
    fi
  fi
  [[ -z "$BACKUP_DIR" ]] || rm -rf "$BACKUP_DIR"
  [[ -z "$UNIT_BACKUP" ]] || rm -f "$UNIT_BACKUP"
  exit $code
}
trap cleanup EXIT
if [[ -f "$ROOT/appsettings.json" ]]; then
  OLD_CONFIG=$(mktemp)
  cp "$ROOT/appsettings.json" "$OLD_CONFIG"
  # Preserve existing endpoint/site unless the operator explicitly supplied replacements.
  if [[ -z "$SERVER_URL" ]]; then
    SERVER_URL=$(python3 - "$OLD_CONFIG" <<'PY'
import json,sys
try:
    x=json.load(open(sys.argv[1],encoding='utf-8'))
    print((x.get('Relay') or {}).get('ServerUrl') or '')
except Exception:
    print('')
PY
)
  fi
  if [[ -z "$SITE_CODE" ]]; then
    SITE_CODE=$(python3 - "$OLD_CONFIG" <<'PY'
import json,sys
try:
    x=json.load(open(sys.argv[1],encoding='utf-8'))
    print((x.get('Relay') or {}).get('SiteCode') or '')
except Exception:
    print('')
PY
)
  fi
fi
SITE_CODE=${SITE_CODE:-main}
[[ -n "$SERVER_URL" ]] || { echo 'set SERVER_URL=https://monitor.example.org on first install'; exit 1; }
[[ "$SERVER_URL" != *monitor.example.com* && "$SERVER_URL" != *monitor.example.org* ]] || { echo 'placeholder SERVER_URL rejected; provide the real InfraControl URL'; exit 1; }
[[ "$SERVER_URL" == https://* || "$ALLOW_INSECURE_HTTP" == true ]] || { echo 'SERVER_URL must use https://'; exit 1; }
[[ -n "$SITE_CODE" ]] || { echo 'set SITE_CODE'; exit 1; }

# Manual upgrades are transactional: back up the currently installed tree/unit and stop the
# service before replacing an executable that may still be mapped by the running process.
if [[ -d "$ROOT" ]] && find "$ROOT" -mindepth 1 -maxdepth 1 -print -quit | grep -q .; then
  BACKUP_DIR=$(mktemp -d /var/tmp/company-monitor-relay-backup.XXXXXX)
  cp -a "$ROOT/." "$BACKUP_DIR/"
fi
if [[ -f "$UNIT" ]]; then
  SERVICE_EXISTED=true
  UNIT_BACKUP=$(mktemp /var/tmp/company-monitor-relay-unit.XXXXXX)
  cp -a "$UNIT" "$UNIT_BACKUP"
  systemctl stop company-monitor-relay
fi

cp -a artifacts/relay/. "$ROOT/"

# Merge old non-secret Relay settings into package defaults. New environment values remain authoritative below.
python3 - "$ROOT/appsettings.json" "$OLD_CONFIG" "$SERVER_URL" "$SITE_CODE" "$SUBNETS" <<'PY'
import json,sys,os,ipaddress
p,old,server,site,subnets=sys.argv[1:]
with open(p,encoding='utf-8') as f: x=json.load(f)
relay=x.setdefault('Relay',{})
if old and os.path.isfile(old):
    try:
        with open(old,encoding='utf-8') as f: prev=json.load(f)
        if isinstance(prev.get('Relay'),dict): relay.update(prev['Relay'])
    except Exception as e:
        print(f'warning: existing Relay config not merged: {e}',file=sys.stderr)
if subnets:
    relay['Subnets']=subnets.split(',')
if not relay.get('Subnets'):
    raise SystemExit('Specify comma-separated authorized IPv4 CIDRs in SUBNETS on first install.')
try:
    nets=[ipaddress.ip_network(cidr,strict=True) for cidr in relay['Subnets']]
except ValueError as exc:
    raise SystemExit(f'Invalid authorized subnet: {exc}')
if any(n.version!=4 or not 16<=n.prefixlen<=30 for n in nets):
    raise SystemExit('Authorized subnets must be IPv4 /16 through /30.')
relay['Subnets']=[str(n) for n in nets]
relay['ServerUrl']=server.rstrip('/')
relay['SiteCode']=site
relay['EnrollmentToken']=''
relay['SnmpCommunity']=''
with open(p,'w',encoding='utf-8') as f: json.dump(x,f,ensure_ascii=False,indent=2);f.write('\n')
PY

readarray -t SECRET_PATHS < <(python3 - "$ROOT/appsettings.json" "$ROOT" <<'PY'
import json,sys,os
p,root=sys.argv[1:]
x=json.load(open(p,encoding='utf-8'))
r=x.get('Relay') or {}
def resolve(v,default):
    v=(v or default)
    return v if os.path.isabs(v) else os.path.join(root,v)
print(resolve(r.get('BootstrapTokenFile'),'relay-bootstrap.dat'))
print(resolve(r.get('SnmpCommunityFile'),'relay-snmp-community.dat'))
PY
)
BOOTSTRAP_PATH=${SECRET_PATHS[0]}
SNMP_PATH=${SECRET_PATHS[1]}
mkdir -p "$(dirname "$BOOTSTRAP_PATH")" "$(dirname "$SNMP_PATH")"

if [[ -n "$ENROLLMENT_TOKEN" ]]; then
  [[ ${#ENROLLMENT_TOKEN} -ge 24 ]] || { echo 'set ENROLLMENT_TOKEN to a strong bootstrap token (24+ chars)'; exit 1; }
  [[ "$ENROLLMENT_TOKEN" != *CHANGE-ME* && "$ENROLLMENT_TOKEN" != *replace-with* ]] || { echo 'placeholder ENROLLMENT_TOKEN rejected'; exit 1; }
  umask 077
  printf '%s' "$ENROLLMENT_TOKEN" > "$BOOTSTRAP_PATH"
elif [[ ! -s "$BOOTSTRAP_PATH" ]]; then
  echo 'set ENROLLMENT_TOKEN on first install; an existing root-only bootstrap credential is reused during upgrades'
  exit 1
fi

if [[ -n "$SNMP_COMMUNITY" ]]; then
  [[ ${#SNMP_COMMUNITY} -le 255 ]] || { echo 'set SNMP_COMMUNITY (1-255 characters)'; exit 1; }
  [[ "$SNMP_COMMUNITY" != *CHANGE-ME* && "$SNMP_COMMUNITY" != *replace-with* ]] || { echo 'placeholder SNMP_COMMUNITY rejected'; exit 1; }
  umask 077
  printf '%s' "$SNMP_COMMUNITY" > "$SNMP_PATH"
elif [[ ! -s "$SNMP_PATH" ]]; then
  echo 'set SNMP_COMMUNITY on first install; an existing root-only SNMP credential is reused during upgrades'
  exit 1
fi

chmod 600 "$ROOT/appsettings.json" "$BOOTSTRAP_PATH" "$SNMP_PATH"
cat >/etc/systemd/system/company-monitor-relay.service <<EOT
[Unit]
Description=CompanyMonitor InfraControl Relay
After=network-online.target
Wants=network-online.target
[Service]
Type=simple
WorkingDirectory=$ROOT
Environment=Relay__ServerUrl=$SERVER_URL
Environment=Relay__SiteCode=$SITE_CODE
Environment=Relay__AllowInsecureHttp=$ALLOW_INSECURE_HTTP
ExecStart=$ROOT/CompanyMonitor.InfraControl.Relay
Restart=always
RestartSec=5
User=root
NoNewPrivileges=true
ProtectSystem=full
ProtectHome=true
PrivateTmp=true
ReadWritePaths=$ROOT
[Install]
WantedBy=multi-user.target
EOT
systemctl daemon-reload
systemctl enable --now company-monitor-relay
systemctl status company-monitor-relay --no-pager
