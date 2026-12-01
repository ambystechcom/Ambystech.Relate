using Ambystech.Relate;

internal static class ServiceCatalog
{
    internal const int MaxFacts = 8;

    // Follow the named service to its owner and, when present, its downstream owners.
    internal const string RecallQuery = """
        MATCH (s:Service)-[:OWNED_BY]->(team:Team)
        WHERE toLower($input) CONTAINS s.name
        OPTIONAL MATCH (s)-[:DEPENDS_ON]->(dep:Service)-[:OWNED_BY]->(owner:Team)
        RETURN team.name + ' owns ' + s.name +
            CASE WHEN dep IS NULL THEN ''
                 ELSE '. ' + s.name + ' depends on ' + dep.name + ', owned by ' + owner.name
            END AS text, s.catalogId AS source
        ORDER BY text LIMIT $limit
        """;

    internal static void SeedIfEmpty(RelateDatabase database)
    {
        if (database.Run("MATCH (n) RETURN count(n)").Scalar<long>() != 0)
        {
            return;
        }

        database.Run("""
            CREATE (checkout:Service {name:'checkout', catalogId:'catalog/checkout'}),
                   (billing:Service {name:'billing', catalogId:'catalog/billing'}),
                   (inventory:Service {name:'inventory', catalogId:'catalog/inventory'}),
                   (checkout)-[:OWNED_BY]->(:Team {name:'Commerce'}),
                   (billing)-[:OWNED_BY]->(:Team {name:'Payments'}),
                   (inventory)-[:OWNED_BY]->(:Team {name:'Fulfillment'}),
                   (checkout)-[:DEPENDS_ON]->(billing),
                   (checkout)-[:DEPENDS_ON]->(inventory)
            """);
    }

    internal static string SetOwner(RelateDatabase database, string serviceName, string teamName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(teamName);
        var service = serviceName.Trim().ToLowerInvariant();
        var team = teamName.Trim();
        var parameters = new { service, team, catalogId = $"catalog/{service}" };
        using var session = database.OpenSession();
        return session.ExecuteWrite(tx =>
        {
            tx.Run("""
                MERGE (s:Service {name: $service})
                ON CREATE SET s.catalogId = $catalogId
                """, parameters);
            tx.Run("MATCH (:Service {name: $service})-[r:OWNED_BY]->() DELETE r", parameters);
            return tx.Run("""
                MATCH (s:Service {name: $service})
                MERGE (t:Team {name: $team})
                MERGE (s)-[:OWNED_BY]->(t)
                RETURN t.name + ' owns ' + s.name + ' [' + s.catalogId + ']' AS confirmation
                """, parameters).Scalar<string>()!;
        });
    }
}
