> [!IMPORTANT]
> This standalone repository is no longer actively developed. Its SDK and demo have moved to [MotionAI-DotNet](https://github.com/takago/MotionAI-DotNet). See the [v0.3.0 release](https://github.com/takago/MotionAI-DotNet/releases/tag/v0.3.0) for current packages and demos. The original documentation below is retained for historical reference.

# MotionAI-Unity

**Control Unity characters with text, voice and AI-driven autonomous motion.**

MotionAI-Unity is an open-source Unity 6 SDK for [VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine). Use MotionAI Unity Demo without writing code, or integrate the runtime C# API into your own application.

[日本語](README.ja.md) · [Releases](https://github.com/takago/MotionAI-Unity/releases) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE)

## Features

- **Text-to-motion:** generate and play body motion from natural-language instructions.
- **Voice-to-motion:** control characters with a microphone (automatic VAD or manual recording).
- **Autonomous motion:** let AI recognize poses, plan actions and prefetch successive motions (experimental).
- **Pose-conditioned generation:** start new motions from the current character pose or a preceding clip's endpoint.
- **Humanoid and VRM:** calibrated Unity Humanoid retargeting, including VRM 1.0 avatars imported with UniVRM. Crossfade, body masks, looping and movement options.
- **VRMA tools:** load, play, save and describe VRMA; generate from WAV audio; experimental AnimationClip conversion.
- **MotionAI Unity Demo and C# API:** an Editor UI for immediate use, plus reusable runtime components for developers.

## Requirements

- Unity 6 (6000.0 or later), a native 3D project and an exposed Humanoid rig (or the experimental built-in test humanoid).
- Git for Git URL installation. Unity Package Manager installs the declared Newtonsoft JSON dependency.
- A configured [VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine) and its motion API token for AI features. Local VRMA playback needs no server. Install [UniVRM](https://github.com/vrm-c/UniVRM) separately if using VRM avatars.

## Quick start

### 1. Install the package

Open **Window → Package Management → Package Manager**. Click **+ → Install package from git URL** (wording may vary), then paste:

```text
https://github.com/takago/MotionAI-Unity.git#v0.4.7
```

Alternatively, extract the release ZIP outside `Assets`, select **Install package from disk**, and open `MotionAI-Unity/package.json`. Keep that directory in place.

### 2. Set up a character (Edit Mode)

Open **Window → MotionAI → MotionAI Unity Demo**. In the **Motion** tab, click **Create test character** (experimental), or select an existing Humanoid Animator in the Hierarchy and click **Use selected character** under **Target setup / T-pose**.

For an imported character, put it in a genuine T-pose facing +Z with the root at its feet, click **Capture T-pose**, and save the scene (Ctrl+S). Keep the required bone transforms exposed.

### 3. Play a sample without an AI server

Enter Play Mode. In **Files**, click **Load bundled test motion → Play**. If the bundled file is unavailable, import the package's **Quick Start** sample and use **Open VRMA…** to load `test-wave.vrma`.

### 4. Connect to the AI server

Set up [VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine) separately. In Demo's **Connection** tab, enter its API Base URL (for example `http://127.0.0.1:28003` for a local Engine) and Bearer token, then click **Check connection** and **Check models**. No administrator key is required. Demo users do not need to configure the MotionPlayer Inspector connection fields.

Keep TLS verification enabled for remote servers. For a trusted development server only, see [TLS troubleshooting](Documentation~/TROUBLESHOOTING.md#tls-diagnostics). A health or model check alone does not prove generation works.

### 5. Control your character

| Mode | How to start in Demo (Play Mode) |
| --- | --- |
| Text | Motion → Text → enter `Wave your right hand` → **Generate and play**. |
| Voice | Motion → Voice → select microphone → Auto (VAD) → **Start microphone** → speak after Listening. |
| Autonomous | Behavior → enable live motion recognition → **Connect pose session** → select Autonomous, enter a policy such as `Keep dancing happily` → **Apply behavior**. |

Voice needs Engine voice/ASR/LLM configuration; autonomous behavior needs recognition, Motion LLM and `behavior-v1`. Auto voice and pose sessions need WebSocket support. Manual commands or starting voice input turn autonomy off. See the [user guide](Documentation~/USER-GUIDE.md) for more options.

## Documentation

| Guide | Contents |
| --- | --- |
| [User guide](Documentation~/USER-GUIDE.md) | Demo, voice, pose conditioning and autonomous behavior |
| [C# API](Documentation~/API.md) | Runtime scripting, connection profiles and samples |
| [Troubleshooting](Documentation~/TROUBLESHOOTING.md) | TLS, microphones, pose ACKs and mock server |
| [Architecture](Documentation~/ARCHITECTURE.md) | Retargeting, playback, streaming and protocols |
| [Limitations and validation](Documentation~/LIMITATIONS.md) | Supported scope, known limits and test status |
| [Verification checklist](Documentation~/VERIFICATION.md) | Reproducible tests |

## Project status and license

**Technical preview.** Manual developer testing through v0.4.6 has demonstrated Unity-chan Humanoid playback, remote connectivity, voice commands and improved autonomous motion. Broader compatibility and long-running stability still need validation. No model weights or character assets are bundled.

Developed by **TAKAGO LAB**. Licensed under the [MIT License](LICENSE). See also [VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine) and [FusionVRM](https://github.com/takago/FusionVRM).
