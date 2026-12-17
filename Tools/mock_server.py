#!/usr/bin/env python3
"""Local-only mock of generation/description routes. No AI inference."""
import base64, json, time, argparse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from make_fixture import create
GLB=create()
class Handler(BaseHTTPRequestHandler):
    def send(self,data,ctype='application/json',status=200):
        if not isinstance(data,bytes):data=json.dumps(data).encode()
        self.send_response(status);self.send_header('Content-Type',ctype);self.send_header('Content-Length',str(len(data)));self.end_headers();self.wfile.write(data)
    def do_GET(self):
        if self.path=='/health':self.send({'status':'ok','mock':True})
        elif self.path=='/v1/motions/defaults':self.send({'language':'auto','output_language':'ja','steps':4,'mock':True})
        elif self.path=='/v1/models':self.send({'data':[{'id':'ardy'},{'id':'mg-motionllm-m2t'}]})
        else:self.send({'error':'not found'},status=404)
    def do_POST(self):
        try:
            n=int(self.headers.get('Content-Length','0'))
            if not 0<n<=32*1024*1024:self.send({'error':'invalid length'},status=400);return
            body=self.rfile.read(n)
            if self.path=='/v1/motions/voice':self.send(GLB,'application/octet-stream');return
            if self.path=='/v1/motions/descriptions':self.send({'text':'Synthetic test motion (not AI recognition).','duration':2,'segments':[]});return
            if self.path!='/v1/motions/generations':self.send({'error':'not found'},status=404);return
            req=json.loads(body)
            if not req.get('input'):self.send({'error':'input required'},status=400);return
            if not req.get('stream'):self.send(GLB,'application/octet-stream');return
            self.send_response(200);self.send_header('Content-Type','text/event-stream');self.end_headers()
            def event(x):
                self.wfile.write(('data: '+(x if isinstance(x,str) else json.dumps(x))+'\n\n').encode());self.wfile.flush()
            event({'type':'meta','fps':2,'numFrames':5,'duration':2})
            for i,ts in enumerate([[0,.5,1],[1.5,2]]):
                tracks={'hips':[{'r':[0,0,0]} for t in ts], 'leftUpperArm':[{'r':[0,0,-70]} for t in ts], 'rightUpperArm':[{'r':[0,0,70 if round(t*2)%2==0 else -35]} for t in ts]}
                event({'type':'chunk','index':i,'startFrame':0 if i==0 else 3,'hips':[{'t':t,'p':[0,0,0]} for t in ts],'tracks':tracks});time.sleep(.2)
            event({'type':'final','vrma_base64':base64.b64encode(GLB).decode()});event('[DONE]')
        except (BrokenPipeError,ConnectionResetError):pass
        except (ValueError,TypeError):self.send({'error':'bad request'},status=400)
if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--port',type=int,default=28003);a=p.parse_args();print(f'Mock (no AI) http://127.0.0.1:{a.port}',flush=True);ThreadingHTTPServer(('127.0.0.1',a.port),Handler).serve_forever()
