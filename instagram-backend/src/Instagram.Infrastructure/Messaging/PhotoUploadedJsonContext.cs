using System.Text.Json;
using System.Text.Json.Serialization;
using Instagram.Application.Photos;

namespace Instagram.Infrastructure.Messaging;

/// <summary>Source-generated JSON for the PhotoUploaded contract, shared by publisher and consumers.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PhotoUploaded))]
public sealed partial class PhotoUploadedJsonContext : JsonSerializerContext;
