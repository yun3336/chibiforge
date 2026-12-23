/**
 * ChibiForge React 18+ 零編譯依賴互動元件封裝（ChibiReact.jsx）
 *
 * 用法：
 *   import { ChibiCharacter } from "./ChibiReact.jsx";
 *   <ChibiCharacter src="./chibi.json" anim="idle" interactive inputs={{ speed: 0.6 }} onStateChange={(e) => console.log(e)} />
 */
import React, { useEffect, useRef } from "react";
import "./chibi-player.mjs";

export function ChibiCharacter({
  src,
  anim,
  skin,
  speed = 1,
  loop = true,
  autoplay = true,
  interactive = true,
  background = "transparent",
  inputs,
  className,
  style,
  onReady,
  onEvent,
  onStateChange,
  onInteraction,
  onComplete,
}) {
  const ref = useRef(null);

  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    const hReady = (e) => onReady && onReady(e.detail);
    const hEvent = (e) => onEvent && onEvent(e.detail);
    const hState = (e) => onStateChange && onStateChange(e.detail);
    const hInter = (e) => onInteraction && onInteraction(e.detail);
    const hDone = (e) => onComplete && onComplete(e.detail);
    el.addEventListener("chibi-ready", hReady);
    el.addEventListener("chibi-event", hEvent);
    el.addEventListener("chibi-state", hState);
    el.addEventListener("chibi-interaction", hInter);
    el.addEventListener("chibi-complete", hDone);
    return () => {
      el.removeEventListener("chibi-ready", hReady);
      el.removeEventListener("chibi-event", hEvent);
      el.removeEventListener("chibi-state", hState);
      el.removeEventListener("chibi-interaction", hInter);
      el.removeEventListener("chibi-complete", hDone);
    };
  }, [onReady, onEvent, onStateChange, onInteraction, onComplete]);

  useEffect(() => {
    const el = ref.current;
    if (!el || !inputs || typeof el.setInput !== "function") return;
    Object.keys(inputs).forEach((k) => el.setInput(k, inputs[k]));
  }, [inputs]);

  return React.createElement("chibi-player", {
    ref,
    src,
    anim,
    skin,
    speed: String(speed),
    loop: loop ? "" : undefined,
    autoplay: autoplay ? "" : undefined,
    interactive: interactive ? "" : undefined,
    background,
    className,
    style: { display: "inline-block", width: 320, height: 400, ...style },
  });
}

export default ChibiCharacter;
