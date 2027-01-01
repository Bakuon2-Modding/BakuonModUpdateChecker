using BepInEx;

namespace UpdateTestMod
{
    /// <summary>更新の試験に使うだけの MOD。-p:TestV2=true でビルドすると新しい版になる。</summary>
    [BepInPlugin("com.bakuon.updatetest", "更新テスト用MOD", VERSION)]
    public class TestPlugin : BaseUnityPlugin
    {
#if V2
        public const string VERSION = "2.0.0";
#else
        public const string VERSION = "1.0.0";
#endif
        private void Awake()
        {
#if BROKEN
            UnityEngine.Application.Quit(); // 試験用: タイトルまで進めない壊れた版
#endif
            Logger.LogInfo("版 " + VERSION + " で動いています"); }
    }
}
