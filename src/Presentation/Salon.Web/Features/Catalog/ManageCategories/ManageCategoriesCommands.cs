using Salon.Core.Cqrs;

namespace Salon.Web.Features.Catalog.ManageCategories;

/// <summary>
/// Adds a category at the end of its siblings and returns its id: a top-level category, or with
/// <paramref name="ParentId"/> a subcategory under that top-level one (ADR 0101). <see cref="AddCategoryValidator"/>
/// holds the rules; the handler trims the name.
/// </summary>
public sealed record AddCategoryCommand(string Name, Guid? ParentId = null) : ICommand<Guid>;

/// <summary>Renames one category; false when the salon has no such category. <see cref="RenameCategoryValidator"/> holds the rules.</summary>
public sealed record RenameCategoryCommand(Guid CategoryId, string Name) : ICommand<bool>;

/// <summary>
/// Deactivates or restores one category; false when the salon has no such category. An inactive category leaves the
/// pickers but keeps grouping the services that still point at it (ADR 0013), so nothing on the price list moves.
/// Switching a top-level category off hides its subcategories from the pickers and the booking page too (ADR 0101);
/// their own flags stay as they were, so restoring the parent brings them back as they were.
/// </summary>
public sealed record SetCategoryActiveCommand(Guid CategoryId, bool IsActive) : ICommand<bool>;