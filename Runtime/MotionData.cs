using System;
using System.Collections.Generic;
using UnityEngine;
using Newtonsoft.Json.Linq;

namespace MotionAI
{
    public static class HumanBones
    {
        public static readonly string[] PoseBones = ("hips spine chest upperChest neck head leftShoulder leftUpperArm leftLowerArm leftHand rightShoulder rightUpperArm rightLowerArm rightHand leftUpperLeg leftLowerLeg leftFoot rightUpperLeg rightLowerLeg rightFoot").Split(' ');
        public static readonly string[] SharedPoseBones = ("hips leftUpperLeg rightUpperLeg spine leftLowerLeg rightLowerLeg chest leftFoot rightFoot upperChest leftToes rightToes neck leftShoulder rightShoulder head leftUpperArm rightUpperArm leftLowerArm rightLowerArm leftHand rightHand").Split(' ');
        public static readonly Dictionary<string, HumanBodyBones> Map = Build();
        public static readonly Dictionary<string,string> Parent = BuildParents();
        static Dictionary<string, HumanBodyBones> Build()
        {
            var d = new Dictionary<string, HumanBodyBones>(StringComparer.Ordinal);
            foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones))) {
                if(b == HumanBodyBones.LastBone) continue;
                string n=b.ToString();
                if(n.EndsWith("ThumbProximal")) n=n.Replace("ThumbProximal","ThumbMetacarpal");
                else if(n.EndsWith("ThumbIntermediate")) n=n.Replace("ThumbIntermediate","ThumbProximal");
                d[char.ToLowerInvariant(n[0])+n.Substring(1)]=b;
            }
            return d;
        }
        static Dictionary<string,string> BuildParents()
        {
            var d=new Dictionary<string,string>();
            void Chain(params string[] s){for(int i=1;i<s.Length;i++)d[s[i]]=s[i-1];}
            Chain("hips","spine","chest","upperChest","neck","head","jaw");
            foreach(var side in new[]{"left","right"}){
                Chain("upperChest",side+"Shoulder",side+"UpperArm",side+"LowerArm",side+"Hand");
                Chain("hips",side+"UpperLeg",side+"LowerLeg",side+"Foot",side+"Toes");
                Chain("head",side+"Eye");
                Chain(side+"Hand",side+"ThumbMetacarpal",side+"ThumbProximal",side+"ThumbDistal");
                foreach(var finger in new[]{"Index","Middle","Ring","Little"})
                    Chain(side+"Hand",side+finger+"Proximal",side+finger+"Intermediate",side+finger+"Distal");
            }
            return d;
        }
        public static bool IsOptionalWireBone(string n){if(n=="leftEye"||n=="rightEye"||n=="jaw")return true;foreach(var side in new[]{"left","right"})foreach(var finger in new[]{"Thumb","Index","Middle","Ring","Little"})foreach(var segment in finger=="Thumb"?new[]{"Metacarpal","Proximal","Distal"}:new[]{"Proximal","Intermediate","Distal"})if(n==side+finger+segment)return true;return false;}
        public static Quaternion Mirror(Quaternion q) => new Quaternion(q.x,-q.y,-q.z,q.w);
        public static Vector3 Mirror(Vector3 p) => new Vector3(-p.x,p.y,p.z);
        public static Quaternion Unit(Quaternion q){float n=Mathf.Sqrt(Quaternion.Dot(q,q));if(!(n>1e-8f)||float.IsInfinity(n))throw new FormatException("Invalid quaternion");return new Quaternion(q.x/n,q.y/n,q.z/n,q.w/n);}
        public static Quaternion EulerXYZ(Vector3 e) => Quaternion.AngleAxis(e.x,Vector3.right)*Quaternion.AngleAxis(e.y,Vector3.up)*Quaternion.AngleAxis(e.z,Vector3.forward);
        public static bool IsLeg(string n)=>n.Contains("Leg")||n.EndsWith("Foot")||n.EndsWith("Toes");
    }
    public sealed class Pose
    {
        public readonly Dictionary<string,Quaternion> Rotations = new Dictionary<string,Quaternion>();
        // Unity coordinates; meters relative to source T-pose hips, normalized to 0.9 m hip height.
        public Vector3 HipsOffset;
        public bool HasHips;
        public Quaternion Rotation(string n)=>Rotations.TryGetValue(n,out var q)?q:Quaternion.identity;
        public JObject ToCondition(bool includeHorizontal=false)
        {
            var r=new JObject();foreach(var n in HumanBones.SharedPoseBones){var q=HumanBones.Mirror(HumanBones.Unit(Rotation(n)));r[n]=new JArray(q.x,q.y,q.z,q.w);}
            var p=HumanBones.Mirror(HipsOffset);if(!includeHorizontal){p.x=0;p.z=0;}return new JObject{["rotations"]=r,["hipsOffset"]=new JArray(p.x,p.y,p.z)};
        }
    }
    public sealed class Track<T>
    {
        public readonly List<float> Times=new List<float>();
        public readonly List<T> Values=new List<T>();
        public bool Step;
        public void Add(float t,T v){if(float.IsNaN(t)||float.IsInfinity(t)||t<0)throw new FormatException("Invalid key time");if(Times.Count>0&&t<=Times[Times.Count-1])throw new FormatException("Non-increasing key times");Times.Add(t);Values.Add(v);}
        public T Sample(float t,Func<T,T,float,T> lerp)
        {
            if(Times.Count==0)throw new InvalidOperationException("Empty track");
            if(t<=Times[0])return Values[0];int last=Times.Count-1;if(t>=Times[last])return Values[last];
            int i=Times.BinarySearch(t);if(i>=0)return Values[i];i=~i;return Step?Values[i-1]:lerp(Values[i-1],Values[i],(t-Times[i-1])/(Times[i]-Times[i-1]));
        }
    }
    public sealed class MotionData
    {
        public readonly Dictionary<string,Track<Quaternion>> Rotations=new Dictionary<string,Track<Quaternion>>();
        public readonly Track<Vector3> Hips=new Track<Vector3>();
        public float Duration {get;set;}
        public Pose Sample(float t)
        {
            var p=new Pose();foreach(var kv in Rotations)if(kv.Value.Times.Count>0)p.Rotations[kv.Key]=kv.Value.Sample(t,Quaternion.Slerp);
            if(Hips.Times.Count>0){p.HasHips=true;p.HipsOffset=Hips.Sample(t,Vector3.Lerp);}return p;
        }
        int streamTotal, streamFrames, streamIndex;
        HashSet<string> streamBones;
        public int StreamFrames=>streamFrames;
        public void BeginStream(JObject meta)
        {
            if(streamTotal!=0||Hips.Times.Count!=0||Rotations.Count!=0)throw new FormatException("Duplicate stream metadata");
            if(meta["numFrames"]?.Type!=JTokenType.Integer)throw new FormatException("Invalid frame count");
            int total=meta.Value<int>("numFrames");float fps=meta.Value<float>("fps");
            if(total<1||total>7200||!(fps>=1&&fps<=120))throw new FormatException("Invalid stream metadata");
            streamTotal=total;
        }
        static Vector3 StreamVector(JToken token)
        {
            if(!(token is JArray a)||a.Count!=3)throw new FormatException("Invalid motion vector");
            foreach(var v in a)if(v.Type!=JTokenType.Float&&v.Type!=JTokenType.Integer)throw new FormatException("Invalid motion vector");
            var p=VrmaCodec.Vec(a);if(!(Mathf.Abs(p.x)<1e5f&&Mathf.Abs(p.y)<1e5f&&Mathf.Abs(p.z)<1e5f))throw new FormatException("Invalid motion vector");return p;
        }
        // ARDY/FusionVRM contract: hips carry absolute timestamps and translation;
        // each bone track carries local XYZ Euler degrees, indexed by the same frames.
        public void AppendChunk(JObject chunk)
        {
            if(streamTotal==0||chunk["index"]?.Type!=JTokenType.Integer||chunk["startFrame"]?.Type!=JTokenType.Integer||chunk.Value<int>("index")!=streamIndex||chunk.Value<int>("startFrame")!=streamFrames)throw new FormatException("Unexpected chunk order");
            var hips=chunk["hips"] as JArray;var tracks=chunk["tracks"] as JObject;
            if(hips==null||hips.Count<1||hips.Count>240||streamFrames+hips.Count>streamTotal||tracks==null||tracks.Count<1||tracks.Count>80)throw new FormatException("Invalid stream chunk size");
            var names=new HashSet<string>();foreach(var kv in tracks)names.Add(kv.Key);
            if(streamBones!=null&&!streamBones.SetEquals(names))throw new FormatException("Inconsistent motion skeleton");
            // Validate all fields before mutating the playable buffer.
            var ts=new float[hips.Count];var ps=new Vector3[hips.Count];float prev=Hips.Times.Count==0?-1:Hips.Times[Hips.Times.Count-1];
            for(int i=0;i<hips.Count;i++){var h=hips[i];var t=h["t"];if(t==null||(t.Type!=JTokenType.Float&&t.Type!=JTokenType.Integer))throw new FormatException("Invalid stream time");ts[i]=t.Value<float>();if(!(ts[i]>=0&&ts[i]<=3600&&ts[i]>prev))throw new FormatException("Non-increasing stream time");prev=ts[i];ps[i]=HumanBones.Mirror(StreamVector(h["p"]));}
            var qs=new Dictionary<string,Quaternion[]>();
            foreach(var kv in tracks){if(!(kv.Value is JArray keys)||keys.Count!=hips.Count)throw new FormatException("Inconsistent motion tracks");var q=new Quaternion[hips.Count];for(int i=0;i<keys.Count;i++){q[i]=HumanBones.Unit(HumanBones.Mirror(HumanBones.EulerXYZ(StreamVector(keys[i]["r"]))));}if(HumanBones.Map.ContainsKey(kv.Key))qs[kv.Key]=q;}
            if(qs.Count==0)throw new FormatException("No supported humanoid tracks");
            for(int i=0;i<ts.Length;i++)Hips.Add(ts[i],ps[i]);
            foreach(var kv in qs){if(!Rotations.TryGetValue(kv.Key,out var tr))Rotations[kv.Key]=tr=new Track<Quaternion>();for(int i=0;i<ts.Length;i++)tr.Add(ts[i],kv.Value[i]);}
            streamBones=names;streamFrames+=hips.Count;streamIndex++;Duration=ts[ts.Length-1];
        }
        public void CompleteStream(){if(streamTotal==0||streamFrames!=streamTotal)throw new FormatException("Incomplete motion stream");}
    }
}
