# MotionAI-Unity 0.4.6

An MIT-licensed **technical preview** Unity 6 package for [VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine). Generate and recognize human body motions over HTTP, load VRMA at runtime, and apply them to calibrated Unity Humanoid skeletons (including imported VRM 1.0 avatars). No Unity CLI, LLM, or model weights are bundled. [日本語](README.ja.md).

**Status:** Source implementation, synthetic test fixture and mock server are provided. Unity compilation, Editor/Play Mode tests, live GPU server interoperability, and visual quality are not verified in the authoring environment. Do not treat this as a production-ready release.

## Install

1. Create/open a Unity 6 LTS 3D project. Extract the ZIP outside the project's `Assets` directory. Keep the extracted package directory in place.
2. Window > Package Management > Package Manager > `+` > Install package from disk (wording may vary). Select `MotionAI-Unity/package.json`. Newtonsoft JSON is the sole declared dependency.
3. For an imported model, select its **Humanoid Animator** GameObject. For a VRM 1.0 model, install UniVRM separately and import the model. For a model-free test, try GameObject > MotionAI > Create test humanoid (experimental procedural AvatarBuilder fixture; use a real Humanoid if Unity rejects it).
4. Open Window > MotionAI > Motion Studio. Use the Motion tab to create a test character or select an imported Humanoid. For an imported character, select it in Hierarchy, open Target setup / T-pose, and use the selected character. Capture a genuine T-pose in Edit Mode, facing Unity +Z, root at the feet; save the scene. Avoid optimized hierarchies hiding required transforms.
5. Click Enter Play Mode in the Motion tab. In Files, click Load bundled test motion and Play. No AI server is needed. If the installed package excludes Samples~, import Quick Start and use Open VRMA instead.
6. In Connection, set the API base URL and Bearer token, then check connection and models. Return to Motion, enter a prompt and click Generate and play. TLS verification is on by default; the development-only opt-out is under Security settings. Remote HTTP is off by default. Use only restricted tokens and never embed privileged credentials in a public application.

For a deterministic server mock: run `python3 Tools/mock_server.py --port 28003` from the package directory (Python standard library only; stop any existing service on that port or choose another port). It returns a synthetic two-second animation, SSE and a dummy description, not AI inference. The mock listens on localhost only.

## Runtime C#

Attach `HumanoidRig` and `MotionPlayer` to the Animator GameObject. Capture the rig once in T-pose in Edit Mode. Call SDK methods from Unity's main thread. Generation tasks finish when generation has completed, not after playback. Handle cancellation and exceptions; call Stop before unloading or when interrupting. Each player has its own queue and cancellation state.

```csharp
using MotionAI;
using UnityEngine;

public class Example : MonoBehaviour
{
    public MotionPlayer player;
    async void Start()
    {
        try
        {
            // SetApiKey is optional if MOTION_API_KEY is in the environment.
            // player.SetApiKey(runtimeCredential);
            await player.GenerateAndPlayAsync("Wave your right hand", 4, 4);
        }
        catch (System.OperationCanceledException) { }
        catch (System.Exception e) { Debug.LogException(e); }
    }
}
```

`PlayVrma(bytes, repeat: true)` plays a completed file repeatedly. `GenerateQueueAsync(requests)` generates sequential instructions with a two-item prefetch queue. `StartContinuousAsync(prompt, duration, steps)` produces successive files until Stop (observe/await the returned task). `ReturnToIdleAsync()` asks for a relaxed standing motion conditioned on the currently sampled pose. `DescribeLastAsync()` posts the most recently **generated or loaded** completed VRMA (which may be ahead of the active clip during prefetch). `DescribeCurrentPoseAsync()` sends a one-second static canonical VRMA. `GenerationRequest` supports explicit initial/target poses, seeded generation, segments, continuous and low_latency options. Engine 0.12+ can translate multilingual prompts server-side when its Motion LLM is configured. No translation LLM is included in this package.

## Architecture and design decisions

