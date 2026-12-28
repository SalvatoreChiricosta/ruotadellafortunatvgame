# La Ruota Della Fortuna

Party game a quiz con ruota e tabellone: la TV mostra ruota, tabellone e punteggi, ogni giocatore usa il proprio telefono come controller.

> Stato: motore di gioco (G6a), schermata TV e controller sul telefono (G6b/G6c).

## Struttura

```
ruotadellafortunatvgame/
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
dotnet test tests/Ruota.Engine.Tests
```

## Scaricare ed eseguire (Windows)

1. Dalla pagina **Releases** scarica `LaRuota.exe` (Windows 10/11 a 64 bit; non serve installare niente).
2. Doppio clic: parte il server e si apre lo schermo principale nel browser. La finestra nera va lasciata aperta; chiuderla termina il gioco.
3. Al primo avvio Windows può mostrare due avvisi:
   - **SmartScreen**, perché il file non è firmato: *Ulteriori informazioni* → *Esegui comunque*;
   - **firewall**: consenti l'accesso sulle **reti private**, altrimenti gli altri dispositivi non si collegano.

L'eseguibile serve solo sul PC che fa da server: gli altri usano il browser.

Per crearlo dal codice (risultato in `src/Ruota.Web/bin/eseguibile/`):

```bash
dotnet publish src/Ruota.Web -p:PublishProfile=Eseguibile
```

## Avvio dal codice

Serve [.NET 10 SDK](https://dotnet.microsoft.com/download) solo sul PC che fa da server; gli altri usano il browser.

```bash
dotnet run --project src/Ruota.Web
```

All'avvio il server scrive l'indirizzo da aprire: `Da tutti i dispositivi della rete: http://<IP>:8090`.

### Giocare da tutti i PC della stessa rete

1. Sullo schermo principale apri `http://<IP>:8090/tv` (sul PC server va bene anche `http://localhost:8090/tv`: passa da solo all'indirizzo di rete).
2. Da ogni altro PC apri `http://<IP>:8090` e scrivi il codice di 4 lettere mostrato sullo schermo. Dai telefoni basta inquadrare il QR.

Se gli altri dispositivi non si collegano:

- la rete di Windows deve essere **Privata** e il firewall deve lasciar passare la porta. Da PowerShell come amministratore, sul PC server:

  ```powershell
  New-NetFirewallRule -DisplayName "Ruota 8090" -Direction Inbound -Protocol TCP -LocalPort 8090 -Profile Private -RemoteAddress LocalSubnet -Action Allow
  ```

- le reti Wi-Fi "ospiti" spesso isolano i dispositivi tra loro: usa la rete principale.

Il server è pensato per la rete di casa: non ha password, quindi non aprire la porta sul router.

### Pagine e configurazione

- `/`: entra con il codice o crea una partita.
- TV: `/tv` crea una stanza e mostra il QR. Il browser blocca l'audio finché non si fa un clic o si preme un tasto: usare **Attiva i suoni** in alto a destra (lo stesso pulsante poi toglie e rimette il volume).
- Giocatori: `/gioca?c=CODICE`, dal QR o scrivendo il codice. Il primo è il conduttore: ordina i giocatori, aggiunge chi non ha il telefono, sceglie i round e avvia.

| Chiave | Default | Descrizione |
|---|---|---|
| `Urls` | `http://0.0.0.0:8090` | Indirizzo del server |
| `Ruota:Title` | `La Ruota` | Titolo mostrato su TV e telefoni |
| `Ruota:PhrasesPath` | `frasi/frasi-it.json` | File delle frasi |
| `Ruota:FinalSeconds` | `30` | Secondi per risolvere il round finale |
| `Ruota:OpenBrowser` | `true` | Solo eseguibile: apre il browser all'avvio |
| `Ruota:RoomIdleHours` | `6` | Ore dopo cui una stanza inattiva viene eliminata |

Protocollo WebSocket (`/ws?c=CODICE`, `&role=tv` per la TV): il server invia `{"t":"state",…}` a ogni modifica (la frase solo mascherata) e `{"t":"error"}` a chi sbaglia; il telefono invia `spin`, `consonant`, `vowel`, `solve`, `jolly`, `finalLetters` e, se conduttore, `add`, `remove`, `move`, `rounds`, `finalRound`, `nerd`, `start`, `skip`, `next`, `final`, `end`, `lobby`.
