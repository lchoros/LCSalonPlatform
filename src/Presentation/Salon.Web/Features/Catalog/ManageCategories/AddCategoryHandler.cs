using Microsoft.EntityFrameworkCore;
using Salon.Core.Catalog;
using Salon.Core.Cqrs;
using Salon.Data;

namespace Salon.Web.Features.Catalog.ManageCategories;

/// <summary>
/// Runs inside the pipeline's transaction (ADR 0003). The new category goes last among its siblings: the top-level
/// categories, or the subcategories of its parent (ADR 0101); reordering is a later slice.
/// </summary>
public sealed class AddCategoryHandler(SalonDbContext db) : IRequestHandler<AddCategoryCommand, Guid>
{
    public async Task<Guid> HandleAsync(AddCategoryCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var lastSortOrder = await db.ServiceCategories.Where(c => c.ParentId == request.ParentId).MaxAsync(c => (int?)c.SortOrder, cancellationToken) ?? 0;
        var category = new ServiceCategory { Name = ServiceRules.NormalizeName(request.Name), SortOrder = lastSortOrder + 1, ParentId = request.ParentId };

        db.ServiceCategories.Add(category);
        await db.SaveChangesAsync(cancellationToken);
        return category.Id;
    }
}