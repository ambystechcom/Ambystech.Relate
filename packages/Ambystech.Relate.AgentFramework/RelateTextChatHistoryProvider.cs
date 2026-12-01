using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace Ambystech.Relate.AgentFramework;

/// <summary>Persists completed, text-only user/assistant turns for one conversation.</summary>
public sealed class RelateTextChatHistoryProvider : ChatHistoryProvider
{
    private readonly RelateDatabase _database;
    private readonly string _conversationId;
    private readonly int _maxTurns;

    public RelateTextChatHistoryProvider(RelateDatabase database, string conversationId, int maxTurns = 12)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTurns);
        _database = database;
        _conversationId = conversationId;
        _maxTurns = maxTurns;
    }

    protected override async ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
        InvokingContext context, CancellationToken cancellationToken)
    {
        using var session = _database.OpenSession();
        var turns = await session.RunAsync("""
            MATCH (t:RelateChatTurn {conversation: $id})
            RETURN t.questions AS questions, t.answers AS answers
            ORDER BY t.sequence DESC LIMIT $limit
            """, new Dictionary<string, object?> { ["id"] = _conversationId, ["limit"] = _maxTurns },
            cancellationToken).ConfigureAwait(false);
        var history = new List<ChatMessage>();
        foreach (var turn in turns.Reverse())
        {
            foreach (var question in (IEnumerable<object?>)turn["questions"]!)
                history.Add(new ChatMessage(ChatRole.User, (string)question!));
            foreach (var answer in (IEnumerable<object?>)turn["answers"]!)
                history.Add(new ChatMessage(ChatRole.Assistant, (string)answer!));
        }

        return history;
    }

    protected override async ValueTask StoreChatHistoryAsync(InvokedContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.InvokeException is not null) return;
        var questions = Texts(context.RequestMessages, ChatRole.User);
        var answers = Texts(context.ResponseMessages ?? [], ChatRole.Assistant);
        if (questions.Length == 0 || answers.Length == 0) return;

        using var session = _database.OpenSession();
        await session.RunAsync("""
            OPTIONAL MATCH (previous:RelateChatTurn {conversation: $id})
            WITH coalesce(max(previous.sequence), 0) + 1 AS seq
            CREATE (:RelateChatTurn {conversation: $id, sequence: seq, questions: $questions, answers: $answers})
            """, new Dictionary<string, object?>
            {
                ["id"] = _conversationId, ["questions"] = questions, ["answers"] = answers,
            }, cancellationToken).ConfigureAwait(false);
    }

    private static string[] Texts(IEnumerable<ChatMessage> messages, ChatRole role) =>
        messages.Where(m => m.Role == role && !string.IsNullOrWhiteSpace(m.Text)).Select(m => m.Text).ToArray();
}
