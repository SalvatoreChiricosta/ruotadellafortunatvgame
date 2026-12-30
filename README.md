# La Ruota Della Fortuna

Un gioco da fare in famiglia o con gli amici: si gira la ruota, si chiamano le lettere e si indovina la frase nascosta. Uno schermo grande mostra ruota e tabellone, ognuno gioca dal proprio telefono o PC.

![Lo schermo principale con tabellone, ruota e punteggi](docs/immagini/ruota.png)

## Come funziona

<img src="docs/immagini/telefono.png" alt="Il telefono di un giocatore quando è il suo turno" width="240" align="right">

All'ingresso ognuno scrive il suo nome e sceglie un animale. Poi, a turno:

- **Gira la ruota** e chiama una consonante: se c'è, guadagni i soldi dello spicchio per ogni volta che compare e continui.
- Con 500 € puoi **comprare una vocale**.
- Se hai capito la frase, **risolvi**: i soldi del round finiscono nel tuo salvadanaio.

Sulla ruota ci sono anche:

- **Bancarotta**: perdi i soldi del round.
- **Passa**: perdi il turno.
- **Jolly**: ti salva da un errore, ma ce n'è solo uno per round.
- **Spicchio arcobaleno**: uno solo, e cresce. 1.500 € al primo round, 2.000 € al secondo, 5.000 € dal terzo in poi.

<br clear="right">

### Il Triplete

![Il Triplete: un giocatore si è prenotato e ha 30 secondi per rispondere](docs/immagini/triplete.png)

Finiti i round arrivano tre frasi sullo stesso argomento, sempre più difficili. Il tabellone si scopre da solo, una lettera alla volta.

- Chi la sa si **prenota**: vale il primo, e ha 30 secondi per rispondere.
- Chi sbaglia è fuori per quella frase, e le lettere ripartono per gli altri.
- Ogni frase vale **1.000 €**. Chi le indovina tutte e tre ne vince **5.000** in tutto.

### Il round finale

Chi ha guadagnato di più gioca da solo per altri **10.000 €**. Vede già le lettere R, S e T, sceglie tre consonanti e una vocale, poi ha 30 secondi per indovinare. Se non ce la fa, non perde niente.

### Sul telefono

<p>
  <img src="docs/immagini/animali.png" alt="La scelta del nome e dell'animale" width="240">
  <img src="docs/immagini/prenota.png" alt="I pulsanti per prenotarsi nel Triplete" width="240">
</p>

- Per rispondere si può scrivere oppure **dettare**, con il microfono 🎤 della tastiera.
- Chi non ha il telefono gioca lo stesso: lo aggiunge il conduttore e usa il suo.
- Le frasi sono più di 400, dai proverbi al cinema. Per gli appassionati si possono aggiungere quelle su anime e videogiochi.

## Come si lancia

Serve un PC con Windows 10 o 11. Gli altri usano solo il browser, sulla stessa rete Wi-Fi.

1. Scarica **LaRuota.exe** dalla pagina [Releases](../../releases/latest).
2. Aprilo con un doppio clic: lo schermo principale si apre da solo nel browser. Lascia aperta la finestra nera finché giocate.
3. Con il telefono inquadra il QR. Da un altro PC apri l'indirizzo che vedi sullo schermo e scrivi il codice.
4. Scrivi il tuo nome e scegli il tuo animale. Il primo che entra è il conduttore: sceglie le opzioni e avvia la partita.

Al primo avvio Windows può chiedere conferma: scegli **Ulteriori informazioni → Esegui comunque**, poi consenti l'accesso alle **reti private**.

## Su un server, con Docker

Per la rete di casa, da `http://<IP del server>:8090/tv`:

```
docker compose up -d --build
```

Dietro un reverse proxy HTTPS già attivo sullo stesso server, che inoltra a `127.0.0.1:8090`:

```
docker compose -f compose.yaml -f compose.proxy.yaml up -d --build
```

Porta e titolo si cambiano in `.env` (vedi `.env.example`). Le partite stanno in memoria: riavviare il container le chiude. Non c'è una password: chi raggiunge l'indirizzo può creare una partita, quindi è pensato per la rete di casa o una VPN.
