# MotionAI Studio user guide

[README](../README.md) · [日本語](USER-GUIDE.ja.md)

## Character setup and playback

Install the package using the [README quick start](../README.md#quick-start).

1. Place a Humanoid Animator in the scene, or use GameObject → MotionAI → Create test humanoid (experimental). Install UniVRM separately for VRM 1.0 avatars.
2. In Studio, choose the target under Target setup / T-pose. Capture a genuine T-pose in Edit Mode, facing +Z with the root at its feet. Keep required transforms exposed.
3. Enter Play Mode; load the bundled or a local VRMA in Files, then click Play.

Select the target in Edit Mode and save the scene (Ctrl+S). The saved target is restored across Play Mode transitions and Editor restarts when its scene is loaded. Unsaved targets have a session-only fallback. Play Mode-only selections do not overwrite the saved Edit Mode target.

## Studio tabs

- **Motion:** character setup, Play Mode, sample prompts, duration, Generate and play, continuous generation. Advanced generation and playback settings are collapsible.
- **Files:** bundled or local VRMA, latest generated motion, play/loop/save, recognition, text/audio generation without playback, experimental AnimationClip conversion. The last selected motion is temporarily kept in the project's Temp directory for Editor-session domain reloads; use Save VRMA for durable storage.
- **Behavior:** shared pose connection, live recognition, recovery/autonomous modes; experimental. Enable recognition before connecting for autonomous behavior.
- **Connection:** URL, token, optional security settings, check results and Engine defaults.
- The fixed footer displays operation name, elapsed time, playback progress, buffering and queue count. Stop / cancel is available on all tabs. Per-project EditorPrefs settings and token policies remain unchanged. Character playback settings are serialized on the scene component in Edit Mode; Play Mode changes are temporary.

## Microphone control

1. In **Motion**, select a calibrated character and enter Play Mode. Select **Voice**.
2. Select a microphone (or System default). In **Auto (VAD)**, click Start microphone, wait for Listening, then speak. Engine performs VAD and returns completed WAV utterances. The client calls `/v1/motions/voice/prepare` and, only for motion commands, `/v1/motions/generations` using the returned English prompt and duration. Speech and motion command are displayed separately.
3. Continue speaking while a motion is generated or playing. One job runs at a time, up to three utterances wait in FIFO order; new utterances are dropped if full. A completed new motion replaces playback through the existing crossfade. This is not immediate generation preemption. Current-pose conditioning defaults to ON; SSE settings are inherited.
4. Stop microphone / cancel (or the fixed footer) stops listening, cancels local requests and clears pending commands. Server inference may not stop immediately. Closing Studio or exiting Play Mode requests cancellation.
5. If WSS is unavailable (including Unity runtimes where the TLS workaround still fails), use **Manual (REST)**: Start recording, speak, Finish recording and generate. It records up to 30 seconds and sends a WAV via HTTPS; no WebSocket/VAD.

Engine requires the existing configured voice feature (`VOICE_ENABLED=1`, ASR/LLM settings) and WSS proxy support for Auto. Unity sends mono 16 kHz signed little-endian PCM in 512-sample binary frames after `ready`, with Bearer header auth and initial `threshold` JSON. The Engine owns preroll/VAD parameters; SDK does not duplicate VAD or ASR. Microphone preferences are per project; audio is not automatically saved to disk; local test WAV export requires explicit action. No speaker identification or echo cancellation; use headphones where needed. TLS verification is ON by default and disabling it can expose audio/token to interception. No Engine code changes.

## Current-pose conditioning

Studio exposes one project-wide “Generate from current pose” checkbox beside the text, microphone and file-generation controls, enabled by default on first upgrade. It also controls continuous generation, which uses the previous clip endpoint for prefetch. File generation without a calibrated target warns and proceeds unconditioned. Existing runtime C# API defaults are unchanged. No SDK echo cancellation is implemented; the microphone device may provide its own OS-level processing.

## Live recognition and autonomous behavior (experimental)

1. In Play Mode, select a calibrated target. In Behavior, enable **Enable live motion recognition** before connecting.
2. Click **Connect pose session** and wait for a fresh pose acknowledgement. The Engine must support `behavior-v1` and have its recognition and Motion LLM backends configured.
3. Select **Autonomous** (or **Recovery** for standing recovery), enter a behavior policy, and click **Apply behavior**. For example: `Keep dancing happily.`
4. Keep Hold Last Pose enabled for transitions. Manual motion commands, starting voice input, and Stop turn autonomy off. Reapply the mode to resume. Disconnect explicitly when finished.

Autonomous pose settings (v0.4.6): default recognition window 4 s, hop 2 s, ACK receipt timeout 1.25 s, and fresh-ACK wait 0.75 s. Change in the Behavior tab before connecting (reconnect to apply). Diagnostic `pose_ack_age` now measures time since ACK receipt; `acknowledged_pose_age` measures time since the acknowledged sample was captured.


For connection setup and diagnostic procedures, see [Troubleshooting](TROUBLESHOOTING.md). For underlying protocols, see [Architecture](ARCHITECTURE.md).
