# Contributing

## The allowlist is the only thing we accept

This project is built and maintained for a specific deployment. Code changes and feature
pull requests are not accepted — the maintainers make those directly.

The one exception is `src/LinkBalaa.Web/wwwroot/whitelist.txt`.

## Adding or removing a domain

Open a pull request that changes **only** `whitelist.txt`, and:

- put one host per line
- add a comment above it saying what the institution or service is
- use the official domain, and link to the official site in the pull request so it can
  be verified
- no URL shorteners, pastebins, shared buckets, or hosts where anyone can publish
  content
- no paths. Matching is host-only, so every path on a listed host inherits trust
- only use a wildcard (`*.example.com`) when the apex genuinely controls every subdomain

We may decline an entry without explanation. 

## Bugs and questions

Open an issue. 

## Security

Do not report vulnerabilities in a public issue. See [SECURITY.md](SECURITY.md).

## License

The project is licensed under the Mv Devs Union Open Source License — see
[LICENSE.md](https://github.com/MvDevsUnion/.github/blob/main/LICENSE.md). Allowlist
contributions are distributed under the same terms.
