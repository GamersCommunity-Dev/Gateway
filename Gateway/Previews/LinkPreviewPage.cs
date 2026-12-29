using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using GamersCommunity.Core.LinkCards;

namespace Gateway.Previews;

/// <summary>
/// Writes a <see cref="LinkPreview"/> as a page of tags: Open Graph for every site, plus the layout only Discord reads
/// (https://docs.discord.com/developers/link-previews/component-embeds).
/// </summary>
public static partial class LinkPreviewPage
{
    private const string SiteName = "Gamers Community";

    /// <summary>
    /// Discord ignores a longer layout and falls back on the Open Graph tags.
    /// </summary>
    private const int MaxLayoutBytes = 3000;

    private const int ActionRow = 1;
    private const int Button = 2;
    private const int Section = 9;
    private const int TextDisplay = 10;
    private const int Thumbnail = 11;
    private const int Container = 17;
    private const int LinkButton = 5;

    // Accents stay as they are, since escapes count in the size. < > & and quotes are always escaped.
    private static readonly JsonSerializerOptions LayoutOptions = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    private static readonly HtmlEncoder TextEncoder = HtmlEncoder.Create(UnicodeRanges.All);

    public static string Render(LinkPreview preview)
    {
        var card = preview.Card;
        var title = card is null ? preview.GameTitle ?? SiteName : card.Title + card.Suffix;
        // The kind of page has no tag of its own: "Gamers Community · Player sheet · Chess Arena".
        var site = card is null ? SiteName : string.Join(" · ", new[] { SiteName, In(card.Kind, preview.Language), preview.GameTitle }.OfType<string>());
        var details = Details(preview);

        var html = new StringBuilder("<!DOCTYPE html>\n")
            .Append(CultureInfo.InvariantCulture, $"<html lang=\"{Encode(preview.Language)}\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append(CultureInfo.InvariantCulture, $"<title>{Encode(title)}</title>\n");
        Meta(html, "property", "og:type", "website");
        Meta(html, "property", "og:site_name", site);
        Meta(html, "property", "og:title", title);
        Meta(html, "property", "og:description", string.Join('\n', details));
        Meta(html, "property", "og:url", preview.Url);
        Meta(html, "property", "og:image", card?.ImageUrl);
        // A small picture beside the text: the avatars are too small for a banner.
        Meta(html, "name", "twitter:card", "summary");
        Meta(html, "name", "theme-color", AccentOf(card));

        if (card is not null && Layout(preview, card, details) is { } layout)
            html.Append(CultureInfo.InvariantCulture, $"<script id=\"discord:component-embed\" type=\"application/json\">{layout}</script>\n");

        return html
            .Append(CultureInfo.InvariantCulture, $"</head>\n<body><a href=\"{Encode(preview.Url)}\">{Encode(title)}</a></body>\n</html>\n")
            .ToString();
    }

    /// <summary>
    /// Line and facts under the title.
    /// </summary>
    private static string[] Details(LinkPreview preview)
    {
        if (preview.Card is not { } card)
            return [];

        var facts = string.Join(" · ", card.Facts.Select(fact => In(fact, preview.Language)).Where(fact => fact.Length > 0));
        return [.. new[] { In(card.Line, preview.Language), facts }.Where(line => line.Length > 0)];
    }

    private static string? Layout(LinkPreview preview, GameLinkCard card, string[] details)
    {
        var kicker = string.Join(" · ", new[] { In(card.Kind, preview.Language), preview.GameTitle }.OfType<string>().Select(EscapeMarkdown));
        var lines = new List<string>
        {
            $"-# {kicker}",
            $"### [{EscapeMarkdown(card.Title)}]({preview.Url}){(card.Suffix is null ? "" : $" {EscapeMarkdown(card.Suffix)}")}",
        };
        lines.AddRange(details.Select(EscapeMarkdown));

        object text = new { type = TextDisplay, content = string.Join('\n', lines) };
        object body = card.ImageUrl is null
            ? text
            : new { type = Section, components = new[] { text }, accessory = new { type = Thumbnail, media = new { url = card.ImageUrl } } };
        var open = new
        {
            type = ActionRow,
            components = new[] { new { type = Button, style = LinkButton, url = preview.Url, label = preview.Language == "fr" ? "Voir la page" : "Open the page" } },
        };

        var container = new Dictionary<string, object> { ["type"] = Container, ["components"] = new[] { body, open } };
        if (AccentOf(card) is { } accent)
            container["accent_color"] = int.Parse(accent[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        var json = JsonSerializer.Serialize(new { component = container }, LayoutOptions);
        return Encoding.UTF8.GetByteCount(json) <= MaxLayoutBytes ? json : null;
    }

    private static string In(IReadOnlyDictionary<string, string>? text, string language) =>
        text is null ? "" : text.GetValueOrDefault(language) ?? text.GetValueOrDefault("en") ?? "";

    private static string? AccentOf(GameLinkCard? card) =>
        card?.Accent is { } accent && HexColor().IsMatch(accent) ? accent : null;

    private static void Meta(StringBuilder html, string attribute, string name, string? content)
    {
        if (!string.IsNullOrEmpty(content))
            html.Append(CultureInfo.InvariantCulture, $"<meta {attribute}=\"{name}\" content=\"{Encode(content)}\">\n");
    }

    private static string Encode(string value) => TextEncoder.Encode(value);

    /// <summary>
    /// Names are written by players: none may format the message, hide a link or call somebody.
    /// </summary>
    private static string EscapeMarkdown(string value) => MarkdownSign().Replace(value, @"\$0");

    [GeneratedRegex(@"[\\`*_{}\[\]()<>#+\-.!|~:@/]")]
    private static partial Regex MarkdownSign();

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();
}
