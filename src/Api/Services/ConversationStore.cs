using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using Azure.Identity;
using Microsoft.Azure.Cosmos;

namespace Api.Services;

/// <summary>One saved chat message. SessionId is the Cosmos partition key.</summary>
public sealed record StoredMessage(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("sessionId")] string SessionId,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt);

/// <summary>Where finished chat turns are saved. Lets Program.cs ignore which database is behind it.</summary>
public interface IConversationStore
{
    Task AppendAsync(string sessionId, string role, string text, CancellationToken ct = default);
    Task<IReadOnlyList<StoredMessage>> GetAsync(string sessionId, CancellationToken ct = default);
}

public static class StoredMessages
{
    // Sortable id: timestamp first, random suffix so two messages in the same tick never collide.
    public static StoredMessage Create(string sessionId, string role, string text)
    {
        var now = DateTimeOffset.UtcNow;
        return new($"{now.UtcTicks:D19}-{Guid.NewGuid():N}", sessionId, role, text, now);
    }
}

/// <summary>Used when COSMOS_ENDPOINT is not set. Lost on restart.</summary>
public sealed class InMemoryConversationStore : IConversationStore
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<StoredMessage>> sessions = new();

    public Task AppendAsync(string sessionId, string role, string text, CancellationToken ct = default)
    {
        sessions.GetOrAdd(sessionId, _ => new()).Enqueue(StoredMessages.Create(sessionId, role, text));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<StoredMessage>> GetAsync(string sessionId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<StoredMessage>>(
            sessions.TryGetValue(sessionId, out var queue) ? queue.ToArray() : []);
}

/// <summary>
/// Saves messages in Cosmos DB. Signs in with DefaultAzureCredential (your az login locally, the
/// managed identity in Container Apps), so there is no key or connection string anywhere.
/// </summary>
public sealed class CosmosConversationStore : IConversationStore
{
    private readonly Container container;

    public CosmosConversationStore(string endpoint, string database = "support", string containerName = "messages")
    {
        var client = new CosmosClient(endpoint, new DefaultAzureCredential(), new CosmosClientOptions
        {
            UseSystemTextJsonSerializerWithOptions = new System.Text.Json.JsonSerializerOptions(),
        });
        container = client.GetContainer(database, containerName);
    }

    public async Task AppendAsync(string sessionId, string role, string text, CancellationToken ct = default) =>
        await container.CreateItemAsync(
            StoredMessages.Create(sessionId, role, text), new PartitionKey(sessionId), cancellationToken: ct);

    public async Task<IReadOnlyList<StoredMessage>> GetAsync(string sessionId, CancellationToken ct = default)
    {
        // Parameterized, and scoped to one partition: cheap, and cannot read another session.
        var query = new QueryDefinition("SELECT * FROM c WHERE c.sessionId = @s ORDER BY c.createdAt")
            .WithParameter("@s", sessionId);
        var options = new QueryRequestOptions { PartitionKey = new PartitionKey(sessionId) };

        var messages = new List<StoredMessage>();
        using var iterator = container.GetItemQueryIterator<StoredMessage>(query, requestOptions: options);
        while (iterator.HasMoreResults)
        {
            messages.AddRange(await iterator.ReadNextAsync(ct));
        }
        return messages;
    }
}
