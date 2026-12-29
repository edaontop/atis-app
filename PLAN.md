# ATIS appka pro VATSIM a IVAO (pracovní název)

Naladíš v simulátoru frekvenci ATIS. Když ji na síti nikdo nevysílá, appka ATIS přehraje jako z rádia.
Zdarma, open source, Windows, bez vlastního serveru. Nejdřív MSFS + VATSIM, potom IVAO a X-Plane. Na síť nic nevysílá.

## Jak to běží

1. Z MSFS (SimConnect) přečte naladěnou frekvenci, hlasitost rádia a polohu letadla.
2. Zjistí letiště a typ stanice. MSFS to ví sám (`COM ACTIVE FREQ TYPE` a `COM ACTIVE FREQ IDENT`), jinak podle frekvence a polohy.
   Letiště bez známé frekvence ATIS jde zvolit kódem. Bez aktuálního METARu je ticho.
3. Stáhne všechny zdroje pro to letiště, zhruba jednou za 5 minut.
4. Porovná je a rozhodne (níže).
5. Text převede na řeč, přidá rádiový efekt a opakuje, dokud pilot nepřeladí.

## Dosah rádia

VHF se šíří přímo, takže dosah záleží hlavně na výšce nad letištěm:
`dosah v NM = 1,23 × (√výška letadla ve stopách + √výška antény)`, nejvýš 150 NM (odhad, doladit při testování).
Uvnitř dosahu je zvuk čistý, jen posledních 10 % šumí. Za hranicí je úplné ticho, ani šum. Kopce se nepočítají.

Názvy letišť se čtou tak, jak se používají na rádiu (LKPR = Ruzyně, ne Praha). Výjimky budou v seznamu.

## Zdroje

| Zdroj | K čemu |
|---|---|
| VATSIM / IVAO data feed | je online ATIS nebo řídící? (IVAO nejvýš jednou za 15 s) |
| atis.info | reálný ATIS, USA |
| atis.guru | reálný ATIS, celý svět; svolení potvrzeno 28. 12. 2026. Jen naladěné letiště a nejvýš jednou za 10 minut |
| aviationweather.gov (americká meteorologická služba, celý svět) a metar.vatsim.net | METAR, použije se novější |
| adsb.lol | letadla v ose dráhy (ODbL, uvést zdroj) |
| simulátor sám | frekvence všech letišť, které simulátor zná |
| OurAirports, FAA (USA) | frekvence, dráhy; záloha a zkušební režim |
| FlightGear (GPL, výtah v `data/flightgear`) | další frekvence ATIS a dráhy s ILS |
| ŘLP ibs.rlp.cz | reálný ATIS LKPR, LKTB, LKMT, LKKV (programy blokuje, jen po dohodě) |

## Pokrytí (změřeno 28. 12. 2026)

4 643 letišť na světě má aktuální METAR, appka pro ně umí ATIS vytvořit. Reálný ATIS je jen tam, kde si ho v posledních 90 minutách vyžádalo letadlo.

Přeměření: `dotnet run --project tools/AirportInfo -- --audit`

## Přesnost dráhy (změřeno 27. 12. 2026 večer, 66 letišť v USA)

Appka dráhu odhadla sama a výsledek se porovnal se skutečným ATIS. "Směr" znamená správný směr přistání, ale třeba jinou z rovnoběžných drah.

| Způsob | Přesně | Směr |
|---|---|---|
| appka po 15 minutách sledování letadel | 88 % | 92 % |
| appka hned po naladění (jeden pohled na letadla) | 73 % | 76 % |
| jen podle větru | 50 % | 67 % |

Jedno měření za jednoho počasí. Zopakovat za silného větru a ráno, teprve potom měnit pravidla. Mimo USA není s čím porovnat.

## Nastavení pro uživatele

- **Když je ATIS online na síti:** mlčet (výchozí) / přehrát i tak. Při přehrání jasně ukázat, že na síti platí ATIS řídícího.
- síť: VATSIM / IVAO / žádná
- hlas, hlasitost, šum

