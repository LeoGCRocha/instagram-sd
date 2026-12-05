using System.Text.Json;
using System.Text.Json.Serialization;

namespace Instagram.Infrastructure.Messaging;

// Message received from /FLOCI Payload/
// {
// "Records": [{
//     "eventName": "ObjectCreated:Put",
//     "eventTime": "2026-12-05T01:18:24.234Z",
//     "s3": {
//         "bucket": { "name": "instagram-photos" },
//         "object": {
//             "key": "photos/owner-1/photo-1",
//             "size": 6,
//             "eTag": "b1946ac92492d2347c6235b4d2611184"
//         }
//     }
// }]
// }
public sealed record S3EventNotification(IReadOnlyCollection<S3EventRecord>? Records);
public sealed record S3EventRecord(string EventName, DateTimeOffset EventTime, S3Entity S3);

public sealed record S3Entity(
    S3Bucket Bucket,
    [property: JsonPropertyName("object")] S3ObjectInfo Item);

public sealed record S3Bucket(string Name);

public sealed record S3ObjectInfo(string Key, long Size, string ETag);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(S3EventNotification))]
public sealed partial class S3EventJsonContext : JsonSerializerContext;
