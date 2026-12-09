using System.Net;
using System.Text;
using SkiaSharp;
using Uno.UI.TestComparer.Comparison;

namespace Uno.UI.TestComparer.Reporting;

/// <summary>
/// A single self-contained HTML file with the changed screenshots embedded,
/// so a reviewer can open it straight from the build artifacts.
/// </summary>
internal static class HtmlReport
{
	public static void Write(ComparisonReport report, string path, int maxEmbeddedEntries)
	{
		StringBuilder sb = new();
		sb.Append($$"""
			<!DOCTYPE html>
			<html lang="en">
			<head>
			<meta charset="utf-8">
			<title>Screenshots {{Encode(report.Platform)}}</title>
			<style>
			:root { color-scheme: light dark; --bg: #fff; --fg: #1b1b1f; --muted: #6b6b76; --card: #f4f4f7; --accent: #7a67f8; }
			@media (prefers-color-scheme: dark) { :root { --bg: #16161a; --fg: #ececf1; --muted: #9a9aa6; --card: #222228; } }
			body { margin: 0; font: 14px/1.5 system-ui, sans-serif; background: var(--bg); color: var(--fg); }
			header { position: sticky; top: 0; z-index: 2; background: var(--bg); padding: 12px 24px; border-bottom: 1px solid var(--card); }
			h1 { font-size: 18px; margin: 0 0 4px; }
			.muted { color: var(--muted); }
			.toolbar { display: flex; gap: 8px; flex-wrap: wrap; margin-top: 8px; }
			.toolbar button { border: 1px solid var(--muted); background: none; color: inherit; border-radius: 6px; padding: 4px 10px; cursor: pointer; }
			.toolbar button.on { background: var(--accent); border-color: var(--accent); color: #fff; }
			main { padding: 16px 24px; display: grid; gap: 16px; }
			.card { background: var(--card); border-radius: 10px; padding: 12px; }
			.card h2 { font-size: 14px; margin: 0 0 8px; word-break: break-all; }
			.badge { font-size: 11px; padding: 1px 6px; border-radius: 4px; margin-right: 6px; color: #fff; }
			.Changed { background: #d13438; } .Unstable { background: #8a8886; } .Added { background: #107c10; } .Removed { background: #ca5010; }
			.images { display: grid; grid-template-columns: repeat(3, 1fr); gap: 8px; }
			.images figure { margin: 0; } .images figcaption { font-size: 12px; color: var(--muted); }
			.images img { width: 100%; image-rendering: pixelated; border: 1px solid var(--muted); cursor: zoom-in; }
			.overlay { display: none; position: relative; max-width: 1024px; }
			.overlay img { width: 100%; display: block; image-rendering: pixelated; }
			.overlay .top { position: absolute; inset: 0; clip-path: inset(0 0 0 50%); }
			.overlay input { width: 100%; }
			body.slider .card.pair .images { display: none; } body.slider .card.pair .overlay { display: block; }
			body.zoom .images { grid-template-columns: 1fr; }
			.hidden { display: none; }
			table { border-collapse: collapse; } td { padding: 2px 12px 2px 0; }
			</style>
			</head>
			<body>
			<header>
			<h1>Screenshots <code>{{Encode(report.Platform)}}</code></h1>
			<div class="muted">{{Encode(Summary(report))}}</div>
			<div class="toolbar">
			<button data-filter="all" class="on">All</button>
			<button data-filter="Changed">Changed ({{report.Count(ComparisonStatus.Changed)}})</button>
			<button data-filter="Added">Added ({{report.Count(ComparisonStatus.Added)}})</button>
			<button data-filter="Removed">Removed ({{report.Count(ComparisonStatus.Removed)}})</button>
			<button data-filter="Unstable">Unstable ({{report.Count(ComparisonStatus.Unstable)}})</button>
			<span class="muted">|</span>
			<button data-mode="slider">Slider</button>
			<button data-mode="zoom">Large</button>
			</div>
			</header>
			<main>

			""");

		// Unstable entries are listed only: they are noise from the baseline, not something to review.
		var embedded = report.Entries.Where(e => e.Status != ComparisonStatus.Unstable).Take(maxEmbeddedEntries).ToList();
		foreach (var entry in embedded)
		{
			AppendCard(sb, entry);
		}

		var rest = report.Entries.Except(embedded).ToList();
		if (rest.Count > 0)
		{
			sb.AppendLine($"<div class=\"card\"><h2>{rest.Count} more, without images to keep this file small</h2><table>");
			foreach (var entry in rest)
			{
				sb.AppendLine($"<tr data-status=\"{entry.Status}\"><td><span class=\"badge {entry.Status}\">{entry.Status}</span>{Encode(entry.Name)}</td><td>{Encode(MarkdownSummary.FormatDifference(entry))}</td></tr>");
			}

			sb.AppendLine("</table></div>");
		}

		if (report.Entries.Count == 0)
		{
			sb.AppendLine("<div class=\"card\">No visual changes.</div>");
		}

		sb.Append("""
			</main>
			<script>
			const buttons = document.querySelectorAll('.toolbar button');
			for (const b of buttons) {
			  b.addEventListener('click', () => {
			    if (b.dataset.filter) {
			      document.querySelectorAll('[data-filter]').forEach(x => x.classList.toggle('on', x === b));
			      document.querySelectorAll('[data-status]').forEach(x =>
			        x.classList.toggle('hidden', b.dataset.filter !== 'all' && x.dataset.status !== b.dataset.filter));
			    } else {
			      b.classList.toggle('on', document.body.classList.toggle(b.dataset.mode));
			    }
			  });
			}
			document.querySelectorAll('.card.pair').forEach(card => {
			  const imgs = card.querySelectorAll('.images img');
			  const overlay = card.querySelector('.overlay');
			  const [bottom, top] = overlay.querySelectorAll('img');
			  bottom.src = imgs[0].src; top.src = imgs[1].src;
			  overlay.querySelector('input').addEventListener('input', e => top.style.clipPath = `inset(0 0 0 ${e.target.value}%)`);
			});
			document.querySelectorAll('.images img').forEach(img => img.addEventListener('click', () => window.open().document.write(`<img src="${img.src}">`)));
			</script>
			</body>
			</html>
			""");

		File.WriteAllText(path, sb.ToString());
	}

