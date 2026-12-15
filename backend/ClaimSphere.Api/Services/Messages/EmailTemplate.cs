using System.Net;
using System.Text;

namespace ClaimSphere.Api.Services.Messages;

// Draws a MessageContent as an email in ClaimSphere's look (HTML with inline styles, as mail
// apps need) and as plain text. Every value is escaped.
public static class EmailTemplate
{
    private static string E(string s) => WebUtility.HtmlEncode(s);

    public static (string Html, string Text) Render(MessageContent m, string appBaseUrl)
    {
        var link = m.ButtonPath is null ? null : appBaseUrl.TrimEnd('/') + m.ButtonPath;
        var h = new StringBuilder();
        h.Append("<!doctype html><html><body style=\"margin:0;padding:24px 12px;background:#f3f1f7;font-family:Inter,-apple-system,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#2a2438\">");
        h.Append("<div style=\"max-width:600px;margin:0 auto;background:#ffffff;border-radius:14px;overflow:hidden\">");
        h.Append("<div style=\"background:linear-gradient(120deg,#7b5aa6 0%,#5b8f7a 100%);background-color:#6b4fa0;color:#ffffff;padding:18px 24px\">");
        h.Append("<div style=\"font-size:17px;font-weight:700\">ClaimSphere</div><div style=\"font-size:11.5px;opacity:.85\">Claims. People. Progress.</div></div>");
        h.Append("<div style=\"padding:24px;font-size:14px;line-height:1.55\">");
        h.Append($"<h1 style=\"font-size:21px;margin:0 0 10px\">{E(m.Heading)}</h1>");
        foreach (var p in m.Paragraphs ?? new()) h.Append($"<p style=\"margin:0 0 12px\">{E(p)}</p>");
        if (m.BigNumber is not null)
            h.Append($"<div style=\"font-size:30px;font-weight:800;letter-spacing:.03em;color:#6b4fa0;margin:4px 0 12px\">{E(m.BigNumber)}</div>");
        if (m.Highlight is { } hl)
        {
            var (bg, fg) = hl.Tone switch { "good" => ("#dff1e5", "#2f7a4a"), "bad" => ("#f9e1df", "#8f2b26"), _ => ("#fdf0d8", "#8a5300") };
            h.Append($"<div style=\"background:{bg};color:{fg};border-radius:10px;padding:12px 14px;margin:12px 0\">{E(hl.Text)}</div>");
        }
        if (m.Facts is { Count: > 0 })
        {
            h.Append("<table style=\"background:#f1eef7;border-radius:10px;padding:10px 14px;margin:14px 0;width:100%;font-size:13.5px\" cellpadding=\"3\">");
            foreach (var f in m.Facts) h.Append($"<tr><td style=\"color:#6b6478;width:130px;vertical-align:top\">{E(f.Label)}</td><td>{E(f.Value)}</td></tr>");
            h.Append("</table>");
        }
        if (m.Bullets is { Count: > 0 })
        {
            h.Append("<ul style=\"margin:6px 0 12px;padding-left:20px\">");
            foreach (var b in m.Bullets) h.Append($"<li>{E(b)}</li>");
            h.Append("</ul>");
        }
        if (link is not null && m.ButtonLabel is not null)
            h.Append($"<p style=\"margin:8px 0 14px\"><a href=\"{E(link)}\" style=\"display:inline-block;background:#6b4fa0;color:#ffffff;text-decoration:none;padding:11px 20px;border-radius:999px;font-weight:800\">{E(m.ButtonLabel)}</a></p>");
        if (m.Note is not null) h.Append($"<p style=\"margin:0;font-size:12.5px;color:#6b6478\">{E(m.Note)}</p>");
        h.Append("</div><div style=\"border-top:1px solid #e6e2ee;padding:14px 24px;font-size:11.5px;color:#6b6478;background:#faf9fc\">");
        h.Append("You're getting this because you have a policy or account with ClaimSphere.</div></div></body></html>");

        var t = new StringBuilder();
        t.AppendLine(m.Heading).AppendLine();
        foreach (var p in m.Paragraphs ?? new()) t.AppendLine(p).AppendLine();
        if (m.BigNumber is not null) t.AppendLine(m.BigNumber).AppendLine();
        if (m.Highlight is not null) t.AppendLine(m.Highlight.Text).AppendLine();
        foreach (var f in m.Facts ?? new()) t.AppendLine($"{f.Label}: {f.Value}");
        if (m.Facts is { Count: > 0 }) t.AppendLine();
        foreach (var b in m.Bullets ?? new()) t.AppendLine($"- {b}");
        if (m.Bullets is { Count: > 0 }) t.AppendLine();
        if (link is not null && m.ButtonLabel is not null) t.AppendLine($"{m.ButtonLabel}: {link}").AppendLine();
        if (m.Note is not null) t.AppendLine(m.Note);
        return (h.ToString(), t.ToString());
    }
}
