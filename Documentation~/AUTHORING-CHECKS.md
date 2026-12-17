# Authoring checks (0.2.2)

Sources: supplied VRM-Motion-Engine 0.14.6 (`8d26aba9f41916e88ff44ab58cb65827a91fe23f`) and FusionVRM 0.43.0 (`87a4f61c3f4c719a8e3e5ddc091ea371eb2d1546`).

- Reviewed FusionVRM `renderer/motion_stream.js`, `pose_wire.js`, `pose_transition.js`, `avatar.js`, and `src/fusionvrm/motion/stream.py`, `pose_session.py`.
- FusionVRM: `node --test tests/test_pose_wire390.mjs tests/test_pose_transition.mjs tests/test_pose_hold.mjs` — 11 passed. These are upstream JavaScript tests, not Unity tests.
- Engine source tests from 0.2.1: 50 passed (not rerun here). The Engine ZIP has empty backend submodule directories.
- Updated split-format mock; Python integration check validates SSE structure and final GLB. No C# HTTP request is executed by that check.
- Unity compiler, EditMode/PlayMode, live HTTP/WebSocket integration, playback, IK and blend quality: NOT RUN. FusionVRM's full three.js streaming test requires npm dependencies not present here.

Implementation differences: Unity uses a continuous absolute-time pose buffer instead of a mixer clip per chunk; root displacement is applied incrementally, with a fixed session coordinate basis; Stop fades back to the base Animator rather than retaining a held pose indefinitely. UniVRM update ordering, avatar axes and T-pose must be checked in Unity. Playables and foot IK remain unimplemented.
