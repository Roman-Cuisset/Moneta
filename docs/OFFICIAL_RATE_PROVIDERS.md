# Official Exchange Rate Providers — Moneta

> **Scope**: Reference catalog for Moneta `0.6.0 Alpha` (in preparation, Mission 38). Public version `0.5.0 Alpha` ships with the 6 baseline providers (`NBRB`, `CBR`, `ECB`, `BOC`, `NBP`, `CNB`).
>
> **Last live HTTPS verification**: **2026-12-21** (Windows 11 x64, Windows Schannel TLS, strict certificate validation, `AllowAutoRedirect = false`, `UseCookies = false`, zero credentials or personal financial data transmitted).

---

## 1. Coverage Summary (Before vs. After Mission 38)

Machine-readable matrices are maintained alongside this document (updated in **Mission 39** to strictly distinguish archive start dates, official ISO 4217 introduction dates, theoretical bounds, and actually verified quotation dates):
- [currency-coverage-matrix.csv](currency-coverage-matrix.csv)
- [currency-coverage-matrix.json](currency-coverage-matrix.json)

### Coverage matrix date semantics (Mission 39 correction)

Earlier Mission 38 matrices reported a single `earliest_history` column derived from the provider archive start date (e.g., `2002-01-02` for `ZWG` via `NBPB`, `1999-01-01` for `XCG` via `INFOREURO`). That was a documentary defect; Mission 39 separates four distinct fields across all 154 currencies:
- **`provider_archive_start`**: earliest date exposed by the provider's archive endpoint.
- **`currency_introduced_date`**: verified official ISO 4217 introduction date for 38 modern/redenominated/successor currencies (e.g., `ZWG`: `2024-06-25`, SIX Amendment 177; `XCG`: `2025-03-31`, CBCS / SIX Amendment 176; empty when pre-1991 or unverified).
- **`earliest_theoretical_history`**: `max(provider_archive_start, currency_introduced_date)` — **NOT** a verified quotation date.
- **`earliest_verified_quote`**: oldest quotation date actually parsed and verified by Moneta from saved official fixtures or live checks (e.g., `ZWG`: `2026-12-16` from `NBPB.json`; `XCG`: `2026-11-30` from `CNBM.txt`).

`CurrencyHistory`, `RateRules.Validate`, and `HistoricalValuation` also enforce at runtime that no provider may return a quote preceding a currency's official introduction date and no pre-introduction valuation triggers unnecessary network calls.

| Metric | Moneta 0.5.0 (6 providers) | After Mission 38 (32 providers) |
|---|---:|---:|
| ISO 4217 monetary currencies in catalog | 154 | 154 |
| Operational official providers (live-verified) | 6 | 32 |
| Currencies covered by ≥ 1 provider | 63 (40.91%) | 154 (100.00%) |
| Currencies covered by ≥ 2 providers | 40 (25.97%) | 152 (98.70%) |
| Currencies with historical rates | 63 (40.91%) | 154 (100.00%) |
| Currencies accessible via single-provider cross conversion | 63 | 154 |
| Currencies requiring manual rates only | 91 | 0 |
| Single-provider convertible pairs (out of 11,781 unordered pairs) | 1,687 (14.32%) | 11,714 (99.43%) |
| Uncovered pairs (strict no-chaining rule) | 10,094 (85.68%) | 67 (0.57%) |

### Connected currency groups and uncovered pairs (honest accounting)

Moneta **never chains quotes across two different providers or two different publication dates**. A pair `A/B` is convertible only when a single official publication covers both `A` and `B` (either directly via its reference currency or via a single-publication cross calculation retaining both legs, nominals, effective date, and payload SHA-256).

Two catalog currencies currently have a single operational source:
- **`ZWG`** (Zimbabwe Gold): covered exclusively by **`NBPB`** (NBP Table B, weekly Wednesdays, `PLN` reference, 117 currencies including `PLN`). Pairs between `ZWG` and the 37 currencies absent from NBP Table B (primarily currencies published in NBP Table A, such as `EUR`, `USD`, `GBP`, `CHF`, `JPY`, plus `KPW`, `BMD`, `BTN`, `CLP`, `FKP`, `KYD`, `SHP`, `UAH`) remain intentionally unavailable.
- **`KPW`** (North Korean Won): covered exclusively by **`CNBM`** (CNB Other Currencies, monthly last business day, `CZK` reference, 123 currencies including `CZK`). Pairs between `KPW` and the 31 currencies absent from CNB Other Currencies (primarily currencies in CNB Daily, plus `ZWG`) remain intentionally unavailable.

