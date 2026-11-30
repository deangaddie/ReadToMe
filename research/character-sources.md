# Sources for character lists and voice-ready descriptions (#587)

Research for wayfinder map #585. Date of checks: 2026-11-30. Third-party site content is summarised, never pasted. Only Project Gutenberg texts are public domain.

## Short answer

- **Wikipedia is the only source that is both fetchable by a host and licensed for reuse.** Its Characters sections carry the voice-relevant traits better than anyone else's (explicit ages, genders, class, temperament), but only for some books, and coverage runs out for obscure ones. Where there is no Characters section, the Plot section still names the cast, with fewer traits.
- **LitCharts and Shmoop are fetchable but weak.** Descriptions are truncated previews behind a "read analysis" link, and their terms reserve rights. **SparkNotes and CliffsNotes returned HTTP 403** to every fetch. CliffsNotes and eNotes also disallow AI crawlers in robots.txt. **GradeSaver** served a full short list (5 entries for *The Magician*) and has a permissive robots.txt, but its terms were not checked.
- **Gutenberg front matter is not a source.** Of the two books checked (*Hound*, *The Magician*), neither has a dramatis personae. Plays do; novels rarely.
- **No source gives accent or nationality reliably.** It appears only as a one-off (Sir Henry as Canadian, Dominico as Italian). Age, gender, social role and temperament are common. So the description has to be written by the LLM from several pages, often from a Plot summary, and the user will frequently add accent by hand.
- **The two-step "pick sources, then extract" flow is justified.** A title + author search finds the right book for most famous long titles, but a short or generic title lands on a disambiguation page or an adaptation. Seeing the page titles before anything is extracted is the cheap guard against that.

## Method

Fetched pages with a summarising page-reading tool and robots.txt with curl, for six books of differing fame: *Pride and Prejudice* (very famous), *The Hound of the Baskervilles* (famous), *Alice's Adventures in Wonderland* (famous, many adaptations), *The Magician* by Maugham (1908, mid-fame, generic title), *The Enchanted April* (modest) and *Elizabeth and Her German Garden* (obscure). Not every source was tried on every book. Gaps are marked.

## Per book (Wikipedia)

| Book | Wikipedia coverage | Voice-usable traits |
|---|---|---|
| Pride and Prejudice | Characters section, about 18 named people plus a family table | Age (Charlotte Lucas given as 27), occupation and temperament (Collins an obsequious, pompous clergyman; Lydia frivolous and headstrong). Strong. |
| Hound of the Baskervilles | No Characters section. About 15 names in the Plot section | Nationality for Sir Henry (Canadian), class and health for Sir Charles, temperament for Frankland and Stapleton. Thin and scattered. |
| Alice's Adventures in Wonderland | Characters section of 21 plus a separate "List of minor characters in the Alice series" | Mostly creature traits (White Rabbit flustered, Cheshire Cat grinning). Little age or accent. The page is over 200k characters with a large adaptations share, so a fetch must be capped. |
| The Magician | No Characters section. Five names in the plot summary | Nationality (English surgeon), role (retired occult scholar, art student), temperament (vengeful, manipulative). High wrong-book hazard, see below. |
| The Enchanted April | Characters and Supporting characters sections, 8 people | Best case for voice work: explicit age (a woman in her 20s, a 28-year-old socialite, an elderly widow), gender, class, temperament, one nationality (Dominico is Italian). |
| Elizabeth and Her German Garden | No Characters section; one character described | Almost nothing. This is where Wikipedia runs out. |

## Per source

| Source | Coverage | Findable | Fetch and parse | Terms and robots | Wrong-book risk |
|---|---|---|---|---|---|
| **Wikipedia article** | 5 of 6 books name a cast; 3 have a real Characters section | Excellent. Direct `/wiki/<Title>` and the search API both work | Clean HTML. The REST summary endpoint and the action API both answered with a descriptive User-Agent. Pages run 100k to 220k characters, so cap the fetch or take only the Characters section | robots.txt for `*` disallows `/w/` and `/api/` (page paths under `/wiki/` are open). Wikimedia's User-Agent policy asks for an informative agent with contact information and "bot" in it, and says generic agents may be blocked. Text is CC BY-SA 4.0: attribute (a link to the article is enough) and share-alike if modified. A description summarised from it is a modified work, so it needs an attribution link | Highest for short titles (see below) |
| **Wikipedia "List of … characters"** | Only for big franchises; Alice has one for minor characters | Linked from the book article | Same | Same | Low once linked from the book article |
| **Wikiquote** | Quotes, not a cast list. The *Pride and Prejudice* page loads but is a quote collection | Moderate | Same engine as Wikipedia | Same robots and licence | Low |
| **LitCharts** | Pride and Prejudice 25 entries, Hound 10 | Good | Fetched fine. Descriptions are cut off with an ellipsis and a link to the full analysis, partly behind a sign-up wall | robots.txt allows character pages (it disallows `/search`, PDF downloads and a few others). Terms do not mention automation but reserve all rights, allow personal and educational use, and bar posting digital copies | Low |
| **Shmoop** | Pride and Prejudice 15 entries (17 characters); Alice 19 entries | Good | Fetched fine. Descriptions are previews ending in ellipses. The Alice page mixes in Looking-Glass characters | robots.txt allows study-guide character pages (disallows `/search`, `*?q=*` and others). Terms page not located, so its automation rule is unknown | Medium. The Alice guide covers both Alice books |
| **SparkNotes** | Not read | Good | **403** from curl and from the page fetcher; its robots.txt was 403 too | Not retrievable | Low |
| **CliffsNotes** | Not read | Good | **403** | robots.txt disallows named AI crawlers (GPTBot, ClaudeBot and others) site-wide; terms page 403 | Low |
| **GradeSaver** | The Magician: 5 entries, complete, no paywall | Good | Fetched fine, full text | robots.txt disallows only `/auth/` and `/join-now/`. Terms not checked | Low |
| **eNotes** | Not read | Good | Not tried | robots.txt explicitly disallows ClaudeBot, GPTBot and others | n/a |
| **Gutenberg front matter** | None in *Hound* or *The Magician* (searched the text for dramatis personae and similar). The other books not checked: the main host was down for maintenance and a mirror timed out | n/a | Plain text, easy | Gutenberg's robots.txt could not be read (maintenance page). The bundled book text is already in the app anyway | None |

