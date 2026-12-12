using System.Text.Json;
using System.Text.Json.Serialization;
using Instagram.Application.Follows;

namespace Instagram.Infrastructure.Messaging;

/// <summary>Source-generated JSON for the FollowChanged contract, shared by publisher and consumers.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(FollowChanged))]
public sealed partial class FollowChangedJsonContext : JsonSerializerContext;
