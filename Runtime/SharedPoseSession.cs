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
    // Unity objects and behavior state are main-thread owned. Network workers
    // exchange immutable JSON snapshots and timestamped events via bounded mailboxes.
    [DefaultExecutionOrder(11000),DisallowMultipleComponent,RequireComponent(typeof(MotionPlayer))]
    public sealed class SharedPoseSession : MonoBehaviour
    {
        [Range(5,60)] public int sampleHz=20;
        public bool recognize;
        [Range(.2f,9.8f)] public float window=4,hop=2;
        [Range(.5f,3f)] public float ackTimeout=1.25f;
        [Range(0,1f)] public float ackWait=.75f;
        public string recognitionModel="mg-motionllm-m2t",outputLanguage="ja";
        public BehaviorMode mode {get;private set;}
        public string Policy {get;private set;}="";
        public string SessionId {get;private set;}
        public string Status {get;private set;}="Disconnected";
        public string Caption {get;private set;}="";
        public JObject BehaviorStatus {get;private set;}
        public bool Connected=>SessionId!=null;
        public bool Running=>life!=null;
        static double Now=>System.Diagnostics.Stopwatch.GetTimestamp()/(double)System.Diagnostics.Stopwatch.Frequency;
        static double Age(double at,double now)=>at<0?double.PositiveInfinity:Math.Max(0,now-at);
        public double PoseAckAge=>Age(ackAt,Now); // receipt, not pose capture
        public double AcknowledgedPoseAge=>Age(ackSampleAt,Now);
        public double PoseCaptureAge=>Age(captureAt,Now);
        public double PoseAckTransit=>ackAt<0?double.PositiveInfinity:Math.Max(0,ackAt-ackSampleAt);
        public bool IsFresh=>Connected&&Fresh(Now,ackAt,ackSampleAt,captureAt,ackTimeout);
        // Keep an independent, bounded pose-age check even when ACK timeout is relaxed.
        internal static bool Fresh(double now,double receipt,double sample,double capture,double timeout)
        {
            return receipt>=0&&sample>=0&&capture>=0&&sample<=receipt&&receipt<=now&&capture<=now
                &&Age(receipt,now)<Math.Max(.5,Math.Min(3,timeout))
                &&Age(capture,now)<.75&&receipt-sample<1.0&&Age(sample,now)<1.5;
        }
        public long PoseFramesCaptured=>seq;
        public long PoseFramesSent=>Interlocked.Read(ref sent);
        public long LastAcknowledgedSequence=>lastAckSeq;
        public int AcceptedMotions {get;private set;}
        public int FinishedMotions {get;private set;}
        public int RejectedMotions {get;private set;}
        public int DeferredMotions {get;private set;}
        public int RecoveredMotions {get;private set;}
        public bool WaitingForAck=>pendingMotion!=null;
        public double AckWaitAge=>pendingMotion==null?0:Age(pendingAt,Now);
        public double LastRejectedAckAge {get;private set;}=double.PositiveInfinity;
        public double LastRejectedPoseAge {get;private set;}=double.PositiveInfinity;
        public string LastRejection {get;private set;}="";
        public string LastBehaviorError {get;private set;}="";
        public string LastModeChange {get;private set;}="";
        public double StageAge=>stageAt<0?0:Age(stageAt,Now);
        double stageAt=-1;
        public bool SupportsBehavior {get;private set;}
        public bool SupportsPrefetch {get;private set;}
        public event Action<JObject> Message;
        public event Action<string> Failed;
        MotionPlayer player;CancellationTokenSource life;WebSocket socket;
        Vector3 origin;Quaternion basis;double started,ackAt=-1,ackSampleAt=-1,captureAt=-1,nextSample;long seq,revision,lastAckSeq,sent;bool sessionRecognizes;
        string playingId;long playingRevision;bool ownsMotion,userDisconnect;
        JObject pendingMotion;double pendingAt,pendingDeadline;
        HumanoidRig activeRig;int calibrationRevision;Animator activeAnimator;Avatar activeAvatar;
        readonly object gate=new object();
        JObject latestFrame,latestState;double latestFrameAt=-1,latestStateAt=-1;
        readonly Queue<JObject> controls=new Queue<JObject>();
        sealed class Received { public JObject Json; public double At; }
        readonly Queue<Received> incoming=new Queue<Received>();
        void Awake(){player=GetComponent<MotionPlayer>();player.ManualMotionRequested+=Manual;player.PlaybackFinished+=Finished;}
        void OnDisable(){Disconnect();}
        void OnDestroy(){Disconnect();if(player!=null){player.ManualMotionRequested-=Manual;player.PlaybackFinished-=Finished;}}
        public void SetBehavior(BehaviorMode value,string policy="")
        {
            if(value!=BehaviorMode.Off&&(!IsFresh||!SupportsBehavior||!sessionRecognizes))throw new InvalidOperationException("Connect with recognition enabled to an Engine supporting behavior-v1 first");
            if((policy??"").Length>2000)throw new ArgumentException("Behavior policy exceeds 2000 characters");
            CancelPending("mode_changed");InterruptOwned();revision++;mode=value;Policy=policy??"";BehaviorStatus=null;stageAt=-1;LastBehaviorError="";LastModeChange="explicit_mode_change";PublishState(Now);
        }
        void Manual(){if(mode!=BehaviorMode.Off||ownsMotion){CancelPending("manual_motion_or_stop");Ack("stopped");revision++;mode=BehaviorMode.Off;BehaviorStatus=null;stageAt=-1;LastModeChange="manual_motion_or_stop";PublishState(Now);}}
        void InterruptOwned(){if(!ownsMotion)return;Ack("stopped");player.StopEngineMotion();}
        void Finished(){if(ownsMotion){FinishedMotions++;Ack("finished");PublishState(Now);}}
        void Ack(string status){if(!ownsMotion)return;QueueAck(playingId,playingRevision,status);ownsMotion=false;playingId=null;}
        void QueueAck(string id,long rev,string status){lock(gate){if(controls.Count>=32)throw new IOException("Control queue full");controls.Enqueue(new JObject{["type"]="behavior_ack",["id"]=id,["revision"]=rev,["status"]=status});}}
        void CancelPending(string reason){if(pendingMotion==null)return;var j=pendingMotion;pendingMotion=null;RejectMotion(j.Value<string>("id"),j.Value<long>("revision"),reason);}
        public void Disconnect(){if(life==null)return;pendingMotion=null;InterruptOwned();mode=BehaviorMode.Off;userDisconnect=true;life.Cancel();socket?.Abort();SessionId=null;ackAt=ackSampleAt=-1;Status="Disconnected";}
        public async Task ConnectAsync()
        {
            if(life!=null)throw new InvalidOperationException("Session already running or closing");
            if(player==null)player=GetComponent<MotionPlayer>();var rig=player.GetComponent<HumanoidRig>();if(!rig.Calibrated)throw new InvalidOperationException("Capture T-pose first");
            var api=player.CreateClient();var c=new CancellationTokenSource();life=c;WebSocket ws=null;
            lock(gate){controls.Clear();incoming.Clear();latestFrame=latestState=null;latestFrameAt=latestStateAt=-1;}
            userDisconnect=false;pendingMotion=null;activeRig=rig;calibrationRevision=rig.CalibrationRevision;activeAnimator=rig.animator;activeAvatar=activeAnimator.avatar;mode=BehaviorMode.Off;revision=0;seq=0;lastAckSeq=-1;ackAt=ackSampleAt=captureAt=-1;SupportsBehavior=false;SupportsPrefetch=false;sessionRecognizes=recognize;Caption="";BehaviorStatus=null;stageAt=-1;Interlocked.Exchange(ref sent,0);AcceptedMotions=FinishedMotions=RejectedMotions=DeferredMotions=RecoveredMotions=0;LastRejectedAckAge=LastRejectedPoseAge=double.PositiveInfinity;LastRejection=LastBehaviorError=LastModeChange="";Status="Connecting";
            try{
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(c.Token)){deadline.CancelAfter(TimeSpan.FromSeconds(15));try{ws=await api.ConnectSocketAsync(false,deadline.Token);socket=ws;}catch(OperationCanceledException)when(!c.IsCancellationRequested){throw new TimeoutException("Pose WebSocket handshake timed out: "+api.PoseSocketUri());}}
                c.Token.ThrowIfCancellationRequested();origin=rig.Root.position;basis=rig.Root.rotation;started=Now;nextSample=started;
                double w=Math.Max(.2,Math.Min(9.8,Math.Round(window*20.0)/20.0));double h=Math.Max(.2,Math.Min(w,Math.Round(hop*20.0)/20.0));
                var start=new JObject{["type"]="start",["version"]=1,["recognize"]=sessionRecognizes,["window"]=w,["hop"]=h,["model"]=recognitionModel};if(!string.IsNullOrWhiteSpace(outputLanguage))start["output_language"]=outputLanguage;
                await Send(ws,start,c.Token);
                var rx=Task.Run(()=>ReceiveLoop(ws,c.Token));var tx=Task.Run(()=>SendLoop(ws,c.Token));
                var first=await Task.WhenAny(rx,tx);try{await first;}finally{c.Cancel();ws.Abort();try{await Task.WhenAll(rx,tx);}catch{}}
            }catch(OperationCanceledException)when(c.IsCancellationRequested){}catch(Exception e){if(!userDisconnect){Status="Error: "+EngineWebSocket.Describe(e);Failed?.Invoke(Status);throw;}}
            finally{if(ownsMotion){ownsMotion=false;playingId=null;player.StopEngineMotion();}mode=BehaviorMode.Off;SessionId=null;SupportsBehavior=false;SupportsPrefetch=false;ackAt=ackSampleAt=captureAt=-1;ws?.Dispose();socket=null;life=null;activeRig=null;pendingMotion=null;lock(gate){latestFrame=latestState=null;controls.Clear();incoming.Clear();}c.Dispose();if(!Status.StartsWith("Error")&&!Status.StartsWith("Avatar changed"))Status="Disconnected";}
        }
        void LateUpdate()
        {
            if(life==null||life.IsCancellationRequested)return;
            try{
                // Drain received events on the main thread; a motion may be followed
                // by a fresh ACK in this same batch, so defer playback until after drain.
                for(int i=0;i<64;i++){Received item;lock(gate){if(incoming.Count==0)break;item=incoming.Dequeue();}Handle(item.Json,item.At);}
                if(!Connected||activeRig==null)return;
                if(activeRig.CalibrationRevision!=calibrationRevision||activeRig.animator!=activeAnimator||activeAnimator==null||activeAnimator.avatar!=activeAvatar){Disconnect();Status="Avatar changed; reconnect pose session";return;}
                double now=Now;
                if(captureAt>=0&&now-captureAt>=1){CancelPending("pose_capture_gap");ackAt=ackSampleAt=-1;}
                if(now>=nextSample){nextSample=NextSampleDeadline(nextSample,now,1.0/Mathf.Clamp(sampleHz,5,60));var frame=activeRig.CaptureSharedFrame(++seq,now-started,origin,basis);captureAt=now;lock(gate){latestFrame=frame;latestFrameAt=now;}}
                ProcessPending(Now);PublishState(Now);
            }catch(Exception e){Disconnect();Status="Error: "+EngineWebSocket.Describe(e);Failed?.Invoke(Status);}
        }
        internal static double NextSampleDeadline(double due,double now,double interval)
        {
            if(now<due)return due;
            double next=due+(Math.Floor((now-due)/interval)+1)*interval;
            return next>now?next:now+interval;
        }
        void PublishState(double now)
        {
            if(!Connected||!SupportsBehavior||!sessionRecognizes)return;
            var state=new JObject{["type"]="behavior_state",["mode"]=mode.ToString().ToLowerInvariant(),["policy"]=Policy,["revision"]=revision,["busy"]=player.IsBusy,["playing_id"]=!SupportsPrefetch||playingId==null?JValue.CreateNull():new JValue(playingId)};
            lock(gate){if(!JToken.DeepEquals(latestState,state))latestState=state;latestStateAt=now;}
        }
        async Task SendLoop(WebSocket ws,CancellationToken ct)
        {
            JObject lastState=null;double stateSentAt=-1;bool gotFrame=false;
            while(true){ct.ThrowIfCancellationRequested();double now=Now;JObject frame,state;double frameAt,stateAt;JObject[] acks;
                lock(gate){frame=latestFrame;frameAt=latestFrameAt;latestFrame=null;state=latestState;stateAt=latestStateAt;acks=controls.ToArray();controls.Clear();}
                if(!gotFrame&&now-started>10)throw new IOException("Pose handshake / first frame timed out");
                foreach(var ack in acks)await Send(ws,ack,ct).ConfigureAwait(false);
                if(frame!=null&&Age(frameAt,Now)<.5){await Send(ws,frame,ct).ConfigureAwait(false);Interlocked.Increment(ref sent);gotFrame=true;}
                // Do not keep a dead/stalled Unity main thread alive with old heartbeats.
                if(state!=null&&Age(stateAt,Now)<.75&&(!ReferenceEquals(state,lastState)||Now-stateSentAt>=.4)){await Send(ws,state,ct).ConfigureAwait(false);lastState=state;stateSentAt=Now;}
                await Task.Delay(10,ct).ConfigureAwait(false);
            }
        }
        static async Task Send(WebSocket ws,JObject j,CancellationToken ct){byte[] bytes=Encoding.UTF8.GetBytes(j.ToString(Formatting.None));if(bytes.Length>32768)throw new IOException("Pose/control frame exceeds 32 KiB");await ws.SendAsync(new ArraySegment<byte>(bytes),WebSocketMessageType.Text,true,ct).ConfigureAwait(false);}
        async Task ReceiveLoop(WebSocket ws,CancellationToken ct)
        {
            var buffer=new byte[16384];while(true){using(var data=new MemoryStream()){WebSocketReceiveResult r;do{r=await ws.ReceiveAsync(new ArraySegment<byte>(buffer),ct).ConfigureAwait(false);if(r.MessageType==WebSocketMessageType.Close)throw new IOException("Pose stream closed by Engine");if(r.MessageType!=WebSocketMessageType.Text)throw new IOException("Expected text WebSocket message");if(data.Length+r.Count>12*1024*1024)throw new IOException("Engine message too large");data.Write(buffer,0,r.Count);}while(!r.EndOfMessage);double received=Now;var j=JObject.Parse(Encoding.UTF8.GetString(data.ToArray()));lock(gate){if(incoming.Count>=64)throw new IOException("Pose receive queue full (Unity main thread stalled)");incoming.Enqueue(new Received{Json=j,At=received});}}}
        }
        void Handle(JObject j,double received)
        {
            switch(j.Value<string>("type")){
                case "ready":if(j.Value<int>("version")!=1)throw new IOException("Unsupported pose protocol");SessionId=j.Value<string>("session_id");if(string.IsNullOrEmpty(SessionId))throw new IOException("Missing session ID");if(j["features"] is JArray a)foreach(var f in a){if((string)f=="behavior-v1")SupportsBehavior=true;if((string)f=="behavior-prefetch-v1")SupportsPrefetch=true;}Status="Connected";break;
                case "pose_ready":
                    if(Connected&&j.Value<string>("session_id")==SessionId){long acknowledged=j.Value<long>("seq");double sampleTime=j.Value<double>("time");double sample=started+sampleTime;if(acknowledged>lastAckSeq&&acknowledged<=seq&&sampleTime>=0&&sample<=received){lastAckSeq=acknowledged;ackSampleAt=sample;ackAt=received;}}break;
                case "caption":Caption=j.Value<string>("text")??"";break;
                case "behavior_status":if(j.Value<long>("revision")==revision){if(BehaviorStatus==null||BehaviorStatus.Value<string>("stage")!=j.Value<string>("stage")||BehaviorStatus.Value<string>("detail")!=j.Value<string>("detail"))stageAt=received;BehaviorStatus=j;}break;
                case "behavior_motion":StageMotion(j,received);break;
                case "behavior_error":if(j.Value<long>("revision")!=revision)break;LastBehaviorError=(j.Value<string>("stage")??"behavior")+": "+(j.Value<string>("detail")??j.Value<string>("message")??"see Engine logs");break;
                case "recognition_error":LastBehaviorError="recognition: "+(j.Value<string>("detail")??j.Value<string>("message")??"see Engine logs");break;
                case "error":throw new IOException("Engine pose protocol error");
            }
            Message?.Invoke(j);
        }
        void RejectMotion(string id,long rev,string reason){RejectedMotions++;LastRejection=reason;LastRejectedAckAge=PoseAckAge;LastRejectedPoseAge=AcknowledgedPoseAge;QueueAck(id,rev,"rejected");}
        string MotionBlock(long rev)=>mode==BehaviorMode.Off?"mode_off":rev!=revision?"stale_revision":ownsMotion?"already_playing":player.IsBusy?"player_busy":null;
        void StageMotion(JObject j,double received)
        {
            string id=j.Value<string>("id");long rev=j.Value<long>("revision");if(string.IsNullOrEmpty(id))throw new IOException("Missing behavior motion id");
            string reason=MotionBlock(rev);if(reason!=null){RejectMotion(id,rev,reason);return;}
            if(pendingMotion!=null){if(pendingMotion.Value<string>("id")==id&&pendingMotion.Value<long>("revision")==rev)return;CancelPending("superseded_motion");}
            pendingMotion=j;pendingAt=received;pendingDeadline=received+Math.Max(0,Math.Min(1,ackWait));pendingDeferred=false;
        }
        bool pendingDeferred;
        // Return 0=wait, 1=play, 2=reject. Do not extend the deadline on later ACKs.
        internal static int PendingDecision(bool fresh,double now,double received,double deadline,bool wasDeferred)
        {
            if(now-received>1||(now>deadline&&(wasDeferred||deadline>received)))return 2; // bounded wait; no late replay
            if(fresh)return 1;
            return now>=deadline?2:0;
        }
        void ProcessPending(double now)
        {
            if(pendingMotion==null)return;
            var j=pendingMotion;string id=j.Value<string>("id");long rev=j.Value<long>("revision");string reason=MotionBlock(rev);
            if(reason!=null){CancelPending(reason);return;}
            int decision=PendingDecision(IsFresh,now,pendingAt,pendingDeadline,pendingDeferred);
            if(decision==0){if(!pendingDeferred){DeferredMotions++;pendingDeferred=true;}return;}
            pendingMotion=null;
            if(decision==2){RejectMotion(id,rev,"pose_ack_stale");return;}
            try{
                string b64=j.Value<string>("vrma")??"";if(b64.Length>11184812)throw new FormatException("Motion too large");
                var bytes=Convert.FromBase64String(b64);if(bytes.Length>8*1024*1024)throw new FormatException("Motion too large");
                player.PlayEngineVrma(bytes,false,j.Value<string>("prompt")??"Engine motion");ownsMotion=true;playingId=id;playingRevision=rev;AcceptedMotions++;if(pendingDeferred)RecoveredMotions++;
            }catch(Exception e){RejectMotion(id,rev,"invalid_motion: "+e.Message);}
        }
    }
}
