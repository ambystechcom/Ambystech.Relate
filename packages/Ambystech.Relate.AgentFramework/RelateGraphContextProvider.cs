using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ambystech.Relate.AgentFramework;

/// <summary>Supplies facts from a caller-owned Relate database before an agent invocation.</summary>
public sealed class RelateGraphContextProvider : MessageAIContextProvider
{
    private static readonly Action<ILogger, int, int, Exception?> FactsDropped = LoggerMessage.Define<int, int>(
        LogLevel.Warning, new EventId(1, nameof(FactsDropped)),
        "Graph context stopped after {Count} fact(s): the next fact does not fit MaxContextCharacters ({Budget}). " +
        "Raise the budget or return shorter text.");

    private readonly RelateDatabase _database;
    private readonly RelateGraphContextOptions _options;
    private readonly ILogger _logger;

    /// <param name="logger">Optional. Receives a warning when facts are dropped because they do not fit <see cref="RelateGraphContextOptions.MaxContextCharacters"/>.</param>
    public RelateGraphContextProvider(RelateDatabase database, RelateGraphContextOptions options, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Query);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxResults);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxContextCharacters);
        _database = database;
        _options = options;
        _logger = logger ?? NullLogger.Instance;
    }

    protected override async ValueTask<IEnumerable<ChatMessage>> ProvideMessagesAsync(
        InvokingContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        var input = context.RequestMessages.LastOrDefault(message => message.Role == ChatRole.User)?.Text;
        if (string.IsNullOrWhiteSpace(input))
        {
            return [];
        }

        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["input"] = input,
            ["limit"] = _options.MaxResults,
        };
        if (_options.CreateParametersAsync is { } createParameters)
        {
            var additional = await createParameters(context, input, cancellationToken).ConfigureAwait(false);
            foreach (var (name, value) in additional)
            {
                if (!parameters.TryAdd(name, value))
                {
                    throw new InvalidOperationException($"Query parameter '{name}' is reserved.");
                }
            }
        }

        using var session = _database.OpenSession();
        var result = await session.RunAsync(_options.Query, parameters, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!result.Keys.Contains("text", StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The recall query must return a 'text' column.");
        }

        var output = new StringBuilder("Retrieved graph context");
        var count = 0;
        var dropped = 0;
        foreach (var row in result)
        {
            if (row["text"] is not string fact)
            {
                throw new InvalidOperationException("Column 'text' must contain a string.");
            }

            if (string.IsNullOrWhiteSpace(fact))
            {
                continue;
            }

            row.TryGetValue("source", out var source);
            if (source is not (null or string))
            {
                throw new InvalidOperationException("Column 'source' must contain a string or null.");
            }

            var entry = string.IsNullOrWhiteSpace((string?)source)
                ? $"\n- {fact}"
                : $"\n- {fact} (source: {source})";
            if (entry.Length > _options.MaxContextCharacters - output.Length)
            {
                dropped++;
                break;
            }

            output.Append(entry);
            if (++count == _options.MaxResults)
            {
                break;
            }
        }

        if (dropped > 0)
        {
            FactsDropped(_logger, count, _options.MaxContextCharacters, null);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return count == 0 ? [] : [new ChatMessage(ChatRole.User, output.ToString())];
    }
}
