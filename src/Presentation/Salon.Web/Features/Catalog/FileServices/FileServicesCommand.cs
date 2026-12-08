using Salon.Core.Cqrs;

namespace Salon.Web.Features.Catalog.FileServices;

/// <summary>
/// Files the services of one top-level category under it or its subcategories in one go (ADR 0110) and returns how
/// many moved. <see cref="FileServicesValidator"/> holds the rules: the category must be a top-level one of this salon
/// with subcategories, every answer must name a service of that family once and a place inside it, or nothing moves.
/// The handler changes only the services whose answer differs from where they sit.
/// </summary>
/// <param name="Answers">One per row of the page as the form posted them; a service left out stays where it is.</param>
public sealed record FileServicesCommand(Guid CategoryId, IReadOnlyList<FilingAnswer> Answers) : ICommand<int>;

/// <summary>One row of the filing page: this service goes under this category.</summary>
public sealed record FilingAnswer(Guid ServiceId, Guid CategoryId);