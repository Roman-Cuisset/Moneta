<p align="right"><sub><a href="README.fr.md">Français</a></sub></p>

<p align="center">
  <img src="assets/branding/moneta-128.png" width="96" height="96" alt="Moneta logo">
</p>

<h1 align="center">Moneta</h1>

<p align="center">
  <strong>Your accounts, spending, and budgets — simply.</strong><br>
  A local-first Windows application for personal finances.
</p>

<p align="center">
  <a href="https://github.com/Roman-Cuisset/Moneta/releases/download/v0.8.0/Moneta-0.8.0-win-x64.exe"><strong>Download Moneta 0.8.0 Alpha for Windows</strong></a><br>
  <sub>Windows 11 x64 · standalone installer · .NET runtime included · no SDK required</sub>
</p>

<p align="center">
  <a href="https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.8.0"><img alt="Status: Alpha" src="https://img.shields.io/badge/status-alpha-b45309?style=flat-square"></a>
  <a href="https://github.com/Roman-Cuisset/Moneta/releases"><img alt="Latest public version" src="https://img.shields.io/github/v/release/Roman-Cuisset/Moneta?include_prereleases&amp;label=version&amp;style=flat-square&amp;color=0e7490"></a>
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-2ea44f?style=flat-square"></a>
  <img alt="Platform: Windows 11 x64" src="https://img.shields.io/badge/platform-Windows%2011%20x64-0b1f3a?style=flat-square">
  <a href="https://github.com/Roman-Cuisset/Moneta/releases"><img alt="Total GitHub release asset downloads" src="https://img.shields.io/github/downloads/Roman-Cuisset/Moneta/total?label=downloads&amp;style=flat-square&amp;color=475569"></a>
</p>

<p align="center">
  <a href="https://moneta-site.pages.dev">Official website</a> ·
  <a href="https://github.com/Roman-Cuisset/Moneta/releases">All releases</a> ·
  <a href="docs/releases/0.8.0.md">What’s new</a> ·
  <a href="docs/GUIDE-DE-PREMIERE-UTILISATION.md">First-use guide</a> ·
  <a href="docs/ALPHA_GUIDE.md">Alpha guide</a> ·
  <a href="CHANGELOG.md">Changelog</a>
</p>

Moneta brings your accounts, operations, currencies, budgets, and backups together in one desktop application. Your financial documents remain local files that you choose and control — no online account is required.

The downloads badge counts GitHub release assets across all versions, including technical assets. One person may download several assets.

## New in 0.8.0 Alpha

- **Extra fields & decimal expressions (SQLite schema 14).** Per-folder ordered definitions (text, number, date, boolean, stable UUIDs), `F3` entry, optional register columns, previewed batch edits, optional JSON export in CSV/XLSX, and safe bounded decimal formulas (`abs`, cycle/division-by-zero rejection).
- **Payee templates & category workflows.** `F10` quick load combining templates and recent account history, reordering/moving unreferenced categories, confirmed subcategory promotion, and previewed UTF-8 exchange.
- **Investment portfolios & net worth.** Multiple portfolios, 7 instrument types, buys, sells, dividends, fees, deposits/withdrawals, same-currency transfers, splits, **FIFO** & **weighted average cost**, linked bank settlement with no double counting, manual/CSV quotes, historical valuation, and dashboard integration.
- **Manual FX rate per transfer.** Dedicated dialog with exact decimal conversion, inverse rate preview, explicit confirmation, and declared manual source separate from official estimates.
- **Advanced search, register layouts & charts.** Inclusive Extra filters (`≥`, `≤`, **Contains**), matching split category/subcategory, shared export predicates, Debit/Credit or signed-amount columns, optional running native balance, `F4` compact/detailed toggle, named report chart templates (ordinary documents), and print preview/PDF export for all 6 report chart modes and both investment overview charts.
- **Save activity & SQLite technical-file lifecycle.** Indeterminate save indicator, clarified `WriteFailed` message, Windows `Hidden` attribute on active `-wal`/`-shm` files, empty `.lock` cleanup on close with legacy non-empty marker and ACL compatibility, safe release with concurrent readers, recovery WAL preservation, and same-directory `File.Move(overwrite: true)` atomic export replacement. 15 languages × **3,156 keys**.