This yields exactly **67 uncovered pairs** out of 11,781 (0.57%), which remain explicitly marked unavailable rather than approximated or chained.

---

## 2. Preserved Baseline Providers (6 — Moneta 0.5.0)

| ID | Institution | Country / Territory | Publisher | Ref | Currencies (incl. ref) | Format | Rate Type | Frequency | Quotation Convention | History Since | Live Check (2026-12-21) | Official Source |
|---|---|---|---|---|---:|---|---|---|---|---|---|---|
| `NBRB` | National Bank of the Republic of Belarus | Belarus (`BY`) | NBRB | `BYN` | 31 | JSON | Official | Daily | `BYN` per nominal | 2016-07-01 | OK · 30 quotes · eff `2026-12-18` · `917d4d355419` | https://www.nbrb.by/engl/statistics/rates/ratesdaily.asp |
| `CBR` | Bank of Russia | Russia (`RU`) | CBR | `RUB` | 55 | XML | Official | Daily | `RUB` per nominal (`allowsPrior`) | 1998-01-01 | OK · 54 quotes · eff `2026-12-18` · `656474ce7d9d` | https://www.cbr.ru/development/sxml/ |
| `ECB` | European Central Bank | European Union (`EU`) | ECB | `EUR` | 30 | SDMX-CSV | Reference | Business days | Quoted units per 1 `EUR` | 1999-01-04 | OK · 29 quotes · eff `2026-12-18` · `8b582d4abb79` | https://data.ecb.europa.eu/help/api/data-examples |
| `BOC` | Bank of Canada | Canada (`CA`) | Bank of Canada | `CAD` | 25 | JSON | Indicative | Business days | `CAD` per 1 unit | 2017-01-03 | OK · 24 quotes · eff `2026-12-18` · `a0edf555eb25` | https://www.bankofcanada.ca/valet-api-how-to/ |
| `NBP` | Narodowy Bank Polski (Table A) | Poland (`PL`) | NBP | `PLN` | 33 | JSON | Average | Business days | `PLN` per 1 unit | 2002-01-02 | OK · 32 quotes · eff `2026-12-18` · `1aa0aeb02d8e` | https://api.nbp.pl/en.html |
| `CNB` | Czech National Bank (Daily) | Czechia (`CZ`) | CNB | `CZK` | 31 | Pipe TXT | Reference | Business days | `CZK` per nominal (`allowsPrior`) | 2002-01-02 | OK · 30 quotes · eff `2026-12-18` · `af7da3893da1` | https://www.cnb.cz/en/faq/Format-of-the-foreign-exchange-market-rates |

---

## 3. New Operational Official Providers (26 — Mission 38)

Every provider below is free, public, requires **no API key**, uses **HTTPS without redirect following**, publishes structured data (`JSON`, `XML`, `CSV`, `SDMX`, `SOAP`, or delimited `TXT`), and was verified live on **2026-12-21** through `OfficialRateClient`, `OfficialRateParsers`, and `RateRules.Validate`.

