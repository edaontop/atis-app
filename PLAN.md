# ATIS appka pro VATSIM (pracovní název)

Naladíš v simulátoru frekvenci ATIS. Když ji na VATSIMu nikdo nevysílá, appka ATIS přehraje jako z rádia.
Zdarma, open source, Windows + MSFS. Na síť VATSIM nic nevysílá.

## Jak to běží

1. Z MSFS (SimConnect) přečte naladěnou frekvenci, hlasitost rádia a polohu letadla.
2. Podle frekvence a polohy najde letiště (OurAirports). Letiště bez ATIS = ticho.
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
| VATSIM data feed | je online ATIS nebo řídící? |
| atis.info | reálný ATIS, USA |
| atis.guru | reálný ATIS, Evropa (až po svolení) |
| aviationweather.gov, záloha metar.vatsim.net | METAR |
| adsb.lol | letadla v ose dráhy (ODbL, uvést zdroj) |
| OurAirports | frekvence, dráhy |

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
Bez METARu se kontroly 4 a 5 nedají udělat. Čerstvý ATIS se pak přehraje s označením "neověřeno".

## Rozhodnutí

1. ATIS na VATSIMu: ticho.
2. Reálný ATIS prošel kontrolami: přehrát.
3. Jinak vygenerovat. Počasí jen z METARu, dráha v tomto pořadí:
   1. aspoň 2 letadla v ose dráhy
   2. 1 letadlo, pokud dráha sedí s větrem
   3. odhad podle větru
   4. bezvětří a žádná letadla: dráhu vynechat
4. Není ani platný METAR: ticho a hláška v okně.

Počasí se nikdy nevymýšlí. Okno vždy ukazuje zdroj, čas a výsledek kontrol.

## Stavba

Každý krok končí něčím, co jde vyzkoušet. Další začne, až předchozí funguje.

### 1. Hlas (hotový základ)
- [x] převod zkratek na řeč, rádiový efekt, výpočet dosahu, testy
- [ ] schválit hlas a výslovnost poslechem
- [ ] seznam rádiových názvů letišť (LKPR = Ruzyně)

### 2. Základ aplikace
- [x] .NET 10 SDK, projekt ve WPF, Git
- [x] přenést hotový kód a testy

Hotovo, když se otevře prázdné okno a testy projdou.

### 3. Data
- [x] databáze letišť, frekvencí a drah z OurAirports + soubor s ručními opravami (u JFK frekvence chybí)
- [x] VATSIM, METAR (2 zdroje), atis.info, adsb.lol
- [ ] atis.guru připravit, ale vypnout do svolení
- [x] ukládat odpovědi na 5 minut, výpadek jednoho zdroje nesmí shodit appku

Hotovo, když appka pro zadané letiště vypíše všechno, co o něm ví.

### 4. Kontroly a rozhodnutí
- [ ] 8 kontrol z tabulky výše, každá s vlastním testem
- [ ] dráha podle letadel v ose: poloha každé 2 minuty, paměť 30 minut
- [ ] generátor ATIS z METARu včetně písmene

Hotovo, když u každého letiště řekne "reálný / generovaný / ticho" a proč.

### 5. Přehrávání
- [ ] živý efekt: síla signálu se mění za letu, hlasitost, opakování s pauzou
- [ ] nová informace začne až od začátku další smyčky

### 6. Zkušební režim bez simulátoru
- [ ] ručně zadat frekvenci, polohu a výšku

Hotovo, když jde celá appka vyzkoušet bez MSFS.

### 7. Napojení na MSFS
- [ ] číst COM1 a COM2, poslech, hlasitost, polohu a výšku
- [ ] vyzkoušet, jestli nehraje zároveň ATIS simulátoru, případně najít řešení
- [ ] opětovné připojení po restartu simulátoru

### 8. Okno
- [ ] letiště, frekvence, text, zdroj, čas, výsledek kontrol
- [ ] nastavení: hlas, hlasitost, šum

### 9. Zkouška
- [ ] vlastní let, potom několik pilotů z VATSIMu
- [ ] porovnat s reálným ATIS na aspoň 20 letištích

### 10. Vydání
- [ ] název, licence, návod v angličtině, uvedení zdrojů (adsb.lol, OurAirports...)
- [ ] GitHub, video, příspěvek pro komunitu

## Nejistoty

| Co | Co s tím |
|---|---|
| SimConnect.dll: není jasné, jestli se smí přibalit k appce | vyřešit před krokem 7: svolení, nebo knihovna, která DLL nepotřebuje |
| ATIS simulátoru může hrát zároveň | vyzkoušet hned na začátku kroku 7 |
| svolení od atis.guru | bez něj Evropa jen generovaně |
| frekvence v OurAirports můžou být staré | ruční opravy, hlášení od uživatelů |
| atis.info není oficiální a může přestat fungovat | generovaný ATIS jako záloha |