- Independent GLB/VRMA codec, SSE parser, API client, normalized pose representation, rig calibration, playback queue and editor UI. UniVRM is optional for importing VRM models, not a hard dependency. The player applies humanoid bone transforms, not VRM expression/look-at animation.
- `HumanoidRig` uses calibrated rest local/global rotations to translate VRMA rotations through normalized T-pose coordinates. VRMA 1.0 uses reverse-X handedness conversion (matching UniVRM 1.0). Translation is scaled by hip height. Source non-unit scale, matrix nodes, sparse accessors, CUBICSPLINE, expressions and gaze are unsupported. Export uses canonical 20-bone body skeleton; finger channels are not exported.
- Runtime uses a **LateUpdate transform overlay**, not an AnimationScriptPlayable graph. It restores prior unmodified base pose in Update and overlays on the newly evaluated Animator in LateUpdate. Use Animator Normal update mode; avoid other scripts writing the same bones after the player. Unity Animator/UniVRM ordering, spring bone updates, different avatar proportions and optional bones need real validation. Existing Animator Controller is not replaced. The overlay requires exposed transforms. This approach is deliberately limited until Playables integration has been validated.
- Crossfade: SLERP between layer poses (default 0.3 s); separate blend weight; body masks; additive rotation relative to captured rest pose (not an authored additive animation reference). Stop fades back to the base pose. HoldLastPose defaults true. Queue prefetch can pause at the end if inference is slower than playback. No guaranteed seamless motion or physically correct transitions.
- In Place removes horizontal hips displacement; Root Motion applies horizontal delta to character root; External Control publishes world-space delta for a game controller. Vertical hip offset is retained. Root rotation, collision/nav integration, foot IK and contact locking are not implemented; disable competing Animator root motion when using SDK Root Motion. Uniform-scale character roots are recommended.
- SSE completed-file playback is the safe default. With `useSse` and `progressivePlayback`, provisional joint-track chunks are played as they arrive. If input is late, the cursor holds the last available frame; final VRMA is stored but is not substituted into an already-playing stream (postprocessing may change it). Unsupported chunk format falls back to final VRMA only before progressive playback starts; malformed or incomplete chunks after playback starts abort without rewinding. Continuous generation currently prefetches completed VRMAs; progressive chunk playback is for single non-loop generation. The split `hips`/`tracks` schema is aligned with supplied FusionVRM 0.43.0 source; live Engine/Unity integration is unverified.
- Editor Studio can generate, open, save, recognize, play/loop, generate continuously and export .anim. Preview is in Play Mode (no embedded edit-mode viewport). `.anim` export is target-specific **Transform curves**, not portable Mecanim muscle curves; clip-to-VRMA uses a temporary clone and Playables sampling, experimental. Try on a simple avatar first; do not convert arbitrary objects with edit-mode side effects.
- Optional seeded disk cache (128 MiB soft limit). No credentials serialized; do not share a cache directory among untrusted users. Byte arrays and queued motion data are in memory. Cache is disabled by default. Avoid repeated unlimited generation on a shared GPU without permission.

## Tests and limits

See [Verification checklist](Documentation~/VERIFICATION.md). To enable package EditMode tests, add `"testables": ["jp.takago.motionai"]` to the Unity project's `Packages/manifest.json` (merge with existing entries), install Unity Test Framework if necessary, then Window > General > Test Runner > EditMode. Test files include codec round trip, SSE fragmented UTF-8, quaternion blending, masks, condition payload and input validation. They have not been run under Unity here. The mock and GLB fixture are independently checked with Python.

## Upstream references

