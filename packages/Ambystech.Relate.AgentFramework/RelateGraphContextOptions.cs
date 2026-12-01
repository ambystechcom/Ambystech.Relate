using Microsoft.Agents.AI;

namespace Ambystech.Relate.AgentFramework;

/// <summary>Describes a parameterized retrieval query over an application-owned graph.</summary>
public sealed class RelateGraphContextOptions
{
    public required string Query { get; init; }
    public int MaxResults { get; init; } = 5;
    public int MaxContextCharacters { get; init; } = 4000;
    public Func<MessageAIContextProvider.InvokingContext, string, CancellationToken,
        ValueTask<IReadOnlyDictionary<string, object?>>>? CreateParametersAsync { get; init; }
}
