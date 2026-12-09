# Backend Architecture

## Projects

| Project | SDK | Role |
|---|---|---|
| **Roaster.Api** | Web | HTTP endpoints, service layer, validation, middleware, publishes events |
| **Roaster.Consumer** | Worker | Consumes RabbitMQ messages, orchestrates review flow |
| **Roaster.Reviewer** | Class Library | `IAiReviewService` — three sequential `IReviewAgent`s (Security, Bug, Syntax) on Semantic Kernel 1.83.0 + Ollama connector (alpha) |
| **Roaster.Data** | Class Library | EF Core `RoasterDbContext`, entity configs, no migrations |
| **Roaster.Contracts** | Class Library | Shared events and DTOs; no external dependencies |
| **Roaster.Migration** | Console App | DbUp 7.0.1; runs `Scripts/Tables/*.sql` then `Scripts/Indexes/*.sql` |

All projects target **.NET 11**.

---

## End-to-End Data Flow

```
POST /api/sessions
  → Validates CreateSessionRequest (name: 1–255 chars)
  → Saves Session to Postgres (IsActive = true)
  → Returns 201 Created with SessionDto

GET /api/sessions
  → Queries Sessions (IsActive = true) with LEFT JOIN on Submission
  → Returns paginated SessionSubmissionDto list (sessions without submissions have null Language/Status)
  → Query params: page, pageSize

GET /api/sessions/{id}
  → Returns SessionDetailDto (name, code content, language, status)
  → 404 if not found or soft-deleted

DELETE /api/sessions/{id}
  → Soft delete: sets IsActive = false
  → 204 No Content; 404 if not found

POST /api/submissions
  → CorrelationIdMiddleware (generates/extracts X-Correlation-Id UUID into Serilog + response header)
  → Validates SubmissionRequest (sessionId: Guid, code: 1–50k chars, language enum)
  → Looks up Session by sessionId → 404 if not found
  → Strips control characters from code
  → If no existing Submission for session → creates new (Status=Submitted)
  → If existing Submission with Status=Processing → 409 Conflict
  → If existing Submission (non-Processing) → updates Payload, resets Status=Submitted, removes old Review
  → Logs Event(Submitted) with correlationId = session.Id
  → Publishes CodeSubmittedEvent to RabbitMQ
  → Returns 202 Accepted

GET /api/submissions/{id}
  → Returns single SubmissionDto; 404 if not found

RabbitMQ: code-submitted queue (PrefetchCount=1, ConcurrentMessageLimit=1)
  → CodeSubmittedConsumer
  → Status: Submitted → Processing; logs Event(ProcessingStarted)
  → Calls IAiReviewService.ReviewCodeAsync() — fans out to 3 sequential agents (Security, Bug, Syntax), tags + merges their comments
  → Saves Review (Summary + Comments JSONB) + ReviewMetrics + Event(ReviewCompleted)
  → Status: Processing → Completed
  → Publishes ReviewCompletedEvent
  → On exception: logs Event(Failed), rethrows (triggers MassTransit retry); Status → Failed on the last attempt

GET /api/submissions/{id}/review
  → Returns 204 while not finished; 200 with ReviewDto when done; 409 if the review failed
  → Frontend polls this endpoint

POST /api/submissions/{subId}/reviews/{revId}/lines/{lineNum}/threads?fileName=
  → Creates CommentThread + ThreadReply (IsAiReply=false)
  → Logs Event(UserReplied)
  → Publishes ReplyEvent

RabbitMQ: user-thread-reply queue
  → UserThreadReplyConsumer builds full chat history from prior replies
  → Calls IAiReviewService.ReplyToThreadAsync()
  → Saves AI ThreadReply (IsAiReply=true)
  → Logs Event(AiReplied)

GET /api/threads/{threadId}/replies
  → Returns ordered conversation (user/AI alternating)

PATCH /api/submissions/{subId}/reviews/{revId}/lines/{lineNum}/resolve?fileName=
  → Sets CommentThread.Status = Resolved (smallint 20)
  → 204 No Content; 404 if there is no comment on that file and line
```

---

## API Endpoints Summary

