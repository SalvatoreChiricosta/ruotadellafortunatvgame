"use strict";

// Controller sul telefono: ingresso, lobby (conduttore) e azioni del turno.

const $ = (id) => document.getElementById(id);
const euro = (n) => `${(n ?? 0).toLocaleString("it-IT", { useGrouping: "always" })} €`;

const CONSONANTS = "BCDFGHJKLMNPQRSTVWXYZ";
const VOWELS = "AEIOU";
const FINAL_CONSONANTS = 3;
const FINAL_VOWELS = 1;

const LOSS_TEXT = {
  WrongConsonant: "la consonante non c'è",
  RepeatedConsonant: "la consonante era già stata chiamata",
  WrongVowel: "la vocale non c'è",
  WrongSolution: "la soluzione è sbagliata",
  Pass: "è uscito PASSA",
  Bankrupt: "è uscito BANCAROTTA",
};

const code = (new URLSearchParams(location.search).get("c") || "").trim().toUpperCase();
const tokenKey = `ruota.token.${code}`;

let socket = null;
let state = null;
let panel = "choose"; // choose | vowels | solve
let retryDelay = 1000;
let justBooked = false; // appena prenotati: il cursore va da solo sulla risposta
let answerTimer = null;
let finalPick = []; // lettere selezionate per il round finale, non ancora confermate

// ---------- Collegamento ----------

function connect(name, avatar) {
  const token = localStorage.getItem(tokenKey) || "";
  const scheme = location.protocol === "https:" ? "wss" : "ws";
  const query = new URLSearchParams({ c: code, t: token, name: name || "", avatar: avatar || "" });
  socket = new WebSocket(`${scheme}://${location.host}/ws?${query}`);

  socket.onopen = () => { retryDelay = 1000; };
  socket.onmessage = (e) => {
    const msg = JSON.parse(e.data);
    if (msg.t === "state") {
      if (msg.you?.token) localStorage.setItem(tokenKey, msg.you.token);
      render(msg);
    } else if (msg.t === "error") {
      toast(msg.message);
      if (msg.fatal) { socket.onclose = null; showJoin(msg.message); }
    }
  };
  socket.onclose = (e) => {
    socket = null;
    if (e.code === 4001) return showJoin("Partita non trovata: controlla il codice sulla TV.");
    toast("Connessione persa, riprovo…");
    setTimeout(() => connect(), retryDelay);
    retryDelay = Math.min(retryDelay * 2, 8000);
  };
}

function send(message) {
  if (!socket || socket.readyState !== WebSocket.OPEN) return;
  // Il conduttore gioca anche per chi non ha il telefono
  if (state && actingForLocal()) message.as = state.currentId;
  socket.send(JSON.stringify(message));
}

function toast(text) {
  const el = $("toast");
  el.textContent = text;
  el.hidden = false;
  clearTimeout(toast.timer);
  toast.timer = setTimeout(() => { el.hidden = true; }, 3500);
}

// ---------- Ingresso ----------

function showJoin(message) {
  for (const id of ["lobby", "game"]) $(id).hidden = true;
  $("join").hidden = false;
  if (message) toast(message);
  loadAvatars();
}

let myAvatar = localStorage.getItem("ruota.avatar"); // l'ultimo usato, se è ancora libero
let avatarTimer = null;

/** Mostra gli animali e quali sono liberi; si aggiorna finché la pagina d'ingresso è aperta. */
async function loadAvatars() {
  clearTimeout(avatarTimer);
  try {
    const res = await fetch(`/api/rooms/${encodeURIComponent(code)}/avatars`);
    if (res.ok) renderAvatars(await res.json());
  } catch { /* server non raggiungibile: si riprova */ }
  if (!$("join").hidden) avatarTimer = setTimeout(loadAvatars, 3000);
}

