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
        [SerializeField] MotionPlayer player;[SerializeField] AnimationClip clip;string inputLanguage="auto",outputLanguage="ja",policy="";bool liveRecognition;BehaviorMode behaviorMode;string url="http://127.0.0.1:28003",prompt="Wave your right hand and then lower it",status="Ready",description="";float duration=4;int steps=4;bool sse,progressive,lan,fromPose=true;byte[] vrma;CancellationTokenSource cancel;bool japanese,rememberKey,verifyTls=true;[NonSerialized] string key="";
        enum ConnectionState { Idle, Connecting, Success, Warning, Failure, Cancelled }
        ConnectionState connectionState;
        bool healthVerified;
        string connectionSummary="",connectionDetails="",connectionTarget="";
        bool showConnectionDetails;
        enum Page { Motion, Files, Behavior, Connection }
        [SerializeField] Page page;
        [SerializeField] bool targetDetails, generationDetails, playbackDetails, securityDetails, clipDetails;
        bool operationError;
        string operationName="", streamStatus="", fileName="", connectionKind="", engineDefaults="";
        byte[] previousPlayerVrma;
        double operationStarted,nextRepaint;
        bool continuousOperation;
        Vector2[] pageScroll=new Vector2[4];
        double connectionDeadline;
        Vector2 connectionScroll;
        bool voiceTab,voiceManual,voiceActive,voiceRecording,voiceFinish,voiceMonitor;
        VoiceCaptureStats voiceStats;
        float voiceThreshold=.5f,voiceLevel;
        float poseWindow=4,poseHop=2,poseAckTimeout=1.25f,poseAckWait=.75f;
        int voiceSampleRate;
        byte[] localMicWav;
        string voiceDevice="",voiceState="",voiceJob="",voiceTranscript="",voicePrompt="",voiceError="";
        const string DefaultUrl="http://127.0.0.1:28003";
        string Pref(string name)=>"jp.takago.motionai.studio."+Application.dataPath+"."+name;
        void LoadSettings()
        {
            url=EditorPrefs.GetString(Pref("url"),DefaultUrl);prompt=EditorPrefs.GetString(Pref("prompt"),"Wave your right hand and then lower it");
            inputLanguage=EditorPrefs.GetString(Pref("inputLanguage"),"auto");outputLanguage=EditorPrefs.GetString(Pref("outputLanguage"),"ja");policy=EditorPrefs.GetString(Pref("policy"),"");
            duration=Mathf.Clamp(EditorPrefs.GetFloat(Pref("duration"),4),.2f,60);steps=Mathf.Clamp(EditorPrefs.GetInt(Pref("steps"),4),1,10);
            sse=EditorPrefs.GetBool(Pref("sse"),false);progressive=EditorPrefs.GetBool(Pref("progressive"),false);lan=EditorPrefs.GetBool(Pref("lan"),false);fromPose=EditorPrefs.GetBool(Pref("conditionMotionPose"),true);japanese=EditorPrefs.GetBool(Pref("japanese"),Application.systemLanguage==SystemLanguage.Japanese);liveRecognition=EditorPrefs.GetBool(Pref("liveRecognition"),false);
            poseWindow=Mathf.Clamp(EditorPrefs.GetFloat(Pref("poseWindow"),4),.2f,9.8f);poseHop=Mathf.Clamp(EditorPrefs.GetFloat(Pref("poseHop"),2),.2f,poseWindow);poseAckTimeout=Mathf.Clamp(EditorPrefs.GetFloat(Pref("poseAckTimeout"),1.25f),.5f,3);poseAckWait=Mathf.Clamp(EditorPrefs.GetFloat(Pref("poseAckWait"),.75f),0,1);
            behaviorMode=(BehaviorMode)EditorPrefs.GetInt(Pref("behaviorMode"),0);if(!Enum.IsDefined(typeof(BehaviorMode),behaviorMode))behaviorMode=BehaviorMode.Off;
            rememberKey=EditorPrefs.GetBool(Pref("rememberKey"),false);verifyTls=EditorPrefs.GetBool(Pref("verifyTls"),true);
            voiceTab=EditorPrefs.GetBool(Pref("voiceTab"),false);voiceManual=EditorPrefs.GetBool(Pref("voiceManual"),false);
            voiceSampleRate=EditorPrefs.GetInt(Pref("voiceSampleRate"),0);voiceDevice=EditorPrefs.GetString(Pref("voiceDevice"),"");voiceThreshold=Mathf.Clamp(EditorPrefs.GetFloat(Pref("voiceThreshold"),.5f),.1f,.95f);
            key=SessionState.GetString(Pref("sessionKey"),rememberKey?EditorPrefs.GetString(Pref("key"),""):"");
        }
        void SaveSettings()
        {
            EditorPrefs.SetString(Pref("url"),url);EditorPrefs.SetString(Pref("prompt"),prompt);EditorPrefs.SetString(Pref("inputLanguage"),inputLanguage);EditorPrefs.SetString(Pref("outputLanguage"),outputLanguage);EditorPrefs.SetString(Pref("policy"),policy);
            EditorPrefs.SetFloat(Pref("duration"),duration);EditorPrefs.SetInt(Pref("steps"),steps);EditorPrefs.SetBool(Pref("sse"),sse);EditorPrefs.SetBool(Pref("progressive"),progressive);EditorPrefs.SetBool(Pref("lan"),lan);EditorPrefs.SetBool(Pref("conditionMotionPose"),fromPose);EditorPrefs.SetBool(Pref("japanese"),japanese);EditorPrefs.SetBool(Pref("liveRecognition"),liveRecognition);EditorPrefs.SetInt(Pref("behaviorMode"),(int)behaviorMode);
            EditorPrefs.SetFloat(Pref("poseWindow"),poseWindow);EditorPrefs.SetFloat(Pref("poseHop"),poseHop);EditorPrefs.SetFloat(Pref("poseAckTimeout"),poseAckTimeout);EditorPrefs.SetFloat(Pref("poseAckWait"),poseAckWait);
            EditorPrefs.SetBool(Pref("verifyTls"),verifyTls);EditorPrefs.SetBool(Pref("rememberKey"),rememberKey);SessionState.SetString(Pref("sessionKey"),key??"");
            EditorPrefs.SetBool(Pref("voiceTab"),voiceTab);EditorPrefs.SetBool(Pref("voiceManual"),voiceManual);EditorPrefs.SetInt(Pref("voiceSampleRate"),voiceSampleRate);EditorPrefs.SetString(Pref("voiceDevice"),voiceDevice);EditorPrefs.SetFloat(Pref("voiceThreshold"),voiceThreshold);
            if(rememberKey&&!string.IsNullOrEmpty(key))EditorPrefs.SetString(Pref("key"),key);else EditorPrefs.DeleteKey(Pref("key"));
        }
        [MenuItem("Window/MotionAI/MotionAI Unity Demo")]
        public static void Open()=>GetWindow<MotionStudio>("MotionAI Unity Demo");
        void OnEnable(){minSize=new Vector2(380,600);LoadSettings();RestoreSessionMotion();EditorApplication.playModeStateChanged+=PlayModeChanged;EditorApplication.update+=TickPendingRequest;EditorSceneManager.sceneSaved+=SceneSaved;EditorSceneManager.sceneOpened+=SceneOpened;TryAutoSelectTarget();}
        void OnDisable(){localMicWav=null;KeepSessionMotion();SaveSettings();EditorApplication.playModeStateChanged-=PlayModeChanged;EditorApplication.update-=TickPendingRequest;EditorSceneManager.sceneSaved-=SceneSaved;EditorSceneManager.sceneOpened-=SceneOpened;cancel?.Cancel();if(player!=null&&Application.isPlaying){player.GetComponent<SharedPoseSession>()?.Disconnect();player.Stop();}}
        void SceneOpened(UnityEngine.SceneManagement.Scene scene,OpenSceneMode mode){if(!IsScenePlayer(player)){TryAutoSelectTarget();Repaint();}}
        void SceneSaved(UnityEngine.SceneManagement.Scene scene){if(!Application.isPlaying&&IsScenePlayer(player)&&player.gameObject.scene==scene)RememberTarget();}
        void PlayModeChanged(PlayModeStateChange state)
        {
            if(state==PlayModeStateChange.ExitingEditMode&&IsScenePlayer(player))RememberTarget();
            if(state==PlayModeStateChange.ExitingPlayMode||state==PlayModeStateChange.ExitingEditMode){KeepSessionMotion();SaveSettings();cancel?.Cancel();if(voiceActive&&player!=null)player.Stop();}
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
        // Store scene identity, not a transient Unity instance ID. Session fallback
        // supports new/unsaved scene objects across an Edit -> Play -> Edit reload.
        void RememberTarget()
        {
            if(Application.isPlaying)return; // runtime-only objects must not overwrite the edit target
            if(!IsScenePlayer(player)){EditorPrefs.DeleteKey(Pref("targetGlobalId"));SessionState.EraseString(Pref("targetHierarchy"));return;}
            var scene=player.gameObject.scene;
            var id=GlobalObjectId.GetGlobalObjectIdSlow(player);
            if(!string.IsNullOrEmpty(scene.path)&&id.targetObjectId!=0&&id.identifierType!=0)EditorPrefs.SetString(Pref("targetGlobalId"),id.ToString());
            else EditorPrefs.DeleteKey(Pref("targetGlobalId"));
            var hierarchy=new JArray();
            for(var t=player.transform;t!=null;t=t.parent)hierarchy.Insert(0,new JObject{["index"]=t.GetSiblingIndex(),["name"]=t.name});
            SessionState.SetString(Pref("targetHierarchy"),new JObject{["scenePath"]=scene.path,["sceneName"]=scene.name,["hierarchy"]=hierarchy}.ToString(Newtonsoft.Json.Formatting.None));
        }
        void SetTarget(MotionPlayer value,bool remember=true)
        {
            player=IsScenePlayer(value)?value:null;previousPlayerVrma=player!=null?player.LastVrma:null;
            if(remember)RememberTarget();
        }
        MotionPlayer RestoreTarget(out bool remembered)
        {
            string global=EditorPrefs.GetString(Pref("targetGlobalId"),""),fallback=SessionState.GetString(Pref("targetHierarchy"),"");
            remembered=global.Length>0||fallback.Length>0;
            if(GlobalObjectId.TryParse(global,out var id)){
                var candidate=GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as MotionPlayer;
                if(IsScenePlayer(candidate))return candidate;
            }
            if(fallback.Length==0)return null;
            try{
                var j=JObject.Parse(fallback);string path=j.Value<string>("scenePath"),name=j.Value<string>("sceneName");
                UnityEngine.SceneManagement.Scene match=default;int matches=0;
                for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++){
                    var scene=UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if(scene.isLoaded&&(string.IsNullOrEmpty(path)?string.IsNullOrEmpty(scene.path)&&scene.name==name:scene.path==path)){match=scene;matches++;}
                }
                if(matches!=1||!(j["hierarchy"] is JArray parts)||parts.Count==0)return null;
                var roots=match.GetRootGameObjects();Transform current=null;
                foreach(var part in parts){int index=part.Value<int>("index");string partName=part.Value<string>("name");if(index<0)return null;
                    if(current==null){var root=Array.Find(roots,g=>g.transform.GetSiblingIndex()==index);if(root==null)return null;current=root.transform;}
                    else {if(index>=current.childCount)return null;current=current.GetChild(index);}
                    if(current.name!=partName)return null;
                }
                var candidate2=current.GetComponent<MotionPlayer>();return IsScenePlayer(candidate2)?candidate2:null;
            }catch(Exception){return null;}
        }
        void TryAutoSelectTarget()
        {
            var restored=RestoreTarget(out bool remembered);
            if(IsScenePlayer(restored)){SetTarget(restored,false);return;}
            if(remembered){SetTarget(null,false);return;} // never silently substitute another character
            if(IsScenePlayer(player)){RememberTarget();return;}
            var selected=SelectedPlayer();
            if(selected==null){var candidates=ScenePlayers();if(candidates.Length==1)selected=candidates[0];}
            if(selected!=null)SetTarget(selected);
        }
        string PlaybackBlockReason()
        {
            if(cancel!=null)return T("Operation running. Use Stop / cancel in the status bar.","処理中です．固定ステータス欄から中断できます．");
            if(!IsScenePlayer(player))return T("No target. Create a test humanoid in Edit Mode or select a scene MotionPlayer above.","対象が未指定です．Edit Modeでテスト人型を作成するか，上でシーン内のMotionPlayerを選択してください．");
            if(!player.isActiveAndEnabled)return T("Target MotionPlayer or its GameObject is disabled.","対象のMotionPlayerまたはGameObjectが無効になっています．");
            var rig=player.GetComponent<HumanoidRig>();
            if(rig==null||!rig.Calibrated)return T("Target is not calibrated. Capture its T-pose in Edit Mode first.","対象のTポーズが未記録です．Edit Modeで記録してください．");
            if(!Application.isPlaying)return T("Enter Play Mode in the Character section.","キャラクター欄からPlay Modeを開始してください．");
            return null;
        }
        void AttachSelectedPlayer()
        {
            var existing=SelectedPlayer();if(existing!=null){SetTarget(existing);SetResult(T("Target: ","対象：")+player.name);return;}
            var go=Selection.activeGameObject;var anim=go!=null?go.GetComponentInParent<Animator>(true):null;
            if(anim==null||!anim.gameObject.scene.IsValid()||!anim.gameObject.scene.isLoaded){SetResult(T("Select a scene GameObject with a Humanoid Animator.","シーン内のHumanoid Animator付きGameObjectを選択してください．"),true);return;}
            if(Application.isPlaying){SetResult(T("Stop Play Mode before adding a MotionPlayer.","MotionPlayerを追加するにはPlay Modeを終了してください．"),true);return;}
            if(anim.avatar==null||!anim.avatar.isValid||!anim.avatar.isHuman){SetResult(T("Animator needs a valid Humanoid Avatar.","Animatorに有効なHumanoid Avatarが必要です．"),true);return;}
            SetTarget(Undo.AddComponent<MotionPlayer>(anim.gameObject));var rig=player.GetComponent<HumanoidRig>();Undo.RecordObject(rig,"Set Animator");rig.animator=anim;EditorUtility.SetDirty(rig);EditorSceneManager.MarkSceneDirty(anim.gameObject.scene);SetResult(T("Target: ","対象：")+player.name);
        }
        void TickPendingRequest()
        {
            if(Application.isPlaying||cancel!=null){double now=EditorApplication.timeSinceStartup;if(now>=nextRepaint){nextRepaint=now+.1;Repaint();}}
            if(cancel==null)return;
            // Keep Edit Mode's player loop moving even when Studio is not focused.
            if(!Application.isPlaying)EditorApplication.QueuePlayerLoopUpdate();
            if(connectionState==ConnectionState.Connecting&&EditorApplication.timeSinceStartup>=connectionDeadline){
                connectionDetails+=(connectionDetails.Length==0?"":"\n\n")+connectionTarget+"\nConnection check exceeded its deadline.";
                ConnectionResult(ConnectionState.Failure,T("Connection check timed out.","接続確認がタイムアウトしました．"));
                cancel.Cancel();
            }
        }
        string T(string en,string ja)=>japanese?ja:en;
        MotionApiClient Client()=>new MotionApiClient(url,string.IsNullOrEmpty(key)?Environment.GetEnvironmentVariable("MOTION_API_KEY"):key){AllowInsecureRemoteHttp=lan,VerifyTlsCertificate=verifyTls};
        GenerationRequest Request()=>new GenerationRequest{Input=prompt,Duration=duration,Steps=steps,Language=inputLanguage,OutputLanguage=outputLanguage};
        void Configure(){player.SetStudioConnection(url,string.IsNullOrEmpty(key)?null:key,lan,verifyTls);player.useSse=sse;player.progressivePlayback=progressive;player.inputLanguage=inputLanguage;player.outputLanguage=outputLanguage;player.conditionNextPose=fromPose;}
        void SetResult(string message,bool error=false){status=message;operationError=error;operationName="";Repaint();}
        async void Run(string name,Func<CancellationToken,Task> work,string success,bool continuous=false)
        {
            if(cancel!=null)return;
            var c=new CancellationTokenSource();cancel=c;operationName=name;operationStarted=EditorApplication.timeSinceStartup;
            operationError=false;continuousOperation=continuous;streamStatus="";status=T("Working...","処理中...");Repaint();
            try{await work(c.Token);c.Token.ThrowIfCancellationRequested();SetResult(success);}
            catch(OperationCanceledException){SetResult(T("Cancelled","中断しました．"));}
            catch(Exception e){SetResult(e.Message,true);Debug.LogException(e);}
            finally{if(cancel==c)cancel=null;continuousOperation=false;c.Dispose();Repaint();}
        }
        async void ConnectPose(SharedPoseSession session){try{await session.ConnectAsync();}catch(Exception e){SetResult(e.Message,true);Debug.LogException(e);}}
        void TryAction(Action action){try{action();}catch(Exception e){SetResult(e.Message,true);Debug.LogException(e);}}
        void Save(string ext,string name,Action<string> write){TryAction(()=>{var path=EditorUtility.SaveFilePanel("Save "+ext,"",name,ext);if(!string.IsNullOrEmpty(path)){write(path);SetResult(T("Saved: ","保存しました：")+Path.GetFileName(path));}});}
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
            if(!modelsOnly)healthVerified=false;
            connectionKind=modelsOnly?T("Models","モデル一覧"):T("Health","接続確認");operationName=connectionKind;operationStarted=EditorApplication.timeSinceStartup;operationError=false;streamStatus="";status=T("Connecting...","接続中...");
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
                        {healthVerified=true;ConnectionResult(ConnectionState.Success,T("Connected: Engine reports healthy. Generation and authentication are not tested.","接続成功：Engineは正常です．生成・認証は未確認です．"));}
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
            finally{if(cancel==c)cancel=null;c.Dispose();SetResult(connectionSummary,connectionState==ConnectionState.Failure);Repaint();}
        }
        async void RunSocketCheck(bool voice)
        {
            if(cancel!=null)return;
            var c=new CancellationTokenSource();cancel=c;connectionTarget="";connectionDetails="";connectionScroll=Vector2.zero;showConnectionDetails=false;
            connectionKind=voice?T("Voice WebSocket","音声WebSocket"):T("Pose WebSocket","姿勢WebSocket");operationName=connectionKind;operationStarted=EditorApplication.timeSinceStartup;operationError=false;streamStatus="";connectionDeadline=EditorApplication.timeSinceStartup+20;
            ConnectionResult(ConnectionState.Connecting,T("Connecting and waiting for ready...","接続・初期化を確認中..."));
            try{
                var api=Client();connectionTarget=(voice?api.VoiceSocketUri():api.PoseSocketUri()).AbsoluteUri;
                var j=await api.CheckWebSocketAsync(voice,c.Token);c.Token.ThrowIfCancellationRequested();
                connectionDetails="TLS verification: "+(verifyTls?"ON":"OFF")+"\n"+j.ToString();
                ConnectionResult(ConnectionState.Success,T("WebSocket ready: connection and initialization succeeded.","WebSocket接続・初期化成功（ready）．"));
            }catch(OperationCanceledException){if(connectionState!=ConnectionState.Failure)ConnectionResult(ConnectionState.Cancelled,T("Connection check cancelled.","接続確認を中断しました．"));}
            catch(Exception e){if(connectionState==ConnectionState.Failure&&c.IsCancellationRequested)return;connectionDetails="TLS verification: "+(verifyTls?"ON":"OFF")+"\n"+e.ToString();if(!string.IsNullOrEmpty(key))connectionDetails=connectionDetails.Replace(key,"[redacted]");ConnectionResult(ConnectionState.Failure,T("WebSocket check failed: ","WebSocket接続確認失敗：")+e.Message);}
            finally{if(cancel==c)cancel=null;c.Dispose();SetResult(connectionSummary,connectionState==ConnectionState.Failure);Repaint();}
        }
        void DrawConnectionResult()
        {
            if(connectionState==ConnectionState.Idle){EditorGUILayout.HelpBox(T("Connection not checked yet.","接続確認はまだ実行されていません．"),MessageType.Info);return;}
            var type=connectionState==ConnectionState.Failure?MessageType.Error:connectionState==ConnectionState.Warning?MessageType.Warning:MessageType.Info;
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if(!string.IsNullOrEmpty(connectionKind))EditorGUILayout.LabelField(connectionKind,EditorStyles.miniBoldLabel);
                if(connectionState==ConnectionState.Success)
                {
                    var style=new GUIStyle(EditorStyles.wordWrappedLabel){fontStyle=FontStyle.Bold};
                    style.normal.textColor=EditorGUIUtility.isProSkin?new Color(.45f,.9f,.5f):new Color(.05f,.4f,.12f);
                    EditorGUILayout.LabelField(connectionSummary,style);
                }
                else EditorGUILayout.HelpBox(connectionSummary,type);
                if(!string.IsNullOrEmpty(connectionTarget))EditorGUILayout.LabelField((connectionTarget.StartsWith("ws",StringComparison.Ordinal)?"WS ":"GET ")+connectionTarget,EditorStyles.wordWrappedLabel);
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
        string SessionMotionPath()
        {
            string id=SessionState.GetString(Pref("motionTempId"),"");
            if(!Guid.TryParseExact(id,"N",out _)){id=Guid.NewGuid().ToString("N");SessionState.SetString(Pref("motionTempId"),id);}
            return Path.Combine(Path.GetDirectoryName(Application.dataPath),"Temp","MotionAIStudio-"+id+".vrma");
        }
        void KeepSessionMotion()
        {
            if(vrma==null)return;
            try{string path=SessionMotionPath();Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,vrma);SessionState.SetString(Pref("motionTempName"),fileName??"VRMA");}
            catch(Exception e){Debug.LogWarning("MotionAI temporary motion: "+e.Message);}
        }
        void RestoreSessionMotion()
        {
            if(vrma!=null)return;
            try{string path=SessionMotionPath();if(File.Exists(path)&&new FileInfo(path).Length<=VrmaCodec.MaxBytes){var b=File.ReadAllBytes(path);VrmaCodec.Read(b);vrma=b;fileName=SessionState.GetString(Pref("motionTempName"),"VRMA");}}
            catch(Exception e){Debug.LogWarning("MotionAI temporary motion: "+e.Message);}
        }
        // Layout: fixed navigation and status, with independent scroll positions per task.
        void Go(Page next){page=next;GUI.FocusControl(null);Repaint();}
        void Heading(string title,string hint=null)
        {
            EditorGUILayout.LabelField(title,EditorStyles.boldLabel);
            if(!string.IsNullOrEmpty(hint))EditorGUILayout.LabelField(hint,EditorStyles.wordWrappedLabel);
        }
        bool Button(string text, bool primary=false, bool enabled=true)
        {
            using(new EditorGUI.DisabledScope(!enabled))
                return GUILayout.Button(text,primary?new GUIStyle(GUI.skin.button){fontStyle=FontStyle.Bold}:GUI.skin.button,GUILayout.Height(primary?32:24));
        }
        void Notice(string text,MessageType type=MessageType.Info)=>EditorGUILayout.HelpBox(text,type);
        void Gap()=>GUILayout.Space(7);
        bool TargetLocked=>cancel!=null||(IsScenePlayer(player)&&Application.isPlaying&&(player.IsBusy||(player.GetComponent<SharedPoseSession>()?.Running??false)));
        HumanoidRig TargetRig=>IsScenePlayer(player)?player.GetComponent<HumanoidRig>():null;
        MotionPlayer observedPlayer;
        void ObserveLatest()
        {
            if(!Application.isPlaying||!IsScenePlayer(player))return;
            if(observedPlayer!=player){observedPlayer=player;previousPlayerVrma=player.LastVrma;return;}
            var latest=player.LastVrma;
            if(latest==null||ReferenceEquals(latest,previousPlayerVrma))return;
            previousPlayerVrma=latest;if(page==Page.Motion||continuousOperation){vrma=latest;fileName=T("Last motion","最新モーション");}
        }
        void CancelOrStop()
        {
            cancel?.Cancel();
            if(IsScenePlayer(player)&&Application.isPlaying)player.Stop();
            if(cancel==null)SetResult(T("Playback stopped.","再生を停止しました．"));
        }
        void DrawHeader()
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("MotionAI Unity Demo",EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                GUILayout.Label("0.4.7",EditorStyles.miniLabel);
                if(GUILayout.Button(japanese?"EN":"日本語",EditorStyles.miniButton,GUILayout.Width(55))){japanese=!japanese;SaveSettings();}
            }
            var names=new[]{T("Motion","モーション"),T("Files","ファイル"),T("Behavior","自律動作"),T("Connection","接続")};
            var next=(Page)GUILayout.Toolbar((int)page,names,GUILayout.Height(27));
            if(next!=page)Go(next);
            using(new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                GUILayout.Label(Application.isPlaying?"Play Mode":"Edit Mode",EditorStyles.miniBoldLabel,GUILayout.Width(75));
                GUILayout.FlexibleSpace();
                var connectionLabel=connectionState==ConnectionState.Connecting?T("Connecting…","接続中…"):connectionState==ConnectionState.Failure?T("Connection error","接続エラー"):healthVerified?T("Connected","接続済み"):connectionState==ConnectionState.Warning?T("Check result","接続結果あり"):T("Not checked","接続未確認");
                if(GUILayout.Button(connectionLabel,EditorStyles.miniButton))Go(Page.Connection);
            }
        }
        void DrawFooter()
        {
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(IsScenePlayer(player)?player.name:T("No target","対象なし"),EditorStyles.miniBoldLabel,GUILayout.ExpandWidth(true));
                    using(new EditorGUI.DisabledScope(cancel==null&&(!Application.isPlaying||!IsScenePlayer(player))))
                        if(GUILayout.Button(T("Stop / cancel","停止・中断"),GUILayout.Width(105),GUILayout.Height(24)))CancelOrStop();
                }
                if(Application.isPlaying&&IsScenePlayer(player))
                {
                    var label=player.IsBuffering?T("Buffering","バッファ待ち"):player.IsGenerating?T("Generating","生成中"):player.IsPlaying?T("Playing","再生中"):T("Idle","待機中");
                    if(continuousOperation)label=T("Continuous · ","連続 · ")+label;
                    if(player.PlaybackDuration>0)
                    {
                        var rect=GUILayoutUtility.GetRect(1,18,GUILayout.ExpandWidth(true));
                        EditorGUI.ProgressBar(rect,Mathf.Clamp01(player.PlaybackTime/player.PlaybackDuration),$"{label}  {player.PlaybackTime:F1} / {player.PlaybackDuration:F1}s  |  {T("Queue","待ち")}: {player.QueuedCount}");
                    }
                    else GUILayout.Label(label,EditorStyles.miniLabel);
                    if(!string.IsNullOrEmpty(player.CurrentPrompt))EditorGUILayout.LabelField(player.CurrentPrompt,EditorStyles.wordWrappedLabel);
                }
                if(voiceActive)EditorGUILayout.LabelField(T("Microphone: ","マイク：")+VoiceStateLabel()+ (string.IsNullOrEmpty(voiceJob)?"":" · "+voiceJob),EditorStyles.wordWrappedLabel);
                if(cancel!=null)
                {
                    string elapsed=(EditorApplication.timeSinceStartup-operationStarted).ToString("F1");
                    EditorGUILayout.LabelField(operationName+"  ·  "+elapsed+"s",EditorStyles.wordWrappedLabel);
                    if(!string.IsNullOrEmpty(streamStatus))EditorGUILayout.LabelField(streamStatus,EditorStyles.wordWrappedLabel);
                }
                else if(status!="Ready"&&!string.IsNullOrEmpty(status))
                {
                    // Keep the fixed footer compact; long messages remain available in a details dialog.
                    var first=status.Split('\n')[0];
                    if(first.Length>110)first=first.Substring(0,110)+"…";
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField((operationError?T("Error: ","エラー："):"")+first,EditorStyles.wordWrappedLabel);
                        if(GUILayout.Button(T("Details","詳細"),GUILayout.Width(52)))EditorUtility.DisplayDialog(T("Last operation","直近の処理"),status,"OK");
                    }
                }
            }
        }
        void DrawTarget()
        {
            Heading(T("1. Character","1．キャラクター"));
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using(new EditorGUI.DisabledScope(TargetLocked))
                {
                    EditorGUILayout.LabelField(T("Playback target","再生対象"),EditorStyles.miniLabel);
                    var next=(MotionPlayer)EditorGUILayout.ObjectField(player,typeof(MotionPlayer),true);
                    if(next!=player)SetTarget(next);
                    if(IsScenePlayer(player))EditorGUILayout.LabelField(T("Target remembered in Edit Mode. Save the scene to keep it after restarting Unity.","Edit Modeの再生対象を記憶します．Unity再起動後も使うにはシーンを保存してください．"),EditorStyles.wordWrappedLabel);
                    else if(EditorPrefs.HasKey(Pref("targetGlobalId"))||SessionState.GetString(Pref("targetHierarchy"),"").Length>0){Notice(T("Saved target is not in a loaded scene. Open its scene or select another target.","保存した対象が開いているシーンにありません．シーンを開くか対象を選び直してください．"));if(Button(T("Restore saved target","保存した対象を復元")))TryAutoSelectTarget();}
                    if(!IsScenePlayer(player))
                    {
                        if(Button(T("Create test character","テスト用人型を作成"),true,!EditorApplication.isPlayingOrWillChangePlaymode))TryAction(()=>{SetTarget(TestHumanoid.CreateForStudio());SetResult(T("Test character created.","テスト用人型を作成しました．"));});
                        if(Button(T("Use selected character","Hierarchyの選択を使用")))TryAction(AttachSelectedPlayer);
                        Notice(Application.isPlaying?T("Stop Play Mode to create a character, or select an existing MotionPlayer.","人型を作成する場合はPlay Modeを終了してください．既存のMotionPlayerも選択できます．"):T("No character yet. Create a test character or use an imported Humanoid.","対象がありません．テスト用人型を作るか，インポートしたHumanoidを選択してください．"));
                    }
                    targetDetails=EditorGUILayout.Foldout(targetDetails,T("Target setup / T-pose","対象の変更・Tポーズ設定"),true);
                    if(targetDetails)
                    {
                        if(IsScenePlayer(player)&&Button(T("Use selected character","Hierarchyの選択を使用")))TryAction(AttachSelectedPlayer);
                        if(Button(T("Find unique scene target","シーン内の対象を検索")))TryAction(()=>{var selected=SelectedPlayer();var list=ScenePlayers();if(selected!=null)SetTarget(selected);else if(list.Length==1)SetTarget(list[0]);else throw new InvalidOperationException(list.Length==0?T("No active MotionPlayer.","有効なMotionPlayerがありません．"):T("Multiple targets. Select one in Hierarchy.","対象が複数あります．Hierarchyで選択してください．"));});
                        if(IsScenePlayer(player)&&Button(T("Create another test character","別のテスト用人型を作成"),false,!EditorApplication.isPlayingOrWillChangePlaymode))TryAction(()=>{SetTarget(TestHumanoid.CreateForStudio());SetResult(T("Test character created.","テスト用人型を作成しました．"));});
                        if(Button(T("Capture T-pose","現在のTポーズを記録"),false,TargetRig!=null&&!EditorApplication.isPlayingOrWillChangePlaymode))CapturePose();
                    }
                }
                if(TargetRig!=null&&!TargetRig.Calibrated)
                {
                    Notice(T("T-pose is missing. Put the model in a genuine T-pose, facing +Z, before capturing.","Tポーズが未記録です．モデルを+Z向きの正しいTポーズにしてから記録してください．"),MessageType.Warning);
                    if(!targetDetails&&Button(T("Capture T-pose","現在のTポーズを記録"),false,!EditorApplication.isPlayingOrWillChangePlaymode&&!TargetLocked))CapturePose();
                }
                if(TargetLocked)EditorGUILayout.LabelField(T("Stop playback / disconnect pose before changing the target.","対象の変更には再生停止・姿勢接続の切断が必要です．"),EditorStyles.wordWrappedLabel);
                if(!Application.isPlaying&&IsScenePlayer(player)&&TargetRig!=null&&TargetRig.Calibrated)
                {
                    if(Button(T("Enter Play Mode","Play Modeを開始"),true,cancel==null&&!EditorApplication.isPlayingOrWillChangePlaymode)){SaveSettings();EditorApplication.isPlaying=true;}
                }
                else if(Application.isPlaying&&Button(T("Exit Play Mode","Play Modeを終了"),false,cancel==null))EditorApplication.isPlaying=false;
            }
        }
        void CapturePose()=>TryAction(()=>{var rig=TargetRig;if(rig==null)return;Undo.RecordObject(rig,"Capture T-pose");rig.CaptureTPose();EditorUtility.SetDirty(rig);EditorSceneManager.MarkSceneDirty(rig.gameObject.scene);SetResult(T("T-pose captured. Save the scene.","Tポーズを記録しました．シーンを保存してください．"));});
        void DrawMotion()
        {
            DrawTarget();Gap();
            Heading(T("2. Motion","2．モーション"));
            using(new EditorGUI.DisabledScope(cancel!=null))voiceTab=GUILayout.Toolbar(voiceTab?1:0,new[]{T("Text","テキスト"),T("Voice","音声")},GUILayout.Height(27))==1;
            if(voiceTab)DrawVoice();else DrawTextMotion();
            Gap();Heading(T("3. Playback settings","3．再生設定"));
            playbackDetails=EditorGUILayout.Foldout(playbackDetails,T("Speed, blend, body region, movement","速度・ブレンド・身体部位・移動方式"),true);
            if(playbackDetails)DrawPlaybackSettings();
            if(operationError&&!string.IsNullOrEmpty(status)&&!voiceTab)Notice(status,MessageType.Error);
        }
        void DrawTextMotion()
        {
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using(new EditorGUI.DisabledScope(cancel!=null))
                {
                    prompt=EditorGUILayout.TextArea(prompt,GUILayout.MinHeight(64));
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        if(Button(T("Wave","手を振る"))){prompt=T("Wave your right hand, then lower it.","右手を振ってから腕を下ろす．");SaveSettings();}
                        if(Button(T("Bow","お辞儀"))){prompt=T("Bow politely and stand upright.","丁寧にお辞儀してから立ち姿勢に戻る．");SaveSettings();}
                        if(Button(T("Dance","ダンス"))){prompt=T("Dance with rhythmic arm movements.","両腕をリズミカルに動かしながら踊る．");SaveSettings();}
                    }
                    EditorGUILayout.LabelField(T("Duration (seconds)","動作時間（秒）"),EditorStyles.miniLabel);
                    duration=Mathf.Clamp(EditorGUILayout.FloatField(duration),.2f,60);
                    DrawPoseCondition();
                }
                string block=PlaybackBlockReason();
                string reason=block??(string.IsNullOrWhiteSpace(prompt)?T("Enter a motion prompt.","モーション指示を入力してください．"):null);
                if(reason!=null)Notice(reason,MessageType.Warning);
                if(connectionState==ConnectionState.Idle||connectionState==ConnectionState.Failure)
                    if(Button(T("Configure / check server connection","サーバ接続を設定・確認")))Go(Page.Connection);
                if(!verifyTls)EditorGUILayout.LabelField(T("TLS verification OFF (development only)","TLS検証OFF（開発専用）"),EditorStyles.wordWrappedLabel);
                if(Button(T("Generate and play","生成して再生"),true,reason==null))Run(T("Generating motion","モーション生成"),async ct=>{Configure();await player.GenerateAndPlayAsync(prompt,duration,steps,fromCurrentPose:fromPose);vrma=player.LastVrma;previousPlayerVrma=vrma;fileName=T("Generated motion","生成モーション");},T("Motion generated; playback started.","生成完了・再生を開始しました．"));
                if(Button(T("Continuous generation","連続生成を開始"),false,reason==null))Run(T("Continuous generation","連続生成"),async ct=>{Configure();await player.StartContinuousAsync(prompt,duration,steps);},T("Continuous generation ended.","連続生成が終了しました．"),true);
                EditorGUILayout.LabelField(T("Continuous: creates new motions repeatedly until stopped.","連続生成：停止するまで新しい動作を生成します．"),EditorStyles.wordWrappedLabel);
                if(vrma!=null&&Button(T("Open motion files →","生成モーションの保存・反復再生 →")))Go(Page.Files);
                generationDetails=EditorGUILayout.Foldout(generationDetails,T("Advanced generation","生成の詳細設定"),true);
                if(generationDetails)DrawGenerationSettings();
            }
        }
        string VoiceStateLabel()
        {
            switch(voiceState){
                case "checking":return T("Checking Engine voice settings…","Engineの音声設定を確認中…");
                case "connecting":return T("Connecting voice WebSocket…","音声WebSocketに接続中…");
                case "listening":return T("Listening for speech…","発話を待っています…");
                case "speech":return T("Speech detected · recording…","発話を検出・録音中…");
                case "mic_start":return T("Starting microphone…","マイクを準備中…");
                case "monitor":return T("Microphone test · local only","マイクテスト中（ローカルのみ）");
                case "manual":return T("Recording · speak now","録音中・話してください");
                case "queue_full":return T("Queue full; new utterance dropped","待機上限に達したため新しい発話を破棄しました");
                case "processing":return T("Microphone off · processing recording","マイク停止・録音を処理中");
                default:return T("Microphone off","マイク停止");
            }
        }
        void DrawVoice()
        {
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                Notice(T("Speak a motion command, e.g. ‘Wave your right hand’. Audio is sent to your Engine server.","『右手を振って』などと話してください．音声は設定したEngineサーバに送信されます．"));
                EditorGUILayout.LabelField(T("No built-in echo cancellation. Use headphones or an OS-processed microphone.","SDKのエコーキャンセラーは未実装です．ヘッドホンやOS側で処理されたマイクを使用してください．"),EditorStyles.wordWrappedLabel);
                var reason=PlaybackBlockReason();
                string[] devices=Microphone.devices??Array.Empty<string>();
                using(new EditorGUI.DisabledScope(cancel!=null))
                {
                    var names=new System.Collections.Generic.List<string>{T("System default","既定のマイク")};names.AddRange(devices);
                    int selected=Array.IndexOf(devices,voiceDevice)+1;
                    if(!string.IsNullOrEmpty(voiceDevice)&&selected==0){names.Add(voiceDevice+T(" (unavailable)","（未接続）"));selected=names.Count-1;}
                    int next=EditorGUILayout.Popup(T("Microphone","マイク"),selected,names.ToArray());if(next!=selected&&next<=devices.Length)voiceDevice=next==0?"":devices[next-1];
                    int[] rates={0,48000,44100,16000};string[] labels={T("Auto (Unity audio rate)","自動（Unityの音声周波数）"),"48000 Hz","44100 Hz","16000 Hz"};
                    int rateIndex=Math.Max(0,Array.IndexOf(rates,voiceSampleRate));voiceSampleRate=rates[EditorGUILayout.Popup(T("Capture sample rate","録音周波数"),rateIndex,labels)];
                    voiceManual=GUILayout.Toolbar(voiceManual?1:0,new[]{T("Auto (VAD)","自動（VAD）"),T("Manual (REST)","手動（REST）")},GUILayout.Height(26))==1;
                    if(voiceManual)Notice(T("Record once, then click Finish and play. Uses HTTPS REST only (no WebSocket). Maximum 30 seconds.","録音後に『録音終了・生成』を押します．WebSocketを使わずHTTPS RESTで処理します．最大30秒です．"));
                    else Notice(T("Engine detects utterance endings automatically. Keep speaking; new generated motions replace playback. Up to 3 queued commands.","発話終了をEngineが自動検出します．次々に話すと，新しい生成モーションに切り替わります．待機は最大3件です．"));
                    if(!voiceManual)voiceThreshold=EditorGUILayout.Slider(T("VAD threshold","発話検出閾値"),voiceThreshold,.1f,.95f);
                    DrawPoseCondition();
                    if(devices.Length==0)Notice(T("No microphone found. Check OS input settings and permissions.","マイクが見つかりません．OSの音声入力・権限を確認してください．"),MessageType.Warning);
                    if(!voiceActive&&reason==null&&(devices.Length==0||(!string.IsNullOrEmpty(voiceDevice)&&Array.IndexOf(devices,voiceDevice)<0)))reason=T("Select an available microphone.","利用可能なマイクを選択してください．");
                }
                bool hasMic=devices.Length>0&&(string.IsNullOrEmpty(voiceDevice)||Array.IndexOf(devices,voiceDevice)>=0);
                if(!voiceActive&&reason!=null)Notice(reason,MessageType.Warning);
                if(!verifyTls)Notice(T("TLS verification OFF (development only).","TLS検証OFF（開発専用）．"),MessageType.Warning);
                if(EditorApplication.isPaused)Notice(T("Unity is paused. Resume Play Mode before recording.","Unityが一時停止しています．再開してから録音してください．"),MessageType.Warning);
                if(!Application.runInBackground)Notice(T("Run In Background is off. Keep Unity focused while recording, or enable it in Player settings.","Run In BackgroundがOFFです．録音中はUnityを前面にするか，Player設定でONにしてください．"),MessageType.Info);
                if(AudioSettings.outputSampleRate<=0)Notice(T("Unity audio is unavailable. Check Project Settings > Audio.","Unityの音声機能が利用できません．Project Settings → Audioを確認してください．"),MessageType.Warning);
                bool canTest=cancel==null&&Application.isPlaying&&!EditorApplication.isPaused&&hasMic;
                if(!voiceActive&&Button(T("Test microphone (local only)","マイク入力テスト（ローカルのみ）"),false,canTest))StartMicTest();
                if(!voiceActive&&Button(T("Record 5 seconds locally","5秒間ローカル録音"),false,canTest))StartLocalRecording();
                if(!voiceActive&&localMicWav!=null&&Button(T("Save local test WAV…","テスト録音をWAV保存…")))TryAction(()=>{string path=EditorUtility.SaveFilePanel(T("Save local recording","ローカル録音を保存"),"","microphone-test.wav","wav");if(!string.IsNullOrEmpty(path))File.WriteAllBytes(path,localMicWav);});
                if(!voiceActive&&localMicWav!=null&&Button(T("Discard local recording","テスト録音を消去")))localMicWav=null;
                if(!voiceActive&&Button(voiceManual?T("Start recording","録音開始"):T("Start microphone","マイク入力を開始"),true,reason==null&&!EditorApplication.isPaused))StartVoice();
                if(voiceActive)
                {
                    if(!voiceMonitor&&voiceManual&&Button(T("Finish recording and generate","録音終了・生成"),true,voiceRecording&&!voiceFinish))voiceFinish=true;
                    if(Button(T("Stop microphone / cancel","マイク停止・中断"),true)){if(voiceMonitor)cancel?.Cancel();else CancelOrStop();}
                }
                Notice(VoiceStateLabel());
                var rect=GUILayoutUtility.GetRect(1,18,GUILayout.ExpandWidth(true));EditorGUI.ProgressBar(rect,Mathf.Clamp01((20*Mathf.Log10(Mathf.Max(voiceLevel,1e-5f))+60)/60),T("Input peak","入力ピーク")+" "+(20*Mathf.Log10(Mathf.Max(voiceLevel,1e-5f))).ToString("F1")+" dBFS");
                if(voiceStats!=null){
                    var v=voiceStats;double seconds=v.CapturedSamples/(double)v.SampleRate;
                    EditorGUILayout.LabelField(T("Capture: ","入力：")+v.Device+" · "+v.SampleRate+" Hz / "+v.Channels+" ch · "+seconds.ToString("F1")+" s · "+T("peak ","最大 ")+(20*Mathf.Log10(Mathf.Max(v.Peak,1e-5f))).ToString("F1")+" dBFS",EditorStyles.wordWrappedLabel);
                    EditorGUILayout.LabelField(T("Write position / RMS: ","書込位置 / RMS：")+v.WritePosition+" / "+v.BufferSamples+" · "+(20*Mathf.Log10(Mathf.Max(v.Rms,1e-5f))).ToString("F1")+" dBFS",EditorStyles.wordWrappedLabel);
                    if(v.NetworkActive)EditorGUILayout.LabelField(T("PCM sent: ","送信済み：")+v.SentFrames+T(" frames · waiting: "," フレーム・待機：")+v.QueuedFrames+" / 128 ("+(v.QueuedFrames*.032).ToString("F2")+" s)",EditorStyles.wordWrappedLabel);
                    if(seconds>=2&&v.Peak<.001f)Notice(T("Samples arrive but are near silent. Try an explicitly named microphone, a different capture rate, and check Unity Audio / focus. This is not a WebSocket error.","サンプルは到着していますがほぼ無音です．マイクを明示選択し，録音周波数・Unity Audio・フォーカスを確認してください．WebSocketのエラーではありません．"),MessageType.Warning);
                }
                if(!string.IsNullOrEmpty(voiceJob))Notice(voiceJob);
                if(!string.IsNullOrEmpty(voiceError))Notice(voiceError,MessageType.Error);
                if(!string.IsNullOrEmpty(voiceTranscript)){Heading(T("Recognized speech","認識した発話"));EditorGUILayout.LabelField(voiceTranscript,EditorStyles.wordWrappedLabel);}
                if(!string.IsNullOrEmpty(voicePrompt)){Heading(T("Motion command","生成した動作指示"));EditorGUILayout.LabelField(voicePrompt,EditorStyles.wordWrappedLabel);}
                if(vrma!=null&&!voiceActive&&Button(T("Save / replay motion →","生成モーションの保存・再生 →")))Go(Page.Files);
                generationDetails=EditorGUILayout.Foldout(generationDetails,T("Advanced generation","生成の詳細設定"),true);
                if(generationDetails)DrawGenerationSettings();
            }
        }
        void UpdateVoiceStats(VoiceCaptureStats stats){voiceStats=stats;voiceLevel=stats.Level;}
        void StartMicTest()
        {
            if(cancel!=null||!Application.isPlaying)return;
            voiceMonitor=true;voiceActive=true;voiceState="mic_start";voiceLevel=0;voiceStats=null;voiceError=voiceJob=voiceTranscript=voicePrompt="";SaveSettings();
            Run(T("Microphone test","マイク入力テスト"),async ct=>{
                try{await VoiceInput.MonitorAsync(voiceDevice,UpdateVoiceStats,ct,()=>{voiceState="monitor";Repaint();},voiceSampleRate);}
                catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
                catch(Exception e){voiceError=e.Message;throw;}
                finally{voiceMonitor=false;voiceActive=false;voiceLevel=0;voiceState="";Repaint();}
            },T("Microphone test finished.","マイク入力テスト終了．"));
        }
        void StartLocalRecording()
        {
            if(cancel!=null||!Application.isPlaying||EditorApplication.isPaused)return;
            localMicWav=null;voiceMonitor=true;voiceActive=true;voiceState="mic_start";voiceLevel=0;voiceStats=null;voiceError=voiceJob="";SaveSettings();
            Run(T("Local recording","ローカル録音"),async ct=>{
                double begin=0;
                try{localMicWav=await VoiceInput.RecordAsync(voiceDevice,()=>EditorApplication.timeSinceStartup-begin>=5,v=>voiceLevel=v,ct,()=>{begin=EditorApplication.timeSinceStartup;voiceState="monitor";Repaint();},UpdateVoiceStats,voiceSampleRate);voiceJob=T("Local recording ready. Save WAV to inspect it; nothing was sent.","ローカル録音完了．WAVを保存して確認できます．サーバへの送信は行っていません．");}
                catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
                catch(Exception e){voiceError=e.Message;throw;}
                finally{voiceMonitor=false;voiceActive=false;voiceLevel=0;voiceState="";Repaint();}
            },T("Local recording completed.","ローカル録音完了．"));
        }
        void StartVoice()
        {
            if(PlaybackBlockReason()!=null)return;
            voiceMonitor=false;voiceStats=null;voiceActive=true;voiceFinish=false;voiceRecording=false;voiceState="checking";voiceLevel=0;voiceTranscript=voicePrompt=voiceJob=voiceError="";SaveSettings();
            Run(T("Voice control","音声操作"),async ct=>{
                try{
                    Configure();var target=player;var api=target.CreateClient();
                    var session=target.GetComponent<SharedPoseSession>();if(session!=null&&session.mode!=BehaviorMode.Off)session.SetBehavior(BehaviorMode.Off);
                    api.TimeoutSeconds=30;var voiceStatus=await api.VoiceStatusAsync(ct);api.TimeoutSeconds=180;if(voiceStatus.Value<bool?>("configured")!=true)throw new IOException("Engine voice API is not configured (VOICE_ENABLED / ASR / LLM settings)");
                    async Task Process(byte[] audio,CancellationToken token)
                    {
                        token.ThrowIfCancellationRequested();if(target==null||!target.isActiveAndEnabled||!Application.isPlaying)throw new InvalidOperationException("Voice target no longer available");
                        voiceJob=T("Recognizing speech and preparing command…","音声認識・動作指示を解析中…");voiceTranscript=voicePrompt="";Repaint();
                        var plan=await api.PrepareVoiceAsync(audio,inputLanguage,outputLanguage,token);token.ThrowIfCancellationRequested();
                        voiceTranscript=plan.Transcript;voicePrompt=plan.IsMotion?plan.DisplayPrompt:"";
                        if(!plan.IsMotion){voiceJob=T("Not a motion command. No motion generated.","動作指示ではないため生成しません．");Repaint();return;}
                        if(target==null||!target.isActiveAndEnabled||!Application.isPlaying)throw new InvalidOperationException("Voice target no longer available");
                        voiceJob=T("Generating motion…","モーション生成中…");Repaint();
                        // The prepare endpoint returns an English prompt, even for Japanese speech.
                        var request=new GenerationRequest{Input=plan.Prompt,Duration=Mathf.Clamp(plan.Duration,.2f,60),Steps=steps,Model=target.generationModel,LowLatency=target.lowLatency,Language="en",OutputLanguage=outputLanguage};
                        await target.GenerateAndPlayAsync(request,fromCurrentPose:fromPose,ct:token);token.ThrowIfCancellationRequested();
                        vrma=target.LastVrma;previousPlayerVrma=vrma;fileName="voice.vrma";voiceJob=T("Motion generated; playback started.","生成完了・再生を開始しました．");Repaint();
                    }
                    if(voiceManual){voiceState="mic_start";var audio=await VoiceInput.RecordAsync(voiceDevice,()=>voiceFinish||target==null||!target.isActiveAndEnabled||!Application.isPlaying,v=>voiceLevel=v,ct,()=>{voiceState="manual";voiceRecording=true;Repaint();},UpdateVoiceStats,voiceSampleRate);voiceRecording=false;voiceState="processing";voiceLevel=0;await Process(audio,ct);}
                    else await VoiceInput.ListenAsync(api,voiceDevice,voiceThreshold,v=>{voiceState=v;Repaint();},v=>{voiceLevel=v;if(target==null||!target.isActiveAndEnabled||!Application.isPlaying)throw new InvalidOperationException("Voice target no longer available");},Process,ct,UpdateVoiceStats,voiceSampleRate);
                }catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
                catch(Exception e){voiceError=e.Message;voiceJob="";throw;}
                finally{if(ct.IsCancellationRequested)voiceJob=T("Stopped / cancelled.","停止・中断しました．");voiceActive=false;voiceRecording=false;voiceLevel=0;voiceState="";Repaint();}
            },T("Voice operation finished.","音声操作が終了しました．"));
        }
        void DrawPoseCondition()
        {
            fromPose=EditorGUILayout.ToggleLeft(T("Generate from current pose","現在の姿勢から生成する"),fromPose);
            EditorGUILayout.LabelField(T("Shared by text, voice and file generation. When enabled, continuous generation uses the previous motion's end pose.","テキスト・音声・ファイル生成で共通です．ONの場合，連続生成では先行モーションの終端姿勢を使います．"),EditorStyles.wordWrappedLabel);
        }
        void DrawGenerationSettings()
        {
            using(new EditorGUI.DisabledScope(cancel!=null))
            {
                steps=EditorGUILayout.IntSlider("Steps",steps,1,10);
                inputLanguage=EditorGUILayout.TextField(T("Input language","入力言語"),inputLanguage);
                outputLanguage=EditorGUILayout.TextField(T("Output language","出力言語"),outputLanguage);
                sse=EditorGUILayout.ToggleLeft(T("Use SSE streaming","SSEストリーミング"),sse);
                using(new EditorGUI.DisabledScope(!sse))progressive=EditorGUILayout.ToggleLeft(T("Progressive playback (experimental)","逐次再生（実験的）"),progressive);
                if(!sse)progressive=false;
            }
        }
        void DrawPlaybackSettings()
        {
            if(!IsScenePlayer(player)){Notice(T("Select a character first.","先に対象を選択してください．"));return;}
            // SerializedObject provides Undo, dirty tracking and prefab overrides in Edit Mode.
            var serialized=new SerializedObject(player);serialized.Update();
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                Prop(serialized,"speed",T("Speed","再生速度"));
                Prop(serialized,"crossFadeSeconds",T("Crossfade (seconds)","遷移時間（秒）"));
                Prop(serialized,"weight",T("Blend weight","ブレンド重み"));
                Prop(serialized,"bodyRegion",T("Body region","身体部位"));
                Prop(serialized,"blend",T("Blend mode","ブレンド方式"));
                Prop(serialized,"movement",T("Movement","移動方式"));
                Prop(serialized,"holdLastPose",T("Hold last pose","最終姿勢を維持"));
                Prop(serialized,"prebufferSeconds",T("Prebuffer (seconds)","先読みバッファ（秒）"));
            }
            serialized.ApplyModifiedProperties();
            EditorGUILayout.LabelField(Application.isPlaying?T("Play Mode changes are temporary.","Play Mode中の変更は一時的です．"):T("Save the scene to retain these character settings.","設定を保持するにはシーンを保存してください．"),EditorStyles.wordWrappedLabel);
        }
        static void Prop(SerializedObject obj,string name,string label){var prop=obj.FindProperty(name);if(prop!=null)EditorGUILayout.PropertyField(prop,new GUIContent(label));}
        void LoadVrma(string path)
        {
            if(new FileInfo(path).Length>VrmaCodec.MaxBytes)throw new IOException("VRMA too large");
            var bytes=File.ReadAllBytes(path);VrmaCodec.Read(bytes);vrma=bytes;fileName=Path.GetFileName(path);SetResult(T("Loaded: ","読み込みました：")+fileName);
        }
        void DrawFiles()
        {
            Heading(T("Motion files","モーションファイル"),T("Generate, load, replay, recognize or export a VRMA.","VRMAの生成・読み込み・再生・認識・書き出しを行います．"));
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using(new EditorGUI.DisabledScope(cancel!=null))
                {
                    if(Button(T("Open VRMA…","VRMAを開く…"),true))TryAction(()=>{var path=EditorUtility.OpenFilePanel("VRMA","","vrma");if(!string.IsNullOrEmpty(path))LoadVrma(path);});
                    if(Button(T("Load bundled test motion","同梱テストモーションを読み込む")))TryAction(()=>{var package=UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/jp.takago.motionai/package.json");if(package==null)throw new IOException("Package path unavailable");LoadVrma(Path.Combine(package.resolvedPath,"Samples~","QuickStart","test-wave.vrma"));});
                    if(Button(T("Use latest generated motion","最新の生成モーションを使用"),false,IsScenePlayer(player)&&player.LastVrma!=null)){vrma=player.LastVrma;previousPlayerVrma=vrma;fileName=T("Last motion","最新モーション");SetResult(T("Latest motion selected.","最新モーションを選択しました．"));}
                }
                if(vrma!=null)EditorGUILayout.LabelField((string.IsNullOrEmpty(fileName)?"VRMA":fileName)+$"  ({vrma.Length/1024f:F1} KiB)",EditorStyles.wordWrappedLabel);
                else Notice(T("No VRMA loaded.","VRMAが読み込まれていません．"));
                var reason=PlaybackBlockReason();
                if(vrma!=null&&reason!=null){Notice(reason,MessageType.Warning);if(Button(T("Set up playback target","再生対象を設定")))Go(Page.Motion);}
                using(new EditorGUILayout.HorizontalScope())
                {
                    if(Button(T("Play","再生"),true,vrma!=null&&reason==null))TryAction(()=>{player.PlayVrma(vrma);previousPlayerVrma=vrma;SetResult(T("Playback started.","再生を開始しました．"));});
                    if(Button(T("Loop","反復再生"),false,vrma!=null&&reason==null))TryAction(()=>{player.PlayVrma(vrma,true);previousPlayerVrma=vrma;SetResult(T("Loop playback started.","反復再生を開始しました．"));});
                }
                if(Button(T("Save VRMA…","VRMAを保存…"),false,vrma!=null&&cancel==null))Save("vrma","motion",p=>File.WriteAllBytes(p,vrma));
                if(Button(T("Recognize motion","モーションを認識"),false,vrma!=null&&cancel==null))Run(T("Recognizing motion","モーション認識"),async ct=>{var j=await Client().DescribeAsync(vrma,ct:ct,outputLanguage:outputLanguage);description=j.Value<string>("text")??j.ToString();},T("Recognition completed.","認識が完了しました．"));
                if(!string.IsNullOrEmpty(description)){EditorGUILayout.LabelField(T("Recognition result","認識結果"),EditorStyles.boldLabel);EditorGUILayout.SelectableLabel(description,EditorStyles.wordWrappedLabel,GUILayout.MinHeight(48),GUILayout.Height(Mathf.Clamp(EditorStyles.wordWrappedLabel.CalcHeight(new GUIContent(description),Mathf.Max(100,position.width-45)),48,180)));if(Button(T("Copy recognition result","認識結果をコピー")))EditorGUIUtility.systemCopyBuffer=description;}
            }
            Gap();Heading(T("Generate without playback","再生せずに生成"));
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using(new EditorGUI.DisabledScope(cancel!=null))
                {
                    prompt=EditorGUILayout.TextArea(prompt,GUILayout.MinHeight(50));
                    duration=Mathf.Clamp(EditorGUILayout.FloatField(T("Duration (seconds)","動作時間（秒）"),duration),.2f,60);
                    DrawPoseCondition();
                    if(fromPose&&(TargetRig==null||!TargetRig.Calibrated))Notice(T("No calibrated target: file generation will use no pose condition.","記録済みの対象がないため，ファイル生成では姿勢条件を使用しません．"),MessageType.Warning);
                    if(Button(T("Generate VRMA","VRMAを生成"),true,!string.IsNullOrWhiteSpace(prompt)))Run(T("Generating VRMA","VRMA生成"),async ct=>{var r=Request();var rig=TargetRig;if(fromPose&&rig!=null&&rig.Calibrated)r.InitialPose=rig.CapturePose();var b=sse?await Client().GenerateStreamAsync(r,j=>{streamStatus=j.Value<string>("type")??"stream";Repaint();},ct):await Client().GenerateAsync(r,ct);VrmaCodec.Read(b);vrma=b;fileName=T("Generated motion","生成モーション");},T("VRMA generated. Ready to save or play.","VRMAを生成しました．保存・再生できます．"));
                    if(Button(T("Generate from WAV audio…","WAV音声から生成…")))TryAction(()=>{var path=EditorUtility.OpenFilePanel("Audio file","","wav");if(!string.IsNullOrEmpty(path))Run(T("Generating from audio","音声から生成"),async ct=>{if(new FileInfo(path).Length>16*1024*1024)throw new IOException("Audio exceeds 16 MiB");var rig=TargetRig;Pose initial=fromPose&&rig!=null&&rig.Calibrated?rig.CapturePose():null;var b=await Client().GenerateVoiceAsync(File.ReadAllBytes(path),Path.GetFileName(path),steps,inputLanguage,outputLanguage,initialPose:initial,ct:ct);VrmaCodec.Read(b);vrma=b;fileName=Path.GetFileNameWithoutExtension(path)+".vrma";},T("Audio motion generated.","音声モーションを生成しました．"));});
                    if(Button(T("Generation settings →","生成設定を開く"))){generationDetails=true;Go(Page.Motion);}
                }
            }
            Gap();clipDetails=EditorGUILayout.Foldout(clipDetails,T("AnimationClip conversion","AnimationClip変換"),true);
            if(clipDetails)
            {
                var rig=TargetRig;bool canConvert=rig!=null&&rig.Calibrated&&!EditorApplication.isPlayingOrWillChangePlaymode&&cancel==null;
                Notice(T("Requires a calibrated target in Edit Mode. Exported .anim uses target-specific Transform curves, not Humanoid muscle curves.","Edit ModeでTポーズ記録済みの対象が必要です．.animは対象専用Transformカーブであり，Humanoid Muscle形式ではありません．"));
                if(Button(T("Export target-specific .anim…","対象専用 .anim を保存…"),false,canConvert&&vrma!=null))TryAction(()=>{var path=EditorUtility.SaveFilePanelInProject("Save AnimationClip","motion","anim","Save target-specific transform clip");if(!string.IsNullOrEmpty(path)){var a=MotionClipTools.ToTransformClip(VrmaCodec.Read(vrma),rig);AssetDatabase.CreateAsset(a,AssetDatabase.GenerateUniqueAssetPath(path));AssetDatabase.SaveAssets();SetResult(T("AnimationClip saved.","AnimationClipを保存しました．"));}});
                clip=(AnimationClip)EditorGUILayout.ObjectField("AnimationClip",clip,typeof(AnimationClip),false);
                if(Button(T("Convert clip to VRMA (experimental)","Clip → VRMA（実験的）"),false,canConvert&&clip!=null))TryAction(()=>{vrma=MotionClipTools.ToVrma(clip,rig);fileName=clip.name+".vrma";SetResult(T("Converted. Save VRMA above.","変換しました．上のVRMA保存を押してください．"));});
            }
            if(operationError)Notice(status,MessageType.Error);
        }
        void DrawBehavior()
        {
            Heading(T("Shared pose session","共通姿勢セッション"),T("Send the character pose to Engine for recognition and autonomous behavior.","キャラクターの姿勢をEngineに送り，認識や自律動作に利用します．"));
            var session=IsScenePlayer(player)?player.GetComponent<SharedPoseSession>():null;
            var reason=PlaybackBlockReason();
            if(reason!=null&&(session==null||!session.Running)){Notice(reason,MessageType.Warning);if(Button(T("Set up playback target","再生対象を設定")))Go(Page.Motion);}
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using(new EditorGUI.DisabledScope((session!=null&&session.Running)||cancel!=null))
                {
                    EditorGUI.BeginChangeCheck();
                    liveRecognition=EditorGUILayout.ToggleLeft(T("Enable live motion recognition","連続モーション認識を有効にする"),liveRecognition);
                    if(liveRecognition){poseWindow=Mathf.Round(EditorGUILayout.Slider(T("Recognition window (s)","認識ウィンドウ（秒）"),poseWindow,.2f,9.8f)*20)/20;poseHop=Mathf.Round(EditorGUILayout.Slider(T("Recognition hop (s)","認識間隔（秒）"),Mathf.Min(poseHop,poseWindow),.2f,poseWindow)*20)/20;}
                    poseAckTimeout=EditorGUILayout.Slider(T("ACK timeout (s)","ACK受信の有効期限（秒）"),poseAckTimeout,.5f,3);
                    poseAckWait=EditorGUILayout.Slider(T("Wait for fresh ACK (s)","新しいACKの待ち時間（秒）"),poseAckWait,0,1);
                    if(Button(T("Reset pose settings","姿勢セッション設定を初期値に戻す"))){poseWindow=4;poseHop=2;poseAckTimeout=1.25f;poseAckWait=.75f;GUI.changed=true;}
                    if(EditorGUI.EndChangeCheck())SaveSettings();
                }
                if(Button(T("Connect pose session","姿勢セッションを接続"),true,reason==null&&(session==null||!session.Running)))TryAction(()=>{Configure();if(session==null)session=player.gameObject.AddComponent<SharedPoseSession>();session.recognize=liveRecognition;session.outputLanguage=outputLanguage;session.window=poseWindow;session.hop=poseHop;session.ackTimeout=poseAckTimeout;session.ackWait=poseAckWait;ConnectPose(session);});
                if(session!=null)
                {
                    Notice(session.Status,session.Status.StartsWith("Error")?MessageType.Error:MessageType.Info);
                    if(Button(T("Disconnect","姿勢セッションを切断"),false,session.Running))session.Disconnect();
                    if(!string.IsNullOrEmpty(session.Caption)){Heading(T("Recognition","認識結果"));Notice(session.Caption);}
                }
            }
            Gap();Heading(T("Autonomous behavior (experimental)","自律動作（実験的）"));
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var modes=new[]{T("Off","停止"),T("Recovery","立位復帰"),T("Autonomous","自律動作")};
                behaviorMode=(BehaviorMode)EditorGUILayout.Popup(T("Mode","モード"),(int)behaviorMode,modes);
                EditorGUILayout.LabelField(T("Behavior policy","行動指針"));policy=EditorGUILayout.TextArea(policy,GUILayout.MinHeight(50));
                bool ready=session!=null&&session.Connected&&session.SupportsBehavior&&(behaviorMode==BehaviorMode.Off||(session.recognize&&session.IsFresh));
                if(!ready)Notice(T("For autonomous behavior, connect with live recognition enabled and wait for a fresh pose acknowledgement.","自律動作には連続認識を有効にして接続し，新しい姿勢ACKを待つ必要があります．"));
                if(Button(T("Apply behavior","自律モードを適用"),true,ready&&cancel==null))TryAction(()=>{session.SetBehavior(behaviorMode,policy);SetResult(T("Behavior request sent.","自律モードの要求を送信しました．"));});
                if(session!=null&&session.Connected){EditorGUILayout.LabelField(T("Active mode","現在のモード"),modes[(int)session.mode]);DrawBehaviorDiagnostics(session);}
                if(behaviorMode!=BehaviorMode.Off&&IsScenePlayer(player)&&!player.holdLastPose)Notice(T("Hold Last Pose is off. Returning to the Animator baseline between motions can invalidate prefetched transitions.","最終姿勢を維持がOFFです．待機姿勢に戻ると先読みしたモーションとの接続が合わなくなる場合があります．"),MessageType.Warning);
                Notice(T("Manual motion commands, starting voice input or Stop turn autonomous mode off. Reapply the mode to resume.","手動のモーション指示・音声入力開始・停止操作で自律モードはOFFになります．再開するにはモードを適用してください．"));
            }
            if(operationError)Notice(status,MessageType.Error);
        }
        string BehaviorStage(string stage)
        {
            switch(stage){
                case "recognition":return T("Waiting for motion recognition","姿勢認識待ち");
                case "stale_recognition":return T("Waiting for fresh recognition","新しい姿勢認識待ち");
                case "pose":return T("Waiting for pose data","姿勢データ待ち");
                case "planning":return T("Planning action","行動計画中");
                case "generation":return T("Generating motion","モーション生成中");
                case "prefetch_planning":return T("Planning next action","次の行動を計画中");
                case "prefetch_generation":return T("Generating next motion","次の動作を先読み生成中");
                case "prefetched":return T("Next motion ready","次の動作を準備済み");
                case "reconditioning":return T("Regenerating from actual pose","実際の姿勢に合わせて再生成中");
                case "playback":return T("Playing motion","モーション再生中");
                case "busy":return T("Waiting for current playback","現在の再生・処理の終了待ち");
                case "waiting":return T("Waiting / planned pause","待機中（計画上の休止を含む）");
                default:return string.IsNullOrEmpty(stage)?T("Waiting for Engine status","Engineの状態通知待ち"):stage;
            }
        }
        static string AgeText(double age)=>double.IsInfinity(age)?"—":age.ToString("F3")+" s";
        static JToken AgeJson(double age)=>double.IsInfinity(age)?JValue.CreateNull():new JValue(age);
        void DrawBehaviorDiagnostics(SharedPoseSession session)
        {
            string stage=session.BehaviorStatus?.Value<string>("stage")??"",detail=session.BehaviorStatus?.Value<string>("detail")??"";
            var j=session.BehaviorStatus;

            Heading(T("Autonomous status","自律動作の状態"));
            Notice(BehaviorStage(stage)+(stage.Length>0?"  ("+session.StageAge.ToString("F1")+" s)":"")+(detail.Length>0?"\n"+detail:""));
            if(j!=null){
                foreach(var pair in new[]{("current_prompt",T("Current motion","現在の動作")),("next_prompt",T("Next motion","次の動作")),("goal",T("Goal","目標"))}){
                    string value=j.Value<string>(pair.Item1);if(!string.IsNullOrEmpty(value)){EditorGUILayout.LabelField(pair.Item2,EditorStyles.miniLabel);EditorGUILayout.LabelField(value,EditorStyles.wordWrappedLabel);}}
            }
            EditorGUILayout.LabelField(T("ACK receipt age","ACK受信後の経過時間"),AgeText(session.PoseAckAge));
            EditorGUILayout.LabelField(T("Acknowledged pose age","ACK済み姿勢の経過時間"),AgeText(session.AcknowledgedPoseAge));
            EditorGUILayout.LabelField(T("Capture to ACK latency","姿勢取得からACK受信まで"),AgeText(session.PoseAckTransit));
            EditorGUILayout.LabelField(T("Local capture age","最新の姿勢取得からの時間"),AgeText(session.PoseCaptureAge));
            EditorGUILayout.LabelField(T("Deferred / recovered motions","ACK待機 / 待機後の再生"),$"{session.DeferredMotions} / {session.RecoveredMotions}");
            if(session.WaitingForAck)Notice(T("Motion received; waiting for a fresh ACK: ","モーション受信済み・新しいACKを待機中：")+AgeText(session.AckWaitAge));
            if(!session.IsFresh&&!session.WaitingForAck)Notice(T("No fresh pose acknowledgement. Check pose streaming and Game view focus.","新しい姿勢ACKがありません．姿勢送信とGameビューのフォーカスを確認してください．"),MessageType.Warning);
            EditorGUILayout.LabelField(T("Pose captured / sent / ACK seq","姿勢取得 / 送信 / ACK番号"),$"{session.PoseFramesCaptured} / {session.PoseFramesSent} / {session.LastAcknowledgedSequence}");
            EditorGUILayout.LabelField(T("Motion accepted / finished / rejected","動作受信 / 完了 / 拒否"),$"{session.AcceptedMotions} / {session.FinishedMotions} / {session.RejectedMotions}");
            if(!string.IsNullOrEmpty(session.LastRejection))Notice(T("Last motion rejection: ","直近の動作拒否理由：")+session.LastRejection+" (ACK: "+AgeText(session.LastRejectedAckAge)+", pose: "+AgeText(session.LastRejectedPoseAge)+")",MessageType.Warning);
            if(!string.IsNullOrEmpty(session.LastBehaviorError))Notice(T("Last Engine error: ","直近のEngineエラー：")+session.LastBehaviorError,MessageType.Warning);
            if(session.mode==BehaviorMode.Off&&session.LastModeChange=="manual_motion_or_stop")Notice(T("Autonomy stopped by manual motion or Stop.","手動動作または停止操作で自律動作が解除されました．"));
            var metrics=j?["metrics"] as JObject;
            if(metrics!=null){foreach(var pair in new[]{("recognition_seconds",T("Recognition","認識")),("planning_seconds",T("Planning","計画")),("generation_seconds",T("Generation","生成")),("gap_seconds",T("Inter-motion gap","動作間の待ち時間"))}){var v=metrics.Value<double?>(pair.Item1);if(v.HasValue)EditorGUILayout.LabelField(pair.Item2,v.Value.ToString("F2")+" s");}}
            if(Button(T("Copy behavior diagnostics","自律動作の診断情報をコピー"))){
                var safe=new JObject{["mode"]=session.mode.ToString(),["connection"]=session.Status,["stage"]=stage,["detail"]=detail,["stage_seconds"]=session.StageAge,["pose_ack_age"]=AgeJson(session.PoseAckAge),["acknowledged_pose_age"]=AgeJson(session.AcknowledgedPoseAge),["pose_ack_transit"]=AgeJson(session.PoseAckTransit),["pose_capture_age"]=AgeJson(session.PoseCaptureAge),["ack_timeout"]=session.ackTimeout,["ack_wait"]=session.ackWait,["recognition_window"]=session.window,["recognition_hop"]=session.hop,["waiting_for_ack"]=session.WaitingForAck,["deferred"]=session.DeferredMotions,["recovered"]=session.RecoveredMotions,["last_rejected_ack_age"]=AgeJson(session.LastRejectedAckAge),["last_rejected_pose_age"]=AgeJson(session.LastRejectedPoseAge),["captured"]=session.PoseFramesCaptured,["sent"]=session.PoseFramesSent,["ack_seq"]=session.LastAcknowledgedSequence,["accepted"]=session.AcceptedMotions,["finished"]=session.FinishedMotions,["rejected"]=session.RejectedMotions,["last_rejection"]=session.LastRejection,["last_error"]=session.LastBehaviorError,["last_mode_change"]=session.LastModeChange,["metrics"]=metrics?.DeepClone()??new JObject()};
                EditorGUIUtility.systemCopyBuffer=safe.ToString();
            }
        }
        void DrawConnection()
        {
            Heading(T("Server connection","サーバ接続"));
            Notice(T("One connection for all Demo-controlled characters. MotionPlayer Inspector connection fields are only for standalone scripts/builds.","Demoで操作する全キャラクターに共通の接続設定です．MotionPlayerのInspectorの接続設定は単独実行・ビルド用です．"));
            var oldUrl=url;var oldKey=key;var oldLan=lan;var oldVerify=verifyTls;
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using(new EditorGUI.DisabledScope(cancel!=null))
                {
                    EditorGUILayout.LabelField("API Base URL",EditorStyles.miniLabel);url=EditorGUILayout.TextField(url);
                    try{var resolved=MotionApiClient.NormalizeBaseUrl(url);if(resolved!=url)EditorGUILayout.LabelField(T("Resolved: ","接続先：")+resolved,EditorStyles.wordWrappedLabel);}catch(ArgumentException){Notice(T("Enter a valid HTTP(S) base URL.","有効なHTTP(S) URLを入力してください．"),MessageType.Warning);}
                    EditorGUILayout.LabelField("Bearer token",EditorStyles.miniLabel);key=EditorGUILayout.PasswordField(key);
                    bool remember=EditorGUILayout.ToggleLeft(T("Remember token (unencrypted)","キーを永続保存（暗号化なし）"),rememberKey);
                    if(remember&&!rememberKey)remember=EditorUtility.DisplayDialog(T("Save API token?","APIキーを保存しますか？"),T("EditorPrefs is not encrypted. Use a restricted motion token.","EditorPrefsに平文で保存します．権限を限定したモーションキーを使用してください．"),T("Save","保存"),T("Cancel","キャンセル"));
                    rememberKey=remember;if(Button(T("Clear token","キーを消去"))){key="";rememberKey=false;SaveSettings();}
                    if(oldUrl!=url&&!SameOrigin(oldUrl,url))verifyTls=true;
                    securityDetails=EditorGUILayout.Foldout(securityDetails,T("Security settings","通信・セキュリティ設定")+(verifyTls?" (TLS ON)":" (TLS OFF)"),true);
                    if(securityDetails)
                    {
                        lan=EditorGUILayout.ToggleLeft(T("Allow trusted LAN HTTP","信頼できるLANのHTTPを許可"),lan);
                        bool verify=EditorGUILayout.ToggleLeft(T("Verify TLS certificate","TLS証明書を検証する"),verifyTls);
                        if(!verify&&verifyTls)verify=!EditorUtility.DisplayDialog(T("Disable TLS verification?","TLS証明書の検証を無効にしますか？"),T("Development only. The server identity is not verified and your token could be intercepted.","開発・診断専用です．サーバの真正性が確認できず，APIキーを盗まれる危険があります．"),T("Disable verification","検証を無効にする"),T("Keep verification","検証を維持"));
                        verifyTls=verify;
                    }
                    if(!verifyTls)Notice(T("TLS verification is OFF. Development only.","TLS証明書の検証が無効です．開発・診断専用です．"),MessageType.Warning);
                }
                bool changed=oldUrl!=url||oldKey!=key||oldLan!=lan||oldVerify!=verifyTls;
                if(changed){SetResult(T("Connection settings changed; check again.","接続設定を変更しました．再確認してください．"));connectionState=ConnectionState.Idle;healthVerified=false;connectionDetails="";connectionTarget="";engineDefaults="";if(IsScenePlayer(player)&&Application.isPlaying){player.GetComponent<SharedPoseSession>()?.Disconnect();player.ClearStudioConnection();}}
                if(Button(T("Check connection","接続確認"),true,cancel==null))RunConnection(false);
                if(Button(T("Check models","モデル一覧確認"),false,cancel==null))RunConnection(true);
                if(Button(T("Check voice WebSocket","音声WebSocket確認"),false,cancel==null))RunSocketCheck(true);
                if(Button(T("Check pose WebSocket","姿勢WebSocket確認"),false,cancel==null))RunSocketCheck(false);
                DrawConnectionResult();
                EditorGUILayout.LabelField(T("Saved automatically per project. Blank token uses MOTION_API_KEY, if set.","設定はプロジェクトごとに自動保存されます．キー空欄時はMOTION_API_KEYを使用します．"),EditorStyles.wordWrappedLabel);
            }
            Gap();Heading(T("Standalone / build (optional)","単独実行・ビルド用（任意）"));
            Notice(T("Demo uses its own project preferences. To share the URL in a built application, explicitly create/update a runtime profile. The API token is never copied; TLS verification defaults to ON in the profile.","Demoはプロジェクトごとの設定を使用します．ビルドでも共通URLを使用する場合だけ，下のボタンで共通設定を作成します．APIキーはコピーせず，TLS検証はONにします．"));
            if(Button(T("Save URL as shared runtime profile…","URLをビルド用共通設定に保存…"),false,cancel==null&&!Application.isPlaying))TryAction(()=>MotionPlayerInspector.SaveRuntimeProfile(url));
            Gap();Heading(T("Engine configuration","Engine設定"));
            if(Button(T("Read Engine defaults","Engine標準設定を取得"),false,cancel==null))Run(T("Reading Engine defaults","標準設定を取得"),async ct=>engineDefaults=(await Client().DefaultsAsync(ct)).ToString(),T("Engine defaults received.","Engine標準設定を取得しました．"));
            if(!string.IsNullOrEmpty(engineDefaults)){EditorGUILayout.SelectableLabel(engineDefaults,EditorStyles.wordWrappedLabel,GUILayout.MinHeight(100),GUILayout.Height(150));if(Button(T("Copy defaults","標準設定をコピー")))EditorGUIUtility.systemCopyBuffer=engineDefaults;}
            if(operationError&&connectionState!=ConnectionState.Failure)Notice(status,MessageType.Error);
        }
        void OnGUI()
        {
            ObserveLatest();EditorGUI.BeginChangeCheck();
            DrawHeader();
            var drawnPage=page;
            pageScroll[(int)drawnPage]=EditorGUILayout.BeginScrollView(pageScroll[(int)drawnPage],GUILayout.ExpandHeight(true));
            switch(drawnPage){case Page.Motion:DrawMotion();break;case Page.Files:DrawFiles();break;case Page.Behavior:DrawBehavior();break;case Page.Connection:DrawConnection();break;}
            EditorGUILayout.EndScrollView();
            DrawFooter();
            if(EditorGUI.EndChangeCheck())SaveSettings();
        }
    }
}
