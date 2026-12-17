using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace MotionAI
{
    public enum BehaviorMode { Off, Recovery, Autonomous }
    // Native Unity player/editor only. One socket per calibrated avatar; no background Unity API calls.
    [DefaultExecutionOrder(11000),DisallowMultipleComponent,RequireComponent(typeof(MotionPlayer))]
    public sealed class SharedPoseSession : MonoBehaviour
    {
        [Range(5,60)] public int sampleHz=20;
        public bool recognize;
        [Range(.2f,9.8f)] public float window=4,hop=2;
        public string recognitionModel="mg-motionllm-m2t",outputLanguage="ja";
        public BehaviorMode mode {get;private set;}
        public string Policy {get;private set;}="";
        public string SessionId {get;private set;}
        public string Status {get;private set;}="Disconnected";
        public string Caption {get;private set;}="";
        public JObject BehaviorStatus {get;private set;}
        public bool Connected=>SessionId!=null;
        public bool Running=>life!=null;
        public double PoseAckAge=>ackAt<0?double.PositiveInfinity:Math.Max(0,Time.realtimeSinceStartupAsDouble-ackAt);
        public bool IsFresh=>Connected&&PoseAckAge<.75;
        public long PoseFramesCaptured=>seq;
        public long PoseFramesSent {get;private set;}
        public long LastAcknowledgedSequence=>lastAckSeq;
        public int AcceptedMotions {get;private set;}
        public int FinishedMotions {get;private set;}
        public int RejectedMotions {get;private set;}
        public string LastRejection {get;private set;}="";
        public string LastBehaviorError {get;private set;}="";
        public string LastModeChange {get;private set;}="";
        public double StageAge=>stageAt<0?0:Math.Max(0,Time.realtimeSinceStartupAsDouble-stageAt);
        double stageAt=-1;
        public bool SupportsBehavior {get;private set;}
        public bool SupportsPrefetch {get;private set;}
        public event Action<JObject> Message;
        public event Action<string> Failed;
        MotionPlayer player;CancellationTokenSource life;WebSocket socket;
        Vector3 origin;Quaternion basis;double started,ackAt=-1,nextSample,nextControl;long seq,revision,lastAckSeq;bool sessionRecognizes;
        string playingId;long playingRevision;bool ownsMotion,userDisconnect;
        JObject latestFrame;HumanoidRig activeRig;int calibrationRevision;Animator activeAnimator;Avatar activeAvatar;
        readonly Queue<JObject> controls=new Queue<JObject>();
        void Awake(){player=GetComponent<MotionPlayer>();player.ManualMotionRequested+=Manual;player.PlaybackFinished+=Finished;}
        void OnDisable(){Disconnect();}
        void OnDestroy(){Disconnect();if(player!=null){player.ManualMotionRequested-=Manual;player.PlaybackFinished-=Finished;}}
        public void SetBehavior(BehaviorMode value,string policy="")
        {
            if(value!=BehaviorMode.Off&&(!IsFresh||!SupportsBehavior||!sessionRecognizes))throw new InvalidOperationException("Connect with recognition enabled to an Engine supporting behavior-v1 first");
            if((policy??"").Length>2000)throw new ArgumentException("Behavior policy exceeds 2000 characters");InterruptOwned();revision++;mode=value;Policy=policy??"";nextControl=0;BehaviorStatus=null;stageAt=-1;LastBehaviorError="";LastModeChange="explicit_mode_change";
        }
        void Manual(){if(mode!=BehaviorMode.Off||ownsMotion){Ack("stopped");revision++;mode=BehaviorMode.Off;nextControl=0;BehaviorStatus=null;stageAt=-1;LastModeChange="manual_motion_or_stop";}}
        void InterruptOwned(){if(!ownsMotion)return;Ack("stopped");player.StopEngineMotion();}
        void Finished(){if(ownsMotion){FinishedMotions++;Ack("finished");nextControl=0;}}
        void Ack(string status){if(!ownsMotion)return;QueueAck(playingId,playingRevision,status);ownsMotion=false;playingId=null;}
        void QueueAck(string id,long rev,string status){if(controls.Count>=32)throw new IOException("Control queue full");controls.Enqueue(new JObject{["type"]="behavior_ack",["id"]=id,["revision"]=rev,["status"]=status});}
        public void Disconnect(){if(life==null)return;InterruptOwned();mode=BehaviorMode.Off;userDisconnect=true;life.Cancel();socket?.Abort();SessionId=null;ackAt=-1;Status="Disconnected";}
        public async Task ConnectAsync()
        {
            if(life!=null)throw new InvalidOperationException("Session already running or closing");
            if(player==null)player=GetComponent<MotionPlayer>();var rig=player.GetComponent<HumanoidRig>();if(!rig.Calibrated)throw new InvalidOperationException("Capture T-pose first");
            var api=player.CreateClient();var c=new CancellationTokenSource();life=c;WebSocket ws=null;controls.Clear();userDisconnect=false;latestFrame=null;activeRig=rig;calibrationRevision=rig.CalibrationRevision;activeAnimator=rig.animator;activeAvatar=activeAnimator.avatar;mode=BehaviorMode.Off;revision=0;seq=0;lastAckSeq=-1;ackAt=-1;SupportsBehavior=false;SupportsPrefetch=false;sessionRecognizes=recognize;Caption="";BehaviorStatus=null;stageAt=-1;PoseFramesSent=0;AcceptedMotions=FinishedMotions=RejectedMotions=0;LastRejection=LastBehaviorError=LastModeChange="";Status="Connecting";
            try{
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(c.Token)){deadline.CancelAfter(TimeSpan.FromSeconds(15));try{ws=await api.ConnectSocketAsync(false,deadline.Token);socket=ws;}catch(OperationCanceledException)when(!c.IsCancellationRequested){throw new TimeoutException("Pose WebSocket handshake timed out: "+api.PoseSocketUri());}}
                origin=rig.Root.position;basis=rig.Root.rotation;started=Time.realtimeSinceStartupAsDouble;nextSample=started;nextControl=0;
                var start=new JObject{["type"]="start",["version"]=1,["recognize"]=sessionRecognizes,["window"]=Mathf.Clamp(Mathf.Round(window*20)/20,.2f,9.8f),["hop"]=Mathf.Clamp(Mathf.Round(Mathf.Min(window,hop)*20)/20,.2f,9.8f),["model"]=recognitionModel};if(!string.IsNullOrWhiteSpace(outputLanguage))start["output_language"]=outputLanguage;
                await Send(ws,start,c.Token);
                var rx=ReceiveLoop(ws,c.Token);var tx=SendLoop(ws,c.Token);var first=await Task.WhenAny(rx,tx);try{await first;}finally{c.Cancel();ws.Abort();try{await Task.WhenAll(rx,tx);}catch{}}
            }catch(OperationCanceledException)when(c.IsCancellationRequested){}catch(Exception e){if(!userDisconnect){Status="Error: "+EngineWebSocket.Describe(e);Failed?.Invoke(Status);throw;}}
            finally{if(ownsMotion){ownsMotion=false;playingId=null;player.StopEngineMotion();}mode=BehaviorMode.Off;SessionId=null;SupportsBehavior=false;SupportsPrefetch=false;ackAt=-1;ws?.Dispose();socket=null;life=null;activeRig=null;latestFrame=null;c.Dispose();if(!Status.StartsWith("Error")&&!Status.StartsWith("Avatar changed"))Status="Disconnected";}
        }
        void LateUpdate(){if(!Connected||activeRig==null)return;if(activeRig.CalibrationRevision!=calibrationRevision||activeRig.animator!=activeAnimator||activeAnimator==null||activeAnimator.avatar!=activeAvatar){Disconnect();Status="Avatar changed; reconnect pose session";return;}double now=Time.realtimeSinceStartupAsDouble;if(now<nextSample)return;nextSample=NextSampleDeadline(nextSample,now,1.0/Mathf.Clamp(sampleHz,5,60));try{latestFrame=activeRig.CaptureSharedFrame(++seq,now-started,origin,basis);}catch(Exception e){Disconnect();Status="Error: "+e.Message;Failed?.Invoke(e.Message);}}
        // Preserve the intended average cadence even when render frames arrive late.
        // Never manufacture past poses or send a burst of duplicate samples.
        internal static double NextSampleDeadline(double due,double now,double interval)
        {
            if(now<due)return due;
            double next=due+(Math.Floor((now-due)/interval)+1)*interval;
            return next>now?next:now+interval;
        }
        async Task SendLoop(WebSocket ws,CancellationToken ct)
        {
            while(true){ct.ThrowIfCancellationRequested();double now=Time.realtimeSinceStartupAsDouble;
                if(!Connected&&now-started>10)throw new IOException("Pose handshake timed out");
                if(Connected){while(controls.Count>0)await Send(ws,controls.Dequeue(),ct);
                    if(latestFrame!=null){var frame=latestFrame;latestFrame=null;await Send(ws,frame,ct);PoseFramesSent++; }
                    if(SupportsBehavior&&sessionRecognizes&&now>=nextControl){nextControl=now+.4;await Send(ws,new JObject{["type"]="behavior_state",["mode"]=mode.ToString().ToLowerInvariant(),["policy"]=Policy,["revision"]=revision,["busy"]=player.IsBusy,["playing_id"]=!SupportsPrefetch||playingId==null?JValue.CreateNull():new JValue(playingId)},ct);}}
                await Task.Delay(10,ct);
            }
        }
        static async Task Send(WebSocket ws,JObject j,CancellationToken ct){byte[] bytes=Encoding.UTF8.GetBytes(j.ToString(Formatting.None));if(bytes.Length>32768)throw new IOException("Pose/control frame exceeds 32 KiB");await ws.SendAsync(new ArraySegment<byte>(bytes),WebSocketMessageType.Text,true,ct);}
        async Task ReceiveLoop(WebSocket ws,CancellationToken ct)
        {
            var buffer=new byte[16384];while(true){using(var data=new MemoryStream()){WebSocketReceiveResult r;do{r=await ws.ReceiveAsync(new ArraySegment<byte>(buffer),ct);if(r.MessageType==WebSocketMessageType.Close)throw new IOException("Pose stream closed by Engine");if(r.MessageType!=WebSocketMessageType.Text)throw new IOException("Expected text WebSocket message");if(data.Length+r.Count>12*1024*1024)throw new IOException("Engine message too large");data.Write(buffer,0,r.Count);}while(!r.EndOfMessage);Handle(JObject.Parse(Encoding.UTF8.GetString(data.ToArray())));}}
        }
        void Handle(JObject j)
        {
            switch(j.Value<string>("type")){
                case "ready":if(j.Value<int>("version")!=1)throw new IOException("Unsupported pose protocol");SessionId=j.Value<string>("session_id");if(string.IsNullOrEmpty(SessionId))throw new IOException("Missing session ID");if(j["features"] is JArray a)foreach(var f in a){if((string)f=="behavior-v1")SupportsBehavior=true;if((string)f=="behavior-prefetch-v1")SupportsPrefetch=true;}Status="Connected";break;
                case "pose_ready":
                    if(j.Value<string>("session_id")==SessionId){long acknowledged=j.Value<long>("seq");double sampleTime=j.Value<double>("time");double now=Time.realtimeSinceStartupAsDouble;double age=now-started-sampleTime;if(acknowledged>lastAckSeq&&acknowledged<=seq&&age>=0&&age<.75){lastAckSeq=acknowledged;ackAt=started+sampleTime;}}break;
                case "caption":Caption=j.Value<string>("text")??"";break;
                case "behavior_status":if(j.Value<long>("revision")==revision){if(BehaviorStatus==null||BehaviorStatus.Value<string>("stage")!=j.Value<string>("stage")||BehaviorStatus.Value<string>("detail")!=j.Value<string>("detail"))stageAt=Time.realtimeSinceStartupAsDouble;BehaviorStatus=j;}break;
                case "behavior_motion":AcceptMotion(j);break;
                case "behavior_error":if(j.Value<long>("revision")!=revision)break;LastBehaviorError=(j.Value<string>("stage")??"behavior")+": "+(j.Value<string>("detail")??j.Value<string>("message")??"see Engine logs");break;
                case "recognition_error":LastBehaviorError="recognition: "+(j.Value<string>("detail")??j.Value<string>("message")??"see Engine logs");break;
                case "error":throw new IOException("Engine pose protocol error");
            }
            Message?.Invoke(j);
        }
        void RejectMotion(string id,long rev,string reason){RejectedMotions++;LastRejection=reason;QueueAck(id,rev,"rejected");}
        void AcceptMotion(JObject j)
        {
            string id=j.Value<string>("id");long rev=j.Value<long>("revision");
            if(string.IsNullOrEmpty(id))throw new IOException("Missing behavior motion id");
            string reason=mode==BehaviorMode.Off?"mode_off":rev!=revision?"stale_revision":ownsMotion?"already_playing":player.IsBusy?"player_busy":!IsFresh?"pose_ack_stale":null;
            if(reason!=null){RejectMotion(id,rev,reason);return;}
            try{
                string b64=j.Value<string>("vrma")??"";if(b64.Length>11184812)throw new FormatException("Motion too large");
                var bytes=Convert.FromBase64String(b64);if(bytes.Length>8*1024*1024)throw new FormatException("Motion too large");
                player.PlayEngineVrma(bytes,false,j.Value<string>("prompt")??"Engine motion");ownsMotion=true;playingId=id;playingRevision=rev;AcceptedMotions++;nextControl=0;
            }catch(Exception e){RejectMotion(id,rev,"invalid_motion: "+e.Message);}
        }
    }
}
