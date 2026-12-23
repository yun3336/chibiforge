/**
 * ChibiForge Vue 3 零編譯依賴互動元件封裝（ChibiVue.js）
 *
 * 用法：
 *   import { ChibiCharacter } from "./ChibiVue.js";
 *   <ChibiCharacter src="./chibi.json" anim="idle" :interactive="true" :inputs="{ speed: 0.6 }" @state-change="onState" />
 */
import { defineComponent, h, onBeforeUnmount, onMounted, ref, watch } from "vue";
import "./chibi-player.mjs";

export const ChibiCharacter = defineComponent({
  name: "ChibiCharacter",
  props: {
    src: { type: String, required: true },
    anim: { type: String, default: "" },
    skin: { type: String, default: "" },
    speed: { type: Number, default: 1 },
    loop: { type: Boolean, default: true },
    autoplay: { type: Boolean, default: true },
    interactive: { type: Boolean, default: true },
    background: { type: String, default: "transparent" },
    inputs: { type: Object, default: () => ({}) },
  },
  emits: ["ready", "event", "state-change", "interaction", "complete"],
  setup(props, { emit, expose }) {
    const elRef = ref(null);
    const listeners = [];

    function syncInputs(obj) {
      const el = elRef.value;
      if (!el || !obj || typeof el.setInput !== "function") return;
      Object.keys(obj).forEach((k) => el.setInput(k, obj[k]));
    }

    onMounted(() => {
      const el = elRef.value;
      if (!el) return;
      const bind = (ev, out) => {
        const fn = (e) => emit(out, e.detail);
        el.addEventListener(ev, fn);
        listeners.push([ev, fn]);
      };
      bind("chibi-ready", "ready");
      bind("chibi-event", "event");
      bind("chibi-state", "state-change");
      bind("chibi-interaction", "interaction");
      bind("chibi-complete", "complete");
      syncInputs(props.inputs);
    });

    onBeforeUnmount(() => {
      const el = elRef.value;
      if (!el) return;
      listeners.forEach(([ev, fn]) => el.removeEventListener(ev, fn));
    });

    watch(() => props.inputs, (v) => syncInputs(v), { deep: true });

    expose({
      fire: (name) => elRef.value?.fire?.(name),
      setInput: (k, v) => elRef.value?.setInput?.(k, v),
      play: (a, o) => elRef.value?.play?.(a, o),
    });

    return () =>
      h("chibi-player", {
        ref: elRef,
        src: props.src,
        anim: props.anim || undefined,
        skin: props.skin || undefined,
        speed: String(props.speed),
        loop: props.loop ? "" : undefined,
        autoplay: props.autoplay ? "" : undefined,
        interactive: props.interactive ? "" : undefined,
        background: props.background,
        style: "display:inline-block;width:320px;height:400px",
      });
  },
});

export default ChibiCharacter;
