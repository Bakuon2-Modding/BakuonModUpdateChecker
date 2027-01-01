# BakuonModUpdateChecker

「幕末志士の幕末オンライン2」（以下、幕オン2）のタイトル画面に「MOD更新」ボタンを追加するMODです。

MODの新しい版が出ると知らせ、ゲームの中から更新できます。ファイルを自分で入れ替える必要はありません。

**[ダウンロードはこちら](https://github.com/Bakuon2-Modding/BakuonModUpdateChecker/releases/latest)**（`BakuonModUpdateChecker.zip` を選んでください）

---

## 更新できるMOD

| MOD | できること |
|---|---|
| [BakuonOfflinePatch](https://github.com/Bakuon2-Modding/bakuon2OfflinePatch) | 幕オン2をオフラインで遊べるようにします |
| [Bakuon2Plus](https://github.com/Bakuon2-Modding/bakuon2plus) | 不具合の修正と、カスタムダンジョンや防衛戦などの追加 |
| [PrivateServerMod](https://github.com/Bakuon2-Modding/MultiplayerMod) | マルチプレイができるようになります |
| BakuonModUpdateChecker | このMOD自身も更新できます |

更新できるのは、すでに入れてあるMODだけです。入れていないMODが勝手に追加されることはありません。

---

## 導入方法

> オフライン化がまだの方は、先に[導入手順書](https://github.com/Bakuon2-Modding/bakuon2OfflinePatchSetupGuide)の1〜4を済ませてください。

1. [ダウンロードページ](https://github.com/Bakuon2-Modding/BakuonModUpdateChecker/releases/latest)から `BakuonModUpdateChecker.zip` をダウンロードして、開く
2. 中の `BakuonModUpdateChecker.dll` を、`BepInEx` の中の `plugins` に入れる
3. 幕オン2を起動する

タイトル画面の右上に「MOD更新」ボタンが出れば成功です。

---

## 更新方法

新しい版が出ると、「MOD更新」ボタンに赤い「New」が付きます。

1. 「MOD更新」を押す
2. 「すべて更新」を押す（1つずつ選んで更新することもできます）
3. 「再起動しますか？」で「はい」を押す

ゲームが自動で再起動して、更新は完了です。

> **マルチプレイをする方へ**<br>
> 版が違う人同士で遊ぶと、不具合が出ることがあります。一緒に遊ぶ人にも更新してもらってください。

---

## よくある質問

### 更新したらゲームが起動しなくなった

もう一度起動してみてください。更新後にタイトル画面まで進めなかった場合、次の起動で自動的に元の版へ戻ります。

それでも起動しないときは、上の表のリンクからMODをダウンロードして、入れ直してください。

### 「確認できませんでした」と出る

インターネットにつながっているか確認して、「もう一度確認する」を押してください。

「確認回数の上限」と出たときは、1時間ほど待ってから試してください。更新の確認ができなくても、ゲームはそのまま遊べます。

### 新しい版が出たのに「New」が付かない

10分ほどたってから、ゲームを起動し直してください。短い間に何度も起動したときは、前回の確認結果を使います。

### 更新の確認を止めたい

`BepInEx/config/com.bakuon.modupdatechecker.cfg` をメモ帳で開き、`Enabled = true` を `Enabled = false` に変えてください。「MOD更新」ボタンも表示されなくなります。

---

## 不具合の報告

[Issues](https://github.com/Bakuon2-Modding/BakuonModUpdateChecker/issues) の `New issue` からお願いします。

何をしたときに起きたかを書き、`BepInEx/LogOutput.log` を添付してもらえると助かります。このファイルは起動するたびに上書きされるので、**不具合が起きたら、次に起動する前に**コピーしておいてください。