[Release notes](docs/releases/0.8.0.md) · [Investments guide](docs/INVESTMENTS.md) · [Additional fields](docs/ADDITIONAL_FIELDS.md) · [Manual FX rates](docs/MANUAL_EXCHANGE_RATES.md) · [Mission 49 report](docs/MISSION_49_REPORT.md)

## New in 0.7.1 Alpha

- **Save/lock race fixed (`UseCommit` / `CommitEpoch` / `SaveOutcome`).** Eliminates false authentication/corruption errors when locking occurs after a durable disk save, prevents plaintext retention after lock, clears obsolete pre-save drafts, and refuses stale pre-save drafts from overwriting committed saves.
- **Binary draft format v2 (`MONETADR`).** Eliminates Base64 overhead from sealed in-memory drafts (~47.9 MiB → ~64 MiB effective raw capacity within the 64 MiB ceiling), with strict truncation/length validation and pre-checks before admitting oversized attachments.
- **Recoverable financial modals (`IRecoverableModal`).** Preserves unvalidated edits across 7 financial modal dialogs (`TransactionWindow`, `TransferWindow`, `ReconciliationWindow`, `BudgetEditorWindow`, `ScheduleEditorWindow`, `RulesWindow`, `LoanWindow`) without ever capturing secrets or auto-submitting on unlock.
- **Reliability & 15-language messages.** Disposes `CancellationTokenSource` properly in `MainWindow.Security.cs`, cancels/closes `BackupHistoryWindow` immediately on lock, snapshots `IsProtected`/`SessionGeneration` in `MainWindow.Backups.cs`, and adds 7 NFC-normalized security messages across all 15 languages.

[Release notes](docs/releases/0.7.1.md) · [First-use guide](docs/GUIDE-DE-PREMIERE-UTILISATION.md) · [Mission 45 report](docs/MISSION_45_REPORT.md)

## New in 0.7.0 Alpha

- **Optional local encryption (`MONETASE v1`).** Protect folders at creation or on a copy (`Accounts → Security Center`) using standard .NET primitives: `AES-256-GCM` (16-byte tag), `PBKDF2-HMAC-SHA-256` (1,200,000 iterations, 32-byte salt), and `HKDF-SHA-256` with fresh keys and nonces per write. SQLite runs strictly in volatile memory with no plaintext WAL, SHM, or journal on disk. **There is no password recovery.**
- **True locking & sealed in-memory drafts.** Manual lock (`Ctrl+Shift+L`), configurable inactivity timeout (10 minutes default), Windows session lock (`Win+L`), and suspend. Views, secondary windows, and workspace plaintext references are purged on lock. Pending edits (including quick entry, attachments, and full Undo/Redo history) are sealed in RAM before locking (64 MiB limit; volatile on hard crash or power loss).
- **Authenticated protected backups.** Integrated `AES-256-GCM`-authenticated manifest, salt-family history, verified rotation, explicit `Unverified` / `RotationIncomplete` alerts, and verified restore to a new copy. Old backups keep their original password across password changes.
- **Internal attachments (SQLite schema 12).** `STRICT` `Attachments` table with `SHA-256` verification, add/rename/remove, warned export, and voluntary external open via a private temporary directory cleaned on lock, exit, and next startup (PDF, PNG, JPEG, WebP; 16 MiB/file, 128 MiB total, 4,096 max; 256 MiB protected folder limit).
- **Exact loan schedules & release notes.** Per-installment exact principal/interest/insurance/fee amounts (`ScheduleAmountSeries` / `TermsAt`), sans-serif `ReleaseNotesDocument` font stack with CJK fallbacks, 131 new localized keys across all 15 languages, and `en-US` typo fix (`The original is retained.`).
- **Schema 12 & preferences 8 migration.** Opening a 0.6.0 (schema 11) file creates a migrated copy and a verified pre-migration backup while preserving the original bit-for-bit.

