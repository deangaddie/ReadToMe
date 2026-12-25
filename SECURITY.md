# Security policy

## Reporting a vulnerability

Report it privately: [open a private vulnerability report](https://github.com/deangaddie/ReadToMe/security/advisories/new), or use **Report a vulnerability** on this repository's Security tab. Please don't open a public issue or pull request for it.

Say what an attacker could do, how to reproduce it, and which commit you tested. Fixes go to `main` only; there are no maintained release branches.

## What to expect of the app

ReadToMe is a single-user app meant to run on your own machine, reached over localhost. **It has no login, by design**: anyone who can reach its port can use it, read the Workspace and change it. The AI services in `Infra/` have no login either. Don't expose any of these ports to the internet or an untrusted network.

These are known and accepted, so they aren't vulnerabilities by themselves:

- The app, its API and the AI services ask for no credentials.
- A program already running on your machine can call them.
- LLM API keys are stored unencrypted in `app.db` ([ADR 0019](docs/adr/0019-llm-api-keys-write-only-stored-unencrypted.md)).

These are in scope, for example:

- A web page you visit getting past the [host check or request isolation](docs/agents/api/README.md#request-isolation-and-security-headers), or past the [AI services' proxy](Infra/README.md#browser-requests).
- An imported book running code, or reading or writing files outside the Workspace.
- The API returning a saved LLM API key.
- An AI service container reaching the internet, against the [egress rules](Infra/README.md#container-egress).