function renderAvatars(choices) {
  const free = choices.filter((c) => c.free).map((c) => c.emoji);
  if (!free.includes(myAvatar)) myAvatar = free[Math.floor(Math.random() * free.length)] ?? null;
  const focused = document.activeElement?.dataset?.avatar;
  $("avatars").replaceChildren(...choices.map((c) => {
    const b = document.createElement("button");
    b.type = "button";
    b.textContent = c.emoji;
    b.dataset.avatar = c.emoji;
    b.disabled = !c.free;
    b.classList.toggle("picked", c.emoji === myAvatar);
    b.setAttribute("aria-pressed", c.emoji === myAvatar);
    b.onclick = () => { myAvatar = c.emoji; renderAvatars(choices); };
    return b;
  }));
  if (focused) $("avatars").querySelector(`[data-avatar="${focused}"]`)?.focus();
}

$("join-form").addEventListener("submit", (e) => {
  e.preventDefault();
  const name = $("name").value.trim();
  if (!name) return;
  localStorage.setItem("ruota.name", name);
  if (myAvatar) localStorage.setItem("ruota.avatar", myAvatar);
  clearTimeout(avatarTimer);
  $("join").hidden = true;
  connect(name, myAvatar);
});

// ---------- Stato ----------

const me = () => state.players.find((p) => p.id === state.you?.id);
const current = () => state.players.find((p) => p.id === state.currentId);
const actingForLocal = () => state.you?.host && current()?.local;
const myTurn = () => state.currentId === state.you?.id || actingForLocal();

function render(s) {
  const previousPhase = state?.phase;
  const previousPlayer = state?.currentId;
  state = s;
  document.title = s.title;
  $("title").textContent = s.title;
  $("join").hidden = true;

  const self = me();
  $("me").innerHTML = !self ? ""
    : self.plays ? `<strong></strong><br>${euro(self.roundMoney)} · ${euro(self.total)}${self.jolly ? " · 🃏" : ""}`
    : `<strong></strong><br>conduttore`;
  if (self) $("me").querySelector("strong").textContent = `${self.avatar} ${self.name}`;

  const inLobby = s.phase === "Lobby";
  $("lobby").hidden = !inLobby;
  $("game").hidden = inLobby;
  if (inLobby) return renderLobby(s);

  // A ogni cambio di fase o di giocatore si torna alla scelta dell'azione
  if (previousPhase !== s.phase || previousPlayer !== s.currentId) {
    panel = "choose";
    finalPick = [];
    if (s.phase === "FinalSolve" || s.phase === "TripleteAnswer") $("solution").value = "";
    justBooked = s.phase === "TripleteAnswer";
  }
  renderGame(s);
}

// Scelta del prossimo round (conduttore): categoria, frase dall'elenco o frase scritta al momento
function buildNextRound(box) {
  box.innerHTML = `
    <div class="chosen" hidden><span class="chosen-text"></span><br><button type="button" class="clear">Annulla, frase a caso</button></div>
    <label>Categoria <select class="category"></select></label>
    <label>Frase <select class="phrase"></select></label>
    <details>
      <summary>Scrivi una frase nuova</summary>
      <form class="write">
        <input class="new-category" list="category-list" maxlength="30" placeholder="Categoria (es. Famiglia)">
        <input class="new-text" maxlength="60" placeholder="La frase da indovinare" required>
        <button class="primary">Usa questa frase</button>
      </form>
    </details>`;
  box.querySelector(".category").onchange = (e) => send({ t: "category", name: e.target.value });
  box.querySelector(".phrase").onchange = (e) => {
    if (e.target.value) send({ t: "pick", text: e.target.value });
  };
  box.querySelector(".clear").onclick = () => send({ t: "clearPhrase" });
  box.querySelector(".write").addEventListener("submit", (e) => {
    e.preventDefault();
    const text = box.querySelector(".new-text").value.trim();
    if (!text) return;
    send({ t: "phrase", name: box.querySelector(".new-category").value.trim(), text });
    box.querySelector(".new-text").value = "";
    box.querySelector("details").open = false;
  });
  box.dataset.built = "1";
}

