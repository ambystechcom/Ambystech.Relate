using System.ClientModel;
using Ambystech.Relate;
using Ambystech.Relate.AgentFramework;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OpenAI;

const string project = "examples/AgentFrameworkGraphRecall";
if (args.Contains("--help", StringComparer.Ordinal))
{
    Console.WriteLine($"dotnet run --project {project} -- [--evidence-only] [question]");
    Console.WriteLine("Example: Who owns checkout and its downstream services?");
    Console.WriteLine("Start without a question for interactive chat. Type /exit to finish.");
    return 0;
}

bool evidenceOnly = args.FirstOrDefault() == "--evidence-only";
var question = string.Join(' ', evidenceOnly ? args.Skip(1) : args).Trim();
if (evidenceOnly && question.Length == 0)
{
    question = "Who owns billing?";
}

var dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "Ambystech.Relate", "AgentFrameworkGraphRecall");
Directory.CreateDirectory(dataDirectory);
var databasePath = Path.Combine(dataDirectory, "service-catalog.rl");
using var database = RelateDatabase.Open(databasePath);
ServiceCatalog.SeedIfEmpty(database);
Console.WriteLine($"Database: {databasePath}");

if (evidenceOnly)
{
    Console.WriteLine(question);
    var rows = database.Run(ServiceCatalog.RecallQuery, new { input = question, limit = ServiceCatalog.MaxFacts });
    if (rows.Count == 0)
    {
        Console.WriteLine("No matching catalog evidence.");
    }

    foreach (var row in rows)
    {
        Console.WriteLine($"{row["text"]} [{row["source"]}]");
    }

    return 0;
}

var configuration = new ConfigurationBuilder().AddUserSecrets<Program>().Build();
var key = configuration["Ollama:ApiKey"];
if (string.IsNullOrWhiteSpace(key))
{
    Console.Error.WriteLine($"dotnet user-secrets set \"Ollama:ApiKey\" \"<your-ollama-cloud-key>\" --project {project}");
    Console.Error.WriteLine("Use --evidence-only to explore the catalog locally.");
    return 1;
}

var provider = new RelateGraphContextProvider(database, new()
{
    Query = ServiceCatalog.RecallQuery,
    MaxResults = ServiceCatalog.MaxFacts,
});
var client = new OpenAIClient(new ApiKeyCredential(key),
    new OpenAIClientOptions { Endpoint = new Uri("https://ollama.com/v1") });
using var chat = new EvidenceDisplayClient(client.GetChatClient("gemma4:31b").AsIChatClient());
const string conversationId = "service-catalog-demo";
var memory = new ConversationMemory(database, conversationId);
var agent = new ChatClientAgent(chat, new ChatClientAgentOptions
{
    AIContextProviders = [provider],
    ChatHistoryProvider = new RelateTextChatHistoryProvider(database, conversationId),
    ChatOptions = new()
    {
        Tools =
        [
            AIFunctionFactory.Create(memory.Save, name: "save_memory",
                description: "When asked to remember a fact, save it under a short, specific topic. Reuse that topic when correcting the fact. Returns the stored fact."),
            AIFunctionFactory.Create(memory.Search, name: "search_memory",
                description: "Find previously saved facts by a keyword in the topic or fact. Returns matching topics and facts."),
            AIFunctionFactory.Create(
                (string serviceName, string teamName) => ServiceCatalog.SetOwner(database, serviceName, teamName),
                name: "set_service_owner",
                description: "Save the named team as the owner of the named service, creating the service if needed. Use only for an explicit user request to update the catalog."),
        ],
        Instructions = """
            Use previous conversation turns to recall what the user told you.
            When the user asks you to remember something, call save_memory before confirming.
            When asked about a remembered fact, call search_memory with a relevant keyword.
            For service ownership and dependencies, use the catalog evidence and cite its IDs.
            If neither the conversation nor the catalog answers the question, say what is missing.
            When the user asks to add a service or change its owner, use set_service_owner.
            Ask for any missing service or team name. Confirm the change using the tool result.
            For current ownership, prefer current catalog evidence over past chat turns.
            """,
    },
});

var agentSession = await agent.CreateSessionAsync();
if (question.Length > 0)
{
    Console.WriteLine(question);
    return await AnswerAsync(question) ? 0 : 1;
}

Console.WriteLine("Ask a question or request a catalog update. Type /exit to finish.");
while (true)
{
    Console.Write("You> ");
    var prompt = Console.ReadLine()?.Trim();
    if (prompt is null || prompt.Equals("/exit", StringComparison.OrdinalIgnoreCase))
        break;
    if (prompt.Length > 0)
        await AnswerAsync(prompt);
}

return 0;

async Task<bool> AnswerAsync(string prompt)
{
    try
    {
        Console.WriteLine((await agent.RunAsync(prompt, agentSession)).Text);
        return true;
    }
    catch (ClientResultException error)
    {
        Console.Error.WriteLine($"Ollama Cloud request failed (HTTP {error.Status}). Check your API key and cloud access.");
        return false;
    }
}

