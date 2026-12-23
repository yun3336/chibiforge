Unity 导入
==========
1. 把本文件夹拖进 Assets（例如 Assets/Chibi）。
2. 等 Unity 导入 character.png（多页时还有 character_2.png 等；都会设为可读大图，不要压成 2048）。裁过透明边的图由播放器按原尺寸摆放。
3. 选中 ChibiData.json，菜单 Assets → Chibi → 从 JSON 生成播放器。
4. 把生成的 Chibi.prefab 拖进场景。2D 项目请用正交相机。

默认开自家求解（ownRuntime）：按 JSON 播动画、叠 Mix、解 IK / 路径 / 变换、跑物理和粒子。SetState("idle", mixSec) 读过渡秒。
同目录还有 character.atlas / character_ske.json / character_tex.json。
有多骨权重的槽建成 Mesh，每帧 CPU 蒙皮。关粒子：fxOn = false。

也可自己建空物体，挂 ChibiPlayer.cs，指定 ChibiData.json 和 character.png。

冻结 API（chibi-engine v=1，网页 / Godot / Unity 同一套）
  Play("walk")                 Godot/网页：play_anim
  SetOutfit("sailor")          只改插槽附件和显隐，不改骨骼动画；换头发用 SetOutfit("hair_alt")
  SetSkin("角色名")             换皮肤；角色自己的插槽显隐（chibi.characterVis）和脸部位置大小（chibi.characterLayout）一起换，回 default 恢复项目原值
  SetSlotVisible(id, on)
  SetSlotImage(id, url)        只换这一槽贴图；url 可以是图集名或本地 PNG 路径
  SetParameter(id, v) / ClearParameter(id)   参数（docs/params.md）
  SetLookTarget(本地座标) / ClearLookTarget()   视线目标，驱动 paramDrive 的转头 / 眼珠参数
  SetLipLevel(0..1) / SetBlinkLevel(0..1)   口型音量、眨眼程度（负数清除）；chibi.idle.blink 开着时自动眨眼
  SetExpr(name)
  SetState("idle", 0.15f)
  Trigger("attack")
JSON 字段 v 必须为 1。每条动画用自己的 duration，walk 不会被 idle 的帧数截掉。

代码是自写 MIT 播放器。
其它引擎可用同目录 ske/tex/png，或 chibi-engine JSON + parts/js/runtimex.js。
和编辑器 / 网页播放器（player.html?packed=1）同一套约束与 Mix；多边形裁剪和 iris 仍以网页播放器为准。