| Method | Path | Returns | Notes |
|---|---|---|---|
| POST | `/api/sessions` | 201 `SessionDto` | Create session |
| GET | `/api/sessions` | 200 `SessionSubmissionDto[]` | `page`, `pageSize` query params |
| GET | `/api/sessions/{id}` | 200 `SessionDetailDto` | Session + submission detail |
| DELETE | `/api/sessions/{id}` | 204 | Soft delete (sets IsActive=false) |
| POST | `/api/submissions` | 202 `SubmissionDto` | Submit/resubmit code |
| GET | `/api/submissions/{id}` | 200 `SubmissionDto` | Single submission |
| GET | `/api/submissions/{id}/review` | 204 / 200 `ReviewDto` / 409 | Poll until completed; 409 = review failed |
| POST | `/api/submissions/{subId}/reviews/{revId}/lines/{lineNum}/threads?fileName=` | 202 `ThreadCreatedDto` | User reply — creates thread if needed |
| PATCH | `/api/submissions/{subId}/reviews/{revId}/lines/{lineNum}/resolve?fileName=` | 204 | Mark thread as resolved |
| GET | `/api/threads/{threadId}/replies` | 200 `ThreadReplyDto[]` | Conversation |
| GET | `/health` | 200 / 503 | Postgres + RabbitMQ health |

OpenAPI/Scalar UI: `/scalar/v1` (development only).

---

## Data Model

### Entities

| Entity | PK | Key Columns | Notes |
|---|---|---|---|
| `Session` | UUID | `Name varchar(255)`, `CreatedAt`, `IsActive bool` | Soft delete via `IsActive`; one session → one submission |
| `Submission` | bigserial | `SessionId UUID (unique FK)`, `Payload JSONB`, `Status smallint` | Unique on SessionId |
| `Review` | bigserial | `SubmissionId FK`, `Summary text`, `Comments JSONB` | Created by consumer |
| `CommentThread` | bigserial | `ReviewId FK`, `FileName text`, `LineNumber int`, `Status smallint` | Unique (ReviewId, FileName, LineNumber); default Status=Unresolved |
| `ThreadReply` | bigserial | `ThreadId FK`, `Content text`, `IsAiReply bool` | User and AI messages |
| `Event` | bigserial | `SubmissionId FK`, `SessionId UUID`, `EventType smallint`, `CorrelationId UUID`, `Metadata JSONB` | Audit log |
| `ReviewMetrics` | bigserial | `SubmissionId FK`, `ModelId varchar(100)`, timing/count ints | Performance data |

### Enum Values

**SubmissionStatus** (stored as smallint):
- 10 = Submitted, 20 = Processing, 30 = Completed, 40 = Failed

**ThreadStatus** (stored as smallint):
- 10 = Unresolved (default), 20 = Resolved

**ReviewSeverity** (stored as smallint):
- 10 = Gentle, 20 = Medium, 30 = Brutal

**EventType** (stored as smallint):
- 10 = Submitted, 20 = ProcessingStarted, 30 = ReviewCompleted, 40 = Failed, 50 = UserReplied, 60 = AiReplied

---

## Key Patterns

**Service layer.** `Roaster.Api` has a `Services/` folder with one service per resource (`SessionService`, `SubmissionService`, `ReviewService`, `ThreadService`, `EventService`). All business logic and DB access lives in the services. Endpoints are thin — they call one service method and return the result directly. Services return `ServiceResult<T>` (or non-generic `ServiceResult` for void operations), which implements `IResult` so endpoints can `return await service.XxxAsync(...)` without any manual status mapping. The only exception is endpoints that need a custom HTTP response code (e.g. `AcceptedAtRoute`) — they check `result.Status` once before overriding.

**JSONB columns.** The collections are mapped as complex types (`ComplexCollection(...).ToJson()`).
- `Submission.Payloads` → `List<Payload>` (`FileName`, `Content`, `Language`) — JSONB array
- `Review.Comments` → `List<ReviewLineComment>` — JSONB array
- `Event.Metadata` — JSONB for arbitrary event context

**Session soft delete.** `Session.IsActive` defaults to `true`. `DELETE /api/sessions/{id}` sets it `false`. All `GET /api/sessions` queries filter `IsActive = true`.

**Session ↔ Submission (1:1).** `SessionId` on `Submission` has a unique constraint. Each session has at most one live submission. The API always returns the latest submission for a session.

