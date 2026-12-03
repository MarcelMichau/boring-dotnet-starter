using Microsoft.Extensions.Options;

namespace Starter.ModuleName;

/// <summary>
/// Static ModuleName settings, bound to <c>ModuleName</c> and validated on start (design-configuration.md). Add
/// properties with data annotations (<c>[Range]</c>, <c>[Required]</c>).
/// </summary>
internal sealed class ModuleNameOptions
{
    public const string SectionName = "ModuleName";
}

/// <summary>
/// Validates <see cref="ModuleNameOptions"/> on start. With no properties there's nothing to check yet. Once the class has
/// one, replace this with the generated validator, which checks the data annotations (it refuses a class without
/// properties, SYSLIB1203):
/// <c>[OptionsValidator] internal sealed partial class ModuleNameOptionsValidator : IValidateOptions&lt;ModuleNameOptions&gt;;</c>
/// </summary>
internal sealed class ModuleNameOptionsValidator : IValidateOptions<ModuleNameOptions>
{
    public ValidateOptionsResult Validate(string? name, ModuleNameOptions options) => ValidateOptionsResult.Success;
}
