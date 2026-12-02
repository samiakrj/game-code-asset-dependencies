# Contributing

Keep each change focused. Use the patterns that already exist in the project.

## Start a branch

Create a branch from current `main`:

```sh
git switch main
git pull
git switch -c short-description
```

Use a short, clear branch name. Use a prefix such as `fix/` only when it helps describe the work.

## Check the change

1. Add or update tests for changed behavior.
2. Run the commands in the [build and test guide](docs/getting-started.md#build-from-source).
3. For Unity package changes, run the applicable [Unity fixtures](docs/guides/testing.md).
4. Record the tested commit, Editor version, package versions, results, and skipped checks in the PR.
5. Update the applicable guides and public API comments.

CI has two jobs that run at the same time:

- **.NET build and test** builds the solution and runs the .NET tests.
- **Documentation** runs DocFX.

After a push to `main`, the **Publish documentation** job publishes the site to GitHub Pages.

If one job fails, open the run and select **Re-run failed jobs**.
To run one job manually, open **Actions** > **CI** > **Run workflow** and select the job.

Run the Unity fixtures for Unity package changes.

Commit source files, tests, and documentation for the change.
Use separate PRs for separate tasks.

## Write documentation

Use [ASD-STE100 Issue 9](https://asd-ste100.org/assets/files/ASD-STE100_ISSUE9.pdf) as a practical writing guide.

- Use short sentences. Aim for 20 words in instructions and 25 words in descriptions.
- Give one action in each procedure step. Start the step with a command verb.
- Use active voice and common words.
- Use one technical term for each concept. Explain the term before you use it in detail.
- Keep API names, commands, paths, JSON fields, and UI labels exact.
- Use a diagram or a current screenshot when it explains the task more clearly than prose.

Keep guides in `docs/`. DocFX creates the API reference from XML comments in the source files.
DocFX generates `docs/api/` and `docs/_site/` during the documentation build.

Before you push documentation changes, run:

```sh
dotnet tool restore
dotnet docfx docfx.json --warningsAsErrors
```

## Open a Pull Request

Push the branch to your fork or the project repository:

```sh
git push -u origin short-description
```

Open a PR against `main`. Describe the resulting behavior and the checks that you completed.
Get a review before you merge the PR.
