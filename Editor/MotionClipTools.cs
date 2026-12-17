using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace MotionAI.Editor
{
    public static class MotionClipTools
    {
        // Transform-curve clip for the calibrated target, NOT a portable Humanoid muscle clip.
        public static AnimationClip ToTransformClip(MotionData motion,HumanoidRig rig,int fps=30)
        {
            if(!rig.Calibrated)throw new InvalidOperationException("Capture a T-pose first");fps=Mathf.Clamp(fps,1,120);var clip=new AnimationClip{frameRate=fps,name="MotionAI"};int frames=Mathf.Max(1,Mathf.CeilToInt(motion.Duration*fps));if(frames>36000)throw new InvalidOperationException("Clip too long");
            foreach(var b in rig.Bindings){if(b.bone==null)continue;string path=AnimationUtility.CalculateTransformPath(b.bone,rig.animator.transform);var curves=new[]{new AnimationCurve(),new AnimationCurve(),new AnimationCurve(),new AnimationCurve()};var pos=new[]{new AnimationCurve(),new AnimationCurve(),new AnimationCurve()};Quaternion prev=Quaternion.identity;
                for(int i=0;i<=frames;i++){float t=motion.Duration*i/frames;var p=motion.Sample(t);var q=rig.LocalRotation(b,p);if(i>0&&Quaternion.Dot(prev,q)<0)q=new Quaternion(-q.x,-q.y,-q.z,-q.w);prev=q;curves[0].AddKey(t,q.x);curves[1].AddKey(t,q.y);curves[2].AddKey(t,q.z);curves[3].AddKey(t,q.w);if(b.name=="hips"&&p.HasHips){var v=rig.LocalHip(p);pos[0].AddKey(t,v.x);pos[1].AddKey(t,v.y);pos[2].AddKey(t,v.z);}}
                string[] axis={"x","y","z","w"};for(int k=0;k<4;k++)SetCurve(clip,path,"localRotation."+axis[k],curves[k]);if(pos[0].length>0)for(int k=0;k<3;k++)SetCurve(clip,path,"localPosition."+axis[k],pos[k]);
            }clip.EnsureQuaternionContinuity();return clip;
        }
        static void SetCurve(AnimationClip c,string path,string name,AnimationCurve curve){for(int i=0;i<curve.length;i++){AnimationUtility.SetKeyLeftTangentMode(curve,i,AnimationUtility.TangentMode.Linear);AnimationUtility.SetKeyRightTangentMode(curve,i,AnimationUtility.TangentMode.Linear);}AnimationUtility.SetEditorCurve(c,EditorCurveBinding.FloatCurve(path,typeof(Transform),name),curve);}
        // Sample an existing clip on an isolated copy of the calibrated avatar via Playables.
        public static byte[] ToVrma(AnimationClip clip,HumanoidRig original,int fps=30)
        {
            if(clip==null||!original.Calibrated)throw new InvalidOperationException("Select a clip and calibrated rig");fps=Mathf.Clamp(fps,1,120);int frames=Mathf.Max(1,Mathf.CeilToInt(clip.length*fps));if(frames>36000)throw new InvalidOperationException("Clip too long");
            if(original.gameObject!=original.animator.gameObject)throw new InvalidOperationException("Rig must be on Animator GameObject for conversion");
            var holder=new GameObject("MotionAI temporary sample"){hideFlags=HideFlags.HideAndDontSave};holder.SetActive(false);PlayableGraph graph=default;
            try{var copy=UnityEngine.Object.Instantiate(original.gameObject,holder.transform,false);copy.hideFlags=HideFlags.HideAndDontSave;var rig=copy.GetComponent<HumanoidRig>();var anim=rig.animator;foreach(var script in copy.GetComponentsInChildren<MonoBehaviour>(true))script.enabled=false;anim.runtimeAnimatorController=null;anim.applyRootMotion=false;anim.cullingMode=AnimatorCullingMode.AlwaysAnimate;anim.enabled=true;copy.SetActive(true);holder.SetActive(true);graph=PlayableGraph.Create("MotionAI clip sampling");graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);var playable=AnimationClipPlayable.Create(graph,clip);playable.SetApplyFootIK(false);playable.SetSpeed(0);var output=AnimationPlayableOutput.Create(graph,"Animation",anim);output.SetSourcePlayable(playable);graph.Play();
                var m=new MotionData{Duration=clip.length};foreach(var n in HumanBones.PoseBones)m.Rotations[n]=new Track<Quaternion>();for(int i=0;i<=frames;i++){float t=clip.length*i/frames;if(i>0&&t<=0)break;playable.SetTime(t);graph.Evaluate(0);var p=rig.CapturePose();foreach(var n in HumanBones.PoseBones)m.Rotations[n].Add(t,p.Rotation(n));m.Hips.Add(t,p.HipsOffset);}return VrmaCodec.Write(m);
            }finally{if(graph.IsValid())graph.Destroy();UnityEngine.Object.DestroyImmediate(holder);}
        }
    }
}
