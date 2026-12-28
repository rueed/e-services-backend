using System.Net;
using System.Text;

namespace PerformanceApi.Services;

// The HTML version of the Performance emails (a plain-text copy is always sent too).
// Email clients ignore <style> blocks and modern CSS, so the layout is tables with inline
// styles, in the app's colours (theme.css: --primary #062e66, --primary-soft #e8eef7,
// --border #e3eaf4, brand mark #117bdd). Everything users typed is HTML-encoded.
public static class PerformanceEmailTemplate
{
    private const string Navy = "#062e66";
    private const string Brand = "#117bdd";
    private const string Soft = "#e8eef7";
    private const string Border = "#e3eaf4";
    private const string Text = "#0c1c3a";
    private const string Muted = "#5b6b84";
    private const string Font = "'Segoe UI',Roboto,Helvetica,Arial,sans-serif";

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");

    public static string Render(string heading, string recipientName, string line,
        IReadOnlyList<PerformanceEmailItem> items, string? noteLabel, string? note, string? link, int version)
    {
        var html = new StringBuilder();
        html.Append($"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{E(heading)}</title></head>
            <body style="margin:0;padding:0;background:#f5f7fb;">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f5f7fb;padding:24px 12px;">
            <tr><td align="center">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:600px;background:#ffffff;border:1px solid {Border};border-radius:14px;overflow:hidden;font-family:{Font};color:{Text};">
              <tr><td style="background:{Navy};padding:18px 28px;">
                <table role="presentation" cellpadding="0" cellspacing="0"><tr>
                  <td style="width:28px;height:28px;background:{Brand};border-radius:7px;"></td>
                  <td style="padding-left:10px;font-size:18px;font-weight:700;color:#ffffff;">E-Services</td>
                  <td style="padding-left:10px;font-size:13px;color:#b9c9e3;">Performance</td>
                </tr></table>
              </td></tr>
              <tr><td style="padding:28px 28px 8px;">
            """);
        if (version > 1)
            html.Append($"""<span style="display:inline-block;margin-bottom:10px;padding:3px 10px;border-radius:999px;background:{Soft};color:{Navy};font-size:12px;font-weight:700;">Version {version}</span>""");
        html.Append($"""
                <h1 style="margin:0 0 16px;font-size:20px;line-height:1.35;color:{Navy};">{E(heading)}</h1>
                <p style="margin:0 0 8px;font-size:15px;">Hi {E(recipientName)},</p>
                <p style="margin:0 0 18px;font-size:15px;line-height:1.5;">{E(line.TrimEnd(':'))}.</p>
              </td></tr>
              <tr><td style="padding:0 28px;">
                <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="border:1px solid {Border};border-radius:12px;border-collapse:separate;">
            """);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var top = i == 0 ? "" : $"border-top:1px solid {Border};";
            html.Append($"""
                  <tr><td style="padding:14px 16px;{top}">
                    <table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr>
                      <td valign="top" style="width:30px;">
                        <div style="width:24px;height:24px;line-height:24px;border-radius:7px;background:{Soft};color:{Navy};font-size:12px;font-weight:700;text-align:center;">{i + 1}</div>
                      </td>
                      <td valign="top" style="padding-left:8px;">
                        <div style="font-size:15px;font-weight:600;color:{Text};">{E(item.Title)}</div>
            """);
            if (!string.IsNullOrWhiteSpace(item.Description))
                html.Append($"""<div style="margin-top:3px;font-size:13px;line-height:1.45;color:{Muted};">{E(item.Description)}</div>""");
            if (!string.IsNullOrWhiteSpace(item.Period))
                html.Append($"""<div style="margin-top:6px;font-size:12px;color:{Muted};">&#128197; {E(item.Period)}</div>""");
            html.Append("</td>");
            if (!string.IsNullOrWhiteSpace(item.Detail))
                html.Append($"""<td valign="top" align="right" style="white-space:nowrap;padding-left:10px;"><span style="display:inline-block;padding:3px 9px;border-radius:999px;background:{Soft};color:{Navy};font-size:12px;font-weight:600;">{E(item.Detail)}</span></td>""");
            html.Append("</tr></table></td></tr>");
        }
        html.Append("</table></td></tr>");

        if (noteLabel != null && !string.IsNullOrWhiteSpace(note))
            html.Append($"""
              <tr><td style="padding:18px 28px 0;">
                <table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr>
                  <td style="border-left:4px solid {Navy};background:{Soft};border-radius:0 10px 10px 0;padding:12px 14px;">
                    <div style="font-size:12px;font-weight:700;letter-spacing:.3px;text-transform:uppercase;color:{Muted};">{E(noteLabel)}</div>
                    <div style="margin-top:4px;font-size:14px;line-height:1.5;color:{Text};white-space:pre-line;">{E(note)}</div>
                  </td>
                </tr></table>
              </td></tr>
            """);

        html.Append("""<tr><td style="padding:24px 28px 8px;">""");
        if (link != null)
            html.Append($"""<a href="{E(link)}" style="display:inline-block;padding:11px 22px;border-radius:9px;background:{Navy};color:#ffffff;font-size:14px;font-weight:600;text-decoration:none;">Open E-Services</a>""");
        else
            html.Append($"""<p style="margin:0;font-size:14px;color:{Muted};">Open E-Services (Performance) to see the details.</p>""");
        html.Append($"""
              </td></tr>
              <tr><td style="padding:20px 28px 26px;font-size:13px;color:{Muted};">E-Services Team</td></tr>
              <tr><td style="padding:14px 28px;background:#f5f7fb;border-top:1px solid {Border};font-size:12px;color:#8a97ab;">
                This is an automated message from E-Services. Please don't reply to this email.
              </td></tr>
            </table>
            </td></tr>
            </table>
            </body></html>
            """);
        return html.ToString();
    }
}
