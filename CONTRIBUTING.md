# Contributing

Use a short-lived branch created from `main`. Keep the change focused and
follow the style of the surrounding code.

## Start a branch

```sh
git switch main
git pull
git switch -c feat/short-description
```

Use a `fix/short-description` branch for a bug fix.

## Before opening a Pull Request

- Add or update tests where relevant.
- Run the build and test commands in [root build and test guide](README.md#build-and-test).
- Do not commit generated files, local scan or report output, credentials,
  personal IDE settings, or machine-specific configuration.

## Open a Pull Request

Push the branch to your fork or project branch:

```sh
git push -u origin feat/short-description
```

Open a GitHub Pull Request targeting `main` and get a review before
merging.
