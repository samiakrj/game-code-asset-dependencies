# Contributing

Use a short-lived branch created from `develop`. Keep the change focused and
follow the style of the surrounding code.

## Start a branch

```sh
git switch develop
git pull
git switch -c feat/short-description
```

Use a `fix/short-description` branch for a bug fix.

## Before opening a Pull Request

- Add or update tests where relevant.
- Run the build and test commands in [README.md](README.md).
- Do not commit generated files, local scan or report output, credentials,
  personal IDE settings, or machine-specific configuration.

## Open a Pull Request

Push the branch to your fork or project branch:

```sh
git push -u origin feat/short-description
```

Open a GitHub Pull Request targeting `develop` and get a review before
merging.
