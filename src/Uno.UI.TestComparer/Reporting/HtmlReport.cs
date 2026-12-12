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
		// Unstable entries are listed only: they are noise from the baseline, not something to review.
		var embedded = report.Entries.Where(e => e.Status != ComparisonStatus.Unstable).Take(maxEmbeddedEntries).ToHashSet();
		var (severity, infoTitle, infoMessage) = GetInfo(report);

		StringBuilder sb = new();
		sb.AppendLine("<!DOCTYPE html>");
		sb.AppendLine("<html lang=\"en\">");
		sb.AppendLine("<head>");
		sb.AppendLine("<meta charset=\"utf-8\">");
		sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
		sb.AppendLine($"<title>Screenshots {Encode(report.Platform)}</title>");
		sb.AppendLine($"<style>{Styles}</style>");
		sb.AppendLine("</head>");
		sb.AppendLine("<body>");

		sb.AppendLine("<header class=\"titlebar\">");
		sb.AppendLine($"<div class=\"title-row\"><h1 class=\"title\">Screenshot comparison</h1><span class=\"tag\">{Encode(report.Platform)}</span></div>");
		sb.AppendLine($"<div class=\"infobar {severity}\" role=\"status\"><span class=\"infobar-icon\" aria-hidden=\"true\"></span><div><span class=\"body-strong\">{Encode(infoTitle)}</span> <span>{Encode(infoMessage)}</span></div></div>");
		sb.AppendLine("<div class=\"commandbar\">");
		sb.AppendLine("<nav class=\"selectorbar\" role=\"tablist\" aria-label=\"Filter by status\">");
		sb.AppendLine($"<button role=\"tab\" aria-selected=\"true\" data-filter=\"all\">All<span class=\"count\">{report.Entries.Count}</span></button>");
		foreach (var status in Enum.GetValues<ComparisonStatus>())
		{
			sb.AppendLine($"<button role=\"tab\" aria-selected=\"false\" data-filter=\"{status}\">{status}<span class=\"count\">{report.Count(status)}</span></button>");
		}

		sb.AppendLine("</nav>");
		sb.AppendLine("<div class=\"commands\">");
		sb.AppendLine("<div class=\"segmented\" role=\"group\" aria-label=\"View\"><button data-view=\"side\" aria-pressed=\"true\">Side by side</button><button data-view=\"slider\" aria-pressed=\"false\">Slider</button></div>");
		sb.AppendLine("<button class=\"toggle\" data-toggle=\"large\" aria-pressed=\"false\">Large images</button>");
		sb.AppendLine("</div>");
		sb.AppendLine("</div>");
		sb.AppendLine("</header>");

		sb.AppendLine("<div class=\"layout\">");
		sb.AppendLine("<aside class=\"sidebar\" aria-label=\"Screenshots\"><ul class=\"listview\">");
		for (var i = 0; i < report.Entries.Count; i++)
		{
			var entry = report.Entries[i];
			sb.AppendLine($"<li data-status=\"{entry.Status}\"><a href=\"#e{i}\"><span class=\"dot {entry.Status}\" aria-hidden=\"true\"></span><span class=\"item-text\"><span class=\"item-name\">{Encode(entry.Name)}</span><span class=\"caption\">{Encode(Describe(entry))}</span></span></a></li>");
		}

		if (report.Entries.Count == 0)
		{
			sb.AppendLine("<li class=\"empty caption\">Nothing to review.</li>");
		}

		sb.AppendLine("</ul></aside>");

		sb.AppendLine("<main>");
		for (var i = 0; i < report.Entries.Count; i++)
		{
			AppendCard(sb, report.Entries[i], $"e{i}", embedded.Contains(report.Entries[i]));
		}

		sb.AppendLine("</main>");
		sb.AppendLine("</div>");
		sb.AppendLine($"<script>{Script}</script>");
		sb.AppendLine("</body>");
		sb.AppendLine("</html>");

		File.WriteAllText(path, sb.ToString());
	}

	private static void AppendCard(StringBuilder sb, ComparisonEntry entry, string id, bool withImages)
	{
		var isPair = withImages && entry.Before is not null && entry.After is not null;
		sb.AppendLine($"<section id=\"{id}\" class=\"card{(isPair ? " pair" : "")}\" data-status=\"{entry.Status}\">");
		sb.AppendLine($"<div class=\"card-header\"><span class=\"badge {entry.Status}\">{entry.Status}</span><h2 class=\"subtitle\">{Encode(entry.Name)}</h2><span class=\"caption secondary\">{Encode(Describe(entry))}</span></div>");

		if (!withImages)
		{
			sb.AppendLine($"<p class=\"caption secondary\">{(entry.Status == ComparisonStatus.Unstable ? "Also changes across recent baseline builds, so it is not shown here." : "Images not embedded to keep this file small.")}</p>");
			sb.AppendLine("</section>");
			return;
		}

		sb.AppendLine("<div class=\"images\">");
		AppendFigure(sb, "Before", "baseline", ToDisplayImage(entry.Before));
		AppendFigure(sb, "After", "this build", ToDisplayImage(entry.After));
		AppendFigure(sb, "Diff", "red changed, yellow anti-aliasing", entry.Diff is null ? null : ("png", entry.Diff));
		sb.AppendLine("</div>");

		if (isPair)
		{
			sb.AppendLine("<div class=\"overlay\"><div class=\"overlay-frame\"><img alt=\"Before\"><img class=\"top\" alt=\"After\"></div><input type=\"range\" min=\"0\" max=\"100\" value=\"50\" aria-label=\"Before and after split\"><div class=\"overlay-labels caption secondary\"><span>Before</span><span>After</span></div></div>");
		}

		sb.AppendLine("</section>");
	}

	private static void AppendFigure(StringBuilder sb, string title, string caption, (string Format, byte[] Data)? image)
	{
		if (image is not { } value)
		{
			return;
		}

		sb.AppendLine($"<figure><figcaption><span class=\"body-strong\">{title}</span> <span class=\"caption secondary\">{caption}</span></figcaption><img loading=\"lazy\" alt=\"{title}\" src=\"data:image/{value.Format};base64,{Convert.ToBase64String(value.Data)}\"></figure>");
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

	private static (string Severity, string Title, string Message) GetInfo(ComparisonReport report)
	{
		if (!report.HasBaseline)
		{
			return ("informational", "No baseline.", $"No screenshots were found for the target branch yet; {report.Total} captured.");
		}

		var toReview = report.Entries.Count(e => e.Status != ComparisonStatus.Unstable);
		var detail = $"Against {report.BaselineDescription}: {report.Total} screenshots, {report.Unchanged} identical, {report.WithinTolerance} within tolerance, {report.Count(ComparisonStatus.Unstable)} unstable.";
		return toReview == 0
			? ("success", "No visual changes.", detail)
			: ("warning", $"{toReview} to review.", detail);
	}

	private static string Describe(ComparisonEntry entry)
		=> entry.Status switch
		{
			ComparisonStatus.Added => "New screenshot",
			ComparisonStatus.Removed => "Screenshot no longer captured",
			_ => MarkdownSummary.FormatDifference(entry) + " different",
		};

	private static string Encode(string? value) => WebUtility.HtmlEncode(value ?? "");

	// Fluent (WinUI 3) theme resources, light and dark, with forced-colors for High Contrast.
	private const string Styles = """
		:root {
			color-scheme: light dark;
			--solid-base: #f3f3f3; --mica-tint: #eef1f6;
			--layer: rgba(255,255,255,.5); --card: rgba(255,255,255,.7); --card-stroke: rgba(0,0,0,.0578);
			--control: rgba(255,255,255,.7); --control-hover: rgba(249,249,249,.5); --control-stroke: rgba(0,0,0,.0578); --control-stroke-bottom: rgba(0,0,0,.1622);
			--subtle-hover: rgba(0,0,0,.0373); --subtle-pressed: rgba(0,0,0,.0241); --divider: rgba(0,0,0,.0803);
			--text: rgba(0,0,0,.8956); --text-secondary: rgba(0,0,0,.6063); --text-on-accent: #fff;
			--accent: #005fb8; --accent-hover: #1a6fc0;
			--critical: #c42b1c; --critical-bg: #fde7e9; --success: #0f7b0f; --success-bg: #dff6dd;
			--caution: #9d5d00; --caution-bg: #fff4ce; --info: #005fb8; --info-bg: #f6f6f6; --neutral: #8a8a8a;
			--radius: 4px; --overlay-radius: 8px;
			--shadow: 0 2px 4px rgba(0,0,0,.04);
		}
		@media (prefers-color-scheme: dark) {
			:root {
				--solid-base: #202020; --mica-tint: #1f2229;
				--layer: rgba(58,58,58,.3); --card: rgba(255,255,255,.0512); --card-stroke: rgba(0,0,0,.1);
				--control: rgba(255,255,255,.0605); --control-hover: rgba(255,255,255,.0837); --control-stroke: rgba(255,255,255,.0698); --control-stroke-bottom: rgba(255,255,255,.0465);
				--subtle-hover: rgba(255,255,255,.0605); --subtle-pressed: rgba(255,255,255,.0419); --divider: rgba(255,255,255,.0837);
				--text: #fff; --text-secondary: rgba(255,255,255,.786); --text-on-accent: #000;
				--accent: #60cdff; --accent-hover: #5ab9e6;
				--critical: #ff99a4; --critical-bg: #442726; --success: #6ccb5f; --success-bg: #393d1b;
				--caution: #fce100; --caution-bg: #433519; --info: #60cdff; --info-bg: #272727; --neutral: #9d9d9d;
				--shadow: 0 2px 4px rgba(0,0,0,.26);
			}
		}
		* { box-sizing: border-box; }
		html, body { height: 100%; }
		body {
			margin: 0; display: flex; flex-direction: column; color: var(--text);
			background: linear-gradient(135deg, var(--mica-tint), var(--solid-base) 60%) fixed var(--solid-base);
			font: 14px/20px "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif;
		}
		button { font: inherit; color: inherit; }
		.title { font: 600 28px/36px "Segoe UI Variable Display", "Segoe UI", system-ui, sans-serif; margin: 0; }
		.subtitle { font-size: 14px; line-height: 20px; font-weight: 600; margin: 0; word-break: break-all; }
		.body-strong { font-weight: 600; }
		.caption { font-size: 12px; line-height: 16px; }
		.secondary { color: var(--text-secondary); }

		.titlebar { padding: 24px 36px 0; display: grid; gap: 12px; }
		.title-row { display: flex; align-items: center; gap: 12px; }
		.tag { font: 12px/16px ui-monospace, "Cascadia Mono", Consolas, monospace; padding: 2px 8px; border-radius: var(--radius); background: var(--control); border: 1px solid var(--control-stroke); }

		.infobar { display: flex; gap: 12px; align-items: flex-start; padding: 12px 16px; border-radius: var(--radius); border: 1px solid var(--card-stroke); }
		.infobar-icon { width: 16px; height: 16px; border-radius: 50%; flex: none; margin-top: 2px; position: relative; }
		.infobar-icon::after { position: absolute; inset: 0; text-align: center; font: 600 11px/16px "Segoe UI", sans-serif; color: var(--text-on-accent); }
		.infobar.success { background: var(--success-bg); } .infobar.success .infobar-icon { background: var(--success); } .infobar.success .infobar-icon::after { content: "\2713"; }
		.infobar.warning { background: var(--caution-bg); } .infobar.warning .infobar-icon { background: var(--caution); } .infobar.warning .infobar-icon::after { content: "!"; }
		.infobar.informational { background: var(--info-bg); } .infobar.informational .infobar-icon { background: var(--info); } .infobar.informational .infobar-icon::after { content: "i"; }

		.commandbar { display: flex; justify-content: space-between; align-items: flex-end; gap: 12px; flex-wrap: wrap; border-bottom: 1px solid var(--divider); }
		.selectorbar { display: flex; gap: 4px; }
		.selectorbar button { position: relative; background: none; border: 0; border-radius: var(--radius); padding: 8px 12px 12px; cursor: pointer; color: var(--text-secondary); }
		.selectorbar button:hover { background: var(--subtle-hover); color: var(--text); }
		.selectorbar button[aria-selected="true"] { color: var(--text); font-weight: 600; }
		.selectorbar button[aria-selected="true"]::after { content: ""; position: absolute; left: 50%; bottom: 2px; width: 16px; height: 3px; margin-left: -8px; border-radius: 2px; background: var(--accent); }
		.count { margin-left: 8px; font-size: 12px; font-weight: 400; padding: 0 6px; border-radius: 8px; background: var(--subtle-hover); }
		.commands { display: flex; gap: 8px; padding-bottom: 8px; }
		.segmented { display: inline-flex; padding: 2px; gap: 2px; border-radius: var(--radius); background: var(--subtle-hover); border: 1px solid var(--control-stroke); }
		.segmented button, .toggle { min-height: 32px; padding: 4px 12px; border-radius: var(--radius); cursor: pointer; }
		.segmented button { background: none; border: 1px solid transparent; }
		.segmented button:hover { background: var(--subtle-hover); }
		.segmented button[aria-pressed="true"] { background: var(--control); border-color: var(--control-stroke); box-shadow: var(--shadow); font-weight: 600; }
		.toggle { background: var(--control); border: 1px solid var(--control-stroke); border-bottom-color: var(--control-stroke-bottom); }
		.toggle:hover { background: var(--control-hover); }
		.toggle[aria-pressed="true"] { background: var(--accent); color: var(--text-on-accent); border-color: transparent; }
		button:focus-visible, a:focus-visible, input:focus-visible { outline: 2px solid var(--text); outline-offset: 1px; }

		.layout { flex: 1; min-height: 0; display: grid; grid-template-columns: 320px 1fr; }
		.sidebar { overflow: auto; padding: 12px 8px 24px 28px; border-right: 1px solid var(--divider); }
		.listview { list-style: none; margin: 0; padding: 0; display: grid; gap: 2px; }
		.listview a { display: flex; align-items: center; gap: 12px; padding: 8px 12px; border-radius: var(--radius); color: inherit; text-decoration: none; position: relative; }
		.listview a:hover { background: var(--subtle-hover); }
		.listview a[aria-current="true"] { background: var(--subtle-hover); }
		.listview a[aria-current="true"]::before { content: ""; position: absolute; left: 0; top: 50%; height: 16px; margin-top: -8px; width: 3px; border-radius: 2px; background: var(--accent); }
		.item-text { display: grid; min-width: 0; }
		.item-name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
		.listview .caption { color: var(--text-secondary); }
		.empty { padding: 8px 12px; }
		.dot { width: 8px; height: 8px; border-radius: 50%; flex: none; }

		main { overflow: auto; padding: 24px 36px 48px 24px; display: grid; align-content: start; gap: 16px; }
		.card { background: var(--card); border: 1px solid var(--card-stroke); border-radius: var(--overlay-radius); padding: 16px; scroll-margin-top: 16px; }
		.card-header { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; margin-bottom: 12px; }
		.card p { margin: 0; }
		.badge { font-size: 12px; line-height: 16px; font-weight: 600; padding: 2px 8px; border-radius: 10px; color: var(--text-on-accent); }
		.Changed { background: var(--critical); } .Added { background: var(--success); } .Removed { background: var(--caution); } .Unstable { background: var(--neutral); }

		.images { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px; }
		figure { margin: 0; display: grid; gap: 8px; }
		figure img { width: 100%; display: block; image-rendering: pixelated; border-radius: var(--radius); border: 1px solid var(--card-stroke); background: var(--layer); cursor: zoom-in; }
		.overlay { display: none; max-width: 1024px; }
		.overlay-frame { position: relative; border-radius: var(--radius); overflow: hidden; border: 1px solid var(--card-stroke); }
		.overlay-frame img { width: 100%; display: block; image-rendering: pixelated; }
		.overlay-frame .top { position: absolute; inset: 0; clip-path: inset(0 0 0 50%); }
		.overlay input { width: 100%; margin: 12px 0 4px; accent-color: var(--accent); }
		.overlay-labels { display: flex; justify-content: space-between; }
		body.slider .card.pair .images { display: none; }
		body.slider .card.pair .overlay { display: block; }
		body.large .images { grid-template-columns: minmax(0, 1fr); max-width: 1024px; }
		.hidden { display: none !important; }

		@media (max-width: 900px) { .layout { grid-template-columns: 1fr; } .sidebar { display: none; } .images { grid-template-columns: minmax(0, 1fr); } }
		@media (forced-colors: active) {
			.card, .infobar, .toggle, .segmented, .tag, figure img { border-color: CanvasText; }
			.badge, .dot, .infobar-icon, .selectorbar button[aria-selected="true"]::after, .listview a[aria-current="true"]::before { forced-color-adjust: none; background: Highlight; color: HighlightText; }
			.toggle[aria-pressed="true"], .segmented button[aria-pressed="true"] { background: Highlight; color: HighlightText; forced-color-adjust: none; }
		}
		""";

	private const string Script = """
		const items = document.querySelectorAll('[data-status]');
		document.querySelectorAll('[data-filter]').forEach(tab => tab.addEventListener('click', () => {
			document.querySelectorAll('[data-filter]').forEach(t => t.setAttribute('aria-selected', t === tab));
			items.forEach(x => x.classList.toggle('hidden', tab.dataset.filter !== 'all' && x.dataset.status !== tab.dataset.filter));
		}));
		document.querySelectorAll('[data-view]').forEach(b => b.addEventListener('click', () => {
			document.querySelectorAll('[data-view]').forEach(x => x.setAttribute('aria-pressed', x === b));
			document.body.classList.toggle('slider', b.dataset.view === 'slider');
		}));
		document.querySelectorAll('[data-toggle]').forEach(b => b.addEventListener('click', () =>
			b.setAttribute('aria-pressed', document.body.classList.toggle(b.dataset.toggle))));
		document.querySelectorAll('.listview a').forEach(a => a.addEventListener('click', () => {
			document.querySelectorAll('.listview a').forEach(x => x.setAttribute('aria-current', x === a));
		}));
		document.querySelectorAll('.card.pair').forEach(card => {
			const imgs = card.querySelectorAll('.images img');
			const [bottom, top] = card.querySelectorAll('.overlay img');
			bottom.src = imgs[0].src; top.src = imgs[1].src;
			card.querySelector('.overlay input').addEventListener('input', e => top.style.clipPath = `inset(0 0 0 ${e.target.value}%)`);
		});
		document.querySelectorAll('.images img').forEach(img => img.addEventListener('click', () => {
			const w = window.open();
			if (w) { w.document.title = img.alt; const i = w.document.createElement('img'); i.src = img.src; w.document.body.append(i); }
		}));
		""";
}
