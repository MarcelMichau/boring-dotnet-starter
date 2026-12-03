namespace Starter.ModuleName.Domain;

/// <summary>Strongly typed item ID. Time-ordered (Guid version 7).</summary>
internal readonly record struct ModuleNameItemId(Guid Value)
{
    public static ModuleNameItemId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}
