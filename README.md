# ruota

Party game a quiz con ruota e tabellone: la TV mostra ruota, tabellone e punteggi, ogni giocatore usa il proprio telefono come controller.

> Stato: motore di gioco (G6a), schermata TV e controller sul telefono (G6b/G6c).

## Struttura

```
apps/ruota/
├── frasi/frasi-it.json          frasi per categoria
├── src/Ruota.Engine/            motore di gioco (regole, turni, punteggi, tabellone)
├── src/Ruota.Web/               server ASP.NET Core: stanze, WebSocket, pagine /tv e /gioca
└── tests/Ruota.Engine.Tests/    test automatici delle regole
```

## Regole implementate

- Turno sequenziale; a ogni round inizia il giocatore successivo.
- **Gira la ruota**: valore in euro → consonante; presente = valore × occorrenze e si continua, assente o già chiamata = turno al successivo. **Bancarotta** azzera il montepremi del round, **Passa** passa il turno.
- **Jolly**: lo spicchio non vale soldi; con una consonante giusta si vince il gettone. Il gettone, a scelta del giocatore, salva turno e soldi dopo errore, Passa o Bancarotta.
- **Vocale**: costa 500 € del round, anche se assente.
- **Soluzione**: confronto senza maiuscole, accenti, spazi e punteggiatura; il montepremi del round va nel salvadanaio, gli altri azzerano il round.
- **Turno saltato**: il conduttore può saltare il turno di chi non risponde (es. telefono scollegato). Come Passa: i soldi del round restano.
- Consonanti finite: si può solo comprare vocali o risolvere.
- **Round finale** (attivo di default, si toglie in lobby): dopo l'ultimo round chi ha il salvadanaio più alto (a parità si estrae a sorte) gioca da solo. R S T L N E sono già scoperte, sceglie altre 3 consonanti e 1 vocale, poi ha 30 secondi e tentativi illimitati. Se risolve vince 10.000 €, altrimenti tiene il suo salvadanaio.
- Round a scelta (o infiniti); vince il salvadanaio più alto.
- Tabellone a 4 righe da 12 · 14 · 14 · 12 caselle; la frase va a capo per parole intere.
- Lo spicchio è estratto dal server con un generatore casuale crittografico.

## Frasi

`frasi/frasi-it.json`:

```json
{ "categorie": [ { "nome": "Cinema", "frasi": ["La vita è bella"] } ] }
```

Una categoria con `"nerd": true` (anime e videogiochi) entra in gioco solo se il conduttore attiva "Frasi nerd" nella lobby.

Un test verifica che ogni frase entri nel tabellone.

## Test

```bash
dotnet test apps/ruota/tests/Ruota.Engine.Tests
```

## Avvio

```bash
dotnet run --project apps/ruota/src/Ruota.Web
```

- TV: `http://<IP>:8090/tv` crea una stanza e mostra il QR. Il browser blocca l'audio finché non si fa un clic o si preme un tasto: usare **Attiva i suoni** in alto a destra (lo stesso pulsante poi toglie e rimette il volume).
- Telefoni: inquadrano il QR (`/gioca?c=CODICE`). Il primo è il conduttore: ordina i giocatori, aggiunge chi non ha il telefono, sceglie i round e avvia.

| Chiave | Default | Descrizione |
|---|---|---|
| `Urls` | `http://0.0.0.0:8090` | Indirizzo del server |
| `Ruota:Title` | `La Ruota` | Titolo mostrato su TV e telefoni |
| `Ruota:PhrasesPath` | `frasi/frasi-it.json` | File delle frasi |
| `Ruota:FinalSeconds` | `30` | Secondi per risolvere il round finale |
| `Ruota:RoomIdleHours` | `6` | Ore dopo cui una stanza inattiva viene eliminata |

Protocollo WebSocket (`/ws?c=CODICE`, `&role=tv` per la TV): il server invia `{"t":"state",…}` a ogni modifica (la frase solo mascherata) e `{"t":"error"}` a chi sbaglia; il telefono invia `spin`, `consonant`, `vowel`, `solve`, `jolly`, `finalLetters` e, se conduttore, `add`, `remove`, `move`, `rounds`, `finalRound`, `start`, `skip`, `next`, `final`, `end`, `lobby`.
