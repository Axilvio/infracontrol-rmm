const base='';
function authHeaders(init?:HeadersInit){const token=sessionStorage.getItem('cm_token');const headers=new Headers(init);if(token)headers.set('Authorization',`Bearer ${token}`);return headers}
async function checked(path:string,init:RequestInit={}){const headers=authHeaders(init.headers);if(init.body&&!headers.has('Content-Type')&&!(init.body instanceof FormData))headers.set('Content-Type','application/json');const r=await fetch(base+path,{cache:"no-store",...init,headers});if(r.status===401){sessionStorage.removeItem('cm_token');sessionStorage.removeItem('cm_user');if(location.pathname!='/login')location.href='/login';throw new Error('Unauthorized')}if(!r.ok)throw new Error((await r.text())||`${r.status}`);return r}
export async function api<T=any>(path:string,init:RequestInit={}):Promise<T>{const r=await checked(path,init);if(r.status===204)return undefined as T;const type=r.headers.get('content-type')||'';return type.includes('json')?r.json():r.text() as T}
export const post=<T=any>(p:string,b:any)=>api<T>(p,{method:'POST',body:JSON.stringify(b)});
export const put=<T=any>(p:string,b:any)=>api<T>(p,{method:'PUT',body:JSON.stringify(b)});
export const del=<T=any>(p:string)=>api<T>(p,{method:'DELETE'});
export async function download(path:string,fileName:string){const r=await checked(path);const b=await r.blob();const u=URL.createObjectURL(b);try{const a=document.createElement('a');a.href=u;a.download=fileName;document.body.appendChild(a);a.click();a.remove()}finally{URL.revokeObjectURL(u)}}