[Release notes](docs/releases/0.7.0.md) · [Security architecture](docs/SECURITY_ARCHITECTURE.md) · [Threat model](docs/THREAT_MODEL.md) · [Encrypted storage](docs/ENCRYPTED_STORAGE.md)

## New in 0.6.0 Alpha

- **15 offline languages & independent regional formats.** French, English, Russian, German, Spanish, Italian, Portuguese, Polish, Belarusian, Ukrainian, Dutch, Czech, Simplified Chinese, Japanese, and Turkish (2,877 keys per language, 43,155 strings). Interface language is separate from number/date formatting, native currencies, and FX providers.
- **154 currencies & 32 official FX sources.** 152 multi-source currencies, 11,714 theoretically convertible single-provider pairs out of 11,781, and `CurrencyHistory` guards on official introduction dates (`ZWG`, `XCG`, `SLE`, `VES`, `MRU`, `STN`, `BYN`…).
- **Financial dashboard & advanced reports.** Net worth, assets, liabilities, income, expenses, savings rate, monthly averages, FX decomposition, 6 native WPF chart modes, payee/method groupings, and explicit completion of missing cache-only comparison rates.
- **BankPerfect quick duplication.** Single-clicking an ordinary transaction prefills all seven quick-entry fields without modifying the original.
- **Advanced budgets, forecasts & scenarios.** Monthly, annual (exact Jan–Dec split), and custom budgets, income targets, configurable alerts, explicit gross vs credit/refund handling, combined forecasts without unverified deductions, and isolated what-if scenario simulation.
- **Loan simulator (`Ctrl+L`) & local categorization rules.** Constant payment, constant principal, and zero-interest amortization, early repayments, duplicate-safe schedule generation, and a 100% local language-independent rule engine integrated into quick entry, detailed entry, bank import, and atomic batch apply.
- **Schema 11 migration.** Opening a 0.5.0 (schema 10) file creates a migrated copy and a verified pre-migration backup while keeping the original file untouched.

[Release notes](docs/releases/0.6.0.md) · [Planning, loans & rules](docs/PLANNING_LOANS_RULES.md) · [Financial analytics](docs/FINANCIAL_ANALYTICS.md)

## New in 0.5.0 Alpha

- **Currencies and rates.** Select active currencies from 154 codes. Choose a primary source and an optional fallback per pair from six official providers.
- **Bank imports.** Preview CSV, QIF, and OFX/QFX records, check duplicates, and reuse import profiles.
- **Export and print.** Export the saved register to CSV, Excel, QIF, OFX, or PDF. Check the print preview before printing.
- **Bank details and quick entry.** Store, copy, and print structured bank details. Autocomplete matches references across case and accents and supports repeated selections.

[Release notes](docs/releases/0.5.0.md) · [New screenshots](docs/screenshots/README.md)

## New in Alpha 0.4.0

- **Modern Windows interface and quick entry.** Rounded windows, harmonised drop-down lists and folders. The empty **Subcategory** field stays clean and subdued until a category offers subcategories, then enables itself automatically. The amount calculator button uses a vector icon matching the calendar button.
- **Modernised calculator.** Compact four-column keypad, × ÷ − + symbols, comma or point according to the language, right-aligned results, long expressions and keyboard support. `=` uses the accent colour; **Use this result** only appears when the calculator is opened from an amount field.
- **Accounts and multiple currencies.** Protected account properties, archiving and reactivation. Official rates apply per pair: CBR for EUR/RUB, NBRB for EUR/BYN and NBRB or CBR for RUB/BYN. **Account total** consolidates native balances with the actual rate date. Automatic startup refresh is enabled by default; a stored opt-out is preserved.
- **Advanced operations.** Copy, cut, paste, duplicate and move; edit or replace a field over a selection with preview; batch entry; exact split across categories and subcategories; convert to a linked transfer with fees; multicurrency transfers; schedules and templates; undo and redo before **Ctrl+S**.
- **Reference catalogues.** One window manages categories, subcategories, payees and payment methods with usage counters, merge with consequences and protected deletion.
- **Search, register and reports.** Multi-account statement with checkbox selection, saved named filters, customisable columns, and a hierarchical **Flow categories** multi-selector that filters tables, calendars and charts without changing account balances.
- **Tools.** Standalone or integrated calculator, local notes, optional per-account cheque numbering and backup history.

