"use strict";

// Schermata TV: crea la stanza, mostra QR e giocatori, poi tabellone, ruota e punteggi.

const $ = (id) => document.getElementById(id);
const euro = (n) => `${(n ?? 0).toLocaleString("it-IT", { useGrouping: "always" })} €`;

const LOSS_TEXT = {
  WrongConsonant: "Lettera non presente",
  RepeatedConsonant: "Lettera già chiamata",
  WrongVowel: "Vocale non presente",
  WrongSolution: "Soluzione sbagliata",
  Pass: "Passa!",
  Bankrupt: "Bancarotta!",
};

// Un colore per ogni valore: lo stesso importo si riconosce ovunque sia. 2.000 è arcobaleno per non confondersi con 200
const WEDGE_COLORS = {
  100: "#3f88c5", 200: "#8e44ad", 300: "#f3722c", 400: "#2a9d8f", 500: "#2f4fc4", 600: "#d63384",
  800: "#5b9a2f", 1000: "#8d5524",
};
const RAINBOW = ["#e01e37", "#f3722c", "#f4c542", "#43aa4b", "#1d9bd1", "#3d4fd1", "#9b3fc4"];

// Un colore per posto; l'animale lo sceglie il giocatore
const PLAYER_COLORS = ["#f3722c", "#1d9bd1", "#5bbf3a", "#d63384", "#9b5de5", "#e0a100", "#16a596", "#e0444f"];

let state = null;
let lastSeq = null; // null = nessuno stato ancora ricevuto
let wheelKey = null; // spicchi disegnati: cambiano quando il Jolly viene vinto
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
  renderTriplete(s);

  if (inLobby) {
    if (previous?.phase === "Lobby" && s.players.length > previous.players.length) sound.play("join");
    return renderLobby(s);
  }
  if (over) {
    if (previous && previous.phase !== "GameOver") sound.play("victory");
    return renderOver(s);
  }

  $("round").textContent = isFinal(s) ? "Round finale"
    : inTriplete(s) ? `Triplete · frase ${s.manche.number} di 3`
    : s.totalRounds ? `Round ${s.round} di ${s.totalRounds}` : `Round ${s.round}`;
  $("category").textContent = s.category ?? "";
  updateWheel(s.wheel);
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
    li.textContent = `${p.avatar} ${p.name}` + (p.host ? (p.plays ? " (conduttore)" : " (conduttore, non gioca)") : "") + (p.local ? " 📱 condiviso" : "");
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

function buildScore(p, seat) {
  const li = document.createElement("li");
  li.dataset.id = p.id;
  li.style.setProperty("--player", PLAYER_COLORS[seat % PLAYER_COLORS.length]);
  li.innerHTML = `
    <div class="turn-tag">Tocca a te!</div>
    <div class="avatar">${p.avatar}</div>
    <div class="info">
      <div class="name"></div>
      <div class="money"></div>
      <div class="total">🐷 <span></span></div>
    </div>
    <div class="jolly-card">🃏<small>JOLLY</small></div>`;
  li.querySelector(".name").textContent = p.name;
  li.querySelector(".money").textContent = euro(p.roundMoney);
  li.money = p.roundMoney;
  li.total = p.total;
  return li;
}

function renderScores(s) {
  const list = $("scores");
  const players = s.players.map((p, seat) => ({ p, seat })).filter(({ p }) => p.plays);

  // I riquadri restano gli stessi per tutta la partita: così le animazioni non ripartono a ogni messaggio
  if ([...list.children].map((li) => li.dataset.id).join() !== players.map(({ p }) => p.id).join()) {
    list.replaceChildren(...players.map(({ p, seat }) => buildScore(p, seat)));
    list.classList.toggle("many", players.length > 5);
  }

  players.forEach(({ p }, i) => {
    const li = list.children[i];
    li.classList.toggle("current", p.id === s.currentId && s.phase !== "RoundOver" && s.phase !== "FinalOver");
    li.classList.toggle("offline", !p.online);
    li.classList.toggle("locked", inTriplete(s) && s.manche.lockedOut.includes(p.id));
    li.classList.toggle("has-jolly", p.jolly);
    li.querySelector(".total span").textContent = euro(p.total);
    const banked = p.total - li.total; // round vinto: i soldi passano nel salvadanaio, non si perdono
    li.total = p.total;
    if (p.roundMoney !== li.money || banked > 0) animateMoney(li, p.roundMoney, banked);
  });
}