## Server

Není potřeba. Každý pilot stahuje sám a limity zdrojů platí na jeho IP adresu.
Vlastní server by u adsb.lol naopak vadil: všichni by sdíleli jeden limit.
Vrátit se k tomu, až budou stovky pilotů najednou: malá mezipaměť pro atis.info.

## Kontroly

| # | Kontrola | Když neprojde |
|---|---|---|
| 1 | Na VATSIMu není ATIS pro letiště | appka mlčí |
| 2 | Reálný ATIS je nejvýš 90 minut starý | ATIS nepoužít |
| 3 | METAR je nejvýš 90 minut starý | METAR nepoužít |
| 4 | Vítr: rozdíl do 7 kt; směr do 40°, když oba hlásí aspoň 6 kt | ATIS nepoužít |
| 5 | Tlak: rozdíl do 2 hPa (0,05 inHg) | ATIS nepoužít |
| 6 | Dráha z ATIS na letišti existuje | ATIS nepoužít |
| 7 | Dráha z ATIS sedí s letadly v ose za 30 minut | aspoň 3 letadla jinde a žádné na ní = ATIS nepoužít |
| 8 | Na VATSIMu není řídící letiště (DEL/GND/TWR/APP) bez ATIS | dráhu nehlásit, řekne ji řídící |

Přílety a odlety se kontrolují zvlášť. Žádné viditelné letadlo znamená "nevím", ne "nikdo nelétá".
Bez aktuálního METARu se nehraje nic. Když se některá kontrola nedá udělat, ukáže se jako "nevím" a nebrání přehrání.

## Rozhodnutí

1. ATIS na VATSIMu: ticho.
2. Reálný ATIS prošel kontrolami: přehrát.
3. Jinak vygenerovat. Počasí jen z METARu, dráha v tomto pořadí:
   1. aspoň 2 letadla v ose dráhy
   2. 1 letadlo, pokud dráha sedí s větrem
   3. dráha z reálného ATIS starého nejvýš 6 hodin, pokud není proti větru
   4. odhad podle větru, přednost mají dráhy s ILS
   5. bezvětří a žádná letadla: dráhu vynechat
   Typ přiblížení: ze staršího reálného ATIS, jinak ILS, když ho dráha má, jinak vynechat.
4. Není ani platný METAR: ticho a hláška v okně.

U každé části okno píše původ: skutečné, ověřené, odhad, vymyšlené (písmeno), vynechané.
Počasí se nikdy nevymýšlí. Okno vždy ukazuje zdroj, čas a výsledek kontrol.

## Stavba

Každý krok končí něčím, co jde vyzkoušet. Další začne, až předchozí funguje.

### 1. Hlas (hotový základ)
- [x] převod zkratek na řeč, rádiový efekt, výpočet dosahu, testy
- [ ] schválit hlas a výslovnost poslechem
- [x] seznam rádiových názvů letišť (LKPR = Ruzyně), zatím 3 letiště, doplňovat

### 2. Základ aplikace
- [x] .NET 10 SDK, projekt ve WPF, Git
- [x] přenést hotový kód a testy

Hotovo, když se otevře prázdné okno a testy projdou.

### 3. Data
- [x] databáze letišť, frekvencí a drah z OurAirports + soubor s ručními opravami (u JFK frekvence chybí)
- [x] VATSIM, METAR (2 zdroje), atis.info, adsb.lol
- [x] malá letiště, AWOS/ASOS, úřední frekvence FAA
- [x] síť IVAO
- [x] atis.guru na vyžádání
- [x] ukládat odpovědi na 5 minut, výpadek jednoho zdroje nesmí shodit appku

Hotovo, když appka pro zadané letiště vypíše všechno, co o něm ví.

