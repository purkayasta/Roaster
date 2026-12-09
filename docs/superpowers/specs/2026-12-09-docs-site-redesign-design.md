# Docs site redesign

## Why

The GitHub Pages site (MkDocs Material, default deep-orange theme) looks generic and noisy: emoji in every heading and table, a README as the front page, and a 420-line System Design page in an order that is hard to follow. The owner wants a simple, minimal docs site that looks like it belongs to the Roaster app, and a System Design page that reads like a real system design document, each step explained properly.

## Goals

- The site looks like the approved mockup: simple and minimal, in the app's own colours and fonts.
- Very few emoji. None in headings, tables or diagrams.
- A short menu: **Overview · System design · API**. Contributor material stays in the repo.
- System Design follows this order and explains each step: tech stack, the whole design, the workflows, logging and events, then the AI review.
- Real code appears as editor-style blocks, with a link to the file on GitHub.

## Non-goals

- No new docs engine. Stay on MkDocs Material.
- No contributor pages on the site (writing docs, how to add a reviewer, etc.). People who want to contribute go to the repo.
- No rewrite of API.md content. It only gets the emoji removed and the new look.

## Anti-goals

- Docs that read badly on GitHub. The same Markdown files are shown on GitHub, so nothing may render as raw junk there.
- HTML in Markdown (project rule, checked by CI).
- Code excerpts that are wrong. Every excerpt is copied from the current source, with the real file path and line numbers.

## Approaches considered

**System Design layout.**
A. One page, reordered, with a section outline. Picked: keeps the menu at three items, which the owner asked for.
B. One page per part (about six pages). Shorter pages but a longer menu. Rejected for that reason.

**Code on the page.**
A. Short excerpts pasted into the Markdown, each with a file-name title, line numbers, highlighted lines and a "View on GitHub" link. Picked: renders fine on GitHub too. Risk: drift, so keep excerpts short and pick stable code.
B. Pull lines from source at build time (`pymdownx.snippets`). Never drifts, but GitHub shows raw `--8<--` lines, and line-number ranges break silently. Rejected.

The owner approved the mockup that shows A + A (`.superpowers/brainstorm/.../docs-theme.html`).

## Design

### Theme (website/mkdocs.yml + one CSS file)

- Fonts: `Geist` for text, `Geist Mono` for code (same as the app, `src/Roaster.Editor/wwwroot/app.css`). Load them through Material's `theme.font`.
- Colours: primary `custom`. Header bar zinc `#18181b`. Links, active nav and accents app blue `#1976D2` (lighter blue in dark mode if needed for contrast). Keep the fire logo as the only warm colour.
- Keep the light/dark toggle.
- Header: three tabs (Overview, System design, API), search, GitHub repo link.
- Right side: "On this page" outline.
- Code blocks styled like an editor window: dark background in both modes, a top bar with three window dots and the file name as a tab, line numbers, highlighted lines with a blue left edge, copy button. Use Material's built-in code block title, `linenums` and `hl_lines`. Only CSS is custom, in `website/pages/stylesheets/extra.css` (or similar, registered with `extra_css`).
- Under each code block, a plain Markdown link: `[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/<path>#L<from>-L<to>)`.
- Notes: plain Markdown blockquotes starting with a bold label (`> **Good to know** ...`), styled with a blue left border and soft blue background. No `!!!` admonitions, because GitHub shows them raw.
- Mermaid diagrams pick up the theme colours. No emoji in node labels.

### Menu and pages

| Tab | File | Change |
|---|---|---|
| Overview | `README.md` | Emoji removed from headings, tables and the diagram. Keep the tagline and the roast levels. The "Writing docs" link becomes a full GitHub URL. |
| System design | `Documentations/SYSTEM-DESIGN.md` | Rewritten and reordered (below). |
| API | `Documentations/API.md` | Emoji removed from headings and tables. Content unchanged. |

`Documentations/WRITING-DOCS.md` is left out of the site with `exclude_docs`, so `--strict` does not fail on an unlisted page. It stays in the repo and is updated to describe the new rules.

### System Design page outline

The top of the page has a one-line lead. There is no hand-written contents list and no link bar, because the site outline replaces them.

1. **Tech stack.** A table with layer, technology and why we use it. Covers frontend, API, queue, database, AI, logging, tests and containers.
2. **Architecture.** The big picture diagram. The two rules (the API never talks to the AI, and the API and Consumer never call each other). The parts table (project, job). The project-reference diagram.
3. **Workflows.**
   - Reviewing code: the sequence diagram, then each numbered step explained in a sentence or two.
   - Life of a submission: the state diagram and the status numbers.
   - Replying to a comment: the sequence diagram, then the steps. Resolve.
   - Queues and retries: the queue table, plus a code excerpt of the `code-submitted` endpoint config from `src/Roaster.Consumer/Program.cs`.
   - When things go wrong: the failure table.
4. **Logging and events.** Serilog setup, correlation ids (what they are in the API and in the Consumer), how to follow one review in the logs, the `Events` table and what each event type means, and `ReviewMetrics`. Include one code excerpt where the Consumer adds the correlation id to the log context, if such code exists.
5. **AI review.** Why three agents, the agent loop (excerpt from `AiReviewService`), how the message is built (line numbers, manifest), language tips, JSON schema, the parser fallback, merge and de-dupe, partial failure, model settings (model, temperature, context length). Include a short prompt excerpt from `src/Roaster.Reviewer/Prompts/`.
6. **Database.** The ER diagram, why JSONB, and how schema changes work.
7. **Frontend.** Pages, components and services.
8. **Deployment.** The Docker diagram, why Ollama runs outside Docker, and ports bound to localhost.
9. **Known limits.**
10. **Where do I change...?**

Every claim and every name (`ReviewProcessor`, `ReplyProcessor`, queue names, retry numbers) is checked against the current code. Where the code and the existing docs disagree, the code wins.

### CI

- `.github/workflows/docs.yml` keeps working as is: the HTML check plus `mkdocs build --strict`.
- Add any new Markdown extensions (e.g. `pymdownx.inlinehilite`, `attr_list` if needed) to `mkdocs.yml`. Add nothing to `website/requirements.txt` unless needed.

### Housekeeping

- Add `.superpowers/` to `.gitignore`.
- Update `Documentations/WRITING-DOCS.md`: no emoji in headings, how to write an editor-style code block (title, linenums, hl_lines, GitHub link), how to write a note, and that this page is not on the site.

## Left to the builder

- Exact CSS, and the blue shade for dark mode (it must stay readable).
- Which exact code excerpts to use, as long as each is short (under about 15 lines) and real.
- Whether Material can show the section list in the left sidebar for a single-page tab, as in the mockup. If it can't do this cleanly, hide the left sidebar on desktop and rely on the right outline. (Builder's call. Flag it in the final report.)
- Wording. Keep very easy English, short sentences, for a developer new to the project.

## Done when

- `mkdocs build --strict -f website/mkdocs.yml` passes locally.
- The HTML check from `docs.yml` passes.
- The site is checked in a browser in light and dark mode, on the Overview, System design and API pages.
- README, SYSTEM-DESIGN.md and API.md still read well on GitHub (no raw extension syntax).
