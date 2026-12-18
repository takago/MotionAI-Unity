# Changelog

## v0.4.7

- Rename the Editor demo to MotionAI Unity Demo. Preserve package, Editor class, metadata GUIDs and stored preferences.

## 0.4.6 — Pose ACK timing and autonomous transport

- Run pose WebSocket send/receive and JSON serialization/parsing on background workers. Unity capture and playback remain on the main thread; use bounded queues and latest-frame/state mailboxes.
- Separate ACK receipt age, acknowledged sample age and local capture age. Default receipt timeout 1.25 s, independent sample/capture safety limits retained.
- Briefly defer an otherwise eligible behavior motion for a fresh ACK (default 0.75 s); cancel on mode/revision changes, busy player or timeout. Report deferred/recovered counts and last rejection ages.
- Studio exposes persistent recognition window/hop and ACK timing controls; reconnect to apply. Existing recognition defaults unchanged. Voice, TLS transport, Engine protocol unchanged.

## 0.4.5 — Autonomous diagnostics and pose cadence

- Show Engine stage, reason, elapsed time, pose ACK freshness, motion accept/finish/reject counts and timing metrics in Studio; copy diagnostics without including connection credentials. Warn about manual commands ending autonomy and Hold Last Pose.
- Schedule pose sampling against a fixed cadence without backfilling samples; distinguish internal behavior playback stops from manual stops. Preserve Engine freshness checks and protocol. No Engine, microphone or TLS changes. Unity tests pending.

## 0.4.4 — Clarify connection ownership and microphone capture

- Hide standalone connection fields behind an explicit Inspector foldout; Studio uses one project preference and a nonserialized connection snapshot. Optional runtime profile shares a URL across players in builds without copying credentials or insecure TLS settings. Legacy fields remain available.
- Capture at Unity audio output rate by default (selectable 16/44.1/48 kHz), read behind the write head, show RMS, peak and write position, warn on pause/focus, add local five-second recording with explicit WAV export. No Engine, WebSocket, AEC or OS-specific changes. Unity hardware tests pending.

## 0.4.3 — Decouple microphone capture and voice transport

- Capture on the Unity thread; serialize network writes on an independent async worker with bounded FIFO and send timeout. Discard microphone startup samples before regular polling; improve peak visibility and capture/queue diagnostics.
- Add a local-only microphone test without Engine or avatar; never persist or send its audio. No Engine, TLS or AEC changes. Unity tests pending.

## 0.4.2 — WebSocket TLS workaround and remembered target

- Explicit development-only WSS opt-out now uses a socket-local SslStream and validated HTTP upgrade, then the .NET WebSocket framing API. Verified TLS still uses ClientWebSocket. No global policy changes, no native dependency and no Engine changes. Actual Unity TLS behavior remains to be tested.
- Voice and pose share the same connection factory; add independent ready-message checks to Connection without requiring a microphone or avatar.
- Remember the Edit Mode target using GlobalObjectId for saved scenes, with a session-only hierarchy fallback for unsaved objects. Restore on Play Mode changes and scene opening; do not silently choose another character when the saved one is absent. Save the scene to persist its identity across Editor restarts. Runtime-only selections are not persisted.

## 0.4.1 — Unified pose conditioning

- One project preference for text, microphone, file generation and Studio continuous generation; enabled by default, visible beside the generation controls. The first upgrade initializes this new preference to ON.
- Continuous generation uses the existing preceding-clip endpoint when enabled; disabling the preference also disables Studio queue conditioning. Runtime C# API defaults remain unchanged.
- File generation without a calibrated target warns and remains unconditioned. No microphone transport, echo cancellation or Engine changes. Unity verification pending.

## 0.4.0 — Microphone motion commands

- Add microphone selection, input meter, automatic Engine VAD over authenticated PCM WebSocket, and manual WAV recording over REST.
- Prepare voice commands on Engine, display transcript and motion prompt, then generate and play using the existing player; ignore non-motion speech.
- Keep listening during generation with a bounded FIFO (3 waiting utterances); new generated motion replaces current playback. Cancel pending work on stop, target loss or window/Play Mode exit.
- Persist microphone preferences, reuse existing TLS policy and add explicit REST alternative for runtimes lacking per-socket TLS control. No Engine changes. Unity tests pending.

## 0.3.0 — Studio redesign

- Separate Motion, Files, Behavior and Connection tasks; keep a fixed playback/status footer with Stop / cancel.
- Add guided target setup, Play Mode controls, example prompts, collapsible advanced controls and direct scene-component playback settings.
- Add bundled test motion loading, explicit file selection and temporary Editor-session VRMA recovery across domain reloads.
- Retain project settings, security defaults, all prior API workflows and runtime code. Unity compilation and GUI verification pending.

