import { _decorator, Component, sp } from "cc";
const { ccclass, property, requireComponent } = _decorator;

/**
 * Chibi Cocos Creator 3.8+ 角色動畫控制組件
 * 搭配同目錄匯出的通用 Spine 4.2 資產（character.json + character.atlas）使用。
 */
@ccclass("ChibiSpineActor")
@requireComponent(sp.Skeleton)
export class ChibiSpineActor extends Component {
  @property({ tooltip: "啟動時自動播放的動作名稱" })
  public defaultAnimation: string = "idle";

  @property({ tooltip: "啟動時套用的造型皮膚名稱" })
  public defaultSkin: string = "default";

  @property({ tooltip: "跨動作預設混合過渡秒數" })
  public defaultMix: number = 0.15;

  private _ske: sp.Skeleton | null = null;
  private _lastAnim: string = "";

  protected onLoad(): void {
    this._ske = this.getComponent(sp.Skeleton);
    if (!this._ske) return;
    if (this.defaultSkin) {
      try {
        this._ske.setSkin(this.defaultSkin);
      } catch {
        // 若皮膚不存在則維持預設
      }
    }
    if (this.defaultAnimation) {
      this.play(this.defaultAnimation, true, 0);
    }
  }

  /**
   * 播放指定動畫並自動設定與前一個動作的交叉混合時間
   */
  public play(animName: string, loop: boolean = true, mixDuration: number = this.defaultMix, trackIndex: number = 0): void {
    if (!this._ske || !animName) return;
    if (this._lastAnim && this._lastAnim !== animName && mixDuration > 0 && trackIndex === 0) {
      this._ske.setMix(this._lastAnim, animName, mixDuration);
    }
    this._ske.setAnimation(trackIndex, animName, loop);
    if (trackIndex === 0) {
      this._lastAnim = animName;
    }
  }

  /**
   * 疊加次要軌道動畫（例如邊走路邊揮手或眨眼表情）
   */
  public playOverlay(animName: string, trackIndex: number = 1, loop: boolean = false, alpha: number = 1.0): void {
    if (!this._ske || !animName) return;
    const entry = this._ske.setAnimation(trackIndex, animName, loop);
    if (entry) {
      entry.alpha = Math.max(0, Math.min(1, alpha));
    }
  }

  /**
   * 切換角色換裝皮膚
   */
  public setOutfitSkin(skinName: string): void {
    if (!this._ske || !skinName) return;
    this._ske.setSkin(skinName);
    this._ske.setSlotsToSetupPose();
  }

  /**
   * 註冊動畫事件監聽（如腳步聲、特效觸發幀）
   */
  public onFrameEvent(callback: (eventName: string, intVal: number, floatVal: number, strVal: string) => void): void {
    if (!this._ske) return;
    this._ske.setEventListener((_trackEntry, ev) => {
      const data = ev as unknown as { data?: { name?: string }; intValue?: number; floatValue?: number; stringValue?: string };
      callback(
        data?.data?.name || "",
        data?.intValue ?? 0,
        data?.floatValue ?? 0,
        data?.stringValue || ""
      );
    });
  }
}