### 4. Kontroly a rozhodnutí
- [x] 8 kontrol z tabulky výše, každá s vlastním testem
- [x] dráha podle letadel v ose, paměť 30 minut
- [x] obnovovat polohu letadel každé 2 minuty
- [x] generátor ATIS z METARu včetně písmene
- [x] číst evropskou dohlednost v metrech a RVR (`0250 R27/0650N`)
- [x] volba "přehrát i tak", když je ATIS na síti

Hotovo, když u každého letiště řekne "reálný / generovaný / ticho" a proč.

### 5. Přehrávání
- [x] živý efekt: síla signálu se mění za letu, hlasitost, opakování s pauzou
- [x] nová informace začne až od začátku další smyčky

### 6. Zkušební režim bez simulátoru
- [x] okno se zkušebním letadlem: letiště, frekvence, vzdálenost, výška, hlasitost, přílet k letišti
- [x] 12 zkušebních scénářů s předem daným správným výsledkem (jen v automatických testech, v okně jsou vždy skutečná data)
- [x] klikací odkazy na zdroje každého rozhodnutí v okně vývojáře
- [x] deník rozhodnutí v počítači: odkazy na zdroje, jejich původní odpovědi, kontroly a výsledek
- [x] `publish.ps1` sestaví appku do jednoho souboru
- [x] měření přesnosti: `dotnet run --project tools/AirportInfo -- --accuracy`

Hotovo, když jde celá appka vyzkoušet bez MSFS.

### 7. Napojení na MSFS
- [x] vlastní připojení přes kanál simulátoru (named pipe), bez SimConnect.dll; vyzkoušeno jen s náhradním simulátorem
- [ ] vyzkoušet ve skutečném MSFS 2020: připojení, frekvence, hlasitost, v základním letadle i v doplňcích
- [x] číst COM1 a COM2 včetně typu a letiště stanice, poslech, hlasitost, polohu a výšku
- [x] rozhraní simulátoru oddělit, aby šel přidat X-Plane
- [ ] vyzkoušet, jestli nehraje zároveň ATIS simulátoru, případně najít řešení
- [x] opětovné připojení po restartu simulátoru

### 8. Okno
- [x] letiště, frekvence, text, zdroj, čas, výsledek kontrol
- [x] pilot vidí jen letiště, text a jestli je ATIS reálný; poloha letadla, kontroly a deník jsou v režimu vývojáře (`--dev`)
- [x] síť, hlasitost a volby si appka pamatuje
- [ ] nastavení: hlas, šum

### 9. Zkouška
- [ ] vlastní let, potom několik pilotů z VATSIMu
- [ ] porovnat s reálným ATIS na aspoň 20 letištích

### 10. Vydání
- [ ] název, licence, návod v angličtině, uvedení zdrojů (adsb.lol, OurAirports...)
- [ ] GitHub, video, příspěvek pro komunitu

### 11. ATIS do letadla (D-ATIS) a tisk
O ATIS si řekne pilot v letadle. Appka sama nic neposílá, jen odpoví.

- [ ] pilot v letadle pošle přes Hoppie ACARS telex s kódem letiště (`LKPR`) stanici appky a ATIS mu přijde zpátky do kokpitu
- [ ] každý pilot má vlastní název stanice (Hoppie dovolí jednomu kódu víc volacích znaků, ale jeden znak drží jen jeden kód)
- [ ] appka se na zprávy ptá jednou za 45 až 75 sekund, po žádosti krátce po 20 (pravidla Hoppie), odpověď proto může trvat přes minutu
- [ ] vlastní tlačítko ATIS v letadle se ptá jinde (VATSIM, IVAO...) a appka ho neumí nahradit; ověřit, která letadla pošlou telex libovolné stanici
- [ ] pilot zadá vlastní Hoppie kód; appka ho uloží šifrovaně a nikam jinam neposílá
- [ ] vytisknout tlačítkem tiskárny v letadle; vyzkoušet, která letadla to umí (FlyByWire, Fenix, PMDG, iniBuilds)
- [ ] záloha: vytisknout na normální tiskárně

