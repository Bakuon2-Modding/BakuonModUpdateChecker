using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace BakuonModUpdateChecker
{
    /// <summary>
    /// MOD の更新確認。確認 → ダウンロード → 差し替えの予約 → 再起動までを受け持つ。
    /// 実際の差し替えは次の起動時に Applier が行う。
    /// ゲーム本体や他の MOD のクラスには依存しない (それらが壊れていても更新で直せるようにするため)。
    /// </summary>
    [BepInPlugin(GUID, "BakuonModUpdateChecker", VERSION)]
    public class UpdateCheckerPlugin : BaseUnityPlugin
    {
        public const string GUID = "com.bakuon.modupdatechecker";
        public const string VERSION = "1.0.3";
        private const string DefaultApi = "https://api.github.com/repos/Bakuon2-Modding";
        private const string DefaultWeb = "https://github.com/Bakuon2-Modding";
        private const int CacheMinutes = 10; // GitHub の確認はログインなしだと回線ごとに1時間60回までなので、続けて起動したときは前回の結果を使う

        public enum CheckState { Checking, Done, Failed }

        public class Row
        {
            public ModEntry Entry;
            public Version Installed; // null = 入っていない
            public string Rel;        // plugins からの相対パス
            public bool Staged;       // 再起動すれば切り替わる
            public string Error;
            public Version NewVersion; // ダウンロードした DLL の版
            public string NewHash;
            public bool HasUpdate { get { return Installed != null && !Staged && Entry.Url != null && Entry.Version > Installed; } }
        }

        public CheckState State { get; private set; }
        public List<Row> Rows { get; private set; }
        public bool Busy { get; private set; }
        public string Progress { get; private set; }
        public string Message { get; private set; }
        public bool OnTitle { get; private set; }
        public bool Locked { get { return Busy || State == CheckState.Checking; } } // 確認中・ダウンロード中は操作させない

        private ConfigEntry<bool> _enabled;
        private ConfigEntry<string> _api, _web;
        private string _dir;
        private bool _restarting;
        private bool _confirmed;

        private string Pending { get { return Path.Combine(_dir, "pending"); } }
        private string Downloads { get { return Path.Combine(_dir, "download"); } }
        private string Cache { get { return Path.Combine(_dir, "cache"); } }

        public int UpdateCount
        {
            get { int n = 0; foreach (Row r in Rows) if (r.HasUpdate) n++; return n; }
        }

        public bool RestartNeeded
        {
            get { foreach (Row r in Rows) if (r.Staged) return true; return false; }
        }

        private void Awake()
        {
            Rows = new List<Row>();
            _enabled = Config.Bind("Update", "Enabled", true, "false にすると更新の確認をせず、ボタンも出しません");
            _api = Config.Bind("Update", "ApiUrl", DefaultApi, "更新の確認先 (通常は変更しない)");
            _web = Config.Bind("Update", "WebUrl", DefaultWeb, "確認回数の上限に達したときの確認先 (通常は変更しない)");
            if (!_enabled.Value) return;
            _dir = Path.Combine(Paths.BepInExRootPath, "BakuonModUpdateChecker");
            try
            {
                Directory.CreateDirectory(_dir);
                WriteLoader();
                WriteApplier();
                if (Directory.Exists(Downloads)) Directory.Delete(Downloads, true);
                ReadLastResult();
            }
            catch (Exception ex) { Logger.LogError("準備に失敗: " + ex); }

            if (!File.Exists(Path.Combine(Paths.PatcherPluginPath, "BakuonModUpdateChecker.Loader.dll")))
                Message = "更新に必要なファイルを作れなかったため、更新を入れられません";

            gameObject.AddComponent<UpdateWindow>().Owner = this;
            SceneManager.sceneLoaded += (s, m) => CheckTitle();
            SceneManager.activeSceneChanged += (a, b) => CheckTitle();
            StartCoroutine(Check());
        }

        /// <summary>
        /// 内蔵している起動役を patchers に置く (利用者は plugins に DLL を1つ入れるだけでよい)。
        /// 働くのは次の起動からだが、差し替えも次の起動で行うので間に合う。既にあれば触らない。
        /// </summary>
        private static void WriteLoader()
        {
            string path = Path.Combine(Paths.PatcherPluginPath, "BakuonModUpdateChecker.Loader.dll");
            if (File.Exists(path)) return;
            Directory.CreateDirectory(Paths.PatcherPluginPath);
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, Resource("loader.bin"));
            File.Move(tmp, path);
        }

        private static byte[] Resource(string name)
        {
            using (Stream s = typeof(UpdateCheckerPlugin).Assembly.GetManifestResourceStream(name))
            using (MemoryStream ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
        }

        /// <summary>内蔵している差し替え担当を置く。本体は使用中にならないので、いつでも上書きできる。</summary>
        private void WriteApplier()
        {
            byte[] data = Resource("applier.bin");
            string cur = Path.Combine(_dir, "applier.bin");
            if (File.Exists(cur))
            {
                if (Convert.ToBase64String(File.ReadAllBytes(cur)) == Convert.ToBase64String(data)) return;
                File.Copy(cur, Path.Combine(_dir, "applier.prev"), true);
            }
            File.WriteAllBytes(cur, data);
        }

        private void ReadLastResult()
        {
            string path = Path.Combine(_dir, "last_result.txt");
            if (!File.Exists(path))
            {
                // 予約が残っているのに結果が無い = 起動役が消されていて、入れ替えが行われなかった。
                // 古い予約が後から動くと版が戻りかねないので捨てて、やり直してもらう (起動役は作り直してある)
                if (!File.Exists(Path.Combine(Pending, "plan.txt"))) return;
                Directory.Delete(Pending, true);
                Message = "前回の更新は入りませんでした。お手数ですが、もう一度更新してください";
                Logger.LogWarning("更新の予約が実行されていませんでした (patchers の起動役が無かった可能性)");
                return;
            }
            string text = File.ReadAllText(path, Encoding.UTF8);
            File.Delete(path);
            Logger.LogInfo("前回の更新: " + text);
            int i = text.IndexOf('|');
            string kind = i < 0 ? text : text.Substring(0, i);
            string detail = i < 0 ? "" : text.Substring(i + 1);
            if (kind == "ok") Message = "更新が完了しました (" + detail + "件)";
            else if (kind == "rolledback") Message = "前回の更新後にゲームが正常に起動しなかったため、元の版に戻しました";
            else if (kind == "retry") Message = detail + "\n次の起動でもう一度試します";
            else Message = detail;
        }

        private void CheckTitle()
        {
            OnTitle = SceneManager.GetActiveScene().name.Contains("Title");
            if (OnTitle && !_confirmed) { _confirmed = true; StartCoroutine(ConfirmStartup()); }
        }

        /// <summary>タイトルまで進めたので、更新した版は正常とみなす。読み込まれていない MOD があれば次の起動で戻す。</summary>
        private IEnumerator ConfirmStartup()
        {
            yield return new WaitForSecondsRealtime(3f);
            string path = Path.Combine(_dir, "confirm.txt");
            if (!File.Exists(path)) yield break;
            try
            {
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string[] p = line.Split('|');
                    PluginInfo info;
                    if (p.Length != 6) continue;
                    if (!Chainloader.PluginInfos.TryGetValue(p[4], out info) || info.Instance == null || info.Metadata.Version != new Version(p[5]))
                    {
                        Message = p[3] + " の新しい版を読み込めませんでした。次の起動で元の版に戻します";
                        Logger.LogError(Message);
                        yield break;
                    }
                }
                File.Delete(path);
                Logger.LogInfo("更新した版の正常な起動を確認しました");
            }
            catch (Exception ex) { Logger.LogError("起動の確認に失敗: " + ex); }
        }

        /// <summary>各 MOD の最新リリースを同時に確認する。1つ失敗しても他の MOD は更新できる。</summary>
        private IEnumerator Check()
        {
            State = CheckState.Checking;
            yield return null; // 他の MOD がすべて読み込まれるのを待つ (この MOD は先に読み込まれることがある)
            List<ModEntry> list = Releases.NewList();
            List<Row> rows = new List<Row>();
            List<UnityWebRequest> reqs = new List<UnityWebRequest>();
            foreach (ModEntry e in list)
            {
                Row row = MakeRow(e);
                rows.Add(row);
                UnityWebRequest req = null;
                if (row.Installed != null && !ReadCache(row, list))
                {
                    req = UnityWebRequest.Get(_api.Value + "/" + e.Repo + "/releases/latest");
                    req.timeout = 15;
                    req.SendWebRequest();
                }
                reqs.Add(req);
            }
            for (int i = 0; i < rows.Count; i++)
            {
                UnityWebRequest req = reqs[i];
                if (req == null) continue;
                while (!req.isDone) yield return null;
                Row row = rows[i];
                bool viaWeb = req.responseCode == 403 || req.responseCode == 429;
                if (viaWeb)
                {
                    // 確認回数の上限。回数制限の無い配信 (リリースの Atom フィード) から読む
                    req.Dispose();
                    req = UnityWebRequest.Get(_web.Value + "/" + row.Entry.Repo + "/releases.atom");
                    req.timeout = 15;
                    yield return req.SendWebRequest();
                }
                try
                {
                    if (req.isNetworkError) throw new IOException("インターネットに接続できません");
                    if (req.responseCode == 403 || req.responseCode == 429) throw new IOException("GitHub が混み合っています。しばらくしてからゲームを起動し直してください");
                    if (req.responseCode == 404) throw new IOException("公開されているリリースがありません");
                    if (req.isHttpError) throw new IOException(req.error);
                    string json = Encoding.UTF8.GetString(req.downloadHandler.data);
                    if (viaWeb) json = Releases.FromAtom(row.Entry, json, _web.Value);
                    Releases.Read(row.Entry, json, list);
                    Directory.CreateDirectory(Cache);
                    File.WriteAllText(CacheFile(row.Entry), json, new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    row.Error = "確認できませんでした: " + ex.Message;
                    Logger.LogWarning(row.Entry.Name + " を" + row.Error);
                }
                req.Dispose();
            }
            foreach (Row r in rows)
                if (r.Installed != null && r.Entry.Version > r.Installed && r.Entry.Url == null)
                    r.Error = r.Entry.Version + " が出ていますが、リリースに zip が付いていません";
            Rows = rows;
            State = rows.Exists(r => r.Entry.Version != null) ? CheckState.Done : CheckState.Failed;
            Logger.LogInfo("更新の確認が完了: 更新あり " + UpdateCount + "件");
        }

        private string CacheFile(ModEntry e) { return Path.Combine(Cache, e.Repo + ".json"); }

        private bool ReadCache(Row row, List<ModEntry> list)
        {
            try
            {
                FileInfo f = new FileInfo(CacheFile(row.Entry));
                double age = (DateTime.UtcNow - f.LastWriteTimeUtc).TotalMinutes;
                if (!f.Exists || age < 0 || age > CacheMinutes) return false;
                Releases.Read(row.Entry, File.ReadAllText(f.FullName, Encoding.UTF8), list);
                return true;
            }
            catch (Exception ex) { Logger.LogWarning("前回の確認結果を読めないため取り直します: " + ex.Message); return false; }
        }

        private static Row MakeRow(ModEntry e)
        {
            Row r = new Row { Entry = e };
            PluginInfo info;
            if (!Chainloader.PluginInfos.TryGetValue(e.Guid, out info)) return r;
            string root = Path.GetFullPath(Paths.PluginPath).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string loc = Path.GetFullPath(info.Location);
            if (!loc.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return r;
            r.Rel = loc.Substring(root.Length); // 利用者がフォルダに入れていても、その場所のまま差し替える
            r.Installed = info.Metadata.Version;
            return r;
        }

        /// <summary>選んだ MOD と、その版に必要な他の MOD の更新をまとめて返す。</summary>
        public List<Row> WithNeeded(Row start)
        {
            List<Row> list = new List<Row> { start };
            for (int i = 0; i < list.Count; i++)
                foreach (KeyValuePair<string, Version> need in list[i].Entry.Needs)
                    foreach (Row r in Rows)
                        if (r.Entry.Guid == need.Key && r.HasUpdate && r.Installed < need.Value && !list.Contains(r)) list.Add(r);
            return list;
        }

        public void UpdateOne(Row row) { Begin(WithNeeded(row)); }

        public void UpdateAll()
        {
            List<Row> list = new List<Row>();
            foreach (Row r in Rows) if (r.HasUpdate) list.Add(r);
            Begin(list);
        }

        private void Begin(List<Row> rows)
        {
            if (Locked || rows.Count == 0) return;
            foreach (Row r in rows)
                foreach (KeyValuePair<string, Version> need in r.Entry.Needs)
                {
                    Row other = Rows.Find(x => x.Entry.Guid == need.Key);
                    if (other == null || other.Installed == null || other.Installed >= need.Value) continue;
                    if ((other.Staged ? other.NewVersion : rows.Contains(other) ? other.Entry.Version : other.Installed) >= need.Value) continue;
                    r.Error = other.Entry.Name + " " + need.Value + " 以上が必要ですが、見つかりません";
                    Message = "更新できませんでした。何も変更していません";
                    return;
                }
            StartCoroutine(Download(rows));
        }

        private IEnumerator Download(List<Row> rows)
        {
            Busy = true;
            Message = null;
            bool ok = true;
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                r.Error = null;
                string path = Path.Combine(Downloads, r.Entry.Name + ".zip");
                DownloadHandlerFile handler;
                try { Directory.CreateDirectory(Downloads); handler = new DownloadHandlerFile(path) { removeFileOnAbort = true }; }
                catch (Exception ex) { r.Error = ex.Message; ok = false; break; }
                using (UnityWebRequest req = new UnityWebRequest(r.Entry.Url, UnityWebRequest.kHttpVerbGET, handler, null))
                {
                    req.timeout = 180;
                    UnityWebRequestAsyncOperation op = req.SendWebRequest();
                    while (!op.isDone)
                    {
                        float ratio = Mathf.Clamp01(req.downloadProgress);
                        Progress = r.Entry.Name + " をダウンロード中 " + (int)(ratio * 100) + "%  (" + (i + 1) + "/" + rows.Count + ")";
                        yield return null;
                    }
                    if (req.isNetworkError || req.isHttpError) r.Error = "ダウンロードできませんでした: " + req.error;
                }
                if (r.Error == null)
                {
                    try { Unpack(r, path); }
                    catch (InvalidDataException) { r.Error = "ダウンロードしたファイルが壊れています"; }
                    catch (Exception ex) { r.Error = ex.Message; }
                }
                if (r.Error != null) { ok = false; break; }
            }
            if (ok)
            {
                foreach (Row r in rows) r.Staged = true;
                try { WritePlan(); }
                catch (Exception ex)
                {
                    foreach (Row r in rows) r.Staged = false;
                    Message = "更新の準備に失敗しました: " + ex.Message;
                    Logger.LogError(ex);
                    ok = false;
                }
            }
            else
            {
                // 一部だけ入れると組み合わせが崩れるため、まとめて取りやめる
                foreach (Row r in rows) if (r.Error != null) Logger.LogError(r.Entry.Name + ": " + r.Error);
                Message = "更新できませんでした。何も変更していません";
            }
            Progress = null;
            Busy = false;
            if (ok) GetComponent<UpdateWindow>().AskRestart();
        }

        /// <summary>zip から DLL を取り出し、目的の MOD の新しい版であることを確かめる。</summary>
        private void Unpack(Row r, string zip)
        {
            if (r.Entry.Hash != null && Hash(zip) != r.Entry.Hash) throw new InvalidDataException();
            string dll = Path.Combine(Downloads, r.Entry.File);
            Releases.Extract(r.Entry, zip, dll);
            Version v = Releases.ReadDllVersion(r.Entry, dll);
            // タグだけ新しいと、更新しても毎回「更新あり」になり続ける
            if (v <= r.Installed || v < r.Entry.Version)
                throw new FormatException("リリースは " + r.Entry.Version + " ですが、中の DLL は " + v + " です");
            r.NewVersion = v;
            r.NewHash = Hash(dll);
        }

        /// <summary>これまでにダウンロードした分をまとめて予約し直す。</summary>
        private void WritePlan()
        {
            WriteLoader(); // ゲーム中に消されていても、次の起動で入れ替えられるようにする
            if (Directory.Exists(Pending)) Directory.Delete(Pending, true);
            Directory.CreateDirectory(Pending);
            StringBuilder plan = new StringBuilder("BKUP1\n");
            plan.Append("pid|").Append(Process.GetCurrentProcess().Id).Append('\n');
            foreach (Row r in Rows)
            {
                if (!r.Staged) continue;
                File.Copy(Path.Combine(Downloads, r.Entry.File), Path.Combine(Pending, r.Entry.File));
                plan.Append("file|").Append(r.NewHash).Append('|').Append(r.Entry.File).Append('|').Append(r.Rel)
                    .Append('|').Append(r.Entry.Guid).Append('|').Append(r.NewVersion).Append('\n');
            }
            plan.Append("end\n");
            // 指示ファイルは最後に置く。途中で落ちても中途半端な更新は始まらない
            string tmp = Path.Combine(Pending, "plan.tmp");
            File.WriteAllText(tmp, plan.ToString(), new UTF8Encoding(false));
            File.Move(tmp, Path.Combine(Pending, "plan.txt"));
            Logger.LogInfo("更新を予約しました");
        }

        public void Restart()
        {
            if (_restarting) return;
            _restarting = true;
            try
            {
                WriteLoader();
                ProcessStartInfo psi = new ProcessStartInfo(Paths.ExecutablePath) { WorkingDirectory = Paths.GameRootPath, UseShellExecute = false };
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 1; i < args.Length; i++) psi.Arguments += "\"" + args[i] + "\" ";
                // Doorstop の環境変数 (DOORSTOP_DISABLE 等) を引き継ぐと、新しいゲームで MOD が読み込まれない恐れがある
                List<string> remove = new List<string>();
                foreach (string key in psi.EnvironmentVariables.Keys)
                    if (key.StartsWith("DOORSTOP", StringComparison.OrdinalIgnoreCase)) remove.Add(key);
                foreach (string key in remove) psi.EnvironmentVariables.Remove(key);
                Process.Start(psi);
                Logger.LogInfo("再起動します");
            }
            catch (Exception ex)
            {
                _restarting = false;
                Message = "自動で再起動できませんでした。ゲームを終了して、起動し直してください";
                Logger.LogError(ex);
                return;
            }
            Application.Quit();
        }

        private static string Hash(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
        }
    }
}