## 0.2.7 — Playback target setup

- Show playback prerequisites and the last operation beside generation controls; distinguish missing target, disabled component, missing T-pose, Edit Mode and an outstanding operation.
- Create and select the synthetic test humanoid directly in Studio in Edit Mode; find a selected or unique scene MotionPlayer and recover a missing target on mode changes. Never choose arbitrarily between multiple targets.
- Unity Editor compilation and playback of this revision still require verification.

## 0.2.6 — TLS diagnostics and request deadlines

- Add default-on TLS verification in Studio and MotionPlayer, with explicit development-only opt-out, warning, per-project persistence and reset when the server origin changes.
- Apply opt-out per HTTPS request (REST and SSE) and per WSS socket when supported by the runtime; never modify global certificate policy.
- Use paced request polling, a monotonic deadline, and an Editor update watchdog for connection diagnostics; show transport errors without an HTTP status.
- Unity compilation, TLS interoperability and Edit Mode timing remain to be verified.

## 0.2.5 — Inline connection feedback

- Display connection/model checks immediately below their buttons: pending, healthy, partial, failed or cancelled. Show request URL, expandable copyable details and local cancellation.
- Distinguish healthy Engine from degraded/unavailable backends or a reachable model listing; do not claim authentication or generation has been verified. Clear results when connection settings change. Use a 30-second timeout per diagnostic request.
- Unity compilation and visual verification remain pending.

## 0.2.4 — Studio settings and connection diagnostics

- Persist Studio settings per project using EditorPrefs, and retain tokens during the Editor session using SessionState. Optional unencrypted token persistence requires explicit confirmation; clearing the saved token disables persistence.
- Normalize pasted Engine endpoint URLs, preserve ports and proxy prefixes, show the resolved base URL and include HTTP method/URL in connection errors.
- Fall back from missing `/health` (404/405) to `/v1/models`, with a separate model-list check and explicit scope warning.
- Add URL normalization and diagnostics regression tests. Unity compilation and live testing remain pending.

## 0.2.3 — Unity package import fix

- Remove legacy `optionalUnityReferences` from the test assembly definition to avoid duplicate TestRunner references; retain explicit NUnit, TestRunner and Newtonsoft.Json references.
- Add TAKAGO LAB author metadata and documentation, changelog and license links.
- Unity recompilation and runtime verification are pending.

## 0.2.2 — FusionVRM 0.43.0 source review

- Match ARDY split SSE `hips` / `tracks` data and absolute key times; validate metadata, frame order, skeleton consistency and final frame count before progressive completion.
- Reject malformed chunks transactionally; do not rewind on a mid-playback failure. Update the mock and add Unity EditMode regression tests.
- Preserve current blend weight on interrupted transitions, use smoothstep stop fade, wait for final crossfade before completion, and handle late queue exhaustion.
- Align missing torso/toe position synthesis with FusionVRM and flatten world-space root deltas.
- FusionVRM source tests passed (11); Unity C# compilation/playback and live Engine remain unverified.

## 0.2.1 — Engine 0.14.6 source review

- Review against supplied Engine commit `8d26aba9f41916e88ff44ab58cb65827a91fe23f`.
- Check ACK sender timestamp/sequence, negotiate prefetch, ignore old behavior status, require reconnect after avatar/calibration changes.
- Send 22-body explicit constraints, omit initial horizontal displacement, include available optional bones in live frames.
- Retry one stale-session HTTP 409 for automatic current-pose generation; parse Engine error envelopes; add waypoints forwarding and voice target pose.
- Engine pose/behavior tests: 50 passed; Unity client execution remains unverified.

## 0.2.0 — Engine integration technical preview

- Rename upstream references to VRM-Motion-Engine.
- Add language, output_language, session_id, public defaults/models, voice file REST.
- Add native shared pose WebSocket, optional live captions, experimental behavior-v1 and playing_id prefetch support.
- Preserve explicit 20-bone conditioning and VRMA workflows; exclude live session from cache.
- Add Studio controls and contract tests; Unity/real Engine verification pending.


## 0.1.0 — technical preview
- REST/SSE generation and file recognition client with cancellation.
- Partial VRMA 1.0 body motion codec, T-pose calibration and FK retargeting.
- Runtime overlay playback, queue/loop/continuous generation, masks, crossfade, additive blending and translation modes.
- Experimental progressive single-motion playback and pose conditioning.
- Motion Studio, target-specific transform clip export, experimental clip sampling and synthetic sample.
- EditMode tests and local mock server. Unity compilation and real model/server verification pending.
