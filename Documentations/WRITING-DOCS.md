# Writing docs

The docs website is built from the Markdown files in this repo. You edit Markdown, CI makes the web pages.

Website: https://purkayasta.github.io/Roaster/

This page is for contributors. It lives only in the repo and is **not** on the website.

## How a change gets published

```mermaid
flowchart LR
    A[Edit Markdown] --> B[Open a pull request]
    B --> C{Docs build passes?}
    C -- no --> A
    C -- yes --> D[Merge to main]
    D --> E([Website updates by itself])
```

## Which files are on the website

| File | Website tab |
|---|---|
| `README.md` | Overview |
| `Documentations/SYSTEM-DESIGN.md` | System design |
| `Documentations/API.md` | API |

`Documentations/WRITING-DOCS.md` (this page) is left out with `exclude_docs` in `website/mkdocs.yml`.

A pull request only checks the docs. Nothing is published until you merge.

## Add a new page

1. Create the file in `Documentations/`, for example `Documentations/DEPLOY.md`.
2. Start it with one `#` title.
3. Add it under `nav:` in `website/mkdocs.yml`. For a repo-only page, add it under `exclude_docs:` instead.

```yaml
nav:
  - Deploy: Documentations/DEPLOY.md
```

If you forget step 3, the docs build fails and tells you.

Keep the menu short. Add a new tab only when the page does not fit in an existing one.

## Rules

1. **Use very easy English.** Short sentences. Write for a developer who is new here.
2. **No HTML.** Plain Markdown only, in text and in diagrams. The docs build checks this.
3. **No emoji in the docs pages.** Headings, tables and diagrams in `Documentations/` stay plain. The website adds icons to headings (see below). `README.md` may use a few emoji, because it is the GitHub front page.
4. **Draw diagrams with Mermaid**, in a code block marked `mermaid`.
5. **Link to other pages with relative paths**, like `[API](API.md)`.
6. **Link to source code with the full GitHub address.** Source files are not on the website.
7. **Leave an empty line before every list and table.** GitHub forgives this, the website does not.
8. **Update the docs in the same pull request as the code.**

## Show real code

Copy a short piece of real code (under about 15 lines) into a code block. Give it the file path as a title, the first line number, and the lines to highlight. Put a GitHub link right under it.

````markdown
```csharp title="src/Roaster.Consumer/Program.cs" linenums="39" hl_lines="3 4"
        cfg.ReceiveEndpoint("code-submitted", e =>
        {
            e.PrefetchCount = 1;
            e.ConcurrentMessageLimit = 1;
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Consumer/Program.cs#L39-L42)
````

- `linenums` is the line number of the first line in the real file.
- `hl_lines` counts from the top of the block, starting at 1, not from the real file.
- The website shows it as an editor window with the file name as a tab.
- When you change code that a doc shows, update the excerpt and its line numbers.

## Write a note

Use a quote that starts with a bold label:

```markdown
> **Good to know** If the Consumer is off, messages wait in the queue.
```

Do not use `!!! note` blocks. They show as raw text on GitHub.

## Heading icons

On the website, each `##` heading in the docs pages gets an icon. The icons are [Lucide](https://lucide.dev/icons/) icons, loaded from the jsDelivr CDN. If the CDN cannot be reached, a small square bullet shows instead.

The icon is matched by the heading's anchor. So if you rename or add a `##` heading, add or update its line in `website/pages/stylesheets/extra.css`:

```css
.md-typeset h2#tech-stack { --icon: url("https://cdn.jsdelivr.net/npm/lucide-static@0.469.0/icons/layers.svg"); }
```

Then add the same `#anchor` to the two `h2:is(...)` lists below those lines. A heading with no icon line just shows no icon.

## Line breaks in diagrams

Put the label in quotes and backticks, then press Enter where you want the new line:

````markdown
```mermaid
flowchart LR
    A["`First line
Second line`"] --> B[Next]
```
````

## See the website on your machine

You need Python 3.

```bash
python3 -m venv .venv
source .venv/bin/activate
pip install -r website/requirements.txt
make docs
```

Open http://127.0.0.1:8000/Roaster/. The page reloads when you save.

To run the same check as the docs build:

```bash
mkdocs build --strict -f website/mkdocs.yml
```

## The docs build failed

| Message says | Fix |
|---|---|
| `contains a link ... but the target is not found` | The file path in your link is wrong |
| `there is no such anchor` | The `#section` part of your link does not match a heading |
| `not included in the "nav" configuration` | Add the page to `nav:` or `exclude_docs:` in `website/mkdocs.yml` |
| `HTML is not allowed` | Replace the HTML with plain Markdown |

A broken diagram does **not** fail the build. Look at your diagram on your machine.
