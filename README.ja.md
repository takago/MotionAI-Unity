# MotionAI-Unity v0.4.0

[VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine) を Unity 6 から利用するためのオープンソースSDK（技術検証版）です．Unity CLIは不要です．VRMと一般的なHumanoidの骨格を共通の処理で扱います．[English](README.md)

**重要：** Unity Editorでのコンパイル，実機での動作およびサーバとの接続は未検証です．特にブレンド，リターゲティング，UniVRMとの共存は最優先の検証対象です．

## インストールと最初の動作確認

1. ZIPを展開し，Unity 6 LTSで3Dプロジェクトを開きます．展開したパッケージは `Assets` の外に置いてください．
2. Window → Package Management → Package Manager → `+` → Install package from disk を選び，展開先の `MotionAI-Unity/package.json` を指定します．
3. Humanoidとして設定したAnimator付きモデルをシーンに配置します．VRM 1.0を利用する場合はUniVRMを別途導入してください．モデルを持っていない場合は GameObject → MotionAI → Create test humanoid を試してください（簡易人型モデル生成は実験的で，失敗した場合は通常のHumanoidを使用）．
4. Window → MotionAI → Motion Studio を開き，「モーション」タブでテスト用人型を作成するか，インポートしたHumanoidをHierarchyで選択します．後者では「対象の変更・Tポーズ設定」からHierarchyの選択を使用し，Edit Modeで正しいTポーズ（正面+Z，足元原点）を記録してシーンを保存します．
5. 「Play Modeを開始」を押し，「ファイル」タブで同梱テストモーションを読み込んで再生します．AIサーバは不要です．Samples~が利用できない場合はQuick Startをインポートして「VRMAを開く」で指定してください．
6. 「接続」タブでAPI Base URLとBearer tokenを設定し，接続・モデル一覧を確認します．「モーション」タブで指示を入力して生成・再生します．TLS検証は既定で有効です．開発用の無効化設定は「通信・セキュリティ設定」にあります．

## モックサーバによる確認

```bash
cd MotionAI-Unity
python3 Tools/mock_server.py --port 28003
```

ポート28003が既に使われていれば別のポートを指定します．モックはlocalhost限定で，固定の2秒間のVRMAとSSE，固定の説明文を返します．AI推論は行いません．Unity側でAPI URLを同じポートに設定してください．

## 初版の機能

| 項目 | 状態 |
|---|---|
| VRMA生成・認識REST，Bearer認証 | 実装，実サーバ未検証 |
| SSE受信・完成VRMA復元 | 実装，実サーバ未検証 |
| SSE途中チャンク再生 | 実験的，既定OFF，単発のみ |
| VRMA 1.0読み込み・20ボーン書き出し | 部分実装（LINEAR/STEP，スケールなし，表情・視線・指出力なし） |
| Tポーズ基準Humanoidリターゲティング | 実装，実機未検証 |
| 単発・反復・キュー・連続生成 | 実装，実機未検証 |
| クロスフェード・部位別・加算 | 実験的，既存Animatorの上にLateUpdateで適用 |
| 姿勢条件付き生成 | 22ボーン・腰変位を送信，遷移品質未検証 |
| In Place・Root Motion・External Control | 水平移動のみのRoot Motion，腰上下動は保持 |
| 複数キャラクター | コンポーネントごとに独立した状態・キュー |
| MotionAI Studio | Editor拡張，プレビューはPlay Mode |
| AnimationClip保存・VRMA変換 | 対象モデル専用Transformカーブ，逆変換は実験的 |
| キャッシュ | シード指定時のみディスク保存可能（既定OFF） |
| IK・足滑り抑制・Playablesでのランタイム統合 | 未実装（次の検証段階） |

## C# API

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

## ブレンドの設計

最初はAnimator Controllerを置き換えず，LateUpdateでHumanoidのTransformにモーションを重ねます．部位選択，重み，SLERPによるクロスフェード，Tポーズとの差分による加算を実装しました．既存AnimatorはNormalモードを使用し，他のスクリプトが同じボーンを後から書き換えないようにしてください．UniVRMの処理順序，SpringBone，Root Motionや他のIKとの共存は実機で確認が必要です．

この方式は初期検証を優先したもので，前に議論したAnimationScriptPlayableを用いたランタイム統合はまだ実装していません．座位から立位への復帰などはAIの姿勢条件付き生成を使いますが，足の接地や自然な遷移を保証するものではありません．

SSEの途中チャンク再生は実験機能です．v0.2.3ではFusionVRM v0.43.0に合わせ，hipsの時刻と変位，tracksのXYZオイラー角を別々に読み込みます．再生開始前に形式不一致を検出した場合は完成VRMAに切り替え，開始後に異常を検出した場合は巻き戻さず停止します．完成VRMAには後処理による差があり，再生途中に完成ファイルへ置き換えません．連続生成は完成したVRMAを最大2本先読みする方式です．推論が遅い場合は前の姿勢で待ちます．

