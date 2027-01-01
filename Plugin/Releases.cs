using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using Mono.Cecil;
using Newtonsoft.Json.Linq;

namespace BakuonModUpdateChecker
{
    /// <summary>更新を確認する MOD 1つ分。最新リリースを読むまで Version は null。</summary>
    public class ModEntry
    {
        public string Guid, Name, Repo, File;
        public string[] Aliases; // リリースの本文の「前提MOD」での呼び名
        public Version Version;
        public string Url, Hash; // Hash = zip の SHA256。GitHub が教えてくれないときは null
        public readonly List<KeyValuePair<string, Version>> Needs = new List<KeyValuePair<string, Version>>();
        public readonly List<string> Notes = new List<string>();
    }

    /// <summary>
    /// 各 MOD のリポジトリの最新リリースを読む。リリース側の約束は次の3つ。
    /// - タグが版番号 (v1.2.3)。DLL の版番号と同じにする
    /// - zip を添付する。中の場所はどこでもよい (DLL の名前で探す)
    /// - 他の MOD の新しい版が必要なときは、本文に「前提MOD: OfflinePatch 1.0.18以上」と書く
    /// </summary>
    public static class Releases
    {
        public static List<ModEntry> NewList()
        {
            return new List<ModEntry>
            {
                Mod("com.bakuon.offlinepatch", "BakuonOfflinePatch", "bakuon2OfflinePatch", "OfflinePatch"),
                Mod("com.bakuon.plus", "Bakuon2Plus", "bakuon2plus"),
                Mod("com.bakuon.privateserver", "PrivateServerMod", "MultiplayerMod"),
                Mod(UpdateCheckerPlugin.GUID, "BakuonModUpdateChecker", "BakuonModUpdateChecker"),
            };
        }

        private static ModEntry Mod(string guid, string name, string repo, params string[] aliases)
        {
            List<string> all = new List<string>(aliases) { name };
            return new ModEntry { Guid = guid, Name = name, Repo = repo, File = name + ".dll", Aliases = all.ToArray() };
        }

