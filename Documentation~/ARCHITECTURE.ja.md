# アーキテクチャと通信仕様

[README](../README.ja.md) · [English](ARCHITECTURE.md)

## 再生とブレンド

最初はAnimator Controllerを置き換えず，LateUpdateでHumanoidのTransformにモーションを重ねます．部位選択，重み，SLERPによるクロスフェード，Tポーズとの差分による加算を実装しました．既存AnimatorはNormalモードを使用し，他のスクリプトが同じボーンを後から書き換えないようにしてください．UniVRMの処理順序，SpringBone，Root Motionや他のIKとの共存は実機で確認が必要です．

この方式は初期検証を優先したもので，AnimationScriptPlayableを用いたランタイム統合はまだ実装していません．座位から立位への復帰などはAIの姿勢条件付き生成を使いますが，足の接地や自然な遷移を保証するものではありません．

SSEの途中チャンク再生は実験機能です．FusionVRM v0.43.0に合わせ，hipsの時刻と変位，tracksのXYZオイラー角を別々に読み込みます．再生開始前に形式不一致を検出した場合は完成VRMAに切り替え，開始後に異常を検出した場合は巻き戻さず停止します．完成VRMAには後処理による差があり，再生途中に完成ファイルへ置き換えません．連続生成は完成したVRMAを最大2本先読みする方式です．推論が遅い場合は前の姿勢で待ちます．

## Engine連携と通信仕様

生成・認識・VRMA再生，共通姿勢セッション，自律動作に対応します．初期の共通姿勢実装はEngine v0.14.6の提供ソース（コミット 8d26aba9f41916e88ff44ab58cb65827a91fe23f）と照合しました．

1. MotionAI Unity Demoで接続URLと通常のモーションキーを設定します．管理者キーは不要です．入力言語 `auto`，出力言語 `ja` が既定です．日本語生成にはEngine側でMotion LLMが設定済みであることが必要です．英語で試す場合は `en` を指定してください．旧Engineとの通信は未検証です．
2. Play Modeで対象を選び，必要ならTポーズを事前に記録します．「姿勢セッションを接続」を押すと22ボーンと取得可能な指・目・顎の現在姿勢を既定20 Hzで送ります．連続認識は初期OFFです．利用する場合は接続前にチェックしてください．接続先，モデル，認識設定を変える場合は切断して再接続します．
3. 「現在の姿勢から生成する」を有効にして生成すると，新鮮なACKがある場合に `session_id` を指定します．接続前やACKが古い場合は従来の明示姿勢を使います．現在姿勢を自動選択する生成では，セッション期限切れによるHTTP 409の場合に一度だけ明示姿勢に切り替えて再送します．明示的な開始姿勢では水平移動を除き，目標姿勢では水平成分を保持します．連続生成の先読みには先行クリップの予測終端姿勢を優先します．
4. 連続認識を有効にして接続し，Engineが `behavior-v1` を通知した場合，自律モードを適用できます．Recovery（立位復帰）またはAutonomous（自律行動）と行動指針を選択します．Engineが準備したVRMAを一回再生し，完了ACKを返します．`playing_id` を通知してEngine側の先読みを利用します．手動再生や停止は自律モードをOFFにします．行動の質と連続性はEngine側の推論や実際の姿勢に依存します．
5. 「音声ファイルからVRMAを生成」はWAVファイルをEngineのVoice APIに送ります．生成したVRMAを既存の再生・保存ボタンで扱います．マイク連続入力はモーションタブの音声モードで利用できます．映像キャプチャは未実装です．

セッションはキャラクターごとに独立します．座標は接続時のルート位置・方向を基準にし，腰の高さ0.9 mに正規化します．不足する任意ボーンは近傍から近似します．ユニフォームスケールの標準Humanoidを想定しており，回転軸・ルート移動・認識精度は実機検証が必要です．WebSocketはネイティブ環境向けでWebGLは対象外です．切断時には自動再接続しません．モーションの生成と認識用に通常のAPIキーだけを使用し，管理設定はEngineのWebUIで行ってください．

- [共通姿勢仕様](https://github.com/takago/VRM-Motion-Engine/blob/main/docs/pose-stream-v1.md)
- [自律モーション仕様](https://github.com/takago/VRM-Motion-Engine/blob/main/docs/behavior-v1.md)
- [REST API](https://github.com/takago/VRM-Motion-Engine/blob/main/docs/api.md)


## 姿勢通信

v0.4.6では姿勢取得・再生はUnityメインスレッドで行い，ネットワーク送受信とJSONのシリアライズ・解析をバックグラウンドへ分離しています．有界キューと最新フレーム・状態のメールボックスを用い，ACK受信時刻と姿勢取得時刻を別々に評価します．再生可能なモーションは新しいACKを短時間待機できます．詳細は[変更履歴](../CHANGELOG.md)と[トラブルシューティング](TROUBLESHOOTING.ja.md)を参照してください．

## 参考資料

- [VRM Animation仕様](https://github.com/vrm-c/vrm-specification/tree/master/specification/VRMC_vrm_animation-1.0)
- [UniVRM](https://github.com/vrm-c/UniVRM)
- [Unity HumanPoseHandler](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/HumanPoseHandler.html)

詳細なVRMAの対応形式・キャッシュ・移動方式は[英語版アーキテクチャ](ARCHITECTURE.md)も参照してください．