| ID | Institution | Country / Territory | Publisher | Ref | Currencies (incl. ref) | Format | Rate Type | Frequency | Quotation Convention | History Since | Live Check (2026-12-21) | Official Source |
|---|---|---|---|---|---:|---|---|---|---|---|---|---|
| `FED` | Federal Reserve Board (H.10) | United States (`US`) | Board of Governors of the Federal Reserve System | `USD` | 24 | SDMX XML | Reference (noon NY buying) | Business days (released Mon) | Mixed (`USD`/foreign and foreign/`USD`); maps `ZAL`→`ZAR`, `VEB`→`VES` | 2000-01-03 | OK · 23 quotes · eff `2026-12-11` · `d72b8587adb9` | https://www.federalreserve.gov/releases/h10/current/ |
| `BCB` | Central Bank of Brazil | Brazil (`BR`) | Banco Central do Brasil | `BRL` | 150 | CSV (`;`) | Closing selling (`fechamento`) | Business days | `BRL` per 1 unit (comma decimals) | 2014-12-01 | OK · 149 quotes · eff `2026-12-18` · `1503b651fe24` | https://www.bcb.gov.br/estabilidadefinanceira/historicocotacoes |
| `NB` | Norges Bank | Norway (`NO`) | Norges Bank | `NOK` | 37 | SDMX-CSV | Reference | Business days | `NOK` per nominal (`10^UNIT_MULT`) | 2000-01-03 | OK · 36 quotes · eff `2026-12-18` · `7f8deeecb329` | https://www.norges-bank.no/en/topics/statistics/open-data/ |
| `SR` | Sveriges Riksbank | Sweden (`SE`) | Sveriges Riksbank (SWEA API) | `SEK` | 30 | JSON | Reference | Business days | `SEK` per 1 unit (HTTP 204 non-business days) | 2002-01-02 | OK · 29 quotes · eff `2026-12-18` · `1d7019576705` | https://www.riksbank.se/en-gb/statistics/interest-rates-and-exchange-rates/retrieving-interest-rates-and-exchange-rates-via-api/ |
| `DN` | Danmarks Nationalbank (StatBank) | Denmark (`DK`) | Statistics Denmark / Danmarks Nationalbank (`DNVALD`) | `DKK` | 31 | CSV (`;`) | Reference | Business days | `DKK` per 100 units (HTTP 400 `EXTRACT-NOTFOUND` non-business days) | 1999-01-04 | OK · 30 quotes · eff `2026-12-18` · `3876b8c47355` | https://www.nationalbanken.dk/en/what-we-do/stable-prices-monetary-policy-and-the-danish-economy/exchange-rates |
| `BNR` | National Bank of Romania | Romania (`RO`) | Banca Națională a României | `RON` | 37 | XML (annual) | Reference | Business days | `RON` per nominal (`multiplier` attribute) | 2005-07-01 | OK · 36 quotes · eff `2026-12-18` · `16d9ab041470` | https://curs.bnr.ro/ |
| `NBU` | National Bank of Ukraine | Ukraine (`UA`) | National Bank of Ukraine | `UAH` | 42 | JSON | Official | Daily | `UAH` per 1 unit | 1996-09-02 | OK · 41 quotes · eff `2026-12-18` · `36d44dc75799` | https://bank.gov.ua/en/open-data/api-dev |
| `TCMB` | Central Bank of the Republic of Türkiye | Türkiye (`TR`) | TCMB | `TRY` | 23 | XML | Indicative buying (`ForexBuying`) | Business days | `TRY` per nominal (`Unit`) | 2005-01-03 | OK · 22 quotes · eff `2026-12-18` · `a372c58a4171` | https://www.tcmb.gov.tr/wps/wcm/connect/EN/TCMB+EN/Main+Menu/Core+Functions/Exchange+Rate+Policy/Foreign+Exchange+and+Banknotes+Markets/Indicative+Exchange+Rates |
| `BOJ` | Bank of Japan | Japan (`JP`) | Bank of Japan (`FM08` / `FXERD04`) | `JPY` | 2 | CSV | Reference (17:00 JST spot) | Business days | `JPY` per 1 `USD` | 1998-01-05 | OK · 1 quote · eff `2026-12-17` · `2a0341c9945c` | https://www.stat-search.boj.or.jp/info/nme_aphelp_en.html |
| `CFETS` | China Foreign Exchange Trade System (PBOC / CFETS) | China (`CN`) | CFETS / People's Bank of China | `CNY` | 26 | JSON | Reference (central parity) | Business days | Mixed (`XXX/CNY`, `100JPY/CNY`, `CNY/XXX`) | 2016-01-04 | OK · 25 quotes · eff `2026-12-18` · `75b3b61c8c4e` | https://www.chinamoney.com.cn/english/bmkcpr/ |
| `NBK` | National Bank of Kazakhstan | Kazakhstan (`KZ`) | National Bank of Kazakhstan | `KZT` | 49 | XML | Official | Daily | `KZT` per nominal (`quant`) | 2000-01-01 | OK · 48 quotes · eff `2026-12-18` · `d2b90a3a314b` | https://nationalbank.kz/en/exchangerates/ezhednevnye-oficialnye-rynochnye-kursy-valyut |
| `CBA` | Central Bank of Armenia | Armenia (`AM`) | Central Bank of Armenia | `AMD` | 29 | SOAP XML | Average | Business days | `AMD` per nominal (`allowsPrior`) | 2000-01-03 | OK · 28 quotes · eff `2026-12-18` · `f097669a415a` | https://api.cba.am/exchangerates.asmx |
| `NBG` | National Bank of Georgia | Georgia (`GE`) | National Bank of Georgia | `GEL` | 43 | JSON | Official | Daily | `GEL` per nominal (`quantity`) | 2000-01-01 | OK · 42 quotes · eff `2026-12-18` · `f594264f6d30` | https://nbg.gov.ge/en/monetary-policy/currency |
| `RBA` | Reserve Bank of Australia | Australia (`AU`) | Reserve Bank of Australia (Table F11.1) | `AUD` | 20 | CSV | Indicative (16:00 Sydney) | Business days | Quoted units per 1 `AUD` | 2023-01-03 | OK · 19 quotes · eff `2026-12-18` · `2cceb897eeec` | https://www.rba.gov.au/statistics/historical-data.html |
| `BOI` | Bank of Israel | Israel (`IL`) | Bank of Israel (SDMX) | `ILS` | 15 | SDMX-CSV | Reference (`DATA_TYPE=OF00`) | Business days | `ILS` per nominal (`10^UNIT_MULT`) | 2000-01-03 | OK · 14 quotes · eff `2026-12-18` · `44a1bf519dc0` | https://www.boi.org.il/en/economic-roles/markets/exchange-rates/ |
| `NBPB` | Narodowy Bank Polski (Table B) | Poland (`PL`) | NBP | `PLN` | 117 | JSON | Average | Weekly (Wednesdays) | `PLN` per 1 unit (covers `ZWG`) | 2002-01-02 | OK · 116 quotes · eff `2026-12-16` · `070988625c4b` | https://api.nbp.pl/en.html |
| `CNBM` | Czech National Bank (Other Currencies) | Czechia (`CZ`) | CNB | `CZK` | 123 | Pipe TXT | Reference | Monthly (last business day) | `CZK` per nominal (`allowsPrior`, covers `KPW`) | 2004-01-30 | OK · 122 quotes · eff `2026-11-30` · `6c90a6e6856a` | https://www.cnb.cz/en/financial-markets/foreign-exchange-market/fx-rates-of-other-currencies/fx-rates-of-other-currencies/ |
| `CBU` | Central Bank of Uzbekistan | Uzbekistan (`UZ`) | Central Bank of the Republic of Uzbekistan | `UZS` | 75 | JSON | Official | Daily | `UZS` per nominal | 2000-01-01 | OK · 74 quotes · eff `2026-12-18` · `ab2d0118761b` | https://cbu.uz/en/arkhiv-kursov-valyut/ |
| `NBT` | National Bank of Tajikistan | Tajikistan (`TJ`) | National Bank of Tajikistan | `TJS` | 65 | XML | Official | Daily | `TJS` per nominal | 2001-01-01 | OK · 64 quotes · eff `2026-12-18` · `ea23ffff126b` | https://nbt.tj/en/kurs/kurs.php |
| `BNM` | National Bank of Moldova | Moldova (`MD`) | National Bank of Moldova | `MDL` | 41 | XML | Official | Daily | `MDL` per nominal | 2000-01-01 | OK · 40 quotes · eff `2026-12-18` · `610739475dd3` | https://www.bnm.md/en/content/official-exchange-rates |
| `CBAR` | Central Bank of Azerbaijan | Azerbaijan (`AZ`) | Central Bank of the Republic of Azerbaijan | `AZN` | 38 | XML | Official | Business days | `AZN` per nominal (`allowsPrior`) | 2006-01-01 | OK · 37 quotes · eff `2026-12-18` · `66eb3ad278b2` | https://www.cbar.az/currency/rates |
| `BCRA` | Central Bank of Argentina | Argentina (`AR`) | Banco Central de la República Argentina | `ARS` | 33 | JSON | Reference | Business days | `ARS` per 1 unit (`tipoCotizacion`) | 2002-01-11 | OK · 32 quotes · eff `2026-12-18` · `a16a07a586e7` | https://www.bcra.gob.ar/BCRAyVos/catalogo-de-APIs-banco-central.asp |
| `NBRM` | National Bank of North Macedonia | North Macedonia (`MK`) | NBRNM | `MKD` | 32 | JSON | Average (`sreden`) | Daily | `MKD` per nominal | 2000-01-01 | OK · 31 quotes · eff `2026-12-18` · `833916dda482` | https://www.nbrm.mk/kursna_lista-en.nspx |
| `NRB` | Nepal Rastra Bank | Nepal (`NP`) | Nepal Rastra Bank | `NPR` | 23 | JSON | Indicative selling (`sell`) | Daily | `NPR` per nominal (`unit`) | 2015-01-01 | OK · 22 quotes · eff `2026-12-18` · `a87ed5e86d4e` | https://www.nrb.org.np/forex/ |
| `CBBH` | Central Bank of Bosnia and Herzegovina | Bosnia and Herzegovina (`BA`) | CBBH | `BAM` | 18 | JSON | Average (`Middle`) | Daily | `BAM` per nominal (`Units`) | 2000-01-01 | OK · 17 quotes · eff `2026-12-18` · `bf1ed923cc12` | https://www.cbbh.ba/CurrencyExchange/ |
| `INFOREURO` | European Commission (InforEuro) | European Union (`EU`) | European Commission DG BUDG | `EUR` | 151 | JSON | Official monthly accounting | Monthly (1st of month) | Quoted units per 1 `EUR` (`allowsPrior`) | 1999-01-01 | OK · 150 quotes · eff `2026-12-01` · `29e161332ad4` | https://commission.europa.eu/funding-tenders/procedures-guidelines-tenders/information-contractors-and-beneficiaries/exchange-rate-inforeuro_en |

