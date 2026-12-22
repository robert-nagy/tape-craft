using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace TapeCraft.Api.Web;

/// <summary>
/// A query value that must be a whole number in a range. The parameter is a string, so that text that is no number
/// is reported like any other invalid field.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class WholeNumberAttribute(int minimum, int maximum) : ValidationAttribute
{
    public override bool IsValid(object? value) =>
        value is null || (value is string text && TryParse(text, out var number) && number >= minimum && number <= maximum);

    /// <summary>The number in a validated value, or <paramref name="fallback"/> when the value was left out.</summary>
    public static int Read(string? value, int fallback) => value is not null && TryParse(value, out var number) ? number : fallback;

    private static bool TryParse(string text, out int number) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);
}
