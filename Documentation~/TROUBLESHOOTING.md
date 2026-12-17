# Troubleshooting

[README](../README.md) · [日本語](TROUBLESHOOTING.ja.md)

## Connection and credentials

Studio settings are automatically saved per project in EditorPrefs. Tokens survive assembly reloads within the Editor session using SessionState. To retain a token across Editor restarts, explicitly enable the unencrypted remember option; use only a restricted token. Clear saved token removes the entered and stored token. A blank token falls back to `MOTION_API_KEY`.

The API Base URL accepts an explicit port, proxy prefix, `/v1`, or known full Engine endpoint. The resolved URL is displayed; HTTP errors include the method and URL. Connection check falls back from `/health` on 404/405 to `/v1/models`. A successful model listing does not establish that Engine-specific routes work.

Connection and model-list results appear immediately below the check buttons. Expand Response / error details to inspect or copy the response. A reachable model listing or degraded health is a warning; healthy Engine status does not prove authentication or generation. Each diagnostic request has a 30-second timeout and can be cancelled locally. Changing the URL, token or LAN HTTP setting clears the previous result.

### TLS diagnostics

TLS verification is enabled by default and the Studio setting is saved per project. Changing the server origin resets verification to enabled. The opt-out affects only this client’s HTTPS requests (including SSE) and WSS connections. Starting in 0.4.2, opted-out WSS uses a dedicated SslStream with a local callback, a validated HTTP upgrade and the managed WebSocket framing API. Verified WSS still uses ClientWebSocket. If Unity still rejects the certificate, use a trusted CA. Reconnect existing pose sessions after changing settings. Runtime code can set `MotionPlayer.verifyTlsCertificate` or `MotionApiClient.VerifyTlsCertificate`. Never disable verification in a public build. Check connection uses a 30-second request deadline and an Editor watchdog (35 seconds per endpoint).

Select the playback target in Edit Mode and save the scene (Ctrl+S). Studio restores the same saved scene component across Play Mode changes and Editor restarts. Unsaved objects have a session-only fallback. If the scene is not loaded, open it or choose another target. Play Mode-only selections do not overwrite the saved Edit Mode target. In Connection, use Check voice WebSocket and Check pose WebSocket to verify `ready` independently of microphone or character. The checks do not generate motions. TLS OFF is development only; install a valid certificate for production.

## Microphone and transport diagnostics

In Play Mode, Motion → Voice → Test microphone (local only) checks the device without sending audio, saving a recording, or requiring an Engine connection or a character. Inspect the capture duration, peak level and device; try an explicitly named microphone if the default is silent. Stop the local test before Auto (VAD). Capture remains on Unity's main thread; a dedicated async worker sends ordered 32 ms PCM frames. Inspect sent and waiting counts. The bounded 128-frame queue fails explicitly on sustained backpressure; a send deadline is 3 seconds.

In Play Mode, select an explicitly named microphone in Motion → Voice, use Auto capture rate (Unity audio output rate), then Test microphone (local only). If silent, try 48000 / 44100 / 16000 Hz. Inspect elapsed samples, write position, peak and RMS; a moving cursor with silent samples is different from a stalled microphone. Keep Unity focused or enable Run In Background, ensure Unity Audio is enabled, and do not pause Play Mode. The new five-second local recording can be explicitly saved as a 16 kHz mono WAV; no audio is sent to Engine; the WAV is written only if you choose Save. This does not play audio through speakers.


## Autonomous behavior stops or waits

In Behavior, copy the diagnostic information while the issue is occurring. Check the stage, detail, accepted/finished/rejected counts and the Engine metrics separately. A short inference time does not exclude pose transport delays. `pose_ack_stale` indicates that the freshness checks prevented playback. In v0.4.6, `pose_ack_age` measures ACK receipt age, `acknowledged_pose_age` measures sample age, and `pose_ack_transit` measures capture-to-ACK time. `deferred` and `recovered` count short ACK waits and successful recoveries. Inspect rejection ages and the latest error before changing timeouts. Reconnect to apply the new settings; use defaults first (window 4 s, hop 2 s, ACK timeout 1.25 s, wait 0.75 s). Independent capture/sample safety checks still apply. If the session disconnects, reconnect manually.

## Offline mock and reporting

For a deterministic server mock: run `python3 Tools/mock_server.py --port 28003` from the package directory (Python standard library only; stop any existing service on that port or choose another port). It returns a synthetic two-second animation, SSE and a dummy description, not AI inference. The mock listens on localhost only.


Run the [verification checklist](VERIFICATION.md) for reproducible tests. Include Unity/OS/Engine versions, Console errors and copied diagnostics, but never include credentials or private recordings.
