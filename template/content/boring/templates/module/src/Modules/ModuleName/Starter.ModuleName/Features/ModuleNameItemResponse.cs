using System.Text.Json;
using System.Text.Json.Serialization;
using Starter.Modularity;
using Starter.ModuleName.Domain;
using Starter.ModuleName.Features.CreateModuleNameItem;

namespace Starter.ModuleName.Features;

/// <summary>The item as the API returns it. Domain types are never serialised (design-api-pipeline.md).</summary>
internal sealed record ModuleNameItemResponse(Guid Id, string Name, DateTimeOffset CreatedAt)
{
    public static ModuleNameItemResponse From(ModuleNameItem item) => new(item.Id.Value, item.Name, item.CreatedAt);
}

/// <summary>An item and the ETag of the version it was read or written at.</summary>
internal sealed record VersionedModuleNameItem(ModuleNameItemResponse Item, string ETag)
{
    public static VersionedModuleNameItem From(ModuleNameItem item) => new(ModuleNameItemResponse.From(item), item.ETag());
}

/// <summary>Source-generated JSON for the module's request and response types, chained into the API's options.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(ModuleNameItemResponse))]
[JsonSerializable(typeof(CreateModuleNameItemRequest))]
internal sealed partial class ModuleNameJsonContext : JsonSerializerContext;
