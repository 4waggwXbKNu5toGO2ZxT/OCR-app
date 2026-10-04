using Microsoft.UI.Xaml.Media;

namespace ScribeLite;

/// <summary>Robust CSS-style hex color parsing (#RGB / #RRGGBB / #AARRGGBB).</summary>
internal static class ColorUtil
{
    public static Windows.UI.Color FromHex(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            throw new ArgumentException("Empty color string.", nameof(hex));

        string s = hex.StartsWith('#') ? hex[1..] : hex;
        byte a = 255, r, g, b;

        switch (s.Length)
        {
            case 3:
                r = (byte)(Convert.ToByte(s[..1], 16) * 17);
                g = (byte)(Convert.ToByte(s[1..2], 16) * 17);
                b = (byte)(Convert.ToByte(s[2..3], 16) * 17);
                break;
            case 6:
                r = Convert.ToByte(s[0..2], 16);
                g = Convert.ToByte(s[2..4], 16);
                b = Convert.ToByte(s[4..6], 16);
                break;
            case 8:
                a = Convert.ToByte(s[0..2], 16);
                r = Convert.ToByte(s[2..4], 16);
                g = Convert.ToByte(s[4..6], 16);
                b = Convert.ToByte(s[6..8], 16);
                break;
            default:
                throw new FormatException($"Invalid hex color '{hex}'.");
        }

        return Windows.UI.Color.FromArgb(a, r, g, b);
    }

    public static SolidColorBrush BrushFromHex(string hex) => new(FromHex(hex));
}
