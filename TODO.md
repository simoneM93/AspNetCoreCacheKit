# TODO

Risultato dell'analisi della v4.0.0 (2026-12-23).
Implementato nel branch `release/4.1.0`: correzioni e nuove funzionalità escono insieme nella 4.1.0.
Vincolo: tutto deve restare funzionante e retrocompatibile. Ogni bug corretto va coperto da un test.

---

## 4.1.0 — correzioni (API pubblica invariata)

### Priorità alta

- [x] **Memory leak nei lock per chiave** (`CacheService.cs`, `_asyncLocks` / `_syncLocks`)
  - I lock non vengono mai rimossi: 10.000 chiavi create e cancellate lasciano 10.000 lock in memoria.
  - Usare un conteggio dei riferimenti. Evitare un numero fisso di lock condivisi: chiamate annidate su chiavi diverse potrebbero bloccarsi.
- [x] **Deadlock su `GetOrCreateAsync` annidato con la stessa chiave**
  - Rilevare l'annidamento (es. `AsyncLocal`), o come minimo documentarlo.
- [x] **CI: eseguire i test prima della pubblicazione** (`publish.yml`)
  - Aggiungere `dotnet test` prima di `dotnet pack`.
- [x] **CI: nuovo workflow di build e test** su push e pull request

### Priorità media

- [x] **Lock unico per sync e async**
  - Oggi chiamate miste sulla stessa chiave eseguono la factory due volte.
  - Attenzione: `GetOrCreate` annidato sulla stessa chiave oggi funziona e deve continuare a farlo.
- [x] **`GroupDurations = null`**: errore di validazione chiaro invece di `NullReferenceException`

### Documentazione

- [x] README: `GetOrCreate("countries", ...)` usa la durata globale, non quella del gruppo. Correggere l'esempio
- [x] README: con valori `string`, `Set("key", "value", TimeSpan)` sceglie l'overload con gruppo e salva il `TimeSpan`. Indicare di scrivere `duration:`
- [x] README: i risultati `null` vengono messi in cache (l'esempio `GetUser` tiene il 404 per 30 minuti)
- [x] README: `Delete` durante una factory in corso non impedisce il salvataggio del valore vecchio
- [x] README: con `SizeLimit` su `IMemoryCache`, `Set` e `GetOrCreate` lanciano un'eccezione; `GetOrCreateAsync` funziona impostando `entry.Size`
- [x] XML doc di `ICacheService`: `cancellationToken` annulla anche l'attesa di un altro chiamante, al contrario di quanto scritto

### Dipendenze e pacchetto

- [x] `Microsoft.Extensions.*` 10.0.5 → 10.0.16 (restare sulla 10.x finché il target è `net10.0`)
- [x] `xunit` 2.9.2 → `xunit.v3` 4.0.4 e aggiornamento degli altri pacchetti di test
- [x] `EnablePackageValidation` con `PackageValidationBaselineVersion` 4.0.0
- [x] SourceLink e simboli `.snupkg`
- [x] Rimuovere `GeneratePackageOnBuild` (la CI esegue già il pack)

### Rilascio

- [x] Aggiornare `Version` e `CHANGELOG.md`
- [ ] Unire il branch in `main` e creare il tag `v4.1.0` (avvia la pubblicazione su NuGet)

---

## 4.1.0 — nuove funzionalità

Usare metodi di default nell'interfaccia, per non rompere chi implementa `ICacheService`.

- [x] `DeleteGroup(groupKey)`: rimuove tutte le voci di un gruppo
- [x] `TryGet<T>`: legge senza factory
- [x] Supporto a `Size` in `Set` e `GetOrCreate`, tramite `CacheOptions.DefaultEntrySize`

---

## Test

- [x] Migrazione a `xunit.v3` (la linea v2 è deprecata)
