using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BakuonModUpdateChecker
{
    /// <summary>タイトル画面の「MOD更新」ボタンと一覧画面。1080p 基準で描き、画面の大きさに合わせて拡縮する。</summary>
    public class UpdateWindow : MonoBehaviour
    {
        public UpdateCheckerPlugin Owner;

        private const float W = 900f, H = 640f;
        private static readonly Color Gold = new Color(1f, 0.82f, 0.35f);
        private static readonly Color Dim = new Color(0.72f, 0.72f, 0.78f);
        private static readonly Color Warn = new Color(1f, 0.6f, 0.45f);

        private bool _open;
        private bool _ask;
        private Vector2 _scroll;
        private GameObject _blocker;
        private GUIStyle _button, _big, _label, _line, _small, _title, _badge, _panel;
        private Texture2D _panelTex, _badgeTex;

        public void Open() { _open = true; }
        public void AskRestart() { _open = true; _ask = true; }

        private void Update()
        {
            if (!Owner.OnTitle) _open = _ask = false;
            // IMGUI のクリックは後ろのゲーム画面にも届くため、開いている間は透明な板で受け止める
            if (_open && _blocker == null) _blocker = MakeBlocker();
            if (_blocker != null && _blocker.activeSelf != _open) _blocker.SetActive(_open);
        }

        private static GameObject MakeBlocker()
        {
            GameObject go = new GameObject("ModUpdateChecker_Blocker");
            DontDestroyOnLoad(go);
            Canvas c = go.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 32000;
            go.AddComponent<GraphicRaycaster>();
            GameObject img = new GameObject("Image");
            img.transform.SetParent(go.transform, false);
            Image i = img.AddComponent<Image>();
            i.color = new Color(0f, 0f, 0f, 0.55f);
            i.rectTransform.anchorMin = Vector2.zero;
            i.rectTransform.anchorMax = Vector2.one;
            i.rectTransform.sizeDelta = Vector2.zero;
            return go;
        }

        private static Texture2D Solid(Color c)
        {
            Texture2D t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        private void MakeStyles()
        {
            _panelTex = Solid(new Color(0.09f, 0.09f, 0.13f, 0.97f));
            _badgeTex = Solid(new Color(0.86f, 0.15f, 0.15f));
            _button = new GUIStyle(GUI.skin.button) { fontSize = 20 };
            _big = new GUIStyle(_button) { fontSize = 24, fontStyle = FontStyle.Bold };
            _label = new GUIStyle(GUI.skin.label) { fontSize = 22, wordWrap = true };
            _label.normal.textColor = Color.white;
            _line = new GUIStyle(_label) { wordWrap = false };
            _small = new GUIStyle(_label) { fontSize = 18 };
            _title = new GUIStyle(_label) { fontSize = 28, fontStyle = FontStyle.Bold };
            _badge = new GUIStyle(_label) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };
            _badge.normal.background = _badgeTex;
            _panel = new GUIStyle { padding = new RectOffset(28, 28, 22, 22) };
            _panel.normal.background = _panelTex;
        }

        private void OnGUI()
        {
            if (!Owner.OnTitle) return;
            if (_button == null) MakeStyles();
            GUI.depth = -100;
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float vw = Screen.width / scale;

            if (!_open)
            {
                Rect r = new Rect(vw - 200, 24, 170, 46);
                if (GUI.Button(r, Owner.RestartNeeded ? "再起動待ち" : "MOD更新", _button)) _open = true;
                if (Owner.UpdateCount > 0) GUI.Label(new Rect(r.xMax - 34, r.y - 12, 50, 24), "New", _badge);
                return;
            }

            GUILayout.BeginArea(new Rect((vw - W) / 2f, (1080f - H) / 2f, W, H), _panel);
            if (_ask) DrawAsk(); else DrawList();
            GUILayout.EndArea();
        }

        private void DrawAsk()
        {
            GUILayout.FlexibleSpace();
            Text("更新の準備ができました", _title, Gold);
            GUILayout.Space(14);
            Text("ゲームの再起動が必要です。再起動しますか？", _label, Color.white);
            GUILayout.Space(30);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("はい", _big, GUILayout.Height(60))) { _ask = false; Owner.Restart(); }
            GUILayout.Space(20);
            if (GUILayout.Button("いいえ", _big, GUILayout.Height(60))) _ask = false;
            GUILayout.EndHorizontal();
            GUILayout.FlexibleSpace();
        }

        private void DrawList()
        {
            Text("MOD更新", _title, Color.white);
            if (Owner.Message != null) Text(Owner.Message, _small, Gold);
            GUILayout.Space(8);

            if (Owner.State == UpdateCheckerPlugin.CheckState.Checking) Text("更新を確認しています...", _label, Dim);
            else if (Owner.AnyCheckFailed)
            {
                if (Owner.State == UpdateCheckerPlugin.CheckState.Failed) Text("更新を確認できませんでした。インターネットの接続を確かめてください。", _label, Warn);
                GUI.enabled = !Owner.Busy;
                if (GUILayout.Button("もう一度確認する", _button, GUILayout.Width(220), GUILayout.Height(42))) Owner.Recheck();
                GUI.enabled = true;
            }

            _scroll = GUILayout.BeginScrollView(_scroll);
            foreach (UpdateCheckerPlugin.Row r in Owner.Rows) DrawRow(r);
            GUILayout.EndScrollView();

            if (Owner.Progress != null) Text(Owner.Progress, _label, Gold);
            else if (Owner.UpdateCount > 0) Text("版が違う人と一緒に遊ぶと不具合が出ることがあります。遊ぶ相手にも更新してもらってください。", _small, Dim);
            GUILayout.Space(8);

            GUILayout.BeginHorizontal();
            if (Owner.RestartNeeded)
            {
                GUI.enabled = !Owner.Busy;
                if (GUILayout.Button("再起動して更新を反映", _big, GUILayout.Width(330), GUILayout.Height(54))) _ask = true;
            }
            if (Owner.UpdateCount > 0)
            {
                GUI.enabled = !Owner.Busy;
                if (GUILayout.Button("すべて更新", _big, GUILayout.Width(240), GUILayout.Height(54))) Owner.UpdateAll();
            }
            GUI.enabled = !Owner.Busy;
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("閉じる", _button, GUILayout.Width(150), GUILayout.Height(54))) _open = false;
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private void DrawRow(UpdateCheckerPlugin.Row r)
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            Text(r.Entry.Name, _line, Color.white, GUILayout.Width(330));
            if (r.Staged) Text(r.Installed + " → " + r.Entry.Version + "  再起動待ち", _line, Gold);
            else if (r.HasUpdate) Text(r.Installed + " → " + r.Entry.Version, _line, Gold);
            else if (r.Installed == null) Text("入っていません", _line, Dim);
            else if (r.Error != null) Text(r.Installed.ToString(), _line, Dim);
            else Text(r.Installed + "  最新です", _line, Dim);
            GUILayout.FlexibleSpace();
            if (r.HasUpdate)
            {
                GUI.enabled = !Owner.Busy;
                if (GUILayout.Button("更新", _button, GUILayout.Width(110), GUILayout.Height(38))) Owner.UpdateOne(r);
                GUI.enabled = true;
            }
            GUILayout.EndHorizontal();
            if (r.HasUpdate)
            {
                foreach (string n in r.Entry.Notes) Text("・" + n, _small, Dim);
                List<UpdateCheckerPlugin.Row> need = Owner.WithNeeded(r);
                if (need.Count > 1)
                {
                    List<string> names = new List<string>();
                    for (int i = 1; i < need.Count; i++) names.Add(need[i].Entry.Name);
                    Text("※ " + string.Join("、", names.ToArray()) + " も一緒に更新します", _small, Gold);
                }
            }
            if (r.Error != null) Text(r.Error, _small, Warn);
            GUILayout.EndVertical();
        }

        private static void Text(string s, GUIStyle style, Color c, params GUILayoutOption[] opt)
        {
            Color prev = GUI.contentColor;
            GUI.contentColor = c;
            GUILayout.Label(s, style, opt);
            GUI.contentColor = prev;
        }
    }
}
