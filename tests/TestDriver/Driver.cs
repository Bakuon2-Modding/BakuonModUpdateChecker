using System;
using System.Collections;
using System.IO;
using BepInEx;
using BakuonModUpdateChecker;
using UnityEngine;

namespace TestDriver
{
    /// <summary>
    /// 試験専用 (配布しない)。起動引数 -bktest=all / one:GUID / none で、更新→再起動→終了まで人の操作なしで進めて画面を撮る。
    /// -bkrecheck = 一覧で再確認も押す / -bkdelloader = 更新の直前に起動役を消す
    /// </summary>
    [BepInPlugin("com.bakuon.testdriver", "TestDriver", "1.0.0")]
    [BepInDependency(UpdateCheckerPlugin.GUID)]
    public class Driver : BaseUnityPlugin
    {
        private IEnumerator Start()
        {
            string mode = null;
            foreach (string a in Environment.GetCommandLineArgs()) if (a.StartsWith("-bktest=")) mode = a.Substring(8);
            if (mode == null) yield break;
            UpdateCheckerPlugin u = FindObjectOfType<UpdateCheckerPlugin>();
            UpdateWindow w = u.GetComponent<UpdateWindow>();
            float limit = Time.realtimeSinceStartup + 25f;
            while ((!u.OnTitle || u.State == UpdateCheckerPlugin.CheckState.Checking) && Time.realtimeSinceStartup < limit) yield return null;
            yield return new WaitForSecondsRealtime(4f);
            string dir = Path.Combine(Paths.GameRootPath, "shots");
            Directory.CreateDirectory(dir);
            string pre = Path.Combine(dir, DateTime.Now.ToString("HHmmss") + "_");
            Logger.LogInfo("state=" + u.State + " updates=" + u.UpdateCount + " message=" + u.Message);
            foreach (UpdateCheckerPlugin.Row r in u.Rows) Logger.LogInfo(r.Entry.Name + " " + r.Installed + " / " + r.Entry.Version + " " + r.Rel);
            ScreenCapture.CaptureScreenshot(pre + "1title.png");
            yield return new WaitForSecondsRealtime(0.5f);
            w.Open();
            yield return new WaitForSecondsRealtime(0.5f);
            ScreenCapture.CaptureScreenshot(pre + "2list.png");
            yield return new WaitForSecondsRealtime(0.5f);
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-bkrecheck") >= 0)
            {
                u.Recheck();
                while (u.Busy || u.State == UpdateCheckerPlugin.CheckState.Checking) yield return null;
                yield return new WaitForSecondsRealtime(0.5f);
                ScreenCapture.CaptureScreenshot(pre + "2recheck.png");
                yield return new WaitForSecondsRealtime(0.5f);
                Logger.LogInfo("再確認後 updates=" + u.UpdateCount + " message=" + u.Message);
            }
            if (u.UpdateCount > 0 && mode != "none")
            {
                // 更新の直前に起動役が消された場合
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-bkdelloader") >= 0)
                    File.Delete(Path.Combine(Paths.PatcherPluginPath, "BakuonModUpdateChecker.Loader.dll"));
                if (mode == "all") u.UpdateAll();
                else foreach (UpdateCheckerPlugin.Row r in u.Rows) if (r.HasUpdate && r.Entry.Guid == mode.Substring(4)) u.UpdateOne(r);
                while (u.Busy) yield return null;
                yield return new WaitForSecondsRealtime(0.5f);
                ScreenCapture.CaptureScreenshot(pre + "3after.png");
                yield return new WaitForSecondsRealtime(0.5f);
                Logger.LogInfo("restartNeeded=" + u.RestartNeeded + " message=" + u.Message);
                if (u.RestartNeeded) { u.Restart(); yield break; }
            }
            Application.Quit();
        }
    }
}
