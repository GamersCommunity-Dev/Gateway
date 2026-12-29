using GamersCommunity.Core.LinkCards;

namespace Gateway.Previews;

/// <summary>
/// What a robot learns about a page of the site.
/// </summary>
/// <param name="Url">Address of the page on the site.</param>
/// <param name="Language">Language code of the texts.</param>
/// <param name="GameTitle">Game the page belongs to, or null for a page of the site itself.</param>
/// <param name="GameLogo">Address of its logo, shown when the page has no picture of its own.</param>
/// <param name="Card">Null when the page has none, or when a visitor may not see it.</param>
public sealed record LinkPreview(string Url, string Language, string? GameTitle, string? GameLogo, GameLinkCard? Card);
