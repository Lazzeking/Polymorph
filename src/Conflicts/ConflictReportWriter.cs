using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Polymorph;

// One result in the conflicts file: what it is, the line that denies it, and whether that line is already in use.
internal sealed record ReportResult(string Label, string DenyId, bool Denied);

// One numbered entry: what goes in, on the entry's own line, then optionally a block under it such as a grid's layout.
internal sealed record ReportGroup(string Heading, string? Block, IEnumerable<ReportResult> Results);

internal static class ConflictReportWriter
{
    // One station's part of polymorph-conflicts.txt: its header lines and a blank line, then each entry, numbered, with
    // what it can make and the deny line of each result. Without entries, the none line takes their place.
    public static string Write(IEnumerable<string> header, string none, string lead, IEnumerable<ReportGroup> groups)
    {
        var report = new StringBuilder();
        foreach (string line in header)
        {
            report.AppendLine(line);
        }

        report.AppendLine();
        List<ReportGroup> entries = groups.ToList();
        if (entries.Count == 0)
        {
            report.AppendLine(none);
            return report.ToString();
        }

        for (int index = 0; index < entries.Count; index++)
        {
            ReportGroup group = entries[index];
            report.Append(index + 1).Append('.');
            if (group.Heading.Length > 0)
            {
                report.Append(' ').Append(group.Heading);
            }

            report.AppendLine();
            if (group.Block != null)
            {
                report.AppendLine(group.Block);
            }

            report.Append("  ").AppendLine(lead);
            foreach (ReportResult result in group.Results)
            {
                report.Append("  ").Append(result.Label);
                if (result.Denied)
                {
                    report.Append(" (already denied)");
                }

                report.AppendLine();
                report.Append("  deny: \"").Append(result.DenyId).AppendLine("\"");
            }

            report.AppendLine();
        }

        return report.ToString();
    }
}