	private static void AppendCard(StringBuilder sb, ComparisonEntry entry)
	{
		var isPair = entry.Before is not null && entry.After is not null;
		sb.AppendLine($"<section class=\"card{(isPair ? " pair" : "")}\" data-status=\"{entry.Status}\">");
		sb.Append($"<h2><span class=\"badge {entry.Status}\">{entry.Status}</span>{Encode(entry.Name)}");
		if (entry.Status is ComparisonStatus.Changed or ComparisonStatus.Unstable)
		{
			sb.Append($" <span class=\"muted\">{Encode(MarkdownSummary.FormatDifference(entry))}</span>");
		}

		sb.AppendLine("</h2>");
		sb.AppendLine("<div class=\"images\">");
		AppendFigure(sb, "Before (baseline)", ToDisplayImage(entry.Before));
		AppendFigure(sb, "After (this build)", ToDisplayImage(entry.After));
		AppendFigure(sb, "Diff (red: changed, yellow: anti-aliasing)", entry.Diff is null ? null : ("png", entry.Diff));
		sb.AppendLine("</div>");

		if (isPair)
		{
			sb.AppendLine("<div class=\"overlay\"><img alt=\"before\"><img class=\"top\" alt=\"after\"><input type=\"range\" min=\"0\" max=\"100\" value=\"50\" aria-label=\"Before / after split\"></div>");
		}

		sb.AppendLine("</section>");
	}

	private static void AppendFigure(StringBuilder sb, string caption, (string Format, byte[] Data)? image)
	{
		if (image is not { } value)
		{
			return;
		}

		sb.AppendLine($"<figure><figcaption>{caption}</figcaption><img loading=\"lazy\" alt=\"{caption}\" src=\"data:image/{value.Format};base64,{Convert.ToBase64String(value.Data)}\"></figure>");
	}

	// Lossy but visually faithful and less than half the size of the PNG; exact differences are in the diff image.
	private static (string Format, byte[] Data)? ToDisplayImage(byte[]? png)
	{
		if (png is null)
		{
			return null;
		}

		using var bitmap = SKBitmap.Decode(png);
		using var data = bitmap?.Encode(SKEncodedImageFormat.Webp, 90);
		return data is null || data.Size >= png.Length ? ("png", png) : ("webp", data.ToArray());
	}

	private static string Summary(ComparisonReport report)
		=> report.HasBaseline
			? $"Against {report.BaselineDescription}: {report.Total} screenshots, {report.Unchanged} identical, {report.WithinTolerance} within tolerance."
			: $"No baseline found, {report.Total} screenshots captured.";

	private static string Encode(string? value) => WebUtility.HtmlEncode(value ?? "");
}
