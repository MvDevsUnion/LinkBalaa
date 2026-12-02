# LinkBalaa · ލިންކު ބަލާ

a simple server side app to verify links for the elderly to prevent phishing attempts. 

<p align="center">
    <img src="screen.png" alt="LinkBalaa home screen: the brand, a link field and a search button" width="420">
</p>

`.NET 10 · Razor Pages · Minimal API · SQLite` · no client-side JavaScript required

## Quick start

```bash
./setup.sh
```

hackermayn method

```bash
./setup.sh local      # dotnet run
./setup.sh docker     # build an image and run the container
```

## How it works

```
input → canonicalize → cached? → follow redirects (manual, ≤ 8 hops)
      → every hop checked against the private/reserved IP blocklist
      → final host matched against whitelist.txt → allowed / not allowed
```

The input is **not** trusted and is never required to be on the list. Only the
destination is. Paths are irrelevant: the list is domains, and every path on an allowed
host is allowed.

## API

```http
POST /api/v1/check
Content-Type: application/json

{ "url": "https://bit.ly/xyz" }
```

```json
{
  "input": "https://bit.ly/xyz",
  "verdict": "safe",
  "finalUrl": "https://example.com/promo",
  "reason": null,
  "checkedAt": "2026-12-02T10:00:00+00:00",
  "cached": false
}
```

`verdict` is `safe`, `unsafe` or `unknown` — the API keeps these stable, English values
even though the page renders them in Dhivehi. `400` for an invalid URL, `429` when rate
limited. CORS is closed unless `LinkBalaa:AllowedOrigins` is set.

`GET /health` returns the allowlist status: entry count, last refresh, source and last
error.

## Running locally

```bash
dotnet run --project src/LinkBalaa.Web
```

Open the printed URL. To pull the allowlist from a repository instead of editing the
bundled file:

```json
"LinkBalaa": {
  "WhitelistUrl": "https://raw.githubusercontent.com/OWNER/REPO/main/whitelist.txt"
}
```

## Docker

```bash
docker build -t linkbalaa .
docker run -p 8080:8080 -v linkbalaa-data:/app/data linkbalaa
```

The SQLite file lives on the `/app/data` volume. The allowlist under `/app/wwwroot` is
part of the image, so recreating the container resets it to the shipped copy; the next
pull refreshes it again when `WhitelistUrl` is set.

## Privacy

The server stores a SHA‑256 hash of the submitted URL, the destination URL and host, the
verdict and the time it was checked. It does not store the raw input URL. There are no
cookies, analytics, ads or tracking. The plain-language note is at `/Privacy`.

## Project layout

```
src/LinkBalaa.Web/
  Program.cs
  Pages/
    Index.cshtml(.cs)              // the checker
    _Result.cshtml                 // verdict card
    Privacy.cshtml
    Shared/_Layout.cshtml
  Api/CheckEndpoint.cs
  Domain/
    UrlCanonicalizer.cs
    WhitelistMatcher.cs
    SafeHttpFetcher.cs             // the SSRF boundary — treat with care
    LinkChecker.cs
  Whitelist/
    WhitelistStore.cs
    WhitelistRefreshService.cs
  Data/AppDb.cs
  wwwroot/
    css/site.css
    whitelist.txt
tests/LinkBalaa.Tests/
```

## Tests

```bash
dotnet test
```

Covers URL canonicalization (schemes, IP literals, credentials, ports), host matching
(prefix/suffix tricks, wildcards, IDN), the IP blocklist, and checker verdicts including
short-link chains, caching and single-flight.

## Fonts

The interface loads **MV Faseyha** (body), **Haluvidhaa** (brand) and **Masnooee Mono**
(URLs) from [fonts.mv](https://fonts.mv). They are not bundled with this repository. The
Content Security Policy allows `https://fonts.mv` for styles and fonts; without that
link the page falls back to system fonts and still works.

## Contributing

The only changes accepted are to the allowlist. See [CONTRIBUTING.md](CONTRIBUTING.md).
Please report vulnerabilities privately per [SECURITY.md](SECURITY.md).

## License

The **Mv Devs Union Open Source License** — GPL‑3.0‑or‑later with a mandatory attribution
requirement. See [LICENSE.md](https://github.com/MvDevsUnion/.github/blob/main/LICENSE.md).
