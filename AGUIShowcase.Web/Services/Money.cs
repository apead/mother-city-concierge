using System.Globalization;

namespace AGUIShowcase.Web.Services;

/// <summary>The app's single currency: South African rand.</summary>
public static class Money
{
    private static readonly CultureInfo s_culture = CultureInfo.GetCultureInfo("en-ZA");

    /// <summary>Formats an amount as rand with no cents, e.g. "R12 500".</summary>
    public static string Format(decimal amount) => amount.ToString("C0", s_culture);
}
