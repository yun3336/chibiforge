# Chibi 無頭自動化 CLI 與 CI/CD 品質閘道器（`chibi-cli`）指南

`chibi-cli` 是以純 Rust 編譯的零外部依賴單一執行檔，直接對接 `chibi-core` 確定性引擎，讓遊戲團隊能在 GitHub Actions、GitLab CI、Jenkins 或本機腳本中無需開啟圖形介面即可完成資產體檢、預算閘道、版本結構 Diff 審查、跨格式無損轉換與 9 大引擎批次打包。

---

## 一、建置單一執行檔

```bash
cargo build --manifest-path native/Cargo.toml --release -p chibi-cli
```

編譯完成後的單一執行檔位於：`native/target/release/chibi-cli`（Windows 為 `chibi-cli.exe`）。

---

## 二、七大核心子命令

| 子命令 | 用途 | 常用範例 |
| :--- | :--- | :--- |
| **`health`** | 10 項健康體檢與 CI 品質閘道（發現 Error 退碼 `2`） | `chibi-cli health hero.zip --fail-on-error --json` |
| **`export`** | 單檔或整資料夾批次匯出 9 大引擎包（支援 `--normal-map`、`--lod 0,1,2` 與 `--spine-version 4.3`） | `chibi-cli export assets/rigs/ --engine spine,unity,phaser --normal-map --lod 0,1,2 --out dist/` |
| **`review`** | 產出單檔離線 `review.html`（含 LOD 效能節省表）並執行 VRAM / 骨骼 / 頂點 / 權重預算檢查（超標退碼 `3`） | `chibi-cli review hero.zip --out review.html --max-vram-mb 16 --max-bones 64 --max-weights 4` |
| **`media`** | 無頭渲染透明 APNG / GIF89a / 統一錨點精靈表 | `chibi-cli media hero.zip --anim idle --format apng --out idle.png --fps 24` |
| **`convert`** | 將 Spine `.skel`/`.json`/`.zip`、DragonBones 5.x `.zip`/`*_ske.json` 或 PSD 轉為標準 Chibi `.zip` | `chibi-cli convert legacy_db.zip --out hero.chibi.zip` |
| **`diff`** | 比對兩版 `.zip` 之骨骼、插槽、網格、約束與動畫異動，輸出 PR 審查用 Markdown / JSON | `chibi-cli diff main_hero.zip pr_hero.zip --format markdown --out diff.md` |
| **`lipsync`** | 無頭純 DSP 共振峰分析 `.wav` 配音並自動烘焙 6 態口型關鍵幀、重音點頭與 `viseme` 事件 | `chibi-cli lipsync hero.zip --audio voice.wav --anim talk_01 --out hero_talk.zip` |

---

## 三、GitHub Actions CI/CD 品質閘道範本

```yaml
name: Chibi Rig Asset Gate
on: [pull_request]

jobs:
  rig-audit:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - name: 10 項健康體檢與資源預算閘道
        run: |
          for rig in assets/rigs/*.zip; do
            ./chibi-cli health "$rig" --fail-on-error
            ./chibi-cli review "$rig" \
              --out "artifacts/$(basename "$rig" .zip)-review.html" \
              --max-vram-mb 16 --max-bones 80 --max-weights 4
          done
      - name: 批次輸出遊戲引擎包
        run: ./chibi-cli export assets/rigs/ --engine spine,unity,godot --out dist/engines/
```
