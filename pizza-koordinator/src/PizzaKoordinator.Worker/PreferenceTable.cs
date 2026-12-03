namespace PizzaKoordinator.Worker;

public sealed record PreferenceRow(string? Days = null, string? TimeWindow = null, string? Locations = null, string? Note = null)
{
    public bool IsEmpty => new[] { Days, TimeWindow, Locations, Note }.All(string.IsNullOrWhiteSpace);
}

/// <summary>Edits one courier's row of the courier-preferences table, so the LLM never rewrites the whole skill.</summary>
public static class PreferenceTable
{
    /// <summary>Returns the skill with the given cells replaced, or null when the courier row or a column is missing.</summary>
    public static string? Update(string markdown, string courier, PreferenceRow row)
    {
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        string[]? header = null;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].TrimStart().StartsWith('|')) { header = null; continue; }
            var cells = lines[i].Trim().Trim('|').Split('|').Select(cell => cell.Trim()).ToArray();
            if (header is null) { header = cells; continue; }
            if (!cells[0].Equals(courier, StringComparison.OrdinalIgnoreCase)) continue;

            if (!Set(cells, header, "Dny", row.Days) || !Set(cells, header, "Časové okno", row.TimeWindow) ||
                !Set(cells, header, "Preferované lokality", row.Locations) || !Set(cells, header, "Poznámka", row.Note))
                return null;
            lines[i] = $"| {string.Join(" | ", cells)} |";
            return string.Join('\n', lines);
        }
        return null;
    }

    private static bool Set(string[] cells, string[] header, string column, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        var index = Array.FindIndex(header, name => name.Equals(column, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index >= cells.Length) return false;
        cells[index] = value.ReplaceLineEndings(" ").Replace('|', '/').Trim();
        return true;
    }
}
