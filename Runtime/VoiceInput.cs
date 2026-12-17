using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace MotionAI
{
    public sealed class VoicePlan
    {
        public string Transcript, Prompt, DisplayPrompt;
        public float Duration;
        public bool IsMotion;
        public static VoicePlan Parse(JObject j)
        {
            if(j["is_motion"]?.Type!=JTokenType.Boolean)throw new IOException("Voice response missing is_motion");
            var p=new VoicePlan{Transcript=j.Value<string>("transcript")??"",Prompt=j.Value<string>("prompt")??"",DisplayPrompt=j.Value<string>("display_prompt")??"",Duration=j.Value<float?>("duration")??0,IsMotion=j.Value<bool>("is_motion")};
            if(p.IsMotion&&(string.IsNullOrWhiteSpace(p.Prompt)||p.Prompt.Length>4000||float.IsNaN(p.Duration)||float.IsInfinity(p.Duration)||p.Duration<=0||p.Duration>60))throw new IOException("Invalid motion plan from Engine");
            if(string.IsNullOrWhiteSpace(p.DisplayPrompt))p.DisplayPrompt=p.Prompt;
            return p;
        }
    }
    // Streaming weighted box resampling: no phase reset at capture block boundaries.
    public sealed class VoicePcmEncoder
    {
        public const int Rate=16000, FrameSamples=512, FrameBytes=1024;
        readonly int sourceRate,channels; int filled,offset; double sum; byte[] frame=new byte[FrameBytes];
        public VoicePcmEncoder(int sourceRate,int channels){if(sourceRate<8000||sourceRate>192000||channels<1||channels>32)throw new ArgumentException("Unsupported microphone format");this.sourceRate=sourceRate;this.channels=channels;}
        public void Feed(float[] data,Action<byte[]> emit)
        {
            if(data==null||data.Length%channels!=0)throw new ArgumentException("Incomplete interleaved samples");
            for(int i=0;i<data.Length;i+=channels){double mono=0;for(int ch=0;ch<channels;ch++){float v=data[i+ch];if(!float.IsNaN(v)&&!float.IsInfinity(v))mono+=Math.Max(-1,Math.Min(1,v));}mono/=channels;
                int remaining=Rate;while(remaining>0){int n=Math.Min(remaining,sourceRate-filled);sum+=mono*n;filled+=n;remaining-=n;if(filled==sourceRate){double v=Math.Max(-1,Math.Min(1,sum/sourceRate));short pcm=(short)Math.Round(v*(v<0?32768:32767));frame[offset++]=(byte)(pcm&255);frame[offset++]=(byte)((pcm>>8)&255);filled=0;sum=0;if(offset==FrameBytes){var complete=frame;frame=new byte[FrameBytes];offset=0;emit(complete);}}}
            }
        }
        public static byte[] Wav(byte[] pcm)
        {
            if(pcm==null||pcm.Length%2!=0||pcm.Length>Rate*2*30)throw new ArgumentException("Invalid PCM length");
            using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(36+pcm.Length);w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(Rate);w.Write(Rate*2);w.Write((short)2);w.Write((short)16);w.Write(Encoding.ASCII.GetBytes("data"));w.Write(pcm.Length);w.Write(pcm);return stream.ToArray();}
        }
    }
    // Snapshot for the main-thread UI. Frame counts refer to 32 ms PCM messages.
    public sealed class VoiceCaptureStats
    {
        public string Device {get; internal set;}
        public int SampleRate {get; internal set;}
        public int Channels {get; internal set;}
        public long CapturedSamples {get; internal set;}
        public float Level {get; internal set;}
        public float Peak {get; internal set;}
        public float Rms {get; internal set;}
        public int WritePosition {get; internal set;}
        public int BufferSamples {get; internal set;}
        public long SentFrames {get; internal set;}
        public int QueuedFrames {get; internal set;}
        public bool NetworkActive {get; internal set;}
    }
    // Single microphone producer, single background socket writer. Never block the Unity
    // thread on network backpressure, or drop/reorder individual PCM frames (VAD input).
    sealed class VoiceFrameBuffer : IDisposable
    {
        internal const int Capacity=128; // 4.096 s of PCM; bounded, never unbounded latency.
        readonly Queue<byte[]> frames=new Queue<byte[]>();
        readonly SemaphoreSlim available=new SemaphoreSlim(0);
        long sent;
        internal long Sent=>Interlocked.Read(ref sent);
        internal int Count {get{lock(frames)return frames.Count;}}
        internal void Enqueue(byte[] frame)
        {
            if(frame==null||frame.Length!=VoicePcmEncoder.FrameBytes)throw new ArgumentException("Invalid voice frame");
            lock(frames){if(frames.Count>=Capacity)throw new IOException("Voice send queue full ("+Capacity+" frames / 4.096 s; sent "+Sent+" frames). Check network or Engine load; restart microphone.");frames.Enqueue(frame);}
            available.Release();
        }
        internal async Task<byte[]> TakeAsync(CancellationToken ct)
        {await available.WaitAsync(ct).ConfigureAwait(false);lock(frames)return frames.Dequeue();}
        internal void MarkSent()=>Interlocked.Increment(ref sent);
        public void Dispose()=>available.Dispose();
    }
    // Unity microphone APIs must be called from the Unity main thread (Play Mode).
    sealed class MicrophoneCapture:IDisposable
    {
        readonly string device; readonly int requestedRate;
        AudioClip clip; VoicePcmEncoder encoder; int position,writePosition,safetySamples; bool started;
        double lastPoll,lastAdvance; readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
        public float Level {get;private set;}
        float peakEver,rms;long capturedSamples;
        public VoiceCaptureStats Snapshot(VoiceFrameBuffer buffer=null)=>new VoiceCaptureStats{Device=device??"System default",SampleRate=clip.frequency,Channels=clip.channels,CapturedSamples=capturedSamples,Level=Level,Peak=peakEver,Rms=rms,WritePosition=writePosition,BufferSamples=clip.samples,NetworkActive=buffer!=null,SentFrames=buffer?.Sent??0,QueuedFrames=buffer?.Count??0};
        public MicrophoneCapture(string device,int requestedRate){this.device=string.IsNullOrEmpty(device)?null:device;this.requestedRate=requestedRate;}
        public async Task StartAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if(!Application.isPlaying)throw new InvalidOperationException("Enter Play Mode before recording");
            if((Microphone.devices??Array.Empty<string>()).Length==0)throw new InvalidOperationException("No microphone found");
            if(device!=null&&Array.IndexOf(Microphone.devices,device)<0)throw new InvalidOperationException("Selected microphone is no longer available");
            if(Microphone.IsRecording(device))throw new InvalidOperationException("The selected microphone is already recording in Unity. Stop the other microphone operation first.");
            Microphone.GetDeviceCaps(device,out int min,out int max);
            int rate=SelectRate(requestedRate,AudioSettings.outputSampleRate,min,max);
            clip=Microphone.Start(device,true,8,rate);if(clip==null)throw new IOException("Microphone could not start at "+rate+" Hz; try a different capture rate/device and check Unity Audio settings");started=true;
            encoder=new VoicePcmEncoder(clip.frequency,clip.channels);
            safetySamples=Math.Max(1,clip.frequency*40/1000); // keep a short distance from the native write head
            double deadline=clock.Elapsed.TotalSeconds+5;
            while(true){ct.ThrowIfCancellationRequested();writePosition=Microphone.GetPosition(device);if(writePosition>=safetySamples&&writePosition<clip.samples)break;if(clock.Elapsed.TotalSeconds>deadline)throw new TimeoutException("Microphone write position did not advance at "+rate+" Hz; check device, Unity Audio, Play Mode pause/focus and permissions");await Task.Delay(20,ct);}
            position=writePosition-safetySamples;
            lastPoll=lastAdvance=clock.Elapsed.TotalSeconds;
        }
        internal static int SelectRate(int requested,int output,int min,int max)
        {
            int rate=requested>0?requested:output>0?output:48000;
            if(min>0)rate=Math.Max(min,rate);if(max>0)rate=Math.Min(max,rate);
            if(rate<8000||rate>192000)throw new ArgumentException("Unsupported microphone sample rate: "+rate);
            return rate;
        }
        internal static int AvailableSamples(int read,int write,int length,int safety)
        {return Math.Max(0,(write-read+length)%length-safety);}
        public void Poll(Action<byte[]> emit)
        {
            if(!Microphone.IsRecording(device))throw new IOException("Microphone stopped unexpectedly");
            double now=clock.Elapsed.TotalSeconds;double gap=now-lastPoll;
            if(gap>=clip.samples/(double)clip.frequency-.5)throw new IOException("Microphone buffer overrun (Editor paused or stalled for "+gap.ToString("F2")+" s)");lastPoll=now;
            int next=Microphone.GetPosition(device);if(next<0||next>=clip.samples)throw new IOException("Invalid microphone position");
            int advanced=(next-writePosition+clip.samples)%clip.samples;
            if(advanced>(now-lastAdvance+.75)*clip.frequency)throw new IOException("Microphone write position jumped: "+writePosition+" -> "+next+" ("+advanced+" samples in "+(now-lastAdvance).ToString("F2")+" s). Check microphone device / Editor pause.");
            if(advanced>0){writePosition=next;lastAdvance=now;}else if(now-lastAdvance>2)throw new IOException("Microphone write position stopped: "+(device??"System default")+". Check Unity Audio, Play Mode pause/focus and device permissions.");
            int count=AvailableSamples(position,writePosition,clip.samples,safetySamples);
            Level*=(float)Math.Exp(-gap/.25);if(count==0)return;
            capturedSamples+=count;float peak=0;double energy=0;int valid=0;
            while(count>0){int n=Math.Min(count,Math.Min(2048,clip.samples-position));var block=new float[n*clip.channels];if(!clip.GetData(block,position))throw new IOException("Could not read microphone samples");foreach(float v in block)if(!float.IsNaN(v)&&!float.IsInfinity(v)){peak=Math.Max(peak,Math.Abs(v));energy+=(double)v*v;valid++;}encoder.Feed(block,emit);position=(position+n)%clip.samples;count-=n;}
            rms=valid>0?(float)Math.Sqrt(energy/valid):0;peakEver=Math.Max(peakEver,peak);Level=Math.Max(peak,Level);
        }
        public void Dispose(){if(started){started=false;Microphone.End(device);}if(clip!=null){UnityEngine.Object.Destroy(clip);clip=null;}}
    }
    // A caller owns cancellation and the target. No audio files are persisted.
    public static class VoiceInput
    {
        const int MaxWav=16*1024*1024;
        public static async Task<byte[]> RecordAsync(string device,Func<bool> finish,Action<float> level,CancellationToken ct,Action onStarted=null,Action<VoiceCaptureStats> diagnostics=null,int captureRate=0)
        {
            using(var mic=new MicrophoneCapture(device,captureRate))using(var pcm=new MemoryStream()){
                await mic.StartAsync(ct);onStarted?.Invoke();diagnostics?.Invoke(mic.Snapshot());int max=VoicePcmEncoder.Rate*2*30;var clock=System.Diagnostics.Stopwatch.StartNew();
                while(!finish()&&pcm.Length<max&&clock.Elapsed.TotalSeconds<30){ct.ThrowIfCancellationRequested();mic.Poll(b=>{if(pcm.Length+b.Length<=max)pcm.Write(b,0,b.Length);});level?.Invoke(mic.Level);diagnostics?.Invoke(mic.Snapshot());if(pcm.Length+VoicePcmEncoder.FrameBytes>max)break;await Task.Delay(20,ct);}
                ct.ThrowIfCancellationRequested();if(pcm.Length<VoicePcmEncoder.Rate/2)throw new IOException("Recording is too short (minimum 0.25 seconds)");return VoicePcmEncoder.Wav(pcm.ToArray());
            }
        }
        static async Task<(WebSocketMessageType type,byte[] bytes)> Receive(WebSocket ws,CancellationToken ct)
        {
            var buffer=new byte[8192];using(var data=new MemoryStream()){
                WebSocketReceiveResult r;do{r=await ws.ReceiveAsync(new ArraySegment<byte>(buffer),ct);if(r.MessageType==WebSocketMessageType.Close)throw new IOException("Voice WebSocket closed: "+r.CloseStatus+" "+r.CloseStatusDescription);if(data.Length+r.Count>MaxWav)throw new IOException("Voice message too large");data.Write(buffer,0,r.Count);}while(!r.EndOfMessage);return (r.MessageType,data.ToArray());}
        }
        static async Task ReadLoop(WebSocket ws,Queue<byte[]> pending,Action<string> state,CancellationToken ct)
        {
            while(true){ct.ThrowIfCancellationRequested();var msg=await Receive(ws,ct);ct.ThrowIfCancellationRequested();if(msg.type==WebSocketMessageType.Binary){if(msg.bytes.Length<44||Encoding.ASCII.GetString(msg.bytes,0,4)!="RIFF"||Encoding.ASCII.GetString(msg.bytes,8,4)!="WAVE")throw new IOException("Invalid voice WAV from Engine");if(pending.Count>=3){state?.Invoke("queue_full");continue;}pending.Enqueue(msg.bytes);}else{var type=JObject.Parse(Encoding.UTF8.GetString(msg.bytes)).Value<string>("type");if(type=="speech"||type=="listening")state?.Invoke(type);else if(type=="error")throw new IOException("Engine voice stream error");}}
        }
        // A standalone microphone test does not open a socket, send audio or create a file.
        public static async Task MonitorAsync(string device,Action<VoiceCaptureStats> diagnostics,CancellationToken ct,Action onStarted=null,int captureRate=0)
        {
            using(var mic=new MicrophoneCapture(device,captureRate)){
                await mic.StartAsync(ct);onStarted?.Invoke();
                while(true){ct.ThrowIfCancellationRequested();mic.Poll(_=>{});diagnostics?.Invoke(mic.Snapshot());await Task.Delay(15,ct);}
            }
        }
        static async Task CaptureLoop(MicrophoneCapture mic,VoiceFrameBuffer frames,Action<float> level,Action<VoiceCaptureStats> diagnostics,CancellationToken ct)
        {
            while(true){ct.ThrowIfCancellationRequested();try{mic.Poll(frames.Enqueue);}finally{level?.Invoke(mic.Level);diagnostics?.Invoke(mic.Snapshot(frames));}await Task.Delay(15,ct);}
        }
        // No Unity APIs or callbacks on this worker. One WebSocket writer at a time.
        static async Task SendLoop(WebSocket ws,VoiceFrameBuffer frames,CancellationToken ct)
        {
            while(true){ct.ThrowIfCancellationRequested();var frame=await frames.TakeAsync(ct).ConfigureAwait(false);
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                    deadline.CancelAfter(3000);
                    using(deadline.Token.Register(()=>{try{ws.Abort();}catch{}})){
                        try{await ws.SendAsync(new ArraySegment<byte>(frame),WebSocketMessageType.Binary,true,deadline.Token).ConfigureAwait(false);deadline.Token.ThrowIfCancellationRequested();frames.MarkSent();}
                        catch(Exception e)when(deadline.IsCancellationRequested&&!ct.IsCancellationRequested){throw new TimeoutException("Voice WebSocket send timed out (3 s; sent "+frames.Sent+" frames, queued "+frames.Count+")",e);}
                    }
                }
            }
        }
        static async Task ProcessLoop(Queue<byte[]> pending,Func<byte[],CancellationToken,Task> utterance,CancellationToken ct)
        {while(true){ct.ThrowIfCancellationRequested();if(pending.Count>0)await utterance(pending.Dequeue(),ct);else await Task.Delay(25,ct);}}
        public static async Task ListenAsync(MotionApiClient api,string device,float threshold,Action<string> state,Action<float> level,Func<byte[],CancellationToken,Task> utterance,CancellationToken ct,Action<VoiceCaptureStats> diagnostics=null,int captureRate=0)
        {
            if(api==null||utterance==null||float.IsNaN(threshold)||threshold<.1f||threshold>.95f)throw new ArgumentException("Invalid voice settings");
            using(var mic=new MicrophoneCapture(device,captureRate))using(var session=CancellationTokenSource.CreateLinkedTokenSource(ct))using(var frames=new VoiceFrameBuffer()){
                var token=session.Token;var uri=api.VoiceSocketUri();state?.Invoke("connecting");WebSocket ws=null;
                try{
                using(var handshake=CancellationTokenSource.CreateLinkedTokenSource(token)){handshake.CancelAfter(15000);try{ws=await api.ConnectSocketAsync(true,handshake.Token);var hello=Encoding.UTF8.GetBytes(new JObject{["threshold"]=threshold}.ToString(Newtonsoft.Json.Formatting.None));await ws.SendAsync(new ArraySegment<byte>(hello),WebSocketMessageType.Text,true,handshake.Token);var ready=await Receive(ws,handshake.Token);if(ready.type!=WebSocketMessageType.Text||JObject.Parse(Encoding.UTF8.GetString(ready.bytes)).Value<string>("type")!="ready")throw new IOException("Engine voice ready not received");}catch(OperationCanceledException)when(!token.IsCancellationRequested){throw new TimeoutException("Voice WebSocket handshake timed out: "+uri);}}
                state?.Invoke("mic_start");await mic.StartAsync(token);state?.Invoke("listening");diagnostics?.Invoke(mic.Snapshot(frames));var pending=new Queue<byte[]>();
                var tasks=new[]{CaptureLoop(mic,frames,level,diagnostics,token),Task.Run(()=>SendLoop(ws,frames,token)),ReadLoop(ws,pending,state,token),ProcessLoop(pending,utterance,token)};
                try{var first=await Task.WhenAny(tasks);await first;ct.ThrowIfCancellationRequested();}
                finally{session.Cancel();ws.Abort();try{await Task.WhenAll(tasks);}catch(Exception){}mic.Dispose();pending.Clear();}
                }finally{ws?.Dispose();}
            }
        }
    }
}
