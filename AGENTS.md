# Developing Native AIO on the combined Tizen branch

Use [integration/tizen](https://github.com/Cederman/native-aio/tree/integration/tizen) for a build with all the changes. Each feature also has its own branch so the maintainer can review and merge it independently. Keep the fork's `main` aligned with [thomasrtg/native-aio](https://github.com/thomasrtg/native-aio).

## What to try

| Branch | Contribution | Check on a TV emulator |
| --- | --- | --- |
| [feature/version-quick-filters](https://github.com/Cederman/native-aio/tree/feature/version-quick-filters) | [#1](https://github.com/thomasrtg/native-aio/pull/1) | Open Versions with saved account filters. Up enters the filters, Left and Right skip empty choices, Down returns to results. Check the playback drawer too. |
| [fix/home-density-navigation](https://github.com/Cederman/native-aio/tree/fix/home-density-navigation) | [#2](https://github.com/thomasrtg/native-aio/pull/2) | At 1920 × 1080 check the rotating banner, Continue watching, movie rows and the next row. Check with and without resume items. |
| [fix/home-navigation-performance](https://github.com/Cederman/native-aio/tree/fix/home-navigation-performance) | [#3](https://github.com/thomasrtg/native-aio/pull/3) | Move rapidly in both axes, reverse and cross a page boundary. Check the focused card, its title and the final selection. |
| [feature/expand-sidebar](https://github.com/Cederman/native-aio/tree/feature/expand-sidebar) | Optional page names | Icons are the default. Enable **Settings → Interface → Navigation → Expand sidebar**. Press Left at the first card, move to another page name, then Right or Back. Check the original card, a restart and a language change. |

Use `git log --first-parent --oneline` on the combined branch for the integration history. Follow the PR links for current review status.

## Start a change

These commands use `fork` for Cederman and `origin` for thomasrtg. Check `git remote -v` first. For a new clone use the following commands.

```sh
git clone --origin fork --branch integration/tizen https://github.com/Cederman/native-aio.git
cd native-aio
git remote add origin https://github.com/thomasrtg/native-aio.git
git config remote.pushDefault fork
git fetch origin main
```

In an existing clone, fetch both remotes first. Update the combined checkout with `git merge --ff-only fork/integration/tizen` while on `integration/tizen`. Use a separate worktree so other changes stay in place.

- To develop directly on the full experience, run `git worktree add --no-track -b try/my-change ../try-my-change integration/tizen`. Keep your new work in focused commits. For an independent upstream PR, cherry-pick only those commits onto a branch from `origin/main` and test that branch by itself. If it depends on an open PR, describe the dependency and wait for its base or split out the prerequisite.
- For an independent fix, start with `git worktree add --no-track -b feature/my-change ../feature-my-change origin/main`. Commit and test there. For an existing PR, use its actual head branch. Check `git worktree list` before creating a checkout.
- From the combined checkout, use `git merge --no-ff feature/my-change` to include a tested change. If a change began on `try/`, merge either the original or the extracted series once. Rebuild and test the combined result. Keep this table current.

## Build and test

See the [build instructions](README.md#build-from-source) for the .NET 8 SDK and Tizen workload. From the combined repository root run

```sh
git status --short --branch
git diff --check
dotnet build src/NativeAIO/NativeAIO.csproj -c Release -p:Probe=false
dotnet run -c Release --project tools/quick-filters/Check.csproj
```

For emulator automation use a separate development build with `-p:Probe=true` and a synthetic account. Keep that package private. Verify changes in the native UI on Tizen 6.5. Record the compared commits, screen resolution, inputs, visible results and limitations. Separate key arrival, logical focus and the visible highlight when reporting timing.

The main code lives under [src/NativeAIO](src/NativeAIO). Start at `App.cs` for remote input, `Screens/HomeScreen.cs` and `Ui/Hero.cs` for Home, `Ui/Sidebar.cs` for page navigation, and `Core/Prefs.cs` and `Screens/SettingsScreen.cs` for preferences. Add new strings to all files in `res/lang`. The [filter tests](tools/quick-filters/README.md) cover the matcher and saved filter configuration.

## Send an upstream contribution

Review `git diff origin/main...HEAD` and `git log origin/main..HEAD` from the independent topic checkout. Publish only that branch to `fork`. Target `thomasrtg/native-aio:main` from `Cederman:feature/my-change`. Include the problem, before and after evidence, tests and remaining limitations. Keep preview assets on separate `previews/` branches. Exclude local configuration, machine details, credentials, build output and emulator logs from every public branch.

Publish the combined branch separately to `fork/integration/tizen` after testing. Never use it as the head of an upstream feature PR. Fetch upstream updates and merge `origin/main` into the combined branch in a separate step. For a squash merge, check the resulting diff before bringing in more commits from the old topic. Keep preview branches referenced by open PRs. Avoid rewriting shared history.
