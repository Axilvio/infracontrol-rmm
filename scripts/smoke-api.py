#!/usr/bin/env python3
"""Exercise the actual API on an isolated local test database. No real nodes or commands."""
import datetime,ipaddress,json,os,secrets,sys,time,urllib.error,urllib.parse,urllib.request
from pathlib import Path
release_version=(Path(__file__).resolve().parents[1]/"VERSION").read_text(encoding="utf-8").strip()
base=os.environ.get("SMOKE_BASE_URL","http://127.0.0.1:5080").rstrip("/")
parsed=urllib.parse.urlsplit(base)
try:
    if parsed.scheme not in ("http","https") or not ipaddress.ip_address(parsed.hostname).is_loopback:raise ValueError()
except ValueError:raise SystemExit("SMOKE_BASE_URL must have a literal loopback IP.")
if os.environ.get("SMOKE_DISPOSABLE_DB")!="yes":raise SystemExit("Set SMOKE_DISPOSABLE_DB=yes only against a fresh disposable local database. This creates fake records.")
admin_password=os.environ["SMOKE_ADMIN_PASSWORD"]
agent_enrollment=os.environ["SMOKE_AGENT_ENROLLMENT_TOKEN"]
relay_enrollment=os.environ["SMOKE_RELAY_ENROLLMENT_TOKEN"]
username=os.environ.get("SMOKE_ADMIN_USERNAME","admin")
count=0
def request(path,method="GET",body=None,token=None,headers=None,status=200):
    global count
    h={"Accept":"application/json"}
    if token:h["Authorization"]="Bearer "+token
    if headers:h.update(headers)
    data=None
    if body is not None:h["Content-Type"]="application/json";data=json.dumps(body).encode()
    q=urllib.request.Request(base+path,data=data,headers=h,method=method)
    try:
        with urllib.request.urlopen(q,timeout=20) as r:actual=r.status;raw=r.read();response_headers=r.headers
    except urllib.error.HTTPError as e:actual=e.code;raw=e.read();response_headers=e.headers
    assert actual==status,f"{method} {path}: expected {status}, got {actual}" # Never print secret-bearing response contents.
    count+=1
    print(f"PASS {method} {path.split('?')[0]} [{actual}]",flush=True)
    return (json.loads(raw) if raw and "json" in response_headers.get("Content-Type","") else raw),response_headers
def check(name,condition):
    global count
    assert condition,name
    count+=1;print("PASS "+name,flush=True)
for i in range(60):
    try:
        with urllib.request.urlopen(base+"/health/ready",timeout=3) as x:
            if x.status==200:break
    except Exception:time.sleep(1)
