# System design

How Roaster turns pasted code into line-by-line review comments, and how each part talks to the others.

The page goes from the outside in: first the tools, then the shape of the system, then what happens on each request, how to follow it in the logs, and finally how the AI review itself works.

## Tech stack

Everything is .NET 11. The only part that is not .NET is the AI model, which runs in Ollama on your own machine.

| Layer | Technology | Why we use it |
|---|---|---|
| Frontend | Blazor WebAssembly, MudBlazor 9.15, BlazorMonaco 3.5 | C# in the browser. Monaco is the editor from VS Code |
| API | ASP.NET Core 11 Minimal APIs, Scalar | Small endpoints with no controllers. Scalar gives a playground at `/scalar/v1` |
| Queue | RabbitMQ 4, MassTransit 8.5 | An AI review takes minutes, so it runs in the background |
| Database | PostgreSQL 17, EF Core 11 (Npgsql), DbUp 7 | JSONB columns for files and comments. DbUp runs the SQL scripts |
| AI | Ollama, OllamaSharp 5.5, Microsoft.Extensions.AI | The model runs locally and can use your GPU. `IChatClient` keeps the code free of Ollama details |
| Default model | `qwen2.5-coder:3b` | A small coding model that fits on a laptop |
| Logging | Serilog to the console | Structured logs with `CorrelationId` on every line |
| Tests | xUnit, Moq, FluentAssertions, EF Core SQLite in memory | Tests need no real database or broker |
| Containers | Docker Compose, alpine images, nginx for the frontend | One command starts the whole stack |

## Architecture

You paste code in the browser. An AI on your own machine reads it and comments on the lines it doesn't like. You can argue back.

An AI review is **slow**, so the web request does not wait for it. The API writes the job down and puts a message on a queue. A separate program, the **Consumer**, picks the job up and does the slow work.

```mermaid
flowchart LR
    U([You]) --> FE

    subgraph Browser
        FE["`Editor
Blazor WebAssembly`"]
    end

    FE -- "HTTP + JSON" --> API["`API
ASP.NET Core`"]
    API -- "read / write" --> DB[(PostgreSQL)]
    API -- "publish message" --> MQ[[RabbitMQ]]
    MQ -- "deliver message" --> CON["`Consumer
.NET worker`"]
    CON -- "read / write" --> DB
    CON -- "uses" --> REV[Reviewer library]
    REV -- "HTTP" --> OL["`Ollama
local AI model`"]
    API -. "health check only" .-> OL
```

Two rules hold the design together:

