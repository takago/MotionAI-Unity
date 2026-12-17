using UnityEngine;

namespace MotionAI
{
    // Optional shared settings for a built player. Tokens are deliberately not serialized.
    [CreateAssetMenu(menuName="MotionAI/Connection Settings",fileName="Connection")]
    public sealed class MotionConnectionSettings:ScriptableObject
    {
        public const string ResourcePath="MotionAI/Connection";
        public string baseUrl="http://127.0.0.1:28003";
        public bool verifyTlsCertificate=true;
        public bool allowTrustedLanHttp;
        public static MotionConnectionSettings Load()=>Resources.Load<MotionConnectionSettings>(ResourcePath);
    }
}
