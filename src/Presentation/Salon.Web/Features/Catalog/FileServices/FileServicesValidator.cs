using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Salon.Core.Catalog;
using Salon.Data;
using Salon.Services.Localization;

namespace Salon.Web.Features.Catalog.FileServices;

/// <summary>
/// Rules for <see cref="FileServicesCommand"/> (ADR 0110), all read through the tenant filter so another salon's rows
/// are simply unknown. The category must be a top-level category of this salon with at least one subcategory (the
/// controller answers 404 otherwise). Every answer must name a place inside the family (the category or one of its
/// subcategories) and a service of the family, each service once. One bad answer refuses the whole save, so the page
/// never half-applies what the owner saw. Messages come from resource keys in the request culture.
/// </summary>
public sealed class FileServicesValidator : AbstractValidator<FileServicesCommand>
{
    public FileServicesValidator(SalonDbContext db, ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.CategoryId)
            .MustAsync(async (categoryId, cancellationToken) =>
                CategoryTree.CanHoldSubcategories(await db.ServiceCategories.AsNoTracking().SingleOrDefaultAsync(c => c.Id == categoryId, cancellationToken))
                && await db.ServiceCategories.AnyAsync(c => c.ParentId == categoryId, cancellationToken))
            .WithMessage(_ => localizer["Catalog.FileServices.Validation.UnknownPlace"]);

        RuleFor(c => c.Answers)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .MustAsync(async (command, answers, cancellationToken) =>
            {
                var family = await FamilyAsync(db, command.CategoryId, cancellationToken);
                return answers.All(a => family.Contains(a.CategoryId));
            })
            .WithMessage(_ => localizer["Catalog.FileServices.Validation.UnknownPlace"]);

        RuleFor(c => c.Answers)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .MustAsync(async (command, answers, cancellationToken) =>
            {
                var family = await FamilyAsync(db, command.CategoryId, cancellationToken);
                var ids = answers.Select(a => a.ServiceId).ToList();
                var known = await db.Services.CountAsync(s => ids.Contains(s.Id) && s.CategoryId != null && family.Contains(s.CategoryId.Value), cancellationToken);
                return ids.Distinct().Count() == ids.Count && known == ids.Count;
            })
            .WithMessage(_ => localizer["Catalog.FileServices.Validation.UnknownService"]);
    }

    /// <summary>The category and its subcategories, as far as this salon has them.</summary>
    private static Task<List<Guid>> FamilyAsync(SalonDbContext db, Guid categoryId, CancellationToken cancellationToken)
        => db.ServiceCategories.Where(c => c.Id == categoryId || c.ParentId == categoryId).Select(c => c.Id).ToListAsync(cancellationToken);
}