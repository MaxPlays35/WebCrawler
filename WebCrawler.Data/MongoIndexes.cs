using MongoDB.Bson;
using MongoDB.Driver;

namespace WebCrawler.Data;

public static class MongoIndexes
{
    public static async Task EnsureAsync(IMongoDatabase database, CancellationToken token = default)
    {
        var pages = database.GetCollection<BsonDocument>("ParsedPages");
        var index = new CreateIndexModel<BsonDocument>(
            Builders<BsonDocument>.IndexKeys.Ascending("Url"),
            new CreateIndexOptions { Unique = true });

        try
        {
            await pages.Indexes.CreateOneAsync(index, cancellationToken: token);
        }
        catch (MongoCommandException ex) when (ex.Code == 11000)
        {
            await ArchiveDuplicatesAsync(database, pages, token);
            await pages.Indexes.CreateOneAsync(index, cancellationToken: token);
        }
    }

    private static async Task ArchiveDuplicatesAsync(
        IMongoDatabase database, IMongoCollection<BsonDocument> pages, CancellationToken token)
    {
        // Sort IDs and timestamps only, never the article bodies. Keep the latest version.
        BsonDocument[] pipeline =
        [
            new("$project", new BsonDocument { { "Url", 1 }, { "CrawledAt", 1 } }),
            new("$sort", new BsonDocument { { "CrawledAt", -1 }, { "_id", 1 } }),
            new("$group", new BsonDocument { { "_id", "$Url" }, { "ids", new BsonDocument("$push", "$_id") } }),
            new("$match", new BsonDocument("ids.1", new BsonDocument("$exists", true)))
        ];
        using var duplicates = await pages.AggregateAsync<BsonDocument>(
            pipeline, new AggregateOptions { AllowDiskUse = true }, token);
        var archive = database.GetCollection<BsonDocument>("ParsedPageDuplicates");
        using var session = await database.Client.StartSessionAsync(cancellationToken: token);
        while (await duplicates.MoveNextAsync(token))
        {
            foreach (var group in duplicates.Current)
            foreach (var id in group["ids"].AsBsonArray.Skip(1))
            {
                await session.WithTransactionAsync(async (transaction, ct) =>
                {
                    var document = await pages.FindOneAndDeleteAsync(
                        transaction, new BsonDocument("_id", id), cancellationToken: ct);
                    if (document != null)
                        await archive.InsertOneAsync(transaction, document, cancellationToken: ct);
                    return true;
                }, cancellationToken: token);
            }
        }
    }
}
