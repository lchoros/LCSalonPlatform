using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Salon.Core.Catalog;
using Salon.Data;
using Salon.Services.Localization;

namespace Salon.Web.Features.Catalog.ManageCategories;

/// <summary>
/// Rules for <see cref="AddCategoryCommand"/>: a name, at most <see cref="ServiceRules.CategoryNameMaxLength"/> characters
/// after trimming, not already used by a sibling (case-insensitively; the unique index is the backstop). Siblings are
/// the top-level categories for a top-level one and the other subcategories of the same parent for a subcategory
/// (ADR 0101), so "Colour" may sit under two parents. A parent must be a top-level category of this salon: read
/// through the tenant filter, another salon's category is unknown, and a subcategory cannot hold one (two levels only).
/// Messages come from resource keys in the request culture.
/// </summary>
public sealed class AddCategoryValidator : AbstractValidator<AddCategoryCommand>
{
    public AddCategoryValidator(SalonDbContext db, ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.ParentId)
            .MustAsync(async (parentId, cancellationToken) =>
                parentId is null || CategoryTree.CanHoldSubcategories(await db.ServiceCategories.AsNoTracking().SingleOrDefaultAsync(c => c.Id == parentId, cancellationToken)))
            .WithMessage(_ => localizer["Catalog.Categories.Validation.ParentUnknown"]);

        RuleFor(c => c.Name)
            .Cascade(CascadeMode.Stop)
            .Must(ServiceRules.HasName)
            .WithMessage(_ => localizer["Catalog.Categories.Validation.NameRequired"])
            .Must(ServiceRules.CategoryNameFits)
            .WithMessage(_ => localizer.Format("Catalog.Categories.Validation.NameTooLong", ServiceRules.CategoryNameMaxLength))
            .MustAsync(async (command, name, cancellationToken) =>
                !await db.ServiceCategories.AnyAsync(
                    c => c.ParentId == command.ParentId && EF.Functions.ILike(c.Name, ServiceRules.LikeLiteral(ServiceRules.NormalizeName(name))),
                    cancellationToken))
            .WithMessage(command => localizer[command.ParentId is null ? "Catalog.Categories.Validation.NameTaken" : "Catalog.Categories.Validation.SubcategoryNameTaken"]);
    }
}