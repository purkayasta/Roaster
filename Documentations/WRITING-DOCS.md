# ✍️ Writing docs

[🏠 Home](../README.md) · [🏗️ System Design](SYSTEM-DESIGN.md) · [🔌 API Reference](API.md)

The docs website is built from the Markdown files in this repo. You edit Markdown, CI makes the web pages.

Website: https://purkayasta.github.io/Roaster/

## 🔄 How a change gets published

```mermaid
flowchart LR
    A[Edit Markdown] --> B[Merge to main]
    B --> C{Docs build passes?}
    C -- yes --> D([Website updates by itself])
    C -- no --> E[Website stays as it was. Fix and merge again]
```

## 📄 Which files are on the website

| File | Page |
|---|---|
| `README.md` | Home |
| `Documentations/SYSTEM-DESIGN.md` | System design |
| `Documentations/API.md` | API reference |
| `Documentations/WRITING-DOCS.md` | Writing docs |

Nothing runs on pull requests. To catch mistakes early, [run the check on your machine](#-see-the-website-on-your-machine) before you merge.

## ➕ Add a new page

1. Create the file in `Documentations/`, for example `Documentations/DEPLOY.md`.
2. Start it with one `#` title.
3. Add it under `nav:` in `website/mkdocs.yml`.

```yaml
nav:
  - Deploy: Documentations/DEPLOY.md
```

If you forget step 3, the docs build fails and tells you.

## 📏 Rules

1. **Use very easy English.** Short sentences. Write for a developer who is new here.
2. **No HTML.** Plain Markdown only, in text and in diagrams. The docs build checks this.
3. **Draw diagrams with Mermaid**, in a code block marked `mermaid`.
4. **Link to other pages with relative paths**, like `[API](API.md)`. These work on GitHub and on the website.
5. **Link to source code with the full GitHub address.** Source files are not on the website.
6. **Leave an empty line before every list and table.** GitHub forgives this, the website does not.
7. **Update the docs in the same pull request as the code.**

## 🧜 Line breaks in diagrams

Put the label in quotes and backticks, then press Enter where you want the new line:

````markdown
```mermaid
flowchart LR
    A["`First line
Second line`"] --> B[Next]
```
````

## 👀 See the website on your machine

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

## 🚑 The docs build failed

| Message says | Fix |
|---|---|
| `contains a link ... but the target is not found` | The file path in your link is wrong |
| `there is no such anchor` | The `#section` part of your link does not match a heading. Some emoji (like 🗄️) break anchors, so try another one |
| `not included in the "nav" configuration` | Add the page to `nav:` in `website/mkdocs.yml` |
| `HTML is not allowed` | Replace the HTML with plain Markdown |

A broken diagram does **not** fail the build. Look at your diagram in the GitHub preview or on your machine.
