# Contributing to Noodle

If you can show me where building a road got fiddly, you can help improve Noodle. You don’t need to write code.

## Report a bug

[Search the issues](https://github.com/akshayverma1/Noodle/issues) for the tool you were using. Add your example to an existing issue if it’s the same problem, or [open a new issue](https://github.com/akshayverma1/Noodle/issues/new).

A useful report can be as short as this one.

> **Connect skips a node where a two-lane highway becomes three lanes**
>
> I chose Connect and hovered over the join to place A. I expected a green ring. The marker slid past the node. It snapped when I tried the same thing where three lanes became two.

Please include the game and Noodle versions, the road or track names and whether Anarchy was on. For lane problems, mention which side traffic drives on and which way the vehicles travel. A screenshot with the tool panel visible or steps on the [practice map](docs/practice.md) help me reproduce the problem.

Issues are public. Crop out personal details and remove account names and local file paths from log excerpts.

## Suggest an idea

[Open an issue](https://github.com/akshayverma1/Noodle/issues/new) and describe what you wanted to build. Which step took the most time? A sketch of the junction or a pair of screenshots can explain a lot.

## Send a change

Fork the repository and make the change on a branch. In your pull request, describe what changes for the player and how you checked it. For a bug fix, include a test that reproduces the old behaviour where possible.

- Geometry lives in [Noodle.Core](src/Noodle.Core). Run `dotnet run --project tests/Noodle.Tests -c Release` with the .NET 8 SDK.
- The game integration and interface live in [Noodle.Mod](src/Noodle.Mod). Follow the [UI guidelines](docs/ui-guidelines.md) and run `node tests/ui/test-panel.mjs` for panel changes.
- The [build and test guide](docs/testing.md) covers the full offline suite and optional in-game checks. Mention any checks you couldn’t run.
- Before removing a helper or changing a shared rule, run the [code and panel audit](docs/testing.md#audit-unused-code-and-duplicated-rules). Check game callbacks and save tests for uses that are easy to miss.

Please keep generated builds, personal settings, saves and game files out of the pull request.