function renderNextRound(s) {
  if (!document.getElementById("category-list")) {
    const list = document.createElement("datalist");
    list.id = "category-list";
    document.body.append(list);
  }
  $("category-list").replaceChildren(...s.categories.map((c) => new Option(c)));

  for (const box of document.querySelectorAll(".next-round")) {
    if (!box.dataset.built) buildNextRound(box);

    const chosen = s.nextPhrase;
    box.querySelector(".chosen").hidden = !chosen;
    if (chosen) box.querySelector(".chosen-text").textContent = `Frase scelta: "${chosen.text}" (${chosen.category})`;

    const category = box.querySelector(".category");
    category.replaceChildren(new Option("A caso", ""), ...s.categories.map((c) => new Option(c, c)));
    category.value = s.nextCategory ?? "";
    category.disabled = !!chosen;

    // Elenco delle frasi, raggruppate per categoria (filtrate se è scelta una categoria)
    const phrase = box.querySelector(".phrase");
    const groups = s.categories
      .filter((c) => !s.nextCategory || c === s.nextCategory)
      .map((c) => {
        const group = document.createElement("optgroup");
        group.label = c;
        group.append(...(s.phrases ?? []).filter((p) => p.category === c).map((p) => new Option(p.text, p.text)));
        return group;
      });
    phrase.replaceChildren(new Option("A caso dal mazzo", ""), ...groups);
    phrase.value = chosen && (s.phrases ?? []).some((p) => p.text === chosen.text) ? chosen.text : "";
  }
}

function renderLobby(s) {
  const host = s.you?.host;
  if (host) {
    renderNextRound(s);
    $("host-plays").checked = s.players.find((p) => p.id === s.you.id)?.plays ?? true;
  }
  $("host-lobby").hidden = !host;
  $("wait-lobby").hidden = host;
  $("rounds").value = String(s.rounds);
  $("final-round").checked = s.finalRound;
  $("triplete-option").checked = s.triplete;
  $("nerd").checked = s.nerd;
  if (host) {
    const select = $("add-avatar");
    const chosen = select.value;
    const free = s.avatars.filter((a) => a.free).map((a) => a.emoji);
    select.replaceChildren(new Option("🎲", ""), ...free.map((a) => new Option(a, a)));
    select.value = free.includes(chosen) ? chosen : "";
  }

  $("players").replaceChildren(...s.players.map((p, i) => {
    const li = document.createElement("li");
    const label = document.createElement("span");
    label.textContent = `${p.avatar} ${p.name}` + (p.host ? " ★" : "") + (p.host && !p.plays ? " (non gioca)" : "") + (p.local ? " (dal conduttore)" : "") + (p.online ? "" : " · offline");
    li.append(label);

    if (host) {
      const tools = document.createElement("span");
      tools.className = "tools";
      const button = (text, onClick, disabled = false) => {
        const b = document.createElement("button");
        b.textContent = text;
        b.disabled = disabled;
        b.onclick = onClick;
        tools.append(b);
      };
      button("↑", () => send({ t: "move", id: p.id, dir: -1 }), i === 0);
      button("↓", () => send({ t: "move", id: p.id, dir: 1 }), i === s.players.length - 1);
      button("✕", () => send({ t: "remove", id: p.id }), p.host);
      li.append(tools);
    }
    return li;
  }));
}

