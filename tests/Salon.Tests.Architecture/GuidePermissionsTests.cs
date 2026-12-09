using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Salon.Web.Features.Help.Guide;
using Salon.Web.Framework.Mvc;

namespace Salon.Tests.Architecture;

/// <summary>
/// The guide offers "Open this page" only to a login that may open the page (ADR 0084, follow-up 2026-12-09). It
/// cannot ask the page's controller, because a slice never references another slice, so it keeps its own list of the
/// permissions each page requires. This test holds that list to the pages themselves: for every section, the
/// permissions named are exactly the <see cref="RequirePermissionAttribute"/>s on the controller and action that answer
/// a GET at the section's address. A page that gains or loses a permission, or moves, fails here until the guide follows.
/// </summary>
public class GuidePermissionsTests
{
    [Fact]
    public void Every_guide_section_names_exactly_the_permissions_its_page_requires()
    {
        var pages = GetEndpoints();
        var disagreements = new List<string>();

        foreach (var section in GuideController.Sections)
        {
            var matches = pages.Where(page => string.Equals(page.Path, section.Path, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
            {
                disagreements.Add($"{section.Key}: no controller answers GET {section.Path}");
                continue;
            }

            foreach (var (_, action, required) in matches)
            {
                if (!required.SetEquals(section.Requires))
                {
                    disagreements.Add($"{section.Key}: {action} requires [{string.Join(", ", required.Order(StringComparer.Ordinal))}], the guide says [{string.Join(", ", section.Requires.Order(StringComparer.Ordinal))}]");
                }
            }
        }

        disagreements.ShouldBeEmpty(string.Join("; ", disagreements));
    }

    [Fact]
    public void The_route_reading_finds_the_pages_it_should()
    {
        // A guard for the guard: if the reading of routes broke, the test above could pass on nothing.
        var pages = GetEndpoints();

        pages.ShouldContain(page => page.Path == "/admin/appointments/new" && page.Required.Count == 2);
        pages.ShouldContain(page => page.Path == "/book" && page.Required.Count == 0);
    }

    /// <summary>Every GET of the host: its address (attribute routes, controller prefix plus action template) and its permissions.</summary>
    private static List<(string Path, string Action, HashSet<string> Required)> GetEndpoints()
    {
        var endpoints = new List<(string, string, HashSet<string>)>();
        foreach (var controller in Assemblies.Web.GetTypes().Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract))
        {
            var prefixes = controller.GetCustomAttributes<RouteAttribute>(inherit: true).Select(r => r.Template).DefaultIfEmpty(string.Empty).ToList();
            var onController = controller.GetCustomAttributes<RequirePermissionAttribute>(inherit: true).Select(a => a.Permission);
            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var required = onController.Concat(method.GetCustomAttributes<RequirePermissionAttribute>(inherit: true).Select(a => a.Permission)).ToHashSet(StringComparer.Ordinal);
                foreach (var get in method.GetCustomAttributes<HttpGetAttribute>(inherit: true))
                {
                    endpoints.AddRange(prefixes.Select(prefix => (Combine(prefix, get.Template), $"{controller.Name}.{method.Name}", required)));
                }
            }
        }

        return endpoints;
    }

    private static string Combine(string prefix, string? template)
    {
        if (template is not null && (template.StartsWith('/') || template.StartsWith("~/", StringComparison.Ordinal)))
        {
            return "/" + template.TrimStart('~').Trim('/');
        }

        var parts = new[] { prefix.Trim('/'), (template ?? string.Empty).Trim('/') }.Where(part => part.Length > 0);
        return "/" + string.Join('/', parts);
    }
}