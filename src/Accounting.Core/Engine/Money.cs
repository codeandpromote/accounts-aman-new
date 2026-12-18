using System.Globalization;

namespace Accounting.Core.Engine;

/// <summary>
/// Currency handling. Every amount in this application is a <see cref="decimal"/>
/// rounded to two places, never a double: binary floating point cannot represent
/// 0.01, and an accounting system that cannot add up to the paisa is worthless.
/// </summary>
public static class Money
{
    public static readonly CultureInfo IndianCulture = CultureInfo.GetCultureInfo("en-IN");

    public static decimal Round(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static bool IsZero(decimal value) => Round(value) == 0m;

    /// <summary>Indian grouping with two decimals, e.g. 1,23,45,678.90</summary>
    public static string Format(decimal value, bool withSymbol = false)
    {
        var text = Round(value).ToString("N2", IndianCulture);
        return withSymbol ? "Rs. " + text : text;
    }

    /// <summary>
    /// Indian grouping for display with the rupee sign. Use <see cref="Format"/>
    /// for PDF output, where the base PDF fonts have no rupee glyph.
    /// </summary>
    public static string FormatWithRupee(decimal value) =>
        (value < 0 ? "-\u20B9 " : "\u20B9 ") + Round(Math.Abs(value)).ToString("N2", IndianCulture);

    /// <summary>Dr/Cr presentation for a signed balance, as accountants expect to read it.</summary>
    public static string FormatDrCr(decimal signed)
    {
        var rounded = Round(signed);
        if (rounded == 0m) return "0.00";
        return Round(Math.Abs(rounded)).ToString("N2", IndianCulture) + (rounded > 0 ? " Dr" : " Cr");
    }

    /// <summary>Amount in words, Indian system, for printed vouchers and receipts.</summary>
    public static string ToWords(decimal amount)
    {
        var rounded = Round(Math.Abs(amount));
        var rupees = (long)decimal.Truncate(rounded);
        var paise = (int)Round((rounded - rupees) * 100m);

        var text = rupees == 0 ? "Zero" : Convert(rupees);
        var result = "Rupees " + text;
        if (paise > 0) result += " and " + Convert(paise) + " Paise";
        return result + " Only";
    }

    private static readonly string[] Ones =
    {
        "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine",
        "Ten", "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen",
        "Seventeen", "Eighteen", "Nineteen"
    };

    private static readonly string[] Tens =
    {
        "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"
    };

    private static string Convert(long number)
    {
        if (number < 20) return Ones[number];
        if (number < 100)
            return Tens[number / 10] + (number % 10 > 0 ? " " + Ones[number % 10] : "");
        if (number < 1000)
            return Ones[number / 100] + " Hundred" +
                   (number % 100 > 0 ? " " + Convert(number % 100) : "");
        if (number < 100000)
            return Convert(number / 1000) + " Thousand" +
                   (number % 1000 > 0 ? " " + Convert(number % 1000) : "");
        if (number < 10000000)
            return Convert(number / 100000) + " Lakh" +
                   (number % 100000 > 0 ? " " + Convert(number % 100000) : "");
        return Convert(number / 10000000) + " Crore" +
               (number % 10000000 > 0 ? " " + Convert(number % 10000000) : "");
    }
}