### 12. Další simulátory a sítě
- [x] X-Plane 11 a 12 přes UDP (port 49000, zpráva RREF); vyzkoušeno jen s náhradním simulátorem
- [ ] vyzkoušet ve skutečném X-Plane
- [ ] frekvence z apt.dat v počítači uživatele
- [x] IVAO: ATIS poznaný podle volačky i podle textu (SBWT_APP hlásí SBCT), ověřeno na 38 letištích online
- [ ] vyzkoušet IVAO s piloty

## Pojistky proti vymýšlení

1. METAR musí dávat smysl (vítr, teplota, rosný bod, tlak). Když ne, appka mlčí.
2. Když si dva zdroje METARu odporují, appka mlčí.
3. Hotový text se před přehráním přečte zpátky (`AtisGuard`). Každé slovo počasí musí být v METARu, dráha musí existovat a vyslovená čísla musí sedět. Jinak appka mlčí.
4. Skutečný ATIS musí mít rozumná čísla, všude stejné písmeno a dráhy, které na letišti existují.
5. Bez METARu se nic nevytváří. Skutečný ATIS smí hrát, jen když má vítr, tlak a známou dráhu.

`AirportInfo -- --audit` porovná vyslovená čísla na všech letištích s tím, jak METAR přečetla americká meteorologická služba, a pak v každém textu schválně změní číslici. 28. 12. 2026: 4 643 letišť, pojistka zastavila všech 4 643 chyb.

## Pravidla, podle kterých se ATIS píše

- USA, Kanada, Mexiko: FAA JO 7110.65, odstavec 2-9-3. Pořadí: počasí, výškoměr, bouřky z poznámek METARu, přiblížení, dráha, "advise on initial contact".
- Ostatní: ICAO Annex 11, v Evropě SERA.9010. Pořadí: přiblížení, dráha, vítr, dohlednost, počasí, oblačnost, teplota, QNH, trend.
- Kde je rozdíl severů menší než 7,5° (většina Evropy) a v Brazílii, čte appka směr větru přímo z METARu. Skutečné ATIS to tak měly 28. a 29. 12. 2026.
- Vítr je v ATIS magnetický, v METARu zeměpisný. Přepočet dělá World Magnetic Model 2025 (platí do roku 2030). Ověřeno na skutečných ATIS: Boston +20°, Seattle -20°. Arktická letiště s dráhami jako "16T" zůstávají zeměpisná.
- Převodní hladinu, stav dráhy a uzavírky z METARu nezjistíme, proto ve vytvořeném ATIS chybí.
- Když je online řídící bez ATIS, appka neříká "nahlaste písmeno", naše písmeno by ho jen zmátlo.

## Dlouhé testy

- `AirportInfo -- --history 60 1` vezme 60 náhodných hodin od roku 2023 z archivu Iowa State University a vytvoří ATIS z každého METARu.
- `AirportInfo -- --soak 12` 12 hodin v náhodných časech zkouší živé zdroje.

## Proč není víc letišť

Na světě je asi 48 000 letišť, ale METAR vydává jen asi 5 000. Bez něj není z čeho počasí číst. V okruhu 10 námořních mil od meteostanice jiného letiště je dalších asi 6 700, hlavně malých; počasí odjinud by ale byl odhad, takže se zatím nepoužívá.

## Známé chyby

- Každá země píše ATIS jinak. Neobvyklé zkratky appka občas hláskuje nebo přečte doslova.
- Seznam ILS je z roku 2013, některé dráhy v něm chybí (Lima 16R).

## Nejistoty

| Co | Co s tím |
|---|---|
| SimConnect.dll: není jasné, jestli se smí přibalit k appce | vyřešeno, appka ji nepotřebuje |
| ATIS simulátoru hraje zároveň (potvrzeno v MSFS) | pilot vypne v simulátoru ATC Voices, návod je v README |
| frekvence v OurAirports můžou být staré | ruční opravy, hlášení od uživatelů |
| atis.info není oficiální a může přestat fungovat | generovaný ATIS jako záloha |