**Dashboard query direction.** `GET /api/sessions` queries from `Sessions` and LEFT JOINs `Submission`, so sessions without any submission appear in the list with null Language/Status/SubmissionId.

**CorrelationId in Events = SessionId.** The `CorrelationId` stored in `Event` rows is the Session's UUID, not the HTTP-header UUID. The `CorrelationIdMiddleware` UUID only flows into Serilog context and the `X-Correlation-Id` response header.

**MassTransit retry config.**
- `CodeSubmittedConsumer`: `Exponential(3, start=10 s, max=120 s, increment=10 s)`.
- `UserThreadReplyConsumer`: fixed intervals [3 s, 10 s, 30 s].
- Consumers explicitly rethrow on AI failure so MassTransit retries fire.

**AI JSON parsing fallback.** `ReviewResponseParser` runs per agent: direct `JsonSerializer.Deserialize` → markdown code-block extraction → substring search. Returns a `Failed` `ReviewerResult` for that agent on total failure (no exception propagated).

**Multi-agent review (fan-out).** `AiReviewService.ReviewCodeAsync` runs three specialized agents **sequentially** — Security, Bug, Syntax — each an `IReviewAgent`. Today the implementation is `ChatReviewAgent` (one Semantic Kernel chat round-trip per agent, same JSON contract → one shared `ReviewResponseParser`). `IReviewAgent` is the migration seam: moving to Microsoft Agent Framework means adding a `MafReviewAgent` and swapping construction in `ReviewerExtensions` — orchestration, prompts, parser, and the consumer are untouched. Each agent receives all files in one message; a manifest is prepended when >1 file is submitted to prime cross-file reasoning. The service tags each comment with its agent (`[Security] …`), concatenates all comments + summaries into one `ReviewerResult`, and fails only if **all three** agents fail to parse. Overlapping `(file, line)` comments are merged downstream by `CodeReviewService`. Prompts (`Prompts/*.txt`, embedded) all carry a roasting tone; severity 10/20/30 maps to `ReviewSeverity` Gentle/Medium/Brutal. Sampling settings live as provider-neutral values on `OllamaOptions` (`Temperature` default `0.2`, `MaxOutputTokens` default unset) and are materialised into `OllamaPromptExecutionSettings` only in `ReviewerExtensions` — the DI seam that changes on the SK→MAF swap (the same values map to MEAI `ChatOptions`). Context window (`num_ctx`) is not settable via the SK connector; set `OLLAMA_CONTEXT_LENGTH` on the Ollama host (see RUNNING.md).

---

## Configuration

### Roaster.Api (`appsettings.json`)
```json
{
  "ConnectionStrings": { "Postgres": "Host=localhost;Database=roaster;Username=postgres;Password=postgres" },
  "RabbitMQ": { "Uri": "rabbitmq://guest:guest@localhost" },
  "Cors": { "Origins": ["http://localhost:5094", "https://localhost:7052"] }
}
```

### Roaster.Consumer (`appsettings.json`)
```json
{
  "ConnectionStrings": { "Postgres": "..." },
  "RabbitMQ": { "Uri": "..." },
  "Ollama": { "Endpoint": "http://localhost:11434", "ModelId": "qwen2.5-coder:7b-instruct-q4_K_M", "Temperature": 0.2, "MaxOutputTokens": null }
}
```

---

## Test Conventions

All test projects use **xUnit 2.9.3 + Moq 4.21.0 + FluentAssertions 7.2.2**.

- `Roaster.Api.Tests` — `WebApplicationFactory<Program>` (`ApiFactory`); swaps DbContext to SQLite in-memory, mocks `IPublishEndpoint`. One open connection is shared across scopes so HTTP request scopes can read test-setup data.
- `Roaster.Consumer.Tests` — per-test SQLite in-memory DbContext, `FakeConsumeContext` helper, mocks `IAiReviewService` and `IPublishEndpoint`.
- `Roaster.Reviewer.Tests` — unit tests for `ReviewResponseParser` (malformed JSON, markdown, conversation-history building).
- `Roaster.Data.Tests` — EF configuration tests (FK cascade rules, JSON complex-collection mapping, enum conversions, `UpdatedAt` behavior).
