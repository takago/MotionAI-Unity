using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace MotionAI
{
    // LateUpdate overlay preserves the existing Animator Controller (no graph/controller replacement).
    // Only one MotionPlayer per rig; Animator must evaluate in Normal mode.
    [DefaultExecutionOrder(10000),DisallowMultipleComponent,RequireComponent(typeof(HumanoidRig))]
    public sealed class MotionPlayer:MonoBehaviour
    {
        public string baseUrl="http://127.0.0.1:28003";
        [Tooltip("Use the local connection fields instead of the optional shared runtime profile. Studio operations always use the Studio connection.")]
        public bool useStandaloneConnectionOverride;
        public string generationModel="ardy",recognitionModel="mg-motionllm-m2t";
        public string inputLanguage="auto",outputLanguage="ja";
        [Tooltip("Disable only for trusted development servers; disabling TLS verification exposes credentials to interception.")]
        public bool verifyTlsCertificate=true;
        public bool allowTrustedLanHttp, useSse, progressivePlayback, lowLatency, conditionNextPose=true, cacheSeeded;
        [Min(0)]public float crossFadeSeconds=.3f;
        [Range(0,1)]public float weight=1;
        [Min(.01f)]public float speed=1;
        [Min(0)]public float prebufferSeconds=.25f;
        public BodyRegion bodyRegion=BodyRegion.FullBody;
        public MotionBlend blend=MotionBlend.Override;
        public MovementMode movement=MovementMode.InPlace;
        public bool holdLastPose=true;
        public HumanoidRig Rig {get;private set;}
        public byte[] LastVrma {get;private set;}
        public bool IsGenerating {get;private set;}
        public bool IsPlaying=>current!=null&&!ended;
        public bool IsBusy=>IsPlaying||IsGenerating||stopping;
        public bool IsBuffering {get;private set;}
        public float PlaybackTime=>time;
        public float PlaybackDuration=>current?.Duration??0;
        public int QueuedCount=>queue.Count;
        public string CurrentPrompt {get;private set;}="";
        public event Action<string> GenerationStarted,PlaybackStarted,Failed;
        public event Action ManualMotionRequested;
        public event Action GenerationFinished,PlaybackFinished;
        public event Action<JObject> StreamEvent;
        public event Action<bool> BufferingChanged;
        public event Action<Vector3> RootDelta; // world-space delta for ExternalControl
        readonly Queue<Entry> queue=new Queue<Entry>();
        sealed class Entry{public MotionData Data;public string Prompt;}
        MotionData current;Pose lastLayer,fadeFrom,displayedPose;float time,fadeTime,stopTime;bool ended,loop,growing,streamComplete,stopping;float lastLayerWeight,fadeFromWeight,stopFromWeight;
        Vector3 previousHip;bool havePreviousHip;
        CancellationTokenSource operation;
        string apiKey;
        public void SetApiKey(string key)=>apiKey=key; // deliberately not serialized
        // A Studio operation binds a nonserialized snapshot; it never rewrites scene fields.
        [NonSerialized] string studioUrl,studioKey;
        [NonSerialized] bool studioLan,studioVerify=true;
        public bool HasStudioConnection=>studioUrl!=null;
        public void SetStudioConnection(string url,string key,bool allowLan,bool verifyTls)
        {studioUrl=MotionApiClient.NormalizeBaseUrl(url);studioKey=key;studioLan=allowLan;studioVerify=verifyTls;}
        public void ClearStudioConnection(){studioUrl=studioKey=null;studioLan=false;studioVerify=true;}
        public MotionApiClient CreateClient()
        {
            if(HasStudioConnection)return new MotionApiClient(studioUrl,studioKey??Environment.GetEnvironmentVariable("MOTION_API_KEY")){AllowInsecureRemoteHttp=studioLan,VerifyTlsCertificate=studioVerify};
            var shared=useStandaloneConnectionOverride?null:MotionConnectionSettings.Load();
            return new MotionApiClient(shared!=null?shared.baseUrl:baseUrl,apiKey??Environment.GetEnvironmentVariable("MOTION_API_KEY")){AllowInsecureRemoteHttp=shared!=null?shared.allowTrustedLanHttp:allowTrustedLanHttp,VerifyTlsCertificate=shared!=null?shared.verifyTlsCertificate:verifyTlsCertificate};
        }
        void Awake(){Rig=GetComponent<HumanoidRig>();}
        void Check(){if(Rig==null)Rig=GetComponent<HumanoidRig>();if(!Rig.Calibrated)throw new InvalidOperationException("Capture target T-pose in HumanoidRig before playback");}
        void OnDisable(){StopImmediate();ClearStudioConnection();}
        void OnDestroy(){StopImmediate();}
        void Update(){if(Rig!=null)Rig.RestoreBaseline();}
        void SetBuffering(bool value){if(IsBuffering!=value){IsBuffering=value;BufferingChanged?.Invoke(value);}}
        void CancelOperation(){var old=operation;operation=null;if(old!=null)old.Cancel();IsGenerating=false;}
        CancellationTokenSource Begin(CancellationToken ct=default){CancelOperation();operation=CancellationTokenSource.CreateLinkedTokenSource(ct,CancellationToken.None);return operation;}
        void End(CancellationTokenSource c){if(operation==c){operation=null;IsGenerating=false;}c.Dispose();}
        void ThrowIfStale(CancellationTokenSource c){c.Token.ThrowIfCancellationRequested();if(operation!=c)throw new OperationCanceledException();}
        public void StopImmediate(){ManualMotionRequested?.Invoke();StopImmediateCore();}
        void StopImmediateCore(){CancelOperation();queue.Clear();current=null;lastLayer=null;fadeFrom=null;displayedPose=null;stopping=false;ended=false;growing=false;streamComplete=false;havePreviousHip=false;SetBuffering(false);CurrentPrompt="";if(Rig!=null)Rig.RestoreBaseline();}
        public void Stop(){ManualMotionRequested?.Invoke();StopEngineMotion();}
        internal void StopEngineMotion(){CancelOperation();queue.Clear();current=null;growing=false;streamComplete=false;havePreviousHip=false;SetBuffering(false);if(lastLayer!=null&&crossFadeSeconds>0){stopping=true;stopTime=0;stopFromWeight=lastLayerWeight;}else StopImmediateCore();}
        void StartEntry(Entry e,bool repeat=false,bool provisional=false){Check();fadeFrom=lastLayer;fadeFromWeight=lastLayerWeight;fadeTime=0;current=e.Data;CurrentPrompt=e.Prompt;time=0;ended=false;loop=repeat;growing=provisional;streamComplete=!provisional;stopping=false;havePreviousHip=false;PlaybackStarted?.Invoke(CurrentPrompt);}
        public void PlayVrma(byte[] bytes,bool repeat=false,string prompt="VRMA"){ManualMotionRequested?.Invoke();PlayEngineVrma(bytes,repeat,prompt);}
        internal void PlayEngineVrma(byte[] bytes,bool repeat=false,string prompt="VRMA"){Check();var m=VrmaCodec.Read(bytes);CancelOperation();queue.Clear();LastVrma=bytes;StartEntry(new Entry{Data=m,Prompt=prompt},repeat);}
        public void EnqueueVrma(byte[] bytes,string prompt="VRMA"){ManualMotionRequested?.Invoke();Check();var m=VrmaCodec.Read(bytes);if(queue.Count>=32)throw new InvalidOperationException("Playback queue is full");loop=false;queue.Enqueue(new Entry{Data=m,Prompt=prompt});if(current==null||ended){StartEntry(queue.Dequeue());}}
        GenerationRequest Options(string prompt,float duration,int steps,long? seed)=>new GenerationRequest{Input=prompt,Duration=duration,Steps=steps,Seed=seed,Model=generationModel,LowLatency=lowLatency,Language=inputLanguage,OutputLanguage=outputLanguage};
        async Task<byte[]> Generate(GenerationRequest r,CancellationTokenSource c,Action<JObject> evt=null)
        {ThrowIfStale(c);IsGenerating=true;GenerationStarted?.Invoke(r.Input);try{string key=cacheSeeded&&r.Seed.HasValue&&!useSse&&string.IsNullOrEmpty(r.SessionId)?MotionCache.Key(CreateClient().BaseUrl,r):null;byte[] b=key==null?null:MotionCache.Load(key);if(b==null){var api=CreateClient();b=useSse?await api.GenerateStreamAsync(r,j=>{ThrowIfStale(c);StreamEvent?.Invoke(j);evt?.Invoke(j);},c.Token):await api.GenerateAsync(r,c.Token);ThrowIfStale(c);VrmaCodec.Read(b);if(key!=null)try{MotionCache.Save(key,b);}catch(IOException){}}ThrowIfStale(c);GenerationFinished?.Invoke();return b;}finally{if(operation==c)IsGenerating=false;}}
        // Task completes when generation is finished (not when playback ends).
        public Task GenerateAndPlayAsync(string prompt,float duration=4,int steps=4,bool repeat=false,long? seed=null,bool fromCurrentPose=false)=>GenerateAndPlayAsync(Options(prompt,duration,steps,seed),repeat,fromCurrentPose);
        public async Task GenerateAndPlayAsync(GenerationRequest request,bool repeat=false,bool fromCurrentPose=false,CancellationToken ct=default)
        {ct.ThrowIfCancellationRequested();ManualMotionRequested?.Invoke();Check();var c=Begin(ct);queue.Clear();var provisional=new MotionData();bool started=false,validChunks=true;try{if(fromCurrentPose&&request.InitialPose==null&&string.IsNullOrEmpty(request.SessionId)){var session=GetComponent<SharedPoseSession>();if(session!=null&&session.IsFresh)request.SessionId=session.SessionId;else request.InitialPose=displayedPose??Rig.CapturePose();}
                var b=await GenerateWithPoseFallback(request,c,fromCurrentPose,j=>{
                    if(!progressivePlayback||repeat||!validChunks)return;
                    try{switch(j.Value<string>("type")){
                        case "meta":provisional.BeginStream(j);break;
                        case "chunk":provisional.AppendChunk(j);if(!started&&provisional.Duration>=prebufferSeconds&&provisional.StreamFrames>=2){StartEntry(new Entry{Data=provisional,Prompt=request.Input},false,true);started=true;}break;
                        case "final":provisional.CompleteStream();break;
                    }}catch(Exception ex){if(started)throw new IOException("Invalid stream after playback began; stopped without rewinding",ex);validChunks=false;Debug.LogWarning("MotionAI: unsupported provisional stream, using final VRMA: "+ex.Message,this);}
                });
                ThrowIfStale(c);LastVrma=b;var final=VrmaCodec.Read(b);if(!started){StartEntry(new Entry{Data=final,Prompt=request.Input},repeat);}else{streamComplete=true;growing=false;SetBuffering(false);} // never replace already played provisional data

            }catch(OperationCanceledException){if(operation==c&&started)Stop();throw;}catch(Exception e){if(operation==c){if(started){current=null;stopping=lastLayer!=null;stopTime=0;stopFromWeight=lastLayerWeight;SetBuffering(false);}Failed?.Invoke(e.Message);}throw;}finally{End(c);}}
        async Task<byte[]> GenerateWithPoseFallback(GenerationRequest r,CancellationTokenSource c,bool allowFallback,Action<JObject> evt)
        {
            try{return await Generate(r,c,evt);}catch(MotionHttpException e)when(e.StatusCode==409&&allowFallback&&r.InitialPose==null&&!string.IsNullOrEmpty(r.SessionId)){
                ThrowIfStale(c);r.SessionId=null;r.InitialPose=displayedPose??Rig.CapturePose();return await Generate(r,c,evt);
            }
        }
        public async Task GenerateQueueAsync(IEnumerable<GenerationRequest> requests,bool endless=false)
        {ManualMotionRequested?.Invoke();Check();var list=new List<GenerationRequest>(requests);if(list.Count==0)throw new ArgumentException("Empty request queue");var c=Begin();queue.Clear();loop=false;Pose boundary=conditionNextPose?(current!=null&&!ended?current.Sample(current.Duration):(displayedPose??Rig.CapturePose())):null;try{do{foreach(var original in list){while(queue.Count>=2){ThrowIfStale(c);await Task.Yield();}ThrowIfStale(c);var r=new GenerationRequest{Input=original.Input,Model=original.Model,Duration=original.Duration,Steps=original.Steps,Seed=original.Seed,LowLatency=original.LowLatency,InitialPose=original.InitialPose??boundary,TargetPose=original.TargetPose,Segments=original.Segments,Waypoints=original.Waypoints,Continuous=original.Continuous,Language=original.Language,OutputLanguage=original.OutputLanguage,SessionId=original.SessionId};if(r.InitialPose!=null)r.SessionId=null;var b=await Generate(r,c);ThrowIfStale(c);var m=VrmaCodec.Read(b);LastVrma=b;boundary=conditionNextPose?m.Sample(m.Duration):null;if(boundary!=null){boundary.HipsOffset=new Vector3(0,boundary.HipsOffset.y,0);}var e=new Entry{Data=m,Prompt=r.Input};if(current==null||ended)StartEntry(e);else queue.Enqueue(e);}}while(endless);}catch(OperationCanceledException){throw;}catch(Exception e){if(operation==c)Failed?.Invoke(e.Message);throw;}finally{End(c);}}
        public Task StartContinuousAsync(string prompt,float duration=4,int steps=4)=>GenerateQueueAsync(new[]{Options(prompt,duration,steps,null)},true);
        public Task ReturnToIdleAsync()=>GenerateAndPlayAsync("Stand upright in a comfortable relaxed posture",3,4,false,null,true);
        public Task<JObject> DescribeLastAsync(CancellationToken ct=default){if(LastVrma==null)throw new InvalidOperationException("No completed VRMA");return CreateClient().DescribeAsync(LastVrma,recognitionModel,ct,outputLanguage);}
        public Task<JObject> DescribeCurrentPoseAsync(CancellationToken ct=default){Check();var p=displayedPose??Rig.CapturePose();var m=new MotionData{Duration=1};foreach(var n in HumanBones.PoseBones){var tr=new Track<Quaternion>();tr.Add(0,p.Rotation(n));tr.Add(1,p.Rotation(n));m.Rotations[n]=tr;}m.Hips.Add(0,p.HipsOffset);m.Hips.Add(1,p.HipsOffset);return CreateClient().DescribeAsync(VrmaCodec.Write(m),recognitionModel,ct,outputLanguage);}
        void LateUpdate()
        {
            if(current==null&&!stopping)return;if(Rig==null||!Rig.Calibrated)return;
            float dt=Mathf.Max(0,Time.deltaTime);Rig.CaptureBaseline();
            if(stopping){stopTime+=dt;float w=crossFadeSeconds<=0?0:Mathf.Clamp01(1-Mathf.SmoothStep(0,1,stopTime/crossFadeSeconds));if(lastLayer!=null&&w>0){lastLayerWeight=stopFromWeight*w;Rig.Apply(lastLayer,lastLayerWeight,bodyRegion,blend,movement);displayedPose=Rig.CapturePose();}else{stopping=false;lastLayer=null;displayedPose=null;CurrentPrompt="";}return;}
            // time advances only while data exists; hold end pose during network gaps.
            float duration=current.Duration;bool waiting=growing&&!streamComplete&&time>=duration-.0001f;SetBuffering(waiting);fadeTime+=dt;float a=crossFadeSeconds<=0?1:Mathf.SmoothStep(0,1,fadeTime/crossFadeSeconds);
            var raw=current.Sample(time);var p=fadeFrom==null?raw:PoseBlend.Mix(fadeFrom,raw,a);float wgt=Mathf.Lerp(fadeFrom==null?0:fadeFromWeight,weight,a);
            Rig.Apply(p,wgt,bodyRegion,blend,movement);displayedPose=Rig.CapturePose();lastLayer=p;lastLayerWeight=wgt;
            if(raw.HasHips&&HumanoidRig.Includes("hips",bodyRegion)){if(havePreviousHip&&!ended){var d=(raw.HipsOffset-previousHip)*wgt;d.y=0;if(movement==MovementMode.RootMotion)Rig.Move(d);else if(movement==MovementMode.ExternalControl){var delta=Rig.animator.transform.TransformVector(d*(Rig.HipsHeight/.9f));delta.y=0;RootDelta?.Invoke(delta);}}previousHip=raw.HipsOffset;havePreviousHip=true;}
            if(ended){if(queue.Count>0)StartEntry(queue.Dequeue());else if(!holdLastPose&&!IsGenerating){current=null;stopping=true;stopTime=0;stopFromWeight=lastLayerWeight;}return;}
            if(time>=duration-.0001f&&!waiting&&a>=1){if(loop&&duration>0){time=0;havePreviousHip=false;fadeFrom=lastLayer;fadeFromWeight=lastLayerWeight;fadeTime=0;return;}ended=true;PlaybackFinished?.Invoke();if(queue.Count>0){StartEntry(queue.Dequeue());}else if(!holdLastPose&&!IsGenerating){current=null;stopping=true;stopTime=0;stopFromWeight=lastLayerWeight;}return;}
            time=Mathf.Min(duration,time+dt*Mathf.Max(.01f,speed));
        }
    }
}
