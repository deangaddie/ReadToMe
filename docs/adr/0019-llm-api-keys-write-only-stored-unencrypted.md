# LLM API keys are write-only in the API and stored unencrypted

## Status

accepted (2026-12-23)

## Context

An LLM config can carry an API key for an external OpenAI-compatible server. The key was a plain property of the stored entity, and the API answered with that entity, so every read of the LLM settings or the attribution chain handed the key to the caller. Any way to read a response was a way to steal a paid credential.

External servers are possible, not a supported way to run the app: it is built around the local `read2me-llama` container, which needs no key.

## Decision

**No API answer carries a saved key, only `hasApiKey`.** The API has its own request and response types for an LLM config, separate from the entity.

- On a save, an absent key keeps the saved one, null or blank clears it, and a value replaces it.
- A saved key is only sent to the server it was entered for. A change of scheme, host or port needs the key again, or null; it is refused otherwise. Asking a server for its models follows the same rule, since that request names its own base URL. A new path on the same server keeps the key.

**The key stays unencrypted in `app.db`**, and the README says so.

## Considered options

- **Encrypt at rest** with ASP.NET Data Protection (DPAPI on Windows). Rejected: it adds a key ring outside the Workspace, saved keys lost when a Workspace moves to another machine, and a migration, all for a feature that isn't really supported. It also wouldn't stop code running as the user, which can decrypt too.

## Consequences

- A copy or backup of `app.db` contains the key. The README tells users to use a limited key, and to delete `app.db` and revoke the key when they stop using the app.
- The settings page can't show or copy a saved key, so a duplicated config starts without one.
- If external servers become supported, encryption at rest is worth another look.