## A look at Moneta

<p align="center">
  <img src="docs/screenshots/moneta-light.png" alt="Moneta account register in the light theme" width="900">
</p>
<p align="center"><sub>The account register in the light theme, with the corrected quick entry and modernised calculator button. The screenshot uses a fictional demonstration document; the interface is in French.</sub></p>

<p align="center">
  <img src="docs/screenshots/moneta-dark.png" alt="Moneta account register in the dark theme" width="900">
</p>
<p align="center"><sub>The same register in the dark theme.</sub></p>

See the [screenshot gallery](docs/screenshots/README.md) for account properties, multicurrency totals, references, multi-account search, reports with category selection, split, find and replace, and the calculator.

## What Moneta helps you do

### Accounts and everyday operations

Keep several accounts in one document, record income and expenses, organise entries by category and payee, and link transfers between accounts. Mark operations as cleared and reconcile an account against its statement when you close a period. Manage categories, subcategories, payees and payment methods in a dedicated window; search across several accounts; save named filters and customise register columns. Copy, cut, paste, duplicate, edit or replace fields in batch, split an entry across categories, convert an entry into a linked transfer and schedule recurring operations.

### Several currencies, one clear view

Hold accounts in **EUR**, **BYN**, and **RUB**, and keep every amount in its native currency. Official NBRB and CBR rates can be looked up by date and cached for offline use. Converted balances and report values are estimates; the original operations are never rewritten. The account total converts exact values and rounds once.

### Budgets and reports

Set monthly budgets by account and category, then compare planned and actual amounts. Reports cover cash flow, category breakdowns, charts, balances at a date, forecasts, and frozen snapshots that can be replayed later. The multi-category selector filters flows without altering account balances.

### Tools

Open **Tools → Calculator** (`Ctrl+Shift+C`) for standalone calculations, or use the calculator button beside any amount field. Keep local notes in **Tools → Notes** (`Ctrl+Shift+N`). Configure optional cheque numbering per account; existing operations are never renumbered.

### Backups, recovery and migration

Create a manual backup with its manifest, enable versioned automatic backups after saving or once a day, and restore to a new file after verification. Keep the backup and its manifest together. Backups are not encrypted, so store them on a protected drive.

### BankPerfect import

Open BankPerfect V5 documents that fall within the supported scope and convert them into a new `.moneta` file. The original is left untouched. Compatibility is deliberately partial: the current scope covers a tested subset of EUR documents written by BankPerfect 8.0.0.373, and unsupported files are refused rather than approximated. [Qualified scope and limits](docs/BANKPERFECT_QUALIFICATION_10E.md) (French).

### Updates without leaving the app

**Help → Check for updates…** displays the signed release notes and can download and install a new version from inside Moneta. You decide when to install. The automatic check at startup can be disabled in the options.

### Your data stays with you

Moneta does not require an online account and does not send your financial documents to a server. Network access is limited to the official exchange-rate endpoints and the signed update channel. You can work offline; rates already cached remain available.

## Install, first steps and upgrade

1. Download **[Moneta-0.7.0-win-x64.exe](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.7.0/Moneta-0.7.0-win-x64.exe)** and run it. It installs for your Windows user account with the .NET runtime included.
2. Open **Moneta** from the Start menu.
3. To explore without creating a document, choose **Fichier → Mode démonstration**. The demo uses fictional data and cannot save financial changes.
4. To start your own document, choose **Fichier → Nouveau dossier**, then **Comptes → Ajouter un compte**.
5. Press **Ctrl+S** to save and choose where the `.moneta` file will live.

