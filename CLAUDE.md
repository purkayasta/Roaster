# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Documentation

Read the matching doc before changing that area:

| Before you touch... | Read |
|---|---|
| Endpoints, request/response shapes, status codes | [Documentations/API.md](Documentations/API.md) |
| Data flow, queues, retries, AI agents, database, frontend, Docker | [Documentations/SYSTEM-DESIGN.md](Documentations/SYSTEM-DESIGN.md) |
| Setup, run commands, config values | [README.md](README.md) |
| Any Markdown doc or the docs website | [Documentations/WRITING-DOCS.md](Documentations/WRITING-DOCS.md) |

**Keep them true.** A change to behaviour, an endpoint, a message, the schema or a config value updates the matching doc (and its mermaid diagram) in the same change. Docs are written in very easy English for developers. **No HTML in Markdown**, including inside mermaid diagrams.

---

## Solution Structure

`Roaster.slnx` at the repo root — three solution folders:

- **Backend/** — `Roaster.Api`, `Roaster.Consumer`, `Roaster.Reviewer`, `Roaster.Data`, `Roaster.Contracts`, `Roaster.Migration`
- **Frontend/** — `Roaster.Editor` (Blazor WASM, .NET 11)
- **Tests/** — `Roaster.Api.Tests`, `Roaster.Consumer.Tests`, `Roaster.Data.Tests`, `Roaster.Reviewer.Tests`

Source in `src/`, tests in `tests/`.

---

## Quick Commands

```bash
# Build / test everything (from repo root)
dotnet build
dotnet test

# Run migrations
dotnet run --project src/Roaster.Migration -- "Host=localhost;Database=roaster;Username=postgres;Password=postgres"

# Run frontend (from src/Roaster.Editor)
dotnet run
dotnet watch run   # hot reload
```

## Make Targets

`make up` is **detached by default**. Pass `a=1` to attach and see logs.

```bash
# Local dev (no Docker — requires infra running)
make infra          # Postgres + RabbitMQ + migration in Docker
make api            # dotnet watch run for Roaster.Api (port 5164, see Gotchas)
make consumer       # dotnet watch run for Roaster.Consumer
make editor         # dotnet watch run for Roaster.Editor

# Docker — full stack (single docker-compose.yml)
make up             # start everything
make up a=1         # start and attach to logs
make down           # tear down
```

**Typical dev workflow:**
1. `make up` — start full stack in Docker (DB + RabbitMQ + migration + API + consumer + frontend)
2. Or for local hot-reload: `make api` + `make consumer` + `make editor` (requires Docker infra already running)

All Docker images use alpine variants for minimal size. Ollama model is configured via `OLLAMA_MODEL` env var (default: `qwen2.5-coder:3b`).

---

## Architecture Summary

**Request lifecycle:** Browser → `POST /api/sessions` (create session) → `POST /api/submissions` (submit code, tied to session) → RabbitMQ `code-submitted` queue → `ReviewProcessor` (fans out to three specialized reviewer agents — Security, Bug, Syntax — via `IChatClient` + OllamaSharp) → saves merged `Review` + `ReviewMetrics` → browser polls `GET /api/submissions/{id}/review` until 200.

**Thread replies:** User posts to `/api/submissions/{subId}/reviews/{revId}/lines/{lineNum}/threads?fileName=…` → `ReplyProcessor` builds chat history → AI reply saved → `GET /api/threads/{threadId}/replies` returns conversation.

**Multi-agent review.** `AiReviewService.ReviewCodeAsync` runs three specialized agents **sequentially** — Security, Bug, Syntax — each behind the `IReviewAgent` seam (today `ChatReviewAgent` over `Microsoft.Extensions.AI`'s `IChatClient`; the seam keeps a future move to Microsoft Agent Framework a one-file swap). Every agent gets all files in one message; when >1 file is submitted, a manifest primes cross-file reasoning. Comments are tagged with their agent (`[Security] …`), concatenated into one `ReviewerResult`, and de-duped downstream by `CodeReviewService`'s group-by `(file, line)`. A review fails only if **all three** agents fail to parse. All prompts carry a roasting tone (embedded `Prompts/*.txt`).

**Key tech:** ASP.NET Core 11 (Minimal APIs) · EF Core 11 + Npgsql (Postgres 17-alpine) · MassTransit 8 + RabbitMQ · Microsoft.Extensions.AI + OllamaSharp 5.5 (`qwen2.5-coder:3b`) · Blazor WASM 11 · MudBlazor 9.15 · BlazorMonaco 3.5 · DbUp 7.

**JSONB columns:** `Submission.Payload` (code + language), `Review.Comments` (line comments array), `Event.Metadata`.

**1:1 Session ↔ Submission.** Each session has at most one live submission. The API always returns the latest submission for a session.

**Soft delete.** Sessions are soft-deleted via `IsActive = false`. All list queries filter `IsActive = true`.

**Status enum (smallint):** 10=Submitted, 20=Processing, 30=Completed, 40=Failed.

**Retry:** `ReviewProcessor` — exponential (3 attempts, 10 s–120 s). `ReplyProcessor` — fixed [3 s, 10 s, 30 s]. Every failed AI call is wrapped in `AiServiceException` (caller, model, endpoint, Ollama's error text); `IsTransient = false` (e.g. 404 model not pulled) skips retries and fails at once. `OllamaErrorHandler` keeps Ollama's error body, which OllamaSharp drops.

**Frontend:** Dashboard (`/`) lists sessions via `SessionView` (`MudDataGrid`). "New" button opens `NewSessionDialog`, calls `POST /api/sessions`, navigates to `/session/{id}`. All action handlers (new/edit/delete) live in `Index.razor`; child components emit `EventCallback<Guid>` only. `Session.razor` loads session detail and renders the Monaco editor (`Code.razor`, with file tabs for multi-file sessions) with language + theme dropdowns. Custom themes (e.g. Nord Dark) are JSON `EmbeddedResource` files registered by `ThemeFactory` once per app session.

**Frontend services:** `SessionService`, `SubmissionService`, `ReviewService`, and `EventService` are typed `HttpClient` clients registered in `Program.cs`. `ReviewService` also handles thread replies and resolve.

**Backend services:** `Roaster.Api` has a `Services/` folder with one service per resource. All business logic lives there; endpoints are thin wrappers that return `ServiceResult<T>` directly (it implements `IResult`).

**Tests:** xUnit + Moq + FluentAssertions. Api tests use `WebApplicationFactory` + EF Core SQLite in-memory + mocked `IPublishEndpoint`. Consumer tests use `FakeConsumeContext`. No real broker or database needed for tests.

---

## Gotchas

- **Local API port.** `make api` listens on 5164, but the editor calls 8080. Run `dotnet watch run --project src/Roaster.Api -- --urls http://localhost:8080`.
- **Schema lives in SQL.** Add a new numbered script in `src/Roaster.Migration/Scripts/`; never edit an old one. EF Core does not create tables.
- **A comment is keyed by `(fileName, lineNumber)`**, not line number alone.
- **Review polling:** 204 = not ready, 200 = ready, 409 = failed.
- **Reviews run one at a time** (`PrefetchCount = 1` on `code-submitted`).
- **`ReviewCompletedEvent` has no consumer** yet.
- **Known gaps:** no auth; soft-deleted sessions are still reachable by id; the reply publish has no broker-down handling (submissions do).

---

## Coding Conventions

- **`sealed` by default.** Every new class is `sealed` unless inheritance is explicitly required.
- **`record` for data.** DTOs, request/response models, and value objects use `sealed record`. Use `class` only when mutability or methods make `record` inappropriate.
- **No overengineering.** No abstractions, interfaces, or generics unless there are multiple concrete uses right now. Three similar lines beats a premature abstraction.
- **Performance at call sites.** Prefer `IReadOnlyList` over `IEnumerable` for already-materialised collections. Avoid unnecessary `.ToList()` copies. Be allocation-aware in hot paths (consumer processing, polling loops).
