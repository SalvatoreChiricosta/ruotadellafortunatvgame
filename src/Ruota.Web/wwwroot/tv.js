"use strict";

// Schermata TV: crea la stanza, mostra QR e giocatori, poi tabellone, ruota e punteggi.

const $ = (id) => document.getElementById(id);
const euro = (n) => `${(n ?? 0).toLocaleString("it-IT")} €`;

const LOSS_TEXT = {
  WrongConsonant: "Lettera non presente",
  RepeatedConsonant: "Lettera già chiamata",
  WrongVowel: "Vocale non presente",
  WrongSolution: "Soluzione sbagliata",
  Pass: "Passa!",
  Bankrupt: "Bancarotta!",
};

const WEDGE_COLORS = ["#e63946", "#f4a261", "#2a9d8f", "#457b9d", "#8e44ad", "#e9c46a", "#43aa8b", "#f3722c"];

let state = null;
let lastSeq = null; // null = nessuno stato ancora ricevuto
let wheelBuilt = false;
let rotation = 0;
let previousBoard = "";
let countdownTimer = null;
let lastBeep = null; // ultimo secondo del conto alla rovescia già suonato

// ---------- Stanza ----------

async function getRoom() {
  const params = new URLSearchParams(location.search);
  const existing = params.get("c");
  if (existing) return existing;

  const res = await fetch("/api/rooms", { method: "POST" });
  const room = await res.json();
  history.replaceState(null, "", `/tv?c=${room.code}`);
  return room.code;
}

function connect(code) {
  const scheme = location.protocol === "https:" ? "wss" : "ws";
  const socket = new WebSocket(`${scheme}://${location.host}/ws?c=${code}&role=tv`);

  socket.onopen = () => { $("offline").hidden = true; };
  socket.onmessage = (e) => {
    const msg = JSON.parse(e.data);
    if (msg.t === "state") render(msg);
  };
  socket.onclose = (e) => {
    if (e.code === 4001) {
      // Stanza scaduta (server riavviato): se ne crea una nuova
      history.replaceState(null, "", "/tv");
      start();
      return;
    }
    $("offline").hidden = false;
    setTimeout(() => connect(code), 2000);
  };
}

// ---------- Disegno ----------

function render(s) {
  const previous = state;
  state = s;
  document.title = s.title;
  $("title").textContent = s.title;

  const inLobby = s.phase === "Lobby";
  const over = s.phase === "GameOver";
  $("lobby").hidden = !inLobby;
  $("game").hidden = inLobby || over;
  $("over").hidden = !over;
  renderFinal(s);

  if (inLobby) {
    if (previous?.phase === "Lobby" && s.players.length > previous.players.length) sound.play("join");
    return renderLobby(s);
  }
  if (over) {
    if (previous && previous.phase !== "GameOver") sound.play("victory");
    return renderOver(s);
  }

  $("round").textContent = isFinal(s) ? "Round finale"
    : s.totalRounds ? `Round ${s.round} di ${s.totalRounds}` : `Round ${s.round}`;
  $("category").textContent = s.category ?? "";
  if (!wheelBuilt) buildWheel(s.wheel);
  renderBoard(s);
  renderScores(s);
  handleEvent(s);
}

function renderLobby(s) {
  $("round").textContent = "";
  $("code").textContent = s.code;
  $("qr").src = `/api/rooms/${s.code}/qr.svg`;
  $("join-url").textContent = `Da un PC: apri ${location.host} e scrivi il codice`;

  const list = $("lobby-list");
  list.replaceChildren(...s.players.map((p) => {
    const li = document.createElement("li");
    li.textContent = p.name + (p.host ? (p.plays ? " (conduttore)" : " (conduttore, non gioca)") : "") + (p.local ? " 📱 condiviso" : "");
    return li;
  }));
  lastSeq = s.event?.seq ?? 0;
  previousBoard = "";
}

function renderBoard(s) {
  // Griglia 4 × 14: le righe 0 e 3 hanno 12 caselle (colonne 1–12)
  const cells = [];
  for (let row = 0; row < 4; row++) {
    for (let col = 0; col < 14; col++) {
      const outside = (row === 0 || row === 3) && (col === 0 || col === 13);
      cells.push({ kind: outside ? "off" : "empty", ch: "" });
    }
  }

  for (const line of s.board ?? []) {
    [...line.text].forEach((ch, i) => {
      const cell = cells[line.row * 14 + line.col + i];
      if (ch === " ") return;
      if (ch === "_") { cell.kind = "hidden"; return; }
      cell.kind = "shown";
      cell.ch = ch;
    });
  }

  const key = cells.map((c) => c.ch || c.kind[0]).join("");
  const before = previousBoard;
  previousBoard = key;

  $("board").replaceChildren(...cells.map((c, i) => {
    const div = document.createElement("div");
    div.className = `cell ${c.kind}`;
    div.textContent = c.ch;
    // Le lettere appena scoperte lampeggiano
    if (c.kind === "shown" && before && before[i] !== c.ch) div.classList.add("flash");
    return div;
  }));
}

