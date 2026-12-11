# Roaster API

This page explains every endpoint of the backend (`Roaster.Api`): what it does, what you send, what you get back, and what happens behind it.

## Basics

| Thing | Value |
|---|---|
| Base URL (Docker) | `http://localhost:8080` |
| Format | JSON, field names in `camelCase` |
| Login / auth | **None.** Anyone who can reach the API can use it |
| Try it in the browser | `http://localhost:8080/scalar/v1` |
| OpenAPI file | `http://localhost:8080/openapi/v1.json` |
| CORS | Only the origins listed in `Cors:Origins` |

You can send an `X-Correlation-Id` header (a GUID). The API puts it in its logs and sends it back. If you don't send one, the API makes one.

## Four words you need

| Word | Meaning |
|---|---|
| **Session** | A named workspace. "My login page". |
| **Submission** | The code you sent for review (one or more files). A session shows its **latest** submission. |
| **Review** | The AI's answer: a summary and comments on lines. |
| **Thread** | A chat under one comment: you reply, the AI replies back. |

## All endpoints

| Method | Path | What it does |
|---|---|---|
| `POST` | [`/api/sessions`](#1-create-a-session) | Create a session |
| `GET` | [`/api/sessions`](#2-list-sessions) | List sessions |
| `GET` | [`/api/sessions/{id}`](#3-get-one-session) | Get one session with its code |
| `DELETE` | [`/api/sessions/{id}`](#4-delete-a-session) | Delete a session (soft delete) |
| `POST` | [`/api/submissions`](#5-submit-code-for-review) | Send code for review |
| `GET` | [`/api/submissions/{id}`](#6-get-a-submission) | Check a submission's status |
| `GET` | [`/api/submissions/{id}/review`](#7-get-the-review) | Get the review |
| `POST` | [`/api/submissions/{subId}/reviews/{revId}/lines/{line}/threads`](#8-reply-to-a-comment) | Reply to a comment |
| `GET` | [`/api/threads/{threadId}/replies`](#9-get-the-conversation) | Read a thread |
| `PATCH` | [`/api/submissions/{subId}/reviews/{revId}/lines/{line}/resolve`](#10-resolve-a-comment) | Mark a comment as done |
| `GET` | [`/api/events`](#11-read-the-event-log) | Read the history of what happened |
| `GET` | [`/health`](#12-health-check) | Can the API serve requests? (for Docker) |
| `GET` | [`/api/health`](#13-health-report) | Is every part of the system working? |

## The normal order of calls

The review takes time, so the API does not make you wait. It says "got it" and you ask again later. This is called **polling**.

```mermaid
sequenceDiagram
    autonumber
    participant C as Client
    participant A as API
    C->>A: POST /api/sessions
    A-->>C: 201 session id
    C->>A: POST /api/submissions (session id + files)
    A-->>C: 202 submission id
    loop every 3 seconds
        C->>A: GET /api/submissions/{id}/review
        A-->>C: 204 not ready yet
    end
    A-->>C: 200 review with comments
    C->>A: POST .../lines/{line}/threads?fileName=...
    A-->>C: 202 thread id
    loop every 2 seconds
        C->>A: GET /api/threads/{threadId}/replies
        A-->>C: 200 messages so far
    end
```

## Sessions

### 1. Create a session

`POST /api/sessions`

```json
{ "name": "Login page", "isMultiFile": false }
```

| Field | Required | Rules |
|---|---|---|
| `name` | yes | 1 to 255 characters |
| `isMultiFile` | no | `true` shows file tabs in the editor. Default `false` |

**201 Created**

```json
{
  "id": "0198f0a2-7c1e-7b3a-9f10-2a6d5c8e4b11",
  "name": "Login page",
  "createdAt": "2026-01-15T10:00:00Z",
  "isMultiFile": false
}
```

| Error | When |
|---|---|
| `400` | `name` is missing or too long |

### 2. List sessions

`GET /api/sessions?page=1&pageSize=20`

Both query values are **required**. A value below 1 falls back to page `1` and size `20`.

Returns active sessions, newest first.

**200 OK**

```json
[
  {
    "submissionId": 42,
    "sessionId": "0198f0a2-7c1e-7b3a-9f10-2a6d5c8e4b11",
    "sessionName": "Login page",
    "status": "Completed",
    "sessionCreatedAt": "2026-01-15T10:00:00Z",
    "totalComments": 4,
    "resolvedComments": 1,
    "isMultiFile": false
  }
]
```

`submissionId` and `status` are `null` if nothing was submitted yet.

### 3. Get one session

`GET /api/sessions/{id}`

Returns the session plus the files of its **latest** submission, so the editor can show your code again.

**200 OK**

```json
{
  "id": "0198f0a2-7c1e-7b3a-9f10-2a6d5c8e4b11",
  "name": "Login page",
  "createdAt": "2026-01-15T10:00:00Z",
  "status": "Completed",
  "submissionId": 42,
  "totalComments": 4,
  "resolvedComments": 1,
  "isMultiFile": false,
  "payloads": [
    { "fileName": "main.cs", "content": "var x = 1;", "language": "csharp" }
  ]
}
```

| Error | When |
|---|---|
| `404` | No session with this id |

### 4. Delete a session

`DELETE /api/sessions/{id}`

This is a **soft delete**: the row stays in the database with `IsActive = false`. It disappears from the list. You can still open it by id.

| Response | When |
|---|---|
| `204` | Deleted |
| `404` | No session with this id |

## Submissions

### 5. Submit code for review

`POST /api/submissions`

```json
{
  "sessionId": "0198f0a2-7c1e-7b3a-9f10-2a6d5c8e4b11",
  "files": [
    { "fileName": "main.cs", "content": "var x = 1;", "language": "csharp" }
  ]
}
```

| Field | Required | Rules |
|---|---|---|
| `sessionId` | yes | Must be an existing session |
| `files` | yes | At least 1 file |
| `files[].fileName` | yes | Any text |
| `files[].content` | yes | 1 to 50,000 characters |
| `files[].language` | yes | `csharp`, `javascript`, `typescript`, `python`, `java`, `go`, `rust`, `cpp`, `sql`, `json` |

**202 Accepted** (the `Location` header points to the new submission)

```json
{
  "id": 42,
  "fileNames": ["main.cs"],
  "status": "Submitted",
  "createdAt": "2026-01-15T10:01:00Z",
  "updatedAt": "2026-01-15T10:01:00Z"
}
```

**What happens inside:**

```mermaid
flowchart TD
    A[Request arrives] --> B{Session exists?}
    B -- no --> E404[404]
    B -- yes --> C{"`A review already running
for this session?`"}
    C -- yes --> E409[409]
    C -- no --> D[Remove hidden control characters from code]
    D --> F[("`Save submission + 'Submitted' event
in one transaction`")]
    F --> G{"`Send message to RabbitMQ
within 10 seconds?`"}
    G -- no --> H[Mark submission Failed] --> E500[500]
    G -- yes --> I[202 Accepted]
```

| Error | When |
|---|---|
| `400` | A field breaks the rules above |
| `404` | Session not found |
| `409` | The last submission is still `Submitted` or `Processing`. Wait for it |
| `500` | RabbitMQ did not take the message. The submission is marked `Failed`, so you can submit again |

### 6. Get a submission

`GET /api/submissions/{id}`

**200 OK**: same shape as the response of "Submit code". **404** if not found.

| `status` | Meaning |
|---|---|
| `Submitted` | Waiting in the queue |
| `Processing` | The AI is reading it |
| `Completed` | Review is ready |
| `Failed` | Something broke. See the [event log](#11-read-the-event-log) |

## Review

### 7. Get the review

`GET /api/submissions/{id}/review`

This is the endpoint you poll.

| Response | Meaning | What you should do |
|---|---|---|
| `204 No Content` | Not ready yet | Ask again in a few seconds |
| `200 OK` | Ready | Show it |
| `409 Conflict` | The review failed | Stop asking |
| `404 Not Found` | No such submission | Stop asking |

**200 OK**

```json
{
  "id": 7,
  "submissionId": 42,
  "summary": "[Security] Locked down.\n[Bug] One crash waiting to happen.",
  "createdAt": "2026-01-15T10:02:30Z",
  "comments": [
    {
      "lineNumber": 5,
      "comment": "[Bug] This will throw when the list is empty. Bold strategy.",
      "severity": "Medium",
      "threadId": null,
      "isResolved": false,
      "fileName": "main.cs"
    }
  ]
}
```

- `severity` is `Gentle`, `Medium` or `Brutal`.
- The `[Security]`, `[Bug]` or `[Syntax]` tag tells you which AI reviewer wrote it.
- If two reviewers comment on the same line, you get **one** comment with both texts.
- `threadId` is `null` until someone replies to or resolves that comment.

## Threads

A comment is identified by **line number + file name**. That is why `fileName` is a required query value below.

### 8. Reply to a comment

`POST /api/submissions/{submissionId}/reviews/{reviewId}/lines/{lineNumber}/threads?fileName=main.cs`

```json
{ "content": "This list can never be empty." }
```

`content` is required, 1 to 5,000 characters.

**202 Accepted**

```json
{ "threadId": 3, "replyId": 10 }
```

The API saves your reply, creates the thread if it is the first reply, and sends a message to RabbitMQ. The AI answers later, so poll the next endpoint.

| Error | When |
|---|---|
| `400` | Text breaks the rules, or the review has no comment on that file and line |
| `404` | Review not found for this submission |

### 9. Get the conversation

`GET /api/threads/{threadId}/replies`

**200 OK**, oldest first:

```json
[
  { "id": 10, "content": "This list can never be empty.", "isAiReply": false, "createdAt": "2026-01-15T10:05:00Z" },
  { "id": 11, "content": "Famous last words.", "isAiReply": true, "createdAt": "2026-01-15T10:05:20Z" }
]
```

**404** if the thread does not exist.

### 10. Resolve a comment

`PATCH /api/submissions/{submissionId}/reviews/{reviewId}/lines/{lineNumber}/resolve?fileName=main.cs`

No body. Works even if nobody replied yet.

| Response | When |
|---|---|
| `204` | Marked as resolved |
| `404` | Review or comment not found |

## Events

### 11. Read the event log

`GET /api/events?page=1&pageSize=30&sessionId={optional}`

`page` and `pageSize` are **required**. A value below 1 falls back to page `1` and size `30`. Newest first.

**200 OK**

```json
[
  {
    "eventId": 99,
    "submissionId": 42,
    "sessionId": "0198f0a2-7c1e-7b3a-9f10-2a6d5c8e4b11",
    "eventType": "ReviewCompleted",
    "occurredAt": "2026-01-15T10:02:30Z",
    "language": "csharp",
    "metadata": null,
    "modelId": "qwen2.5-coder:3b",
    "queueWaitMs": 120,
    "reviewDurationMs": 85000,
    "totalDurationMs": 85200
  }
]
```

| `eventType` | Written by | Meaning |
|---|---|---|
| `Submitted` | API | Code was received |
| `ProcessingStarted` | Consumer | Review began |
| `AgentCompleted` | Consumer | One AI reviewer finished. `metadata` has its name, status, summary and comment count |
| `ReviewCompleted` | Consumer | Review saved. Only this type has the model and timing fields |
| `Failed` | Consumer | A review or reply attempt failed. `metadata` has `error`, `type`, `willRetry`, and for AI errors `caller`, `model`, `endpoint`, `statusCode`. See [System design](SYSTEM-DESIGN.md#events) |
| `UserReplied` | API | You replied to a comment |
| `AiReplied` | Consumer | The AI replied |

`metadata` is a JSON **string**, not an object.

**404** if you filter by a `sessionId` that does not exist.

## Health

### 12. Health check

`GET /health`

Docker uses this to know if the API container is fine.

| Response | Meaning |
|---|---|
| `200 Healthy` | PostgreSQL and RabbitMQ are reachable |
| `503 Unhealthy` | One of them is down |

It does **not** check Ollama or the Consumer. A missing AI model should not make Docker think the API is broken. Use the health report for that.

### 13. Health report

`GET /api/health`

Checks every part of the system and says what is wrong. The **Health** page in the editor shows this.

Always **200**. The overall result is in `status`.

```json
{
  "status": "Unhealthy",
  "checkedAt": "2026-12-11T10:00:00Z",
  "totalDurationMs": 42.5,
  "checks": [
    { "name": "postgres", "status": "Healthy", "description": null, "durationMs": 8.1 },
    { "name": "rabbitmq", "status": "Healthy", "description": null, "durationMs": 12.4 },
    { "name": "consumer", "status": "Healthy", "description": "Listening on code-submitted, user-thread-reply.", "durationMs": 20.3 },
    { "name": "ollama", "status": "Unhealthy", "description": "Model qwen2.5-coder:3b is not pulled. Run: ollama pull qwen2.5-coder:3b", "durationMs": 6.2 }
  ]
}
```

| Check | Healthy when |
|---|---|
| `postgres` | The database answers |
| `rabbitmq` | The queue answers |
| `consumer` | Someone is listening on the `code-submitted` and `user-thread-reply` queues |
| `ollama` | Ollama answers **and** the model in `Ollama:ModelId` is pulled |

`status` is `Healthy` only if every check is `Healthy`. Each check gives up after 5 seconds.

> **Good to know** The API reads `Ollama:Endpoint` and `Ollama:ModelId` only for this check. Keep them the same as the Consumer's, or the report checks the wrong model.

## Try it with curl

```bash
API=http://localhost:8080

# 1. create a session and copy the "id" from the answer
curl -X POST $API/api/sessions -H 'Content-Type: application/json' \
  -d '{"name":"demo"}'

# 2. submit code (paste your session id)
curl -X POST $API/api/submissions -H 'Content-Type: application/json' \
  -d '{"sessionId":"PASTE-ID","files":[{"fileName":"main.js","language":"javascript","content":"eval(userInput)"}]}'

# 3. ask for the review (repeat until you get 200)
curl -i $API/api/submissions/1/review
```
