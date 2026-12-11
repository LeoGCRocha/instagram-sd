using System.Text.Json;
using System.Text.Json.Serialization;
using Instagram.Application.Feeds;

namespace Instagram.Infrastructure.Caching;

/// <summary>Source-generated JSON for the cached photo body (<c>photo:{id}</c>).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(FeedItem))]
public sealed partial class FeedItemJsonContext : JsonSerializerContext;