function renderScores(s) {
  $("scores").replaceChildren(...s.players.filter((p) => p.plays).map((p) => {
    const li = document.createElement("li");
    if (p.id === s.currentId) li.classList.add("current");
    if (!p.online) li.classList.add("offline");
    const jolly = p.jolly > 0 ? ` · ${"🃏".repeat(p.jolly)}` : "";
    li.innerHTML = `<div class="name"></div><div class="money">${euro(p.roundMoney)}</div><div class="total">Salvadanaio ${euro(p.total)}${jolly}</div>`;
    li.querySelector(".name").textContent = p.name;
    return li;
  }));
}

const isFinal = (s) => ["FinalLetters", "FinalSolve", "FinalOver"].includes(s.phase);

function renderFinal(s) {
  clearInterval(countdownTimer);
  const final = isFinal(s);
  $("final-panel").hidden = !final;
  $("wheel-wrap").hidden = final;
  if (!final) return;

  $("final-name").textContent = s.players.find((p) => p.id === s.currentId)?.name ?? "";
  $("final-prize").textContent = `Premio ${euro(s.finalPrize)}`;

  const el = $("countdown");
  if (s.phase !== "FinalSolve") {
    el.textContent = "";
    lastBeep = null;
    return;
  }
  // Solo grafica: la scadenza vera la decide il server
  const end = performance.now() + s.finalMsLeft;
  const tick = () => {
    const seconds = Math.max(0, Math.ceil((end - performance.now()) / 1000));
    el.textContent = seconds;
    el.classList.toggle("hurry", seconds <= 5);
    if (seconds > 0 && seconds <= 10 && seconds !== lastBeep) {
      lastBeep = seconds;
      sound.play("tick", seconds <= 5);
    }
  };
  tick();
  countdownTimer = setInterval(tick, 200);
}

function renderOver(s) {
  $("round").textContent = "";
  const leaders = s.players.filter((p) => (s.leaders ?? []).includes(p.id));
  $("winner").textContent = leaders.map((p) => p.name).join(" e ");
  const ranking = s.players.filter((p) => p.plays).sort((a, b) => b.total - a.total);
  $("final").replaceChildren(...ranking.map((p) => {
    const li = document.createElement("li");
    li.textContent = `${p.name}: ${euro(p.total)}`;
    return li;
  }));
}

// ---------- Ruota ----------

function buildWheel(wedges) {
  const svg = $("wheel");
  const n = wedges.length;
  const r = 100;
  const parts = [];

  wedges.forEach((w, i) => {
    // Spicchio i: da i·360/n a (i+1)·360/n gradi, 0° in alto, senso orario
    const a0 = ((i / n) * 2 * Math.PI) - Math.PI / 2;
    const a1 = (((i + 1) / n) * 2 * Math.PI) - Math.PI / 2;
    const x0 = r * Math.cos(a0), y0 = r * Math.sin(a0);
    const x1 = r * Math.cos(a1), y1 = r * Math.sin(a1);
    const fill = w.kind === "Bankrupt" ? "#111" : w.kind === "Pass" ? "#f2f2f2" : w.kind === "Jolly" ? "#d4af37" : WEDGE_COLORS[i % WEDGE_COLORS.length];
    const textFill = w.kind === "Pass" ? "#111" : "#fff";
    const mid = (i + 0.5) * (360 / n);
    const label = w.kind === "Money" ? String(w.value) : w.label;
    parts.push(
      `<path d="M0 0 L${x0.toFixed(2)} ${y0.toFixed(2)} A${r} ${r} 0 0 1 ${x1.toFixed(2)} ${y1.toFixed(2)} Z" fill="${fill}" stroke="#0c1530" stroke-width="0.8"/>`,
      `<text transform="rotate(${mid}) translate(0 -58) rotate(90)" text-anchor="middle" dominant-baseline="middle" fill="${textFill}" font-size="${label.length > 6 ? 5.5 : 7.5}">${label}</text>`,
    );
  });

  parts.push(`<circle r="16" fill="#0c1530" stroke="#f4c542" stroke-width="2"/>`);
  svg.innerHTML = parts.join("");
  wheelBuilt = true;
}