else:raise SystemExit("API not ready in 60s")
live,_=request("/health/live")
check("release version",live["version"]==release_version)
request("/health/ready")
request("/api/dashboard",status=401)
request("/api/auth/login","POST",{"username":username,"password":"invalid"},status=401)
login,h=request("/api/auth/login","POST",{"username":username,"password":admin_password})
check("login is not cached",h.get("Cache-Control")=="no-store")
admin=login["token"];admin_id=login["user"]["id"]
dashboard,_=request("/api/dashboard",token=admin)
check("clean synthetic database",dashboard["total"]==0)
engineer_name="qa-"+secrets.token_hex(4);engineer_password=secrets.token_urlsafe(24)
engineer_user,_=request("/api/users","POST",{"username":engineer_name,"displayName":"Synthetic QA","role":"IT Engineer","password":engineer_password},admin,status=201)
engineer_id=engineer_user["id"]
check("password hash is not serialized", "passwordHash" not in engineer_user)
engineer_req,_=request("/api/auth/login","POST",{"username":engineer_name,"password":engineer_password})
engineer=engineer_req["token"]
request("/api/users",token=engineer,status=403)
request("/api/users/"+admin_id,"PUT",{"enabled":False},admin,status=400)
# No actual scripts run: create a disabled rule and exercise read/update authorization.
rule={"name":"Synthetic disabled privileged rule","triggerKind":"DeviceOffline","triggerJson":"{}","actionsJson":json.dumps([{"type":"PowerShell","args":{"script":"# synthetic marker, never enabled or executed"}}]),"enabled":False}
request("/api/automations","POST",rule,engineer,status=403)
admin_rule,_=request("/api/automations","POST",rule,admin,status=201)
rule_id=admin_rule["id"]
rules,_=request("/api/automations",token=engineer)
redacted=next(x for x in rules if x["id"]==rule_id)
check("privileged rule body hidden from engineer",redacted["requiresAdministrator"] and redacted["actionsJson"]=="[]")
edited=dict(rule,actionsJson=json.dumps([{"type":"Ping","args":{}}]))
request("/api/automations/"+rule_id,"PUT",edited,engineer,status=403)
request("/api/automations","POST",dict(rule,triggerKind="MetricThreshold",triggerJson='{"metricKey":123,"threshold":1}'),admin,status=400)
request("/api/automations/"+rule_id,"PUT",rule,admin)
request("/api/automations/"+rule_id,"DELETE",token=admin,status=204)
# Fake node enrollment, loopback HTTP against test API only. No agent executable, scanner or dispatch runs.
agent_request={"enrollmentToken":"invalid","machineName":"QA-NODE","displayName":"QA-NODE","macAddress":"02:00:00:00:00:01","ipAddress":"192.0.2.10","version":release_version,"siteCode":"main"}
request("/api/agent/enroll","POST",agent_request,status=401)
agent_request["enrollmentToken"]=agent_enrollment
agent,_=request("/api/agent/enroll","POST",agent_request)
aid=agent["agentId"];did=agent["deviceId"];asecret=agent["agentSecret"]
request("/api/agent/enroll","POST",dict(agent_request,existingAgentId=aid,existingAgentSecret="wrong"),status=409)
request("/api/agent/"+aid+"/heartbeat","POST",{"hostname":"QA-NODE","metrics":{"cpu.load":12.5}},headers={"X-Agent-Secret":"wrong"},status=401)
request("/api/agent/"+aid+"/heartbeat","POST",{"hostname":"QA-NODE","metrics":{"cpu.load":12.5}},headers={"X-Agent-Secret":asecret},status=204)
agent2,_=request("/api/agent/enroll","POST",dict(agent_request,machineName="QA-NODE-2",displayName="QA-NODE-2",macAddress="02:00:00:00:00:02",ipAddress="192.0.2.11"))
check("unique per-node secrets", agent2["agentSecret"]!=asecret and agent2["agentId"]!=aid)
request("/api/agent/"+agent2["agentId"]+"/heartbeat","POST",{"hostname":"QA-NODE-2"},headers={"X-Agent-Secret":asecret},status=401)
rows,_=request("/api/devices",token=engineer)
check("test node appears in device inventory",any(x["id"]==did for x in rows))
check("node credential is not serialized",all("agentSecretHash" not in x for x in rows))
request("/api/devices/"+did+"/commands","POST",{"type":"PowerShell","arguments":{"script":"# never queued"}},engineer,status=403)
request("/api/devices/"+did+"/commands","POST",{"type":"InstallPackage","arguments":{}},admin,status=400)
# Queue a benign ping-like inventory request, then cancel before dispatch. No real agent polls.
command,_=request("/api/devices/"+did+"/commands","POST",{"type":"ForceInventory","arguments":{}},engineer,status=202)
request("/api/commands/"+command["id"]+"/cancel","POST",{},engineer,status=204)
relay_bad={"enrollmentToken":agent_enrollment,"name":"QA-RELAY","siteCode":"main","version":release_version,"capabilities":["platform:linux-x64"]}
request("/api/relay/enroll","POST",relay_bad,status=401)
relay,_=request("/api/relay/enroll","POST",dict(relay_bad,enrollmentToken=relay_enrollment))
rid=relay["relayId"]
request("/api/relay/"+rid+"/commands",headers={"X-Relay-Secret":"wrong"},status=401)
relay2,_=request("/api/relay/enroll","POST",dict(relay_bad,name="QA-RELAY-2",enrollmentToken=relay_enrollment))
check("unique relay secrets",relay2["relaySecret"]!=relay["relaySecret"] and relay2["relayId"]!=rid)
request("/api/relay/"+relay2["relayId"]+"/commands",headers={"X-Relay-Secret":relay["relaySecret"]},status=401)
now=datetime.datetime.now(datetime.timezone.utc).isoformat()
discovery={"relayId":rid,"capturedAt":now,"devices":[{"ipAddress":"192.0.2.30","macAddress":"02:00:00:00:00:30","hostname":"QA-PRINTER","vendor":"Synthetic","model":"Test fixture","kind":"Printer","online":True,"metadata":{"broadcast":"192.0.2.255"}}]}
request("/api/relay/"+rid+"/discovery","POST",discovery,headers={"X-Relay-Secret":relay["relaySecret"]},status=204)
devices,_=request("/api/devices",token=engineer)
printer=next(x for x in devices if x["name"]=="QA-PRINTER")
ping,_=request("/api/devices/"+printer["id"]+"/commands","POST",{"type":"Ping","arguments":{"ip":"198.51.100.40","mac":"forged","kind":"forged","broadcast":"198.51.100.255"}},engineer,status=202)
target=json.loads(ping["argumentsJson"])
check("relay target pinned to registry at actual API",target["ip"]=="192.0.2.30" and target["mac"]=="02:00:00:00:00:30" and target["kind"]=="Printer" and target["broadcast"]=="192.0.2.255")
request("/api/commands/"+ping["id"]+"/cancel","POST",{},engineer,status=204)
relays,_=request("/api/relays",token=admin)
check("relay credential is not serialized",all("secretHash" not in x for x in relays))
request("/api/users/"+engineer_id,"PUT",{"enabled":False},admin)
request("/api/dashboard",token=engineer,status=401)
print(f"API integration PASS: {count} assertions/requests against the actual API.")
