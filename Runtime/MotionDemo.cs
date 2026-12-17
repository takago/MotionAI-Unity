using System;
using System.Threading.Tasks;
using UnityEngine;

namespace MotionAI
{
    // Optional tiny OnGUI demo, no Canvas or Input System dependency.
    [RequireComponent(typeof(MotionPlayer))]
    public sealed class MotionDemo:MonoBehaviour
    {
        public string prompt="Wave your right hand and lower it";
        public float duration=4;
        string key="",status="Ready";MotionPlayer player;
        void Awake(){player=GetComponent<MotionPlayer>();}
        async void Run(Func<Task> action){try{status="Working";await action();status="Ready";}catch(OperationCanceledException){status="Stopped";}catch(Exception e){status=e.Message;}}
        void OnGUI(){GUILayout.BeginArea(new Rect(12,12,Mathf.Min(480,Screen.width-24),310),GUI.skin.box);GUILayout.Label("MotionAI for Unity");var shared=MotionConnectionSettings.Load();if(shared!=null&&!player.useStandaloneConnectionOverride)GUILayout.Label("Shared runtime URL: "+shared.baseUrl);else player.baseUrl=GUILayout.TextField(player.baseUrl);key=GUILayout.PasswordField(key,'*');player.SetApiKey(string.IsNullOrEmpty(key)?null:key);prompt=GUILayout.TextField(prompt);GUILayout.Label("Duration: "+duration.ToString("F1")+" s");duration=GUILayout.HorizontalSlider(duration,1,12);GUILayout.BeginHorizontal();if(GUILayout.Button("Generate"))Run(()=>player.GenerateAndPlayAsync(prompt,duration));if(GUILayout.Button("Loop"))Run(()=>player.GenerateAndPlayAsync(prompt,duration,repeat:true));if(GUILayout.Button("Continuous"))Run(()=>player.StartContinuousAsync(prompt,duration));if(GUILayout.Button("Stop"))player.Stop();GUILayout.EndHorizontal();if(GUILayout.Button("Describe last"))Run(async()=>{var j=await player.DescribeLastAsync();Debug.Log(j.ToString());});GUILayout.Label(status+" | "+player.CurrentPrompt);GUILayout.Label($"Generating: {player.IsGenerating}, Playing: {player.IsPlaying}, Buffering: {player.IsBuffering}");GUILayout.EndArea();}
    }
}
