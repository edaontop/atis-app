using System.Text;

namespace AtisApp.Core.Airports;

/// <summary>Reads CSV rows as column name to value.</summary>
static class Csv
{
    public static IEnumerable<Func<string, string>> Read(TextReader reader)
    {
        var header = Split(reader.ReadLine() ?? "");
        var index = header.Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            var cells = Split(line);
            yield return column => index[column] < cells.Count ? cells[index[column]] : "";
        }
    }

    static List<string> Split(string line)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted && c == '"' && i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i++; }
            else if (c == '"') quoted = !quoted;
            else if (c == ',' && !quoted) { cells.Add(cell.ToString()); cell.Clear(); }
            else cell.Append(c);
        }
        cells.Add(cell.ToString());
        return cells;
    }
}
