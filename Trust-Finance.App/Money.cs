using System.Globalization;
using TrustFinance.Domain.Entities;

namespace TrustFinance.App;

public static class Money
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>
    /// Reads an amount the way people type it: "12,50", "1.234,56", "R$ 12", "12.5".
    /// A comma is always the decimal separator; a dot is a decimal separator only when it
    /// is the sole separator and is followed by one or two digits ("12.5"), otherwise it
    /// groups thousands ("1.234"). Signs are rejected — direction comes from the type.
    /// </summary>
    public static bool TryParse(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var s = text.Trim().Replace("R$", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" ", "").Replace("\u00A0", "");
        if (s.Length == 0 || s.Any(c => !char.IsDigit(c) && c != ',' && c != '.')) return false;

        string normalized;
        var comma = s.LastIndexOf(',');
        if (comma >= 0)
        {
            if (s.Count(c => c == ',') > 1) return false;
            var integer = s[..comma];
            if (integer.Contains('.') && !IsGrouped(integer)) return false;
            normalized = integer.Replace(".", "") + "." + s[(comma + 1)..];
        }
        else
        {
            var dots = s.Count(c => c == '.');
            var lastDot = s.LastIndexOf('.');
            if (dots == 1 && s.Length - lastDot - 1 is 0 or 1 or 2) // "12.", "12.5", "12.50"
                normalized = s;
            else if (dots == 0 || IsGrouped(s))
                normalized = s.Replace(".", "");
            else
                return false;
        }

        if (normalized.EndsWith('.')) normalized += "0";
        if (normalized.StartsWith('.')) normalized = "0" + normalized;

        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
            return false;
        if (decimal.Round(parsed, 2) != parsed) return false;

        value = parsed;
        return true;
    }

    /// <summary>"1.234.567": groups of exactly three after the first.</summary>
    private static bool IsGrouped(string s)
    {
        var parts = s.Split('.');
        return parts[0].Length is >= 1 and <= 3 && parts.Skip(1).All(p => p.Length == 3);
    }

    /// <summary>R$ 1.234,56</summary>
    public static string Format(decimal value) => value.ToString("C2", Culture);

    /// <summary>
    /// +R$ 1.234,56 / −R$ 1.234,56. The sign is spelled out rather than left to colour
    /// alone, so the direction survives colour blindness and greyscale printing.
    /// </summary>
    public static string Signed(decimal value)
        => (value < 0 ? "−" : "+") + Format(Math.Abs(value));

    public static string Signed(decimal amount, TransactionType type)
        => Signed(type == TransactionType.Income ? amount : -amount);

    /// <summary>R$ 1,2 mi — for axis labels and anywhere the cents are noise.</summary>
    public static string Compact(decimal value)
    {
        var abs = Math.Abs(value);
        return abs switch
        {
            >= 1_000_000_000 => $"R$ {value / 1_000_000_000:N1} bi",
            >= 1_000_000 => $"R$ {value / 1_000_000:N1} mi",
            >= 1_000 => $"R$ {value / 1_000:N1} mil",
            _ => Format(value)
        };
    }

    /// <summary>+12,34% — null becomes an em dash rather than a misleading zero.</summary>
    public static string Percent(decimal? value, bool signed = true)
    {
        if (value is null) return "—";

        var text = Math.Abs(value.Value).ToString("N2", Culture) + "%";
        if (!signed) return value.Value.ToString("N2", Culture) + "%";

        return (value.Value < 0 ? "−" : "+") + text;
    }

    /// <summary>
    /// Quantities shown the way the asset trades: whole shares for equities, fractions
    /// for crypto, with trailing zeros trimmed so 0,50000000 BTC reads as 0,5.
    /// </summary>
    public static string Quantity(decimal value, AssetClass assetClass)
    {
        if (assetClass != AssetClass.Crypto)
            return value.ToString("N0", Culture);

        return value.ToString("0.########", Culture);
    }

    /// <summary>The CSS class that colours a number by its direction.</summary>
    public static string Tone(decimal? value) => value switch
    {
        > 0 => "text-income",
        < 0 => "text-expense",
        _ => "text-muted"
    };
}
