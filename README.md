<div align="center">

<p align="right"><sub><a href="README.fr.md">Français</a></sub></p>

<img src="assets/branding/moneta-128.png" width="88" height="88" alt="Moneta logo">

# Moneta

**Your accounts, spending, budgets, and investments — local and private.**

A free, offline-first Windows application for personal finances.<br>
Your financial documents stay local `.moneta` files that you control — no online account required.

<br>

**[⬇ Download Moneta 0.9.0 Beta for Windows](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.9.0/Moneta-0.9.0-win-x64.exe)**<br>
<sub>Windows 11 x64 · standalone installer · .NET 10 runtime included · no SDK required</sub>

<p>
  <a href="https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.9.0"><img alt="Status: Beta" src="https://img.shields.io/badge/status-beta-0284c7?style=flat-square"></a>
  <a href="https://github.com/Roman-Cuisset/Moneta/releases"><img alt="Latest public version" src="https://img.shields.io/github/v/release/Roman-Cuisset/Moneta?include_prereleases&amp;label=version&amp;style=flat-square&amp;color=0e7490"></a>
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-2ea44f?style=flat-square"></a>
  <img alt="Platform: Windows 11 x64" src="https://img.shields.io/badge/platform-Windows%2011%20x64-0b1f3a?style=flat-square">
  <a href="https://github.com/Roman-Cuisset/Moneta/releases"><img alt="Total GitHub release asset downloads" src="https://img.shields.io/github/downloads/Roman-Cuisset/Moneta/total?label=downloads&amp;style=flat-square&amp;color=475569"></a>
</p>

