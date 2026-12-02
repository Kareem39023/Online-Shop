using System.Globalization;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace MyForm.Helpers;

public static class Localization
{
    private sealed class TextIdentity(string text)
    {
        public string Original { get; set; } = text;
        public string LastApplied { get; set; } = text;
    }

    private static readonly ResourceManager Resources = new("MyForm.Resources.Strings", typeof(Localization).Assembly);
    private static readonly ConditionalWeakTable<Control, TextIdentity> Texts = new();
    private static readonly ConditionalWeakTable<Control, TextIdentity> AccessibleNames = new();
    private static readonly ConditionalWeakTable<TextBox, TextIdentity> Placeholders = new();
    private static readonly ConditionalWeakTable<ComboBox, HashSet<string>> LocalizedItems = new();
    private static readonly ConditionalWeakTable<Control, FormattedIdentity> FormattedTexts = new();
    private sealed record FormattedIdentity(string Template, object?[] Arguments);
    private sealed record LocalizedValue(string Key);

    public static string Language { get; private set; } = "en";
    public static bool IsRightToLeft => Language == "ar";

    private static CultureInfo FormattingCulture => CultureInfo.GetCultureInfo(Language == "ar" ? "ar-EG" : "en-US");

    public static void SetLanguage(string language)
    {
        Language = language == "ar" ? "ar" : "en";
        CultureInfo culture = FormattingCulture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    public static string Translate(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        try
        {
            return Resources.GetString(value, FormattingCulture) ?? value;
        }
        catch (MissingManifestResourceException)
        {
            return value;
        }
    }

    public static string Format(string template, params object?[] arguments) =>
        string.Format(FormattingCulture, Translate(template), arguments.Select(FormatArgument).ToArray());

    public static object Localized(string key) => new LocalizedValue(key);

    private static object? FormatArgument(object? argument) => argument is LocalizedValue localized ? Translate(localized.Key) : argument;

    public static bool HasTranslation(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        try { return Resources.GetString(value, FormattingCulture) is not null; }
        catch (MissingManifestResourceException) { return false; }
    }

    public static string TranslateMessage(string value)
    {
        if (HasTranslation(value)) return Translate(value);
        Match unavailable = Regex.Match(value, @"^(?<name>.+) is unavailable\.$", RegexOptions.CultureInvariant);
        if (unavailable.Success) return Format("{0} is unavailable.", unavailable.Groups["name"].Value);
        Match stock = Regex.Match(value, @"^Not enough stock for (?<name>.+)\.$", RegexOptions.CultureInvariant);
        if (stock.Success) return Format("Not enough stock for {0}.", stock.Groups["name"].Value);
        return value;
    }

    public static string TranslateNavigationLabel(string value)
    {
        Match messages = Regex.Match(value, @"^Messages inbox · (?<count>\d+)$", RegexOptions.CultureInvariant);
        return messages.Success ? Format("Messages inbox · {0}", messages.Groups["count"].Value) : Translate(value);
    }

    public static string OriginalText(Control control) => Texts.GetValue(control, c => new TextIdentity(c.Text)).Original;

    public static void RememberText(Control control, string text)
    {
        Texts.Remove(control);
        Texts.Add(control, new TextIdentity(text) { LastApplied = control.Text });
    }

    public static void RememberAccessibleName(Control control, string value)
    {
        AccessibleNames.Remove(control);
        AccessibleNames.Add(control, new TextIdentity(value) { LastApplied = control.AccessibleName ?? string.Empty });
    }

    public static void ApplyAccessibleName(Control control)
    {
        if (string.IsNullOrWhiteSpace(control.AccessibleName)) return;
        var identity = AccessibleNames.GetValue(control, c => new TextIdentity(c.AccessibleName ?? string.Empty));
        if (!string.Equals(control.AccessibleName, identity.LastApplied, StringComparison.Ordinal))
            identity.Original = control.AccessibleName ?? string.Empty;
        string translated = TranslateNavigationLabel(identity.Original);
        control.AccessibleName = translated;
        identity.LastApplied = translated;
    }

    public static string OriginalPlaceholder(TextBox control) =>
        Placeholders.GetValue(control, c => new TextIdentity(c.PlaceholderText)).Original;

    public static void RememberPlaceholder(TextBox control, string value)
    {
        Placeholders.Remove(control);
        Placeholders.Add(control, new TextIdentity(value) { LastApplied = control.PlaceholderText });
    }

    public static void ApplyText(Control control)
    {
        var identity = Texts.GetValue(control, c => new TextIdentity(c.Text));
        if (!string.Equals(control.Text, identity.LastApplied, StringComparison.Ordinal))
            identity.Original = control.Text;

        string translated = TranslateNavigationLabel(identity.Original);
        if (!string.Equals(control.Text, translated, StringComparison.Ordinal))
            control.Text = translated;
        identity.LastApplied = translated;
    }

    public static void SetFormattedText(Control control, string template, params object?[] arguments)
    {
        FormattedTexts.Remove(control);
        FormattedTexts.Add(control, new FormattedIdentity(template, arguments));
        ApplyFormattedText(control);
    }

    public static bool ApplyFormattedText(Control control)
    {
        if (!FormattedTexts.TryGetValue(control, out var formatted)) return false;
        control.Text = Format(formatted.Template, formatted.Arguments);
        return true;
    }

    public static void ApplyPlaceholder(TextBox control)
    {
        var identity = Placeholders.GetValue(control, c => new TextIdentity(c.PlaceholderText));
        if (!string.Equals(control.PlaceholderText, identity.LastApplied, StringComparison.Ordinal))
            identity.Original = control.PlaceholderText;

        string translated = Translate(identity.Original);
        if (!string.Equals(control.PlaceholderText, translated, StringComparison.Ordinal))
            control.PlaceholderText = translated;
        identity.LastApplied = translated;
    }

    public static void RegisterLocalizedItems(ComboBox combo, params string[] values)
    {
        var valuesToTranslate = LocalizedItems.GetValue(combo, _ => new HashSet<string>(StringComparer.Ordinal));
        foreach (string value in values) valuesToTranslate.Add(value);
    }

    public static bool IsLocalizedItem(ComboBox combo, string value) =>
        LocalizedItems.TryGetValue(combo, out var values) && values.Contains(value);
}
