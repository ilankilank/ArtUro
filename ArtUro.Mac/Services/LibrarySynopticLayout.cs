using System.Text.RegularExpressions;

namespace AtelierIndexDesktop.Services;

internal static partial class LibraryMarkdownLayout
{
    private static readonly Regex ParallelTopBorder = new(@"[┌╔][─═]+[┐╗]", RegexOptions.Compiled);
    private static readonly Regex ParallelBottomBorder = new(@"[└╚][─═]+[┘╝]", RegexOptions.Compiled);
    private static readonly Regex DiagramConnector = new(@"^[\s─━═=\-<>►◄▶◀→←↔⇒⇐⇔⟶⟵⟷│┃║↓↑▼▲↕]*$|^\s*VS\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Read prose boxes by their vertical separators, not by fixed character offsets:
    /// older essays contain overflowed lines and omit some closing borders. Retain
    /// the text and the relationship between columns without depending on the font.
    /// </summary>
    private static bool TryParseParallelSynoptic(string text, out LibraryBlock synoptic)
    {
        synoptic = new(LibraryBlockKind.SynopticColumns);
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var first = Array.FindIndex(lines, l => ParallelTopBorder.Matches(l).Count >= 2);
        if (first < 0) return false;
        var columns = ParallelTopBorder.Matches(lines[first]).Count;
        var captions = lines.Take(first).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
        var labels = captions.Count == 1 ? Regex.Split(captions[0], @"\s{3,}") : [];
        var labelled = labels.Length == columns;
        synoptic.Text = labelled ? "" : string.Join(" ", captions);
        for (var c = 0; c < columns; c++)
            synoptic.Children.Add(new(LibraryBlockKind.Panel, labelled ? labels[c] : "") { Marker = "" });

        var row = new List<string>[columns];
        for (var c = 0; c < columns; c++) row[c] = [];
        var inside = false; var completedRows = 0;
        for (var i = first; i < lines.Length; i++)
        {
            var line = lines[i];
            var top = ParallelTopBorder.Matches(line);
            if (top.Count > 0)
            {
                if (inside || top.Count != columns) return false;
                inside = true; continue;
            }
            var bottom = ParallelBottomBorder.Matches(line);
            if (bottom.Count > 0)
            {
                if (!inside || bottom.Count != columns || row.Any(r => r.Count == 0)) return false;
                for (var c = 0; c < columns; c++)
                {
                    synoptic.Children[c].Children.Add(SynopticColumn(row[c]));
                    row[c].Clear();
                }
                completedRows++; inside = false; continue;
            }
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (!inside)
            {
                // Arrows from one tier to the next belong to the corresponding
                // column, preserving Dürer → Holbein / Grünewald → Altdorfer.
                if (!DiagramConnector.IsMatch(line)) return false;
                var arrows = Regex.Matches(line, "[▼↓▲↑]");
                if (arrows.Count > 0)
                {
                    if (arrows.Count != columns) return false;
                    for (var c = 0; c < columns; c++)
                        synoptic.Children[c].Children.Add(new(LibraryBlockKind.Paragraph, arrows[c].Value is "▼" or "↓" ? "↓" : "↑"));
                }
                continue;
            }
            if (BorderLine(line)) continue;
            var parts = Regex.Split(line, "[│┃║]");
            if (parts.Length < columns + 1 || !string.IsNullOrWhiteSpace(parts[0])) return false;
            var cell = 0;
            foreach (var part in parts.Skip(1))
            {
                var value = part.Trim();
                if (DiagramConnector.IsMatch(value))
                {
                    if (value.Length > 0 && cell > 0 && cell < columns)
                    {
                        var relation = SynopticRelation(value);
                        // Store the outgoing relationship on the column without
                        // substituting or extending any quotation inside its box.
                        if (relation.Length > 0) synoptic.Children[cell - 1].Relation = relation;
                    }
                    continue;
                }
                if (cell >= columns) return false;
                row[cell++].Add(value);
            }
            if (cell != columns) return false;
        }
        return !inside && completedRows > 0;
    }

    private static string SynopticRelation(string text)
    {
        if (text.Equals("VS", StringComparison.OrdinalIgnoreCase)) return "VS";
        var right = text.IndexOfAny(['>', '►', '▶', '→', '⇒', '⟶']) >= 0;
        var left = text.IndexOfAny(['<', '◄', '◀', '←', '⇐', '⟵']) >= 0;
        return text.IndexOfAny(['↔', '⇔', '⟷']) >= 0 || left && right ? "↔" : right ? "→" : left ? "←" : "";
    }

    private static LibraryBlock SynopticColumn(List<string> lines)
    {
        var column = new LibraryBlock(LibraryBlockKind.Panel) { Marker = "SynopticColumn" };
        var firstItem = lines.FindIndex(l => Regex.IsMatch(l, @"^(?:[•●▪]|[-*+]\s|\d+[.)]\s)"));
        if (firstItem < 0) firstItem = Math.Min(1, lines.Count);
        column.Text = string.Join(" ", lines.Take(firstItem));
        foreach (var line in lines.Skip(firstItem))
        {
            if (Regex.IsMatch(line, @"^(?:[•●▪]|[-*+]\s|\d+[.)]\s)") || column.Children.Count == 0)
                column.Children.Add(new(LibraryBlockKind.Paragraph, line));
            else column.Children[^1].Text += " " + line;
        }
        return column;
    }
}