To import a compatible BankPerfect document, use **Fichier → Importer → BankPerfect (.bp)…**.

The application is available in French and US English; the menu names above are shown in French.

From Alpha 0.3.0, choose **Help → Check for updates**, or close Moneta and run the official installer. Alpha 0.1.0 must first follow the [manual upgrade to 0.2.0](docs/releases/0.2.0.md). Make a verified backup before upgrading.

**Schema 12 and migration from 0.6.0.** Opening a schema 11 document creates a separate schema 12 copy after a verified pre-migration backup and an integrity check. Keep the original to reopen it in 0.6.0. Local preferences move to schema 8 and add `AutoLockMinutes` (default `10`).

The 0.7.0 installer has Authenticode status `NotSigned`. Windows may show a SmartScreen warning about an unknown publisher. Moneta verifies the signed update catalogue (ECDSA P-256) and checks the installer digest. For manual installation, compare the file with the published [SHA-256 checksum](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.7.0/SHA256SUMS.txt).

## 0.7.0 Alpha

Moneta is usable, but still in Alpha. **Windows 11 x64** is the only qualified target, and its interface is available in **15 offline languages**. Encryption is optional and has no password recovery. Capacity limits in v1: 256 MiB protected folder, 16 MiB per attachment, 128 MiB total attachments, 4,096 attachments max, 64 MiB sealed in-memory drafts. Some features may still change. The installer is not yet Authenticode-signed, and no external third-party cryptographic certification has been performed.

Planned for 0.8.0: portfolio tracking, further BankPerfect functional parity, and storage architecture review for larger folders. [Roadmap](docs/ROADMAP.md) (French).

Try Moneta with a fictional document first, keep independent backups, and verify a restore before using it with important data.

## Languages

The current public release (**0.5.0 Alpha**) is available in **French** and **US English**. Choose **Tools → Options → Language** in English or **Outils → Options → Langue** in French to switch immediately, then save to keep your preference on the next launch.

**In preparation for 0.6.0 Alpha (on `main`):** Moneta expands to **15 embedded offline languages** — Français, English, Русский, Deutsch, Español, Italiano, Português, Polski, Беларуская, Українська, Nederlands, Čeština, 简体中文, 日本語, and Türkçe — with independent regional number/date formats and **32 verified official exchange-rate providers** covering all 154 ISO 4217 currencies. These additions are not yet part of the published 0.5.0 installer. [Languages, regional formats & translation guide](docs/LOCALIZATION.md) · [Official rate providers](docs/OFFICIAL_RATE_PROVIDERS.md)

## Documentation and feedback

- [Alpha guide](docs/ALPHA_GUIDE.md) — installation, first steps, migration and recovery (French).
- [Technical documentation](docs/) — architecture, file formats, BankPerfect import and reports (French).
- [Changelog](CHANGELOG.md) and [release notes](docs/releases/0.5.0.md).
- [Report an issue](https://github.com/Roman-Cuisset/Moneta/issues).
- [Earlier technical README](README_ARCHIVE.md) — detailed mission-by-mission verification record (French).

Bug reports and precise feedback are welcome. Please do not attach real financial documents or personal data to an issue.

## License

Moneta is released under the [MIT License](LICENSE). Copyright © 2026 Roman Cuisset.

Third-party components retain their own licenses and notices. The BankPerfect V5 codec notice is in [src/Moneta.BankPerfect/THIRD-PARTY-NOTICE.md](src/Moneta.BankPerfect/THIRD-PARTY-NOTICE.md); other notices ship with the installer.

Moneta is an independent project inspired by [BankPerfect](https://chelly.net/bankperfect/). It is not an official BankPerfect release and is not affiliated with or endorsed by BankPerfect or its author.

<p align="center"><sub><a href="README.fr.md">Français</a> · <a href="https://github.com/Roman-Cuisset/Moneta/releases">All releases</a> · <a href="LICENSE">MIT License</a></sub></p>
