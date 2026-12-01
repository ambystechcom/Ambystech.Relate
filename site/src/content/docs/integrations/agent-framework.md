---
title: Microsoft Agent Framework
description: Give a Microsoft Agent Framework agent facts from a Relate graph before each model call, and keep its chat history in the same store.
---

`Ambystech.Relate.AgentFramework` connects an embedded Relate database to a [Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/) `ChatClientAgent`. It ships two providers:

| Type | Plugs into | What it does |
| --- | --- | --- |
| `RelateGraphContextProvider` | `ChatClientAgentOptions.AIContextProviders` | Runs your Cypher query before each model call and adds the returned facts to the prompt. |
| `RelateTextChatHistoryProvider` | `ChatClientAgentOptions.ChatHistoryProvider` | Saves each text exchange to the graph and replays recent turns. |

It targets net8.0 and net10.0, like the core library. Its version always equals the `Ambystech.Relate` version: both are released together.

The package depends only on `Microsoft.Agents.AI.Abstractions`. `ChatClientAgent` lives in `Microsoft.Agents.AI`, so add that package and a chat client to your application as well.

```bash
dotnet add package Ambystech.Relate.AgentFramework
```

## Graph context

Write the retrieval query yourself. The provider binds the latest user message to `$input` and the result limit to `$limit`.

```csharp
using Ambystech.Relate;
using Ambystech.Relate.AgentFramework;
using Microsoft.Agents.AI;

using var database = RelateDatabase.Open("team.rl");
var provider = new RelateGraphContextProvider(database, new()
{
    Query = """
        MATCH (s:Service)-[:OWNED_BY]->(t:Team)
        WHERE toLower($input) CONTAINS s.name
        RETURN t.name + ' owns ' + s.name AS text, s.catalogId AS source
        ORDER BY text LIMIT $limit
        """,
});
var agent = new ChatClientAgent(chatClient, new ChatClientAgentOptions
{
    AIContextProviders = [provider],
});
```

Rules for the query:

- Each row returns a string `text` and may return a nullable string `source`. Blank facts are skipped.
- Entries are added whole. When the next fact does not fit, the lookup stops there. Pass an `ILogger` as the third constructor argument to get a warning when that happens, which is how you notice a first fact that is longer than the budget.
- Always put `LIMIT $limit` in the query. Relate materializes the whole result, so a limit in Cypher is the only way to bound it.
- `MaxResults` (default 5) is bound to `$limit`. `MaxContextCharacters` (default 4000) caps the total text; complete entries are added in query order until the cap.
- An empty result adds nothing to the prompt.
- Query and projection errors propagate to the caller.
- The names `input` and `limit` are reserved parameter names.

Keep the database open for the agent's lifetime. Each lookup opens its own session. Cancellation can stop a lookup before it starts or discard a finished result, but a native query already running completes (see [Threading and store model](/reference/threading-and-store-model/)).

## Treat retrieved text as prompt input

Retrieved facts are added to the prompt as a `User` message. If people you do not trust can write text into the graph (submissions, scraped pages, tickets), that text can carry instructions the model may follow. Return only fields you trust, sanitize on write, and be careful about giving an agent powerful tools while it reads such facts.

## Vector search and evidence

For a graph with a [vector index](/guides/vector-index/) on `Fact.embedding`, compute the query embedding in your application and bind it with `CreateParametersAsync`, then traverse to the evidence. `embedAsync` returns a `float[]` with the index's dimensions.

```csharp
var options = new RelateGraphContextOptions
{
    Query = """
        MATCH (f:Fact)
        SEARCH f IN (VECTOR INDEX fact_embedding FOR $q LIMIT 5) SCORE AS score
        MATCH (f)-[:FROM]->(e:Episode)
        RETURN f.text AS text, e.text AS source ORDER BY score DESC LIMIT $limit
        """,
    CreateParametersAsync = async (context, input, cancellationToken) =>
        new Dictionary<string, object?> { ["q"] = await embedAsync(input, cancellationToken) },
};
```

For a graph shared by several tenants, bind the tenant identifier from trusted session state in the callback and filter on it in Cypher before selecting the top results. See [Agent memory](/guides/agent-memory/) for the underlying pattern.

## Conversation memory

To keep a text conversation across runs, set the chat history provider with a stable, application-assigned conversation id:

```csharp
var agent = new ChatClientAgent(chatClient, new ChatClientAgentOptions
{
    AIContextProviders = [provider],
    ChatHistoryProvider = new RelateTextChatHistoryProvider(database, conversationId),
});
```

- Reopen the same store and reuse the id to resume.
- Each completed text exchange is saved in one write.
- Up to 12 prior turns are replayed in chronological order. Pass `maxTurns` to change the window.

## Example

`examples/AgentFrameworkGraphRecall` in the repository is a runnable sample of both providers.
