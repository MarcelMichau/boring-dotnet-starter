using System.ComponentModel.DataAnnotations;

namespace Starter.ModuleName.Features.CreateModuleNameItem;

/// <summary>Shape rules (400) live here as validation attributes; business rules (409/422) in the handler and domain.</summary>
internal sealed record CreateModuleNameItemRequest([property: Required, StringLength(100, MinimumLength = 1)] string Name);
