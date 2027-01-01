using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using Mono.Cecil;

namespace BakuonModUpdateChecker
{
    /// <summary>
    /// 起動役。BepInEx/patchers に置く。MOD が読み込まれる前に、差し替え担当の本体 (BepInEx/BakuonModUpdateChecker/applier.bin) を
    /// メモリへ写してから動かす。ファイルを直接読み込まないので、本体はゲーム中でも入れ替えられる。
    /// このファイル自身は自動更新できないため、できるだけ変えない。
    /// </summary>
    public static class Loader
    {
        public static IEnumerable<string> TargetDLLs { get { return new string[0]; } }

        public static void Patch(AssemblyDefinition assembly) { }

        public static void Initialize()
        {
            ManualLogSource log = Logger.CreateLogSource("ModUpdateChecker");
            string dir = Path.Combine(Paths.BepInExRootPath, "BakuonModUpdateChecker");
            string current = Path.Combine(dir, "applier.bin");
            // 新しい本体が動かなければ、1つ前の本体で動かす
            if (TryRun(current, log)) return;
            TryRun(Path.Combine(dir, "applier.prev"), log);
        }

        private static bool TryRun(string path, ManualLogSource log)
        {
            if (!File.Exists(path)) return false;
            try
            {
                Assembly asm = Assembly.Load(File.ReadAllBytes(path));
                MethodInfo run = asm.GetType("BakuonModUpdateChecker.Applier", true).GetMethod("Run");
                run.Invoke(null, new object[] { Paths.BepInExRootPath, new Action<string>(m => log.LogInfo(m)) });
                return true;
            }
            catch (Exception ex)
            {
                log.LogError("差し替え担当を動かせませんでした: " + Path.GetFileName(path) + " / " + ex);
                return false;
            }
        }
    }
}
