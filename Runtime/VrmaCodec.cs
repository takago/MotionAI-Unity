using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace MotionAI
{
    // GLB 2.0, VRMC_vrm_animation 1.0, float accessors, LINEAR/STEP body tracks.
    public static class VrmaCodec
    {
        public const int MaxBytes=32*1024*1024;
        public static Vector3 Vec(JToken a)=>new Vector3(F(a[0]),F(a[1]),F(a[2]));
        static float F(JToken t){float v=t.Value<float>();if(float.IsNaN(v)||float.IsInfinity(v))throw new FormatException("Nonfinite number");return v;}
        static Quaternion Quat(JToken a)=>HumanBones.Unit(new Quaternion(F(a[0]),F(a[1]),F(a[2]),F(a[3])));
        static int I(JToken t,string k,int fallback=0)=>t[k]?.Value<int>()??fallback;
        public static MotionData Read(byte[] bytes)
        {
            if(bytes==null||bytes.Length<20||bytes.Length>MaxBytes)throw new FormatException("Invalid VRMA size");
            JObject g=null;byte[] bin=null;
            using(var br=new BinaryReader(new MemoryStream(bytes))){if(br.ReadUInt32()!=0x46546c67||br.ReadUInt32()!=2||br.ReadUInt32()!=bytes.Length)throw new FormatException("Invalid GLB header");
                while(br.BaseStream.Position<br.BaseStream.Length){if(br.BaseStream.Length-br.BaseStream.Position<8)throw new FormatException("Truncated chunk");uint len=br.ReadUInt32(),type=br.ReadUInt32();if(len%4!=0||len>br.BaseStream.Length-br.BaseStream.Position)throw new FormatException("Invalid chunk length");var b=br.ReadBytes((int)len);if(type==0x4e4f534a&&g==null)g=JObject.Parse(Encoding.UTF8.GetString(b).TrimEnd('\0',' '));else if(type==0x004e4942&&bin==null)bin=b;}
            }
            if(g==null||bin==null)throw new FormatException("Missing GLB JSON/BIN");
            var ext=g["extensions"]?["VRMC_vrm_animation"];if(ext==null||ext.Value<string>("specVersion")!="1.0")throw new FormatException("VRMC_vrm_animation 1.0 required");
            var bones=ext["humanoid"]?["humanBones"] as JObject??throw new FormatException("Missing humanoid map");
            var nodes=g["nodes"] as JArray??throw new FormatException("Missing nodes");if(nodes.Count>2048)throw new FormatException("Too many nodes");
            int n=nodes.Count;var local=new Quaternion[n];var world=new Quaternion[n];var pos=new Vector3[n];var wp=new Vector3[n];var parent=Enumerable.Repeat(-1,n).ToArray();var state=new int[n];
            for(int i=0;i<n;i++){var node=nodes[i];if(node["matrix"]!=null)throw new NotSupportedException("Matrix nodes are not supported");if(node["scale"]!=null&&(Vec(node["scale"])-Vector3.one).sqrMagnitude>1e-8f)throw new NotSupportedException("Scaled VRMA nodes are not supported");local[i]=node["rotation"]==null?Quaternion.identity:HumanBones.Mirror(Quat(node["rotation"]));pos[i]=node["translation"]==null?Vector3.zero:HumanBones.Mirror(Vec(node["translation"]));foreach(var ch in node["children"] as JArray??new JArray()){int c=ch.Value<int>();if(c<0||c>=n||parent[c]!=-1)throw new FormatException("Invalid hierarchy");parent[c]=i;}}
            void Resolve(int i){if(state[i]==2)return;if(state[i]==1)throw new FormatException("Node cycle");state[i]=1;int p=parent[i];if(p>=0){Resolve(p);world[i]=world[p]*local[i];wp[i]=wp[p]+world[p]*pos[i];}else{world[i]=local[i];wp[i]=pos[i];}state[i]=2;}
            for(int i=0;i<n;i++)Resolve(i);
            var map=new Dictionary<int,string>();foreach(var b in bones){if(!HumanBones.Map.ContainsKey(b.Key))continue;int idx=b.Value.Value<int>("node");if(idx<0||idx>=n||map.ContainsKey(idx))throw new FormatException("Invalid bone node");map[idx]=b.Key;}
            int hips=map.FirstOrDefault(k=>k.Value=="hips").Key;if(!map.TryGetValue(hips,out var hn)||hn!="hips")throw new FormatException("Missing hips");float height=wp[hips].y;if(height<=0.001f)throw new FormatException("Invalid T-pose hip height");
            float[] Access(int index,int width){var a=g["accessors"][index];if(a["sparse"]!=null||I(a,"componentType")!=5126||a.Value<string>("type")!=(width==1?"SCALAR":width==3?"VEC3":"VEC4"))throw new NotSupportedException("Only dense FLOAT animation accessors supported");var v=g["bufferViews"][I(a,"bufferView",-1)];if(I(v,"buffer")!=0)throw new NotSupportedException("External buffer");int count=I(a,"count"),stride=I(v,"byteStride",width*4),off=I(a,"byteOffset"),start=I(v,"byteOffset"),len=I(v,"byteLength");long end=(long)off+(long)(count-1)*stride+width*4;if(count<1||count>500000||stride<width*4||off<0||start<0||len<0||end>len||(long)start+len>bin.Length)throw new FormatException("Accessor out of bounds");var result=new float[count*width];for(int k=0;k<count;k++)for(int j=0;j<width;j++){float f=BitConverter.ToSingle(bin,start+off+k*stride+j*4);if(float.IsNaN(f)||float.IsInfinity(f))throw new FormatException("Nonfinite accessor");result[k*width+j]=f;}return result;}
            var anim=g["animations"]?[0]??throw new FormatException("Missing animation");var m=new MotionData();
            foreach(var c in anim["channels"]){int idx=c["target"].Value<int>("node");if(!map.TryGetValue(idx,out string name))continue;string path=c["target"].Value<string>("path");if(path!="rotation"&&(name!="hips"||path!="translation"))continue;var s=anim["samplers"][c.Value<int>("sampler")];string interp=s.Value<string>("interpolation")??"LINEAR";if(interp!="LINEAR"&&interp!="STEP")throw new NotSupportedException("Unsupported interpolation: "+interp);var t=Access(s.Value<int>("input"),1);var a=Access(s.Value<int>("output"),path=="rotation"?4:3);if(a.Length!=t.Length*(path=="rotation"?4:3))throw new FormatException("Accessor count mismatch");
                if(path=="rotation"){var tr=new Track<Quaternion>{Step=interp=="STEP"};if(m.Rotations.ContainsKey(name))throw new FormatException("Duplicate rotation track");m.Rotations[name]=tr;for(int k=0;k<t.Length;k++){var q=HumanBones.Mirror(HumanBones.Unit(new Quaternion(a[k*4],a[k*4+1],a[k*4+2],a[k*4+3])));tr.Add(t[k],HumanBones.Unit(world[idx]*Quaternion.Inverse(local[idx])*q*Quaternion.Inverse(world[idx])));}}
                else{if(m.Hips.Times.Count!=0)throw new FormatException("Duplicate hips translation");m.Hips.Step=interp=="STEP";var pr=parent[idx]>=0?world[parent[idx]]:Quaternion.identity;for(int k=0;k<t.Length;k++){var p=HumanBones.Mirror(new Vector3(a[k*3],a[k*3+1],a[k*3+2]));m.Hips.Add(t[k],pr*(p-pos[idx])*(0.9f/height));}}
                m.Duration=Mathf.Max(m.Duration,t[t.Length-1]);
            }
            if(m.Rotations.Count==0&&m.Hips.Times.Count==0)throw new FormatException("No supported motion channels");return m;
        }
        // Export a canonical T-pose skeleton, with identity rest rotations and normalized hip height.
        public static byte[] Write(MotionData motion)
        {
            var names=HumanBones.PoseBones;var nodes=new JArray();var map=new JObject();var indexes=new Dictionary<string,int>();
            Vector3 Offset(string s){switch(s){case "hips":return new Vector3(0,.9f,0);case "spine":case "chest":case "upperChest":return new Vector3(0,.1f,0);case "neck":return new Vector3(0,.14f,0);case "head":return new Vector3(0,.12f,0);}
                float x=s.StartsWith("left")?1:-1;if(s.EndsWith("Shoulder"))return new Vector3(.10f*x,.08f,0);if(s.EndsWith("UpperArm"))return new Vector3(.12f*x,0,0);if(s.EndsWith("LowerArm"))return new Vector3(.27f*x,0,0);if(s.EndsWith("Hand"))return new Vector3(.24f*x,0,0);if(s.EndsWith("UpperLeg"))return new Vector3(.09f*x,-.06f,0);if(s.EndsWith("LowerLeg"))return new Vector3(0,-.42f,0);return new Vector3(0,-.42f,0);}
            foreach(var name in names){int i=nodes.Count;indexes[name]=i;var p=Offset(name);nodes.Add(new JObject{["name"]=name,["translation"]=new JArray(p.x,p.y,p.z)});map[name]=new JObject{["node"]=i};}
            foreach(var name in names)if(HumanBones.Parent.TryGetValue(name,out var pn)&&indexes.TryGetValue(pn,out int pi)){var node=nodes[pi];if(node["children"]==null)node["children"]=new JArray();((JArray)node["children"]).Add(indexes[name]);}
            var views=new JArray();var access=new JArray();var samplers=new JArray();var channels=new JArray();using(var ms=new MemoryStream())using(var bw=new BinaryWriter(ms)){
                int Add(float[] values,int width){int off=(int)ms.Position;foreach(float v in values){if(float.IsNaN(v)||float.IsInfinity(v))throw new FormatException("Invalid value");bw.Write(v);}int vi=views.Count;views.Add(new JObject{["buffer"]=0,["byteOffset"]=off,["byteLength"]=values.Length*4});int ai=access.Count;var a=new JObject{["bufferView"]=vi,["componentType"]=5126,["count"]=values.Length/width,["type"]=width==1?"SCALAR":width==3?"VEC3":"VEC4"};if(width==1){a["min"]=new JArray(values.Min());a["max"]=new JArray(values.Max());}access.Add(a);return ai;}
                void Channel(string name,string path,float[] t,float[] v,int width,bool step){if(t.Length==0)return;int si=samplers.Count;samplers.Add(new JObject{["input"]=Add(t,1),["output"]=Add(v,width),["interpolation"]=step?"STEP":"LINEAR"});channels.Add(new JObject{["sampler"]=si,["target"]=new JObject{["node"]=indexes[name],["path"]=path}});}
                foreach(var kv in motion.Rotations){if(!indexes.ContainsKey(kv.Key))continue;Channel(kv.Key,"rotation",kv.Value.Times.ToArray(),kv.Value.Values.SelectMany(q=>{q=HumanBones.Mirror(HumanBones.Unit(q));return new[]{q.x,q.y,q.z,q.w};}).ToArray(),4,kv.Value.Step);}
                Channel("hips","translation",motion.Hips.Times.ToArray(),motion.Hips.Values.SelectMany(p=>{p=HumanBones.Mirror(p)+new Vector3(0,.9f,0);return new[]{p.x,p.y,p.z};}).ToArray(),3,motion.Hips.Step);
                if(channels.Count==0)throw new FormatException("Empty motion");
                var g=new JObject{["asset"]=new JObject{["version"]="2.0",["generator"]="MotionAI-Unity"},["extensionsUsed"]=new JArray("VRMC_vrm_animation"),["extensions"]=new JObject{["VRMC_vrm_animation"]=new JObject{["specVersion"]="1.0",["humanoid"]=new JObject{["humanBones"]=map}}},["scene"]=0,["scenes"]=new JArray(new JObject{["nodes"]=new JArray(0)}),["nodes"]=nodes,["buffers"]=new JArray(new JObject{["byteLength"]=(int)ms.Length}),["bufferViews"]=views,["accessors"]=access,["animations"]=new JArray(new JObject{["samplers"]=samplers,["channels"]=channels})};
                var json=Encoding.UTF8.GetBytes(g.ToString(Newtonsoft.Json.Formatting.None));int pad=(4-json.Length%4)%4;var binary=ms.ToArray();using(var outp=new MemoryStream())using(var w=new BinaryWriter(outp)){w.Write(0x46546c67u);w.Write(2u);w.Write((uint)(28+json.Length+pad+binary.Length));w.Write((uint)(json.Length+pad));w.Write(0x4e4f534au);w.Write(json);for(int i=0;i<pad;i++)w.Write((byte)32);w.Write((uint)binary.Length);w.Write(0x004e4942u);w.Write(binary);return outp.ToArray();}
            }
        }
    }
}
