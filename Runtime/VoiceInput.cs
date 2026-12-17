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
    // Unity microphone APIs must be called from the Unity main thread (Play Mode).
    sealed class MicrophoneCapture:IDisposable
    {
        readonly string device; AudioClip clip; VoicePcmEncoder encoder; int position; bool started;
        double lastPoll,lastSample; readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
        public float Level {get;private set;}
        public MicrophoneCapture(string device){this.device=string.IsNullOrEmpty(device)?null:device;}
        public async Task StartAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if(Microphone.devices.Length==0)throw new InvalidOperationException("No microphone found");
            if(device!=null&&Array.IndexOf(Microphone.devices,device)<0)throw new InvalidOperationException("Selected microphone is no longer available");
            Microphone.GetDeviceCaps(device,out int min,out int max);int rate=max==0?48000:Math.Max(min,Math.Min(48000,max));
            clip=Microphone.Start(device,true,4,rate);started=true;if(clip==null)throw new IOException("Microphone could not start");
            encoder=new VoicePcmEncoder(clip.frequency,clip.channels);double deadline=clock.Elapsed.TotalSeconds+5;
            while(Microphone.GetPosition(device)<=0){ct.ThrowIfCancellationRequested();if(clock.Elapsed.TotalSeconds>deadline)throw new TimeoutException("Microphone did not start; check device and permissions");await Task.Delay(20,ct);}
            position=0;lastPoll=lastSample=clock.Elapsed.TotalSeconds;
        }
        public void Poll(Action<byte[]> emit)
        {
            if(!Microphone.IsRecording(device))throw new IOException("Microphone stopped unexpectedly");
            double now=clock.Elapsed.TotalSeconds;if(now-lastPoll>=3.5)throw new IOException("Microphone buffer overrun (Editor paused or stalled)");lastPoll=now;
            int next=Microphone.GetPosition(device);if(next<0||next>=clip.samples)throw new IOException("Invalid microphone position");int count=(next-position+clip.samples)%clip.samples;if(count==0){if(now-lastSample>2)throw new IOException("Microphone stopped supplying samples");return;}lastSample=now;
            float peak=0;while(count>0){int n=Math.Min(count,Math.Min(2048,clip.samples-position));var block=new float[n*clip.channels];if(!clip.GetData(block,position))throw new IOException("Could not read microphone samples");foreach(float v in block)peak=Math.Max(peak,Math.Abs(v));encoder.Feed(block,emit);position=(position+n)%clip.samples;count-=n;}Level=peak;
        }
        public void Dispose(){if(started){started=false;Microphone.End(device);}if(clip!=null){UnityEngine.Object.Destroy(clip);clip=null;}}
    }
    // A caller owns cancellation and the target. No audio files are persisted.
    public static class VoiceInput
    {
        const int MaxWav=16*1024*1024;
        public static async Task<byte[]> RecordAsync(string device,Func<bool> finish,Action<float> level,CancellationToken ct,Action onStarted=null)
        {
            using(var mic=new MicrophoneCapture(device))using(var pcm=new MemoryStream()){
                await mic.StartAsync(ct);onStarted?.Invoke();int max=VoicePcmEncoder.Rate*2*30;var clock=System.Diagnostics.Stopwatch.StartNew();
                while(!finish()&&pcm.Length<max&&clock.Elapsed.TotalSeconds<30){ct.ThrowIfCancellationRequested();mic.Poll(b=>{if(pcm.Length+b.Length<=max)pcm.Write(b,0,b.Length);});level?.Invoke(mic.Level);if(pcm.Length+VoicePcmEncoder.FrameBytes>max)break;await Task.Delay(20,ct);}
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
        static async Task SendLoop(WebSocket ws,MicrophoneCapture mic,Action<float> level,CancellationToken ct)
        {
            var frames=new Queue<byte[]>();while(true){ct.ThrowIfCancellationRequested();mic.Poll(frames.Enqueue);if(frames.Count>64)throw new IOException("Voice transport fell behind");level?.Invoke(mic.Level);while(frames.Count>0){using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)){deadline.CancelAfter(3000);try{await ws.SendAsync(new ArraySegment<byte>(frames.Dequeue()),WebSocketMessageType.Binary,true,deadline.Token);}catch(OperationCanceledException)when(!ct.IsCancellationRequested){throw new TimeoutException("Voice WebSocket send timed out");}}}await Task.Delay(15,ct);}
        }
        static async Task ProcessLoop(Queue<byte[]> pending,Func<byte[],CancellationToken,Task> utterance,CancellationToken ct)
        {while(true){ct.ThrowIfCancellationRequested();if(pending.Count>0)await utterance(pending.Dequeue(),ct);else await Task.Delay(25,ct);}}
        public static async Task ListenAsync(MotionApiClient api,string device,float threshold,Action<string> state,Action<float> level,Func<byte[],CancellationToken,Task> utterance,CancellationToken ct)
        {
            if(api==null||utterance==null||float.IsNaN(threshold)||threshold<.1f||threshold>.95f)throw new ArgumentException("Invalid voice settings");
            using(var mic=new MicrophoneCapture(device))using(var session=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                var token=session.Token;var uri=api.VoiceSocketUri();state?.Invoke("connecting");WebSocket ws=null;
                try{
                using(var handshake=CancellationTokenSource.CreateLinkedTokenSource(token)){handshake.CancelAfter(15000);try{ws=await api.ConnectSocketAsync(true,handshake.Token);var hello=Encoding.UTF8.GetBytes(new JObject{["threshold"]=threshold}.ToString(Newtonsoft.Json.Formatting.None));await ws.SendAsync(new ArraySegment<byte>(hello),WebSocketMessageType.Text,true,handshake.Token);var ready=await Receive(ws,handshake.Token);if(ready.type!=WebSocketMessageType.Text||JObject.Parse(Encoding.UTF8.GetString(ready.bytes)).Value<string>("type")!="ready")throw new IOException("Engine voice ready not received");}catch(OperationCanceledException)when(!token.IsCancellationRequested){throw new TimeoutException("Voice WebSocket handshake timed out: "+uri);}}
                await mic.StartAsync(token);state?.Invoke("listening");var pending=new Queue<byte[]>();var tasks=new[]{ReadLoop(ws,pending,state,token),SendLoop(ws,mic,level,token),ProcessLoop(pending,utterance,token)};
                try{var first=await Task.WhenAny(tasks);await first;ct.ThrowIfCancellationRequested();}
                finally{session.Cancel();ws.Abort();mic.Dispose();try{await Task.WhenAll(tasks);}catch(Exception){}pending.Clear();}
                }finally{ws?.Dispose();}
            }
        }
    }
}
