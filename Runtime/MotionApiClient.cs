using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace MotionAI
{
    public sealed class GenerationRequest
    {
        public string Input="Wave the right hand";
        public string Model="ardy";
        public float Duration=4;
        public int Steps=4;
        public long? Seed;
        public string Language, OutputLanguage, SessionId;
        public bool LowLatency;
        public Pose InitialPose,TargetPose;
        public JArray Segments,Waypoints;
        public bool Continuous=true;
        public JObject ToJson(bool stream)
        {
            if(string.IsNullOrWhiteSpace(Input)||Input.Length>4000||float.IsNaN(Duration)||Duration<0.2f||Duration>60||Steps<1||Steps>10||Seed<0||Seed>4294967295L)throw new ArgumentException("Invalid generation options");
            var j=new JObject{["model"]=Model,["input"]=Input,["duration"]=Duration,["steps"]=Steps,["stream"]=stream,["response_format"]="vrma",["low_latency"]=LowLatency};
            if(!string.IsNullOrWhiteSpace(Language))j["language"]=Language;if(!string.IsNullOrWhiteSpace(OutputLanguage))j["output_language"]=OutputLanguage;if(!string.IsNullOrWhiteSpace(SessionId)){if(!System.Text.RegularExpressions.Regex.IsMatch(SessionId,"^[0-9a-f]{32}$"))throw new ArgumentException("Invalid Engine session ID");j["session_id"]=SessionId;}
            if(Seed.HasValue)j["seed"]=Seed.Value;if(InitialPose!=null)j["initialPose"]=InitialPose.ToCondition();if(TargetPose!=null)j["targetPose"]=TargetPose.ToCondition(true);if(Waypoints!=null)j["waypoints"]=Waypoints.DeepClone();if(Segments!=null){j["segments"]=Segments.DeepClone();j["continuous"]=Continuous;}return j;
        }
    }
    public sealed class MotionApiClient
    {
        readonly string root,token;
        public int TimeoutSeconds=180;
        public bool AllowInsecureRemoteHttp;
        // Diagnostic opt-out for this client only. Never change global TLS policy.
        public bool VerifyTlsCertificate=true;
        sealed class DevelopmentCertificateHandler:CertificateHandler
        {protected override bool ValidateCertificate(byte[] certificateData)=>true;}
        public string BaseUrl=>root;
        // Accept an Engine base URL, /v1, or a known pasted endpoint; preserve a reverse-proxy prefix and explicit port.
        public static string NormalizeBaseUrl(string baseUrl)
        {
            string value=(baseUrl??"").Trim();
            if(!Uri.TryCreate(value,UriKind.Absolute,out var u)||(u.Scheme!="https"&&u.Scheme!="http")||string.IsNullOrEmpty(u.Host)||!string.IsNullOrEmpty(u.UserInfo)||!string.IsNullOrEmpty(u.Query)||!string.IsNullOrEmpty(u.Fragment))throw new ArgumentException("Invalid API Base URL (use HTTP or HTTPS, without credentials, query or fragment)");
            string path=u.AbsolutePath.TrimEnd('/');
            foreach(var suffix in new[]{"/v1/motions/generations","/v1/motions/descriptions","/v1/motions/defaults","/v1/motions/voice/live","/v1/motions/voice/prepare","/v1/motions/voice/status","/v1/motions/voice","/v1/motions/poses/realtime","/v1/models","/v1","/health"})
                if(path.EndsWith(suffix,StringComparison.Ordinal)){path=path.Substring(0,path.Length-suffix.Length);break;}
            return u.GetLeftPart(UriPartial.Authority)+path;
        }
        public MotionApiClient(string baseUrl,string apiKey){root=NormalizeBaseUrl(baseUrl);token=apiKey??"";}
        UnityWebRequest Configure(UnityWebRequest req){var u=new Uri(req.url);if(u.Scheme=="http"&&!u.IsLoopback&&!AllowInsecureRemoteHttp){req.Dispose();throw new InvalidOperationException("Remote HTTP is disabled; use HTTPS or explicitly allow trusted LAN HTTP.");}try{req.timeout=Math.Max(1,TimeoutSeconds);req.redirectLimit=0;
                if(u.Scheme=="https"&&!VerifyTlsCertificate){req.certificateHandler=new DevelopmentCertificateHandler();req.disposeCertificateHandlerOnDispose=true;}
                if(token.Length>0)req.SetRequestHeader("Authorization","Bearer "+token);return req;}
            catch{req.Dispose();throw;}}
        UnityWebRequest JsonRequest(string path,JObject body,DownloadHandler download){var r=new UnityWebRequest(root+path,"POST");r.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString(Formatting.None)));r.downloadHandler=download;r.SetRequestHeader("Content-Type","application/json");return Configure(r);}
        static string ErrorMessage(UnityWebRequest req){try{var text=req.downloadHandler?.text;if(!string.IsNullOrEmpty(text)&&text.Length<65536){var j=JObject.Parse(text);return (string)j["error"]?["message"]??req.error;}}catch(Exception){}return req.error;}
        static async Task Send(UnityWebRequest req,CancellationToken ct,Action pump=null)
        {
            ct.ThrowIfCancellationRequested();var clock=System.Diagnostics.Stopwatch.StartNew();var op=req.SendWebRequest();
            try{
                while(!op.isDone){ct.ThrowIfCancellationRequested();
                    if(clock.Elapsed.TotalSeconds>=req.timeout)throw new TimeoutException("Request timed out after "+req.timeout+" seconds\n"+req.method+" "+req.url);
                    pump?.Invoke();await Task.Delay(25,ct); // resume on Unity's main synchronization context; avoid a tight yield loop
                }
                ct.ThrowIfCancellationRequested();if(req.result!=UnityWebRequest.Result.Success)throw new MotionHttpException(req.responseCode,ErrorMessage(req),req.method+" "+req.url);pump?.Invoke();
            }catch{if(!op.isDone)req.Abort();throw;}
        }
        public async Task<JObject> HealthAsync(CancellationToken ct=default){using(var r=Configure(UnityWebRequest.Get(root+"/health"))){await Send(r,ct);return JObject.Parse(r.downloadHandler.text);}}
        public async Task<JObject> DefaultsAsync(CancellationToken ct=default){using(var r=Configure(UnityWebRequest.Get(root+"/v1/motions/defaults"))){await Send(r,ct);return JObject.Parse(r.downloadHandler.text);}}
        public async Task<JObject> ModelsAsync(CancellationToken ct=default){using(var r=Configure(UnityWebRequest.Get(root+"/v1/models"))){await Send(r,ct);return JObject.Parse(r.downloadHandler.text);}}
        public Uri PoseSocketUri()=>SocketUri("/v1/motions/poses/realtime");
        public Uri VoiceSocketUri()=>SocketUri("/v1/motions/voice/live");
        Uri SocketUri(string path){var u=new Uri(root);if(u.Scheme=="http"&&!u.IsLoopback&&!AllowInsecureRemoteHttp)throw new InvalidOperationException("Remote HTTP is disabled");return new UriBuilder(root+path){Scheme=u.Scheme=="https"?"wss":"ws"}.Uri;}
        internal Task<System.Net.WebSockets.WebSocket> ConnectSocketAsync(bool voice,CancellationToken ct)
        {return EngineWebSocket.ConnectAsync(voice?VoiceSocketUri():PoseSocketUri(),token,VerifyTlsCertificate,ct);}
        // No microphone, avatar or pose data needed for a ready-message probe.
        public async Task<JObject> CheckWebSocketAsync(bool voice,CancellationToken ct=default)
        {
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                deadline.CancelAfter(15000);var token=deadline.Token;var uri=voice?VoiceSocketUri():PoseSocketUri();
                try{using(var ws=await ConnectSocketAsync(voice,token)){
                    var hello=voice?new JObject{["threshold"]=.5}:new JObject{["type"]="start",["version"]=1,["recognize"]=false};
                    var bytes=Encoding.UTF8.GetBytes(hello.ToString(Formatting.None));
                    await ws.SendAsync(new ArraySegment<byte>(bytes),System.Net.WebSockets.WebSocketMessageType.Text,true,token);
                    var buffer=new byte[4096];using(var data=new MemoryStream()){
                        System.Net.WebSockets.WebSocketReceiveResult r;do{r=await ws.ReceiveAsync(new ArraySegment<byte>(buffer),token);if(r.MessageType!=System.Net.WebSockets.WebSocketMessageType.Text)throw new IOException("Expected ready text message; received "+r.MessageType+" "+r.CloseStatusDescription);if(data.Length+r.Count>65536)throw new IOException("Ready message too large");data.Write(buffer,0,r.Count);}while(!r.EndOfMessage);
                        var j=JObject.Parse(Encoding.UTF8.GetString(data.ToArray()));if(j.Value<string>("type")!="ready")throw new IOException("Engine did not return ready: "+j.Value<string>("type"));return j;
                    }
                }}catch(Exception e)when(!ct.IsCancellationRequested&&deadline.IsCancellationRequested){throw new TimeoutException("WebSocket ready timeout: "+uri,e);}
            }
        }
        public async Task<byte[]> GenerateAsync(GenerationRequest options,CancellationToken ct=default)
        {using(var r=JsonRequest("/v1/motions/generations",options.ToJson(false),new DownloadHandlerBuffer())){await Send(r,ct);var b=r.downloadHandler.data;if(b==null||b.Length>VrmaCodec.MaxBytes)throw new IOException("Invalid VRMA response size");return b;}}
        public async Task<byte[]> GenerateStreamAsync(GenerationRequest options,Action<JObject> onEvent=null,CancellationToken ct=default)
        {
            var h=new SseDownload();byte[] result=null;bool done=false;
            void Pump(){if(h.Failure!=null)throw new IOException(h.Failure);while(h.Events.TryDequeue(out var line)){if(line=="[DONE]"){done=true;continue;}var j=JObject.Parse(line);string type=j.Value<string>("type")??j.Value<string>("event");if(type=="error")throw new IOException("Generation stream reported an error: "+((string)j["error"]?["message"]??j.Value<string>("message")??"unknown"));if(type=="final"||j["vrma_base64"]!=null){var b=j.Value<string>("vrma_base64")??throw new IOException("Missing final VRMA");if(b.Length>VrmaCodec.MaxBytes*2)throw new IOException("VRMA too large");result=Convert.FromBase64String(b);if(result.Length>VrmaCodec.MaxBytes)throw new IOException("VRMA too large");}onEvent?.Invoke(j);}}
            using(var r=JsonRequest("/v1/motions/generations",options.ToJson(true),h)){r.SetRequestHeader("Accept","text/event-stream");await Send(r,ct,Pump);}
            if(result==null||!done)throw new IOException("Incomplete generation SSE response");return result;
        }
        public async Task<JObject> VoiceStatusAsync(CancellationToken ct=default)
        {using(var r=Configure(UnityWebRequest.Get(root+"/v1/motions/voice/status"))){await Send(r,ct);return JObject.Parse(r.downloadHandler.text);}}
        public async Task<VoicePlan> PrepareVoiceAsync(byte[] wav,string language=null,string outputLanguage=null,CancellationToken ct=default)
        {
            if(wav==null||wav.Length==0||wav.Length>16*1024*1024)throw new ArgumentException("Audio must be 1 byte to 16 MiB");
            var form=new List<IMultipartFormSection>{new MultipartFormFileSection("file",wav,"recording.wav","audio/wav")};
            if(!string.IsNullOrWhiteSpace(language))form.Add(new MultipartFormDataSection("language",language));
            if(!string.IsNullOrWhiteSpace(outputLanguage))form.Add(new MultipartFormDataSection("output_language",outputLanguage));
            using(var r=Configure(UnityWebRequest.Post(root+"/v1/motions/voice/prepare",form))){await Send(r,ct);return VoicePlan.Parse(JObject.Parse(r.downloadHandler.text));}
        }
        public async Task<byte[]> GenerateVoiceAsync(byte[] audio,string filename="input.wav",int steps=4,string language=null,string outputLanguage=null,string sessionId=null,Pose initialPose=null,CancellationToken ct=default,Pose targetPose=null)
        {
            if(audio==null||audio.Length==0||audio.Length>16*1024*1024||steps<1||steps>10)throw new ArgumentException("Invalid audio/steps");
            var form=new List<IMultipartFormSection>{new MultipartFormFileSection("file",audio,Path.GetFileName(filename),"application/octet-stream"),new MultipartFormDataSection("steps",steps.ToString(System.Globalization.CultureInfo.InvariantCulture))};
            if(!string.IsNullOrWhiteSpace(language))form.Add(new MultipartFormDataSection("language",language));// Engine 0.14.6 voice generation does not declare output_language (unlike voice/prepare).
            if(!string.IsNullOrWhiteSpace(sessionId))form.Add(new MultipartFormDataSection("session_id",sessionId));if(initialPose!=null)form.Add(new MultipartFormDataSection("initialPose",initialPose.ToCondition().ToString(Formatting.None)));if(targetPose!=null)form.Add(new MultipartFormDataSection("targetPose",targetPose.ToCondition(true).ToString(Formatting.None)));
            using(var r=Configure(UnityWebRequest.Post(root+"/v1/motions/voice",form))){await Send(r,ct);var b=r.downloadHandler.data;VrmaCodec.Read(b);return b;}
        }
        public async Task<JObject> DescribeAsync(byte[] vrma,string model="mg-motionllm-m2t",CancellationToken ct=default,string outputLanguage=null)
        {if(vrma==null||vrma.Length>16*1024*1024)throw new ArgumentException("VRMA must be <=16 MiB");var form=new List<IMultipartFormSection>{new MultipartFormFileSection("file",vrma,"motion.vrma","application/octet-stream"),new MultipartFormDataSection("model",model)};if(!string.IsNullOrWhiteSpace(outputLanguage))form.Add(new MultipartFormDataSection("output_language",outputLanguage));using(var r=Configure(UnityWebRequest.Post(root+"/v1/motions/descriptions",form))){await Send(r,ct);return JObject.Parse(r.downloadHandler.text);}}
    }
    public sealed class MotionHttpException:IOException
    {public long StatusCode {get;} public MotionHttpException(long status,string error,string request=null):base((status<=0?"Transport error (no HTTP response)":"HTTP "+status)+": "+error+(string.IsNullOrEmpty(request)?"":"\n"+request)){StatusCode=status;}}
    // Parses arbitrary HTTP byte boundaries, CRLF, and multi-line SSE data fields.
    public sealed class SseParser
    {
        readonly List<byte> line=new List<byte>();readonly StringBuilder data=new StringBuilder();readonly Action<string> emit;const int MaxLine=48*1024*1024;
        public SseParser(Action<string> callback){emit=callback??throw new ArgumentNullException(nameof(callback));}
        public void Feed(byte[] bytes,int count){if(bytes==null||count<0||count>bytes.Length)throw new ArgumentException("Invalid SSE bytes");for(int i=0;i<count;i++){if(bytes[i]==10){Line();line.Clear();}else{if(line.Count>=MaxLine)throw new IOException("SSE line too large");line.Add(bytes[i]);}}}
        void Line(){string s=Encoding.UTF8.GetString(line.ToArray()).TrimEnd('\r');if(s.Length==0){Dispatch();return;}if(s.StartsWith("data:",StringComparison.Ordinal)){string value=s.Substring(5);if(value.StartsWith(" "))value=value.Substring(1);if(data.Length>0)data.Append('\n');if(data.Length+value.Length>MaxLine)throw new IOException("SSE event too large");data.Append(value);}}
        void Dispatch(){if(data.Length>0){emit(data.ToString());data.Clear();}}
        public void Finish(){if(line.Count>0){Line();line.Clear();}Dispatch();}
    }
    sealed class SseDownload:DownloadHandlerScript
    {
        public readonly ConcurrentQueue<string> Events=new ConcurrentQueue<string>();readonly SseParser parser;public string Failure{get;private set;}
        public SseDownload():base(new byte[64*1024]){parser=new SseParser(s=>Events.Enqueue(s));}
        protected override bool ReceiveData(byte[] data,int length){try{if(length>0)parser.Feed(data,length);return true;}catch(Exception e){Failure=e.Message;return false;}}
        protected override void CompleteContent(){try{parser.Finish();}catch(Exception e){Failure=e.Message;}}
    }
    // Explicit opt-in cache, only used for seeded requests; no plaintext credentials or prompts in filenames.
    public static class MotionCache
    {
        public static string Key(string url,GenerationRequest r){if(!string.IsNullOrEmpty(r.SessionId))throw new ArgumentException("Live session requests cannot be cached");using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(url+"\n"+r.ToJson(false).ToString(Formatting.None)))).Replace("-","").ToLowerInvariant();}
        static string PathFor(string key){if(key==null||key.Length!=64||System.Text.RegularExpressions.Regex.IsMatch(key,"[^0-9a-f]"))throw new ArgumentException("Invalid cache key");return Path.Combine(Application.temporaryCachePath,"MotionAI",key+".vrma");}
        public static byte[] Load(string key){string p=PathFor(key);return File.Exists(p)&&new FileInfo(p).Length<=VrmaCodec.MaxBytes?File.ReadAllBytes(p):null;}
        public static void Save(string key,byte[] bytes){if(bytes.Length>VrmaCodec.MaxBytes)throw new ArgumentException("Cache entry too large");string p=PathFor(key);Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllBytes(p,bytes);var files=new DirectoryInfo(Path.GetDirectoryName(p)).GetFiles("*.vrma");Array.Sort(files,(a,b)=>b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));long total=0;foreach(var f in files){total+=f.Length;if(total>128L*1024*1024)try{f.Delete();}catch(IOException){}}}
    }
}
