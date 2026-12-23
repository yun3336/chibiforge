/**
 * ChibiForge 互動角色 Web Component 與執行期 TypeScript 型別宣告（chibi-player.d.ts）
 */

export type ChibiSmInputType = "bool" | "number" | "trigger";

export interface ChibiSmInputDef {
  name: string;
  type: ChibiSmInputType;
  default?: boolean | number;
}

export interface ChibiSmCondition {
  input: string;
  op: "==" | "!=" | ">" | ">=" | "<" | "<=";
  value: boolean | number;
}

export interface ChibiSmBlendPoint {
  anim: string;
  threshold: number;
}

export interface ChibiSmState {
  name: string;
  anim: string;
  loop?: boolean;
  x?: number;
  y?: number;
  blend?: {
    input: string;
    clips: ChibiSmBlendPoint[];
  };
}

export interface ChibiSmTransition {
  from: string;
  to: string;
  mix?: number;
  trigger?: string;
  onComplete?: boolean;
  conditions?: ChibiSmCondition[];
  priority?: number;
}

export interface ChibiSmInteraction {
  hitBox: string;
  event: "click" | "hover" | "down" | "up";
  action: "trigger" | "setBool" | "setNumber" | "expression";
  target: string;
  value?: boolean | number;
}

export interface ChibiStateMachine {
  default: string;
  states: ChibiSmState[];
  transitions: ChibiSmTransition[];
  inputs?: ChibiSmInputDef[];
  interactions?: ChibiSmInteraction[];
}

export interface ChibiEventPayload {
  name: string;
  frame?: number;
  int?: number;
  float?: number;
  string?: string;
}

export interface ChibiInteractionEventDetail {
  hitBox: string;
  event: "click" | "hover" | "down" | "up";
  action: string;
  target: string;
  value?: boolean | number;
}

export interface ChibiStateChangeDetail {
  from: string;
  to: string;
  anim: string;
}

export interface ChibiRuntimeOptions {
  onEvent?: (ev: ChibiEventPayload) => void;
  onComplete?: (anim: string) => void;
  onStateChange?: (detail: ChibiStateChangeDetail) => void;
  onInteraction?: (detail: ChibiInteractionEventDetail) => void;
}

export declare class ChibiCanvasRuntime {
  constructor(data: Record<string, any>, images: Record<string, HTMLImageElement | HTMLCanvasElement>, opts?: ChibiRuntimeOptions);
  anim: string;
  time: number;
  speed: number;
  loop: boolean;
  skin: string;
  getAnimations(): string[];
  getSkins(): string[];
  setSkin(name: string): void;
  resetPhysics(): void;
  play(animName: string, opts?: { loop?: boolean; mixDuration?: number; mix?: number; startTime?: number }): boolean;
  seek(sec: number): void;
  step(dtSec: number): void;
  render(ctx: CanvasRenderingContext2D, width: number, height: number, opts?: { background?: string }): void;
  trigger(triggerName: string): boolean;
  fire(triggerName: string): boolean;
  setInput(name: string, value: boolean | number): boolean;
  getInput(name: string): boolean | number | undefined;
  getInputs(): Record<string, boolean | number>;
  getStateName(): string;
  setPointerLook(nx: number, ny: number): void;
  hitTest(stageX: number, stageY: number): string[];
  dispatchInteraction(eventType: "click" | "hover" | "down" | "up", stageX: number, stageY: number): ChibiInteractionEventDetail[];
}

export declare class ChibiPlayerElement extends HTMLElement {
  play(anim?: string, opts?: { loop?: boolean; mixDuration?: number }): boolean;
  pause(): void;
  resume(): void;
  seek(sec: number): void;
  setSkin(name: string): void;
  setSpeed(speed: number): void;
  trigger(name: string): boolean;
  fire(name: string): boolean;
  setInput(name: string, value: boolean | number): boolean;
  getInput(name: string): boolean | number | undefined;
  hitTest(clientX: number, clientY: number): string[];
}

declare global {
  interface HTMLElementTagNameMap {
    "chibi-player": ChibiPlayerElement;
  }
}