function spinTo(index, count) {
  // Porta il centro dello spicchio sotto il puntatore, dopo qualche giro completo
  const slice = 360 / count;
  const center = (index + 0.5) * slice;
  const target = (360 - center) % 360;
  const current = ((rotation % 360) + 360) % 360;
  const delta = 5 * 360 + ((target - current + 360) % 360);
  sound.play("spin", wheelTicks(rotation, delta, slice));
  rotation += delta;
  $("wheel").style.transform = `rotate(${rotation}deg)`;
}

// ---------- Eventi (animazioni, messaggi e suoni) ----------

function playEvent(d) {
  switch (d.kind) {
    case "start":
    case "round": return sound.play("start");
    case "wedge":
      return sound.play(d.loss === "Bankrupt" ? "bankrupt" : d.loss === "Pass" ? "pass" : d.label === "JOLLY" ? "jolly" : "money");
    case "letter":
      if (d.loss !== "None") return sound.play("wrong");
      return d.jolly ? sound.play("jolly") : sound.play("letters", d.found);
    case "wrong":
    case "finalWrong": return sound.play("wrong");
    case "jolly": return sound.play(d.used ? "jolly" : "pass");
    case "skip": return sound.play("pass");
    case "solved": return sound.play("solved");
    case "final": return sound.play("final");
    case "finalLetters": return d.found > 0 ? sound.play("letters", d.found) : sound.play("wrong");
    case "finalWon": return sound.play("victory");
    case "finalLost": return sound.play("timeUp");
  }
}

function playerName(id) {
  return state.players.find((p) => p.id === id)?.name ?? "";
}

function handleEvent(s) {
  const ev = s.event;
  if (!ev || ev.seq === lastSeq) return;
  const first = lastSeq === null;
  lastSeq = ev.seq;
  if (first) return; // TV aperta a partita in corso: niente animazioni arretrate

  const d = ev.data;
  playEvent(d);
  const msg = $("message");
  const wedge = $("wedge");

  switch (d.kind) {
    case "start":
    case "round":
      msg.textContent = `Tocca a ${playerName(s.currentId)}`;
      wedge.textContent = "";
      break;
    case "spin":
      wedge.textContent = "";
      msg.textContent = `${playerName(d.player)} gira la ruota…`;
      spinTo(d.index, s.wheel.length);
      break;
    case "wedge":
      // Inviato dal server quando la ruota si è fermata
      wedge.textContent = d.label;
      msg.textContent = LOSS_TEXT[d.loss] ?? `${playerName(d.player)}: scegli una consonante`;
      break;
    case "skip":
      wedge.textContent = "";
      msg.textContent = `Turno di ${playerName(d.player)} saltato: tocca a ${playerName(s.currentId)}`;
      break;
    case "letter":
      if (d.loss !== "None") msg.textContent = `${d.letter}: ${LOSS_TEXT[d.loss]}`;
      else if (d.jolly) msg.textContent = `${d.letter} × ${d.found}: vinto il Jolly!`;
      else if (d.earned > 0) msg.textContent = `${d.letter} × ${d.found} = ${euro(d.earned)}`;
      else msg.textContent = `${d.letter} × ${d.found}`;
      break;
    case "wrong":
      msg.textContent = `${playerName(d.player)}: soluzione sbagliata`;
      break;
    case "jolly":
      msg.textContent = d.used ? `${playerName(d.player)} usa il Jolly!` : `Tocca a ${playerName(s.currentId)}`;
      break;
    case "final":
      msg.textContent = `${playerName(d.player)} sceglie 3 consonanti e 1 vocale`;
      break;
    case "finalLetters":
      msg.textContent = d.found > 0 ? `${d.found} caselle scoperte: qual è la frase?` : "Nessuna lettera in più: qual è la frase?";
      break;
    case "finalWrong":
      msg.textContent = "Soluzione sbagliata, riprova!";
      break;
    case "finalWon":
      msg.textContent = `${playerName(d.player)} vince il round finale! +${euro(d.earned)}`;
      break;
    case "finalLost":
      msg.textContent = "Tempo scaduto!";
      break;
    case "solved":
      msg.textContent = `${playerName(d.player)} risolve! +${euro(d.earned)}`;
      wedge.textContent = "";
      break;
  }
}

async function start() {
  const code = await getRoom();
  connect(code);
}

start();
