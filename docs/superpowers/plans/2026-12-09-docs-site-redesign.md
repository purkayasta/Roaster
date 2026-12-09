# Docs Site Redesign Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Restyle the MkDocs Material site to match the approved mockup, remove emoji from the docs, and rewrite System Design in the agreed order with real code excerpts.

**Architecture:** Same MkDocs Material build (`website/mkdocs.yml`, `docs_dir: pages` of symlinks). New look comes from `theme` settings plus one CSS file. Content changes are plain Markdown edits that must read well on both GitHub and the site.

**Tech Stack:** MkDocs 1.6.1, mkdocs-material 9.8.2, pymdown-extensions 13.1.2, Mermaid (built into Material).

**Spec:** `docs/superpowers/specs/2026-12-09-docs-site-redesign-design.md`

## Global Constraints

- No HTML in Markdown (CI grep in `.github/workflows/docs.yml`).
- No emoji in headings, tables or Mermaid labels in `README.md`, `Documentations/API.md`, `Documentations/SYSTEM-DESIGN.md`. README keeps its tagline line and roast levels (words, no emoji).
- Colours: header `#18181b`, accent `#1976D2`. Fonts: `Geist` text, `Geist Mono` code.
- Menu: exactly `Overview` (README.md), `System design`, `API`. `WRITING-DOCS.md` excluded from the site.
- Notes are blockquotes starting `> **Good to know**` (or another bold label), never `!!!` admonitions.
- Code excerpts: under about 15 lines, copied verbatim from current source, fence carries `title="<repo path>" linenums="<first line>"` and `hl_lines` where useful, followed by `[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/<path>#L<a>-L<b>)`.
- Very easy English, short sentences.

## Review Focus

- Dark mode: blue links and highlighted code lines must stay readable on dark backgrounds. Check in the browser (Task 4).
- GitHub rendering: fences with `title=`/`linenums=` must still render as code on GitHub. Check one file in GitHub preview or `gh` markdown render (Task 3).
- Anchors: removing emoji changes heading slugs (`#-quick-start` becomes `#quick-start`). `--strict` catches broken in-site anchors. `CLAUDE.md`, API.md and README cross-links must be grepped too (Task 2).
- Excerpt line numbers must match `main` after this branch merges. Re-check them right before the final commit (Task 3).
- Mobile width: the code block's title bar must not overflow. Check at about 400px (Task 4).

---

### Task 1: Theme and site config

**Files:**
- Modify: `website/mkdocs.yml`
- Create: `website/pages/stylesheets/extra.css`
- Modify: `.gitignore` (add `.superpowers/`)

- [ ] **Step 1:** In `mkdocs.yml`: set `nav` to `Overview: README.md`, `System design: Documentations/SYSTEM-DESIGN.md`, `API: Documentations/API.md`. Add `exclude_docs: Documentations/WRITING-DOCS.md`. Set `theme.font: {text: Geist, code: Geist Mono}`. Set both palettes to `primary: custom`, `accent: custom`. Add `extra_css: [stylesheets/extra.css]`. Add markdown extensions `attr_list`, and `pymdownx.highlight` options `anchor_linenums: true`, `line_spans: __span`, `pygments_lang_class: true`. Keep `navigation.tabs`, `toc.follow`, `content.code.copy`, search features. Remove `content.action.edit` (contributors use the repo).
- [ ] **Step 2:** Write `extra.css`:
  - `:root` and `[data-md-color-scheme="slate"]` set `--md-primary-fg-color: #18181b`, `--md-accent-fg-color: #1976D2`, `--md-typeset-a-color: #1976D2` (dark: a lighter blue such as `#64b5f6`).
  - Tabs bar the same zinc as the header.
  - Code blocks: dark background (`#18181b`) in both schemes. `.highlight span.filename` is the editor top bar (`#27272a`), with three dots drawn by a `::before` radial-gradient and the file name as a tab with a 2px blue top border. Highlighted lines (`.hll`) get a blue tint plus a 3px blue left edge. Line numbers are muted (`#52525b`). Rounded 10px corners and a soft shadow.
  - Blockquotes: 3px blue left border, soft blue background, 6px radius.
  - Mermaid: set `--md-mermaid-node-bg-color`, `--md-mermaid-edge-color` and similar variables to use blue and zinc.
- [ ] **Step 3:** If the left sidebar is empty for single-page tabs, hide it on desktop (`.md-sidebar--primary { display:none }` at `min-width: 76.25em`). Note what you chose in the commit message.
- [ ] **Step 4:** Verify: `mkdocs build --strict -f website/mkdocs.yml` exits 0. Expected: no warnings. It may fail on README's link to WRITING-DOCS. If so, fix it in Task 2 and re-run there.
- [ ] **Step 5:** Commit `docs: restyle docs site to match the Roaster app`.

### Task 2: Strip emoji from README and API

