using System;
using UnityEditor;
using UnityEngine;

namespace MotionAI.Editor
{
    [CustomEditor(typeof(MotionPlayer)),CanEditMultipleObjects]
    public sealed class MotionPlayerInspector:UnityEditor.Editor
    {
        bool standalone,advanced;
        bool Ja=>Application.systemLanguage==SystemLanguage.Japanese;
        string T(string en,string ja)=>Ja?ja:en;
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            using(new EditorGUI.DisabledScope(true))EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));
            EditorGUILayout.HelpBox(T("Using MotionAI Studio? Set the server only in Studio > Connection. No connection setup is needed here.","MotionAI Studioを使用する場合，接続先はStudioの「接続」タブだけで設定してください．ここでの設定は不要です．"),MessageType.Info);
            if(GUILayout.Button(T("Open MotionAI Studio","MotionAI Studioを開く")))MotionStudio.Open();
            if(targets.Length==1&&((MotionPlayer)target).HasStudioConnection)
            {
                try{EditorGUILayout.LabelField(T("Active Studio connection","現在のStudio接続先"),((MotionPlayer)target).CreateClient().BaseUrl,EditorStyles.wordWrappedLabel);}catch(ArgumentException){}
            }
            EditorGUILayout.Space();EditorGUILayout.LabelField(T("Playback","再生設定"),EditorStyles.boldLabel);
            Fields("speed","crossFadeSeconds","weight","bodyRegion","blend","movement","holdLastPose");
            advanced=EditorGUILayout.Foldout(advanced,T("Advanced generation / playback","生成・再生の詳細設定"),true);
            if(advanced)Fields("generationModel","recognitionModel","inputLanguage","outputLanguage","useSse","progressivePlayback","lowLatency","conditionNextPose","cacheSeeded","prebufferSeconds");
            standalone=EditorGUILayout.Foldout(standalone,T("Standalone / build connection (not Studio)","単独実行・ビルド用接続（Studioでは不要）"),true);
            if(standalone)
            {
                var shared=MotionConnectionSettings.Load();
                if(shared!=null){EditorGUILayout.LabelField(T("Shared runtime profile","ビルド用共通設定"),shared.baseUrl,EditorStyles.wordWrappedLabel);if(GUILayout.Button(T("Select shared profile","共通設定を選択")))Selection.activeObject=shared;}
                else EditorGUILayout.HelpBox(T("No shared runtime profile. Legacy local fields below are used for direct script calls. Create a shared profile from Studio > Connection.","共通設定がない場合，C#から直接操作するときは下の従来の個別設定を使用します．共通設定はStudioの接続タブから作成できます．"),MessageType.Info);
                Fields("useStandaloneConnectionOverride");
                var over=serializedObject.FindProperty("useStandaloneConnectionOverride");
                using(new EditorGUI.DisabledScope(shared!=null&&!over.boolValue&&!over.hasMultipleDifferentValues))Fields("baseUrl","verifyTlsCertificate","allowTrustedLanHttp");
                EditorGUILayout.HelpBox(T("Runtime token: SetApiKey() or MOTION_API_KEY. No token is stored in the scene or profile.","実行時のキーはSetApiKey()またはMOTION_API_KEYで指定します．シーンや共通設定にキーは保存されません．"),MessageType.None);
            }
            serializedObject.ApplyModifiedProperties();
        }
        void Fields(params string[] names){foreach(string name in names)EditorGUILayout.PropertyField(serializedObject.FindProperty(name));}
        internal static void SaveRuntimeProfile(string url)
        {
            var normalized=MotionApiClient.NormalizeBaseUrl(url);
            var asset=MotionConnectionSettings.Load();
            if(asset!=null&&!EditorUtility.DisplayDialog("MotionAI","Update the shared runtime profile URL and reset TLS verification to ON? No token is copied.","Update","Cancel"))return;
            if(asset==null){
                const string path="Assets/Resources/MotionAI/Connection.asset";
                if(!AssetDatabase.IsValidFolder("Assets/Resources"))AssetDatabase.CreateFolder("Assets","Resources");
                if(!AssetDatabase.IsValidFolder("Assets/Resources/MotionAI"))AssetDatabase.CreateFolder("Assets/Resources","MotionAI");
                if(AssetDatabase.LoadMainAssetAtPath(path)!=null)throw new InvalidOperationException("Runtime profile path already exists: "+path);
                asset=ScriptableObject.CreateInstance<MotionConnectionSettings>();asset.baseUrl=normalized;AssetDatabase.CreateAsset(asset,path);
            }
            Undo.RecordObject(asset,"MotionAI runtime connection");asset.baseUrl=normalized;asset.verifyTlsCertificate=true;asset.allowTrustedLanHttp=false;EditorUtility.SetDirty(asset);AssetDatabase.SaveAssets();Selection.activeObject=asset;
        }
    }
}
