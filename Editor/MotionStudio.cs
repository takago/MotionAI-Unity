using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Newtonsoft.Json.Linq;

namespace MotionAI.Editor
{
    public sealed class MotionStudio:EditorWindow
    {
        [SerializeField] MotionPlayer player;[SerializeField] AnimationClip clip;string inputLanguage="auto",outputLanguage="ja",policy="";bool liveRecognition;BehaviorMode behaviorMode;string url="http://127.0.0.1:28003",prompt="Wave your right hand and then lower it",status="Ready",description="";float duration=4;int steps=4;bool sse,progressive,lan,fromPose;byte[] vrma;CancellationTokenSource cancel;Vector2 scroll;bool japanese,rememberKey,verifyTls=true;[NonSerialized] string key="";
        enum ConnectionState { Idle, Connecting, Success, Warning, Failure, Cancelled }
        ConnectionState connectionState;
        string connectionSummary="",connectionDetails="",connectionTarget="";
        bool showConnectionDetails;
        double connectionDeadline;
        Vector2 connectionScroll;
        const string DefaultUrl="http://127.0.0.1:28003";
        string Pref(string name)=>"jp.takago.motionai.studio."+Application.dataPath+"."+name;
        void LoadSettings()
        {
            url=EditorPrefs.GetString(Pref("url"),DefaultUrl);prompt=EditorPrefs.GetString(Pref("prompt"),"Wave your right hand and then lower it");
            inputLanguage=EditorPrefs.GetString(Pref("inputLanguage"),"auto");outputLanguage=EditorPrefs.GetString(Pref("outputLanguage"),"ja");policy=EditorPrefs.GetString(Pref("policy"),"");
            duration=Mathf.Clamp(EditorPrefs.GetFloat(Pref("duration"),4),.2f,60);steps=Mathf.Clamp(EditorPrefs.GetInt(Pref("steps"),4),1,10);
            sse=EditorPrefs.GetBool(Pref("sse"),false);progressive=EditorPrefs.GetBool(Pref("progressive"),false);lan=EditorPrefs.GetBool(Pref("lan"),false);fromPose=EditorPrefs.GetBool(Pref("fromPose"),false);japanese=EditorPrefs.GetBool(Pref("japanese"),false);liveRecognition=EditorPrefs.GetBool(Pref("liveRecognition"),false);
            behaviorMode=(BehaviorMode)EditorPrefs.GetInt(Pref("behaviorMode"),0);if(!Enum.IsDefined(typeof(BehaviorMode),behaviorMode))behaviorMode=BehaviorMode.Off;
            rememberKey=EditorPrefs.GetBool(Pref("rememberKey"),false);verifyTls=EditorPrefs.GetBool(Pref("verifyTls"),true);
            key=SessionState.GetString(Pref("sessionKey"),rememberKey?EditorPrefs.GetString(Pref("key"),""):"");
        }
        void SaveSettings()
        {
            EditorPrefs.SetString(Pref("url"),url);EditorPrefs.SetString(Pref("prompt"),prompt);EditorPrefs.SetString(Pref("inputLanguage"),inputLanguage);EditorPrefs.SetString(Pref("outputLanguage"),outputLanguage);EditorPrefs.SetString(Pref("policy"),policy);
            EditorPrefs.SetFloat(Pref("duration"),duration);EditorPrefs.SetInt(Pref("steps"),steps);EditorPrefs.SetBool(Pref("sse"),sse);EditorPrefs.SetBool(Pref("progressive"),progressive);EditorPrefs.SetBool(Pref("lan"),lan);EditorPrefs.SetBool(Pref("fromPose"),fromPose);EditorPrefs.SetBool(Pref("japanese"),japanese);EditorPrefs.SetBool(Pref("liveRecognition"),liveRecognition);EditorPrefs.SetInt(Pref("behaviorMode"),(int)behaviorMode);
            EditorPrefs.SetBool(Pref("verifyTls"),verifyTls);EditorPrefs.SetBool(Pref("rememberKey"),rememberKey);SessionState.SetString(Pref("sessionKey"),key??"");
            if(rememberKey&&!string.IsNullOrEmpty(key))EditorPrefs.SetString(Pref("key"),key);else EditorPrefs.DeleteKey(Pref("key"));
        }
        [MenuItem("Window/MotionAI/Motion Studio")]
        public static void Open()=>GetWindow<MotionStudio>("MotionAI Studio");
        void OnEnable(){LoadSettings();EditorApplication.playModeStateChanged+=PlayModeChanged;EditorApplication.update+=TickPendingRequest;TryAutoSelectTarget();}
        void OnDisable(){SaveSettings();EditorApplication.playModeStateChanged-=PlayModeChanged;EditorApplication.update-=TickPendingRequest;cancel?.Cancel();if(player!=null&&Application.isPlaying){player.GetComponent<SharedPoseSession>()?.Disconnect();player.Stop();}}
        void PlayModeChanged(PlayModeStateChange state)
        {
            if(state==PlayModeStateChange.ExitingPlayMode||state==PlayModeStateChange.ExitingEditMode){SaveSettings();cancel?.Cancel();}
            if(state==PlayModeStateChange.EnteredPlayMode||state==PlayModeStateChange.EnteredEditMode){TryAutoSelectTarget();Repaint();}
        }
        static bool IsScenePlayer(MotionPlayer candidate)=>candidate!=null&&candidate.gameObject.scene.IsValid()&&candidate.gameObject.scene.isLoaded;
        static MotionPlayer SelectedPlayer()
        {
            var go=Selection.activeGameObject;
            if(go==null)return null;
            var candidate=go.GetComponentInParent<MotionPlayer>(true);
            return IsScenePlayer(candidate)?candidate:null;
        }
        static MotionPlayer[] ScenePlayers()=>Array.FindAll(UnityEngine.Object.FindObjectsByType<MotionPlayer>(FindObjectsInactive.Exclude,FindObjectsSortMode.None),IsScenePlayer);
        void TryAutoSelectTarget()
        {
            if(IsScenePlayer(player))return;
            player=SelectedPlayer();
            if(player==null){var candidates=ScenePlayers();if(candidates.Length==1)player=candidates[0];}
        }
        string PlaybackBlockReason()
        {
            if(cancel!=null)return T("Another operation is running. Wait for it or cancel it below.","別の処理を実行中です．完了を待つか，下のボタンで中断してください．");
            if(!IsScenePlayer(player))return T("No target. Create a test humanoid in Edit Mode or select a scene MotionPlayer above.","対象が未指定です．Edit Modeでテスト人型を作成するか，上でシーン内のMotionPlayerを選択してください．");
            if(!player.isActiveAndEnabled)return T("Target MotionPlayer or its GameObject is disabled.","対象のMotionPlayerまたはGameObjectが無効になっています．");
            var rig=player.GetComponent<HumanoidRig>();
            if(rig==null||!rig.Calibrated)return T("Target is not calibrated. Capture its T-pose in Edit Mode first.","対象のTポーズが未記録です．Edit Modeで記録してください．");
            if(!Application.isPlaying)return T("Enter Play Mode using Unity's top Play button.","Unity上部の再生ボタンでPlay Modeにしてください．");
            return null;
        }
        void AttachSelectedPlayer()
        {
            var existing=SelectedPlayer();if(existing!=null){player=existing;status="Target: "+player.name;return;}
            var go=Selection.activeGameObject;var anim=go!=null?go.GetComponentInParent<Animator>(true):null;
            if(anim==null||!anim.gameObject.scene.IsValid()||!anim.gameObject.scene.isLoaded){status=T("Select a scene GameObject with a Humanoid Animator.","シーン内のHumanoid Animator付きGameObjectを選択してください．");return;}
            if(Application.isPlaying){status=T("Stop Play Mode before adding a MotionPlayer.","MotionPlayerを追加するにはPlay Modeを終了してください．");return;}
            if(anim.avatar==null||!anim.avatar.isValid||!anim.avatar.isHuman){status=T("Animator needs a valid Humanoid Avatar.","Animatorに有効なHumanoid Avatarが必要です．");return;}
            player=Undo.AddComponent<MotionPlayer>(anim.gameObject);var rig=player.GetComponent<HumanoidRig>();Undo.RecordObject(rig,"Set Animator");rig.animator=anim;EditorUtility.SetDirty(rig);EditorSceneManager.MarkSceneDirty(anim.gameObject.scene);status="Target: "+player.name;
        }
        void TickPendingRequest()
        {
            if(cancel==null)return;
            // Keep Edit Mode's player loop moving even when Studio is not focused.
            if(!Application.isPlaying)EditorApplication.QueuePlayerLoopUpdate();
            if(connectionState==ConnectionState.Connecting&&EditorApplication.timeSinceStartup>=connectionDeadline){
                connectionDetails+=(connectionDetails.Length==0?"":"\n\n")+"GET "+connectionTarget+"\nConnection check exceeded its deadline.";
                ConnectionResult(ConnectionState.Failure,T("Connection check timed out.","接続確認がタイムアウトしました．"));
                cancel.Cancel();
            }
        }
        string T(string en,string ja)=>japanese?ja:en;
        MotionApiClient Client()=>new MotionApiClient(url,string.IsNullOrEmpty(key)?Environment.GetEnvironmentVariable("MOTION_API_KEY"):key){AllowInsecureRemoteHttp=lan,VerifyTlsCertificate=verifyTls};
        GenerationRequest Request()=>new GenerationRequest{Input=prompt,Duration=duration,Steps=steps,Language=inputLanguage,OutputLanguage=outputLanguage};
        void Configure(){player.baseUrl=MotionApiClient.NormalizeBaseUrl(url);player.SetApiKey(string.IsNullOrEmpty(key)?null:key);player.allowTrustedLanHttp=lan;player.verifyTlsCertificate=verifyTls;player.useSse=sse;player.progressivePlayback=progressive;player.inputLanguage=inputLanguage;player.outputLanguage=outputLanguage;}
        async void Run(Func<CancellationToken,Task> work){if(cancel!=null)return;var c=new CancellationTokenSource();cancel=c;status="Working";Repaint();try{await work(c.Token);status="Ready";}catch(OperationCanceledException){status="Cancelled";}catch(Exception e){status=e.Message;Debug.LogException(e);}finally{if(cancel==c)cancel=null;c.Dispose();Repaint();}}
        async void ConnectPose(SharedPoseSession session){try{await session.ConnectAsync();}catch(Exception e){status=e.Message;Repaint();}}
        void Save(string ext,string name,Action<string> write){try{var path=EditorUtility.SaveFilePanel("Save "+ext,"",name,ext);if(!string.IsNullOrEmpty(path))write(path);}catch(Exception e){status=e.Message;}}
        void ConnectionResult(ConnectionState state,string summary)
        {
            connectionState=state;connectionSummary=summary;Repaint();
        }
        void RecordConnectionResponse(string path,JObject response)
        {
            connectionDetails+=(connectionDetails.Length==0?"":"\n\n")+"GET "+path+"\n"+response.ToString();
        }
        async void RunConnection(bool modelsOnly)
        {
            if(cancel!=null)return;
            var c=new CancellationTokenSource();cancel=c;
            connectionTarget="";connectionDetails="";connectionScroll=Vector2.zero;showConnectionDetails=false;
            connectionDeadline=EditorApplication.timeSinceStartup+35;
            ConnectionResult(ConnectionState.Connecting,T("Connecting...","接続中..."));
            try
            {
                var client=Client();client.TimeoutSeconds=30;
                connectionTarget=client.BaseUrl+(modelsOnly?"/v1/models":"/health");
                Repaint();
                if(!modelsOnly)
                {
                    try
                    {
                        var health=await client.HealthAsync(c.Token);c.Token.ThrowIfCancellationRequested();
                        RecordConnectionResponse(connectionTarget,health);
                        var healthStatus=health.Value<string>("status");
                        bool engineShape=health["backends"] is JObject;
                        if(healthStatus=="ok"&&engineShape)
                            ConnectionResult(ConnectionState.Success,T("Connected: Engine reports healthy. Generation and authentication are not tested.","接続成功：Engineは正常です．生成・認証は未確認です．"));
                        else if(healthStatus=="degraded"||healthStatus=="unavailable")
                            ConnectionResult(ConnectionState.Warning,T("Server reachable, but backend status: ","サーバに接続しましたが，バックエンド状態：")+healthStatus);
                        else
                            ConnectionResult(ConnectionState.Warning,T("Health endpoint reachable; Engine health not verified.","ヘルスチェックに応答しましたが，Engineの正常性は未確認です．"));
                        return;
                    }
                    catch(MotionHttpException e)when(e.StatusCode==404||e.StatusCode==405)
                    {
                        connectionDetails=e.Message;
                        connectionTarget=client.BaseUrl+"/v1/models";connectionDeadline=EditorApplication.timeSinceStartup+35;
                        ConnectionResult(ConnectionState.Connecting,T("Checking model list (health endpoint unavailable)...","ヘルスチェックがないため，モデル一覧を確認中..."));
                    }
                }
                var models=await client.ModelsAsync(c.Token);c.Token.ThrowIfCancellationRequested();
                RecordConnectionResponse(connectionTarget,models);
                if(models["data"] is JArray entries)
                    ConnectionResult(ConnectionState.Warning,T("Model listing reachable (", "モデル一覧に接続しました（")+entries.Count+T(" models). Engine generation and authentication are not verified.","件）．Engineの生成・認証は未確認です．"));
                else
                    ConnectionResult(ConnectionState.Warning,T("Endpoint reachable, but response is not a model list.","応答はありますが，モデル一覧の形式ではありません．"));
            }
            catch(OperationCanceledException){if(connectionState!=ConnectionState.Failure)ConnectionResult(ConnectionState.Cancelled,T("Connection check cancelled.","接続確認を中断しました．"));}
            catch(Exception e)
            {
                if(connectionState==ConnectionState.Failure&&c.IsCancellationRequested)return;
                connectionDetails+=(connectionDetails.Length==0?"":"\n\n")+e.Message;
                ConnectionResult(ConnectionState.Failure,T("Connection check failed: ","接続確認失敗：")+(e.Message.Split('\n')[0]));
            }
            finally{if(cancel==c)cancel=null;c.Dispose();Repaint();}
        }
        void DrawConnectionResult()
        {
            if(connectionState==ConnectionState.Idle){EditorGUILayout.HelpBox(T("Connection not checked yet.","接続確認はまだ実行されていません．"),MessageType.Info);return;}
            var type=connectionState==ConnectionState.Failure?MessageType.Error:connectionState==ConnectionState.Warning?MessageType.Warning:MessageType.Info;
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if(connectionState==ConnectionState.Success)
                {
                    var style=new GUIStyle(EditorStyles.wordWrappedLabel){fontStyle=FontStyle.Bold};
                    style.normal.textColor=EditorGUIUtility.isProSkin?new Color(.45f,.9f,.5f):new Color(.05f,.4f,.12f);
                    EditorGUILayout.LabelField(connectionSummary,style);
                }
                else EditorGUILayout.HelpBox(connectionSummary,type);
                if(!string.IsNullOrEmpty(connectionTarget))EditorGUILayout.LabelField("GET "+connectionTarget,EditorStyles.wordWrappedLabel);
                if(connectionState==ConnectionState.Connecting&&GUILayout.Button(T("Cancel connection check","接続確認を中断")))cancel?.Cancel();
                if(!string.IsNullOrEmpty(connectionDetails))
                {
                    showConnectionDetails=EditorGUILayout.Foldout(showConnectionDetails,T("Response / error details","応答・エラー詳細"),true);
                    if(showConnectionDetails)
                    {
                        connectionScroll=EditorGUILayout.BeginScrollView(connectionScroll,GUILayout.Height(130));
                        var style=EditorStyles.wordWrappedLabel;
                        var height=style.CalcHeight(new GUIContent(connectionDetails),Mathf.Max(80,EditorGUIUtility.currentViewWidth-65));
                        EditorGUILayout.SelectableLabel(connectionDetails,style,GUILayout.Height(Mathf.Max(110,height)));
                        EditorGUILayout.EndScrollView();
                        if(GUILayout.Button(T("Copy details","詳細をコピー")))EditorGUIUtility.systemCopyBuffer=connectionDetails;
                    }
                }
            }
        }
        static bool SameOrigin(string a,string b)
        {try{return new Uri(MotionApiClient.NormalizeBaseUrl(a)).GetLeftPart(UriPartial.Authority)==new Uri(MotionApiClient.NormalizeBaseUrl(b)).GetLeftPart(UriPartial.Authority);}catch(ArgumentException){return false;}}
        void OnGUI(){EditorGUI.BeginChangeCheck();scroll=EditorGUILayout.BeginScrollView(scroll);japanese=EditorGUILayout.ToggleLeft("日本語",japanese);EditorGUILayout.LabelField("MotionAI Studio 0.2.7",EditorStyles.boldLabel);
            var oldUrl=url;var oldKey=key;var oldLan=lan;var oldVerify=verifyTls;
            using(new EditorGUI.DisabledScope(cancel!=null)){
            url=EditorGUILayout.TextField("API Base URL",url);
            try{EditorGUILayout.LabelField(T("Resolved base URL","実際のベースURL"),MotionApiClient.NormalizeBaseUrl(url),EditorStyles.wordWrappedLabel);}catch(ArgumentException){EditorGUILayout.HelpBox(T("Enter a valid HTTP(S) base URL.","有効なHTTP(S) URLを入力してください．"),MessageType.Warning);}
            key=EditorGUILayout.PasswordField("Bearer token",key);
            bool remember=EditorGUILayout.ToggleLeft(T("Remember token after Editor restart (unencrypted)","Editor再起動後もキーを保存（暗号化なし）"),rememberKey);
            if(remember&&!rememberKey)remember=EditorUtility.DisplayDialog(T("Save API token?","APIキーを保存しますか？"),T("EditorPrefs is local but not encrypted. Other processes with access to your account may read the token. Use only a restricted motion token.","ローカルのEditorPrefsに平文で保存します．同じユーザ権限のプロセスから読み取れる場合があります．権限を限定したモーションキーだけを使用してください．"),T("Save","保存"),T("Cancel","キャンセル"));
            rememberKey=remember;
            if(GUILayout.Button(T("Clear saved token","保存キーを消去"))){key="";rememberKey=false;SaveSettings();}
            EditorGUILayout.HelpBox(T("Settings are saved automatically per project. Token is kept for this Editor session only unless enabled above. An empty token uses MOTION_API_KEY if set.","設定はプロジェクトごとに自動保存されます．キーは上記を有効にしない限りEditorの起動中のみ保持します．空欄時は環境変数MOTION_API_KEYを使用します．"),MessageType.Info);
            lan=EditorGUILayout.ToggleLeft(T("Allow trusted LAN HTTP","信頼できるLANでHTTPを許可"),lan);
            // Never carry a bypass automatically to a different server origin.
            if(oldUrl!=url&&!SameOrigin(oldUrl,url))verifyTls=true;
            bool verify=EditorGUILayout.ToggleLeft(T("Verify TLS certificate","TLS証明書を検証する"),verifyTls);
            if(!verify&&verifyTls)verify=!EditorUtility.DisplayDialog(T("Disable TLS verification?","TLS証明書の検証を無効にしますか？"),T("Development only. The server identity will not be verified and your API token could be intercepted. Use a trusted server/network.","開発・診断専用です．サーバの真正性を確認できず，APIキーが盗まれるおそれがあります．信頼できるサーバ・ネットワークでのみ使用してください．"),T("Disable verification","検証を無効にする"),T("Keep verification","検証を維持"));
            verifyTls=verify;
            if(oldVerify!=verifyTls&&player!=null&&Application.isPlaying){player.GetComponent<SharedPoseSession>()?.Disconnect();player.verifyTlsCertificate=verifyTls;}
            if(!verifyTls)EditorGUILayout.HelpBox(T("TLS verification is OFF. Development only. Re-enable when finished. Reconnect any existing pose session to apply changes.","TLS証明書の検証が無効です．開発・診断専用です．終了後は有効に戻してください．設定を変更した場合は姿勢セッションに再接続してください．"),MessageType.Warning);
            }
            if(connectionState!=ConnectionState.Connecting&&(oldUrl!=url||oldKey!=key||oldLan!=lan||oldVerify!=verifyTls)){connectionState=ConnectionState.Idle;connectionDetails="";connectionTarget="";}
            inputLanguage=EditorGUILayout.TextField(T("Input language (auto/en/ja)","入力言語 (auto/en/ja)"),inputLanguage);outputLanguage=EditorGUILayout.TextField(T("Output language","出力言語"),outputLanguage);
            using(new EditorGUI.DisabledScope(cancel!=null)){
                if(GUILayout.Button(T("Check connection","接続確認")))RunConnection(false);
                if(GUILayout.Button(T("Check models","モデル一覧確認")))RunConnection(true);
            }
            DrawConnectionResult();
            using(new EditorGUI.DisabledScope(cancel!=null)){if(GUILayout.Button(T("Engine defaults","Engine標準設定")))Run(async ct=>description=(await Client().DefaultsAsync(ct)).ToString());}
            EditorGUILayout.Space();EditorGUILayout.LabelField(T("Playback target","再生対象"),EditorStyles.boldLabel);
            using(new EditorGUI.DisabledScope(cancel!=null))
            {
                player=(MotionPlayer)EditorGUILayout.ObjectField(T("Target (MotionPlayer)","対象キャラクター (MotionPlayer)"),player,typeof(MotionPlayer),true);
                if(GUILayout.Button(T("Add/select MotionPlayer on selected Animator","選択中のAnimatorにMotionPlayerを追加・選択")))AttachSelectedPlayer();
                if(GUILayout.Button(T("Find target in scene","シーン内の再生対象を検索")))
                {
                    var selected=SelectedPlayer();var candidates=ScenePlayers();
                    if(selected!=null)player=selected;else if(candidates.Length==1)player=candidates[0];
                    else status=candidates.Length==0?T("No active MotionPlayer found.","有効なMotionPlayerがありません．"):T("Multiple targets found. Select one in Hierarchy, then click Add/select.","複数の対象があります．Hierarchyで選び，追加・選択を押してください．");
                }
                using(new EditorGUI.DisabledScope(Application.isPlaying||EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if(GUILayout.Button(T("Create and select test humanoid","テスト用人型を作成して選択")))
                    {try{player=TestHumanoid.CreateForStudio();status="Target: "+player.name;}catch(Exception e){status=e.Message;Debug.LogException(e);}}
                }
            }
            if(IsScenePlayer(player))EditorGUILayout.HelpBox(T("Target: ","再生対象：")+player.name,MessageType.Info);
            else EditorGUILayout.HelpBox(T("No scene MotionPlayer selected. To test without a model, leave Play Mode and click Create and select test humanoid.","再生対象が未指定です．モデルがない場合はPlay Modeを終了し，「テスト用人型を作成して選択」を押してください．"),MessageType.Warning);
            EditorGUILayout.LabelField(T("Last operation: ","直近の処理：")+status,EditorStyles.wordWrappedLabel);
            var targetRig=player!=null?player.GetComponent<HumanoidRig>():null;
            using(new EditorGUI.DisabledScope(targetRig==null||Application.isPlaying)){if(GUILayout.Button(T("Capture current T-pose","現在のTポーズを記録"))){try{Undo.RecordObject(targetRig,"Capture T-pose");targetRig.CaptureTPose();EditorUtility.SetDirty(targetRig);if(targetRig.gameObject.scene.IsValid())EditorSceneManager.MarkSceneDirty(targetRig.gameObject.scene);status="T-pose captured";}catch(Exception e){status=e.Message;}}}
            if(targetRig!=null&&!targetRig.Calibrated)EditorGUILayout.HelpBox(T("Put model in T-pose before capture.","モデルをTポーズにしてから記録してください．"),MessageType.Warning);
            EditorGUILayout.LabelField(T("Motion prompt","モーション指示"));prompt=EditorGUILayout.TextArea(prompt,GUILayout.MinHeight(55));duration=EditorGUILayout.Slider(T("Duration","動作時間"),duration,.2f,60);steps=EditorGUILayout.IntSlider("Steps",steps,1,10);sse=EditorGUILayout.Toggle("SSE",sse);progressive=EditorGUILayout.ToggleLeft(T("Experimental progressive playback","途中チャンク再生（実験的）"),progressive);fromPose=EditorGUILayout.ToggleLeft(T("Condition on current pose","現在の姿勢を条件にする"),fromPose);
            var playbackBlock=PlaybackBlockReason();
            EditorGUILayout.HelpBox(playbackBlock??T("Playback ready: ","再生準備完了：")+player.name,playbackBlock==null?MessageType.Info:MessageType.Warning);
            if(cancel!=null&&GUILayout.Button(T("Cancel current operation","実行中の処理を中断"))){cancel.Cancel();if(player!=null&&Application.isPlaying)player.Stop();}
            using(new EditorGUI.DisabledScope(cancel!=null)){if(GUILayout.Button(T("Generate VRMA","VRMAを生成")))Run(async ct=>{var r=Request();if(fromPose&&targetRig!=null&&targetRig.Calibrated)r.InitialPose=targetRig.CapturePose();vrma=sse?await Client().GenerateStreamAsync(r,j=>{status=j.Value<string>("type")??"stream";Repaint();},ct):await Client().GenerateAsync(r,ct);VrmaCodec.Read(vrma);});
                using(new EditorGUI.DisabledScope(playbackBlock!=null)){if(GUILayout.Button(T("Generate and play","生成して再生")))Run(async ct=>{Configure();await player.GenerateAndPlayAsync(prompt,duration,steps,fromCurrentPose:fromPose);vrma=player.LastVrma;});if(GUILayout.Button(T("Continuous generation","連続生成")))Run(async ct=>{Configure();await player.StartContinuousAsync(prompt,duration,steps);});}}
            EditorGUILayout.LabelField(T("Last operation: ","直近の処理：")+status,EditorStyles.wordWrappedLabel);
            using(new EditorGUI.DisabledScope(cancel!=null)){if(GUILayout.Button(T("Generate VRMA from audio file","音声ファイルからVRMAを生成"))){var path=EditorUtility.OpenFilePanel("Audio file","", "wav");if(!string.IsNullOrEmpty(path))Run(async ct=>{if(new FileInfo(path).Length>16*1024*1024)throw new IOException("Audio exceeds 16 MiB");Pose initial=fromPose&&targetRig!=null&&targetRig.Calibrated?targetRig.CapturePose():null;vrma=await Client().GenerateVoiceAsync(File.ReadAllBytes(path),Path.GetFileName(path),steps,inputLanguage,outputLanguage,initialPose:initial,ct:ct);});}}
            EditorGUILayout.Space();EditorGUILayout.LabelField(T("Engine shared pose / behavior","Engine 共通姿勢・自律動作"),EditorStyles.boldLabel);
            using(new EditorGUI.DisabledScope(!Application.isPlaying||player==null)){
                var session=player!=null?player.GetComponent<SharedPoseSession>():null;
                using(new EditorGUI.DisabledScope(session!=null&&session.Running)){liveRecognition=EditorGUILayout.ToggleLeft(T("Live recognition (opt-in)","連続認識を有効化"),liveRecognition);
                    if(GUILayout.Button(T("Connect shared pose","姿勢セッション接続"))&&player!=null){try{Configure();if(session==null)session=player.gameObject.AddComponent<SharedPoseSession>();session.recognize=liveRecognition;session.outputLanguage=outputLanguage;ConnectPose(session);}catch(Exception e){status=e.Message;}}}
                if(session!=null){EditorGUILayout.LabelField(session.Status);if(!string.IsNullOrEmpty(session.Caption))EditorGUILayout.HelpBox(session.Caption,MessageType.Info);
                    if(GUILayout.Button(T("Disconnect pose","姿勢セッション切断")))session.Disconnect();
                    behaviorMode=(BehaviorMode)EditorGUILayout.EnumPopup(T("Behavior mode","自律モード"),behaviorMode);policy=EditorGUILayout.TextField(T("Policy","行動指針"),policy);
                    using(new EditorGUI.DisabledScope(!session.Connected)){if(GUILayout.Button(T("Apply behavior","自律モード適用"))){try{session.SetBehavior(behaviorMode,policy);}catch(Exception e){status=e.Message;}}}
                    EditorGUILayout.LabelField(T("Active mode","現在のモード")+": "+session.mode);
                    if(session.BehaviorStatus!=null)EditorGUILayout.LabelField(session.BehaviorStatus.Value<string>("current_prompt")??"",EditorStyles.wordWrappedLabel);
                }
            }
            if(GUILayout.Button(T("Stop / cancel","停止・中断"))){cancel?.Cancel();if(player!=null&&Application.isPlaying)player.Stop();}
            if(GUILayout.Button(T("Open VRMA","VRMAを開く"))){try{var path=EditorUtility.OpenFilePanel("VRMA","","vrma");if(!string.IsNullOrEmpty(path)){if(new FileInfo(path).Length>VrmaCodec.MaxBytes)throw new IOException("VRMA too large");var b=File.ReadAllBytes(path);VrmaCodec.Read(b);vrma=b;status="Loaded";}}catch(Exception e){status=e.Message;}}
            if(player!=null&&Application.isPlaying&&player.LastVrma!=null&&GUILayout.Button(T("Use last generated VRMA","最新の生成VRMAを取得")))vrma=player.LastVrma;
            using(new EditorGUI.DisabledScope(vrma==null)){using(new EditorGUI.DisabledScope(PlaybackBlockReason()!=null)){if(GUILayout.Button(T("Play loaded VRMA","読み込んだVRMAを再生"))){try{player.PlayVrma(vrma);}catch(Exception e){status=e.Message;}}if(GUILayout.Button(T("Loop loaded VRMA","読み込んだVRMAを反復再生"))){try{player.PlayVrma(vrma,true);}catch(Exception e){status=e.Message;}}}
                if(GUILayout.Button(T("Save VRMA","VRMAを保存")))Save("vrma","motion",p=>File.WriteAllBytes(p,vrma));
                using(new EditorGUI.DisabledScope(cancel!=null)){if(GUILayout.Button(T("Recognize motion","モーション認識")))Run(async ct=>{var j=await Client().DescribeAsync(vrma,ct:ct,outputLanguage:outputLanguage);description=j.Value<string>("text")??j.ToString();});}
                using(new EditorGUI.DisabledScope(targetRig==null||!targetRig.Calibrated||Application.isPlaying)){if(GUILayout.Button(T("Export target-specific .anim","対象モデル専用 .anim を保存"))){try{string path=EditorUtility.SaveFilePanelInProject("Save AnimationClip","motion","anim","Save target-specific transform clip");if(!string.IsNullOrEmpty(path)){var a=MotionClipTools.ToTransformClip(VrmaCodec.Read(vrma),targetRig);AssetDatabase.CreateAsset(a,AssetDatabase.GenerateUniqueAssetPath(path));AssetDatabase.SaveAssets();}}catch(Exception e){status=e.Message;}}}}
            clip=(AnimationClip)EditorGUILayout.ObjectField("AnimationClip",clip,typeof(AnimationClip),false);using(new EditorGUI.DisabledScope(clip==null||targetRig==null||!targetRig.Calibrated||Application.isPlaying)){if(GUILayout.Button(T("Sample clip → VRMA (experimental)","AnimationClip → VRMA（実験的）"))){try{vrma=MotionClipTools.ToVrma(clip,targetRig);status="Converted; save VRMA above";}catch(Exception e){status=e.Message;}}}
            EditorGUILayout.HelpBox(T("Preview: enter Play Mode and select Generate and play or Play loaded VRMA. Exported .anim uses target-specific transform curves, not Humanoid muscle curves.","プレビューはPlay Modeで実行します．.animは対象モデル専用Transformカーブで，Humanoid Muscle形式ではありません．"),MessageType.Info);
            if(player!=null&&Application.isPlaying){EditorGUILayout.LabelField($"Playing {player.PlaybackTime:F2}/{player.PlaybackDuration:F2}s | Queue {player.QueuedCount} | Buffering {player.IsBuffering}");Repaint();}EditorGUILayout.LabelField(status,EditorStyles.wordWrappedLabel);if(!string.IsNullOrEmpty(description))EditorGUILayout.TextArea(description,GUILayout.MinHeight(80));EditorGUILayout.EndScrollView();if(EditorGUI.EndChangeCheck())SaveSettings();
        }
    }
}
