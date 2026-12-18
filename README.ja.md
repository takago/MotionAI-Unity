> [!IMPORTANT]
> この単独リポジトリの開発は終了し，SDKとデモは[MotionAI-DotNet](https://github.com/takago/MotionAI-DotNet)に移行しました．最新の配布物は[v0.3.0リリース](https://github.com/takago/MotionAI-DotNet/releases/tag/v0.3.0)を参照してください．以下は旧版の記録です．

# MotionAI-Unity

**自然言語・音声・AIによる自律動作でUnityのキャラクターを動かす．**

MotionAI-Unityは，[VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine) と連携するUnity 6向けオープンソースSDKです．MotionAI Unity Demoを使えばプログラミング不要で試せます．C# APIを使ったアプリケーション開発にも対応します．

[English](README.md) · [リリース](https://github.com/takago/MotionAI-Unity/releases) · [変更履歴](CHANGELOG.md) · [MITライセンス](LICENSE)

## 特徴

- **テキストからモーション生成**：自然言語の指示で身体動作を生成・再生します．
- **音声による操作**：マイクに話しかけてキャラクターを操作します（自動VAD・手動録音）．
- **AIによる自律動作**：姿勢認識・行動計画・次の動作の先読み生成により，継続的にキャラクターを動かします（実験的）．
- **姿勢条件付き生成**：現在の姿勢や直前の動作の終端姿勢を考慮して次のモーションを生成します．
- **Humanoid・VRM対応**：一般的なUnity HumanoidやUniVRMでインポートしたVRM 1.0に適用できます．クロスフェード，部位別再生，反復，移動方式に対応します．
- **VRMAツール**：読み込み・再生・保存・自然言語による動作説明，WAV音声からの生成，AnimationClip変換（実験的）．
- **MotionAI Unity Demo・C# API**：すぐに試せるEditor拡張と，開発者向けのランタイムコンポーネントを提供します．

## 必要な環境

- Unity 6（6000.0以降）のネイティブ3Dプロジェクトと，必要なボーンTransformが公開されたHumanoid（または実験的なテスト用人型生成機能）．
- Git URLから導入する場合はGit．Newtonsoft JSONはPackage Managerが依存パッケージとして導入します．
- AI機能には設定済みの[VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine) とモーション用APIキーが必要です．VRMAのローカル再生にはサーバ不要です．VRMを使用する場合は[UniVRM](https://github.com/vrm-c/UniVRM)を別途導入してください．

## クイックスタート

### 1．インストール

Unityで **Window → Package Management → Package Manager** を開き，**+ → Install package from git URL** を選択して以下を入力します（表示名はUnityのバージョンによって異なります）．

```text
https://github.com/takago/MotionAI-Unity.git#v0.4.7
```

ZIP版を使う場合は `Assets` の外に展開し，**Install package from disk** で `MotionAI-Unity/package.json` を指定します．展開先はそのまま残してください．

### 2．キャラクターの準備（Edit Mode）

**Window → MotionAI → MotionAI Unity Demo** を開きます．「モーション」タブの「テスト用人型を作成」（実験的）を押すか，HierarchyでHumanoidのAnimatorを選択し，「対象の変更・Tポーズ設定」から「Hierarchyの選択を使用」を押します．

既存モデルは正しいTポーズ（正面+Z，足元原点）にして「現在のTポーズを記録」を押し，シーンを保存（Ctrl+S）してください．必要なボーンTransformは公開した状態にします．

### 3．サーバなしで試験再生

Play Modeを開始し，「ファイル」タブで **「同梱テストモーションを読み込む」→「再生」** を押します．同梱ファイルを直接読み込めない場合はPackage ManagerからQuick Startサンプルをインポートし，「VRMAを開く…」で `test-wave.vrma` を指定してください．

### 4．AIサーバへの接続

[VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine) を別途準備します．Demoの「接続」タブでAPI Base URL（ローカルの場合は例として `http://127.0.0.1:28003`）とBearer tokenを設定し，「接続確認」「モデル一覧確認」を押します．管理者キーは不要です．Demoを使う場合はMotionPlayerのInspectorで接続先を設定する必要はありません．

リモートサーバではTLS検証を有効にしてください．信頼できる開発用サーバに限り，[TLSのトラブルシューティング](Documentation~/TROUBLESHOOTING.ja.md)を参照できます．接続確認やモデル一覧の成功だけでは生成の動作までは保証しません．

### 5．キャラクターを動かす

| 操作 | Demoでの手順（Play Mode） |
| --- | --- |
| テキスト | モーション → テキスト →「右手を振って」などと入力 →「生成して再生」 |
| 音声 | モーション → 音声 → マイク選択 → 自動（VAD）→「マイク入力を開始」→ 発話待ちになったら話す |
| 自律動作 | 自律動作 → 連続モーション認識を有効にする →「姿勢セッションを接続」→ モードを自律動作に設定し，行動指針を入力 →「自律モードを適用」 |

日本語生成にはEngine側のMotion LLMの設定が必要です．音声操作にはEngineの音声・ASR・LLM設定，自律動作には認識・Motion LLM・`behavior-v1` が必要です．自動音声入力と姿勢セッションにはWebSocket接続が必要です．手動指示や音声入力の開始で自律動作はOFFになります．詳細は[ユーザーガイド](Documentation~/USER-GUIDE.ja.md)を参照してください．

## ドキュメント

| 文書 | 内容 |
| --- | --- |
| [ユーザーガイド](Documentation~/USER-GUIDE.ja.md) | Demoの操作，音声，姿勢条件，自律動作 |
| [C# API](Documentation~/API.ja.md) | ランタイムの利用，共通接続設定，コード例 |
| [トラブルシューティング](Documentation~/TROUBLESHOOTING.ja.md) | TLS，マイク，姿勢ACK，モックサーバ |
| [アーキテクチャ](Documentation~/ARCHITECTURE.ja.md) | リターゲティング，再生，ストリーミング，通信仕様 |
| [対応範囲・制約・検証状況](Documentation~/LIMITATIONS.ja.md) | 対応機能，既知の制約，テスト状況 |
| [検証手順](Documentation~/VERIFICATION.md) | 再現可能なテスト手順 |

## 開発状況とライセンス

**技術検証版です．** v0.4.6までにユニティちゃん（Humanoid）での再生，リモート通信，音声操作，自律動作の大幅な改善を開発者の手動テストで確認しています．幅広い環境での互換性・長時間の安定性は今後の検証対象です．モデル重みやキャラクター素材は同梱しません．

開発：**TAKAGO LAB**．[MITライセンス](LICENSE)で公開しています．関連プロジェクト：[VRM-Motion-Engine](https://github.com/takago/VRM-Motion-Engine)，[FusionVRM](https://github.com/takago/FusionVRM)．
