# Contributing

Use a short-lived branch created from `main`. Keep the change focused and
follow the style of the surrounding code.

## Start a branch

```sh
git switch main
git pull
git switch -c short-description
```

Use short, descriptive names. Prefixes such as `fix/` are optional when useful.

## Before opening a Pull Request

- Add or update tests where relevant.
- Run the build and test commands in [root build and test guide](README.md#build-and-test).
- For Unity package changes, also run the relevant [Unity fixtures](tests/CodeGraphExtractor.Tests/Integration/README.md).
  Normal CI does not compile the Unity package. Record the tested revision,
  Editor/package versions, results, and any skipped checks in the PR.
- Explain the resulting behavior and validation. Keep unrelated changes out of
  the PR and separate large features into coherent commits reviewers can follow.
- Do not commit generated files, local scan or report output, credentials,
  personal IDE settings, or machine-specific configuration.

## Open a Pull Request

Push the branch to your fork or project branch:

```sh
git push -u origin short-description
```

Open a GitHub Pull Request targeting `main` and get a review before
merging.
