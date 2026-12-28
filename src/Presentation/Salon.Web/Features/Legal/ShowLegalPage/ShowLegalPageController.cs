using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Salon.Services.Localization;
using Salon.Services.Notifications;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Legal;

namespace Salon.Web.Features.Legal.ShowLegalPage;

/// <summary>
/// The platform's privacy notice, terms and data processing terms on its own address (ADR 0174), for anybody to read
/// without signing in, search engines and Google's check of the app included.
/// </summary>
[PlatformLegalPage]
public sealed class ShowLegalPageController(IOptionsMonitor<OperatorOptions> platform, IPublicUrlBuilder urls, ILocalizationService localizer) : SalonControllerBase
{
    [HttpGet(LegalPageDefaults.PrivacyPath)]
    public IActionResult Privacy() => Show(LegalDocument.Privacy);

    [HttpGet(LegalPageDefaults.TermsPath)]
    public IActionResult Terms() => Show(LegalDocument.Terms);

    [HttpGet(LegalPageDefaults.DataProcessingPath)]
    public IActionResult DataProcessing() => Show(LegalDocument.DataProcessing);

    private ViewResult Show(LegalDocument document)
        => View("Index", LegalPageViewModel.For(document, platform.CurrentValue, urls.PlatformUrl(document.Path), localizer));
}