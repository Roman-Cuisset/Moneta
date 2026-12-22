# Official Exchange Rate Contract Fixtures (Mission 38)

Captured live over HTTPS (Windows Schannel TLS, `AllowAutoRedirect = false`, `UseCookies = false`) on **2026-12-21** directly from each central bank or official institution endpoint configured in `src/Moneta.Core/RateProviders.cs`.

These fixtures enable deterministic, offline unit and contract testing without depending on live external central bank availability.

- `BNR.xml`: trimmed from the full 2026 annual XML file (`nbrfxrates2026.xml`) to the XML header plus the last two `<Cube date="...">` nodes (`2026-12-18`, `2026-12-21`).
- `RBA.csv`: trimmed from the multi-year F11.1 table (`f11.1-data.csv`) to the 11 header lines plus the last five data rows (`2026-12-15` through `2026-12-21`).
- All other 24 fixtures are verbatim single-publication responses from their respective official endpoints.
