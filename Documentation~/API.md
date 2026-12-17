# Runtime C# API

[README](../README.md) · [日本語](API.ja.md)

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

## Standalone connection

For Studio use, configure only Connection. The MotionPlayer Inspector hides standalone connection fields in a foldout. Studio binds its project preferences to each controlled player without changing scene connection fields. For script/build use, optionally create a shared runtime profile from Connection; it saves a URL to `Assets/Resources/MotionAI/Connection.asset`, with TLS verification ON and no token. Supply the token via `SetApiKey` or `MOTION_API_KEY`. Without a profile the legacy player fields still work; enable the standalone override to use those fields even with a profile. Studio operations take precedence for their target until the binding is cleared or the player is disabled.

## Voice API

Runtime building blocks: `VoiceInput.ListenAsync`, `VoiceInput.RecordAsync`, `MotionApiClient.PrepareVoiceAsync`, `VoicePlan`, and `MotionPlayer.GenerateAndPlayAsync` with an optional cancellation token. Call on Unity's main thread in Play Mode and provide cancellation on component teardown. For synthetic protocol testing, see [`Tools/mock_voice_server.py`](../Tools/mock_voice_server.py) and `VERIFICATION.md`.
