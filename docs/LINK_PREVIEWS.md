# Link previews (Discord and the like)

A link to the site becomes a card on Discord, WhatsApp, Slack and others. Their robots run no script, and the site is an
app that only exists once its scripts have run, so they read another page.

1. The nginx of the site recognizes the robots by their user agent and redirects them to `GET /previews/{path}` here.
   Players never see that address.
2. The first segment of the path is the slug of a game. The Gateway asks that game for the card of the page
   (`LinkCards.Get`, Core `docs/GAME_LINK_CARDS.md`), always as a visitor. A page outside the games is asked to the
   Platform, the same way.
3. It answers a page of tags: Open Graph for every site, and Discord's own layout
   ([component embeds](https://docs.discord.com/developers/link-previews/component-embeds)).

No game is named here: a game with a public `LinkCards.Get` has previews, another one only shows its name.

## Rules

- A page that is gone, reserved to some players or slow to answer shows the name of the game, and nothing else.
- Texts come from players: they are escaped for HTML and for Discord's Markdown.
- Discord writes a date in the time of each reader. The Open Graph tags cannot: they give the time in Paris.
- A page without a picture shows the logo of its game.
- A link that names a language (`/en-US/...`) is described in that language, any other one in French.
- The address of the site is the first of `AppSettings:AllowedOrigins`.

## Check a preview

- What a robot reads: `curl -L -A Discordbot https://<site>/<game>/players/<id>`
- How Discord shows it: https://discord.com/developers/embeds
- Discord keeps a preview for about 30 minutes. Add `?v=2` to the link to get a fresh one.