1. **The API never asks the AI for anything.** Only the Consumer does. So a slow or broken model never makes a web request hang. The API only asks Ollama which models are pulled, for the [health report](#health-checks), and gives up after 5 seconds.
2. **The API and the Consumer never call each other.** They share the database and pass messages through RabbitMQ. Either one can restart without the other noticing.

### The parts

| Part | Project | Job |
|---|---|---|
| Editor | `src/Roaster.Editor` | The web page: code editor, comments, chat |
| API | `src/Roaster.Api` | Takes HTTP requests, checks them, saves them, sends messages |
| Consumer | `src/Roaster.Consumer` | Takes messages from the queue, asks the AI, saves the answer |
| Reviewer | `src/Roaster.Reviewer` | A library that builds prompts, calls Ollama and reads the AI's JSON |
| Data | `src/Roaster.Data` | Database models and EF Core setup, shared by API and Consumer |
| Contracts | `src/Roaster.Contracts` | Shared message types and response types |
| Migration | `src/Roaster.Migration` | Runs the SQL scripts that create or update tables, then exits |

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

The Editor shares no code with the backend. It keeps its own copy of the response models in `Models/`.

## Workflows

### Reviewing code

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

Step by step:

1. **The browser sends the files.** The API checks the request, and it checks that the session exists and has no review running already.
2. **The API saves the submission** with status `Submitted`, plus a `Submitted` event, in one transaction.
3. **The API publishes `SubmissionCreatedEvent`.** The message carries only the submission id, the session id and the time. The code itself stays in the database.
4. **The API answers `202 Accepted`** straight away. The browser now has a submission id to poll with.
5. **RabbitMQ hands the message to the Consumer.** The `code-submitted` queue gives out one message at a time.
6. **The Consumer sets the status to `Processing`** and writes a `ProcessingStarted` event. If the submission is already `Completed`, the message is dropped, so a message delivered twice does no harm.
7. **The Consumer asks the AI three times**: the Security agent, then Bug, then Syntax. See [AI review](#ai-review).
8. **Each agent answers with JSON**: a summary and a list of line comments.
9. **The Consumer saves everything in one go**: the review, its metrics, one `AgentCompleted` event per agent, a `ReviewCompleted` event and the status `Completed`. You never get half a review.
10. **The Consumer publishes `ReviewCompletedEvent`.** Nothing listens to it yet. It is there for later, for example push notifications.
11. **The browser polls** `GET /api/submissions/{id}/review` every 3 seconds.
12. **The API answers `204` until the review exists**, then `200` with the comments. It answers `409` if the review failed.

If RabbitMQ is down, the publish in step 3 would wait forever. So the API gives up after 10 seconds and marks the submission `Failed`. Otherwise the session would stay blocked:

```csharp title="src/Roaster.Api/Services/SubmissionService.cs" linenums="58" hl_lines="5 12"
        try
        {
            // Publish waits for as long as the broker is down, so give up after a while.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await publisher.Publish(new SubmissionCreatedEvent(submission.Id, session.Id, DateTime.UtcNow), timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not queue submission {Id}", submission.Id);
            // Left as Submitted it would block the session forever.
            submission.Status = SubmissionStatus.Failed;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Api/Services/SubmissionService.cs#L58-L72)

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

A session can have only **one running review** at a time. A second submit gets `409 Conflict` until the first one is `Completed` or `Failed`.

### Replying to a comment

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

Step by step:

1. **You reply under a comment.** A comment is found by **file name and line number** together, so both are in the request.
2. **The API creates the thread** if this is the first reply, saves your text, and writes a `UserReplied` event.
3. **The API publishes `ReplyEvent`** with the thread id.
4. **The API answers `202`** with the thread id, so the browser can poll it.
5. **The Consumer takes the message** from `user-thread-reply`.
6. **It loads everything the AI needs**: the thread, the earlier replies, the review comment and the code.
7. **It sends the whole conversation to the AI.** The model has no memory of its own, so it gets the code, the original comment and every reply, every time.
8. **The AI answers in plain text.** This is not JSON like a review.
9. **The Consumer saves the AI reply** and writes an `AiReplied` event.
10. **The browser polls** the thread every 2 seconds and stops after 5 minutes.

**Resolve** is much simpler. The API marks the thread as resolved. There is no queue and no AI.

### Queues and retries

RabbitMQ holds jobs until the Consumer is ready. We use it through **MassTransit**.

| Queue | Message | Fields | Speed | Retries |
|---|---|---|---|---|
| `code-submitted` | `SubmissionCreatedEvent` | `SubmissionId`, `CorrelationId`, `SubmittedAt` | One at a time | 3, with growing waits (10 s to 120 s). None for errors a retry cannot fix |
| `user-thread-reply` | `ReplyEvent` | `ThreadId`, `SubmissionId`, `LineNumber`, `CorrelationId`, `SubmittedAt` | MassTransit default | 3, after 3 s, 10 s, 30 s. None for errors a retry cannot fix |

Reviews run **one at a time**, because a local model can only do one heavy job well. Other jobs wait in the queue. If the Consumer is off, messages stay in the queue and run when it comes back.

```csharp title="src/Roaster.Consumer/Program.cs" linenums="51" hl_lines="3 4 12"
        cfg.ReceiveEndpoint("code-submitted", e =>
        {
            e.PrefetchCount = 1;
            e.ConcurrentMessageLimit = 1;
            e.UseMessageRetry(r =>
            {
                r.Exponential(ReviewProcessor.RetryLimit,
                    TimeSpan.FromSeconds(10),
                    TimeSpan.FromSeconds(120),
                    TimeSpan.FromSeconds(10));
                // A missing model or a bad request fails the same way every time.
                r.Ignore<AiServiceException>(ex => !ex.IsTransient);
            });
            e.ConfigureConsumer<ReviewProcessor>(ctx);
        });
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Consumer/Program.cs#L51-L65)

**Which errors are retried?** Every failed AI call becomes an `AiServiceException`. It says which agent called, the model, the Ollama address and Ollama's own error text. Its `IsTransient` flag decides what happens next:

| Error | `IsTransient` | What happens |
|---|---|---|
| Ollama cannot be reached, a timeout, a `5xx`, `408` or `429` | yes | Retried |
| `404`: the model is not pulled | no | Fails at once. The message says `Run: ollama pull <model>` |
| Any other `4xx` | no | Fails at once |
| Anything that is not an AI call error | (not an `AiServiceException`) | Retried |

The two message handlers are `ReviewProcessor` (reviews) and `ReplyProcessor` (replies), in `src/Roaster.Consumer/Processors/`. They only set up logging and hand the work to `CodeReviewService` and `ThreadReplyService`.

### When things go wrong

| Problem | What the system does | What you see |
|---|---|---|
| RabbitMQ is down while you submit | API waits 10 s, then marks the submission `Failed` | An error. You can submit again |
| Ollama is down | Consumer retries 3 times, then marks `Failed` | "Processing", then "review failed" |
| The model is not pulled | Ollama answers `404`. No retry: marked `Failed` at once | "review failed". The `Failed` event says `model ... not found. Run: ollama pull ...` |
| One agent cannot reach Ollama, the others can | The review is saved without that agent | A note in the summary names the missing checks |
| All 3 agents send text that is not valid JSON | Marked `Failed` right away, no retry | Review failed |
| Only 1 or 2 agents fail | Review is saved without them | A note in the summary names the missing checks |
| Consumer crashes in the middle | RabbitMQ delivers the message again | The review just takes longer |
| AI reply keeps failing | Each try writes a `Failed` event. After 3 retries (or at once, if a retry cannot help) the message moves to `user-thread-reply_error` | No answer. The browser stops waiting after 5 minutes |

Every failed review attempt writes a `Failed` event with the error text. When something breaks, check the **Health** page first, then the **Events** page.

## Logging and events

There are two kinds of record. **Logs** are for watching the system while it runs. **Events** are the permanent history, saved in the database.

### Logs

The API and the Consumer both log with **Serilog** to the console. Log levels come from the `Serilog` section in `appsettings.json`. The default is `Information`, and `Microsoft` and `System` are set to `Warning`.

A log line looks like this. The `sub` and `corr` parts only show when they are set:

```text
[10:42:07 WRN] [sub 42] [corr 0198f0a2-7c1e-7b3a-9f10-2a6d5c8e4b11] Review attempt failed for submission 42, will retry: ...
```

The format is the `LogTemplate` in each `Program.cs`. It uses **Serilog.Expressions**. `Enrich.FromLogContext()` is what puts `SubmissionId` and `CorrelationId` on the line.

A failed attempt that will be retried logs **one line**. The full stack trace is logged once, when the Consumer gives up. MassTransit also logs its own retry and fault lines.

Every log line carries a `CorrelationId`, so you can pull out the lines for one request or one review:

| Where | What `CorrelationId` is | Set by |
|---|---|---|
| API | The `X-Correlation-Id` header of the request. A new GUID if you don't send one | `CorrelationIdMiddleware` |
| Consumer | The **session id** of the submission | `ReviewProcessor` and `ReplyProcessor` |

The API reads the header, or makes a new id, and sends it back in the response:

```csharp title="src/Roaster.Api/Middleware/CorrelationIdMiddleware.cs" linenums="14" hl_lines="8"
        if (!ctx.Request.Headers.TryGetValue("X-Correlation-Id", out var existing)
            || !Guid.TryParse(existing, out var id))
            id = Guid.NewGuid();

        ctx.Items["CorrelationId"] = id;
        ctx.Response.Headers["X-Correlation-Id"] = id.ToString();

        using (LogContext.PushProperty("CorrelationId", id))
            await next(ctx);
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Api/Middleware/CorrelationIdMiddleware.cs#L14-L22)

In the Consumer, every line logged while a job runs also gets the `SubmissionId`:

```csharp title="src/Roaster.Consumer/Processors/ReviewProcessor.cs" linenums="21" hl_lines="1 2"
        using (SerilogContext.PushProperty("CorrelationId", msg.CorrelationId))
        using (SerilogContext.PushProperty("SubmissionId", msg.SubmissionId))
        {
            await service.ProcessAsync(msg, context.GetRetryAttempt() >= RetryLimit, context.CancellationToken);
        }
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Consumer/Processors/ReviewProcessor.cs#L21-L25)

> **To follow one review**, search the Consumer logs for its `SubmissionId`. To see every review in a session, search for the session id.

### Events

The `Events` table is the timeline of every submission. You can read it in the app on the **Events** page, or through `GET /api/events`.

| Type | Number | Written by | When |
|---|---|---|---|
| `Submitted` | 10 | API | Code was received |
| `ProcessingStarted` | 20 | Consumer | The Consumer picked the job up |
| `AgentCompleted` | 70 | Consumer | One agent finished. `Metadata` has its name, status, summary and comment count |
| `ReviewCompleted` | 30 | Consumer | The review was saved |
| `Failed` | 40 | Consumer | A review or reply attempt failed. `Metadata` has the details (see below) |
| `UserReplied` | 50 | API | You replied to a comment |
| `AiReplied` | 60 | Consumer | The AI replied |

Each event row also has the `SessionId`, the `CorrelationId` and a `Metadata` JSON column for extra details.

A healthy review writes: `Submitted` → `ProcessingStarted` → three `AgentCompleted` → `ReviewCompleted`. A retried review shows one or more `Failed` events in the middle.

A `Failed` event's `Metadata` looks like this:

```json
{
  "error": "Security failed calling Ollama at http://host.docker.internal:11434 with model qwen2.5-coder:3b: Ollama returned 404 Not Found: model 'qwen2.5-coder:3b' not found. The model is probably not pulled. Run: ollama pull qwen2.5-coder:3b",
  "type": "HttpRequestException",
  "caller": "Security",
  "model": "qwen2.5-coder:3b",
  "endpoint": "http://host.docker.internal:11434",
  "statusCode": 404,
  "willRetry": false
}
```

| Field | Meaning |
|---|---|
| `error` | What went wrong, in words |
| `type` | The original exception type |
| `caller` | `Security`, `Bug`, `Syntax` or `Reply`. Only for AI call errors |
| `model`, `endpoint`, `statusCode` | The Ollama call that failed. Only for AI call errors. `statusCode` is missing when Ollama could not be reached |
| `willRetry` | `true` if the Consumer will try again |
| `threadId` | Only for reply errors |

Empty fields are left out.

### Metrics

Each review gets one `ReviewMetrics` row. It tells you where the time went:

| Field | Meaning |
|---|---|
| `ModelId` | Which Ollama model did the review |
| `QueueWaitMs` | Time between the submit and the Consumer starting |
| `ReviewDurationMs` | Time spent on the three AI calls and the merge |
| `TotalDurationMs` | Submit to saved, end to end |
| `CommentCount` | Comments after merging |
| `CodeLengthChars` | Total characters in all files |

### Health checks

The API runs four checks. The editor's **Health** page shows them.

```mermaid
flowchart LR
    HP[Health page] -- "GET /api/health" --> API[API]
    DK[Docker] -- "GET /health" --> API
    API -- "postgres" --> PG[(PostgreSQL)]
    API -- "rabbitmq" --> MQ[[RabbitMQ]]
    API -- "consumer: anyone on the queues?" --> MQ
    API -- "ollama: GET /api/tags" --> OL[Ollama]
```

| Check | How it works |
|---|---|
| `postgres` | Opens a connection |
| `rabbitmq` | Opens a connection |
| `consumer` | Asks RabbitMQ how many listeners `code-submitted` and `user-thread-reply` have. Zero means the Consumer is not running |
| `ollama` | Lists the pulled models and looks for `Ollama:ModelId` |

`/health` runs only `postgres` and `rabbitmq` (tag `core`). Docker uses it, so a missing model does not mark the API container as broken. `/api/health` runs all four.

The code is in `src/Roaster.Api/Health/`.

## AI review

### Why three agents

One big "review everything" prompt gives weak results on a small 7B model. It tries to do everything and does none of it well. So Roaster asks **three specialists**, one after another. Each has its own instructions, and all of them roast.

| Agent | Looks for | Prompt |
|---|---|---|
| Security | Injection, secrets in code, broken auth, weak crypto, data leaks | `Prompts/security.txt` |
| Bug | Crashes, wrong logic, null and edge cases | `Prompts/bug.txt` |
| Syntax | Code quality, naming, style, idioms | `Prompts/syntax.txt` |

The agents are created once, at startup:

```csharp title="src/Roaster.Reviewer/ReviewerExtensions.cs" linenums="37"
            IReadOnlyList<IReviewAgent> agents =
            [
                new ChatReviewAgent("Security", PromptLoader.Security, chat, chatOptions, agentLogger),
                new ChatReviewAgent("Bug", PromptLoader.Bug, chat, chatOptions, agentLogger),
                new ChatReviewAgent("Syntax", PromptLoader.Syntax, chat, chatOptions, agentLogger),
            ];
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Reviewer/ReviewerExtensions.cs#L37-L42)

To add a fourth agent, write a prompt file and add one line here.

### How a review runs

```mermaid
flowchart TD
    F[Your files] --> M["`Build one message
with line numbers on every line`"]
    M --> S["`Security agent
injection, secrets, weak crypto`"]
    S --> BU["`Bug agent
crashes, wrong logic`"]
    BU --> SY["`Syntax agent
code quality and style`"]
    SY --> P[Read each JSON answer]
    P --> T["`Tag comments
Security, Bug, Syntax`"]
    T --> MERGE["`Merge comments on the same file and line
highest severity wins`"]
    MERGE --> R[(Review)]
```

**Step 1: Build the message.** All files go into one message. Every line gets its number, so the AI can point at the exact line. With more than one file, a list of files is added on top, so the AI looks for problems *between* files.

```csharp title="src/Roaster.Reviewer/Services/AiReviewService.cs" linenums="123" hl_lines="6"
        foreach (var file in files)
        {
            sb.AppendLine($"=== File: {file.FileName} ({file.Language}) ===");
            var lines = file.Content.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                sb.AppendLine($"{i + 1,4} | {lines[i].TrimEnd('\r')}");
            sb.AppendLine();
        }
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Reviewer/Services/AiReviewService.cs#L123-L130)

So the model sees `   5 | var x = 1;` and not just `var x = 1;`.

**Step 2: Add language tips.** For C#, JavaScript and TypeScript, each agent gets extra checks for that language, from `Prompts/Languages/<Agent>/<language>.txt`. Other languages get the general prompt only.

**Step 3: Ask each agent in turn.** The agents run **one after another**, not in parallel, because a local model can only do one job well at a time.

```csharp title="src/Roaster.Reviewer/Services/AiReviewService.cs" linenums="37" hl_lines="5 8 12"
        foreach (var agent in agents)
        {
            // Each agent gets language-specific guidance for its own concern (bug sources,
            // vulnerabilities, or quality idioms) for the languages in this submission.
            var guide = LanguageGuide.ForAgent(agent.Name, languages);
            var message = guide.Length > 0 ? $"{userMessage}\n\n{guide}" : userMessage;

            var result = await agent.ReviewAsync(message, ct);

            // Record every agent's outcome (success or failure) so the Consumer can log
            // one event per agent with its own summary.
            agentResults.Add(new AgentReviewResult(agent.Name, result.Status, result.Summary, result.LineComments.Count));
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Reviewer/Services/AiReviewService.cs#L37-L48)

Each call sends two messages: the agent's **system prompt** (its job and rules) and the **user message** (your code). Here is part of the Security prompt:

```text title="src/Roaster.Reviewer/Prompts/security.txt" linenums="8"
WHAT TO HUNT FOR (security only)
- Injection: SQL, command, path/LDAP/XPath, and unsanitised string concatenation into queries or shells.
- Broken authentication and authorization: missing checks, predictable tokens, privilege escalation.
- Hardcoded secrets: passwords, API keys, connection strings, private keys in source.
- Unsafe deserialization, SSRF, open redirects, and unvalidated/untrusted input reaching a sink.
- Weak or misused cryptography: MD5/SHA1 for passwords, ECB mode, static IVs, missing salt.
- Sensitive data exposure: secrets in logs, error messages, or responses.
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Reviewer/Prompts/security.txt#L8-L14)

Every prompt has the same rule at the end: **when in doubt, stay silent.** A wrong comment is worse than no comment.

**Step 4: Force the answer into JSON.** The request includes a JSON schema (`AiReviewResponse`), and Ollama makes the model follow it. The answer is a summary plus a list of `{ fileName, lineNumber, comment, severity }`.

**Step 5: Read the answer.** Small models still sometimes wrap JSON in a code fence or add text around it. So the parser tries three times before it gives up:

```csharp title="src/Roaster.Reviewer/Services/ReviewResponseParser.cs" linenums="19" hl_lines="3 5 9"
    internal static ReviewerResult Parse(string raw, ILogger logger)
    {
        if (TryParseJson(raw, out var result)) return result!;

        var stripped = Regex.Replace(raw, @"```json\s*([\s\S]*?)\s*```", "$1").Trim();
        if (TryParseJson(stripped, out result)) return result!;

        var first = raw.IndexOf('{');
        var last  = raw.LastIndexOf('}');
        if (first >= 0 && last > first && TryParseJson(raw[first..(last + 1)], out result))
            return result!;

        logger.LogError("Failed to parse AI review response: {Raw}", raw.Length > 500 ? raw[..500] : raw);
        return new ReviewerResult(ReviewStatus.Failed, []);
    }
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Reviewer/Services/ReviewResponseParser.cs#L19-L33)

First as is, then with the code fence removed, then from the first `{` to the last `}`. Comments with a line number below 1 are dropped.

**Step 6: Tag and merge.** Each comment gets its agent's name in front, like `[Security] ...`. Then `CodeReviewService` groups comments by **file and line**. Two agents on the same line become one comment with both texts, and the highest severity wins:

```csharp title="src/Roaster.Consumer/Services/CodeReviewService.cs" linenums="114" hl_lines="2 7"
            var comments = aiResult.LineComments
                .GroupBy(c => (FileName: ResolveFileName(c.FileName, files), c.LineNumber))
                .Select(g => new ReviewLineComment
                {
                    FileName   = g.Key.FileName,
                    LineNumber = g.Key.LineNumber,
                    Comment    = string.Join("\n\n", g.Select(x => x.Comment).Where(s => !string.IsNullOrWhiteSpace(s))),
                    Severity   = (ReviewSeverity)g.Max(x => x.Severity)
                })
                .ToList();
```

[View on GitHub](https://github.com/purkayasta/Roaster/blob/main/src/Roaster.Consumer/Services/CodeReviewService.cs#L114-L123)

If the AI names a file that was not submitted, the comment goes to the first file, so every comment lands on a real tab.

Severity: `10` Gentle · `20` Medium · `30` Brutal.

### When an agent fails

- **One or two agents fail:** the review is still saved. The summary ends with a note that names the missing checks, so a failed agent never looks like "found nothing".
- **All three fail:** the submission is marked `Failed` right away. There is no retry, because the same model would most likely fail the same way.
- **Ollama is unreachable:** this is an exception, not a parse failure. MassTransit retries the whole review (see [Queues and retries](#queues-and-retries)).

### Model settings

Set these in the Consumer's `appsettings.json`, or as environment variables like `Ollama__Temperature`:

| Key | Default | What it does |
|---|---|---|
| `Ollama:Endpoint` | `http://localhost:11434` | Where Ollama runs |
| `Ollama:ModelId` | `qwen2.5-coder:3b` | Which model to use. Pull it with `ollama pull` first |
| `Ollama:Temperature` | `0.2` | Low keeps findings grounded. Higher makes it more creative and less accurate |
| `Ollama:ContextLength` | `8192` | How many tokens the model can read at once. Ollama silently cuts what does not fit |
| `Ollama:MaxOutputTokens` | not set | Limit on the answer length. Left empty so the JSON is not cut off |

### The code behind it

| Class | Job |
|---|---|
| `AiReviewService` | Builds the message, runs the agents, merges their results. Also writes thread replies |
| `ChatReviewAgent` | One agent: one system prompt, one call to the model. Implements `IReviewAgent` |
| `ReviewResponseParser` | Turns the model's text into comments |
| `LanguageGuide` | Picks the language tips for each agent |
| `PromptLoader` | Reads the prompt files, which are embedded in the DLL |

`IReviewAgent` is the seam for the future: moving an agent to another framework means writing one new class.

## Database

PostgreSQL. Tables are created by the SQL scripts in `src/Roaster.Migration/Scripts/`, which are run by **DbUp** (each script only once). EF Core reads and writes the data but does **not** create tables.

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

**Why JSONB?** Files and comments are always read and written together with their parent. One JSON column is simpler than two more tables.

**Soft delete.** Deleting a session sets `IsActive = false`. Lists only show active sessions.

**To change the schema**, add a new numbered script in `Scripts/Tables/` or `Scripts/Indexes/`. Never edit an old one, because DbUp will not run it again.

## Frontend

Blazor WebAssembly: C# that runs inside your browser. The UI uses **MudBlazor**. The code editor is **Monaco** (the VS Code editor), through **BlazorMonaco**.

| Page | URL | Shows |
|---|---|---|
| Dashboard | `/` | All sessions. Create, open, delete |
| Session | `/session/{id}` | Code editor, review comments, chat |
| Events | `/events` | The event log. The "Live" switch refreshes every 5 s |
| Health | `/health` | Is each part working? Press **Refresh** to check again |

```mermaid
flowchart TD
    I["`Index.razor
Dashboard`"] --> SV["`SessionView
session table`"]
    I --> ND[NewSessionDialog]
    S[Session.razor] --> CODE["`Code
editor, file tabs, submit, polling`"]
    CODE --> COM["`Comment
one comment and its chat`"]
    E[Events.razor] --> JV[JsonViewer]
    H[Health.razor]

    I -. uses .-> SS[SessionService]
    S -. uses .-> SS
    CODE -. uses .-> SUB[SubmissionService]
    CODE -. uses .-> RS[ReviewService]
    COM -. uses .-> RS
    E -. uses .-> ES[EventService]
    H -. uses .-> HS[HealthService]
```

- Each service is a small typed `HttpClient`. They all return `ApiResponse<T>`, so pages handle errors the same way.
- The API address comes from `wwwroot/appsettings.json` (`Api:BaseUrl`).
- Monaco is a JavaScript library, so some work goes through JS files: `editorModels.js` (file tabs) and `reviewZones.js` (line highlights).
- Pages share error handling through `Shared/EditorComponentBase.cs`.

## Deployment

`make up` starts the whole stack with Docker Compose. Only Ollama runs outside Docker.

```mermaid
flowchart LR
    subgraph Host["Your machine"]
        OL[Ollama :11434]
        BR[Browser]
        subgraph Docker
            FE["`roaster-frontend
nginx :5094`"]
            API[roaster-api :8080]
            CON[roaster-consumer]
            PG[(postgres :5432)]
            MQ[[rabbitmq :5672 / :15672]]
            MIG["`migration
runs once`"]
        end
    end

    BR -- "loads the app" --> FE
    BR -- "API calls" --> API
    API --> PG
    API --> MQ
    CON --> PG
    CON --> MQ
    CON -- "host.docker.internal" --> OL
    API -. "health check" .-> OL
    MIG --> PG
```

- **Why is Ollama outside Docker?** So it can use your GPU, for example on Apple Silicon. Docker on a Mac cannot.
- **The migration runs once** when the stack starts, creates or updates the tables, then exits.
- **All ports are bound to `127.0.0.1`**, so other machines on your network cannot reach them.

## Known limits

Things the system does **not** do today:

- **No login.** Everyone who can reach it sees every session.
- **No live push.** The browser polls.
- **Deleted sessions are only hidden.** They can still be opened and submitted to by id.
- **Replies are not safe when RabbitMQ is down.** Your reply is saved, but it may never get an answer. Submitting code handles this, replying does not yet.
- **Large files may not fit.** The model reads 8192 tokens by default, and Ollama silently cuts the rest. Raise `Ollama__ContextLength` if needed.
- **One review at a time.** Running more needs a stronger Ollama setup, not only more Consumers.

## Where do I change...?

| I want to change... | Look here |
|---|---|
| What the AI says or looks for | `src/Roaster.Reviewer/Prompts/` |
| Add a fourth AI agent | `src/Roaster.Reviewer/ReviewerExtensions.cs` |
| An API endpoint | `src/Roaster.Api/Endpoints/` (route) and `Services/` (logic) |
| Retries or queue speed | `src/Roaster.Consumer/Program.cs` |
| Which AI errors are retried | `src/Roaster.Reviewer/Models/AiServiceException.cs` |
| How a review is saved | `src/Roaster.Consumer/Services/CodeReviewService.cs` |
| The database | `src/Roaster.Migration/Scripts/` and `src/Roaster.Data/` |
| The editor screen | `src/Roaster.Editor/Components/Code.razor` |
| A health check | `src/Roaster.Api/Health/` and `src/Roaster.Api/Program.cs` |