## テスト

[検証手順](Documentation~/VERIFICATION.md)を参照してください．Unityプロジェクトの `Packages/manifest.json` に `"testables": ["jp.takago.motionai"]` を追記（既存の設定にマージ）し，Test Frameworkを導入してTest RunnerのEditModeを実行します．本環境ではUnityがないためC#のコンパイルとテスト実行は行っていません．

MITライセンス案です．AIモデル，VRMキャラクター，Unity本体，UniVRMは同梱していません．公開前に大学の成果物の取り扱いと著作権表示をご確認ください．

## VRM-Motion-Engine v0.14系への対応（v0.2.1）

旧APIの生成・認識・VRMA再生機能を維持し，共通姿勢セッションと自律動作のクライアントを追加しました．Engine v0.14.6の提供ソース（コミット 8d26aba9f41916e88ff44ab58cb65827a91fe23f）と照合した技術検証版です．Unityのコンパイルや実機接続は未確認です．

1. MotionAI Studioで接続URLと通常のモーションキーを設定します．管理者キーは不要です．入力言語 `auto`，出力言語 `ja` が既定です．日本語生成にはEngine側でMotion LLMが設定済みであることが必要です．英語で試す場合は `en` を指定してください．旧Engineとの通信は未検証です．
2. Play Modeで対象を選び，必要ならTポーズを事前に記録します．「姿勢セッション接続」を押すと22ボーンと取得可能な指・目・顎の現在姿勢を既定20 Hzで送ります．連続認識は初期OFFです．利用する場合は接続前にチェックしてください．接続先，モデル，認識設定を変える場合は切断して再接続します．
3. 「現在の姿勢を条件にする」を有効にして生成すると，新鮮なACKがある場合に `session_id` を指定します．接続前やACKが古い場合は従来の明示姿勢を使います．現在姿勢を自動選択する生成では，セッション期限切れによるHTTP 409の場合に一度だけ明示姿勢に切り替えて再送します．明示的な開始姿勢では水平移動を除き，目標姿勢では水平成分を保持します．連続生成の先読みには先行クリップの予測終端姿勢を優先します．
4. 連続認識を有効にして接続し，Engineが `behavior-v1` を通知した場合，自律モードを適用できます．Recovery（立位復帰）またはAutonomous（自律行動）と行動指針を選択します．Engineが準備したVRMAを一回再生し，完了ACKを返します．`playing_id` を通知してEngine側の先読みを利用します．手動再生や停止は自律モードをOFFにします．行動の質と連続性はEngine側の推論や実際の姿勢に依存します．
5. 「音声ファイルからVRMAを生成」はWAVファイルをEngineのVoice APIに送ります．生成したVRMAを既存の再生・保存ボタンで扱います．マイク連続入力はモーションタブの音声モードで利用できます．映像キャプチャは未実装です．

セッションはキャラクターごとに独立します．座標は接続時のルート位置・方向を基準にし，腰の高さ0.9 mに正規化します．不足する任意ボーンは近傍から近似します．ユニフォームスケールの標準Humanoidを想定しており，回転軸・ルート移動・認識精度は実機検証が必要です．WebSocketはネイティブ環境向けでWebGLは対象外です．切断時には自動再接続しません．モーションの生成と認識用に通常のAPIキーだけを使用し，管理設定はEngineのWebUIで行ってください．

