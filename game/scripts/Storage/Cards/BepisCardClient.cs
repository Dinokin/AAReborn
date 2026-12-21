using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AAReborn.Storage.Cards;

internal enum BepisGender
{
    Any,
    Male,
    Female
}

internal enum BepisOrder
{
    MostRecent,
    LeastRecent,
    MostPopular,
    MostPopularMonth,
    MostPopularWeek,
    HighestVoted,
    LowestVoted,
    Random
}

internal sealed record BepisSearch(string Name, string[] Tags, BepisGender Gender, int Personality, bool Unmodded, bool Featured, bool IncludeHidden, BepisOrder Order, int Seed);
internal readonly record struct BepisTag(string Name, int Count);

internal sealed record BepisCard(int Id, string Name, BepisGender Gender, int Personality, long FileSize, string Hash, BepisTag[] Tags)
{
    internal string Filename => $"AA2_{Id:D6}.png";
}

internal sealed record BepisPage(BepisCard[] Cards, int HitCount);

internal static class BepisCardClient
{
    internal const int PageSize = 24;
    private const int MaxResponseBytes = 2 * 1024 * 1024;
    private const int MaxThumbnailBytes = 32 * 1024 * 1024;
    private const int MaxCardBytes = 256 * 1024 * 1024;

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false
    })
    {
        BaseAddress = new Uri("https://db.bepis.moe/"),
        DefaultRequestHeaders =
        {
            {
                "User-Agent", "AAReborn/1.0"
            }
        }
    };

    internal static async Task<BepisPage> SearchAsync(BepisSearch filters, int page, CancellationToken cancellation)
    {
        var query = new StringBuilder("api/frontend/search?cardType=AA2");

        if (filters.Name.Length > 0)
            query.Append("&name=").Append(Uri.EscapeDataString(filters.Name));

        if (filters.Tags.Length > 0)
            query.Append("&tags=").Append(Uri.EscapeDataString(string.Join(',', filters.Tags)));

        if (filters.Gender != BepisGender.Any)
            query.Append("&gender=").Append(filters.Gender.ToString());

        if (filters.Personality >= 0)
            query.Append("&personality=").Append(filters.Personality);

        if (filters.Unmodded)
            query.Append("&isModded=false");

        if (filters.Featured)
            query.Append("&isFeatured=true");

        if (filters.IncludeHidden)
            query.Append("&includeHidden=true");

        query.Append("&orderType=").Append(JsonNamingPolicy.CamelCase.ConvertName(filters.Order.ToString()));

        if (filters.Order == BepisOrder.Random)
            query.Append("&seed=").Append(filters.Seed);

        if (page > 1)
            query.Append("&page=").Append(page);

        using JsonDocument response = await RequestAsync(query.ToString(), cancellation).ConfigureAwait(false);
        JsonElement results = response.RootElement.GetProperty("data");
        JsonElement rows = results.GetProperty("cards");

        if (rows.GetArrayLength() > PageSize)
            throw new InvalidDataException("Unexpected BepisDB page size.");

        var cards = new BepisCard[rows.GetArrayLength()];
        var index = 0;

        foreach (JsonElement row in rows.EnumerateArray())
        {
            int id = row.GetProperty("id").GetInt32();

            if (id <= 0 || !row.GetProperty("cardType").ValueEquals("AA2"))
                throw new InvalidDataException("Unexpected card type or ID.");

            JsonElement character = row.GetProperty("cardData");
            string? family = character.TryGetProperty("lastName", out JsonElement last) ? last.GetString() : null;
            string? given = character.TryGetProperty("firstName", out JsonElement first) ? first.GetString() : null;
            string name = $"{family} {given}".Trim();

            BepisGender gender = character.TryGetProperty("gender", out JsonElement field)
                ? field.GetString() switch
                {
                    "Male" => BepisGender.Male,
                    "Female" => BepisGender.Female,
                    _ => BepisGender.Any
                }
                : BepisGender.Any;

            cards[index++] = new BepisCard(id, name.Length == 0 ? $"AA2 #{id}" : name, gender, character.GetProperty("personality").GetInt32(), row.GetProperty("fileSize").GetInt64(), row.GetProperty("sha256CardHash").GetString() ?? "", ReadTags(row.GetProperty("tags")));
        }

        return new BepisPage(cards, results.GetProperty("searchHitCount").GetInt32());
    }

    internal static async Task<BepisTag[]> SuggestTagsAsync(string query, CancellationToken cancellation)
    {
        using JsonDocument response = await RequestAsync("api/frontend/tag?query=" + Uri.EscapeDataString(query), cancellation).ConfigureAwait(false);

        return ReadTags(response.RootElement.GetProperty("data"));
    }

    private static BepisTag[] ReadTags(JsonElement tags)
    {
        var result = new BepisTag[tags.GetArrayLength()];
        var index = 0;

        foreach (JsonElement tag in tags.EnumerateArray())
            result[index++] = new BepisTag(tag.GetProperty("name").GetString() ?? throw new InvalidDataException("Missing tag name."), tag.GetProperty("count").GetInt32());

        return result;
    }

    private static async Task<JsonDocument> RequestAsync(string path, CancellationToken cancellation)
    {
        using HttpResponseMessage response = await Client.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxResponseBytes, cancellation).ConfigureAwait(false);
        using Stream stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        var document = JsonDocument.Parse(stream);

        if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("type", out JsonElement type) && type.ValueKind == JsonValueKind.String && type.ValueEquals("success"))
            return document;

        document.Dispose();

        throw new InvalidDataException("BepisDB rejected this search.");
    }

    internal static async Task<byte[]> ThumbnailAsync(int id, CancellationToken cancellation)
    {
        using HttpResponseMessage response = await Client.GetAsync($"card/thumb/AA2_{id:D6}_thumb.webp", HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxThumbnailBytes, cancellation).ConfigureAwait(false);

        return await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
    }

    internal static async Task<byte[]> DownloadAsync(BepisCard card, IProgress<int> progress, CancellationToken cancellation)
    {
        if (card.FileSize is <= 0 or > MaxCardBytes)
            throw new InvalidDataException("Invalid card size or larger than 256 MiB.");

        using HttpResponseMessage response = await Client.GetAsync($"card/full/{card.Filename}", HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is long length && length != card.FileSize)
            throw new InvalidDataException("Card size changed. Refresh the search.");

        using Stream stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        byte[] bytes = GC.AllocateUninitializedArray<byte>((int)card.FileSize);
        var received = 0;
        var percent = 0;

        while (received < bytes.Length)
        {
            int count = await stream.ReadAsync(bytes.AsMemory(received), cancellation).ConfigureAwait(false);

            if (count == 0)
                throw new EndOfStreamException();

            received += count;
            int next = Math.Min(99, (int)(100L * received / bytes.Length));

            if (next > percent)
            {
                percent = next;
                progress.Report(percent);
            }
        }

        if (await stream.ReadAsync(new byte[1], cancellation).ConfigureAwait(false) != 0 || Convert.ToBase64String(SHA256.HashData(bytes)) != card.Hash)
            throw new InvalidDataException("Card verification failed. Refresh the search.");

        return bytes;
    }
}