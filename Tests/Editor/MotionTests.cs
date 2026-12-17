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
