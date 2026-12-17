# Scope, limitations and validation

[README](../README.md) · [日本語](LIMITATIONS.ja.md)

## Supported scope

Unity 6 native Editor/Player with exposed Humanoid transforms; VRM 1.0 can be imported with separately installed UniVRM. A configured VRM-Motion-Engine is required for AI functions. Neither model weights nor avatar assets are bundled.

## Known limits

- Runtime uses a LateUpdate transform overlay, not a Playables graph. No built-in IK, foot contact locking, collision/navigation integration, root rotation, facial expression or gaze playback. Root Motion handles horizontal translation only.
- VRMA supports the implemented body channels and LINEAR/STEP tracks; sparse accessors, CUBICSPLINE, matrix nodes and non-unit source scale are unsupported. Canonical export does not include fingers. `.anim` export is target-specific Transform curves; reverse conversion is experimental.
- Progressive SSE playback, autonomous behavior and procedural test humanoid creation are experimental. No guarantee of seamless transitions or physical correctness. Native WebSockets only; WebGL is out of scope. No automatic pose-session reconnection, video capture or SDK-level AEC/speaker identification.
- Never embed privileged keys or disable certificate verification in public builds. AI requests are sent to your configured Engine.

## Validation status (v0.4.6)

Manual developer testing reported successful installation and playback on Unity-chan (Humanoid), remote HTTPS/WSS communication, local microphone recording, voice-driven motion and substantially improved autonomous behavior in v0.4.6. This is a development preview, not a cross-platform compatibility guarantee. The full EditMode suite, broad avatar/UniVRM compatibility, build targets and long-running stability have not been established by those reports. See [Verification checklist](VERIFICATION.md) for further testing and [authoring checks](AUTHORING-CHECKS.md) for historical source-level checks.

Unity, Newtonsoft JSON, UniVRM and separately installed character assets have their own licenses.
