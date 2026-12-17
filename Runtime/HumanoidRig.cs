using System;
using System.Collections.Generic;
using UnityEngine;

namespace MotionAI
{
    public enum BodyRegion { FullBody, UpperBody, LowerBody, LeftArm, RightArm, Head }
    public enum MotionBlend { Override, Additive }
    public enum MovementMode { InPlace, RootMotion, ExternalControl }
    [Serializable] public sealed class BoneBinding
    {public string name;public Transform bone;public Quaternion restLocal,restGlobal;public Vector3 restPosition;}
    [DisallowMultipleComponent]
    public sealed class HumanoidRig:MonoBehaviour
    {
        public Animator animator;
        [SerializeField] List<BoneBinding> bindings=new List<BoneBinding>();
        [SerializeField] float hipsHeight;
        Dictionary<string,BoneBinding> map;
        Dictionary<string,Quaternion> baseline=new Dictionary<string,Quaternion>();Vector3 baseHip;bool hasBaseline;
        public bool Calibrated=>bindings.Count>0&&hipsHeight>0.001f;
        public IReadOnlyList<BoneBinding> Bindings=>bindings;
        public float HipsHeight=>hipsHeight;
        public int CalibrationRevision {get;private set;}
        public Transform Root=>animator!=null?animator.transform:transform;
        void Ensure(){if(!Calibrated)throw new InvalidOperationException("Calibrate in a T-pose first");if(map==null){map=new Dictionary<string,BoneBinding>();foreach(var b in bindings)if(b.bone!=null)map[b.name]=b;}}
        [ContextMenu("Capture current T-pose")]
        public void CaptureTPose(){if(animator==null)animator=GetComponent<Animator>();if(animator==null||animator.avatar==null||!animator.avatar.isHuman||!animator.avatar.isValid)throw new InvalidOperationException("A valid Humanoid Animator is required");bindings.Clear();foreach(var kv in HumanBones.Map){var t=animator.GetBoneTransform(kv.Value);if(t!=null)bindings.Add(new BoneBinding{name=kv.Key,bone=t,restLocal=t.localRotation,restGlobal=Quaternion.Inverse(Root.rotation)*t.rotation,restPosition=t.localPosition});}var hips=animator.GetBoneTransform(HumanBodyBones.Hips);hipsHeight=Root.InverseTransformPoint(hips.position).y;if(hipsHeight<=0.001f)throw new InvalidOperationException("Root must be at feet in T-pose");map=null;hasBaseline=false;CalibrationRevision++;}
        public static bool Includes(string n,BodyRegion region){switch(region){case BodyRegion.FullBody:return true;case BodyRegion.UpperBody:return n!="hips"&&!HumanBones.IsLeg(n);case BodyRegion.LowerBody:return n=="hips"||HumanBones.IsLeg(n);case BodyRegion.LeftArm:return n.StartsWith("left")&&!HumanBones.IsLeg(n)&&!n.EndsWith("Eye");case BodyRegion.RightArm:return n.StartsWith("right")&&!HumanBones.IsLeg(n)&&!n.EndsWith("Eye");case BodyRegion.Head:return n=="head"||n=="neck"||n=="jaw"||n.EndsWith("Eye");default:return false;}}
        public void CaptureBaseline(){Ensure();baseline.Clear();foreach(var b in map.Values)baseline[b.name]=b.bone.localRotation;if(map.TryGetValue("hips",out var hip))baseHip=hip.bone.localPosition;hasBaseline=true;}
        public void RestoreBaseline(){if(!hasBaseline||map==null)return;foreach(var b in map.Values)if(b.bone!=null&&baseline.TryGetValue(b.name,out var q))b.bone.localRotation=q;if(map.TryGetValue("hips",out var hip)&&hip.bone!=null)hip.bone.localPosition=baseHip;hasBaseline=false;}
        Quaternion Fold(Pose p,string name){Quaternion q=p.Rotation(name);string n=name;while(HumanBones.Parent.TryGetValue(n,out var parent)&&!map.ContainsKey(parent)){q=p.Rotation(parent)*q;n=parent;}return q;}
        public Quaternion LocalRotation(BoneBinding b,Pose p){Ensure();return b.restLocal*Quaternion.Inverse(b.restGlobal)*Fold(p,b.name)*b.restGlobal;}
        public Vector3 LocalHip(Pose p){Ensure();var b=map["hips"];var delta=p.HipsOffset*(hipsHeight/.9f);var world=Root.TransformVector(delta);return b.restPosition+(b.bone.parent!=null?b.bone.parent.InverseTransformVector(world):world);}
        public void Apply(Pose p,float weight,BodyRegion region,MotionBlend blend,MovementMode movement)
        {Ensure();weight=Mathf.Clamp01(weight);foreach(var b in map.Values){if(!Includes(b.name,region))continue;bool has=p.Rotations.ContainsKey(b.name);string n=b.name;while(HumanBones.Parent.TryGetValue(n,out var parent)&&!map.ContainsKey(parent)){has|=p.Rotations.ContainsKey(parent);n=parent;}if(!has)continue;var q=LocalRotation(b,p);var from=b.bone.localRotation;if(blend==MotionBlend.Additive)q=from*Quaternion.Inverse(b.restLocal)*q;b.bone.localRotation=Quaternion.Slerp(from,q,weight);}
            if(p.HasHips&&Includes("hips",region)&&map.TryGetValue("hips",out var hip)){var copy=new Pose{HipsOffset=new Vector3(0,p.HipsOffset.y,0),HasHips=true};var dest=LocalHip(copy);if(blend==MotionBlend.Additive)dest=hip.bone.localPosition+(dest-hip.restPosition);hip.bone.localPosition=Vector3.Lerp(hip.bone.localPosition,dest,weight);}}
        public void Move(Vector3 normalizedDelta){var delta=normalizedDelta*(hipsHeight/.9f);var world=Root.TransformVector(new Vector3(delta.x,0,delta.z));world.y=0;Root.position+=world;}
        // Positions in a fixed session scene basis, scaled using the captured rest hip height.
        public Newtonsoft.Json.Linq.JObject CaptureSharedFrame(long seq,double time,Vector3 origin,Quaternion basis)
        {
            Ensure();var pose=CapturePose();var rotations=new Newtonsoft.Json.Linq.JObject();var positions=new Newtonsoft.Json.Linq.JObject();
            var inv=Quaternion.Inverse(basis);float scale=Root.TransformVector(Vector3.up).magnitude*hipsHeight;
            if(scale<=.001f)throw new InvalidOperationException("Invalid world hip height");
            var worldPoints=new Dictionary<string,Vector3>();foreach(var b in map.Values)worldPoints[b.name]=b.bone.position;
            void Fill(string n,string a,string b,float t){if(!worldPoints.ContainsKey(n)&&worldPoints.TryGetValue(a,out var x)&&worldPoints.TryGetValue(b,out var y))worldPoints[n]=Vector3.Lerp(x,y,t);}
            Fill("chest","spine","head",.45f);Fill("neck","chest","head",.65f);
            for(int i=0;i<3;i++){Fill("upperChest","chest","neck",.5f);Fill("leftShoulder","upperChest","leftUpperArm",.5f);Fill("rightShoulder","upperChest","rightUpperArm",.5f);Fill("chest","spine","neck",.5f);Fill("neck","upperChest","head",.5f);}
            foreach(var side in new[]{"left","right"})if(!worldPoints.ContainsKey(side+"Toes")&&map.TryGetValue(side+"Foot",out var foot))worldPoints[side+"Toes"]=foot.bone.position+foot.bone.rotation*Quaternion.Inverse(foot.restGlobal)*new Vector3(0,-.055f,.12f)*(scale/.9f);
            void Add(string n){if(!worldPoints.TryGetValue(n,out var point))throw new InvalidOperationException("Missing required bone: "+n);var q=HumanBones.Mirror(HumanBones.Unit(pose.Rotation(n)));rotations[n]=new Newtonsoft.Json.Linq.JArray(q.x,q.y,q.z,q.w);var v=HumanBones.Mirror(inv*(point-origin)*(.9f/scale));positions[n]=new Newtonsoft.Json.Linq.JArray(v.x,v.y,v.z);}
            foreach(var n in HumanBones.SharedPoseBones)Add(n);
            foreach(var b in map.Values)if(rotations[b.name]==null&&HumanBones.IsOptionalWireBone(b.name))Add(b.name);
            var hip=HumanBones.Mirror(pose.HipsOffset);return new Newtonsoft.Json.Linq.JObject{["type"]="pose",["seq"]=seq,["time"]=time,["rotations"]=rotations,["positions"]=positions,["hipsOffset"]=new Newtonsoft.Json.Linq.JArray(0,hip.y,0)};
        }
        public Pose CapturePose(){Ensure();var p=new Pose();foreach(var b in map.Values)p.Rotations[b.name]=HumanBones.Unit(b.restGlobal*Quaternion.Inverse(b.restLocal)*b.bone.localRotation*Quaternion.Inverse(b.restGlobal));if(map.TryGetValue("hips",out var hip)){var delta=hip.bone.localPosition-hip.restPosition;var w=hip.bone.parent!=null?hip.bone.parent.TransformVector(delta):delta;p.HipsOffset=Root.InverseTransformVector(w)*(.9f/hipsHeight);p.HasHips=true;}return p;}
    }
    public static class PoseBlend
    {
        public static Pose Mix(Pose a,Pose b,float alpha){alpha=Mathf.Clamp01(alpha);var p=new Pose{HasHips=a.HasHips||b.HasHips,HipsOffset=Vector3.Lerp(a.HipsOffset,b.HipsOffset,alpha)};foreach(var n in a.Rotations.Keys)p.Rotations[n]=Quaternion.Slerp(a.Rotation(n),b.Rotation(n),alpha);foreach(var n in b.Rotations.Keys)p.Rotations[n]=Quaternion.Slerp(a.Rotation(n),b.Rotation(n),alpha);return p;}
    }
}