function renderGame(s) {
  const cur = current();
  const isFinal = ["FinalLetters", "FinalSolve", "FinalOver"].includes(s.phase);
  const triplete = s.phase.startsWith("Triplete");
  const tripleteDone = s.phase === "RoundOver" && !!s.manche;
  const roundText = isFinal ? "Round finale" : triplete ? `Triplete · frase ${s.manche.number} di 3` : tripleteDone ? "Triplete" : s.totalRounds ? `Round ${s.round}/${s.totalRounds}` : `Round ${s.round}`;
  $("turn").innerHTML = "";
  const turnLine = document.createElement("div");
  turnLine.textContent = s.phase === "GameOver" ? "Partita finita!"
    : tripleteDone ? "Triplete concluso!"
    : s.phase === "RoundOver" ? "Frase risolta!"
    : s.phase === "TripleteReveal" ? "Prenotati quando la sai!"
    : s.phase === "TripleteOver" ? "Frase conclusa!"
    : s.phase === "TripleteAnswer" && !myTurn() ? `${cur.name} sta rispondendo…`
    : s.phase === "Spinning" ? "La ruota gira…"
    : s.phase === "FinalOver" ? "Round finale concluso!"
    : myTurn() ? (actingForLocal() ? `Tocca a ${cur.name} (giochi tu per lui)` : "Tocca a te!")
    : `Tocca a ${cur?.name ?? ""}`;
  const small = document.createElement("small");
  small.textContent = `${roundText} · ${s.category ?? ""}${s.wedge && s.phase === "CallConsonant" ? " · " + s.wedge : ""}`;
  $("turn").append(turnLine, small);

  // Tabellone come testo (le righe esterne sono rientrate di una casella)
  const rows = ["", "", "", ""].map((_, r) => " ".repeat(14));
  for (const line of s.board ?? []) {
    const row = rows[line.row];
    rows[line.row] = row.slice(0, line.col) + line.text + row.slice(line.col + line.text.length);
  }
  $("board").textContent = rows.filter((r) => r.trim()).join("\n");
  renderLog(s.log ?? []);
  renderBooking(s);

  const acting = myTurn() && ["ChooseAction", "CallConsonant", "JollyDecision", "FinalLetters", "FinalSolve", "TripleteAnswer"].includes(s.phase);
  $("actions").hidden = !acting;
  $("host-round").hidden = !(s.you?.host && s.phase === "RoundOver");
  if (s.you?.host && s.phase === "RoundOver") renderNextRound(s);
  $("host-manche").hidden = !(s.you?.host && s.phase === "TripleteOver");
  $("start-triplete").hidden = !s.canStartTriplete;
  $("next-title").textContent = !s.roundsFinished ? "Prossimo round" : s.canStartTriplete ? "Triplete" : s.canStartFinal ? "Round finale" : "Partita conclusa";
  $("next").hidden = s.roundsFinished;
  $("start-final").hidden = !s.canStartFinal;
  // Dopo l'ultimo round senza finale non c'è più niente da scegliere: resta la classifica
  const onlyRanking = s.roundsFinished && !s.canStartFinal && !s.canStartTriplete;
  $("next-choice").hidden = onlyRanking;
  $("end").hidden = !!s.totalRounds && !onlyRanking;
  $("end").textContent = onlyRanking ? "Classifica finale" : "Chiudi la partita";
  // Il conduttore può sbloccare la partita se chi è di turno non risponde
  $("skip").hidden = !(s.you?.host && !myTurn() && ["ChooseAction", "CallConsonant", "JollyDecision"].includes(s.phase));
  $("skip").textContent = `Salta il turno di ${cur?.name ?? ""}${cur?.online ? "" : " (scollegato)"}`;
  // Se il finalista si scollega mentre sceglie le lettere, il conduttore può chiudere
  const finalistGone = s.phase === "FinalLetters" && !cur?.online;
  $("host-final").hidden = !(s.you?.host && (s.phase === "FinalOver" || finalistGone));
  $("end-final").textContent = finalistGone ? "Finalista scollegato: chiudi la partita" : "Classifica finale";
  $("host-over").hidden = !(s.you?.host && s.phase === "GameOver");
  if (!acting) return;

  const player = cur;
  const show = (id, visible) => { $(id).hidden = !visible; };
  show("choose", s.phase === "ChooseAction" && panel === "choose");
  show("vowels", s.phase === "ChooseAction" && panel === "vowels");
  show("solve-form", (s.phase === "ChooseAction" && panel === "solve") || s.phase === "FinalSolve" || s.phase === "TripleteAnswer");
  show("cancel-solve", s.phase === "ChooseAction");
  if (justBooked) {
    justBooked = false;
    $("solution").focus();
  }
  show("final-letters", s.phase === "FinalLetters");
  show("consonants", s.phase === "CallConsonant");
  show("jolly", s.phase === "JollyDecision");

  $("spin").classList.toggle("disabled", !s.canSpin);
  $("open-vowel").disabled = player.roundMoney < s.vowelCost;

  if (s.phase === "FinalLetters") renderFinalKeys();
  if (s.phase === "CallConsonant") renderKeys("consonants", CONSONANTS, "consonant", false);
  if (panel === "vowels") renderKeys("vowels", VOWELS, "vowel", true);
  if (s.phase === "JollyDecision") {
    $("jolly-text").textContent = `Attenzione: ${LOSS_TEXT[s.pendingLoss] ?? "stai per perdere il turno"}. Vuoi usare il Jolly 🃏?`;
  }
}

