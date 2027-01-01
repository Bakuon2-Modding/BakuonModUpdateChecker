using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace BakuonModUpdateChecker
{
    /// <summary>
    /// 差し替え担当の本体。MOD が読み込まれる前に起動役 (Loader) から呼ばれる。
    ///   1. 前回の入れ替えが途中で切れていたら元へ戻す (applying.txt)
    ///   2. 前回更新した版でタイトルまで進めていなければ旧版へ戻す (confirm.txt。タイトルに着いたら Plugin が消す)
    ///   3. 更新の予約 (pending/plan.txt) があれば、前のゲームの終了を待って入れ替える。1つでも失敗したら全部戻す
    /// plan.txt: "BKUP1" / "pid|番号" / "file|SHA256|保管名|plugins からの相対パス|GUID|版" の繰り返し / "end"
    /// </summary>
    public static class Applier
    {
        private const int MaxAttempts = 3;
        private const int WaitExitMs = 30000;
        private const int LockRetryMs = 5000;

        private class Item
        {
            public string Hash, Staged, Rel, Guid, Version;
            public bool HadOld;
        }

        private static string _dir, _plugins, _pending, _backup, _journal, _confirm;
        private static Action<string> _log;

        public static void Run(string root, Action<string> log)
        {
            _log = log;
            _dir = Path.Combine(root, "BakuonModUpdateChecker");
            _plugins = Path.Combine(root, "plugins");
            _pending = Path.Combine(_dir, "pending");
            _backup = Path.Combine(_dir, "backup");
            _journal = Path.Combine(_dir, "applying.txt");
            _confirm = Path.Combine(_dir, "confirm.txt");
            string plan = Path.Combine(_pending, "plan.txt");
            try
            {
                bool hasPlan = File.Exists(plan);
                int pid = 0;
                List<Item> items = hasPlan ? ReadPlan(plan, out pid) : null;
                if (pid != 0) WaitForExit(pid);

                if (File.Exists(_journal))
                {
                    log("前回の入れ替えが途中で終わっていたため、元に戻します");
                    Restore(_journal, false);
                }
                if (File.Exists(_confirm))
                {
                    log("前回の更新後、タイトル画面まで進めなかったため、旧版に戻します");
                    int n = Restore(_confirm, true);
                    if (n > 0) Result("rolledback|" + n);
                }
                if (!hasPlan) return;
                if (items == null) { Discard("更新の指示ファイルが壊れています"); return; }

                string attemptsPath = Path.Combine(_pending, "attempts.txt");
                int attempts = 0;
                if (File.Exists(attemptsPath)) int.TryParse(File.ReadAllText(attemptsPath), out attempts);
                attempts++;
                File.WriteAllText(attemptsPath, attempts.ToString());

                foreach (Item it in items)
                {
                    string src = Path.Combine(_pending, it.Staged);
                    if (!File.Exists(src) || Hash(src) != it.Hash)
                    {
                        Discard(it.Rel + " が壊れているため更新を中止しました");
                        return;
                    }
                }

                try
                {
                    Apply(items);
                }
                catch (Exception ex)
                {
                    if (File.Exists(_journal)) Restore(_journal, false);
                    string msg = "入れ替えに失敗したため元に戻しました (" + attempts + "回目): " + ex.Message;
                    if (attempts >= MaxAttempts) Discard(msg);
                    else Result("retry|" + msg);
                    return;
                }
                Directory.Delete(_pending, true);
                Result("ok|" + items.Count);
            }
            catch (Exception ex)
            {
                // ここで失敗してもゲームの起動は止めない
                log("更新処理でエラー: " + ex);
            }
        }

        private static List<Item> ReadPlan(string path, out int pid)
        {
            pid = 0;
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length < 3 || lines[0] != "BKUP1" || lines[lines.Length - 1] != "end") return null;
            List<Item> items = new List<Item>();
            for (int i = 1; i < lines.Length - 1; i++)
            {
                string[] p = lines[i].Split('|');
                if (p[0] == "pid" && p.Length == 2) int.TryParse(p[1], out pid);
                else if (p[0] == "file" && p.Length == 6 && IsSafe(p[2], false) && IsSafe(p[3], true))
                    items.Add(new Item { Hash = p[1], Staged = p[2], Rel = p[3], Guid = p[4], Version = p[5] });
                else return null;
            }
            return items.Count > 0 ? items : null;
        }

        /// <summary>plugins の中の DLL だけを対象にする (外へは書けない)。</summary>
        private static bool IsSafe(string rel, bool allowFolder)
        {
            if (!rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return false;
            string[] parts = rel.Split('\\', '/');
            if (!allowFolder && parts.Length != 1) return false;
            foreach (string s in parts)
                if (s.Length == 0 || s == "." || s == ".." || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            return true;
        }

        private static void WaitForExit(int pid)
        {
            try
            {
                Process self = Process.GetCurrentProcess();
                if (pid == self.Id) return;
                Process old = Process.GetProcessById(pid);
                if (old.HasExited || old.ProcessName != self.ProcessName) return;
                Stopwatch sw = Stopwatch.StartNew();
                bool exited = old.WaitForExit(WaitExitMs);
                _log((exited ? "前のゲームの終了を待ちました: " : "前のゲームが終了しません: ") + sw.ElapsedMilliseconds + "ms");
            }
            catch (ArgumentException) { } // 終了済み
            catch (Exception ex) { _log("前のゲームの終了を確認できませんでした: " + ex.Message); }
        }

        private static void Apply(List<Item> items)
        {
            if (Directory.Exists(_backup)) Directory.Delete(_backup, true);
            Directory.CreateDirectory(_backup);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
            {
                Item it = items[i];
                string dst = Path.Combine(_plugins, it.Rel);
                it.HadOld = File.Exists(dst);
                if (it.HadOld) File.Copy(dst, BackupPath(i), true);
                sb.Append(it.HadOld ? "1" : "0").Append('|').Append(i).Append('|').Append(it.Hash).Append('|')
                    .Append(it.Rel).Append('|').Append(it.Guid).Append('|').Append(it.Version).Append('\n');
            }
            File.WriteAllText(_journal + ".tmp", sb.ToString(), Encoding.UTF8);
            File.Move(_journal + ".tmp", _journal);

            foreach (Item it in items)
            {
                string src = Path.Combine(_pending, it.Staged);
                string dst = Path.Combine(_plugins, it.Rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                Retry(() => File.Copy(src, dst, true));
                File.SetLastWriteTimeUtc(dst, DateTime.UtcNow); // BepInEx のキャッシュに確実に読み直させる
                if (Hash(dst) != it.Hash) throw new IOException(it.Rel + " を正しく書き込めませんでした");
            }
            // 入れ替え完了。以後は「タイトルまで進めたか」の確認待ちになる
            File.Delete(_confirm);
            File.Move(_journal, _confirm);
        }

        private static string BackupPath(int index) { return Path.Combine(_backup, index + ".old"); }

        /// <summary>記録を見て元へ戻す。onlyIfOurs: 更新後に手作業で差し替えられたファイルには触らない。</summary>
        private static int Restore(string record, bool onlyIfOurs)
        {
            int count = 0;
            foreach (string line in File.ReadAllLines(record, Encoding.UTF8))
            {
                string[] p = line.Split('|');
                if (p.Length != 6 || !IsSafe(p[3], true)) continue;
                string dst = Path.Combine(_plugins, p[3]);
                bool exists = File.Exists(dst);
                if (onlyIfOurs && (!exists || Hash(dst) != p[2])) continue;
                if (p[0] == "0") { if (exists) Retry(() => File.Delete(dst)); }
                else
                {
                    string old = BackupPath(int.Parse(p[1]));
                    // 触る前に失敗したファイルは元のままなので書かない (使用中でも復元全体を失敗させない)
                    if (exists && Hash(dst) == Hash(old)) continue;
                    Retry(() => File.Copy(old, dst, true));
                    File.SetLastWriteTimeUtc(dst, DateTime.UtcNow);
                }
                count++;
            }
            File.Delete(record);
            return count;
        }

        private static void Retry(Action action)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                try { action(); return; }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException) || sw.ElapsedMilliseconds > LockRetryMs) throw;
                    Thread.Sleep(200);
                }
            }
        }

        private static void Discard(string reason)
        {
            Directory.Delete(_pending, true);
            Result("failed|" + reason);
        }

        private static void Result(string text)
        {
            _log("更新の結果: " + text);
            File.WriteAllText(Path.Combine(_dir, "last_result.txt"), text, Encoding.UTF8);
        }

        private static string Hash(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
        }
    }
}
