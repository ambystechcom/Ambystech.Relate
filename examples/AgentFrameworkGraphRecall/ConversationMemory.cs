using Ambystech.Relate;

internal sealed class ConversationMemory(RelateDatabase database, string conversationId)
{
    public string Save(string topic, string fact)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);
        ArgumentException.ThrowIfNullOrWhiteSpace(fact);
        return database.Run("""
            MERGE (m:SavedMemory {conversation: $conversationId, topic: $topic})
            SET m.fact = $fact
            RETURN m.fact
            """, new { conversationId, topic = topic.Trim().ToLowerInvariant(), fact = fact.Trim() })
            .Scalar<string>()!;
    }

    public string[] Search(string keyword)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyword);
        var matches = database.Run("""
            MATCH (m:SavedMemory {conversation: $conversationId})
            WHERE m.topic CONTAINS $term OR toLower(m.fact) CONTAINS $term
            RETURN m.topic + ': ' + m.fact AS memory ORDER BY m.topic LIMIT 12
            """, new { conversationId, term = keyword.Trim().ToLowerInvariant() });
        return matches.Select(row => row.Get<string>("memory")!).ToArray();
    }
}