// Triplete: pulsante di prenotazione e tempo per rispondere
function renderBooking(s) {
  const open = s.phase === "TripleteReveal";
  const mine = s.players.filter((p) => p.plays && (p.id === s.you?.id || (s.you?.host && p.local)));
  $("booking").hidden = !open || mine.length === 0;

  // I pulsanti si rifanno solo se cambiano: una casella scoperta non deve far perdere il tocco
  const key = open ? mine.map((p) => p.id + s.manche.lockedOut.includes(p.id)).join() : "";
  if (open && $("booking").dataset.key !== key) {
    $("booking").replaceChildren(...mine.map((p) => {
      const out = s.manche.lockedOut.includes(p.id);
      const b = document.createElement("button");
      b.className = "book";
      b.textContent = out ? `${p.avatar} ${p.name}: hai già sbagliato` : mine.length === 1 ? "PRENOTA!" : `${p.avatar} ${p.name} PRENOTA!`;
      b.disabled = out;
      const book = () => {
        navigator.vibrate?.(60);
        send(p.id === s.you.id ? { t: "book" } : { t: "book", as: p.id });
      };
      // Conta l'istante in cui si tocca, non quello in cui si alza il dito; click serve alla tastiera
      b.addEventListener("pointerdown", book);
      b.addEventListener("click", (e) => { if (e.detail === 0) book(); });
      return b;
    }));
  }
  $("booking").dataset.key = key;

  clearInterval(answerTimer);
  const left = s.phase === "TripleteAnswer" ? s.manche.answerMsLeft : null;
  $("answer-time").hidden = left === null;
  if (left === null) return;
  const end = performance.now() + left;
  const tick = () => { $("answer-time").textContent = `⏱ ${Math.max(0, Math.ceil((end - performance.now()) / 1000))}`; };
  tick();
  answerTimer = setInterval(tick, 200);
}

// Ultime mosse, dalla più recente
function renderLog(log) {
  $("log").hidden = log.length === 0;
  $("log").replaceChildren(...log.map((m) => {
    const li = document.createElement("li");
    li.className = m.good === true ? "good" : m.good === false ? "bad" : "";
    const name = document.createElement("strong");
    name.textContent = `${m.player}:`;
    li.append(name, ` ${m.text}`);
    return li;
  }));
}

function renderKeys(containerId, letters, action, withBack) {
  const keys = [...letters].map((l) => {
    const b = document.createElement("button");
    b.textContent = l;
    b.disabled = state.called.includes(l);
    b.onclick = () => {
      send({ t: action, l });
      panel = "choose"; // comprata la vocale si torna alle azioni
    };
    return b;
  });
  if (withBack) {
    const back = document.createElement("button");
    back.className = "back";
    back.textContent = "Indietro";
    back.onclick = () => { panel = "choose"; renderGame(state); };
    keys.push(back);
  }
  $(containerId).replaceChildren(...keys);
}

