using Microsoft.Extensions.AI;

// Inspect the outgoing, non-streaming request so the demo shows the exact
// evidence supplied by the provider without running the lookup a second time.
internal sealed class EvidenceDisplayClient(IChatClient innerClient) : DelegatingChatClient(innerClient)
{
    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var request = messages.ToArray();
        var evidence = request.FirstOrDefault(message =>
            message.Role == ChatRole.User && message.Text.StartsWith("Retrieved graph context\n", StringComparison.Ordinal));
        Console.WriteLine(evidence?.Text ?? "No matching catalog evidence.");
        Console.WriteLine();
        return base.GetResponseAsync(request, options, cancellationToken);
    }
}