**Files:**
- Modify: `README.md`, `Documentations/API.md`, `Documentations/SYSTEM-DESIGN.md` (link only), `CLAUDE.md` (only if it links to changed anchors)

- [ ] **Step 1:** README: remove emoji from the title, headings, tables, the Mermaid diagram and the link bar. Drop the "Documentation" table row for Writing docs from the site view by turning its link into `https://github.com/purkayasta/Roaster/blob/main/Documentations/WRITING-DOCS.md`. Fix `#-quick-start` style anchors to the new slugs. Keep the tagline and roast levels as words.
- [ ] **Step 2:** API.md: remove emoji from headings, tables and the link bar. Fix anchors. Leave the content alone.
- [ ] **Step 3:** Run `grep -rn '\](#-\|#-[a-z]' README.md Documentations CLAUDE.md`. Expected: no stale emoji-slug anchors. Then run `perl -CSD -ne 'print "$ARGV:$.: $_" if /^#.*[\x{1F300}-\x{1FAFF}\x{2600}-\x{27BF}]/' README.md Documentations/API.md`. Expected: no output.
- [ ] **Step 4:** Run `mkdocs build --strict -f website/mkdocs.yml`. Expected: exit 0.
- [ ] **Step 5:** Commit `docs: remove emoji from README and API docs`.

### Task 3: Rewrite System Design

**Files:**
- Modify: `Documentations/SYSTEM-DESIGN.md`
- Read (for facts and excerpts): `src/Roaster.Consumer/Program.cs`, `src/Roaster.Consumer/Processors/*.cs`, `src/Roaster.Consumer/Services/*.cs`, `src/Roaster.Reviewer/**`, `src/Roaster.Api/Program.cs`, `src/Roaster.Data/Models/*`, `src/Roaster.Migration/Scripts/**`, `docker-compose.yml`

- [ ] **Step 1:** Rewrite with exactly these `##` sections in order: Tech stack · Architecture · Workflows · Logging and events · AI review · Database · Frontend · Deployment · Known limits · Where do I change. `Workflows` has `###` Reviewing code, Life of a submission, Replying to a comment, Queues and retries, When things go wrong. Keep all existing diagrams (emoji removed from labels). Under each sequence diagram, explain every numbered step in one or two sentences. No hand-written contents list and no link bar at the top.
- [ ] **Step 2:** Tech stack table columns: Layer | Technology | Why we use it. Rows: Frontend, API, Queue, Database, AI, Logging, Tests, Containers. Use the versions from the `.csproj` files and `docker-compose.yml`.
- [ ] **Step 3:** Add code excerpts, each with title, linenums, hl_lines and a GitHub link:
  - the `code-submitted` receive endpoint (`src/Roaster.Consumer/Program.cs`, currently L39-48, highlight PrefetchCount/ConcurrentMessageLimit) in Queues and retries.
  - where the Consumer puts `CorrelationId`/`SubmissionId` on the log context in Logging and events. If no such code exists, describe it from the real code instead.
  - the agent loop in `AiReviewService` in AI review.
  - a few lines of one prompt from `src/Roaster.Reviewer/Prompts/` in AI review.
  - optional: the parser fallback.
- [ ] **Step 4:** Check every type, queue, retry number, status number, event type and config key in the page against the code. Use the real class names (`ReviewProcessor`, `ReplyProcessor`, not `CodeSubmittedConsumer`). Where `CLAUDE.md` uses the old names, fix them too.
- [ ] **Step 5:** Run the HTML grep from `docs.yml`, the emoji-heading perl check (with `Documentations/SYSTEM-DESIGN.md`) and `mkdocs build --strict`. Expected: all clean. Then run `gh api markdown -f text="$(cat Documentations/SYSTEM-DESIGN.md)" -f mode=gfm | grep -c '<pre'`. Expected: the count is greater than 0, and no `title=` text shows outside code.
- [ ] **Step 6:** Commit `docs: rewrite system design as a proper design doc`.

### Task 4: Writing-docs rules and visual check

**Files:**
- Modify: `Documentations/WRITING-DOCS.md`

- [ ] **Step 1:** Update WRITING-DOCS:
  - The page table now lists only three site pages, and says this file is repo-only.
  - "Add a new page" also mentions `exclude_docs`.
  - New rules: no emoji in headings or tables. How to write an editor-style code block (example fence with `title`, `linenums`, `hl_lines` plus the GitHub link line). How to write a note (`> **Good to know** ...`).
  - Remove the emoji from its own headings.
- [ ] **Step 2:** Run `make docs` and open http://127.0.0.1:8000/Roaster/. Check Overview, System design and API in light and dark mode and at about 400px width against the Review Focus list. Fix the CSS if anything fails.
- [ ] **Step 3:** Run `mkdocs build --strict -f website/mkdocs.yml` and the HTML grep. Expected: clean.
- [ ] **Step 4:** Commit `docs: update writing guide for the new docs style`.
