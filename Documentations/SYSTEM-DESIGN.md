# 🏗️ Roaster System Design

[🏠 Home](../README.md) · [🔌 API Reference](API.md) · [🚀 How to run](../README.md#-quick-start)

How the pieces of Roaster work and how they talk to each other.

**Contents:** [Big picture](#-the-big-picture) · [The parts](#-the-parts) · [Review flow](#-flow-1-reviewing-code) · [AI reviewers](#-inside-the-ai-review) · [Reply flow](#-flow-2-replying-to-a-comment) · [Queues](#-the-message-queues) · [Failures](#-when-things-go-wrong) · [Database](#️-the-database) · [Frontend](#️-the-frontend) · [Logs](#-logs-and-tracing) · [Docker](#-how-it-runs-in-docker) · [Limits](#-known-limits)

---

## 🌍 The big picture

You paste code in the browser. An AI that runs on your own machine reads it and writes comments on the lines it doesn't like. You can argue back.

An AI review is **slow** (it can take minutes). So the web request does not wait for it. The API only writes the job down and puts a message in a queue. A separate program, the **Consumer**, picks the job up and does the slow work.

```mermaid
flowchart LR
    U([👩‍💻 You]) --> FE

    subgraph Browser
        FE[Editor<br/>Blazor WebAssembly]
    end

    FE -- "HTTP + JSON" --> API[API<br/>ASP.NET Core]
    API -- "read / write" --> DB[(PostgreSQL)]
    API -- "publish message" --> MQ[[RabbitMQ]]
    MQ -- "deliver message" --> CON[Consumer<br/>.NET worker]
    CON -- "read / write" --> DB
    CON -- "uses" --> REV[Reviewer library]
    REV -- "HTTP" --> OL[🤖 Ollama<br/>local AI model]
```

Two things to remember:

1. The **API never talks to the AI**. Only the Consumer does.
2. The **API and Consumer never call each other**. They share the database and send messages through RabbitMQ.

---

## 🧩 The parts

| Part | Project | Job |
|---|---|---|
| 🖥️ Editor | `src/Roaster.Editor` | The web page. Code editor, comments, chat |
| 🚪 API | `src/Roaster.Api` | Takes HTTP requests, checks them, saves them, sends messages |
| ⚙️ Consumer | `src/Roaster.Consumer` | Takes messages from the queue, asks the AI, saves the answer |
| 🤖 Reviewer | `src/Roaster.Reviewer` | A library that builds prompts, calls Ollama and reads the AI's JSON |
| 🗃️ Data | `src/Roaster.Data` | Database models and EF Core setup, shared by API and Consumer |
| 📦 Contracts | `src/Roaster.Contracts` | Shared message types and response types |
| 🔧 Migration | `src/Roaster.Migration` | Runs SQL scripts to create or update tables, then exits |

Which project uses which:

```mermaid
flowchart TD
    API[Roaster.Api] --> DATA[Roaster.Data]
    API --> CONTRACTS[Roaster.Contracts]
    CON[Roaster.Consumer] --> DATA
    CON --> CONTRACTS
    CON --> REV[Roaster.Reviewer]
    MIG[Roaster.Migration]
    ED[Roaster.Editor]
```

The Editor shares no code with the backend. It has its own copy of the response models in `Models/`.

---

## 🔥 Flow 1: Reviewing code

```mermaid
sequenceDiagram
    autonumber
    participant B as Browser
    participant A as API
    participant D as PostgreSQL
    participant Q as RabbitMQ
    participant C as Consumer
    participant O as Ollama

    B->>A: POST /api/submissions
    A->>D: save submission (Submitted)
    A->>Q: publish SubmissionCreatedEvent
    A-->>B: 202 Accepted

    Q->>C: deliver from queue code-submitted
    C->>D: set status Processing

    loop Security, then Bug, then Syntax
        C->>O: system prompt + all files
        O-->>C: JSON with comments
    end

    C->>D: save review, metrics, events, status Completed
    C->>Q: publish ReviewCompletedEvent

    loop every 3 seconds
        B->>A: GET /api/submissions/{id}/review
        A-->>B: 204 while working, 200 when done
    end
```

Good to know:

- The message only carries the **submission id**, not the code. The Consumer loads the code from the database.
- If the submission is already `Completed`, the Consumer drops the message. So a message delivered twice does no harm.
- The review, metrics, events and new status are saved **in one go**. You never get half a review.
- Nothing listens to `ReviewCompletedEvent` yet. It is there for future use (for example, push notifications).

### Life of a submission

```mermaid
stateDiagram-v2
    [*] --> Submitted : API saves it
    Submitted --> Processing : Consumer picks it up
    Submitted --> Failed : message could not be queued
    Processing --> Completed : review saved
    Processing --> Failed : AI answer unreadable, or all retries used
    Completed --> [*]
    Failed --> [*]
```

In the database the status is a number: `10` Submitted, `20` Processing, `30` Completed, `40` Failed.

A session can have only **one running review** at a time. A second submit gets `409 Conflict`.

---

## 🤖 Inside the AI review

One big "review everything" prompt gives weak results on a small model. So Roaster asks **three specialists**, one after another. Each has its own instructions and all of them like to roast.

```mermaid
flowchart TD
    F[Your files] --> M[Build one message<br/>with line numbers on every line]
    M --> S["🔒 Security agent<br/>injection, secrets, weak crypto"]
    S --> BU["🐛 Bug agent<br/>crashes, wrong logic"]
    BU --> SY["✨ Syntax agent<br/>code quality and style"]
    SY --> P[Read each JSON answer]
    P --> T["Tag comments<br/>[Security] [Bug] [Syntax]"]
    T --> MERGE[Merge comments on the same file and line<br/>highest severity wins]
    MERGE --> R[(Review)]
```

Step by step:

1. **Build the message.** Every line gets its number (`   5 | var x = 1;`), so the AI can point at the right line. With more than one file, a file list is added on top so the AI looks for problems *between* files.
2. **Add language tips.** For C#, JavaScript and TypeScript, each agent gets extra checks for that language (`Prompts/Languages/`).
3. **Ask Ollama.** The request includes a JSON schema, so the model has to answer in the right shape.
4. **Read the answer.** If the JSON is messy, the parser tries again: strip code fences, then cut from the first `{` to the last `}`.
5. **Merge.** If the AI names a file that does not exist, the comment goes to the first file.

**If one agent fails**, the review still succeeds and the summary says which check is missing. **If all three fail**, the submission is `Failed`.

Severity: `10` Gentle · `20` Medium · `30` Brutal.

The code behind this: `AiReviewService` runs the agents, `ChatReviewAgent` is one agent (it implements `IReviewAgent`), `ReviewResponseParser` reads the answer.

---

## 💬 Flow 2: Replying to a comment

```mermaid
sequenceDiagram
    autonumber
    participant B as Browser
    participant A as API
    participant D as PostgreSQL
    participant Q as RabbitMQ
    participant C as Consumer
    participant O as Ollama

    B->>A: POST .../lines/5/threads?fileName=main.cs
    A->>D: create thread if new, save your reply
    A->>Q: publish ReplyEvent
    A-->>B: 202 with thread id

    Q->>C: deliver from queue user-thread-reply
    C->>D: load thread, old replies, review, code
    C->>O: code + original comment + whole chat
    O-->>C: plain text answer
    C->>D: save AI reply

    loop every 2 seconds, up to 5 minutes
        B->>A: GET /api/threads/{threadId}/replies
        A-->>B: messages so far
    end
```

The AI has no memory of its own. That is why the Consumer sends the **whole conversation** every time.

**Resolve** is much simpler: the API just marks the thread as resolved. No queue, no AI.

---

## 📬 The message queues

RabbitMQ holds jobs until the Consumer is ready. We use it through the **MassTransit** library.

| Queue | Message | Fields | Speed | Retries |
|---|---|---|---|---|
| `code-submitted` | `SubmissionCreatedEvent` | `SubmissionId`, `CorrelationId`, `SubmittedAt` | One at a time | 3, with growing waits (10 s to 120 s) |
| `user-thread-reply` | `ReplyEvent` | `ThreadId`, `SubmissionId`, `LineNumber`, `CorrelationId`, `SubmittedAt` | MassTransit default | 3, after 3 s, 10 s, 30 s |

Reviews run **one at a time** because a local AI model can only do one heavy job well. Other jobs wait in the queue.

If the Consumer is off, messages stay in the queue and run when it comes back.

---

## 🚑 When things go wrong

| Problem | What the system does | What you see |
|---|---|---|
| RabbitMQ is down while you submit | API waits 10 s, then marks the submission `Failed` | An error. You can submit again |
| Ollama is down | Consumer retries 3 times, then marks `Failed` | "Processing", then "review failed" |
| AI sends text that is not valid JSON (all 3 agents) | Marked `Failed` right away, no retry | Review failed |
| Only 1 or 2 agents fail | Review is saved without them | A note in the summary |
| Consumer crashes in the middle | RabbitMQ delivers the message again | The review just takes longer |
| AI reply keeps failing | After 3 retries the message moves to `user-thread-reply_error` | No answer. The browser stops waiting after 5 minutes |

Every failed review attempt writes a `Failed` event with the error text. Check the **Events** page first when debugging.

---

## 🗄️ The database

PostgreSQL. Tables are created by the SQL scripts in `src/Roaster.Migration/Scripts/` (run by **DbUp**, each script only once). EF Core reads and writes the data but does **not** create tables.

```mermaid
erDiagram
    Sessions ||--o{ Submissions : has
    Submissions ||--o| Reviews : gets
    Submissions ||--o{ Events : logs
    Reviews ||--o| ReviewMetrics : measures
    Reviews ||--o{ CommentThreads : has
    CommentThreads ||--o{ ThreadReplies : contains

    Sessions {
        uuid Id PK
        varchar Name
        boolean IsActive "false means deleted"
        boolean IsMultiFile
        timestamptz CreatedAt
    }
    Submissions {
        bigint Id PK
        uuid SessionId FK
        jsonb Payloads "files: name, content, language"
        smallint Status
        timestamptz CreatedAt
        timestamptz UpdatedAt
    }
    Reviews {
        bigint Id PK
        bigint SubmissionId FK
        text Summary
        jsonb Comments "file, line, text, severity"
        timestamptz CreatedAt
    }
    CommentThreads {
        bigint Id PK
        bigint ReviewId FK
        text FileName
        int LineNumber
        smallint Status "10 open, 20 resolved"
        timestamptz CreatedAt
    }
    ThreadReplies {
        bigint Id PK
        bigint ThreadId FK
        text Content
        boolean IsAiReply
        timestamptz CreatedAt
    }
    Events {
        bigint Id PK
        bigint SubmissionId FK
        uuid SessionId
        smallint EventType
        uuid CorrelationId
        jsonb Metadata
        timestamptz OccurredAt
    }
    ReviewMetrics {
        bigint Id PK
        bigint ReviewId FK
        varchar ModelId
        int QueueWaitMs
        int ReviewDurationMs
        int TotalDurationMs
        int CommentCount
        int CodeLengthChars
        timestamptz CreatedAt
    }
```

**Why JSONB?** Files and comments are always read and written together with their parent. Keeping them as JSON in one column is simpler than two more tables.

**To change the schema:** add a new numbered script in `Scripts/Tables/` or `Scripts/Indexes/`. Never edit an old one, because DbUp will not run it again.

---

## 🖥️ The frontend

Blazor WebAssembly: C# that runs inside your browser. The UI uses **MudBlazor**, the code editor is **Monaco** (the VS Code editor) through **BlazorMonaco**.

| Page | URL | Shows |
|---|---|---|
| Dashboard | `/` | All sessions. Create, open, delete |
| Session | `/session/{id}` | Code editor, review comments, chat |
| Events | `/events` | The event log. "Live" switch refreshes every 5 s |

```mermaid
flowchart TD
    I[Index.razor<br/>Dashboard] --> SV[SessionView<br/>session table]
    I --> ND[NewSessionDialog]
    S[Session.razor] --> CODE[Code<br/>editor, file tabs, submit, polling]
    CODE --> COM[Comment<br/>one comment and its chat]
    E[Events.razor] --> JV[JsonViewer]

    I -. uses .-> SS[SessionService]
    S -. uses .-> SS
    CODE -. uses .-> SUB[SubmissionService]
    CODE -. uses .-> RS[ReviewService]
    COM -. uses .-> RS
    E -. uses .-> ES[EventService]
```

- Each service is a small typed `HttpClient`. All return `ApiResponse<T>`, so pages handle errors the same way.
- The API address comes from `wwwroot/appsettings.json` (`Api:BaseUrl`).
- Monaco is a JavaScript library, so some work goes through JS files: `editorModels.js` (file tabs) and `reviewZones.js` (line highlights).
- Pages share error handling through `Shared/EditorComponentBase.cs`.

---

## 🔍 Logs and tracing

- Both the API and the Consumer log with **Serilog** to the console.
- In the Consumer, every log line of a job has `CorrelationId` (this is the **session id**) and `SubmissionId`. Search by these to follow one review.
- In the API, `CorrelationId` in the logs is the per-request `X-Correlation-Id`.
- The `Events` table is the permanent history. `ReviewMetrics` stores how long each review waited and ran.

---

## 🐳 How it runs in Docker

```mermaid
flowchart LR
    subgraph Host["💻 Your machine"]
        OL[Ollama :11434]
        BR[Browser]
        subgraph Docker
            FE[roaster-frontend<br/>nginx :5094]
            API[roaster-api :8080]
            CON[roaster-consumer]
            PG[(postgres :5432)]
            MQ[[rabbitmq :5672 / :15672]]
            MIG[migration<br/>runs once]
        end
    end

    BR -- "loads the app" --> FE
    BR -- "API calls" --> API
    API --> PG
    API --> MQ
    CON --> PG
    CON --> MQ
    CON -- "host.docker.internal" --> OL
    MIG --> PG
```

**Why is Ollama outside Docker?** So it can use your GPU (for example Apple Silicon). On a Mac, Docker cannot.

All ports are bound to `127.0.0.1`, so other machines on your network cannot reach them.

---

## 🚧 Known limits

Things the system does **not** do today:

- No login. Everyone who can reach it sees every session.
- No live push. The browser polls.
- A deleted session is only hidden from the list. It can still be opened and submitted to by id.
- If RabbitMQ is down when you **reply**, your reply is saved but may never get an answer. (Submitting code handles this, replying does not yet.)
- Large files may not fit in the AI's context window (8192 tokens by default). Ollama silently cuts what does not fit. Raise `Ollama__ContextLength` if needed.
- One review at a time. Running more needs a stronger Ollama setup, not only more Consumers.

---

## 🧭 Where do I change...?

| I want to change... | Look here |
|---|---|
| What the AI says or looks for | `src/Roaster.Reviewer/Prompts/` |
| Add a fourth AI reviewer | `src/Roaster.Reviewer/ReviewerExtensions.cs` |
| An API endpoint | `src/Roaster.Api/Endpoints/` (route) and `Services/` (logic) |
| Retries or queue speed | `src/Roaster.Consumer/Program.cs` |
| How a review is saved | `src/Roaster.Consumer/Services/CodeReviewService.cs` |
| The database | `src/Roaster.Migration/Scripts/` and `src/Roaster.Data/` |
| The editor screen | `src/Roaster.Editor/Components/Code.razor` |