- [共通姿勢仕様](https://github.com/takago/VRM-Motion-Engine/blob/main/docs/pose-stream-v1.md)
- [自律モーション仕様](https://github.com/takago/VRM-Motion-Engine/blob/main/docs/behavior-v1.md)
- [REST API](https://github.com/takago/VRM-Motion-Engine/blob/main/docs/api.md)


## Studio設定の保存と接続確認（0.2.4）

API Base URL，プロンプト，言語，時間，Steps，SSEなどの設定はプロジェクト単位でEditorPrefsへ自動保存します．キーは既定でEditorの起動中のみ保持し，Play Modeの切替や再コンパイルをまたいで利用できます．再起動後も保持したい場合は「Editor再起動後もキーを保存（暗号化なし）」を有効にしてください．キーはOSのローカル設定に平文保存されるため，権限を限定したキーのみを使用してください．「保存キーを消去」で入力値と保存値を削除できます．空欄時は環境変数 `MOTION_API_KEY` を参照します．

API Base URLにはポート付きURLや `/v1/motions/generations` まで含むURLも入力できます．既知の末尾パスを除去して実際のベースURLを表示します．接続確認で `/health` が404/405の場合は `/v1/models` を確認します．モデル一覧の成功はGatewayへの接続を確認するものであり，Engine固有APIの動作を保証しません．HTTPエラーにはアクセス先を表示します．

v0.2.5では接続確認とモデル一覧確認の結果をボタンの直下に表示します．「応答・エラー詳細」を開くと応答を確認・コピーできます．モデル一覧のみの成功やバックエンドの異常は警告表示となります．正常なヘルスチェックでも認証・生成は未確認です．確認通信は1リクエスト30秒でタイムアウトし，その場で中断できます．URL・キー・LAN HTTP設定を変えると以前の結果を消去します．

### TLS証明書と接続確認（0.2.6）

「TLS証明書を検証する」は既定でONです．信頼できる開発用サーバに限り，確認ダイアログを経てOFFにできます．設定はプロジェクトごとに保存し，接続先オリジンを変更するとONに戻ります．REST・SSEのHTTPS通信と，ランタイムが個別の証明書コールバックに対応するWSS通信に適用します．非対応のWSSではエラーを表示しますので，信頼できるCA証明書を導入してください．既存の姿勢セッションには再接続が必要です．無効化中はサーバの真正性が確認できず，APIキーの漏えいリスクがあります．開発・診断後はONに戻してください．接続確認は1リクエスト30秒，Editor側の監視は1接続先35秒です．

## Studio 0.4.0の操作

- **モーション**：対象設定，Play Mode開始，指示文の例，動作時間，単発・連続生成．詳細設定は折りたたみ式です．
- **ファイル**：同梱・外部VRMA，最新生成モーション，再生・反復・保存，認識，テキスト・音声生成，AnimationClip変換．選択中のVRMAはEditorの同一セッション内のドメイン再読み込みに備えてプロジェクトのTempに一時保存します．永続保存には「VRMAを保存」を使用してください．
- **自律動作**：姿勢セッション，連続認識，立位復帰・自律動作（実験的）．自律動作では連続認識を有効にして接続します．
- **接続**：URL，キー，通信設定，接続結果，Engine標準設定．
- 下部の固定ステータス欄に処理名，経過時間，再生進捗，バッファ待ち，待ち行列数を表示し，どのタブでも停止・中断できます．既存のプロジェクト別設定を引き継ぎます．再生設定はEdit Modeでシーンを保存すると保持され，Play Mode中の変更は一時的です．
- Unityでのコンパイル・描画・ドッキング・実機動作は未検証です．

## マイクによる音声操作（0.4.0）

1. 「モーション」タブでTポーズ記録済みの対象を選び，Play Modeを開始し，「音声」に切り替えます．
2. マイクを選択し，「自動（VAD）」で「マイク入力を開始」を押します．「発話を待っています…」になったら「右手を振って」などと話します．Engineが発話の終端を検出し，認識文と動作指示を返します．動作指示ではない発話は生成しません．
3. 生成中・再生中も次の指示を受け付けます．処理中1件と待機3件までを順番に処理し，超過分は破棄します．新しい動作が完成した時点で既存のクロスフェードを使って再生を切り替えます（生成途中の即時割り込みではありません）．現在姿勢を条件にする設定は既定ONです．SSEの設定は共通です．
4. 「マイク停止・中断」または固定ステータスの「停止・中断」で録音・待機指示・クライアントの通信を停止します．Engine側の実行中推論が即時停止するとは限りません．
5. WebSocketのTLS設定非対応などで自動モードが使えない場合は「手動（REST）」を選び，「録音開始」→ 発話 →「録音終了・生成」を押してください．最大30秒を録音し，RESTのみで処理します．手動モードではVADを使用しません．

Engine側は既存の音声設定（`VOICE_ENABLED=1`，ASR・LLM設定）が必要です．自動モードではWebSocketをプロキシで許可してください．Unityは16kHz・モノラル・PCM16の512サンプルを送信し，EngineがVAD・プリロールを担当します．クライアントの音声はディスクに保存しません．マイク設定はプロジェクトごとに保存します．話者識別やエコーキャンセルはないため，必要に応じてヘッドホンを使用してください．TLS検証OFFは開発用であり，音声やキーの漏えいリスクがあります．Engine本体は変更不要です．Unityのコンパイル・マイク実機・WSS TLS・再生は未検証です．

開発者向けには `VoiceInput.ListenAsync`，`VoiceInput.RecordAsync`，`MotionApiClient.PrepareVoiceAsync`，`VoicePlan` を追加しました．Play Modeのメインスレッドで呼び出し，終了時にキャンセルしてください．模擬サーバは `Tools/mock_voice_server.py` を参照してください．
