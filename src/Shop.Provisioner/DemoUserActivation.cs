using Npgsql;

namespace Shop.Provisioner;

/// <summary>
/// LOCAL SAMPLE ONLY. OpenIdentityStack keeps a user made through its Admin API pending until they follow an emailed
/// link, which needs a mail relay and an HTTPS issuer; this sample has neither. So this does in the database what
/// OpenIdentityStack's own bootstrap does for its first administrator: activate the account, leave the email unverified
/// and audit it. Never do this to real accounts.
/// </summary>
public sealed class DemoUserActivation(string connectionString)
{
    private const string Sql = """
        WITH activated AS (
            UPDATE "Users" SET "Status" = 1, "ModifiedAt" = now()
            WHERE "Id" = $1 AND "Status" = 0 AND "NormalizedEmail" LIKE '%@SHOP.EXAMPLE'
            RETURNING "Id")
        INSERT INTO "AuditLogEntries" ("Id", "UserId", "Action", "EntityType", "EntityId", "Details", "Timestamp")
        SELECT gen_random_uuid(), 'shop-provisioner', 'User.DemoActivated', 'User', "Id"::text,
            'Activated sample account; email remains unverified.', now()
        FROM activated
        """;

    public async Task ActivateAsync(Guid userId)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(Sql, connection) { Parameters = { new() { Value = userId } } };
        if (await command.ExecuteNonQueryAsync() != 1)
        {
            throw new ProvisioningException($"User {userId} is not a pending demo user.");
        }
    }
}
