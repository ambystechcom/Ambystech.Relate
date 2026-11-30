using Ambystech.Relate.AgentFramework;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Xunit;

namespace Ambystech.Relate.Tests;

public class GraphContextTests
{
    private sealed class RecordingClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant,
                string.Join("\n", messages.Select(message => message.Text)))));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static ChatClientAgent Agent(RelateDatabase db, RelateGraphContextOptions options) =>
        new(new RecordingClient(), new ChatClientAgentOptions
        {
            AIContextProviders = [new RelateGraphContextProvider(db, options)],
        });

    [Fact]
    public async Task ConversationResumesFromFileWithOrderedScopedHistory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.rl");
        static ChatClientAgent Conversation(RelateDatabase database, string id) =>
            new(new RecordingClient(), new ChatClientAgentOptions
            {
                ChatHistoryProvider = new RelateTextChatHistoryProvider(database, id, maxTurns: 1),
            });

        try
        {
            using (var db = RelateDatabase.Open(path))
            {
                await Conversation(db, "demo").RunAsync("Call me Ada.");
                await Conversation(db, "other").RunAsync("Call me Bob.");
            }

            using var reopened = RelateDatabase.Open(path);
            var answer = await Conversation(reopened, "demo").RunAsync("What is my name?");
            // The recording client echoes the request, so the first answer also says "Call me Ada."
            Assert.Contains("Call me Ada.\nCall me Ada.\nWhat is my name?", answer.Text);
            Assert.DoesNotContain("Bob", answer.Text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AgentReceivesScopedFactsAlongsideOriginalQuestion()
    {
        using var db = RelateDatabase.Open();
        db.Run("""
            CREATE (:Service {name:'billing', tenant:'a', catalogId:'catalog/a'})-[:OWNED_BY]->(:Team {name:'Payments'}),
                   (:Service {name:'billing', tenant:'b', catalogId:'catalog/b'})-[:OWNED_BY]->(:Team {name:'Finance'})
            """);
        var scopes = new Dictionary<AgentSession, string>();
        var agent = Agent(db, new()
        {
            Query = """
                MATCH (s:Service)-[:OWNED_BY]->(t:Team)
                WHERE toLower($input) CONTAINS s.name AND s.tenant = $tenant
                RETURN t.name + ' owns ' + s.name AS text, s.catalogId AS source
                ORDER BY text LIMIT $limit
                """,
            CreateParametersAsync = (ctx, _, _) => ValueTask.FromResult<IReadOnlyDictionary<string, object?>>(
                new Dictionary<string, object?> { ["tenant"] = scopes[ctx.Session!] }),
        });
        var first = await agent.CreateSessionAsync();
        var second = await agent.CreateSessionAsync();
        scopes[first] = "a";
        scopes[second] = "b";
        var answers = await Task.WhenAll(agent.RunAsync("Who owns billing?", first), agent.RunAsync("Who owns billing?", second));
        Assert.Contains("Who owns billing?", answers[0].Text);
        Assert.Contains("Payments owns billing (source: catalog/a)", answers[0].Text);
        Assert.DoesNotContain("Finance", answers[0].Text);
        Assert.Contains("Finance owns billing (source: catalog/b)", answers[1].Text);
        Assert.DoesNotContain("Payments", answers[1].Text);
        Assert.Equal(1L, db.Run("RETURN 1").Scalar<long>());
    }

    [Theory]
    [InlineData("RETURN 1 AS text", "text")]
    [InlineData("RETURN 'x' AS wrong", "text")]
    [InlineData("RETURN 'x' AS text, 1 AS source", "source")]
    public async Task InvalidProjectionIdentifiesColumn(string query, string column)
    {
        using var db = RelateDatabase.Open();
        var agent = Agent(db, new() { Query = query });
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => agent.RunAsync("question"));
        Assert.Contains(column, ex.Message);
    }

    [Theory]
    [InlineData("MATCH (n:Missing) RETURN n.name AS text", "question", 4000)]
    [InlineData("RETURN 'example' AS text", "question", 25)]
    [InlineData("RETURN ' ' AS text", "question", 4000)]
    [InlineData("invalid cypher", "   ", 4000)]
    public async Task EmptyRecallAddsNoContext(string query, string input, int budget)
    {
        using var db = RelateDatabase.Open();
        var agent = Agent(db, new() { Query = query, MaxContextCharacters = budget });
        Assert.DoesNotContain("Retrieved graph context", (await agent.RunAsync(new ChatMessage(ChatRole.User, input))).Text);
    }

    private sealed class CapturingLogger : Microsoft.Extensions.Logging.ILogger
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
            TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Warning) Warnings.Add(formatter(state, exception));
        }
    }

    [Fact]
    public async Task WarnsWhenAFactDoesNotFitTheBudget()
    {
        using var db = RelateDatabase.Open();
        var logger = new CapturingLogger();
        var agent = new ChatClientAgent(new RecordingClient(), new ChatClientAgentOptions
        {
            AIContextProviders =
            [
                new RelateGraphContextProvider(db, new() { Query = "RETURN 'example' AS text", MaxContextCharacters = 25 }, logger),
            ],
        });
        Assert.DoesNotContain("Retrieved graph context", (await agent.RunAsync("question")).Text);
        Assert.Single(logger.Warnings);
        Assert.Contains("MaxContextCharacters", logger.Warnings[0]);
    }

    [Fact]
    public async Task PreservesOrderAndCapsResults()
    {
        using var db = RelateDatabase.Open();
        var agent = Agent(db, new() { Query = "UNWIND ['b','a','c'] AS item RETURN item AS text ORDER BY text", MaxResults = 2 });
        var response = await agent.RunAsync("question");
        Assert.Contains("Retrieved graph context\n- a\n- b", response.Text);
        Assert.DoesNotContain("- c", response.Text);
    }

    [Theory]
    [InlineData("limit")]
    [InlineData("input")]
    public async Task RejectsReservedParameters(string name)
    {
        using var db = RelateDatabase.Open();
        var agent = Agent(db, new()
        {
            Query = "RETURN $input AS text",
            CreateParametersAsync = (_, _, _) => ValueTask.FromResult<IReadOnlyDictionary<string, object?>>(
                new Dictionary<string, object?> { [name] = "collision" }),
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => agent.RunAsync("question"));
    }

    [Fact]
    public async Task HonorsCancellation()
    {
        using var db = RelateDatabase.Open();
        var agent = Agent(db, new() { Query = "RETURN $input AS text" });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            agent.RunAsync("question", cancellationToken: new CancellationToken(true)));
    }
}

