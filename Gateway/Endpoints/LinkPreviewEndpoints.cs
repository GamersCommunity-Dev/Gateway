using System.Text.RegularExpressions;
using GamersCommunity.Core.Exceptions;
using GamersCommunity.Core.Games;
using GamersCommunity.Core.LinkCards;
using GamersCommunity.Core.Rabbit;
using GamersCommunity.Core.Serialization;
using Gateway.Abstractions;
using Gateway.Configuration;
using Gateway.Core;
using Gateway.Previews;
using Microsoft.Extensions.Options;

namespace Gateway.Endpoints;

/// <summary>
/// Page that Discord and the like read in place of a page of the site, which only exists once its scripts have run.
/// The nginx of the site sends them here (<c>docs/LINK_PREVIEWS.md</c>).
/// </summary>
public static partial class LinkPreviewEndpoints
{
    /// <summary>
    /// Language of a link that names none: a robot does not tell which one its reader speaks.
    /// </summary>
    private const string DefaultLanguage = "fr";

    /// <summary>
    /// Discord gives up after 10 seconds, pictures included.
    /// </summary>
    private static readonly TimeSpan CardTimeout = TimeSpan.FromSeconds(4);

    public static IEndpointRouteBuilder MapLinkPreviews(this IEndpointRouteBuilder app)
    {
        app.MapGet("/previews/{**path}", async (
            string? path,
            HttpContext http,
            GameRouteRegistry games,
            IGatewayRouter router,
            IRabbitRpcClient rpc,
            IOptions<AppSettings> settings,
            Serilog.ILogger logger) =>
        {
            var page = "/" + path;
            var language = DefaultLanguage;
            if (LocalePrefix().Match(page) is { Success: true } locale)
            {
                language = locale.Groups["language"].Value;
                page = page[locale.Length..];
            }

            var game = games.FindBySlug(page.Split('/').ElementAtOrDefault(1) ?? "");
            var card = game is null
                ? null
                : await FindCardAsync(game, page[(game.Slug.Length + 1)..], router, rpc, logger, http.RequestAborted);

            // The site is the first origin allowed to call the Gateway. The path is encoded again: it came from a stranger.
            var site = settings.Value.AllowedOrigins.FirstOrDefault()?.TrimEnd('/') ?? "";
            http.Response.Headers["X-Robots-Tag"] = "noindex";
            return Results.Content(
                LinkPreviewPage.Render(new LinkPreview(site + new PathString("/" + path).ToUriComponent(), language, game?.Title, card)),
                "text/html; charset=utf-8");
        }).AllowAnonymous();

        return app;
    }

    /// <summary>
    /// Asks the game as a visitor, whoever calls: the preview is shown to everybody. A page that is gone, reserved or
    /// slow to answer gives null, and the preview only names the game.
    /// </summary>
    private static async Task<GameLinkCard?> FindCardAsync(
        GameManifest game, string path, IGatewayRouter router, IRabbitRpcClient rpc, Serilog.ILogger logger, CancellationToken ct)
    {
        if (!router.IsPublic(game.Id, GameLinkCardsService.ResourceName, GameLinkCardsService.GetAction))
            return null;

        var message = new BusMessage
        {
            Type = router.ResolveType(game.Id, GameLinkCardsService.ResourceName),
            Resource = GameLinkCardsService.ResourceName,
            Action = GameLinkCardsService.GetAction,
            Data = JsonSafe.Serialize(new GameLinkCardRequest { Path = path.TrimEnd('/') }),
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(CardTimeout);
        try
        {
            var card = JsonSafe.Deserialize<GameLinkCard>(await rpc.CallAsync(game.Queue, JsonSafe.Serialize(message), timeout.Token));
            return string.IsNullOrWhiteSpace(card?.Title) ? null : card;
        }
        catch (AppException ex) when (ex.IsRefusal)
        {
            return null;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.Warning(ex, "No link card from game '{Game}' for {Path}", game.Slug, path);
            return null;
        }
    }

    [GeneratedRegex("^/(?<language>[a-z]{2})-[A-Z]{2}(?=/|$)")]
    private static partial Regex LocalePrefix();
}