Note on the page-reading tool: it is a summarising fetcher, not a raw HTTP client. These checks do not prove what a plain host `HttpClient` would get from a site that blocks by User-Agent or TLS fingerprint. The 403s on SparkNotes and CliffsNotes came from both curl and the tool.

## Wrong-book risk for title + author searches

- **Generic titles.** The Wikipedia page `The_Magician` is a disambiguation page listing at least 14 films, 4 TV series and 9 novels (including other authors). A title-only lookup lands there. The right page is `The_Magician_(Maugham_novel)`. Two web searches on title + author did return the right Wikipedia page, the Gutenberg ebook and GradeSaver among the results, so the author name did the work.
- **Adaptations.** The Alice article is about the book, but the adaptations sections are a large share. A web search for "Alice in Wonderland characters" returned a university exhibit, a TV Tropes page and a PDF mirror alongside the study guides. *The Enchanted April* has films (1935, 1991) and a 2003 play with their own pages, so a general search can surface a film cast instead of the novel's.
- **Combined study guides.** Shmoop's Alice guide merges both Alice books, which would add Looking-Glass characters to a *Wonderland* run.
- **Namesake authors.** Not observed for these six books, but a risk for a short title.
- **Conclusion.** Famous long titles are safe. Short or common titles, and anything with a famous adaptation, need a human glance at the result titles. The "user picks source pages" step does exactly that.

## Do the entries carry voice-usable traits?

Yes for age, gender, social role and temperament, partly. Examples, all paraphrased from third-party pages:

- Age: Charlotte Lucas is 27; Lady Caroline Dester is 28; Margaret Dauncey is a young art student; Mrs Fisher is elderly.
- Gender: stated or obvious on every Wikipedia Characters entry read.
- Social role: clergyman (Collins), baronet (Sir Charles), retired occult scholar (Porhoët), castle caretaker (Dominico).
- Temperament: pompous, flustered, meddlesome, vengeful, frivolous.
- Nationality or accent: rare. Canadian (Sir Henry), Italian (Dominico), English (Burdon). Nothing states how anyone sounds.

Study-guide previews add little beyond a one-line role plus an adjective; the real detail sits behind the truncation or paywall. For the obscure book almost nothing came from any source, so a web-backed description cannot be assumed. The map already allows for that (write it by hand, or leave it empty).

## Does the evidence justify "pick sources, then extract"?

Yes, for three reasons.

1. **Wrong-book risk is real** for generic titles and adaptation-heavy books, and a wrong page poisons every extracted name. Catching it before extraction costs the user one glance.
2. **Source quality varies enormously** (a full list for one book, a single character for another, a paywalled preview elsewhere), and pages can be 100k to 220k characters. The user choosing pages also bounds what is fetched, in line with the request cap.
3. **Licensing differs per source.** With the user picking, the attribution link points at a page they chose.

## Implications for other tickets and the map

- **Egress allowlist (the proxy ticket):** a first allowlist of `en.wikipedia.org` (and `en.wikiquote.org`) is defensible. Treat study-guide sites as opt-in preview sources. Leave SparkNotes, CliffsNotes and eNotes off: they refuse automation or AI agents.
- **Fetch client:** must send an informative User-Agent with "bot" and contact details (Wikimedia policy), honour robots.txt, and prefer `/wiki/<Title>` or the documented APIs. Cap the downloaded size (Alice is over 200k characters) and prefer the Characters section alone.
- **Character description:** a description summarised from a Wikipedia page is a derived work under CC BY-SA 4.0, so store a source link with it and show it in the UI. Whether the description can be exported or shared is a question for the Character description spec.
- **Accent and nationality:** no source supplies them reliably, so the extraction prompt should not demand them and the UI should expect the user to type them.
- **Discovery rows:** Plot sections name characters even when there is no Characters section, so extraction should accept either.
- **Possible fog to add to the map:** (a) whether study-guide pages are allowed at all given their terms; (b) a robots.txt policy decision for the host fetcher; (c) Gutenberg's own fetch rules if text is ever fetched live (the bundled copy makes that unnecessary).

## Caveats

- SparkNotes, CliffsNotes and eNotes were never read as pages (403 or robots refusal), so nothing is claimed about their content. SuperSummary appeared only as a search hit.
- Shmoop, GradeSaver and CliffsNotes terms of use were not read (not located or 403).
- Gutenberg was down for maintenance during the session, so only two books' front matter was checked.
- Counts come from a summarising page tool and can be a few off.