**[Website](https://moneta-site.pages.dev)** &nbsp;·&nbsp; **[All Releases](https://github.com/Roman-Cuisset/Moneta/releases)** &nbsp;·&nbsp; **[What’s New](docs/releases/0.9.0.md)** &nbsp;·&nbsp; **[First-Use Guide](docs/GUIDE-DE-PREMIERE-UTILISATION.md)** &nbsp;·&nbsp; **[Changelog](CHANGELOG.md)**

<sub>The downloads badge counts GitHub release assets across all versions, including technical assets — not distinct users.</sub>

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/moneta-dark.png">
  <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/moneta-light.png">
  <img src="docs/screenshots/moneta-light.png" width="900" alt="Moneta account register displaying a fictional demonstration document">
</picture>

<sub>Account register adapting automatically to GitHub light and dark themes. Shown with fictional demonstration data (French interface).</sub>

</div>

<br>

> Personal finance software shouldn't require a cloud account, a subscription, or sending your bank history to a third party.
>
> **Moneta** brings everyday accounting, multi-currency balances, budgets, investments, and encrypted local backups together in a native Windows desktop app.

<br>

## Key Features

| Area | What Moneta gives you |
| --- | --- |
| **Accounts & Operations** | Multiple accounts in one document, quick entry with calculator and `F10` payee templates, linked transfers, reconciliation, exact category splits, recurring schedules, batch edit/replace, custom extra fields (`F3`), decimal formulas, compact/detailed register toggle (`F4`), and Undo/Redo before `Ctrl+S`. |
| **Multi-Currency & Official Rates** | **154 ISO 4217 currencies** with **32 live-verified official FX providers** (strict single-provider conversion — never chained across sources). Rates are cached for offline use, and transfers support an explicit manual FX rate with inverse preview. Original amounts are never rewritten. |
| **Budgets, Reports & Charts** | Monthly, annual, and custom budgets with income targets and alerts; cash-flow and category breakdowns; forecasts and isolated what-if scenarios; loan simulator (`Ctrl+L`); net-worth dashboard; **6 native WPF chart modes**, named chart templates (ordinary documents), print preview, and PDF export. |
| **Investments & Portfolios** | Multiple portfolios per document with **7 instrument types**, buys, sells, dividends, fees, deposits/withdrawals, splits, and same-currency transfers. **FIFO** and **weighted average cost**, linked bank settlement with no double counting, manual or previewed CSV quotes, and historical valuation. |
| **Import & Export** | Preview bank statements (**CSV, QIF, OFX/QFX**) with duplicate checks and reusable profiles. Export registers, reports, and investments to **CSV, XLSX, QIF, OFX, or PDF**. Partial **BankPerfect V5** import for supported EUR documents (leaves the original untouched). |
| **Optional Local Encryption** | Protect folders at creation or on a copy with **`MONETASE v1`** (`AES-256-GCM`, `PBKDF2-HMAC-SHA-256` with 1,200,000 iterations, `HKDF-SHA-256`). SQLite runs strictly in memory when protected — no plaintext WAL/SHM on disk. Manual/inactivity/`Win+L`/suspend locking with sealed in-memory drafts (`MONETADR v2`). **No password recovery.** |
| **Backups & Recovery** | Manual and automatic versioned backups with integrity manifests (authenticated `AES-256-GCM` manifests for protected folders). Verified restore always writes to a new copy. Schema upgrades migrate to a separate copy and keep the original bit-for-bit intact. |
| **Local & Offline** | No account, no cloud sync, no telemetry. Network access is limited to official FX endpoints and the signed update channel. Everything works offline with cached rates. |
| **15 Offline Languages** | **Français, English, Русский, Deutsch, Español, Italiano, Português, Polski, Беларуская, Українська, Nederlands, Čeština, 简体中文, 日本語, Türkçe** — 3,164 keys each (47,460 strings), fully embedded, with independent regional number and date formats. |

<br>

## Visual Tour

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/moneta-reports.png" alt="Moneta reports and charts window with fictional data"><br>
      <sub>Reports, budgets, and charts</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/moneta-totals.png" alt="Moneta multi-currency account total window with fictional data"><br>
      <sub>Multi-currency account total</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/currencies-en.png" alt="Moneta active currencies selector in English"><br>
      <sub>Active currencies selector (154 codes)</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/statement-import-en.png" alt="Moneta bank statement import preview in English"><br>
      <sub>Bank statement import preview</sub>
    </td>
  </tr>
</table>

<p align="center"><sub>All screenshots use fictional test data. See the full <a href="docs/screenshots/README.md">screenshot gallery</a> for additional views (calculator, split, references, search, print preview).</sub></p>

<br>

## Quick Start

**Target platform:** Windows 11 x64.

1. **Download** **[Moneta-0.9.0-win-x64.exe](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.9.0/Moneta-0.9.0-win-x64.exe)** from the [v0.9.0 release](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.9.0).
2. **Verify the checksum** against the published [SHA256SUMS.txt](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.9.0/SHA256SUMS.txt):
   ```powershell
   Get-FileHash -Algorithm SHA256 -LiteralPath '.\Moneta-0.9.0-win-x64.exe'
   ```
   Expected SHA-256: `2fd40fc6f3d76be4caa415d423e2c45abaae18db65e6b7d525602214ed89f37d`
3. **Install & launch.** Run the installer (per-user install in `%LOCALAPPDATA%\Programs\Moneta`, .NET 10 runtime included), then open **Moneta** from the Start menu.
4. **Explore safely (Demo mode).** Choose **File → Demo mode** (*Fichier → Mode démonstration*) to browse fictional data without saving changes.
5. **Create your document.** Choose **File → New folder**, add an account via **Accounts → Add account**, and save with **`Ctrl+S`**.

For a full walkthrough, see the [First-use guide](docs/GUIDE-DE-PREMIERE-UTILISATION.md) (French).

> [!IMPORTANT]
> **Upgrading from Moneta 0.7.1 Alpha:** please close Moneta 0.7.1, download and run **`Moneta-0.9.0-win-x64.exe`** manually once (after verifying its SHA-256 above), **without uninstalling first**. Your `.moneta` folders and preferences are preserved, and future updates can use the in-app updater again.

> [!WARNING]
> **SmartScreen & installer signing.** The 0.9.0 Beta installer is currently **not Authenticode-signed** (`NotSigned`). Windows SmartScreen may display an unknown-publisher warning. Do **not** disable SmartScreen or Microsoft Defender — verify the SHA-256 checksum above before installing manually. The built-in updater (**Help → Check for updates…**) verifies an **ECDSA P-256** signed catalog (`moneta-update.json`) and checks the installer digest.

> [!NOTE]
> **Beta status & important limits.** Moneta **0.9.0 Beta** is a pre-release — not yet 1.0.0 Stable. Try it with fictional data first and keep independent backups.
> - **No password recovery:** forgetting the passphrase of a protected folder or encrypted backup results in permanent loss of access.
> - **v1 capacity limits:** 256 MiB protected folder, 16 MiB per attachment, 128 MiB total attachments, 4,096 attachments max, 64 MiB sealed in-memory drafts.
> - **No external security certification:** encryption uses standard .NET primitives and automated testing, with no independent third-party audit.
> - **Partial BankPerfect import:** supports a qualified subset of EUR BankPerfect V5 files (8.0.0.373); unsupported files are refused rather than approximated.
> - **Schema migration (0.7.x → 0.9.0):** opening a schema 12/13 file creates a **migrated schema 14 copy** with a verified pre-migration backup while keeping the original intact bit-for-bit. Files from 0.8.0–0.8.2 open directly without migration.
> - **Planned before 1.0.0 Stable (M58–M60):** in-place transparent migration with 30-day verified retention and schema 15, multilingual installer, native review of the remaining 13 languages, full keyboard/screen-reader/multi-DPI/8 GiB hardware qualification, and RC testing.

<br>

## Technical Overview

```mermaid
flowchart LR
    UI["WPF UI (15 languages)"] --> Domain["Exact Decimal Engine & Rules"]
    Domain --> FX["FX Engine (32 Official Sources)"]
    Domain --> Storage["SQLite Schema 14"]
    Storage --> Plain["Ordinary .moneta + WAL/Manifest"]
    Storage --> Enc["Protected MONETASE v1 (In-Memory SQLite + AES-256-GCM)"]
    UI --> Update["ECDSA P-256 Update Check"]
```

<details>
<summary><b>Architecture & security details</b></summary>

<br>

- **Runtime & UI:** C# / .NET 10, native WPF desktop application (no Electron, no WebView shell).
- **Local database:** SQLite **schema 14** (`STRICT` tables where applicable, internal attachments with `SHA-256` verification, investment portfolios, extra fields). Active `-wal`/`-shm` files receive the Windows `Hidden` attribute when permissions allow; empty `.lock` markers are cleaned up on close (legacy non-empty markers and ACL fallbacks preserved).
- **Exact financial arithmetic:** Amounts are stored in native integer minor units and computed with exact decimal operands and explicit rounding rules — no binary floating-point drift.
- **Optional encryption (`MONETASE v1`):** `AES-256-GCM` (16-byte tag), `PBKDF2-HMAC-SHA-256` (1,200,000 iterations, 32-byte salt), and `HKDF-SHA-256` with fresh keys and nonces on every write. When protected, SQLite operates strictly in volatile memory (no plaintext WAL, SHM, or journal on disk). Sealed drafts use binary format **`MONETADR v2`** (64 MiB ceiling, volatile on hard crash/power loss).
- **Exchange rates:** 32 live-verified official central-bank/institutional providers, single-provider cross calculation only (no chaining across providers or dates), `CurrencyHistory` guards on official ISO 4217 introduction dates.
- **Backups & atomic writes:** Versioned backups with `.manifest.json` (ordinary) or embedded `AES-256-GCM` authenticated manifests (protected). Atomic export replacement uses same-directory `File.Move(overwrite: true)`.
- **Signed updates:** In-app updater verifies an ECDSA P-256 signature on `moneta-update.json` and the installer SHA-256 before launching `Moneta.UpdateHost.exe` after user confirmation.

</details>

<br>

## Documentation & Releases

| Topic | Resources |
| --- | --- |
| **Releases & History** | [0.9.0 Beta release notes](docs/releases/0.9.0.md) · [All releases](https://github.com/Roman-Cuisset/Moneta/releases) · [CHANGELOG.md](CHANGELOG.md) · [Archive README](README_ARCHIVE.md) |
| **Getting Started** | [First-use guide](docs/GUIDE-DE-PREMIERE-UTILISATION.md) (FR) · [Alpha guide](docs/ALPHA_GUIDE.md) (FR) · [Roadmap](docs/ROADMAP.md) (FR) |
| **Features** | [Investments](docs/INVESTMENTS.md) · [Extra fields](docs/ADDITIONAL_FIELDS.md) · [Manual FX rates](docs/MANUAL_EXCHANGE_RATES.md) · [Planning, loans & rules](docs/PLANNING_LOANS_RULES.md) · [Analytics](docs/FINANCIAL_ANALYTICS.md) |
| **Import, Export & Search** | [Bank statements](docs/BANK_STATEMENT_IMPORT.md) · [Exports & printing](docs/EXPORTS_AND_PRINTING.md) · [Search & filters](docs/SEARCH_AND_FILTERS.md) · [BankPerfect scope](docs/BANKPERFECT_QUALIFICATION_10E.md) |
| **Security & Architecture** | [Security architecture](docs/SECURITY_ARCHITECTURE.md) · [Threat model](docs/THREAT_MODEL.md) · [Encrypted storage](docs/ENCRYPTED_STORAGE.md) · [Automatic backups](docs/AUTOMATIC_BACKUPS.md) · [Architecture](docs/ARCHITECTURE.md) · [File formats](docs/FILE_FORMATS.md) |
| **Languages & Rates** | [Localization (15 languages)](docs/LOCALIZATION.md) · [Official FX providers (32)](docs/OFFICIAL_RATE_PROVIDERS.md) |

<br>

## Project, License & Feedback

Moneta is an independent open-source project inspired by [BankPerfect](https://chelly.net/bankperfect/). It is not an official BankPerfect release and is not affiliated with or endorsed by BankPerfect or its author.

- **License:** [MIT License](LICENSE) — Copyright (c) 2026–2027 Roman Cuisset.
- **Third-party notices:** Third-party components retain their own licenses and notices. See [src/Moneta.BankPerfect/THIRD-PARTY-NOTICE.md](src/Moneta.BankPerfect/THIRD-PARTY-NOTICE.md) for the BankPerfect V5 codec notice; other notices ship with the installer.
- **Bug reports & feedback:** [Open an issue](https://github.com/Roman-Cuisset/Moneta/issues). **Never attach real financial documents or personal data to an issue.**

<br>

<div align="center">
<sub><a href="README.fr.md">Français</a> · <a href="https://moneta-site.pages.dev">Website</a> · <a href="https://github.com/Roman-Cuisset/Moneta/releases">Releases</a> · <a href="CHANGELOG.md">Changelog</a> · <a href="LICENSE">MIT License</a></sub>
</div>