// Round finale: si selezionano le lettere e si confermano tutte insieme
function renderFinalKeys() {
  const isVowel = (l) => VOWELS.includes(l);
  const consonants = finalPick.filter((l) => !isVowel(l)).length;
  const vowels = finalPick.length - consonants;

  $("final-keys").replaceChildren(...[...CONSONANTS, ...VOWELS].map((l) => {
    const picked = finalPick.includes(l);
    const full = isVowel(l) ? vowels >= FINAL_VOWELS : consonants >= FINAL_CONSONANTS;
    const b = document.createElement("button");
    b.textContent = l;
    b.classList.toggle("picked", picked);
    b.disabled = state.called.includes(l) || (full && !picked);
    b.onclick = () => {
      finalPick = picked ? finalPick.filter((x) => x !== l) : [...finalPick, l];
      renderFinalKeys();
    };
    return b;
  }));
  $("final-hint").textContent = `Consonanti ${consonants}/${FINAL_CONSONANTS} · Vocali ${vowels}/${FINAL_VOWELS}. Dopo la conferma parte il tempo.`;
  $("final-confirm").disabled = consonants < FINAL_CONSONANTS || vowels < FINAL_VOWELS;
}

// ---------- Azioni ----------

// Gira: tocco o "lancio" con il dito sulla ruota
let spinStart = null;
$("spin").addEventListener("pointerdown", (e) => { spinStart = { x: e.clientX, y: e.clientY, t: performance.now() }; });
$("spin").addEventListener("pointerup", () => {
  if (!spinStart || !state?.canSpin) return;
  spinStart = null;
  navigator.vibrate?.(30);
  send({ t: "spin" });
});

$("open-vowel").onclick = () => { panel = "vowels"; renderGame(state); };
$("open-solve").onclick = () => { panel = "solve"; renderGame(state); $("solution").focus(); };
$("cancel-solve").onclick = () => { panel = "choose"; renderGame(state); };
$("solve-form").addEventListener("submit", (e) => {
  e.preventDefault();
  const text = $("solution").value.trim();
  if (!text) return;
  send({ t: "solve", text });
  $("solution").value = "";
  panel = "choose";
});

$("final-confirm").onclick = () => send({ t: "finalLetters", text: finalPick.join("") });

$("jolly-yes").onclick = () => send({ t: "jolly", use: true });
$("jolly-no").onclick = () => send({ t: "jolly", use: false });

// Conduttore
$("add-form").addEventListener("submit", (e) => {
  e.preventDefault();
  const name = $("add-name").value.trim();
  if (!name) return;
  send({ t: "add", name, text: $("add-avatar").value });
  $("add-avatar").value = "";
  $("add-name").value = "";
});
$("rounds").onchange = () => send({ t: "rounds", rounds: Number($("rounds").value) });
$("start").onclick = () => send({ t: "start" });
$("final-round").onchange = (e) => send({ t: "finalRound", use: e.target.checked });
$("triplete-option").onchange = (e) => send({ t: "tripleteOption", use: e.target.checked });
$("start-triplete").onclick = () => send({ t: "triplete" });
$("next-manche").onclick = () => send({ t: "nextManche" });
$("nerd").onchange = (e) => send({ t: "nerd", use: e.target.checked });
$("host-plays").onchange = (e) => send({ t: "plays", use: e.target.checked });
$("skip").onclick = () => send({ t: "skip", id: state.currentId });
$("next").onclick = () => send({ t: "next" });
$("start-final").onclick = () => send({ t: "final" });
$("end").onclick = () => send({ t: "end" });
$("end-final").onclick = () => send({ t: "end" });
$("new-game").onclick = () => send({ t: "lobby" });

// ---------- Avvio ----------

if (!code) {
  location.replace("/"); // senza codice: si scrive nella pagina iniziale
} else if (localStorage.getItem(tokenKey)) {
  connect();
} else {
  $("name").value = localStorage.getItem("ruota.name") || "";
  showJoin();
}