### Terms of use & rate type distinctions
- **Public open-data terms**: All 32 integrated sources are official central bank or EU public statistical publications accessible over HTTPS without registration, API keys, or commercial redistribution blockers.
- **Explicit rate type labeling**: Moneta does **not** conflate official regulatory rates, reference rates, indicative rates, average/middle rates, closing selling rates (`BCB`), indicative buying rates (`TCMB`), or indicative selling rates (`NRB`). Each provider carries an explicit `RateQuotationKind` displayed in the Rate Sources window and preserved in documentation.
- **Non-monetary code filtering**: Precious metals (`XAU`, `XAG`, `XPT`, `XPD`), funds/indexes (`CLF`, `COU`, `TWI`, `CNH`), and defunct redenominated legacy codes (`MRO`, `SLL`, `VEF`, `VEB`, `ZWL`, `MXP`, `BGN` after euro adoption, `VED`) are strictly filtered during parsing.

---

## 4. Studied Institutions Not Integrated (18 — Excluded with Verified Reasons)

These institutions are **not** counted in the 32 operational providers. Each was investigated and tested live before exclusion:

| Country / Territory | Institution | Currency | Reason for Exclusion |
|---|---|---|---|
| United Kingdom | Bank of England | `GBP` | Interactive Statistical Database publishes market spot rates sourced from commercial providers with redistribution permission restrictions; `GBP` is already covered by 31 integrated official central banks. |
| Switzerland | Swiss National Bank (SNB) | `CHF` | SNB data portal terms restrict reuse to non-commercial use, incompatible with Moneta's MIT license; `CHF` is covered by 31 integrated providers. |
| Mexico | Banco de México (Banxico SIE) | `MXN` | SIE REST API requires a personal API token (returns HTTP 400 without token); Moneta does not require online accounts or embed shared keys. `MXN` is covered by 19 integrated providers. |
| South Korea | Bank of Korea (ECOS) | `KRW` | ECOS API requires a personal API key (public `sample` key is capped at 10 rows); `KRW` is covered by 23 integrated providers. |
| Hungary | Magyar Nemzeti Bank (MNB) | `HUF` | Official SOAP endpoint (`arfolyamok.asmx`) returns HTTP 404 over HTTPS and serves SOAP only over cleartext HTTP; excluded on TLS security grounds. `HUF` is covered by 20 integrated providers. |
| Serbia | National Bank of Serbia (NBS) | `RSD` | Official SOAP web service requires registration/commercial subscription; public web page returns HTML errors rather than a structured API. `RSD` is covered by 12 integrated providers. |
| India | Reserve Bank of India / FBIL | `INR` | Official FBIL benchmark feeds require subscription/SFTP; public portal is an Angular SPA without a documented unauthenticated structured API. `INR` is covered by 24 integrated providers. |
| Singapore | Monetary Authority of Singapore (MAS) | `SGD` | Legacy datastore API timed out during live probing; replacement portal returned HTTP 404 on structured endpoints. `SGD` is covered by 24 integrated providers. |
| Hong Kong | Hong Kong Monetary Authority (HKMA) | `HKD` | Public Open API (`monthly-statistical-bulletin`) lags by 3–5 weeks behind daily rates; `HKD` is covered by 24 integrated providers. |
| New Zealand | Reserve Bank of New Zealand (RBNZ) | `NZD` | Public Excel/CSV download endpoints returned HTTP 403 anti-bot challenge; Moneta never bypasses anti-bot gates. `NZD` is covered by 23 integrated providers. |
| South Africa | South African Reserve Bank (SARB) | `ZAR` | `HistoricalExchangeRatesDaily` API ignores date range parameters and returns only the single latest day, failing historical valuation requirements. `ZAR` is covered by 18 integrated providers. |
| United Arab Emirates | Central Bank of the UAE (CBUAE) | `AED` | Rates published as HTML web pages without a documented structured open API; `AED` is covered by 17 integrated providers. |
| Saudi Arabia | Saudi Central Bank (SAMA) | `SAR` | Probed endpoints returned HTTP 404; no documented public unauthenticated structured FX API found. `SAR` is covered by 14 integrated providers. |
| Kyrgyzstan | National Bank of the Kyrgyz Republic (NBKR) | `KGS` | Public XML feed (`daily.xml`) returns only the current day with no historical date parameter; `KGS` is covered by 10 integrated providers. |
| Malaysia | Bank Negara Malaysia (BNM) | `MYR` | Public OpenAPI provides latest rates without a single-call multi-currency historical date table; `MYR` is covered by 19 integrated providers. |
| Iceland | Central Bank of Iceland (CBI) | `ISK` | Endpoint uses HTTP redirects and Icelandic currency names without ISO 4217 codes; `ISK` is covered by 15 integrated providers. |
| United States | US Treasury Fiscal Data | `USD` | Quarterly reporting cadence (90 days) exceeds Moneta's 31-day freshness policy (`RateRules.MaximumAgeDays`). |
| International | IMF SDR Rates | `XDR` | Special Drawing Rights (`XDR`) is a non-monetary unit of account and the feed uses free-text names instead of ISO codes. |

