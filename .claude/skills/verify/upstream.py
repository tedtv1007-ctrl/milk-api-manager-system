import json,os,gzip,time
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
from urllib.parse import urlparse,parse_qs
N=os.environ["NAME"]; st={"code":200,"n":0,"probes":0}
class H(BaseHTTPRequestHandler):
    protocol_version="HTTP/1.1"
    def log_message(s,*a):pass
    def do_GET(s):
        u=urlparse(s.path);q=parse_qs(u.query)
        if u.path=="/_set": st["code"]=int(q["code"][0]); return s.out(200,{"ok":1})
        if u.path=="/_stat": return s.out(200,st)
        if u.path=="/health": st["probes"]+=1; return s.out(st["code"],{"h":N})
        st["n"]+=1
        b={"upstream":N,"hit":st["n"],"path":s.path,"email":"alice@example.com","user":{"phone":"0912345678"},
           "headers":{k.lower():v for k,v in s.headers.items()}}
        if "big" in q: b["items"]=[{"email":f"u{i}@example.com","pad":"x"*50} for i in range(int(q["big"][0]))]
        s.out(int(q.get("status",[200])[0]),b,force="forcegzip" in q)
    do_POST=do_HEAD=do_GET
    def out(s,c,b,force=False):
        d=json.dumps(b).encode(); s.send_response(c); s.send_header("Content-Type","application/json"); s.send_header("X-Up-Secret","v1")
        if force or "gzip" in s.headers.get("Accept-Encoding",""): d=gzip.compress(d); s.send_header("Content-Encoding","gzip")
        s.send_header("Content-Length",str(len(d))); s.end_headers()
        if s.command!="HEAD": s.wfile.write(d)
ThreadingHTTPServer(("",8000),H).serve_forever()
