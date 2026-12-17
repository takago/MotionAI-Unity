#!/usr/bin/env python3
"""Local synthetic voice protocol fixture, NOT an AI server.
Requires fastapi, uvicorn, python-multipart; no microphone audio is persisted.
"""
import argparse
import io
import wave
from fastapi import FastAPI, File, Form, HTTPException, UploadFile, WebSocket, WebSocketDisconnect
from fastapi.responses import Response
from make_fixture import create

app = FastAPI()
GLB = create()

@app.get('/health')
def health():
    return {'status': 'ok', 'backends': {'mock': {'status': 'ok'}}, 'mock': True}

@app.get('/v1/models')
def models():
    return {'data': [{'id': 'ardy'}]}

@app.get('/v1/motions/voice/status')
def status():
    return {'configured': True}

@app.post('/v1/motions/voice/prepare')
async def prepare(file: UploadFile = File(...), language: str = Form('auto'), output_language: str = Form('ja')):
    data = await file.read(16 * 1024 * 1024 + 1)
    try:
        with wave.open(io.BytesIO(data)) as w:
            if w.getnchannels() != 1 or w.getsampwidth() != 2 or w.getframerate() != 16000 or w.getnframes() < 4000:
                raise ValueError('format')
    except (wave.Error, EOFError, ValueError):
        raise HTTPException(422, 'Expected mono 16kHz PCM16 WAV')
    return {'transcript': '右手を振って（模擬）', 'prompt': 'Wave the right hand.', 'display_prompt': '右手を振る' if output_language == 'ja' else 'Wave the right hand.', 'duration': 2, 'is_motion': True, 'timings': {}}

@app.post('/v1/motions/generations')
def generate(body: dict):
    if body.get('language') != 'en' or not body.get('input'):
        raise HTTPException(422, 'Expected prepared English motion prompt')
    if body.get('stream'):
        raise HTTPException(422, 'Mock voice fixture requires SSE OFF')
    return Response(GLB, media_type='application/octet-stream')

@app.websocket('/v1/motions/voice/live')
async def live(ws: WebSocket):
    await ws.accept()
    try:
        hello = await ws.receive_json()
        if not .1 <= float(hello.get('threshold', 0)) <= .95:
            await ws.close(1008, 'Invalid threshold'); return
        await ws.send_json({'type': 'ready'})
        count = 0
        pcm = bytearray()
        while True:
            data = await ws.receive_bytes()
            if len(data) != 1024:
                await ws.close(1003, 'Expected PCM16 frame'); return
            count += 1
            if count <= 32:
                pcm.extend(data)
            if count == 4:
                await ws.send_json({'type': 'speech'})
            if count == 32:
                await ws.send_json({'type': 'listening'})
                buf = io.BytesIO()
                with wave.open(buf, 'wb') as w:
                    w.setnchannels(1); w.setsampwidth(2); w.setframerate(16000); w.writeframes(pcm)
                await ws.send_bytes(buf.getvalue())
                pcm.clear()
    except WebSocketDisconnect:
        pass

if __name__ == '__main__':
    import uvicorn
    p = argparse.ArgumentParser(); p.add_argument('--port', type=int, default=28003); a = p.parse_args()
    uvicorn.run(app, host='127.0.0.1', port=a.port)
