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

    /// <summary>
    /// Clock of the dates where the reader's own is unknown.
    /// </summary>
    private static readonly TimeZoneInfo SiteTime = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    // Accents stay as they are, since escapes count in the size. < > & and quotes are always escaped.
    private static readonly JsonSerializerOptions LayoutOptions = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    private static readonly HtmlEncoder TextEncoder = HtmlEncoder.Create(UnicodeRanges.All);

    public static string Render(LinkPreview preview)
    {
        var card = preview.Card;
        var title = card is null ? preview.GameTitle ?? SiteName : TitleOf(card, preview.Language) + card.Suffix;
        // The kind of page has no tag of its own: "Gamers Community · Player sheet · Chess Arena".
        var site = card is null ? SiteName : string.Join(" · ", new[] { SiteName, In(card.Kind, preview.Language), preview.GameTitle }.OfType<string>());
        var picture = card?.ImageUrl ?? preview.GameLogo;

        var html = new StringBuilder("<!DOCTYPE html>\n")
            .Append(CultureInfo.InvariantCulture, $"<html lang=\"{Encode(preview.Language)}\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append(CultureInfo.InvariantCulture, $"<title>{Encode(title)}</title>\n");
        Meta(html, "property", "og:type", "website");
        Meta(html, "property", "og:site_name", site);
        Meta(html, "property", "og:title", title);
        Meta(html, "property", "og:description", string.Join('\n', Details(preview, date => Written(date, preview.Language))));
        Meta(html, "property", "og:url", preview.Url);
        Meta(html, "property", "og:image", picture);
        // A small picture beside the text: the avatars are too small for a banner.
        Meta(html, "name", "twitter:card", "summary");
        Meta(html, "name", "theme-color", AccentOf(card));

        if (card is not null && Layout(preview, card, picture) is { } layout)
            html.Append(CultureInfo.InvariantCulture, $"<script id=\"discord:component-embed\" type=\"application/json\">{layout}</script>\n");

        return html
            .Append(CultureInfo.InvariantCulture, $"</head>\n<body><a href=\"{Encode(preview.Url)}\">{Encode(title)}</a></body>\n</html>\n")
            .ToString();
    }

    /// <summary>
    /// Date, line, then counts and facts, under the title.
    /// </summary>
    private static string[] Details(LinkPreview preview, Func<DateTime, string> writeDate, Func<string, string>? escape = null)
    {
        if (preview.Card is not { } card)
            return [];

        var language = preview.Language;
        var facts = (card.Counts ?? []).Select(count => $"{In(count.Label, language)} {count.Text}")
            .Concat(card.Facts.Select(fact => In(fact, language)))
            .Where(fact => fact.Length > 0);
        var texts = new[] { In(card.Line, language), string.Join(" · ", facts) }
            .Where(line => line.Length > 0)
            .Select(line => escape is null ? line : escape(line));
        return card.Date is { } date ? [writeDate(date.At), .. texts] : [.. texts];
    }

    private static string? Layout(LinkPreview preview, GameLinkCard card, string? picture)
    {
        var kicker = string.Join(" · ", new[] { In(card.Kind, preview.Language), preview.GameTitle }.OfType<string>().Select(EscapeMarkdown));
        var lines = new List<string>
        {
            $"-# {kicker}",
            $"### [{EscapeMarkdown(TitleOf(card, preview.Language))}]({preview.Url}){(card.Suffix is null ? "" : $" {EscapeMarkdown(card.Suffix)}")}",
        };
        // Discord writes the date in the time and the language of each reader.
        lines.AddRange(Details(preview, date => $"<t:{new DateTimeOffset(date).ToUnixTimeSeconds()}:F>", EscapeMarkdown));

        object text = new { type = TextDisplay, content = string.Join('\n', lines) };
        object body = picture is null
            ? text
            : new { type = Section, components = new[] { text }, accessory = new { type = Thumbnail, media = new { url = picture } } };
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

    private static string TitleOf(GameLinkCard card, string language) =>
        In(card.LocalizedTitle, language) is { Length: > 0 } title ? title : card.Title;

    /// <summary>
    /// e.g. "mardi 5 janvier 2027 21:00 (heure de Paris)".
    /// </summary>
    private static string Written(DateTime utc, string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, SiteTime);
        return $"{local.ToString("D", culture)} {local.ToString("t", culture)} ({(language == "fr" ? "heure de Paris" : "Paris time")})";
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
