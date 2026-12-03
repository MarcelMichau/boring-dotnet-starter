using Microsoft.EntityFrameworkCore;
using Starter.ModuleName.Domain;
using Starter.ModuleName.Persistence;
using Starter.SharedKernel;

namespace Starter.ModuleName.Features.GetModuleNameItem;

internal union GetModuleNameItemResult(VersionedModuleNameItem, NotFoundError);

internal sealed class GetModuleNameItemHandler(ModuleNameDbContext db)
{
    public async Task<GetModuleNameItemResult> HandleAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Items.AsNoTracking().SingleOrDefaultAsync(item => item.Id == new ModuleNameItemId(id), cancellationToken) is { } found
            ? VersionedModuleNameItem.From(found)
            : new NotFoundError("item", id.ToString());
}
