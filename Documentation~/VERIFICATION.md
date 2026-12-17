# Verification checklist / 動作確認

Unity 6 is the target; no CLI is needed. These are test procedures, not passed-test claims. See [current validation status](LIMITATIONS.md#validation-status-v046) for reported manual results.

To enable package EditMode tests, merge `"testables": ["jp.takago.motionai"]` into the project's `Packages/manifest.json`, install Unity Test Framework if needed, and open Window → General → Test Runner → EditMode. The package includes codec, SSE, blending, masks, pose conditioning and input-validation tests.

| Step | Procedure | Acceptance criteria |
|---|---|---|
| 1 | Install from disk | Unity Console has no compiler/import errors. |
| 2 | Run EditMode Test Runner | All MotionAI.Tests tests pass. |
| 3 | Use a real Humanoid or generated test avatar; capture genuine T-pose | Calibration succeeds; correct rig and hip height. |
| 4 | Open test-wave.vrma; play, loop, stop | Right arm moves, opposite arm remains mostly still, no inverted axes or cumulative drift. |
| 5 | Use local mock; check health, generate, recognize | 2-second motion; dummy recognition; no credentials persisted. |
| 6 | Enable SSE, then progressive | Completed motion available; no frame rewind in normal stream, hold during delay; stop cancels. |
| 7 | Switch between two differently posed motions; weight 0, .5, 1 | Smooth short transitions; no persistent override after Stop. |
| 8 | Assign walking Animator; select UpperBody | Lower-body motion remains active. Verify additive separately. |
| 9 | Real VRM 1.0 imported with UniVRM | Rotation direction, expression/spring bones and update ordering visually checked. |
| 10 | Live VRM-Motion-Engine server | Authenticated health, real generation, SSE, recognition, pose constraints; test English prompt first. |
| 11 | Continuous generation on two characters | Independent state; prefetch bounded; cancellations and failures visible; no root drift in InPlace. |
| 12 | InPlace / RootMotion / ExternalControl | XZ movement follows selected mode; no duplicated Animator root motion. |
| 13 | Editor .anim export and clip-to-VRMA | Confirm on target avatar; compare sampled rotations. Generic transform clip is not a muscle clip. |
| 14 | Sitting, getting up, falling, walking turns | Record visual defects and foot slide; no physical correctness guarantee. |

Collect Unity version, OS, UniVRM version, API server revision (if known), Console error text, test result and relevant short screen recording. Do not include API keys. For a first report, steps 1–5 are sufficient.

Known limits: no compiled/tested Unity binary in this distribution, no Playables runtime integration, IK, portable Humanoid muscle-curve exporter, embedded edit-mode viewport, facial expressions/gaze, or legacy VRMA recognition WebSocket. Long duration/large data performance is not characterized. Direct FK overlay is intentionally used for the initial validation; do not assume all humanoid rigs or Animator settings work.

## Engine integration

- Connect shared pose with recognition OFF; inspect Engine for fresh pose_ready; generate with fromCurrentPose. Confirm session_id is accepted; for automatic current-pose conditioning confirm stale-session HTTP 409 retries once with explicit local pose. Verify old ACKs are not considered fresh.
- Reconnect with recognition ON, play a wave, confirm caption in ja (requires Motion LLM). Move avatar with RootMotion, verify normalized positions and no double translation.
- Enable Autonomous with a short policy; verify behavior_motion/ACK, playing_id and revision. Interrupt manually; ensure old revision is not played. Test Recovery from a seated position; verify posture checkpoints on Engine.
- Disconnect during generation/playback; confirm no new autonomous motion and no unhandled exceptions. Test two avatars independently.
- Generate from a short WAV file using the normal motion key. Test explicit English and Japanese inputs with a configured Engine.
- Native platform only; WebGL, video capture and Playables remain out of scope.

## 0.2.2 regression checks

Use corrected mock SSE, enable progressive mode and verify no restart between chunks. Verify that invalid chunks after playback starts stop without restarting from frame zero. Interrupt an initial fade with another motion; verify weight does not jump. Try a clip shorter than crossfade duration and confirm completion only after fade. Confirm tilted character roots cannot accumulate vertical displacement from horizontal locomotion.

## 0.2.6 TLS and timeout checks (not yet run in Unity)

- With a valid CA chain and verification ON, check health and models, then REST/SSE generation and WSS pose.
- With a self-signed certificate on a trusted test endpoint, verify ON fails; opt out explicitly and check REST/SSE. Check WSS separately; unsupported per-socket callback must report an error.
- Re-enable verification, reconnect the pose session and confirm invalid certificates fail again. Change origin and verify the checkbox resets to ON. Restart Editor to check project preference persistence.
- Test unreachable endpoint in Edit Mode: result appears inline, native request timeout or 35-second watchdog per endpoint, no busy-spin. Test cancel and subsequent retry.

## 0.4.0 voice checks (Unity tests not yet executed)

- In Play Mode select Voice, choose a microphone, test Manual (REST) with the mock or configured Engine. Confirm level, transcript, command, playback and stop. Silence/non-motion response must not generate.
- Auto: connect with valid TLS; confirm `ready`, listening/speech, returned WAV and a generated motion. Speak again during playback and generation. Confirm FIFO cap, no concurrent generation, no old job after cancellation.
- Test input at 16/44.1/48 kHz and stereo; microphone unavailable, permission denied, stop while connecting, stop while generating, exit Play Mode, close Studio, unplug device, change target after stop.
- Self-signed certificate: per-socket TLS support may be absent even when REST succeeds. Verify explicit failure and switch to Manual (REST); do not change global TLS settings.
- Local mock: `python -m pip install fastapi uvicorn python-multipart websockets` then `python Tools/mock_voice_server.py` (local only, synthetic voice/VRMA, no AI). Use `http://127.0.0.1:28003` with no token. Auto emits one artificial utterance after receiving 32 correct PCM frames. Manual works with the same mock; it returns a fixed command for any valid WAV.

## 0.4.1 shared conditioning (Unity verification pending)

- Upgrade from 0.4.0; confirm the new checkbox defaults ON and is visible in text, voice and file controls. Change it in one view, switch views and restart Editor; confirm the same saved value.
- Generate from text and microphone with the setting ON/OFF; inspect Engine requests for session_id or initial pose only when enabled. Continuous prefetch should use the previous endpoint only when enabled. File generation without calibration should warn and still work.
- Confirm existing runtime C# call defaults are unchanged. No AEC changes.

## 0.4.2 (Unity verification pending)

- Select one of two calibrated scene MotionPlayers in Edit Mode. Save the scene. Enter/exit Play Mode using both Unity toolbar and Studio; verify same target, even if Hierarchy selects a different object. Repeat with domain reload disabled and after reopening Studio/Editor. Test unsaved scene within same session, and unloaded/deleted target (no silent substitution).
- Use Connection tab: check voice and pose WebSockets with trusted TLS ON; expect ready. Self-signed/untrusted development server: TLS ON must reject; explicitly turn OFF and repeat; expect ready using SslStream. Check HTTPS remains unchanged. Switch origin and ensure TLS resets ON.
- Test cancel/timeout, wrong key, upgrade rejection, auto voice and actual pose/autonomous motion on the same endpoint. No global TLS callback should be changed. No microphone or avatar is required for ready diagnostics.
- RFC upgrade validator unit tests are included but not executed in this environment. Unity compilation, TLS interoperability, scene persistence and playback require real Editor testing.

## 0.4.3 (Unity verification pending)

- In Play Mode, choose a named mic and run local-only test without server access; check increasing capture duration and nonzero peak while speaking; stop/restart and verify cleanup. Repeat for default device, silent input, pause, unplug and Play Mode exit.
- Auto VAD: check capture duration, sent frames (~31.25/s at steady state), low backlog, speech/listening and playback. Test slow server and disconnect: queue stays bounded and timeout/error appears instead of freezing the input meter. Check that manual REST still works.
- Added bounded FIFO order, capacity and cancellation NUnit test; not run in this environment.

## 0.4.4 (Unity verification pending)

- In Inspector, verify connection fields are collapsed; Studio-generated requests use the Studio URL and leave serialized fields unchanged. Test shared runtime profile, explicit local override and environment key; verify no secret copied and profile TLS defaults to ON.
- Test local mic monitor and five-second WAV capture without server, at Auto / 16 / 44.1 / 48 kHz, including ring wrap and pause/focus. Verify actual sample rate, advancing cursor, nonzero RMS, WAV contents and no audio egress. Test both voice modes after the local test. Unity tests include rate selection, ring safety and connection precedence.

## 0.4.6 (Unity verification pending)

- Start a fresh pose session; enable autonomous mode with window 4 s / hop 2 s and default ACK settings. Compare accepted/rejected, deferred/recovered, receipt age, sample age and transit time with 0.4.5 over several minutes. Diagnostic pose_ack_age now means receipt age.
- Delay ACKs while a motion arrives; confirm one pending motion plays only when fresh before the wait expires, otherwise one rejection. Stop/change revision/manual motion/disconnect during wait; no deferred playback afterward. Freeze/pause Unity; stale data must not keep the Engine alive. Check reconnect and both TLS modes.
- Change recognition window/hop and reconnect; validate .2 <= hop <= window <= 9.8. Test voice, text, pose conditioning and target persistence unchanged.
- Added NUnit tests for separate freshness clocks and bounded pending decision. Unity compile and actual Editor/network behavior require real Editor verification.
