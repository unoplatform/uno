using System.Globalization;
using System.Text;
using Uno.UI.TestComparer.Comparison;

namespace Uno.UI.TestComparer.Reporting;

/// <summary>
/// The short summary used for the PR comment and the Azure DevOps build summary.
/// </summary>
internal static class MarkdownSummary
{
	private const int MaxRows = 30;

	public static string GetMarker(string platform) => $"<!-- uno-screenshot-compare:{platform} -->";

	public static string Build(ComparisonReport report, string? reportUrl, string? artifactsUrl = null)
	{
		StringBuilder sb = new();
		sb.AppendLine(GetMarker(report.Platform));
		sb.AppendLine($"### 📸 Screenshots `{report.Platform}`");
		sb.AppendLine();

		if (!report.HasBaseline)
		{
			sb.AppendLine($"No baseline screenshots found for the target branch yet, {report.Total} screenshots captured.");
			return sb.ToString();
		}

		var changed = report.Count(ComparisonStatus.Changed);
		var unstable = report.Count(ComparisonStatus.Unstable);
		var added = report.Count(ComparisonStatus.Added);
		var removed = report.Count(ComparisonStatus.Removed);
		var same = report.Unchanged + report.WithinTolerance;
		var baseline = report.BaselineUrl is null ? report.BaselineDescription : $"[{report.BaselineDescription}]({report.BaselineUrl})";

		if (changed + added + removed == 0)
		{
			sb.Append($"✅ No visual changes against {baseline} ({same} of {report.Total} identical or within tolerance");
			sb.AppendLine(unstable > 0 ? $", {unstable} known unstable)." : ").");
			AppendList(sb, report, ComparisonStatus.Unstable, "Unstable on the baseline, ignored", collapsed: true);
			return sb.ToString();
		}

		sb.AppendLine($"Against {baseline}: **{changed}** changed, **{added}** added, **{removed}** removed, {unstable} unstable on the baseline, {same} unchanged.");
		if (reportUrl is not null)
		{
			sb.AppendLine();
			sb.Append($"🔍 **[Open the before / after / diff report]({reportUrl})**: one HTML file, no sign-in needed.");
			sb.AppendLine(artifactsUrl is null ? "" : $" Also in the [`screenshot-compare-{report.Platform}` build artifact]({artifactsUrl}).");
		}

		AppendList(sb, report, ComparisonStatus.Changed, "Changed", collapsed: false);
		AppendList(sb, report, ComparisonStatus.Added, "Added", collapsed: true);
		AppendList(sb, report, ComparisonStatus.Removed, "Removed", collapsed: true);
		AppendList(sb, report, ComparisonStatus.Unstable, "Unstable on the baseline, probably not caused by this change", collapsed: true);

		return sb.ToString();
	}

	private static void AppendList(StringBuilder sb, ComparisonReport report, ComparisonStatus status, string title, bool collapsed)
	{
		var entries = report.Entries.Where(e => e.Status == status).ToList();
		if (entries.Count == 0)
		{
			return;
		}

		sb.AppendLine();
		if (collapsed)
		{
			sb.AppendLine($"<details><summary>{title} ({entries.Count})</summary>");
			sb.AppendLine();
		}
		else
		{
			sb.AppendLine($"**{title}** ({entries.Count})");
			sb.AppendLine();
		}

		var showPixels = status is ComparisonStatus.Changed or ComparisonStatus.Unstable;
		sb.AppendLine(showPixels ? "| Screenshot | Different pixels |" : "| Screenshot |");
		sb.AppendLine(showPixels ? "|---|---:|" : "|---|");
		foreach (var entry in entries.Take(MaxRows))
		{
			var name = $"`{entry.Name.Replace("`", "'", StringComparison.Ordinal)}`";
			sb.AppendLine(showPixels ? $"| {name} | {FormatDifference(entry)} |" : $"| {name} |");
		}

		if (entries.Count > MaxRows)
		{
			sb.AppendLine();
			sb.AppendLine($"…and {entries.Count - MaxRows} more, see the report.");
		}

		if (collapsed)
		{
			sb.AppendLine();
			sb.AppendLine("</details>");
		}
	}

	internal static string FormatDifference(ComparisonEntry entry)
		=> entry.SizeMismatch
			? "size changed"
			: string.Create(CultureInfo.InvariantCulture, $"{entry.DifferentPixels:N0} ({entry.DifferentRatio:P2})");
}
