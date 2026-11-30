# SearXNG and an egress proxy for ReadToMe: what the setup needs

Research for issue #586 (map #585). Researched 2026-11-30. Read-only: nothing was installed or run, so every claim about engine behaviour comes from the engine's source and docs, not from a live query. Where a live check is needed it is listed under "Open checks".

Sources are named inline. `LocalLLM` means `D:\Dev\Repos\deangaddie\LocalLLM` (read only). SearXNG source was read from `master` on 2026-11-30; the image to pin is a dated tag, so recheck anything marked *(master)* against that tag.

## Summary

- Copy LocalLLM's shape: SearXNG on an `internal: true` network, its engine traffic through Squid, Squid the only leg with a route out. Change Squid's policy from "anything public" to a **domain allowlist, port 443 only, default deny**.
- Squid becomes the **second container with egress** (the first is `read2me-proxy`, nginx). `Infra/README.md` ("Container egress") and `egress-check.ps1` both assume nginx is the only one, so both change.
- Do **not** attach SearXNG or Squid to the existing `read2me-proxy`'s networks. nginx binds every listener on every network it joins, so an internet-facing SearXNG would then reach llama's unauthenticated API. Use a second small stream proxy for the two new ports, or restrict by source subnet.
- The host reaches SearXNG's JSON API and Squid (as an HTTP proxy for `HttpClient`) through published `127.0.0.1` ports. The host must set the proxy explicitly: a .NET handler with no proxy set goes **direct**.
- For Wikipedia and Wikiquote the host should call the **MediaWiki Action API** itself through Squid, not scrape HTML and not depend on SearXNG's Wikipedia engine. SearXNG is then only needed for generic web search (DuckDuckGo, Brave).
- Wikimedia limits clients without a descriptive User-Agent to **10 requests per minute**, and compliant ones to 200. The host and SearXNG both need a descriptive User-Agent with a contact URL (the repo URL, not an email).

## 1. Engines

### What the query shapes need

- `<book title> <author> characters`: a general web search. It wants a ranked list of URLs to Wikipedia, fan wikis and study guides, from which the host picks pages.
- A quoted sentence: needs exact-phrase support and full-text search over book text, plus Wikiquote's full-text search for famous lines.

### Keyless engine status in SearXNG *(master `searx/settings.yml`)*

SearXNG's two flags differ (docs.searxng.org/admin/settings/settings_engines.html): `disabled` is off by default but a user can turn it on; `inactive` removes the engine from the settings entirely, and defaults to `true` for engines that need an API key.

| Engine | Default state | Notes (from the engine source or settings) |
| --- | --- | --- |
| `duckduckgo` | enabled | Scrapes `html.duckduckgo.com` / `links.duckduckgo.com`. The engine docstring says DDG has a bot blocker that blocks by **IP**, with no session; queries over 499 characters are refused; the unblock timing changed in Q3/Q4 2025 and is "not fully known". Generic UAs such as curl "may be filtered". Highest block risk, and it is the only default general web engine. |
| `brave` | `disabled: true` | Keyless HTML scrape of `search.brave.com`. Needs enabling. No rate limit is documented in the source, so its limits are unknown until measured. |
| `google`, `bing`, `qwant`, `yahoo` | `disabled: true` | Off by default. Not recommended: they are the engines that captcha or block datacentre-like clients, and SearXNG's own suspension table (below) exists for them. |
| `startpage` | `inactive: true` | Comment: "uses a Proof Of Work captcha". Unusable. |
| `mojeek` | `inactive: true` | Comment: "uses a Proof of Work CAPTCHA that requires much computer power to solve". Unusable. |
| `marginalia` | `inactive` + `disabled` | Needs an API key. Out of scope (keyed APIs are out of scope in the map). |
| `wikipedia` | enabled | Not a search. It looks up the page whose **title equals the query** at `/api/rest_v1/page/summary/{title}` and returns an infobox. Useful for a book title, useless for a sentence. Its `setup()` returns false, and it logs an error, unless `general.contact_url` is set *(master)*; the LocalLLM settings do not set it. |
| `wikiquote` | `disabled: true` | The generic `mediawiki` engine against `{language}.wikiquote.org/w/api.php?action=query&list=search`. Full-text, so it fits the quoted-sentence shape. Needs enabling. |
| `wikidata` | enabled | Entity lookup, infobox. Not needed. |