        /// <summary>GitHub の「最新リリース」の応答を読む。</summary>
        public static void Read(ModEntry e, string json, List<ModEntry> all)
        {
            JObject o = JObject.Parse(json);
            string tag = (string)o["tag_name"] ?? "";
            string body = ((string)o["body"] ?? "").Replace("\r", "");
            Match tm = Regex.Match(tag, @"^[vV]?(\d+(\.\d+){1,3})$");
            if (!tm.Success) throw new FormatException("リリースのタグを版番号として読めません: " + tag);

            string url = null, hash = null;
            JArray assets = o["assets"] as JArray;
            if (assets != null)
                foreach (JToken a in assets)
                {
                    string name = (string)a["name"] ?? "";
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    // zip が複数あるときは MOD と同じ名前のものを優先する
                    bool exact = name.Equals(e.Name + ".zip", StringComparison.OrdinalIgnoreCase);
                    if (url != null && !exact) continue;
                    url = (string)a["browser_download_url"];
                    string digest = (string)a["digest"] ?? "";
                    hash = digest.StartsWith("sha256:") ? digest.Substring(7).ToUpperInvariant() : null;
                }
            if (url == null)
            {
                // 添付ではなく本文に貼られた zip (OfflinePatch v1.0.17 まで)
                Match lm = Regex.Match(body, @"https://github\.com/user-attachments/files/\d+/[^\s)]+\.zip");
                if (lm.Success) url = lm.Value;
            }

            e.Version = new Version(tm.Groups[1].Value);
            e.Url = url;
            e.Hash = hash;
            ReadNotes(e, body);
            e.Needs.Clear();
            foreach (Match line in Regex.Matches(body, @"^.*前提\s*MOD.*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                foreach (ModEntry other in all)
                {
                    if (other == e) continue;
                    Match nm = Regex.Match(line.Value, @"(?<![A-Za-z0-9])(" + string.Join("|", other.Aliases) + @")\s*[vV]?(\d+(\.\d+){1,3})", RegexOptions.IgnoreCase);
                    if (nm.Success) e.Needs.Add(new KeyValuePair<string, Version>(other.Guid, new Version(nm.Groups[2].Value)));
                }
        }

        /// <summary>
        /// リリースの Atom フィードの先頭 (最新) を、API の応答と同じ形にする。
        /// フィードには添付ファイルの一覧が無いので、本文に zip が貼られていなければ「MOD の名前.zip」が添付されているとみなす。
        /// </summary>
        public static string FromAtom(ModEntry e, string xml, string web)
        {
            XmlDocument doc = new XmlDocument { XmlResolver = null };
            doc.LoadXml(xml);
            XmlNamespaceManager ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("a", "http://www.w3.org/2005/Atom");
            XmlNode entry = doc.SelectSingleNode("/a:feed/a:entry", ns);
            if (entry == null) throw new IOException("公開されているリリースがありません");
            string link = entry.SelectSingleNode("a:link/@href", ns).Value;
            string tag = Uri.UnescapeDataString(link.Substring(link.LastIndexOf('/') + 1));

            XmlNode content = entry.SelectSingleNode("a:content", ns);
            string body = content == null ? "" : content.InnerText;
            Match zip = Regex.Match(body, @"https://github\.com/user-attachments/files/\d+/[^""\s<]+\.zip");
            body = Regex.Replace(body, @"<h\d[^>]*>", "\n## ");
            body = Regex.Replace(body, @"<li[^>]*>\s*(<p>)?", "\n- ");
            body = Regex.Replace(body, @"<br[^>]*>|</(p|h\d|li|ul|ol|pre|div)>", "\n");
            body = WebUtility.HtmlDecode(Regex.Replace(body, "<[^>]+>", ""));

            JArray assets = new JArray();
            string name = zip.Success ? Path.GetFileName(zip.Value) : e.Name + ".zip";
            string url = zip.Success ? zip.Value : web + "/" + e.Repo + "/releases/download/" + Uri.EscapeDataString(tag) + "/" + name;
            assets.Add(new JObject { { "name", name }, { "browser_download_url", url } });
            return new JObject { { "tag_name", tag }, { "body", body }, { "assets", assets } }.ToString();
        }

        /// <summary>「変更点」の見出しの下 (無ければ最初の見出しまで) を、更新画面に出す文にする。</summary>
        private static void ReadNotes(ModEntry e, string body)
        {
            e.Notes.Clear();
            bool has = Regex.IsMatch(body, @"^#+\s*変更点", RegexOptions.Multiline);
            bool on = !has;
            foreach (string raw in body.Split('\n'))
            {
                string s = raw.Trim();
                if (s.StartsWith("#"))
                {
                    if (!has && e.Notes.Count > 0) break;
                    on = !has || Regex.IsMatch(s, @"^#+\s*変更点");
                    continue;
                }
                if (!on || s.Contains("http") || s.EndsWith(".zip") || Regex.IsMatch(s, @"前提\s*MOD")) continue;
                s = Regex.Replace(s, @"^([-*+・]\s*)+", "").Replace("**", "").Replace("`", "").Trim();
                if (s.Length == 0 || s.TrimStart('v') == e.Version.ToString()) continue;
                if (e.Notes.Count == 8) { e.Notes.Add("ほか"); break; }
                e.Notes.Add(s);
            }
        }

        /// <summary>zip から MOD の DLL を取り出す。</summary>
        public static void Extract(ModEntry e, string zipPath, string dllPath)
        {
            using (FileStream fs = File.OpenRead(zipPath))
            using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Read))
                foreach (ZipArchiveEntry z in zip.Entries)
                {
                    if (!Path.GetFileName(z.FullName.Replace('\\', '/')).Equals(e.File, StringComparison.OrdinalIgnoreCase)) continue;
                    using (Stream src = z.Open())
                    using (FileStream dst = File.Create(dllPath)) src.CopyTo(dst);
                    return;
                }
            throw new FileNotFoundException("配布ファイルの中に " + e.File + " がありません");
        }

        /// <summary>DLL に書かれた版番号。目的の MOD でなければ例外。</summary>
        public static Version ReadDllVersion(ModEntry e, string dllPath)
        {
            using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(dllPath)))
            using (AssemblyDefinition asm = AssemblyDefinition.ReadAssembly(ms))
                foreach (TypeDefinition t in asm.MainModule.Types)
                    foreach (CustomAttribute a in t.CustomAttributes)
                        if (a.AttributeType.FullName == "BepInEx.BepInPlugin" && (string)a.ConstructorArguments[0].Value == e.Guid)
                            return new Version((string)a.ConstructorArguments[2].Value);
            throw new FormatException("配布ファイルの中身が " + e.Name + " ではありません");
        }
    }
}
