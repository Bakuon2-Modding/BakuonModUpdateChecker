using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace BakuonModUpdateChecker
{
    /// <summary>
    /// 作業用フォルダを空にする。フォルダ自体は消さずに使い回す。
    /// ゲームが OneDrive などの同期フォルダの中にあると、フォルダに読み取り専用の印が付いたり同期ソフトが開いたままだったりして、
    /// フォルダの削除や作り直しだけが「アクセス拒否」になることがあるため。
    /// (差し替え担当と MOD 本体の両方に組み込む)
    /// </summary>
    internal static class WorkFolder
    {
        private const int RetryMs = 2000;

        public static void Empty(string dir)
        {
            Directory.CreateDirectory(dir);
            // 指示ファイルを最初に消す。途中で失敗しても、中途半端な更新は始まらない
            Delete(Path.Combine(dir, "plan.txt"));
            foreach (string path in Directory.GetFiles(dir)) Delete(path);
        }

        /// <summary>同期ソフトが一時的に開いていることがあるので、少しの間はやり直す。</summary>
        private static void Delete(string path)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (File.Exists(path))
            {
                try
                {
                    File.SetAttributes(path, FileAttributes.Normal); // 読み取り専用のままでは消せない
                    File.Delete(path);
                    return;
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException) || sw.ElapsedMilliseconds > RetryMs) throw;
                    Thread.Sleep(100);
                }
            }
        }
    }
}