/** Il montepremi sale o scende contando, con la differenza che vola via. */
function animateMoney(li, to, banked) {
  const from = li.money;
  li.money = to;
  const el = li.querySelector(".money");

  li.querySelector(".delta")?.remove();
  const delta = document.createElement("div");
  delta.className = `delta ${banked > 0 || to > from ? "up" : "down"}`;
  delta.textContent = banked > 0 ? `+${euro(banked)} 🐷` : `${to > from ? "+" : "−"}${euro(Math.abs(to - from))}`;
  delta.onanimationend = () => delta.remove();
  li.append(delta);

  const start = performance.now();
  const step = (now) => {
    if (li.money !== to) return; // è già partito un altro conteggio
    const t = Math.min(1, Math.max(0, now - start) / 700);
    el.textContent = euro(t === 1 ? to : Math.round((from + (to - from) * t) / 50) * 50);
    if (t < 1) requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
}

const isFinal = (s) => ["FinalLetters", "FinalSolve", "FinalOver"].includes(s.phase);

function renderFinal(s) {
  clearInterval(countdownTimer);
  const final = isFinal(s);
  $("final-panel").hidden = !final;
  $("wheel-wrap").hidden = final;
  if (!final) return;

  const finalist = s.players.find((p) => p.id === s.currentId);
  $("final-name").textContent = finalist ? `${finalist.avatar} ${finalist.name}` : "";
  $("final-prize").textContent = `Premio ${euro(s.finalPrize)}`;

  startCountdown($("countdown"), s.phase === "FinalSolve" ? s.finalMsLeft : null);
}

/** Conto alla rovescia sul pannello; null = nessuno. Solo grafica: la scadenza vera la decide il server. */
function startCountdown(el, msLeft) {
  clearInterval(countdownTimer);
  if (msLeft === null) {
    el.textContent = "";
    lastBeep = null;
    return;
  }
  const end = performance.now() + msLeft;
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

const inTriplete = (s) => s.phase.startsWith("Triplete");

function renderTriplete(s) {
  // Dopo la terza frase il pannello resta, con i vincitori, finché il conduttore non va avanti
  const visible = !!s.manche && (inTriplete(s) || s.phase === "RoundOver");
  $("triplete-panel").hidden = !visible;
  if (!visible) return;
  $("wheel-wrap").hidden = true;

  $("manches").replaceChildren(...[0, 1, 2].map((i) => {
    const li = document.createElement("li");
    const done = i < s.manche.winners.length;
    const winner = s.players.find((p) => p.id === s.manche.winners[i]);
    li.textContent = winner ? winner.avatar : done ? "✖" : i + 1;
    li.className = winner ? "won" : done ? "lost" : i === s.manche.number - 1 ? "now" : "";
    return li;
  }));

  const booked = s.phase === "TripleteAnswer" ? s.players.find((p) => p.id === s.currentId) : null;
  $("triplete-name").textContent = booked ? `${booked.avatar} ${booked.name}`
    : s.phase === "TripleteReveal" ? "Prenotatevi!" : "";
  $("triplete-prize").textContent = `${euro(s.manche.prize)} a frase · ${euro(s.manche.sweepPrize)} con tre su tre`;
  startCountdown($("triplete-count"), s.manche.answerMsLeft);
}

function renderOver(s) {
  $("round").textContent = "";
  const leaders = s.players.filter((p) => (s.leaders ?? []).includes(p.id));
  $("winner").textContent = leaders.map((p) => `${p.avatar} ${p.name}`).join(" e ");
  const ranking = s.players.filter((p) => p.plays).sort((a, b) => b.total - a.total);
  $("final").replaceChildren(...ranking.map((p) => {
    const li = document.createElement("li");
    li.textContent = `${p.avatar} ${p.name}: ${euro(p.total)}`;
    return li;
  }));
}

// ---------- Ruota ----------

function updateWheel(wedges) {
  const labels = wedges.map((w) => w.label);
  const key = labels.join();
  if (key === wheelKey) return;
  const before = wheelKey?.split(",");
  wheelKey = key;
  buildWheel(wedges);
  // Lo spicchio sostituito (il Jolly appena vinto o tornato in palio) si fa notare
  if (before) labels.forEach((l, i) => { if (l !== before[i]) $("wheel").querySelectorAll(".slice")[i].classList.add("swapped"); });
}

/**
 * Il carattere più grande con cui le scritte restano dentro lo spicchio. Partono dal bordo e vanno verso il centro,
 * dove lo spicchio si stringe: conta la larghezza alla fine della scritta. Misurato sul carattere davvero in uso.
 */
const LABEL_START = 93; // distanza dal centro a cui inizia la scritta
const LABEL_MARGIN = 2.2; // spazio libero sopra e sotto

function fitLabels(labels, half) {
  const ctx = document.createElement("canvas").getContext("2d");
  ctx.font = `700 100px ${getComputedStyle(document.body).fontFamily}`;
  let size = Infinity, cap = 0;
  for (const label of labels) {
    const m = ctx.measureText(label);
    const height = m.actualBoundingBoxAscent / 100, width = m.width / 100;
    size = Math.min(size, (2 * LABEL_START * Math.tan(half) - 2 * LABEL_MARGIN) / (height + 2 * width * Math.tan(half)));
    cap = Math.max(cap, height);
  }
  return { size, cap };
}

function buildWheel(wedges) {
  const slice = 360 / wedges.length;
  const r = 100;
  // Lo spicchio si disegna in alto, a cavallo dell'asse verticale, e poi si ruota al suo posto
  const half = (slice / 2) * (Math.PI / 180);
  const x = (r * Math.sin(half)).toFixed(2), y = (-r * Math.cos(half)).toFixed(2);
  const path = `M0 0 L${-x} ${y} A${r} ${r} 0 0 1 ${x} ${y} Z`;

  const stops = RAINBOW.flatMap((color, i) => [i, i + 1].map((k) => `<stop offset="${(k / RAINBOW.length).toFixed(3)}" stop-color="${color}"/>`));
  const parts = [`<defs>
    <linearGradient id="rainbow" gradientUnits="userSpaceOnUse" x1="0" y1="-100" x2="0" y2="-20">${stops.join("")}</linearGradient>
    <radialGradient id="shine" gradientUnits="userSpaceOnUse" cx="0" cy="0" r="100">
      <stop offset="0.15" stop-color="#000" stop-opacity="0.35"/><stop offset="0.6" stop-color="#000" stop-opacity="0"/><stop offset="1" stop-color="#fff" stop-opacity="0.18"/>
    </radialGradient>
  </defs>
  <circle r="104" fill="none" stroke="#b8860b" stroke-width="9"/>`];

  const labelOf = (w) => w.kind === "Money" ? w.label.replace(" €", "") : w.label;
  // Gli importi con le stesse cifre hanno la stessa grandezza
  const groupOf = (w) => w.kind === "Money" ? labelOf(w).length : w.kind;
  const fits = new Map();
  for (const group of new Set(wedges.map(groupOf))) {
    fits.set(group, fitLabels(wedges.filter((w) => groupOf(w) === group).map(labelOf), half));
  }

  wedges.forEach((w, i) => {
    const fill = w.kind === "Bankrupt" ? "#111" : w.kind === "Pass" ? "#f2f2f2" : w.kind === "Jolly" ? "#f4c542" : w.top ? "url(#rainbow)" : WEDGE_COLORS[w.value] ?? "#457b9d";
    const label = labelOf(w);
    const { size, cap } = fits.get(groupOf(w));
    // La scritta parte dal bordo, dove lo spicchio è più largo, e va verso il centro
    parts.push(`<g class="slice ${w.kind.toLowerCase()}" transform="rotate(${(i + 0.5) * slice})">
      <path d="${path}" fill="${fill}" stroke="#0c1530" stroke-width="0.8"/>
      <text transform="translate(0 ${-LABEL_START}) rotate(90)" y="${(size * cap / 2).toFixed(2)}" font-size="${size.toFixed(2)}">${label}</text>
    </g>`);
  });

  parts.push(`<circle r="100" fill="url(#shine)" pointer-events="none"/>`);
  for (let i = 0; i < wedges.length; i++) {
    const a = i * slice * (Math.PI / 180);
    parts.push(`<circle class="bulb" cx="${(104 * Math.sin(a)).toFixed(2)}" cy="${(-104 * Math.cos(a)).toFixed(2)}" r="2"/>`);
  }
  parts.push(`<circle r="15" fill="#0c1530" stroke="#f4c542" stroke-width="3"/><text class="hub" text-anchor="middle" dominant-baseline="central" font-size="15">★</text>`);
  $("wheel").innerHTML = parts.join("");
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
    case "final":
    case "manche": return sound.play("final");
    case "tile": return sound.play("tick");
    case "book": return sound.play("join");
    case "bookLost": return sound.play("wrong");
    case "mancheLost": return sound.play("timeUp");
    case "mancheWon": return sound.play(d.sweep ? "victory" : "solved");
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
      else if (d.jolly) {
        msg.textContent = `${playerName(d.player)} vince il Jolly!`;
        wedge.textContent = ""; // lo spicchio sotto la freccia ora vale soldi
      }
      else if (d.earned > 0) msg.textContent = `${d.letter} × ${d.found} = ${euro(d.earned)}`;
      else msg.textContent = `${d.letter} × ${d.found}`;
      break;
    case "wrong":
      msg.textContent = `${playerName(d.player)}: soluzione sbagliata`;
      break;
    case "jolly":
      msg.textContent = d.used ? `${playerName(d.player)} usa il Jolly!` : `Tocca a ${playerName(s.currentId)}`;
      break;
    case "manche":
      msg.textContent = `Frase ${d.number}: chi la sa si prenoti!`;
      wedge.textContent = "";
      break;
    case "tile":
      break;
    case "book":
      msg.textContent = `${playerName(d.player)} ha prenotato: qual è la frase?`;
      break;
    case "bookLost":
      msg.textContent = `${playerName(d.player)}: ${d.reason}` + (d.over ? ". Nessuno la indovina!" : ". Si continua!");
      break;
    case "mancheLost":
      msg.textContent = "Tabellone completo: nessuno la indovina!";
      break;
    case "mancheWon":
      msg.textContent = d.sweep ? `TRIPLETTA di ${playerName(d.player)}! ${euro(s.manche.sweepPrize)} in tutto`
        : `${playerName(d.player)} indovina! +${euro(d.earned)}`;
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
