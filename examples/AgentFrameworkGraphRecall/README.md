# Graph recall with Ollama Cloud

Ask who owns a service or who to contact when a dependency breaks. Both modes open the same persistent `service-catalog.rl` and print its full path at startup. On Windows the file lives at `%LOCALAPPDATA%\Ambystech.Relate\AgentFrameworkGraphRecall\service-catalog.rl`, so Visual Studio and the CLI share it. The sample seeds an empty graph with three services. Checkout belongs to Commerce and depends on billing (Payments) and inventory (Fulfillment). Subsequent runs reuse the graph and preserve your edits.

## Explore the graph locally

From the repository root, with the .NET 10 SDK and [Relate natives staged](../../README.md), run:

```powershell
dotnet run --project examples/AgentFrameworkGraphRecall -- --evidence-only "Who owns checkout and its downstream services?"
```

The query follows the ownership and dependency edges and prints:

```text
Commerce owns checkout. checkout depends on billing, owned by Payments [catalog/checkout]
Commerce owns checkout. checkout depends on inventory, owned by Fulfillment [catalog/checkout]
```

This mode runs locally without credentials. Try "Who owns billing?" for a single fact, or "Who owns shipping?" for an empty lookup. Retrieval matches service names appearing in the question, ignoring case.

## Ask the agent

Set the example's Ollama Cloud API key in local .NET User Secrets, then run the same question through the agent:

```powershell
dotnet user-secrets set "Ollama:ApiKey" "<your-ollama-cloud-key>" --project examples/AgentFrameworkGraphRecall
dotnet run --project examples/AgentFrameworkGraphRecall -- "Who owns checkout and its downstream services?"
```

The console shows the retrieved context sent to Ollama Cloud and the answer from `gemma4:31b`. The agent is instructed to cite catalog IDs and identify missing evidence. The key stays in your local user profile.

In Visual Studio, select **AgentFrameworkGraphRecall** as the startup project. Use **Manage User Secrets** on that project to set `Ollama:ApiKey`, then press **Ctrl+F5** to start interactive chat. From the CLI, run `dotnet run --project examples/AgentFrameworkGraphRecall` without arguments.

At the `You>` prompt, try these in order:

```text
Add a shipping service owned by Logistics.
Change the owner of shipping to Fulfillment.
Who owns shipping?
/exit
```

The agent can call `set_service_owner` to create a service or replace its ownership relationship. Each update commits to the local catalog. After exiting, check the saved fact without a model call:

```powershell
dotnet run --project examples/AgentFrameworkGraphRecall -- --evidence-only "Who owns shipping?"
```

## Conversation memory

Ask “Remember that my release codename is Juniper” to invoke `save_memory`.
The tool writes a topic and fact to the local graph. Saving a correction under
the same topic updates that fact. After restarting, ask “What release codename
did I ask you to remember?” The agent can call `search_memory` to look up the
saved fact even after the original turn has left its recent chat history.

The agent uses the same `service-catalog.rl` for its conversation memory. Each successful chat turn stores the user's text and the assistant's reply. Each invocation sends the most recent 12 completed turns of the local demo conversation to Ollama Cloud along with the current question. Older turns remain on disk. Evidence-only mode queries the service catalog without creating a chat turn.

Try these as separate processes to see recall across a restart:

```powershell
dotnet run --project examples/AgentFrameworkGraphRecall -- "Remember that my release codename is Juniper."
dotnet run --project examples/AgentFrameworkGraphRecall -- "What release codename did I give you?"
```

## Follow the code

- [ServiceCatalog.cs](ServiceCatalog.cs) defines the seed data and the parameterized Cypher query used in both modes.
- [Program.cs](Program.cs) registers the graph context provider and configures the Ollama Cloud agent.
- [EvidenceDisplayClient.cs](EvidenceDisplayClient.cs) displays the provider's contribution as the outgoing request passes to the chat client.

