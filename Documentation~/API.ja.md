# ランタイム C# API

[README](../README.ja.md) · [English](API.md)

`MotionPlayer` をInspectorで参照させ，Unityメインスレッドから利用します．

```csharp
await player.GenerateAndPlayAsync("Wave your right hand", 4, 4);
// 生成が終了した時点でTaskは完了します．再生終了はPlaybackFinishedイベントです．
player.PlayVrma(bytes, repeat: true);
await player.ReturnToIdleAsync();
var description = await player.DescribeLastAsync();
player.Stop();
```

連続生成の `StartContinuousAsync()` はStopまたはエラーまで継続するTaskです．キャンセル例外と通信例外を処理してください．現在姿勢からの生成は `fromCurrentPose: true` を指定できます．

## 単独実行・ビルド用接続

Studioでは「接続」タブだけで設定します．MotionPlayerのInspectorの接続欄は単独実行・ビルド用の折りたたみに移動しました．Studioの接続先はシーンの設定を変更しません．ビルド用には任意で `Assets/Resources/MotionAI/Connection.asset` に共通URLを保存できます．TLS検証はONで保存し，APIキーはコピーしません．実行時は `SetApiKey` または `MOTION_API_KEY` を使います．共通設定がない場合は従来の個別設定が有効です．Studioの操作時はStudio設定が優先されます．

## 音声API

開発者向けには `VoiceInput.ListenAsync`，`VoiceInput.RecordAsync`，`MotionApiClient.PrepareVoiceAsync`，`VoicePlan` を追加しました．Play Modeのメインスレッドで呼び出し，終了時にキャンセルしてください．模擬サーバは [`Tools/mock_voice_server.py`](../Tools/mock_voice_server.py) を参照してください．


詳しいC#サンプルは[英語版APIガイド](API.md)を参照してください．生成のTask完了と再生終了は異なります．APIキーは実行時に安全な経路で渡し，公開ビルドに特権キーを埋め込まないでください．
