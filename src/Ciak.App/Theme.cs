using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Ciak.App;

/// <summary>
/// I colori di Ciak sopra il tema Fluent, che resta chiaro o scuro secondo Windows. Fluent copia l'accento di Windows in decine di
/// colori dei singoli controlli: invece di elencarli si cercano e si sostituiscono. Con il contrasto elevato non si tocca nulla.
/// </summary>
internal static class Theme
{
    private static ResourceDictionary? _mine;

    public static void Start(Application app)
    {
        // Solo per guardare l'altro tema durante le prove, senza cambiare quello di Windows.
        if (Environment.GetEnvironmentVariable("CIAK_THEME") is { } t) app.ThemeMode = t == "light" ? ThemeMode.Light : ThemeMode.Dark;
        Apply(app);
        // Il tema di WPF cambia con un messaggio diverso e l'ordine non è garantito: si aspetta un momento e poi si rifanno i colori.
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        wait.Tick += (_, _) => { wait.Stop(); Apply(app); };
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)
                app.Dispatcher.BeginInvoke(() => { wait.Stop(); wait.Start(); });
        };
    }

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static SolidColorBrush B(Color c, double opacity = 1) { var b = new SolidColorBrush(c) { Opacity = opacity }; b.Freeze(); return b; }

    private static void Apply(Application app)
    {
        var all = app.Resources.MergedDictionaries;
        if (_mine is not null) all.Remove(_mine);
        var d = new ResourceDictionary();
        if (SystemParameters.HighContrast)
        {
            foreach (var k in new[] { "PanelBrush", "StageBrush" }) d[k] = SystemColors.WindowBrush;
            foreach (var k in new[] { "StageLineBrush", "StripeBrush", "BrandInkBrush" }) d[k] = SystemColors.WindowTextBrush;
            foreach (var k in new[] { "BrandBrush", "BrandTextBrush" }) d[k] = SystemColors.HighlightBrush;
            (d["BrandSoftBrush"], d["BrandLightBrush"], d["StageTextBrush"]) = (SystemColors.WindowBrush, SystemColors.WindowBrush, SystemColors.WindowTextBrush);
        }
        else
        {
            bool dark = app.TryFindResource("TextFillColorPrimaryBrush") is SolidColorBrush { Color.R: > 128 };
            Color brand = C(dark ? "#FF5A3C" : "#F0502F"), text = C(dark ? "#FF8D76" : "#B2321A"), ink = C("#13161A");
            Recolor(app, d, brand, text);
            foreach (var k in new[] { "TextOnAccentFillColorPrimaryBrush", "AccentButtonForeground", "AccentButtonForegroundPointerOver", "CheckBoxCheckGlyphForeground", "RadioButtonCheckGlyphFill" }) d[k] = B(ink);
            foreach (var k in new[] { "TextOnAccentFillColorSecondaryBrush", "AccentButtonForegroundPressed", "CheckBoxCheckGlyphForegroundPressed" }) d[k] = B(ink, 0.7);

            (d["BrandBrush"], d["BrandTextBrush"], d["BrandInkBrush"], d["BrandLightBrush"]) = (B(brand), B(text), B(ink), B(C("#FFFAF7")));
            d["BrandSoftBrush"] = B(brand, dark ? 0.14 : 0.10);
            d["PanelBrush"] = B(C(dark ? "#16181C" : "#F7F8FA"));
            d["CardBackgroundFillColorDefaultBrush"] = B(C(dark ? "#1F2227" : "#FFFFFF"));
            d["CardStrokeColorDefaultBrush"] = B(C(dark ? "#2D3138" : "#DFE2E8"));
            d["DividerBrush"] = B(C(dark ? "#2A2E34" : "#E8EAEE"));
            d["StripeBrush"] = B(C(dark ? "#E9EBEE" : "#1D2126"));
            // Nel tema chiaro il grigio di Fluent per i testi secondari si legge male alle misure piccole.
            if (!dark) d["TextFillColorSecondaryBrush"] = B(C("#565C66"));
            // Lo schermo resta scuro anche con il tema chiaro: i colori di un video si giudicano meglio così.
            (d["StageBrush"], d["StageLineBrush"], d["StageTextBrush"]) = (B(C(dark ? "#0B0C0E" : "#1A1D21")), B(C(dark ? "#33383F" : "#4A5059")), B(C("#A9B0BA")));
        }
        if (!d.Contains("DividerBrush")) d["DividerBrush"] = SystemColors.WindowTextBrush;
        all.Add(_mine = d);
    }

    private static void Recolor(Application app, ResourceDictionary mine, Color brand, Color text)
    {
        Color? Of(string key) => (app.TryFindResource(key) as SolidColorBrush)?.Color;
        var map = new Dictionary<Color, Color>();
        foreach (var k in new[] { "AccentFillColorSelectedTextBackgroundBrush", "AccentFillColorDefaultBrush" }) if (Of(k) is { } c) map[c] = brand;
        foreach (var k in new[] { "AccentTextFillColorPrimaryBrush", "AccentTextFillColorTertiaryBrush" }) if (Of(k) is { } c) map.TryAdd(c, text);

        foreach (var dict in Flatten(app.Resources.MergedDictionaries).Where(x => x.Source?.ToString().Contains("PresentationFramework.Fluent") == true))
            foreach (var key in dict.Keys.OfType<string>().ToList())
                switch (dict[key])
                {
                    case SolidColorBrush s when map.TryGetValue(s.Color, out var c): mine[key] = B(c, s.Opacity); break;
                    case LinearGradientBrush g when g.GradientStops.Any(x => map.ContainsKey(x.Color)):
                        var copy = g.Clone();
                        foreach (var x in copy.GradientStops) if (map.TryGetValue(x.Color, out var n)) x.Color = n;
                        copy.Freeze();
                        mine[key] = copy;
                        break;
                }
    }

    private static IEnumerable<ResourceDictionary> Flatten(IEnumerable<ResourceDictionary> l) => l.SelectMany(d => Flatten(d.MergedDictionaries).Prepend(d));
}
