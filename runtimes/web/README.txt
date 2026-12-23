Chibi 零依賴 Web Component 整合包（<chibi-player>）
====================================================

無須任何第三方引擎或打包工具，一行標準 HTML Custom Element 即可在網站、React、Vue、文件站或小遊戲中播放完整 2D 骨骼與網格動畫。

內含檔案：
- chibi-player.mjs  單檔零依賴 ES Module（註冊 <chibi-player> 元素並匯出 ChibiCanvasRuntime）
- demo.html         開箱即用的互動展示頁（經任意本機 HTTP 伺服器開啟即可預覽）
- chibi.json        角色骨架、多骨權重網格、約束（IK / Transform / Physics）與動畫資料
- character.png     角色貼圖圖集（若有多頁將自動附加 character_2.png 等）

最快嵌入範例：
```html
<script type="module" src="./chibi-player.mjs"></script>
<chibi-player src="./chibi.json" anim="idle" skin="default" autoplay loop interactive></chibi-player>
```

JavaScript 控制 API：
- el.play("walk", { loop: true, mix: 0.2 })  平滑跨動作過渡
- el.setSkin("summer")                        即時切換換裝皮膚
- el.trigger("attack")                        觸發狀態機轉移
- el.pause() / el.resume() / el.seek(0.5)     播放進度控制
- 監聽事件：chibi-ready、chibi-event、chibi-complete、chibi-click
