using System.Globalization;
using System.Resources;
using Microsoft.Extensions.DependencyInjection;
using Salon.Mobile.Core.Localization;

namespace Salon.Mobile.Localization;

/// <summary>
/// <c>{l:Word Time.Continue}</c>: the Core's words (<see cref="IAppText"/>, keys in <see cref="TextKeys"/>) on a page,
/// in the salon's language, following it when it changes. A plain <c>{Binding Text[Time.Continue]}</c> cannot be
/// written: every key has a dot in it and MAUI splits a binding path at dots, so XamlC refuses it (XC0041). This binds
/// to the one <see cref="IAppText"/> of the app instead, on <see cref="IAppText.Language"/>, which it raises when the
/// language changes. A key that is not in the dictionaries would show itself; tests/Salon.Tests.Mobile reads every
/// page and fails on one.
/// </summary>
[ContentProperty(nameof(Key))]
[AcceptEmptyServiceProvider]
public sealed class WordExtension : IMarkupExtension<BindingBase>
{
    /// <summary>A <see cref="TextKeys"/> value, e.g. <c>Time.Continue</c>.</summary>
    public string Key { get; set; } = string.Empty;

    public BindingBase ProvideValue(IServiceProvider serviceProvider)
    {
        return Words.Bind(Key, fromApp: false);
    }

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider)
    {
        return ProvideValue(serviceProvider);
    }
}

/// <summary>
/// <c>{l:AppWord ReadMore}</c>: one of the few words the Core does not have, from Resources/Strings/AppResources*.resx,
/// in the same language as the Core's words (the salon's, not the phone's), so a screen never mixes two.
/// </summary>
[ContentProperty(nameof(Key))]
[AcceptEmptyServiceProvider]
public sealed class AppWordExtension : IMarkupExtension<BindingBase>
{
    /// <summary>A name in AppResources.resx, e.g. <c>ReadMore</c>.</summary>
    public string Key { get; set; } = string.Empty;

    public BindingBase ProvideValue(IServiceProvider serviceProvider)
    {
        return Words.Bind(Key, fromApp: true);
    }

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider)
    {
        return ProvideValue(serviceProvider);
    }
}

/// <summary>The app's one <see cref="IAppText"/>, as registered in MauiProgram, and the words of both sources.</summary>
internal static class Words
{
    private static readonly ResourceManager AppResources = new("Salon.Mobile.Resources.Strings.AppResources", typeof(Words).Assembly);

    /// <summary>Null outside a running app (the designer).</summary>
    public static IAppText? Current => IPlatformApplication.Current?.Services.GetService<IAppText>();

    /// <summary>A word of AppResources.resx in the culture the Core speaks; the key itself where there is none.</summary>
    public static string App(string key, CultureInfo culture)
    {
        return AppResources.GetString(key, culture) ?? key;
    }

    public static BindingBase Bind(string key, bool fromApp)
    {
        var text = Current;
        if (text is null)
        {
            return new Binding(Binding.SelfPath, BindingMode.OneTime, source: key);
        }

        return new Binding(nameof(IAppText.Language), BindingMode.OneWay, new WordConverter(text, fromApp), key, source: text);
    }

    /// <summary>Whatever the language is, the words of the key in the converter's parameter.</summary>
    private sealed class WordConverter(IAppText text, bool fromApp) : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (parameter is not string key)
            {
                return string.Empty;
            }

            return fromApp ? App(key, text.Culture) : text[key];
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}