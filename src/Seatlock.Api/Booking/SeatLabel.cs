using System.Text.RegularExpressions;

namespace Seatlock.Api.Booking;

/// <summary>A seat as a client names it, e.g. "F7" is row F, seat 7.</summary>
public readonly partial record struct SeatLabel(string Row, int Number)
{
    public override string ToString() => $"{Row}{Number}";

    public static bool TryParse(string? text, out SeatLabel label)
    {
        var match = LabelPattern().Match(text?.Trim().ToUpperInvariant() ?? "");
        label = match.Success ? new SeatLabel(match.Groups[1].Value, int.Parse(match.Groups[2].Value)) : default;
        return match.Success;
    }

    /// <summary>Parses the seat list of a hold request: not empty, not too long, valid labels, no duplicates.</summary>
    public static bool TryParseAll(IReadOnlyList<string>? texts, int max, out List<SeatLabel> labels, out string error)
    {
        labels = [];
        error = "";

        if (texts is null || texts.Count == 0)
        {
            error = "Pick at least one seat.";
            return false;
        }

        if (texts.Count > max)
        {
            error = $"You can hold at most {max} seats at once.";
            return false;
        }

        foreach (var text in texts)
        {
            if (!TryParse(text, out var label))
            {
                error = $"'{text}' is not a seat. Use a row letter and a number, like F7.";
                return false;
            }

            if (labels.Contains(label))
            {
                error = $"Seat {label} is in the list twice.";
                return false;
            }

            labels.Add(label);
        }

        return true;
    }

    [GeneratedRegex("^([A-Z]{1,3})([0-9]{1,3})$")]
    private static partial Regex LabelPattern();
}
