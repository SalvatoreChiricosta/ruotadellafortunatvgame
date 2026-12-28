"use strict";

// Suoni della TV, sintetizzati con la Web Audio API: nessun file audio da scaricare.

// Una nota: parte all'istante "at" e si spegne in "length" secondi.
function note(ctx, out, { freq, to = freq, at, length, type = "sine", volume = 0.3 }) {
  const osc = ctx.createOscillator();
  const gain = ctx.createGain();
  osc.type = type;
  osc.frequency.setValueAtTime(freq, at);
  if (to !== freq) osc.frequency.exponentialRampToValueAtTime(to, at + length);
  // Attacco e coda graduali: senza si sentirebbe uno scatto
  gain.gain.setValueAtTime(0.0001, at);
  gain.gain.exponentialRampToValueAtTime(volume, at + 0.01);
  gain.gain.exponentialRampToValueAtTime(0.0001, at + length);
  osc.connect(gain).connect(out);
  osc.start(at);
  osc.stop(at + length + 0.02);
}

const melody = (ctx, out, t, freqs, step, options) =>
  freqs.forEach((freq, i) => note(ctx, out, { freq, at: t + i * step, ...options }));

const chord = (ctx, out, t, freqs, options) =>
  freqs.forEach((freq) => note(ctx, out, { freq, at: t, ...options }));

const SOUNDS = {
  join: (ctx, out, t) => melody(ctx, out, t, [523, 784], 0.09, { length: 0.2, volume: 0.25 }),
  start: (ctx, out, t) => melody(ctx, out, t, [392, 523, 659], 0.12, { length: 0.3, type: "triangle" }),

  // times = istanti (in secondi) in cui il puntatore passa da uno spicchio all'altro
  spin: (ctx, out, t, times) => times.forEach((s) =>
    note(ctx, out, { freq: 1500, to: 700, at: t + s, length: 0.035, type: "square", volume: 0.1 })),

  money: (ctx, out, t) => melody(ctx, out, t, [880, 1175], 0.08, { length: 0.35, volume: 0.25 }),
  pass: (ctx, out, t) => melody(ctx, out, t, [330, 247], 0.18, { length: 0.3, type: "triangle" }),
  bankrupt: (ctx, out, t) => {
    note(ctx, out, { freq: 440, to: 55, at: t, length: 1.2, type: "sawtooth", volume: 0.25 });
    note(ctx, out, { freq: 60, at: t + 1.1, length: 0.5, volume: 0.4 });
  },
  jolly: (ctx, out, t) => melody(ctx, out, t, [784, 988, 1175, 1568, 1976], 0.07, { length: 0.4, volume: 0.2 }),

  // Un rintocco per ogni casella accesa
  letters: (ctx, out, t, count) => {
    for (let i = 0; i < Math.min(count, 10); i++) {
      note(ctx, out, { freq: 1047, at: t + i * 0.22, length: 0.5, volume: 0.25 });
      note(ctx, out, { freq: 2094, at: t + i * 0.22, length: 0.3, volume: 0.08 });
    }
  },
  wrong: (ctx, out, t) => chord(ctx, out, t, [130, 138], { length: 0.6, type: "sawtooth", volume: 0.18 }),

  solved: (ctx, out, t) => {
    melody(ctx, out, t, [523, 659, 784], 0.13, { length: 0.25, type: "triangle" });
    chord(ctx, out, t + 0.39, [523, 659, 784, 1047], { length: 1.2, type: "triangle", volume: 0.18 });
  },
  final: (ctx, out, t) => melody(ctx, out, t, [220, 262, 330, 440], 0.2, { length: 0.5, type: "triangle" }),
  tick: (ctx, out, t, hurry) => note(ctx, out, { freq: hurry ? 1100 : 750, at: t, length: 0.09, type: "triangle", volume: 0.3 }),
  timeUp: (ctx, out, t) => {
    chord(ctx, out, t, [110, 165, 233], { length: 1.6, type: "triangle", volume: 0.25 });
  },
  victory: (ctx, out, t) => {
    melody(ctx, out, t, [392, 523, 659, 784, 659, 784], 0.14, { length: 0.28, type: "triangle" });
    chord(ctx, out, t + 0.84, [523, 659, 784, 1047, 1319], { length: 2, type: "triangle", volume: 0.15 });
  },
};

const sound = (() => {
  const MUTE_KEY = "ruota.muto";
  const button = document.getElementById("sound");
  let muted = localStorage.getItem(MUTE_KEY) === "1";
  let ctx = null;
  let master = null;

  const running = () => ctx?.state === "running";

  function show() {
    button.textContent = !running() ? "🔇 Attiva i suoni" : muted ? "🔇 Muto" : "🔊 Suoni";
    button.classList.toggle("attention", !running());
  }

  function setMuted(value) {
    muted = value;
    localStorage.setItem(MUTE_KEY, value ? "1" : "0");
    if (master) master.gain.value = value ? 0 : 1;
    show();
  }

  if (window.AudioContext) {
    ctx = new AudioContext();
    master = ctx.createGain();
    master.gain.value = muted ? 0 : 1;
    master.connect(ctx.destination);
    ctx.onstatechange = show;

    // Il browser permette l'audio solo dopo un gesto: va bene un clic o un tasto qualsiasi
    const unlock = (e) => {
      if (!running() && !button.contains(e.target)) ctx.resume();
    };
    document.addEventListener("pointerdown", unlock);
    document.addEventListener("keydown", unlock);
    button.onclick = () => {
      if (running()) return setMuted(!muted);
      setMuted(false);
      ctx.resume();
    };
    show();
  } else {
    button.hidden = true;
  }

  return {
    play(name, option) {
      // Ad audio bloccato non si mette in coda niente: partirebbe tutto insieme allo sblocco
      if (running()) SOUNDS[name](ctx, master, ctx.currentTime + 0.02, option);
    },
  };
})();

// Istanti in cui la ruota, girando da "from" di "delta" gradi, cambia spicchio sotto il puntatore.
// La curva deve essere la stessa della transizione .wheel in tv.css: cubic-bezier(0.12, 0.75, 0.18, 1), 5 s.
function wheelTicks(from, delta, slice) {
  const DURATION = 5, MIN_GAP = 0.045, STEPS = 4000;
  const bezier = (s, p1, p2) => 3 * (1 - s) ** 2 * s * p1 + 3 * (1 - s) * s ** 2 * p2 + s ** 3;
  const times = [];
  let wedge = Math.floor(from / slice);

  for (let i = 1; i <= STEPS; i++) {
    const s = i / STEPS;
    const next = Math.floor((from + delta * bezier(s, 0.75, 1)) / slice);
    if (next === wedge) continue;
    wedge = next;
    const time = DURATION * bezier(s, 0.12, 0.18);
    // All'inizio gli scatti sono troppo fitti per distinguerli: se ne salta qualcuno
    if (!times.length || time - times.at(-1) >= MIN_GAP) times.push(time);
  }
  return times;
}
