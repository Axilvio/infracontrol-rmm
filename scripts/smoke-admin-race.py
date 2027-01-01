#!/usr/bin/env python3
"""Last-administrator concurrency check. This deliberately disables a test account; disposable DB only."""
import concurrent.futures,json,os,secrets,urllib.request,urllib.error,urllib.parse,ipaddress
base=os.environ.get("SMOKE_BASE_URL","http://127.0.0.1:5080").rstrip("/")
assert ipaddress.ip_address(urllib.parse.urlsplit(base).hostname).is_loopback and os.environ.get("SMOKE_DISPOSABLE_DB")=="yes"
def call(path,method="GET",payload=None,token=None):
    headers={"Content-Type":"application/json"}
    if token:headers["Authorization"]="Bearer "+token
    q=urllib.request.Request(base+path,data=json.dumps(payload).encode() if payload is not None else None,headers=headers,method=method)
    try:
        with urllib.request.urlopen(q,timeout=20) as r:
            return r.status,json.loads(r.read()) if r.headers.get("Content-Type","").startswith("application/json") else None
    except urllib.error.HTTPError as e:return e.code,None
def login(username,password):
    code,v=call("/api/auth/login","POST",{"username":username,"password":password})
    assert code==200
    return v
original=login(os.environ.get("SMOKE_ADMIN_USERNAME","admin"),os.environ["SMOKE_ADMIN_PASSWORD"])
name="qa-admin-"+secrets.token_hex(4);password=secrets.token_urlsafe(24)
code,result=call("/api/users","POST",{"username":name,"displayName":"Synthetic admin race","role":"Administrator","password":password},original["token"]);assert code==201
second=login(name,password)
with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
    results=list(pool.map(lambda auth:call("/api/users/"+auth["user"]["id"],"PUT",{"enabled":False},auth["token"])[0],[original,second]))
assert sorted(results)==[200,400],f"expected exactly one successful disable and one last-admin denial, got {results}"
code,users=call("/api/users",token=(original if results[0]==400 else second)["token"])
assert code==200 and sum(u["role"]=="Administrator" and u["enabled"] for u in users)==1
print("PASS concurrent administrator deactivation: one succeeds, one is denied, exactly one active administrator remains.")
