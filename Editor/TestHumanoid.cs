using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MotionAI.Editor
{
    public static class TestHumanoid
    {
        [MenuItem("GameObject/MotionAI/Create test humanoid",false,10)]
        static void Create(){try{CreateForStudio();}catch(Exception e){Debug.LogException(e);}}
        internal static MotionPlayer CreateForStudio()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Create the test humanoid in Edit Mode");
            var root=new GameObject("MotionAI Test Humanoid");var bones=new Dictionary<string,Transform>();
            Transform Bone(string name,Transform parent,Vector3 pos){var g=new GameObject(name);g.transform.SetParent(parent,false);g.transform.localPosition=pos;bones[name]=g.transform;return g.transform;}
            void Visual(Transform b,Vector3 center,Vector3 size){var g=GameObject.CreatePrimitive(PrimitiveType.Cube);g.name="Visual";g.transform.SetParent(b,false);g.transform.localPosition=center;g.transform.localScale=size;UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());}
            try{var hips=Bone("hips",root.transform,new Vector3(0,.9f,0));var spine=Bone("spine",hips,new Vector3(0,.12f,0));var chest=Bone("chest",spine,new Vector3(0,.15f,0));var neck=Bone("neck",chest,new Vector3(0,.18f,0));var head=Bone("head",neck,new Vector3(0,.1f,0));Visual(hips,Vector3.zero,new Vector3(.28f,.13f,.16f));Visual(spine,new Vector3(0,.07f,0),new Vector3(.25f,.17f,.14f));Visual(chest,new Vector3(0,.05f,0),new Vector3(.34f,.19f,.17f));Visual(head,new Vector3(0,.09f,0),new Vector3(.17f,.21f,.17f));
                foreach(var side in new[]{"left","right"}){float x=side=="left"?-1:1;var shoulder=Bone(side+"Shoulder",chest,new Vector3(x*.15f,.11f,0));var upper=Bone(side+"UpperArm",shoulder,new Vector3(x*.07f,0,0));var lower=Bone(side+"LowerArm",upper,new Vector3(x*.26f,0,0));var hand=Bone(side+"Hand",lower,new Vector3(x*.24f,0,0));Visual(upper,new Vector3(x*.13f,0,0),new Vector3(.26f,.075f,.075f));Visual(lower,new Vector3(x*.12f,0,0),new Vector3(.24f,.065f,.065f));Visual(hand,new Vector3(x*.055f,0,0),new Vector3(.11f,.07f,.075f));var thigh=Bone(side+"UpperLeg",hips,new Vector3(x*.09f,-.05f,0));var shin=Bone(side+"LowerLeg",thigh,new Vector3(0,-.4f,0));var foot=Bone(side+"Foot",shin,new Vector3(0,-.4f,0));Visual(thigh,new Vector3(0,-.2f,0),new Vector3(.105f,.4f,.105f));Visual(shin,new Vector3(0,-.2f,0),new Vector3(.085f,.4f,.085f));Visual(foot,new Vector3(0,-.015f,.06f),new Vector3(.1f,.07f,.22f));}
                var human=new List<HumanBone>();var skeleton=new List<SkeletonBone>{new SkeletonBone{name=root.name,position=Vector3.zero,rotation=Quaternion.identity,scale=Vector3.one}};foreach(var b in bones){var enumBone=HumanBones.Map[b.Key];human.Add(new HumanBone{boneName=b.Value.name,humanName=HumanTrait.BoneName[(int)enumBone],limit=new HumanLimit{useDefaultValues=true}});skeleton.Add(new SkeletonBone{name=b.Value.name,position=b.Value.localPosition,rotation=b.Value.localRotation,scale=Vector3.one});}
                var desc=new HumanDescription{human=human.ToArray(),skeleton=skeleton.ToArray(),upperArmTwist=.5f,lowerArmTwist=.5f,upperLegTwist=.5f,lowerLegTwist=.5f,armStretch=.05f,legStretch=.05f,feetSpacing=0,hasTranslationDoF=false};var avatar=AvatarBuilder.BuildHumanAvatar(root,desc);if(avatar==null||!avatar.isValid||!avatar.isHuman){if(avatar!=null)UnityEngine.Object.DestroyImmediate(avatar);throw new InvalidOperationException("Unity rejected the synthetic avatar; use an imported Humanoid instead");}avatar.name="MotionAI Test Avatar";if(!AssetDatabase.IsValidFolder("Assets/MotionAI-Test"))AssetDatabase.CreateFolder("Assets","MotionAI-Test");AssetDatabase.CreateAsset(avatar,AssetDatabase.GenerateUniqueAssetPath("Assets/MotionAI-Test/TestAvatar.asset"));var anim=root.AddComponent<Animator>();anim.avatar=avatar;anim.cullingMode=AnimatorCullingMode.AlwaysAnimate;var rig=root.AddComponent<HumanoidRig>();rig.animator=anim;rig.CaptureTPose();var player=root.AddComponent<MotionPlayer>();Undo.RegisterCreatedObjectUndo(root,"Create MotionAI test humanoid");Selection.activeGameObject=root;EditorSceneManager.MarkSceneDirty(root.scene);AssetDatabase.SaveAssets();return player;
            }catch{UnityEngine.Object.DestroyImmediate(root);throw;}
        }
    }
}