SearXNG blocks and suspends engines automatically (settings `search.suspended_times`): access denied or HTTP 403 suspends an engine 180 s, a captcha 3600 s, a 429 180 s, a Cloudflare captcha 15 days. The JSON response reports such engines in `unresponsive_engines`, so the host can tell "no hits" from "engine blocked".

### Limiter

`server.limiter` defaults to `false` and needs Valkey when on *(master settings)*. LocalLLM turns it off and sets `valkey.url: false`, because only its own MCP server calls the instance. The same holds here (only the host calls it), so keep it off. The limiter protects an instance from its callers; it does nothing about engines blocking SearXNG.

### Recommendation

- Enable `duckduckgo` and `brave` as the generic web engines. Expect each to fail now and then; two independent engines is the point.
- Do the Wikipedia and Wikiquote lookups from the host with the MediaWiki API (section 4). Then SearXNG's `wikipedia`, `wikiquote` and `wikidata` engines are not needed, and `general.contact_url` stops being a start-up dependency. If they are kept, set `general.contact_url` to the repo URL (the engine strips a `mailto:` prefix and only needs a non-empty value).
- `use_default_settings` with `engines.keep_only: [duckduckgo, brave]` plus an entry for `brave` with `disabled: false`. LocalLLM's kid profile uses `keep_only` the same way, but it lists `brave`, which is `disabled: true` by default, without overriding it. Check `GET /config` on the running instance to see whether a `keep_only` entry stays disabled.
- No keyed engines: copy LocalLLM's `remove` list of keyed engines only if `keep_only` is not used.
- A quoted sentence goes to DDG and Brave as an exact-phrase query. Whether results are useful for a given public-domain line is what the line-lookup spike measures; this research cannot say.

## 2. Domain allowlist

### What the proxy sees

Squid does not decrypt TLS (LocalLLM `squid.conf`, ADR 0001), so for https it sees only the `CONNECT host:443` line. The allowlist is by **host name only**: no paths, no query strings. That is fine for engines, and it means "Wikipedia yes, Wikipedia's other namespaces no" cannot be expressed.

### Hosts, from the engine and API sources

| Purpose | Hosts |
| --- | --- |
| DuckDuckGo engine | `html.duckduckgo.com`, `links.duckduckgo.com`, `duckduckgo.com` (`lite.` and `noai.` variants exist in the engine and are only used if configured) |
| Brave engine | `search.brave.com` (the engine also names `cdn.search.brave.com`) |
| Host page fetches, Wikipedia | `en.wikipedia.org` |
| Host page fetches, Wikiquote | `en.wikiquote.org` |
| SearXNG's Wikipedia/Wikidata engines, if kept | `en.wikipedia.org`, `www.wikidata.org`, `query.wikidata.org` |
| Whatever #587 finds | open |

Notes:

- Use Squid's `dstdomain` ACL with the allowlist in a file (one entry per line, `acl aclname acltype "file"` form per Squid's ACL docs) mounted read-only. A leading-dot entry such as `.wikipedia.org` is the documented form (Squid's example is `.foo.com`); the page does not spell out whether it also matches the apex, so listing exact hosts (`en.wikipedia.org`) is the safe form. If language wikis are wanted later, add `.wikipedia.org`.
- At start SearXNG fetches ClearURLs tracker rules with its own client, ignoring `outgoing.proxies`; LocalLLM documents this as a harmless "Could not resolve host" log line. With the allowlist, nothing else is needed for it. Do not allow `raw.githubusercontent.com` for it.
- Language wikis, Wikimedia upload hosts (`upload.wikimedia.org`, used for images) are not needed: the host fetches text only.

### Policy shape

Take LocalLLM's base policy unchanged (it is the part that was probed): `CONNECT` only to :443, no plain HTTP, `dst` ACL for 0/8, 10/8, 127/8, 100.64/10, 169.254/16, 172.16/12, 192.168/16 and the IPv6 equivalents (checked against the **resolved** address, so rebinding is covered), refuse IP-literal hosts, `deny manager`. Change two things:

1. Replace the final `http_access allow all` with `http_access allow allowed_domains` then `http_access deny all`. LocalLLM can allow all because its goal is "open internet, no LAN"; ReadToMe's goal is "named sites only".
2. Drop port 80 entirely. Every host in the table is HTTPS. A redirect to `http://` then fails closed.

Keep LocalLLM's `forwarded_for delete`, `icp_port 0`, memory-only cache (16 MB), the stdio access log to a host folder, and `cache_log` to stderr. Add `via off`.

### Redirects

The host's `HttpClient` should not follow redirects blindly. A redirect to a host outside the allowlist comes back from Squid as a 403, which is safe but opaque. Set `AllowAutoRedirect = false` (or cap and re-check each hop against the same allowlist in code) so the failure names the host.

## 3. JSON API shape and timeouts

### Request

`GET /search?q=<query>&format=json` (docs.searxng.org/dev/search_api.html). Other documented parameters: `categories` (comma list), `language`, `pageno` (default 1), `time_range` (`day`, `month`, `year`), `safesearch` (0, 1, 2), `theme`. `POST` with form data also works.

`format=json` needs `search.formats: [html, json]` in settings; otherwise the instance answers **403** (webapp: `if output_format not in settings['search']['formats']: flask.abort(403)`). The default `formats` is `[html]` only. LocalLLM's settings already enable both.

The search API page does not document an `engines` parameter. Constrain engines in `settings.yml` (`keep_only`), not per request.

### Response *(master `searx/webutils.py`, `get_json_response`)*

```json
{
  "query": "...",
  "results": [ ... ],
  "answers": [ ... ],
  "corrections": [ ... ],
  "infoboxes": [ ... ],
  "suggestions": [ ... ],
  "unresponsive_engines": [ ... ]
}
```

A normal result (`MainResult`, `searx/result_types/_base.py`) carries `url`, `title`, `content` (the snippet), `engine`, `engines` (a set, serialised as a list), `positions`, `score`, `category`, `template`, `parsed_url`, and optional `pubdate`, `author`, `thumbnail`, `img_src`, `metadata`. The host needs only `url`, `title`, `content`, `engines`, `score`. An infobox result (Wikipedia/Wikidata engines) has `infobox`, `id`, `content`, `urls`, `img_src`. Treat every field as optional.

Errors: a missing `q` is **400** and an unexpected exception **500**, both as `{"error": "..."}` (webapp `index_error`). The host must treat three outcomes differently: HTTP error, 200 with empty `results` and non-empty `unresponsive_engines` (engines blocked: **do not cache**), and 200 with empty `results` and no unresponsive engines (a real "no hits": cache).

### Timeouts

| Setting | Value | Source |
| --- | --- | --- |
| SearXNG `outgoing.request_timeout` | default 3.0 s *(master)*; LocalLLM sets 5.0 | settings, LocalLLM `searxng.yml` |
| `outgoing.max_request_timeout` | 10.0 s | docs.searxng.org settings_outgoing |
| Per-engine `timeout` | overrides `request_timeout`; docs warn it changes the global timeout | settings_engines |

Suggested: `request_timeout: 5.0` (as LocalLLM; every request now goes through a proxy), `max_request_timeout: 10.0`. Host side, an `HttpClient` timeout of **15 s** for the search call (above the engines' 10 s ceiling plus a proxy hop) and **20 s** for a page fetch. Squid defaults are fine; `connect_timeout` can stay short (it already protects against dead hosts). nginx's `proxy_timeout 900s` in `proxy/nginx.conf` is for llama switches and should not apply to the new ports: set `proxy_timeout 30s` on them.

## 4. How the host fetches a page

### Through Squid, with `HttpClient`

Squid is an ordinary forward HTTP proxy, so the host points a named `HttpClient` at it and https goes through a `CONNECT` tunnel. Squid never sees the page, only the host name.

The trap is in the .NET docs (`HttpClientHandler.Proxy`): the default is `null`; if no proxy is set in config and none on the property, "the handler uses the proxy settings inherited from Internet options on the local computer. If there are no proxy settings in Internet options, the request is sent directly to the server." So "the host never calls the internet directly" cannot be left to defaults. Required:

- One named/typed `HttpClient` for web lookup whose handler sets `Proxy = new WebProxy("http://127.0.0.1:<port>")` and `UseProxy = true`, built in one place.
- No other code path may construct a client that can reach a non-loopback address. The existing `HttpClient` uses (`Configuration/ServiceRegistrationExtensions.cs`, `Services/SetupCheck/SetupCheckServices.cs`, `Startup.cs`) all talk to local services, so a convention test that fails on a new `new HttpClient(` or `AddHttpClient` outside an allowlisted file is enough.
- The host must reject a URL whose host is not on the allowlist **before** sending (same file as Squid's, or a copy that a test compares), so the user sees "not allowed" rather than a proxy 403.
- Local proxy bypass: `HttpClientHandler` treats loopback and flat names as local and bypasses the proxy. Not a concern for the Wikimedia hosts, but a test double on `localhost` will bypass the proxy; the fake for E2E should be a fake `HttpMessageHandler`, not a local server behind the proxy setting.

### SearXNG only?

SearXNG cannot fetch an arbitrary page; it returns snippets and URLs. Page text must come from the host through Squid. SearXNG is the **finder**, the host is the **fetcher**.

Because the proxy allowlist is closed, SearXNG results on other domains cannot be fetched. The host should filter results to allowlisted hosts and show the rest only as search snippets. Which sites go on the list is #587's decision.

### MediaWiki Action API vs HTML scraping

Use the Action API. Wikipedia and Wikiquote are MediaWiki, so one client serves both (`https://{host}/w/api.php`; SearXNG's own `mediawiki` engine uses `w/api.php` too).

| Need | Call |
| --- | --- |
| Find the page | `action=query&list=search&srsearch=<q>&srlimit=5&format=json&formatversion=2` (the call SearXNG's engine makes; `srwhat=text` for full text) |
| Plain text of the intro or whole article | `action=query&prop=extracts&explaintext=1&titles=<t>[&exintro=1]&redirects=1` (TextExtracts: `exchars` 1-1200, `exlimit` 1-20, multi-page only with `exintro`) |
| One section, as markup | `action=parse&page=<t>&prop=wikitext&section=<n>`, section list from `prop=tocdata` (`prop=sections` is deprecated) |
| Rendered HTML | `action=parse&page=<t>&prop=text&disabletoc=1` |

Why the API beats HTML scraping: structured JSON, stable parameters, `redirects=1` follows redirects server side (so no cross-host redirect surprises), and sections can be asked for by number. The caveats, from the TextExtracts page:

- The extension is "under code stewardship review and not actively maintained", and Wikimedia says to use the Page Content Service for summaries on Wikimedia sites. Treat `prop=extracts` as the cheap path for the lead and fall back to `action=parse` when a section is needed.
- Plain-text extracts can keep citations, drop some newlines, or fail on odd templates.
- Wikiquote quotes are list items under section headings, so for Wikiquote use `action=parse&prop=wikitext` per section and parse the bullet lines. Text extracts flatten that structure.

Avoid `/api/rest_v1/`: the MediaWiki REST API page says RESTBase is "being deprecated". SearXNG's own Wikipedia engine still uses it, which is another reason to keep that engine out of the design.

### Etiquette and limits for the host's calls

- **User-Agent is mandatory.** Wikimedia policy: requests with a missing, empty or generic UA get a 403, and "bot-like behavior with a browser's user agent will be assumed malicious". Format `<client>/<version> (<contact>) <library>/<version>`, for example `ReadToMe/<version> (https://github.com/deangaddie/ReadToMe) .NET/<version>`. A URL is enough as contact; no personal email should leave the machine.
- **Rate**: www.mediawiki.org/wiki/Wikimedia_APIs/Rate_limits gives, per client, **10 requests/min unidentified**, **200/min** for unauthenticated bots with a compliant User-Agent. The Action API etiquette page asks for serial requests, `maxlag` on non-interactive work, `Accept-Encoding: gzip` and caching. A capped run with a pause between requests (already decided in the map) is far under 200/min; the UA is what keeps it out of the 10/min bucket. Enable `AutomaticDecompression` and add `maxlag=5`.
- Wikipedia and Wikiquote text is CC BY-SA. The map's "summary, not copied" rule for the Character description also keeps the stored text away from verbatim reuse; a source link kept with each row covers attribution.
- SearXNG's own requests to Wikimedia carry SearXNG's UA; set `outgoing.useragent_suffix` to the same contact URL if any Wikimedia engine stays on.

## 5. Topology, pinning, memory, health

### Network and proxy shape

LocalLLM (`Infra/docker-compose.yaml`): `sandbox` network `internal: true` with `gateway_mode_ipv4/ipv6: isolated`; `egress` is an ordinary bridge only Squid joins; SearXNG sets `outgoing.proxies: all:// -> http://squid:3128`, `dns: 127.0.0.1` (only Docker's embedded DNS answers, which is enough for `squid`), and no direct route, so a request that skips the proxy fails rather than leaks.

Adapted for ReadToMe:

- `web` network, `internal: true`: SearXNG and Squid. `out` network, ordinary bridge: Squid only. Squid must **not** set `dns: 127.0.0.1`: it needs real DNS to resolve the allowed names (LocalLLM leaves Squid's DNS alone for the same reason; the `*hardened` anchor here sets it, so Squid overrides it).
- The host ports. `read2me-proxy` joins every internal network and its stream `listen` directives bind on all of them, so anything on a network it joins can connect to **all** its listeners (llama 8080, audio.cpp 8004, ...). `Infra/README.md` already accepts "a compromised service can connect to the proxy's listener for another service", but today every member is an offline model server. SearXNG parses untrusted HTML from the internet. Putting it on that proxy's network gives a compromise there a route to an unauthenticated LLM. Options, in order of preference:
  1. A second, minimal nginx stream container for the two web ports (`127.0.0.1:8888 -> searxng:8080`, `127.0.0.1:3128 -> squid:3128`) joined only to `web` and its own ordinary bridge. Cost: one more small container, kept off unless web lookup is on.
  2. Squid publishes `127.0.0.1:3128` itself from its `out` bridge, and the second proxy only carries SearXNG's port.
  3. Reuse `read2me-proxy` and add `deny` rules by source subnet on the five existing listeners (needs a fixed IPAM subnet on `web`; brittle).
- Squid is the **second container with egress**. `Infra/scripts/egress-check.ps1` runs every running service except `proxy` through a no-egress probe and would fail on Squid; it needs a list of the services that are meant to have egress, and a second control probe from Squid. `Infra/README.md`'s "It is the only container on an ordinary bridge" and "The proxy keeps egress" sentences change. A new probe (like LocalLLM's `Invoke-SandboxProbe.ps1`) should assert: an allowlisted host connects; a non-listed public host, an IP literal, port 80, a private/loopback address and `host.docker.internal` each get a 403; SearXNG cannot connect anywhere except Squid.
- Both containers use the `*hardened` anchor (no-new-privileges, `cap_drop: ALL`, read-only root, tmpfs `/tmp`, pids_limit). SearXNG additionally needs LocalLLM's tmpfs mounts for `/etc/searxng` and `/var/cache/searxng` (uid 977), because the base image declares both as `VOLUME`s, and a mounted read-only `settings.yml` so it never starts on default settings. Without `restart: unless-stopped`, so a Docker restart does not bring them back (LocalLLM does the same); the app starts them with `docker start` when web lookup is switched on.
- OOM ordering: llama mlocks ~12.5 GiB inside the WSL VM (`Infra/README.md`, "Host / WSL memory"), the measured minimum available during a run is 2.17 GiB at `memory=16GB`. Give SearXNG and Squid a **positive** `oom_score_adj` (LocalLLM gives llama -500 for the same reason) so a memory squeeze kills them before llama's child process, which dies silently.

### Image and digest pinning

`scripts/review-deps.ps1` reviews docker pins in `Dockerfile`, `Dockerfile.*` and `docker-compose*.yml` under `Infra/`. `Read-DigestPins` matches any `<image>:<tag>@sha256:<64 hex>` in the text, and expands `${VAR}` from `ARG name=value` defaults. For each changed digest it checks only the **age**: a digest pushed less than 7 days before is a STOP (Docker Hub `tag_last_pushed` while the tag still points at the digest; otherwise the image config's `created`, with a NOTE). `-AllowYoung <image>` is the human's override, for a security fix.

What fits:

- **SearXNG:** a compose `image: searxng/searxng:<date-tag>@sha256:<index digest>` line, or LocalLLM's `ARG SEARXNG_IMAGE=searxng/searxng:2026.11.2-cccbc9e15@sha256:...` in a Dockerfile (the `ARG` regex excludes `@`, so it does not register as an ARG default, but the pin regex still finds it). The image publishes a dated tag nearly daily (`latest` and `2026.11.30-ac80ddb03` were pushed on the day of this research), so every bump has to pick a tag at least 7 days old: today that is `2026.11.23-a7163d091` or older. Resolve the digest with `docker buildx imagetools inspect searxng/searxng:<tag>` (the top-level `Digest:`, as `refresh-pins.ps1` does for its images). Tag bumps stay by hand, like the proxy and audio.cpp pins; `refresh-pins.ps1` can take a new row (it rewrites `tag@digest` in a named file).
- **Squid:** two options. (a) LocalLLM's Dockerfile: `debian:bookworm-slim@sha256:...` plus `apt-get install squid`. The base digest is reviewed, but the Debian package is not locked (LocalLLM lists it under accepted risks) and `review-deps` cannot see it. (b) Canonical's `ubuntu/squid` image from Docker Hub, pinned by digest, so `review-deps` age-checks it and `scan-images.ps1` scans it. Tags there look like `7.2-26.04_stable`; the one checked was pushed 2026-11-27, so under 7 days old at the time of writing. Prefer (b) if its runtime user and entrypoint run read-only and non-root (not verified here); otherwise (a), which is known to work under the same hardening.
- **Stream proxy:** `nginxinc/nginx-unprivileged:1.30-alpine-slim@sha256:...`, already pinned; reuse the same pin.
- LocalLLM's docs require "nothing younger than 7 days" for every pin, which `review-deps` enforces for digests. Same rule here.

### Memory

- LocalLLM caps SearXNG at `mem_limit: 384m` and Squid at `128m` (with `cache_mem 16 MB`, `max_filedescriptors 4096`: Docker's default of ~1M fds would eat the 128 MB). The stream proxy needs a few MiB.
- Worst case the three limits add 0.5 GiB, which is a quarter of the measured 2.17 GiB floor during an attribution run. These are limits, not measurements: nothing was run here, and idle SearXNG usage should be read from `docker stats` in the implementation PR. Web lookup runs between attribution runs, not during them, but nothing stops the user starting both, so the `oom_score_adj` rule above matters more than the size.
- The Pi sandbox in LocalLLM is the only datum for real use of the same image and limits.

### Health checks

- **SearXNG:** `wget -q -O /dev/null http://127.0.0.1:8080/healthz` (LocalLLM's check; `interval 10s`, `timeout 3s`, `retries 3`, `start_period 10s`). It proves the web app answers, not that any engine works.
- **Squid:** a bare TCP connect to `127.0.0.1:3128` (bash `/dev/tcp`), as LocalLLM does. Squid's access log filters out loopback sources so the check does not fill the log (`acl from_loopback`).
- **Stream proxy:** the existing pattern (`Infra/README.md`) is a TCP listener; fine.
- **Setup check and Managed service status:** the app's check should go one step beyond Docker health: an HTTP `GET /healthz` through the published port, and, as a separate row, a `format=json` search that returns a 200 JSON body (this catches a missing `formats: json`, which is a 403). An engine-level check (is `unresponsive_engines` empty) belongs in the settings page's "test" button, not the health check, because engines come and go.

## Open checks (could not be settled from sources)

1. Whether `brave` and DDG, reached from this machine's IP through Squid, return usable results for both query shapes and how fast they get blocked. Needs one real run per engine, with the spike's queries.
2. Whether `wikipedia`'s `setup()` requirement for `general.contact_url` exists in the pinned image tag, or only on `master`. Irrelevant if the design drops that engine.
3. Whether `use_default_settings` + `keep_only` + an `engines: - name: brave, disabled: false` entry yields an enabled Brave. Read `GET /config` on a running instance.
4. Squid `dstdomain` semantics for a leading-dot entry versus the apex, and what `squid -k parse` says about overlapping entries. Squid's ACL page, as fetched, only shows the `.foo.com` example.
5. Whether `ubuntu/squid` runs read-only and unprivileged under the `*hardened` anchor.
6. Actual idle and busy memory of SearXNG and Squid on this machine.

## Consequences for other tickets

- **#587 (sources):** the allowlist is closed and host-name only. Each source site is a decision to add one line; sites that need other hosts (CDNs, redirects to another domain) must list them all. MediaWiki sites need no scraping; a non-MediaWiki site needs its fetch format decided there.
- **Egress ADR:** records the second egress container, the host-name-only allowlist (no TLS inspection), the `HttpClient` proxy rule, the user-agent contact URL (public, not personal), and why the host does not call the internet directly even for an allowlisted site.
- **Web lookup spec:** the cache must not store a search whose response has `unresponsive_engines`; the settings page shows "what leaves the machine" (query text goes to DDG and Brave through SearXNG, and page requests go to the named wikis, each with the UA and contact URL).
- **Fake for tests:** a fake `HttpMessageHandler` plus canned JSON of the shape above, including a response with `unresponsive_engines` and an empty `results`.
