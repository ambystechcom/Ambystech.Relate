using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace Ambystech.Relate.AgentFramework;

/// <summary>Supplies facts from a caller-owned Relate database before an agent invocation.</summary>
public sealed class RelateGraphContextProvider : MessageAIContextProvider
{
    private readonly RelateDatabase _database;
    private readonly RelateGraphContextOptions _options;

    public RelateGraphContextProvider(RelateDatabase database, RelateGraphContextOptions options)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Query);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxResults);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxContextCharacters);
        _database = database;
        _options = options;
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
                break;
            }

            output.Append(entry);
            if (++count == _options.MaxResults)
            {
                break;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return count == 0 ? [] : [new ChatMessage(ChatRole.User, output.ToString())];
    }
}
