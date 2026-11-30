# Ambystech.Relate.AgentFramework

Give a Microsoft Agent Framework agent facts from an existing Relate database before each model call. Install `Ambystech.Relate.AgentFramework` and use it with your application's `ChatClientAgent`.

The package depends only on `Microsoft.Agents.AI.Abstractions`. `ChatClientAgent` lives in `Microsoft.Agents.AI`, so add that package (and a chat client) to your application too.

Its version always equals the `Ambystech.Relate` version: both packages are released together from the same tag.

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

Supply application-authored retrieval Cypher. Each row must return a string `text` and may include a nullable string `source`. Blank facts are skipped. The provider binds the latest user message to `$input` and `MaxResults` (default 5) to `$limit`. Use a query-side limit because Relate materializes the result. Complete entries are appended in query order up to `MaxContextCharacters` (default 4000); when the next fact does not fit, the lookup stops there and, if you pass an `ILogger` to the provider, logs a warning, so an oversized first fact is visible instead of silently returning no context. An empty lookup contributes no message. Query and projection errors propagate to the caller.

Keep the database open for the agent's lifetime. Each lookup opens its own session. Cancellation can prevent execution or discard a completed result. A native query already running completes synchronously.

## Conversation memory

To persist a text conversation across runs, set `ChatClientAgentOptions.ChatHistoryProvider` to `new RelateTextChatHistoryProvider(database, conversationId)`. Use a stable, application-assigned ID per conversation. Reopen the same store and reuse the ID to resume. The provider saves each completed text exchange in one write and replays up to 12 prior turns in chronological order. Set `maxTurns` to change the replay window.

## Vector search and evidence

For a graph with a vector index on `Fact.embedding`, bind a query vector from your application's embedding service and traverse to its evidence. In this snippet `embedAsync` returns a `float[]` of the index's configured dimensions.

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

For a shared graph, bind tenant identifiers from trusted session state in the callback and filter in Cypher before selecting the top results. The names `input` and `limit` are reserved.

## Security: retrieved text is prompt input

Retrieved facts are added to the prompt as a `User` message. If any text in the graph can be written by untrusted people (user submissions, scraped pages, tickets), it can contain instructions that the model may follow. Return only fields you trust, keep that text out of the graph or sanitize it on write, and do not give an agent that reads such facts powerful tools without review.
