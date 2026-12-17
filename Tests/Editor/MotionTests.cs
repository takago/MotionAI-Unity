using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MotionAI.Tests
{
    public sealed class MotionTests
    {
        [Test] public void PoseCadenceDoesNotDriftOrBackfill()
        {
            var method=typeof(SharedPoseSession).GetMethod("NextSampleDeadline",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            double Next(double due,double now)=>(double)method.Invoke(null,new object[]{due,now,.05});
            Assert.AreEqual(.1,Next(.05,.063),1e-9);
            Assert.AreEqual(.35,Next(.05,.321),1e-9);
            Assert.AreEqual(.1,Next(.1,.09),1e-9);
        }
        static object PoseMethod(string name,params object[] args)=>typeof(SharedPoseSession).GetMethod(name,System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,args);
        [Test] public void AckReceiptAndSampleAgeAreIndependent()
        {
            bool Fresh(double now,double receipt,double sample,double capture,double timeout)=>(bool)PoseMethod("Fresh",now,receipt,sample,capture,timeout);
            Assert.IsTrue(Fresh(10,9.7,9.05,9.98,1.25)); // old .75 capture-age rule rejected this
            Assert.IsFalse(Fresh(10,9.7,8.6,9.98,3)); // excessive transit
            Assert.IsFalse(Fresh(10,9.7,9.05,9,3)); // stalled local capture
            Assert.IsFalse(Fresh(10,8.9,8.8,9.98,.75)); // expired receipt
            Assert.IsFalse(Fresh(10,9.9,8.4,9.98,3)); // ancient sample
            Assert.IsFalse(Fresh(10,-1,-1,9.98,3)); // no ACK
        }
        [Test] public void PendingMotionWaitIsBounded()
        {
            int Decide(bool fresh,double now,bool deferred)=>(int)PoseMethod("PendingDecision",fresh,now,10d,10.75d,deferred);
            Assert.AreEqual(0,Decide(false,10.1,false));
            Assert.AreEqual(1,Decide(true,10.5,true));
            Assert.AreEqual(2,Decide(false,10.75,true));
            Assert.AreEqual(2,Decide(true,10.8,true));
            Assert.AreEqual(2,Decide(true,10.8,false));
            Assert.AreEqual(1,(int)PoseMethod("PendingDecision",true,10.01d,10d,10d,false));
            Assert.AreEqual(2,Decide(true,11.1,false));
            Assert.AreEqual(1,Decide(true,10.01,false));
        }
        // RFC 6455 example handshake; validates the new transport's HTTP upgrade before framing.
        static void ValidateUpgrade(string headers)
        {
            var type=typeof(MotionApiClient).Assembly.GetType("MotionAI.EngineWebSocket",true);
            var method=type.GetMethod("ValidateUpgrade",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            try{method.Invoke(null,new object[]{headers,"dGhlIHNhbXBsZSBub25jZQ=="});}
            catch(System.Reflection.TargetInvocationException e){throw e.InnerException;}
        }
        const string UpgradeHeaders="HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: keep-alive, Upgrade\r\nSec-WebSocket-Accept: s3pPLMBiTxaQ9kYGzzhZRbK+xOo=\r\n\r\n";
        [Test] public void WebSocketUpgradeAcceptsRfcExample(){Assert.DoesNotThrow(()=>ValidateUpgrade(UpgradeHeaders));}
        [Test] public void WebSocketUpgradeRejectsWrongAccept(){Assert.Throws<System.IO.IOException>(()=>ValidateUpgrade(UpgradeHeaders.Replace("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=","wrong")));}
        [Test] public void WebSocketUpgradeRejectsRedirect(){Assert.Throws<System.IO.IOException>(()=>ValidateUpgrade(UpgradeHeaders.Replace("101 Switching Protocols","302 Found")));}
        [Test] public void WebSocketUpgradeRejectsUnexpectedExtension(){Assert.Throws<System.IO.IOException>(()=>ValidateUpgrade(UpgradeHeaders.Replace("\r\n\r\n","\r\nSec-WebSocket-Extensions: permessage-deflate\r\n\r\n")));}
        [Test] public void VoiceSocketAndNormalization(){var api=new MotionApiClient("https://example.org:38003/prefix/v1/motions/voice/live","");Assert.AreEqual("wss://example.org:38003/prefix/v1/motions/voice/live",api.VoiceSocketUri().AbsoluteUri);Assert.Throws<InvalidOperationException>(()=>new MotionApiClient("http://example.org","").VoiceSocketUri());}
        // The buffer is internal to the transport; exercise it without Unity microphone hardware.
        [Test] public async System.Threading.Tasks.Task VoiceFrameBufferPreservesOrderAndBoundsBackpressure()
        {
            var type=typeof(VoiceInput).Assembly.GetType("MotionAI.VoiceFrameBuffer",true);
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var enqueue=type.GetMethod("Enqueue",flags);var take=type.GetMethod("TakeAsync",flags);var count=type.GetProperty("Count",flags);
            using(var queue=(IDisposable)Activator.CreateInstance(type,true)){
                for(int i=0;i<128;i++){var frame=new byte[1024];frame[0]=(byte)i;enqueue.Invoke(queue,new object[]{frame});}
                Assert.AreEqual(128,count.GetValue(queue));
                var full=Assert.Throws<System.Reflection.TargetInvocationException>(()=>enqueue.Invoke(queue,new object[]{new byte[1024]}));
                Assert.IsInstanceOf<System.IO.IOException>(full.InnerException);
                for(int i=0;i<128;i++){var frame=await (System.Threading.Tasks.Task<byte[]>)take.Invoke(queue,new object[]{System.Threading.CancellationToken.None});Assert.AreEqual(i,frame[0]);}
                Assert.AreEqual(0,count.GetValue(queue));
                using(var c=new System.Threading.CancellationTokenSource()){
                    var wait=(System.Threading.Tasks.Task<byte[]>)take.Invoke(queue,new object[]{c.Token});c.Cancel();
                    try{await wait;Assert.Fail("Empty queue wait did not cancel");}catch(OperationCanceledException){}
                }
            }
        }
        [TestCase(16000)][TestCase(44100)][TestCase(48000)] public void VoicePcmResamplesAcrossBlocks(int rate){var encoder=new VoicePcmEncoder(rate,2);var frames=new List<byte[]>();var samples=new float[rate*2];for(int i=0;i<samples.Length;i++)samples[i]=.5f;int cut=222;var a=new float[cut];var b=new float[samples.Length-cut];Array.Copy(samples,a,cut);Array.Copy(samples,cut,b,0,b.Length);encoder.Feed(a,frames.Add);encoder.Feed(b,frames.Add);Assert.AreEqual(31,frames.Count);foreach(var f in frames){Assert.AreEqual(1024,f.Length);Assert.AreEqual(0,f[0]);Assert.AreEqual(64,f[1]);}}
        static int MicHelper(string name,params object[] args)
        {var t=typeof(VoiceInput).Assembly.GetType("MotionAI.MicrophoneCapture",true);return (int)t.GetMethod(name,System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,args);}
        [Test] public void MicrophoneAutoUsesUnityAudioRate(){Assert.AreEqual(44100,MicHelper("SelectRate",0,44100,0,0));Assert.AreEqual(48000,MicHelper("SelectRate",0,0,0,0));Assert.AreEqual(16000,MicHelper("SelectRate",16000,48000,0,0));Assert.AreEqual(44100,MicHelper("SelectRate",48000,48000,16000,44100));}
        [Test] public void MicrophoneReadHeadKeepsSafetyDistance(){Assert.AreEqual(0,MicHelper("AvailableSamples",0,40,1000,40));Assert.AreEqual(60,MicHelper("AvailableSamples",0,100,1000,40));Assert.AreEqual(60,MicHelper("AvailableSamples",950,50,1000,40));}
        [Test] public void StudioConnectionDoesNotMutateStandaloneFields(){var go=new GameObject("connection test");try{var p=go.AddComponent<MotionPlayer>();p.useStandaloneConnectionOverride=true;p.baseUrl="http://127.0.0.1:28003";p.SetStudioConnection("https://example.org:38003","test",false,false);Assert.AreEqual("https://example.org:38003",p.CreateClient().BaseUrl);Assert.IsFalse(p.CreateClient().VerifyTlsCertificate);Assert.AreEqual("http://127.0.0.1:28003",p.baseUrl);Assert.IsTrue(p.verifyTlsCertificate);p.ClearStudioConnection();Assert.AreEqual("http://127.0.0.1:28003",p.CreateClient().BaseUrl);}finally{UnityEngine.Object.DestroyImmediate(go);}}
        [Test] public void VoicePcmSignedLittleEndian(){var e=new VoicePcmEncoder(16000,1);var frames=new List<byte[]>();var a=new float[512];a[0]=-1;a[1]=1;e.Feed(a,frames.Add);Assert.AreEqual(1,frames.Count);CollectionAssert.AreEqual(new byte[]{0,128,255,127},new ArraySegment<byte>(frames[0],0,4));}
        [Test] public void VoiceWavHeader(){var b=VoicePcmEncoder.Wav(new byte[1024]);Assert.AreEqual(1068,b.Length);Assert.AreEqual("RIFF",Encoding.ASCII.GetString(b,0,4));Assert.AreEqual("WAVE",Encoding.ASCII.GetString(b,8,4));Assert.AreEqual(16000,BitConverter.ToInt32(b,24));Assert.AreEqual(1024,BitConverter.ToInt32(b,40));}
        [Test] public void VoicePlanValidatesAndSkipsNonMotion(){var j=new JObject{["is_motion"]=true,["transcript"]="右手を振って",["prompt"]="Wave right hand",["duration"]=4};var p=VoicePlan.Parse(j);Assert.IsTrue(p.IsMotion);Assert.AreEqual("Wave right hand",p.DisplayPrompt);j["duration"]=61;Assert.Throws<System.IO.IOException>(()=>VoicePlan.Parse(j));Assert.IsFalse(VoicePlan.Parse(new JObject{["is_motion"]=false}).IsMotion);}
        [Test] public void GlbRoundTrip(){var m=new MotionData{Duration=2};var tr=new Track<Quaternion>();tr.Add(0,Quaternion.identity);tr.Add(2,Quaternion.AngleAxis(65,Vector3.forward));m.Rotations["rightUpperArm"]=tr;m.Hips.Add(0,Vector3.zero);m.Hips.Add(2,new Vector3(.2f,-.1f,.4f));var b=VrmaCodec.Write(m);Assert.AreEqual("glTF",Encoding.ASCII.GetString(b,0,4));var r=VrmaCodec.Read(b);Assert.AreEqual(2,r.Duration,1e-5f);Assert.Less(Quaternion.Angle(m.Sample(1).Rotation("rightUpperArm"),r.Sample(1).Rotation("rightUpperArm")),.01f);Assert.Less(Vector3.Distance(m.Sample(1).HipsOffset,r.Sample(1).HipsOffset),1e-5f);}
        [Test] public void InvalidGlbRejected(){Assert.Throws<FormatException>(()=>VrmaCodec.Read(new byte[20]));}
        [Test] public void SseArbitraryByteBoundaries(){var output=new List<string>();var p=new SseParser(output.Add);var b=Encoding.UTF8.GetBytes(": comment\r\ndata: {\"text\":\"日本語\"}\r\n\r\ndata: [DONE]\n\n");foreach(var x in b)p.Feed(new[]{x},1);p.Finish();Assert.AreEqual(2,output.Count);Assert.AreEqual("日本語",JObject.Parse(output[0]).Value<string>("text"));Assert.AreEqual("[DONE]",output[1]);}
        [Test] public void BlendIsContinuous(){var a=new Pose();var b=new Pose();a.Rotations["hips"]=Quaternion.identity;b.Rotations["hips"]=Quaternion.AngleAxis(90,Vector3.up);Assert.AreEqual(45,Quaternion.Angle(a.Rotation("hips"),PoseBlend.Mix(a,b,.5f).Rotation("hips")),.01f);}
        [Test] public void ConditionHasTwentyTwoBonesAndNoHorizontalOffset(){var p=new Pose{HipsOffset=new Vector3(.1f,-.3f,.2f)};var j=p.ToCondition();Assert.AreEqual(22,((JObject)j["rotations"]).Count);Assert.AreEqual(0,j["hipsOffset"][0].Value<float>(),1e-6f);Assert.AreEqual(-.1f,p.ToCondition(true)["hipsOffset"][0].Value<float>(),1e-6f);}
        [Test] public void RequestFields(){var r=new GenerationRequest{Input="Walk",Steps=4,Seed=42,InitialPose=new Pose()};var j=r.ToJson(true);Assert.AreEqual("Walk",j.Value<string>("input"));Assert.AreEqual("vrma",j.Value<string>("response_format"));Assert.IsTrue(j.Value<bool>("stream"));Assert.NotNull(j["initialPose"]);Assert.Throws<ArgumentException>(()=>new GenerationRequest{Steps=0}.ToJson(false));}
        [Test] public void EngineRequestFields(){var j=new GenerationRequest{Input="右手を振る",Language="auto",OutputLanguage="ja",SessionId="0123456789abcdef0123456789abcdef"}.ToJson(false);Assert.AreEqual("0123456789abcdef0123456789abcdef",j.Value<string>("session_id"));Assert.AreEqual("auto",j.Value<string>("language"));Assert.AreEqual("ja",j.Value<string>("output_language"));Assert.IsNull(j["initialPose"]);}
        [Test] public void InvalidEngineSessionId(){Assert.Throws<ArgumentException>(()=>new GenerationRequest{SessionId="invalid"}.ToJson(false));}
        [Test] public void EngineSocketUri(){var c=new MotionApiClient("https://example.org/motion/v1","key");Assert.AreEqual("wss://example.org/motion/v1/motions/poses/realtime",c.PoseSocketUri().AbsoluteUri);Assert.Throws<InvalidOperationException>(()=>new MotionApiClient("http://example.org","key").PoseSocketUri());}
        [TestCase("https://example.org:38003/v1/motions/generations", "https://example.org:38003")]
        [TestCase(" https://example.org/proxy/v1/ ", "https://example.org/proxy")]
        [TestCase("http://127.0.0.1:28003/health", "http://127.0.0.1:28003")]
        [TestCase("https://example.org/engine/v1/motions/poses/realtime", "https://example.org/engine")]
        [TestCase("https://example.org:38003", "https://example.org:38003")]
        public void BaseUrlNormalization(string input,string expected){Assert.AreEqual(expected,MotionApiClient.NormalizeBaseUrl(input));Assert.AreEqual(expected,MotionApiClient.NormalizeBaseUrl(expected));}
        [TestCase("https://user:password@example.org")][TestCase("https://example.org?token=x")][TestCase("https://example.org/#fragment")][TestCase("ftp://example.org")][TestCase("")]
        public void InvalidBaseUrlRejected(string input){Assert.Throws<ArgumentException>(()=>MotionApiClient.NormalizeBaseUrl(input));}
        [Test] public void ExplicitPortSocket(){Assert.AreEqual("wss://example.org:38003/v1/motions/poses/realtime",new MotionApiClient("https://example.org:38003/v1/motions/generations","").PoseSocketUri().AbsoluteUri);}
        [Test] public void TlsVerificationIsDefaultAndPerClient(){var a=new MotionApiClient("https://example.org","");var b=new MotionApiClient("https://example.org",""){VerifyTlsCertificate=false};Assert.IsTrue(a.VerifyTlsCertificate);Assert.IsFalse(b.VerifyTlsCertificate);Assert.IsTrue(new MotionApiClient("https://example.org","").VerifyTlsCertificate);}
        [Test] public void HttpsCertificateHandlerIsRequestLocal(){var configure=typeof(MotionApiClient).GetMethod("Configure",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);var secure=new MotionApiClient("https://example.org","");var insecure=new MotionApiClient("https://example.org",""){VerifyTlsCertificate=false};using(var a=UnityEngine.Networking.UnityWebRequest.Get("https://example.org/health"))using(var b=UnityEngine.Networking.UnityWebRequest.Get("https://example.org/health")){configure.Invoke(secure,new object[]{a});configure.Invoke(insecure,new object[]{b});Assert.IsNull(a.certificateHandler);Assert.IsNotNull(b.certificateHandler);Assert.IsTrue(b.disposeCertificateHandlerOnDispose);Assert.AreEqual(0,b.redirectLimit);}}
        [Test] public void TlsOptOutDoesNotEnableRemoteHttp(){var a=new MotionApiClient("http://example.org",""){VerifyTlsCertificate=false};Assert.Throws<InvalidOperationException>(()=>a.PoseSocketUri());}
        [Test] public void TransportErrorHasNoHttpStatus(){var e=new MotionHttpException(0,"SSL error","GET https://example.org/health");StringAssert.Contains("Transport error",e.Message);StringAssert.Contains("SSL error",e.Message);StringAssert.Contains("GET https://example.org/health",e.Message);}
        [Test] public void HttpErrorIncludesRequest(){var e=new MotionHttpException(404,"Not Found","GET https://example.org/health");Assert.AreEqual(404,e.StatusCode);StringAssert.Contains("GET https://example.org/health",e.Message);}
        [Test] public void SharedBodyBoneContract(){Assert.AreEqual(22,HumanBones.SharedPoseBones.Length);CollectionAssert.Contains(HumanBones.SharedPoseBones,"leftToes");CollectionAssert.Contains(HumanBones.SharedPoseBones,"upperChest");Assert.AreEqual(20,HumanBones.PoseBones.Length);}
        [Test] public void LiveSessionCannotUseCache(){Assert.Throws<ArgumentException>(()=>MotionCache.Key("http://localhost",new GenerationRequest{SessionId="s"}));}
        [Test] public void Masks(){Assert.IsFalse(HumanoidRig.Includes("leftFoot",BodyRegion.UpperBody));Assert.IsTrue(HumanoidRig.Includes("rightHand",BodyRegion.UpperBody));Assert.IsFalse(HumanoidRig.Includes("hips",BodyRegion.UpperBody));}
        static JObject Chunk(int index,int start,float a,float b){return new JObject{["index"]=index,["startFrame"]=start,["hips"]=new JArray(new JObject{["t"]=a,["p"]=new JArray(start,0,0)},new JObject{["t"]=b,["p"]=new JArray(start+1,0,0)}),["tracks"]=new JObject{["hips"]=new JArray(new JObject{["r"]=new JArray(0,start*30,0)},new JObject{["r"]=new JArray(0,(start+1)*30,0)})}};}
        static MotionData Stream(){var m=new MotionData();m.BeginStream(new JObject{["fps"]=20,["numFrames"]=4});return m;}
        [Test] public void StreamChunksAppend(){var m=Stream();m.AppendChunk(Chunk(0,0,0,.05f));m.AppendChunk(Chunk(1,2,.1f,.15f));m.CompleteStream();Assert.AreEqual(4,m.StreamFrames);Assert.AreEqual(.15f,m.Duration,1e-6f);Assert.AreEqual(-1.5f,m.Sample(.075f).HipsOffset.x,1e-5f);Assert.AreEqual(45,Quaternion.Angle(Quaternion.identity,m.Sample(.075f).Rotation("hips")),.01f);}
        [Test] public void StreamRejectsDuplicateGapAndInvalidWithoutMutation(){var m=Stream();m.AppendChunk(Chunk(0,0,0,.05f));Assert.Throws<FormatException>(()=>m.AppendChunk(Chunk(0,0,0,.05f)));Assert.Throws<FormatException>(()=>m.AppendChunk(Chunk(2,4,.1f,.15f)));var bad=Chunk(1,2,.1f,.15f);bad["tracks"]["hips"][1]["r"][0]=float.NaN;Assert.Throws<FormatException>(()=>m.AppendChunk(bad));Assert.AreEqual(2,m.StreamFrames);Assert.AreEqual(2,m.Hips.Times.Count);Assert.Throws<FormatException>(()=>m.CompleteStream());m.AppendChunk(Chunk(1,2,.1f,.15f));m.CompleteStream();}
        [Test] public void StreamRejectsChangedSkeleton(){var m=Stream();m.AppendChunk(Chunk(0,0,0,.05f));var bad=Chunk(1,2,.1f,.15f);((JObject)bad["tracks"])["head"]=bad["tracks"]["hips"].DeepClone();Assert.Throws<FormatException>(()=>m.AppendChunk(bad));Assert.AreEqual(2,m.StreamFrames);}
        [Test] public void KeyTimesStrict(){var t=new Track<Vector3>();t.Add(1,Vector3.zero);Assert.Throws<FormatException>(()=>t.Add(1,Vector3.zero));}
    }
}
