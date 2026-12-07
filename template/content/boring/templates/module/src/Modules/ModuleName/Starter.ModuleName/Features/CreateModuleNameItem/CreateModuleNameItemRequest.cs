using System.ComponentModel.DataAnnotations;

namespace Starter.ModuleName.Features.CreateModuleNameItem;

internal sealed record CreateModuleNameItemRequest([property: Required, StringLength(100, MinimumLength = 1)] string Name);
