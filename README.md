# 🔥 Roaster

**Your code, lightly toasted. Or burnt. Depends on your code.**

An AI code reviewer that runs **on your own machine** and leaves brutally honest comments right on the guilty lines.

Docs website: https://purkayasta.github.io/Roaster/

## 🍳 What happens to your code

```mermaid
flowchart LR
    A([Paste code]) --> B([Roast Me])
    B --> C{{Three AI critics}}
    C --> D[Security]
    C --> E[Bug]
    C --> F[Syntax]
    D & E & F --> G([Comments on your lines])
    G --> H([Argue back])
    H --> G
```

## 🌡️ Roast levels

| Level | What it means |
|---|---|
| 🍞 **Gentle** | A small thing. You'll live. |
| 🌶️ **Medium** | A real problem. Fix it. |
| 💀 **Brutal** | Drop everything. |

## 📚 Documentation

| Document | Read it when you want to know... |
|---|---|
| [System design](Documentations/SYSTEM-DESIGN.md) | How the parts work and talk to each other |
| [API reference](Documentations/API.md) | What every endpoint does, with examples |
| [Writing docs](https://github.com/purkayasta/Roaster/blob/main/Documentations/WRITING-DOCS.md) | How to edit the docs and the website |

## 🚀 Quick start

**You need:** Docker and [Ollama](https://ollama.com/) (installed on your machine, not in Docker).

```bash
# 1. Start Ollama and download the model (one time, about 2 GB)
ollama serve
ollama pull qwen2.5-coder:3b

# 2. In another terminal, start everything
make up          # or `make up a=1` to watch the logs
```

Open **http://localhost:5094**, create a session, paste code, press **Roast Me**.

Stop with `make down`.

| Service | Address |
|---|---|
| App | http://localhost:5094 |
| API | http://localhost:8080 |
| API playground | http://localhost:8080/scalar/v1 |
| Health page | http://localhost:5094/health |
| Health report (JSON) | http://localhost:8080/api/health |
| RabbitMQ dashboard | http://localhost:15672 (`guest` / `guest`) |

## 🛠️ Local development

Needs the **.NET 11 SDK**. Docker runs only the database, the queue and the migration. You run the apps with hot reload.

```bash
make infra       # PostgreSQL + RabbitMQ + migration
make consumer    # terminal 1
make editor      # terminal 2

# terminal 3: the editor expects the API on port 8080
dotnet watch run --project src/Roaster.Api -- --urls http://localhost:8080
```

```bash
dotnet build     # build everything
dotnet test      # run all tests (no database or queue needed)
```

## ⚙️ Settings

Set these in a `.env` file next to `docker-compose.yml`:

| Variable | Default | What it is |
|---|---|---|
| `OLLAMA_MODEL` | `qwen2.5-coder:3b` | AI model (pull it with Ollama first) |
| `POSTGRES_PASSWORD` | `changeme` | Database password |
| `RABBITMQ_PASSWORD` | `guest` | Queue password |

Fine tuning for the Consumer (`appsettings.json`, or env vars like `Ollama__Temperature`):

| Key | Default | What it is |
|---|---|---|
| `Ollama:Endpoint` | `http://localhost:11434` | Where Ollama runs |
| `Ollama:Temperature` | `0.2` | Higher = more creative, less accurate |
| `Ollama:ContextLength` | `8192` | How much code the model can read at once (tokens) |
| `Ollama:MaxOutputTokens` | not set | Limit on the answer length |

## 🩺 Something broken?

| Symptom | Try this |
|---|---|
| Anything | Open the **Health** page. It checks the database, the queue, the Consumer and Ollama, and says what to fix |
| Review stays on "Processing" | Is Ollama running? `curl http://localhost:11434/` |
| Review failed with `model ... not found` | Ollama does not have the model. Run `ollama pull qwen2.5-coder:3b`, or set `OLLAMA_MODEL` to a model from `ollama list` |
| Review failed | Open the **Events** page and read the error. Is the model pulled? `ollama list` |
| Start from zero | `docker compose down -v` (deletes all your data) |

## 🧰 Built with

**.NET 11** · Blazor WebAssembly + MudBlazor + Monaco · ASP.NET Core Minimal APIs · RabbitMQ + MassTransit · PostgreSQL + EF Core + DbUp · Ollama + Microsoft.Extensions.AI

```
src/     Api · Consumer · Reviewer · Data · Contracts · Migration · Editor
tests/   Api · Consumer · Reviewer · Data
docker/  Dockerfiles + nginx config
```

## 📄 License

[MIT](https://github.com/purkayasta/Roaster/blob/main/LICENSE)

**Be brave. Hit Roast Me.** 🔥
