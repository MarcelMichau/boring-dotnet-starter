using Microsoft.EntityFrameworkCore;
using Starter.ModuleName.Domain;
using Starter.ModuleName.Persistence;
using Starter.SharedKernel;

namespace Starter.ModuleName.Features.CreateModuleNameItem;

internal union CreateModuleNameItemResult(VersionedModuleNameItem, ConflictError);

internal sealed class CreateModuleNameItemHandler(ModuleNameDbContext db, TimeProvider clock)
{
    public async Task<CreateModuleNameItemResult> HandleAsync(CreateModuleNameItemRequest request, CancellationToken cancellationToken)
    {
        var name = request.Name.Trim();
        if (await db.Items.AnyAsync(item => item.Name == name, cancellationToken))
        {
            return new ConflictError("modulename.item.name-taken", $"An item named '{name}' already exists.");
        }

        var created = ModuleNameItem.Create(name, clock.GetUtcNow());
        db.Items.Add(created);
        await db.SaveChangesAsync(cancellationToken);   // the item + its audit entry, one transaction
        return VersionedModuleNameItem.From(created);
    }
}
