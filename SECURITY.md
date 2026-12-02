# Security policy

## Reporting a vulnerability

hmu on tele lol 
https://t.me/WhoIsFishie

Please **do not open a public issue**. Report it privately through GitHub:

<https://github.com/MvDevsUnion/LinkBalaa/security/advisories/new>

(The same form is under **Security → Report a vulnerability** on the repository.)

Please include, as far as you can:

- what you can do that you shouldn't be able to do
- steps to reproduce it
- the commit, version or URL where you saw it
- the impact you have in mind

We're volunteers, so this is best effort, but we'll acknowledge the report, keep you
updated, and credit you if you'd like.

## What is in scope

This service fetches URLs chosen by strangers, so the fetcher is the trust boundary.
Anything that lets a user-supplied URL reach a place we did not intend matters:

- **SSRF bypasses** — reaching a loopback, private, link-local or reserved address via
  redirects, DNS rebinding, IPv6 notation, IPv4-mapped IPv6, NAT64/6to4, credentials in
  the URL, unusual ports, or a non-`http(s)` scheme.
- **Redirect handling** — automatic redirects, hop-limit bypass, protocol downgrade, or
  validation being skipped on a hop.
- **Allowlist matching** — host confusion, suffix/prefix tricks, trailing dots, IDN or
  punycode mismatches.
- **Input validation** — canonicalization gaps that change where a link really points.
- **Web/API** — XSS or HTML injection in the page or the JSON API, rate-limit or
  concurrency-limit bypass.
- **Secrets** — anything that exposes credentials, tokens or private data.

## What is out of scope

- A domain being on or off the allowlist. That's a human curation decision; open an
  ordinary issue instead.
- Volumetric denial of service, or anything that requires an already-compromised host
  or network.
- Automated scanner output without a concrete demonstration.

## No bug bounty

There is no payment. Reports are handled by the maintainers on a best-effort basis.
