Godot 4 导入
============
1. 把本文件夹放到 Godot 项目里，并改名为 chibi（路径需为 res://chibi/）。
2. 打开 chibi.tscn。AnimationPlayer 会自动播默认动画。
3. 贴图是 character.png 图集；放不下时还有 character_2.png 等多页（每页大小按导出设置）。透明边会裁掉（网格用的图除外），chibi.tscn 和 chibi_runtime.gd 自动补回原尺寸。同目录还有 character.atlas / character_ske.json / character_tex.json。
4. 默认开自家求解：动画、Mix、IK、路径、变换、物理、粒子写在 chibi_runtime.gd，不依赖官方插件。可关 own_runtime 退回 AnimationPlayer。
5. 有多骨权重或网格变形的槽是 Polygon2D。碰撞框是 Area2D（hit_*）。

冻结 API（chibi-engine v=1，网页 / Godot / Unity 同一套）
  play_anim("walk")
  set_outfit("sailor") / set_outfit("hair_alt")   只改插槽附件和显隐，不改骨骼动画
  set_skin("角色名")            换皮肤；角色自己的插槽显隐（chibi.characterVis）和脸部位置大小（chibi.characterLayout）一起换，回 default 恢复项目原值
  set_slot_visible(id, on)
  set_slot_image(id, url)       只换这一槽贴图；衣柜 ZIP 导入后的运行时入口
  set_parameter(id, v) / clear_parameter(id)   参数（docs/params.md）
  set_look_target(本地座标) / clear_look_target()   视线目标，驱动 paramDrive 的转头 / 眼珠参数
  set_lip_level(0..1) / set_blink_level(0..1)   口型音量、眨眼程度（负数清除）；chibi.idle.blink 开着时自动眨眼
  set_expr(name)
  set_state("idle", mix_sec)
  trigger("attack")
  hit_names(local_pos)
网页播放器别名：play / setOutfit / setSlotVisible / setSlotImage / setExpr / setState
Unity：Play / SetOutfit / SetSlotVisible / SetSlotImage / SetExpr / SetState / Trigger
关粒子：fx_on = false。JSON 字段 v 必须为 1。

坐标：Y 向上，旋转逆时针。路径点、粒子偏移已换成引擎坐标。
Godot 2D 画面是 Y 向下：把实例的 scale 设成 (1, -1)（或放在 scale.y = -1 的父节点下）就是正的；骨骼、网格、图片方向一致。
和编辑器 / 网页播放器（player.html?packed=1）同一套约束与 Mix；多边形裁剪和 iris 仍以网页播放器为准。
