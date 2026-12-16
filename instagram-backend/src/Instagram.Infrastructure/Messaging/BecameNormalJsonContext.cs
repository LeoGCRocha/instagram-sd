using System.Text.Json;
using System.Text.Json.Serialization;
using Instagram.Application.Follows;

namespace Instagram.Infrastructure.Messaging;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(BecameNormal))]
public sealed partial class BecameNormalJsonContext : JsonSerializerContext;