- [VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine), [text-to-vrma](https://github.com/takago/text-to-vrma)
- [VRMA specification](https://github.com/vrm-c/vrm-specification/tree/master/specification/VRMC_vrm_animation-1.0) and its pose data compatibility note
- [UniVRM](https://github.com/vrm-c/UniVRM), [Unity HumanPoseHandler](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/HumanPoseHandler.html)

No upstream AI models, character assets or third-party source code are redistributed. Unity's Newtonsoft JSON dependency and any separately installed UniVRM/model have their own licenses. Confirm institutional ownership/publication requirements before publishing. The initial license holder attribution is provisional.

## Engine integration (0.2.1 technical preview)

Reviewed against VRM-Motion-Engine 0.14.6 source, commit 8d26aba9f41916e88ff44ab58cb65827a91fe23f. Adds optional language/output_language, authenticated defaults/models, voice-file generation, and a native shared-pose WebSocket component. In Play Mode, configure the ordinary motion token, then connect shared pose from Studio. Recognition is opt-in before connecting. Reconnect when changing model, connection or recognition settings. Default frame rate is 20 Hz; frames contain the 22 required named bones plus available optional finger/eye/jaw bones, normalized positions and rest-relative rotations. Positions use the connection's root origin and orientation; optional missing joints are approximated. Coordinate/rig quality is unverified. A fresh acknowledged session can condition single-shot generation; otherwise use an explicit pose. Prefetch uses the preceding clip endpoint. For automatic current-pose conditioning only, a stale-session HTTP 409 triggers one retry with an explicit local pose. Explicit conditions send all 22 body bones and omit horizontal offset by default; target poses preserve horizontal offset. No live-session cache.

With recognition enabled and `behavior-v1` advertised, select Recovery or Autonomous and apply a policy. Manual playback/stop disables behavior. The client reports busy, current motion ID, revision and completion ACK. The Engine handles planning, checkpoints and prefetch; the Unity client does not guarantee seamless behavior or physical correctness. Disconnect/reconnect explicitly on errors; no automatic reconnection. Native WebSockets only (not WebGL). Audio-file generation is supported through REST; live microphone is supported in Play Mode (see below). Video capture and Engine admin UI are not implemented. Engine-side Motion LLM is required for translation/autonomous behavior. No administrator key is needed.

See [pose protocol](https://github.com/takago/VRM-Motion-Engine/blob/main/docs/pose-stream-v1.md), [behavior protocol](https://github.com/takago/VRM-Motion-Engine/blob/main/docs/behavior-v1.md) and [REST API](https://github.com/takago/VRM-Motion-Engine/blob/main/docs/api.md). Unity compilation, real Engine requests, WebSocket interoperation and visual retargeting remain unverified.


## Studio settings and connectivity (0.2.4)

Studio settings are automatically saved per project in EditorPrefs. Tokens survive assembly reloads within the Editor session using SessionState. To retain a token across Editor restarts, explicitly enable the unencrypted remember option; use only a restricted token. Clear saved token removes the entered and stored token. A blank token falls back to `MOTION_API_KEY`.

The API Base URL accepts an explicit port, proxy prefix, `/v1`, or known full Engine endpoint. The resolved URL is displayed; HTTP errors include the method and URL. Connection check falls back from `/health` on 404/405 to `/v1/models`. A successful model listing does not establish that Engine-specific routes work.

In 0.2.5, connection and model-list results appear immediately below the check buttons. Expand Response / error details to inspect or copy the response. A reachable model listing or degraded health is a warning; healthy Engine status does not prove authentication or generation. Each diagnostic request has a 30-second timeout and can be cancelled locally. Changing the URL, token or LAN HTTP setting clears the previous result.

### TLS diagnostics (0.2.6)

TLS verification is enabled by default and the Studio setting is saved per project. Changing the server origin resets verification to enabled. The opt-out affects only this client’s HTTPS requests (including SSE) and WSS connections. Starting in 0.4.2, opted-out WSS uses a dedicated SslStream with a local callback, a validated HTTP upgrade and the managed WebSocket framing API. Verified WSS still uses ClientWebSocket. If Unity still rejects the certificate, use a trusted CA; this workaround is not yet verified in Unity. Reconnect existing pose sessions after changing settings. Runtime code can set `MotionPlayer.verifyTlsCertificate` or `MotionApiClient.VerifyTlsCertificate`. Never disable verification in a public build. Check connection uses a 30-second request deadline and an Editor watchdog (35 seconds per endpoint).

## Studio 0.4.4

- **Motion:** character setup, Play Mode, sample prompts, duration, Generate and play, continuous generation. Advanced generation and playback settings are collapsible.
- **Files:** bundled or local VRMA, latest generated motion, play/loop/save, recognition, text/audio generation without playback, experimental AnimationClip conversion. The last selected motion is temporarily kept in the project's Temp directory for Editor-session domain reloads; use Save VRMA for durable storage.
- **Behavior:** shared pose connection, live recognition, recovery/autonomous modes; experimental. Enable recognition before connecting for autonomous behavior.
- **Connection:** URL, token, optional security settings, check results and Engine defaults.
- The fixed footer displays operation name, elapsed time, playback progress, buffering and queue count. Stop / cancel is available on all tabs. Per-project EditorPrefs settings and token policies remain unchanged. Character playback settings are serialized on the scene component in Edit Mode; Play Mode changes are temporary.
- Unity compilation, docking, theme rendering and live behavior of this redesign are pending user verification.

## Microphone control (0.4.0)

1. In **Motion**, select a calibrated character and enter Play Mode. Select **Voice**.
2. Select a microphone (or System default). In **Auto (VAD)**, click Start microphone, wait for Listening, then speak. Engine performs VAD and returns completed WAV utterances. The client calls `/v1/motions/voice/prepare` and, only for motion commands, `/v1/motions/generations` using the returned English prompt and duration. Speech and motion command are displayed separately.
3. Continue speaking while a motion is generated or playing. One job runs at a time, up to three utterances wait in FIFO order; new utterances are dropped if full. A completed new motion replaces playback through the existing crossfade. This is not immediate generation preemption. Current-pose conditioning defaults to ON; SSE settings are inherited.
4. Stop microphone / cancel (or the fixed footer) stops listening, cancels local requests and clears pending commands. Server inference may not stop immediately. Closing Studio or exiting Play Mode requests cancellation.
5. If WSS is unavailable (including Unity runtimes where the TLS workaround still fails), use **Manual (REST)**: Start recording, speak, Finish recording and generate. It records up to 30 seconds and sends a WAV via HTTPS; no WebSocket/VAD.

Engine requires the existing configured voice feature (`VOICE_ENABLED=1`, ASR/LLM settings) and WSS proxy support for Auto. Unity sends mono 16 kHz signed little-endian PCM in 512-sample binary frames after `ready`, with Bearer header auth and initial `threshold` JSON. The Engine owns preroll/VAD parameters; SDK does not duplicate VAD or ASR. Microphone preferences are per project; audio is not saved to disk by this client. No speaker identification or echo cancellation; use headphones where needed. TLS verification is ON by default and disabling it can expose audio/token to interception. No Engine code changes. Native Unity 6 compilation, microphone hardware, WSS TLS interoperability and actual playback remain unverified.

Runtime building blocks: `VoiceInput.ListenAsync`, `VoiceInput.RecordAsync`, `MotionApiClient.PrepareVoiceAsync`, `VoicePlan`, and `MotionPlayer.GenerateAndPlayAsync` with an optional cancellation token. Call on Unity's main thread in Play Mode and provide cancellation on component teardown. For synthetic protocol testing, see `Tools/mock_voice_server.py` and `Documentation~/VERIFICATION.md`.

### Shared pose conditioning (0.4.1)

Studio exposes one project-wide “Generate from current pose” checkbox beside the text, microphone and file-generation controls, enabled by default on first upgrade. It also controls continuous generation, which uses the previous clip endpoint for prefetch. File generation without a calibrated target warns and proceeds unconditioned. Existing runtime C# API defaults are unchanged. No SDK echo cancellation is implemented; the microphone device may provide its own OS-level processing.

### Remembered target and WebSocket diagnostics (0.4.2)

Select the playback target in Edit Mode and save the scene (Ctrl+S). Studio restores the same saved scene component across Play Mode changes and Editor restarts. Unsaved objects have a session-only fallback. If the scene is not loaded, open it or choose another target. Play Mode-only selections do not overwrite the saved Edit Mode target. In Connection, use Check voice WebSocket and Check pose WebSocket to verify `ready` independently of microphone or character. The checks do not generate motions. TLS OFF is development only; install a valid certificate for production.

### Microphone and transport diagnostics (0.4.3)

In Play Mode, Motion → Voice → Test microphone (local only) checks the device without sending audio, saving a recording, or requiring an Engine connection or a character. Inspect the capture duration, peak level and device; try an explicitly named microphone if the default is silent. Stop the local test before Auto (VAD). Capture remains on Unity's main thread; a dedicated async worker sends ordered 32 ms PCM frames. Inspect sent and waiting counts. The bounded 128-frame queue fails explicitly on sustained backpressure; a send deadline is 3 seconds. Unity runtime verification is pending.

### Connection ownership and microphone troubleshooting (0.4.4)

For Studio use, configure only Connection. The MotionPlayer Inspector hides standalone connection fields in a foldout. Studio binds its project preferences to each controlled player without changing scene connection fields. For script/build use, optionally create a shared runtime profile from Connection; it saves a URL to `Assets/Resources/MotionAI/Connection.asset`, with TLS verification ON and no token. Supply the token via `SetApiKey` or `MOTION_API_KEY`. Without a profile the legacy player fields still work; enable the standalone override to use those fields even with a profile. Studio operations take precedence for their target until the binding is cleared or the player is disabled.

In Play Mode, select an explicitly named microphone in Motion → Voice, use Auto capture rate (Unity audio output rate), then Test microphone (local only). If silent, try 48000 / 44100 / 16000 Hz. Inspect elapsed samples, write position, peak and RMS; a moving cursor with silent samples is different from a stalled microphone. Keep Unity focused or enable Run In Background, ensure Unity Audio is enabled, and do not pause Play Mode. The new five-second local recording can be explicitly saved as a 16 kHz mono WAV; no audio is sent or written unless you choose Save. This does not play audio through speakers. Native microphone behavior is not verified here.

Autonomous pose settings (v0.4.6): default recognition window 4 s, hop 2 s, ACK receipt timeout 1.25 s, and fresh-ACK wait 0.75 s. Change in the Behavior tab before connecting (reconnect to apply). Diagnostic `pose_ack_age` now measures time since ACK receipt; `acknowledged_pose_age` measures time since the acknowledged sample was captured.
