using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using GamersCommunity.Core.Exceptions;
using GamersCommunity.Core.Games;
using Gateway.Core;
using Gateway.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Gateway.Tests.Http;

public sealed partial class LinkPreviewTests : IDisposable
{
    private const string Page = "/chess-arena/players/7d1f1b1e-6c0f-4c55-9d11-0a6f0f1f2a3b";

    private const string Card = """
        {"kind":{"en":"Player sheet","fr":"Fiche joueur"},"title":"Éowyn","suffix":"#0042","accent":"#c41e3a","imageUrl":"https://host/1.png","line":{"en":"Arthas · Mage"},"facts":[{"en":"iLvl 600"},{"en":"Nightfall"}]}
        """;

    private readonly GatewayFactory _factory = new();

    public LinkPreviewTests()
    {
        var games = _factory.Services.GetRequiredService<GameRouteRegistry>();
        games.Announce(new GameManifest
        {
            Slug = "chess-arena",
            Title = "Chess Arena",
            Genre = "Board",
            Front = new GameFrontManifest { Url = "https://chess.example", Remote = "chess", Export = "routes", Logo = "logo.png" },
            Resources = [new GameResourceManifest { Name = "LinkCards", Public = ["Get"] }],
        });
        games.SetEnabled(["chessarena"]);
        _factory.Rpc.Reply = _ => Card;
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Describes_a_page_of_a_game_in_french_unless_the_link_says_otherwise()
    {
        var html = await ReadAsync(Page);

        Assert.Contains("""<meta property="og:title" content="Éowyn#0042">""", html, StringComparison.Ordinal);
        Assert.Contains("""<meta property="og:site_name" content="Gamers Community · Fiche joueur · Chess Arena">""", html, StringComparison.Ordinal);
        Assert.Contains("""<meta property="og:image" content="https://host/1.png">""", html, StringComparison.Ordinal);
        Assert.Contains($"""<meta property="og:url" content="{GatewayFactory.AllowedOrigin}{Page}">""", html, StringComparison.Ordinal);
        Assert.Contains("Player sheet", await ReadAsync("/en-US" + Page), StringComparison.Ordinal);

        Assert.All(_factory.Rpc.Calls, call =>
        {
            Assert.Equal("chessarena_queue", call.Queue);
            Assert.Equal("""{"path":"/players/7d1f1b1e-6c0f-4c55-9d11-0a6f0f1f2a3b"}""", call.Message.Data);
        });
    }

    [Fact]
    public async Task Gives_discord_its_own_layout()
    {
        using var layout = JsonDocument.Parse(Layout().Match(await ReadAsync(Page)).Groups[1].Value);

        var container = layout.RootElement.GetProperty("component");
        Assert.Equal(17, container.GetProperty("type").GetInt32());
        Assert.Equal(0xc41e3a, container.GetProperty("accent_color").GetInt32());
        var section = container.GetProperty("components")[0];
        Assert.Equal("https://host/1.png", section.GetProperty("accessory").GetProperty("media").GetProperty("url").GetString());
        Assert.Equal(
            $"-# Fiche joueur · Chess Arena\n### [Éowyn]({GatewayFactory.AllowedOrigin}{Page}) \\#0042\nArthas · Mage\niLvl 600 · Nightfall",
            section.GetProperty("components")[0].GetProperty("content").GetString());
    }

    [Fact]
    public async Task Tells_when_an_event_takes_place_and_who_signed_up()
    {
        _factory.Rpc.Reply = _ => """
            {"kind":{"en":"Duel"},"title":"Duel","localizedTitle":{"en":"Open duel","fr":"Duel ouvert"},"date":{"at":"2027-01-05T20:00:00Z"},"counts":[{"icon":"rook","label":{"en":"Rooks","fr":"Tours"},"text":"1 / 2"}],"facts":[{"en":"Blitz"}]}
            """;

        var html = await ReadAsync(Page);

        Assert.Contains("""content="Duel ouvert">""", html, StringComparison.Ordinal);
        Assert.Contains("mardi 5 janvier 2027 21:00 (heure de Paris)&#xA;Tours 1 / 2 · Blitz", html, StringComparison.Ordinal);
        Assert.Contains("""<meta property="og:image" content="https://chess.example/logo.png">""", html, StringComparison.Ordinal);
        using var layout = JsonDocument.Parse(Layout().Match(html).Groups[1].Value);
        Assert.EndsWith(
            "\n<t:1799179200:F>\nTours 1 \\/ 2 · Blitz",
            layout.RootElement.GetProperty("component").GetProperty("components")[0].GetProperty("components")[0].GetProperty("content").GetString(),
            StringComparison.Ordinal);
        Assert.Contains("Tuesday, January 5, 2027", await ReadAsync("/en-US" + Page), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Asks_the_platform_about_the_pages_of_the_site()
    {
        Assert.Contains("""<meta property="og:site_name" content="Gamers Community · Fiche joueur">""", await ReadAsync("/fr-FR/users/42"), StringComparison.Ordinal);

        Assert.Equal("platform_queue", _factory.Rpc.SingleCall.Queue);
        Assert.Equal("""{"path":"/users/42"}""", _factory.Rpc.SingleCall.Message.Data);
    }

    [Fact]
    public async Task What_a_player_wrote_stays_plain_text()
    {
        _factory.Rpc.Reply = _ => """{"title":"</script><b>[x](https://evil) @everyone","accent":"red\"><script>"}""";

        var html = await ReadAsync(Page);

        Assert.DoesNotContain("<b>", html, StringComparison.Ordinal);
        Assert.Single(Layout().Matches(html));
        using var layout = JsonDocument.Parse(Layout().Match(html).Groups[1].Value);
        Assert.Contains(
            @"\[x\]\(https\:\/\/evil\) \@everyone",
            layout.RootElement.GetProperty("component").GetProperty("components")[0].GetProperty("components")[0].GetProperty("content").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Asks_as_a_visitor_and_tells_nothing_of_a_reserved_page()
    {
        _factory.Rpc.Reply = _ => throw new ForbiddenException("GUILD_ONLY", "Reserved: secret raid");
        using var player = _factory.CreateClient(TestTokens.Create());

        var html = await player.GetStringAsync("/previews" + Page);

        Assert.Null(_factory.Rpc.SingleCall.Message.Caller);
        Assert.Contains("""content="Chess Arena">""", html, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/fr-FR")]
    [InlineData("/events")]
    public async Task Names_the_site_on_every_other_page(string path)
    {
        Assert.Contains("""<meta property="og:title" content="Gamers Community">""", await ReadAsync(path), StringComparison.Ordinal);
        Assert.Empty(_factory.Rpc.Calls);
    }

    private async Task<string> ReadAsync(string path)
    {
        using var client = _factory.CreateClient(token: null);
        using var response = await client.GetAsync("/previews" + path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadAsStringAsync();
    }

    [GeneratedRegex("<script id=\"discord:component-embed\" type=\"application/json\">(.*?)</script>")]
    private static partial Regex Layout();
}