---

## 5. Procedure to Add a New Official Provider

Moneta uses a shared, declarative architecture so adding a new verified official provider requires minimal code:

1. **Verify admission criteria**: official central bank or public institution, HTTPS without redirects, free without shared secrets, structured format, clear quotation convention, historical availability, and compatible reuse terms.
2. **Add enum value**: append the new identifier to `RateProvider` in `src/Moneta.Core/OfficialRates.cs` (never renumber existing enum values — SQLite caches persist integer provider IDs).
3. **Declare metadata**: add a single `Make(...)` entry to `RateProviders.Entries` in `src/Moneta.Core/RateProviders.cs` specifying `Id`, `ReferenceCurrency`, `Earliest`, `Coverage`, `Endpoint`, `QuotationKind`, `Frequency`, `Direction`, `CountryCode`, `OfficialUrl`, and any transport flags (`AllowsPriorEffectiveDate`, `NotFoundMeansUnavailable`, `NoContentMeansUnavailable`, `DisableCompression`, `SoapAction`, `PostBody`, `LookbackDays`).
4. **Add parser**: add a compact parser method in `src/Moneta.Infrastructure/ExchangeRates/OfficialRateParsers.International.cs` using shared helpers (`LoadSafeXml`, `RateRules.ParseOfficialDecimal`, `IsExcludedNonMonetary`, `RequirePublication`), and wire it into `ParseInternational`.
5. **Localize**: add `RateSources.Bank.<ID>`, `RateSources.Terms.<ID>`, and (if new) `RateSources.Country.<CC>` across all 15 `.resx` files in `src/Moneta.Localization/Resources/`.
6. **Add deterministic fixture & contract test**: capture a minimal documented official fixture in `tests/Moneta.Tests/Fixtures/OfficialRates/`, add its `FixtureSpec` to `Mission38RateProviderTests`, and perform a live HTTPS verification before marking the provider operational.
