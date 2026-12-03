using System.Windows;
using System.Windows.Media;

namespace Aion2Meter.App;

/// <summary>One color theme: the panel color, the accent and the colors for gain, loss and waiting. The text colors follow from how light the panel is.</summary>
public sealed record ThemeDef(string Name, string Base, string Accent, string Gain, string Loss, string Wait);

/// <summary>The color themes (settings, "테마"). A theme is put into the brushes of the application in place, so the windows that are open follow at once.</summary>
public static class Theme
{
    public const string Default = "기본";

    public static readonly ThemeDef[] All =
    [
        new(Default, "#0F141A", "#2DD4BF", "#4ADE80", "#F87171", "#FBBF24"),
        new("블랙", "#000000", "#2DD4BF", "#4ADE80", "#F87171", "#FBBF24"),
        new("화이트", "#F8FAFC", "#0D9488", "#15803D", "#DC2626", "#B45309"),
        new("핑크", "#2A1420", "#F472B6", "#86EFAC", "#FDA4AF", "#FCD34D"),
        new("보라", "#171230", "#C084FC", "#4ADE80", "#FB7185", "#FBBF24"),
        new("바다", "#0B1626", "#38BDF8", "#4ADE80", "#F87171", "#FBBF24"),
    ];

    /// <summary>The text color of the current theme (light on a dark panel, dark on a light one); also what the tints are made of.</summary>
    public static Color Text { get; private set; } = Parse("#F1F5F9");

    /// <summary>The color of the writing on an accent colored button (whichever of dark and white reads better on the accent).</summary>
    public static Color OnAccent { get; private set; } = Parse("#0F141A");

    /// <summary>The text color at a given opacity: lines, grids and hover fills that are visible on any panel.</summary>
    public static Color Tint(byte alpha) => Color.FromArgb(alpha, Text.R, Text.G, Text.B);

    public static ThemeDef Find(string? name) => All.FirstOrDefault(t => t.Name == name) ?? All[0];

    public static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static double Luminance(Color c)
    {
        static double Lin(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    private static void Set(string key, Color color)
    {
        var res = Application.Current.Resources;
        if (res[key] is SolidColorBrush { IsFrozen: false } brush) brush.Color = color;
        else res[key] = new SolidColorBrush(color);
    }

    public static void Apply(string? name)
    {
        var t = Find(name);
        var panel = Parse(t.Base);
        var accent = Parse(t.Accent);
        bool light = Luminance(panel) > 0.4;
        Text = Parse(light ? "#000000" : "#F1F5F9");
        // dark writing on the accent when that is more readable than white (contrast against the accent's own lightness)
        OnAccent = Luminance(accent) > 0.3 ? Parse("#0F141A") : Colors.White;
        Set("PanelBaseBrush", panel);
        Set("TextBrush", Text);
        Set("FaintBrush", Parse(light ? "#64748B" : "#94A3B8"));
        Set("AccentBrush", accent);
        Set("OnAccentBrush", OnAccent);
        Set("PanelEdgeBrush", Color.FromArgb(light ? (byte)0x99 : (byte)0x2E, accent.R, accent.G, accent.B));
        Set("TileBrush", Tint(light ? (byte)0x14 : (byte)0x14));
        Set("LineBrush", Tint(light ? (byte)0x33 : (byte)0x1F));
        Set("HoverBrush", Tint(light ? (byte)0x1C : (byte)0x26));
        Set("InputBrush", light ? Color.FromArgb(0x0F, 0, 0, 0) : Color.FromArgb(0x33, 0, 0, 0));
        Set("GainBrush", Parse(t.Gain));
        Set("LossBrush", Parse(t.Loss));
        Set("WaitBrush", Parse(t.Wait));
        var repeat = Parse(light ? "#C2410C" : "#FB923C");
        Set("RepeatBrush", repeat);
        Set("RepeatTintBrush", Color.FromArgb(0x1F, repeat.R, repeat.G, repeat.B));
    }
}
