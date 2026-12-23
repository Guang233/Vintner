# Contributing to Vintner

Thank you for helping. Bug reports, fixes and translations are all welcome. For larger features, please open an issue first, so that we can agree on the direction before you spend time on it.

## Reporting a bug

- Say what you did, what you expected and what happened.
- Attach the diagnostics exported from Settings → Logs and diagnostics. Look through the file before you share it.
- If a game does not start, try another Proton or Wine build first and say which ones you tried.

## Setting up

You need the .NET SDK named in `global.json`. Any editor that respects `.editorconfig` will do.

```bash
dotnet build Vintner.slnx
dotnet run --project src/Vintner
dotnet test --solution Vintner.slnx
dotnet format Vintner.slnx
```

CI runs the same build, tests and formatting check on every pull request. Warnings are errors.

## How the code is organized

| Project | Contents |
|---|---|
| `src/Vintner.Core` | Models and logic. No Avalonia, no database, no platform calls |
| `src/Vintner.Infrastructure` | Database, HTTP, metadata providers, archives. No Avalonia |
| `src/Vintner.Platform.Linux`, `src/Vintner.Platform.Windows` | What differs between the systems. They refer only to Core |
| `src/Vintner` | The Avalonia application: views, view models, themes and texts |
| `tests` | Tests for each of these |
| `design` | Design tokens. `dotnet run design/generate-tokens.cs` writes `src/Vintner/Themes/Tokens.axaml`; do not edit that file by hand |
| `packaging` | AppImage, AUR package and Windows installer |

## Principles

- **Leave game files alone.** Vintner does not change files in a game's folder, and does not work around the bugs of one particular Proton build. It must not cause problems of its own.
- **Users stay in control.** Whatever Vintner decides automatically must be visible and changeable. Someone who understands an error should be able to fix it without changing the code.
- **Fix common problems in one click.** If a log shows a known cause, say so in plain words and offer the fix.
- **Logs must help.** Log what is needed to diagnose a failure, name games by title, and never log credentials.
- **Ship nothing that is not ours to ship.** No API keys, proprietary fonts or game assets in the application.

## Code

- Identifiers and comments are in English.
- I/O is asynchronous and passes on its `CancellationToken`.
- Start processes with an argument list, never with a command line put together from strings.
- View models do not refer to views.
- New dependencies need a license compatible with GPL-3.0-or-later.
- Changes to the data model need a migration:

  ```bash
  dotnet tool restore
  dotnet ef migrations add <Name> --project src/Vintner.Infrastructure --output-dir Persistence/Migrations
  ```

## Texts and translations

All texts are in `src/Vintner/Localization`: `Strings.resx` (English), `Strings.zh-Hans.resx` and `Strings.ja.resx`. A new text needs an entry in all three, with the same placeholders. Where a word depends on a number, write both forms: `{count} {count:game|games}`. If you do not speak one of the languages, say so in the pull request.

The README is written in English first. Translations are in `docs` as `README.<language>.md`; link a new one at the top of every version. A change to the README should reach the translations too.

Do not separate pieces of text with a middle dot. Use spacing, a label with a value, or a sentence.

## User interface

UI tests run without a display and save screenshots to `tests/Vintner.UI.Tests/bin/Debug/net11.0/screenshots`. Look at them after a visual change, in the light and the dark theme, and add them to the pull request.

### Retaking the README screenshots

The pictures in `.github/screenshots` are taken by `ReadmeScreenshots`, which is skipped unless `VINTNER_README_ART` names a directory with:

- `games.json`, a list of objects with `id`, `title`, `description`, `developers`, `release` and `tags`
- `<id>-cover.jpg`, `<id>-hero.jpg` and `<id>-logo.png` for each game

Use only games whose artwork may be shown, and update the credits in the README and its translations.

```bash
VINTNER_README_ART=/path/to/art dotnet test --project tests/Vintner.UI.Tests \
    --filter-class Vintner.UI.Tests.ReadmeScreenshots
```

Convert the `readme-*.png` files to WebP and copy them to `.github/screenshots` without the prefix.

## Commits and pull requests

- Commit messages follow [Conventional Commits](https://www.conventionalcommits.org), such as `fix: the log of a stopped game is kept`.
- Keep a pull request to one subject, and add tests for changed behaviour.
- Contributions are licensed under GPL-3.0-or-later, like the rest of Vintner.
